using Andor.Accounts.Domain.Ai;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Entitlements;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.Application.Ai;

/// <summary>One call to a model and what it used.</summary>
public sealed record AiCall(string Model, AiTokens Tokens);

/// <summary>Price of a model in US dollars per million tokens.</summary>
public sealed class AiModelPrice
{
    public decimal Input { get; set; }
    public decimal CacheWrite { get; set; }
    public decimal CacheRead { get; set; }
    public decimal Output { get; set; }
}

/// <summary>
/// Turns tokens into credits: one credit is US$ 0.001 of AI cost at the prices of <c>Ai:Prices</c>. The prices are the ones
/// of Anthropic's price list; a model in use without a price stops the service from starting.
/// </summary>
public static class AiCredits
{
    private const decimal CreditsPerDollar = 1000m;
    private const decimal TokensPerPrice = 1_000_000m;

    /// <summary>The credits of one use (all its calls), rounded up: what was used never costs zero.</summary>
    public static long Of(IReadOnlyList<AiCall> calls, IReadOnlyDictionary<string, AiModelPrice> prices)
    {
        var dollars = calls.Sum(call => prices.TryGetValue(call.Model, out var price) ? Cost(call.Tokens, price) : 0m);
        return Math.Max((long)Math.Ceiling(dollars * CreditsPerDollar), 1);
    }

    private static decimal Cost(AiTokens tokens, AiModelPrice price)
        => (tokens.Input * price.Input + tokens.CacheWrite * price.CacheWrite + tokens.CacheRead * price.CacheRead +
            tokens.Output * price.Output) / TokensPerPrice;
}

/// <summary>Every configured model needs a price, or its use would be free without anyone noticing.</summary>
public sealed class AiPricesValidator(IOptions<Assistant.AssistantOptions> assistant) : IValidateOptions<AiOptions>
{
    public ValidateOptionsResult Validate(string? name, AiOptions options)
    {
        var missing = new[] { options.Model, assistant.Value.Model, assistant.Value.GateModel }.Distinct()
            .Where(model => !options.Prices.TryGetValue(model, out var price) || price is not { Input: > 0, Output: > 0, CacheRead: > 0, CacheWrite: > 0 })
            .ToList();
        return missing.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"Ai:Prices has no complete price for: {string.Join(", ", missing)}.");
    }
}

/// <summary>
/// What the billing owner used and may use this month. <paramref name="CreditLimit"/> null: the plan has no credits set
/// (or they are unlimited), so only the quota of readings applies, and only to the imports.
/// </summary>
public sealed record AiBalance(Guid BillingOwnerId, long Credits, long? CreditLimit, int Imports, long? ImportLimit, DateOnly RenewsOn)
{
    /// <summary>A use may start with the last credit: it is only charged at the end.</summary>
    public bool HasCredits => CreditLimit is not { } limit || Credits < limit;

    /// <summary>Credits, once a plan has them, replace the quota of readings.</summary>
    public long? EffectiveImportLimit => CreditLimit is null ? ImportLimit : null;

    public bool CanImport => HasCredits && (EffectiveImportLimit is not { } limit || Imports < limit);
}

public interface IAiMeter
{
    Task<AiBalance> BalanceAsync(Guid billingOwnerId, CancellationToken cancellationToken);

    /// <summary>
    /// Records one use. <paramref name="charged"/> false (no usable answer): the tokens are kept, nothing is charged or
    /// counted. Runs apart from the caller's own changes and never fails the use: the person already has the answer.
    /// </summary>
    Task RecordAsync(AiUse use, IReadOnlyList<AiCall> calls, bool charged);
}

/// <summary><paramref name="Kind"/>: one of <see cref="AiUsageKinds"/>.</summary>
public sealed record AiUse(Guid AccountId, Guid BillingOwnerId, Guid UserId, string Kind);

public interface IAiUsageRepository
{
    /// <summary>Of the billing owner (all accounts) in the month: the credits, and the uses of <paramref name="importKinds"/>.</summary>
    Task<(long Credits, int Imports)> UsedAsync(Guid billingOwnerId, DateOnly month, IReadOnlyList<string> importKinds,
        CancellationToken cancellationToken);

    /// <summary>Adds the calls to the month's rows and saves; false when another use changed the same rows meanwhile.</summary>
    Task<bool> TryAddAsync(AiUse use, DateOnly month, IReadOnlyList<AiCall> calls, long credits, bool counts, CancellationToken cancellationToken);
}

public sealed class AiMeter(IAiUsageRepository usage, IEntitlementService entitlements, IServiceScopeFactory scopes, IOptions<AiOptions> options,
    TimeProvider clock, ILogger<AiMeter> logger) : IAiMeter
{
    private const int MaxAttempts = 5;

    private DateOnly Month()
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return new DateOnly(now.Year, now.Month, 1);
    }

    public async Task<AiBalance> BalanceAsync(Guid billingOwnerId, CancellationToken cancellationToken)
    {
        var month = Month();
        var (credits, imports) = await usage.UsedAsync(billingOwnerId, month, AiUsageKinds.Imports, cancellationToken);
        var plan = await entitlements.GetForBillingOwnerAsync(billingOwnerId, cancellationToken);
        return new AiBalance(billingOwnerId, credits, plan.EnforceableLimit(EntitlementCatalog.Limits.AiCreditsMonthly)?.Max, imports,
            plan.EnforceableLimit(EntitlementCatalog.Limits.AiImportsMonthly)?.Max, month.AddMonths(1));
    }

    public async Task RecordAsync(AiUse use, IReadOnlyList<AiCall> calls, bool charged)
    {
        if (calls.Count == 0)
        {
            return;
        }

        var credits = charged ? AiCredits.Of(calls, options.Value.Prices) : 0;
        logger.LogInformation("AI use {Kind} of account {AccountId}: {Input} in, {CacheWrite} cache write, {CacheRead} cache read, {Output} out, {Credits} credits",
            use.Kind, use.AccountId, calls.Sum(c => c.Tokens.Input), calls.Sum(c => c.Tokens.CacheWrite), calls.Sum(c => c.Tokens.CacheRead),
            calls.Sum(c => c.Tokens.Output), credits);
        try
        {
            for (var attempt = 0; attempt < MaxAttempts; attempt++)
            {
                // a context of its own: nothing of the caller is saved with it, and a conflict starts clean. Not cancelled
                // with the request: the tokens were already spent
                using var scope = scopes.CreateScope();
                if (await scope.ServiceProvider.GetRequiredService<IAiUsageRepository>()
                        .TryAddAsync(use, Month(), calls, credits, charged, CancellationToken.None))
                {
                    return;
                }
            }

            logger.LogError("AI use {Kind} of account {AccountId} was not recorded: {Credits} credits", use.Kind, use.AccountId, credits);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "AI use {Kind} of account {AccountId} was not recorded: {Credits} credits", use.Kind, use.AccountId, credits);
        }
    }
}
