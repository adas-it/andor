using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Akka.Actor;
using Akka.Hosting;
using Andor.Accounts.Application.Actors;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Foundation.Application;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Application.Movements;

/// <summary>A planned movement that is coming (or that Larito realized), as the notices list it.</summary>
public sealed record PlannedMovementLine(Guid Id, string Name, decimal Value, DateTime Date, bool AutoRealize);

public interface IPlannedMovementQueries
{
    /// <summary>Accounts with a planned movement set to realize itself whose day has come.</summary>
    Task<IReadOnlyList<Guid>> AccountsWithDueAutoRealizeAsync(DateOnly today, CancellationToken cancellationToken);

    /// <summary>Planned movements of an account dated from <paramref name="from"/> to <paramref name="to"/> (inclusive), by date.</summary>
    Task<IReadOnlyList<PlannedMovementLine>> PlannedBetweenAsync(Guid accountId, DateOnly from, DateOnly to,
        CancellationToken cancellationToken);

    /// <summary>Accounts with at least one planned movement dated from <paramref name="from"/> to <paramref name="to"/>.</summary>
    Task<IReadOnlyList<Guid>> AccountsWithPlannedBetweenAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);

    /// <summary>The currency (ISO code) of an account; null when unknown.</summary>
    Task<string?> CurrencyAsync(Guid accountId, CancellationToken cancellationToken);
}

public interface IPlannedMovementsService
{
    /// <summary>Realizes, through the account's actor, what is set to realize itself and due; returns what was realized.</summary>
    Task<IReadOnlyList<RealizedMovement>> RealizeDueAsync(AccountId accountId, DateOnly today, CancellationToken cancellationToken);
}

public sealed class PlannedMovementsService(ActorRegistry registry) : IPlannedMovementsService
{
    private readonly IActorRef _accountActor = registry.Get<AccountManagerActor>();

    public async Task<IReadOnlyList<RealizedMovement>> RealizeDueAsync(AccountId accountId, DateOnly today,
        CancellationToken cancellationToken)
    {
        var (_, realized) = await _accountActor.Ask<(DomainResult, IReadOnlyList<RealizedMovement>)>(
            new RealizeDueMovementsCommand(accountId, today, cancellationToken), TimeSpan.FromMinutes(2), cancellationToken);
        return realized;
    }
}

/// <summary>
/// The two morning notices of the planned movements, from Larito: what is due in the next days (e-mail) and what was
/// realized by itself (bell + e-mail). The idempotency keys make a repeated run (or a second replica) harmless.
/// </summary>
public sealed class PlannedMovementNotices(INoticeAudienceQuery audiences, IPlannedMovementQueries queries, IMessageSenderInterface sender)
{
    public const int DaysAhead = 3;
    public const string DueSoonType = "movements-due-soon";
    public const string AutoRealizedType = "movements-auto-realized";

    /// <summary>One line per movement: <c>dd/MM · name · 12.50 BRL</c>, with ⏰ when the person has to schedule it and 🤖 when Larito marks it.</summary>
    public static string Line(PlannedMovementLine movement, string? currency, bool withMarker)
    {
        var value = movement.Value.ToString("N2", CultureInfo.InvariantCulture) + (string.IsNullOrEmpty(currency) ? string.Empty : " " + currency);
        var line = $"{movement.Date.ToString("dd/MM", CultureInfo.InvariantCulture)} · {movement.Name} · {value}";
        return withMarker ? $"{line} {(movement.AutoRealize ? "🤖" : "⏰")}" : line;
    }

