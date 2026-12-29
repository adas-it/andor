using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Planning;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Ai;
using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Ai;

public interface IPlanningAiUsageService
{
    Task<ApplicationResult<PlanningAiBalanceOutput?>> BalanceAsync(AccountId accountId, CancellationToken cancellationToken);

    Task<ApplicationResult<object?>> RecordAsync(AccountId accountId, PlanningAiUsageInput input, ApplicationUser user,
        CancellationToken cancellationToken);
}

/// <summary>The AI quota for the services that read files on their own (Assets): one reading counts as one statement.</summary>
public sealed class PlanningAiUsageService(IAccountQueriesRepository accounts, IAiMeter meter) : IPlanningAiUsageService
{
    private const long MaxTokens = 2_000_000;
    private const int MaxModelLength = 60;

    public async Task<ApplicationResult<PlanningAiBalanceOutput?>> BalanceAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, AccountParts.None, cancellationToken);
        if (account is null)
        {
            return ApplicationResult<PlanningAiBalanceOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var balance = await meter.BalanceAsync(account.BillingOwnerUserId, cancellationToken);
        return ApplicationResult<PlanningAiBalanceOutput?>.Success(
            Data: new PlanningAiBalanceOutput(balance.CanImport, balance.Imports, balance.EffectiveImportLimit));
    }

    public async Task<ApplicationResult<object?>> RecordAsync(AccountId accountId, PlanningAiUsageInput input, ApplicationUser user,
        CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, AccountParts.None, cancellationToken);
        if (account is null)
        {
            return ApplicationResult<object?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var model = input.Model?.Trim() ?? string.Empty;
        var tokens = new AiTokens(Math.Clamp(input.InputTokens, 0, MaxTokens), Math.Clamp(input.OutputTokens, 0, MaxTokens));
        await meter.RecordAsync(
            new AiUse(accountId.Value, account.BillingOwnerUserId, user.UserId, AiUsageKinds.StatementRead),
            [new AiCall(model.Length > MaxModelLength ? model[..MaxModelLength] : model, tokens)],
            input.Charged);
        return ApplicationResult<object?>.Success(Data: null);
    }
}