    /// <summary>A key that changes when the list changes, so a second batch on the same day is still sent.</summary>
    public static string Digest(IEnumerable<Guid> ids)
        => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(string.Join(',', ids.OrderBy(x => x))))).ToLowerInvariant()[..12];

    /// <summary>Sends "what is due in the next <see cref="DaysAhead"/> days" of one account to its members. Returns the movements listed.</summary>
    public async Task<int> SendDueSoonAsync(Guid accountId, DateOnly today, CancellationToken cancellationToken)
    {
        var planned = await queries.PlannedBetweenAsync(accountId, today, today.AddDays(DaysAhead), cancellationToken);
        var audience = await audiences.AudienceAsync(accountId, cancellationToken);
        if (planned.Count == 0 || audience is null || audience.MemberIds.Count == 0)
        {
            return 0;
        }

        var currency = await queries.CurrencyAsync(accountId, cancellationToken);
        var values = new Dictionary<string, string>
        {
            ["<account>"] = audience.AccountName,
            ["<count>"] = planned.Count.ToString(CultureInfo.InvariantCulture),
            ["<days>"] = DaysAhead.ToString(CultureInfo.InvariantCulture),
            ["<list>"] = string.Join('\n', planned.Select(x => Line(x, currency, withMarker: true))),
        };
        var digest = Digest(planned.Select(x => x.Id));
        foreach (var member in audience.MemberIds)
        {
            await SendAsync(accountId, DueSoonType, member, $"due-soon:{today:yyyyMMdd}:{accountId:N}:{member:N}:{digest}", values,
                ["email"], cancellationToken);
        }

        return planned.Count;
    }

    /// <summary>Tells the members what Larito marked as realized.</summary>
    public async Task SendAutoRealizedAsync(Guid accountId, DateOnly today, IReadOnlyList<RealizedMovement> realized,
        CancellationToken cancellationToken)
    {
        var audience = await audiences.AudienceAsync(accountId, cancellationToken);
        if (realized.Count == 0 || audience is null || audience.MemberIds.Count == 0)
        {
            return;
        }

        var currency = await queries.CurrencyAsync(accountId, cancellationToken);
        var values = new Dictionary<string, string>
        {
            ["<account>"] = audience.AccountName,
            ["<count>"] = realized.Count.ToString(CultureInfo.InvariantCulture),
            ["<list>"] = string.Join('\n', realized.Select(x => Line(new PlannedMovementLine(x.Id, x.Name, x.Value, x.Date, true), currency, withMarker: false))),
            // for the bell: which movements to open, in the order of the list
            ["<account_id>"] = accountId.ToString(),
            ["<movement_ids>"] = string.Join(',', realized.Select(x => x.Id)),
        };
        var digest = Digest(realized.Select(x => x.Id));
        foreach (var member in audience.MemberIds)
        {
            await SendAsync(accountId, AutoRealizedType, member, $"auto-realized:{today:yyyyMMdd}:{accountId:N}:{member:N}:{digest}", values,
                ["in_app", "email"], cancellationToken);
        }
    }

    private Task SendAsync(Guid accountId, string type, Guid recipient, string key, Dictionary<string, string> values,
        List<string> channels, CancellationToken cancellationToken)
    {
        var notice = new AccountNoticeDomainEvent
        {
            Id = accountId,
            EventName = nameof(AccountNoticeDomainEvent),
            UserId = recipient,
            Type = type,
            IdempotencyKey = key,
            Values = new Dictionary<string, string>(values),
            Trigger = "accounts.planned-movements",
            Channels = channels,
        };

        return sender.RoutedQueueSendAsync(AccountNoticeDomainEvent.Queue, notice, key, cancellationToken);
    }
}

/// <summary>What one morning run of Larito did.</summary>
public sealed record PlannedMovementsRunResult(int Realized, int Listed);

/// <summary>
/// The morning run: first realizes, through the API of the account (its actor), the planned movements set to realize
/// themselves whose day came and tells the members; then tells them what is due in the next days. An account that fails
/// does not stop the others.
/// </summary>
public sealed class PlannedMovementsRunner(IPlannedMovementQueries queries, IPlannedMovementsService movements,
    PlannedMovementNotices notices, ILogger<PlannedMovementsRunner> logger)
{
    public async Task<PlannedMovementsRunResult> RunAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var realized = 0;
        foreach (var accountId in await queries.AccountsWithDueAutoRealizeAsync(today, cancellationToken))
        {
            try
            {
                var done = await movements.RealizeDueAsync(AccountId.Load(accountId), today, cancellationToken);
                realized += done.Count;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Planned movements: realizing failed for account {AccountId}", accountId);
            }
        }

        var listed = 0;
        foreach (var accountId in await queries.AccountsWithPlannedBetweenAsync(today, today.AddDays(PlannedMovementNotices.DaysAhead),
                     cancellationToken))
        {
            try
            {
                listed += await notices.SendDueSoonAsync(accountId, today, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Planned movements: due-soon notice failed for account {AccountId}", accountId);
            }
        }

        return new PlannedMovementsRunResult(realized, listed);
    }

    /// <summary>The next moment at <paramref name="at"/> (UTC) strictly after <paramref name="now"/>.</summary>
    public static DateTime NextRun(DateTime now, TimeOnly at)
    {
        var run = DateOnly.FromDateTime(now).ToDateTime(at, DateTimeKind.Utc);
        return run > now ? run : run.AddDays(1);
    }
}
