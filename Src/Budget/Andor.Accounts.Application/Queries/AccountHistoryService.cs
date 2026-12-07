using System.Globalization;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.Members;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Queries;

/// <summary>A movement event with what the history needs of its movement (null when purged).</summary>
public sealed record MovementHistoryRow(FinancialMovementEvent Event, string? Name, decimal? Value, DateTime? Date, bool StillDeleted);

public interface IAccountHistoryQueries
{
    /// <summary>Newest first, from <paramref name="since"/>, before the cursor; <paramref name="kinds"/> null = every kind.</summary>
    Task<List<AccountEvent>> AccountEventsAsync(Guid accountId, DateTime since, IReadOnlyCollection<string>? kinds, Guid? actor,
        (DateTime At, Guid Id)? before, int take, CancellationToken cancellationToken);

    /// <summary>
    /// Created/edited/deleted/restored movement events, newest first; movements created by an import are left out (the
    /// import is one account event).
    /// </summary>
    Task<List<MovementHistoryRow>> MovementEventsAsync(Guid accountId, DateTime since, Guid? actor, (DateTime At, Guid Id)? before, int take,
        CancellationToken cancellationToken);

    Task<int> CountSinceAsync(Guid accountId, DateTime since, bool withMovements, CancellationToken cancellationToken);

    Task<string?> CurrencyAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>Deletes account events older than <paramref name="before"/> (and the "deleted" movement events kept after the purge).</summary>
    Task<int> PurgeAsync(DateTime before, CancellationToken cancellationToken);
}

public interface IAccountHistoryService
{
    Task<ApplicationResult<AccountHistoryOutput?>> GetAsync(Guid accountId, string? kind, Guid? memberId, string? before, int take,
        string? language, CancellationToken cancellationToken);
}

/// <summary>
/// The account's timeline (spec configuracoes-conta §2): <see cref="AccountEvent"/> + <see cref="FinancialMovementEvent"/>,
/// last 12 months, stable cursor pagination (<c>occurredAt|id</c>), texts built here in pt-BR/en/es.
/// </summary>
public sealed class AccountHistoryService(
    IAccountHistoryQueries queries,
    IMemberPermissions permissions,
    IMemberProfileRepository profiles,
    ICurrentUserService currentUser) : IAccountHistoryService
{
    public static (DateTime At, Guid Id)? ParseCursor(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return null;
        }

        var parts = cursor.Split('|');
        return parts.Length == 2 && long.TryParse(parts[0], out var ticks) && Guid.TryParse(parts[1], out var id)
            ? (new DateTime(ticks, DateTimeKind.Utc), id)
            : null;
    }

    private static string Cursor(DateTime at, Guid id) => $"{at.Ticks}|{id}";

    private const string Movements = "movements";

    public async Task<ApplicationResult<AccountHistoryOutput?>> GetAsync(Guid accountId, string? kind, Guid? memberId, string? before, int take,
        string? language, CancellationToken cancellationToken)
    {
        var me = currentUser.GetCurrentUser().UserId;
        var seesMovements = await permissions.HasAsync(accountId, me, AccountPermissions.Transactions.View, cancellationToken);
        var canRestore = await permissions.HasAsync(accountId, me, AccountPermissions.Transactions.Delete, cancellationToken);
        take = Math.Clamp(take, 1, 100);
        var now = DateTime.UtcNow;
        var since = now.AddMonths(-AccountEvent.RetentionMonths);
        var cursor = ParseCursor(before);
        var lang = HistoryTexts.Language(language);

        kind = kind?.ToLowerInvariant();
        var accountKinds = AccountKindsOf(kind, seesMovements);
        var withMovementEvents = seesMovements && kind is null or "" or "all" or Movements;

        var accountEvents = accountKinds is { Count: 0 }
            ? []
            : await queries.AccountEventsAsync(accountId, since, accountKinds, memberId, cursor, take + 1, cancellationToken);
        var movementEvents = withMovementEvents
            ? await queries.MovementEventsAsync(accountId, since, memberId, cursor, take + 1, cancellationToken)
            : [];

        var merged = accountEvents.Select(e => (At: e.OccurredAt, e.Id, Account: (AccountEvent?)e, Movement: (MovementHistoryRow?)null))
            .Concat(movementEvents.Select(m => (At: m.Event.OccurredAt, m.Event.Id, Account: (AccountEvent?)null, Movement: (MovementHistoryRow?)m)))
            .OrderByDescending(x => x.At).ThenByDescending(x => x.Id)
            .Take(take + 1)
            .ToList();
        var page = merged.Take(take).ToList();
        var next = merged.Count > take ? Cursor(page[^1].At, page[^1].Id) : null;

        var names = await profiles.GetManyAsync(PeopleIn(page.Select(x => (x.Account, x.Movement))), cancellationToken);
        HistoryActorOutput? Actor(Guid? id) => id is { } user
            ? new HistoryActorOutput(user.ToString(), names.GetValueOrDefault(user)?.Name ?? MemberProfile.Unknown,
                names.GetValueOrDefault(user)?.Initials ?? "M")
            : null;
        string? TargetName(AccountEvent e) => e.RefType == "user" && e.RefId is { } target ? names.GetValueOrDefault(target)?.Name : null;
        var currency = await queries.CurrencyAsync(accountId, cancellationToken);

        var items = page.Select(x => x.Account is { } e
                ? FromAccount(e, Actor(e.ActorUserId), TargetName(e), lang)
                : FromMovement(x.Movement!, Actor(x.Movement!.Event.ActorUserId), canRestore, now, currency, lang))
            .ToList();

        var last30 = await queries.CountSinceAsync(accountId, now.AddDays(-30), seesMovements, cancellationToken);
        return ApplicationResult<AccountHistoryOutput?>.Success(Data: new AccountHistoryOutput(items, next, last30));
    }

    /// <summary>The kinds of account events of a filter; null reads all of them.</summary>
    private static IReadOnlyCollection<string>? AccountKindsOf(string? kind, bool seesMovements) => kind switch
    {
        "account" => [AccountEventKinds.Account],
        "members" => [AccountEventKinds.Members],
        "categories" => [AccountEventKinds.Categories],
        Movements => seesMovements ? [AccountEventKinds.Import] : [],
        _ => seesMovements ? null : [AccountEventKinds.Account, AccountEventKinds.Members, AccountEventKinds.Categories],
    };

    /// <summary>Who acted, and who was acted on, in a page of the timeline.</summary>
    private static List<Guid> PeopleIn(IEnumerable<(AccountEvent? Account, MovementHistoryRow? Movement)> page)
    {
        var rows = page.ToList();
        return rows.Select(x => x.Account?.ActorUserId ?? x.Movement?.Event.ActorUserId)
            .Concat(rows.Where(x => x.Account?.RefType == "user").Select(x => x.Account?.RefId))
            .OfType<Guid>().Distinct().ToList();
    }

    private static (string Text, string? Meta) Describe(AccountEvent e, string? targetName, string lang)
    {
        if (e.Kind == AccountEventKinds.Import)
        {
            var parts = (e.Meta ?? "0|0").Split('|');
            var count = int.TryParse(parts[0], out var c) ? c : 0;
            var skipped = parts.Length > 1 && int.TryParse(parts[1], out var s) ? s : 0;
            return (HistoryTexts.Import(lang, count, e.Subject ?? string.Empty),
                skipped > 0 ? $"{e.Subject} · {HistoryTexts.Skipped(lang, skipped)}" : e.Subject);
        }

        var text = HistoryTexts.Account(lang, e.Action, e.Subject, targetName);
        if (e.Kind != AccountEventKinds.Members)
        {
            return (text, e.Meta);
        }

        if (e.Action == AccountEventActions.Invited)
        {
            return (text, HistoryTexts.PendingInvite(lang, e.Meta));
        }

        return (text, e.Meta is { } role ? HistoryTexts.Role(lang, role) : null);
    }

    private static AccountHistoryItemOutput FromAccount(AccountEvent e, HistoryActorOutput? actor, string? targetName, string lang)
    {
        var icon = e.Kind switch
        {
            AccountEventKinds.Members => "members",
            AccountEventKinds.Categories => "categories",
            AccountEventKinds.Import => "import",
            _ => "account",
        };
        var (text, meta) = Describe(e, targetName, lang);

        var diffs = e.Diffs
            .Select(d => d.Field == "role"
                ? new HistoryDiffOutput(d.Field, HistoryTexts.Role(lang, d.From), HistoryTexts.Role(lang, d.To))
                : new HistoryDiffOutput(d.Field, d.From, d.To))
            .ToList();
        var kind = e.Kind == AccountEventKinds.Import ? Movements : e.Kind;
        return new AccountHistoryItemOutput(e.Id.ToString(), "account", e.OccurredAt, actor, kind, e.Action, icon, text, diffs, meta,
            e.RefType is { } type && e.RefId is { } id ? new HistoryRefOutput(type, id.ToString()) : null, false, null);
    }

    private static AccountHistoryItemOutput FromMovement(MovementHistoryRow row, HistoryActorOutput? actor, bool canRestore, DateTime now,
        string? currency, string lang)
    {
        var e = row.Event;
        var name = row.Name ?? e.Before?.Name ?? "?";
        var value = row.Value ?? e.Before?.Value;
        var amount = value is { } v ? HistoryTexts.Money(lang, v, currency) : null;
        var action = e.Action.ToString().ToLowerInvariant();
        var restoreUntil = e.Action == MovementEventAction.Deleted ? e.OccurredAt.AddDays(FinancialMovement.TrashDays) : (DateTime?)null;
        var restorable = canRestore && e.Action == MovementEventAction.Deleted && row.StillDeleted && restoreUntil > now;
        var date = row.Date ?? e.Before?.Date;
        // the creation of a card cash advance names the card ("lançou um saque no cartão Nubank (R$ 500,00)")
        var diffs = e.Action == MovementEventAction.Created ? e.Diffs : [];
        var text = diffs.Any(d => d is { Field: "type", To: "transfer" })
            ? HistoryTexts.CardCashAdvance(lang, diffs.FirstOrDefault(d => d.Field == "paymentMethod")?.To ?? name, amount)
            : HistoryTexts.Movement(lang, e.Action, name, amount);
        return new AccountHistoryItemOutput(e.Id.ToString(), "movement", e.OccurredAt, actor, "movements", action,
            e.Action == MovementEventAction.Deleted ? "deleted" : "movement",
            text,
            e.Action == MovementEventAction.Edited
                ? e.Diffs.Select(d => new HistoryDiffOutput(d.Field, d.From, d.To)).ToList()
                : [],
            restorable ? HistoryTexts.Restorable(lang) : null,
            new HistoryRefOutput("movement", e.FinancialMovementId.ToString())
            {
                Date = date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            },
            restorable,
            restorable ? restoreUntil : null);
    }
}

/// <summary>The sentences of the history (after the actor's name) in pt-BR, en and es.</summary>
public static class HistoryTexts
{
    public static string Language(string? acceptLanguage)
    {
        var tag = (acceptLanguage ?? string.Empty).Split(',')[0].Trim().ToLowerInvariant();
        if (tag.StartsWith("en", StringComparison.Ordinal))
        {
            return "en";
        }

        return tag.StartsWith("es", StringComparison.Ordinal) ? "es" : "pt";
    }

    private static string Pick(string lang, string pt, string en, string es) => lang switch
    {
        "en" => en,
        "es" => es,
        _ => pt,
    };

    public static string Money(string lang, decimal value, string? currency)
    {
        var culture = CultureInfo.GetCultureInfo(Pick(lang, "pt-BR", "en-GB", "es-ES"));
        var symbol = currency switch
        {
            "EUR" => "€",
            "USD" => "US$",
            "BRL" => "R$",
            null => string.Empty,
            _ => currency,
        };
        return $"{symbol} {value.ToString("N2", culture)}".Trim();
    }

    public static string Role(string lang, string? role) => role?.ToLowerInvariant() switch
    {
        "owner" => Pick(lang, "Dono", "Owner", "Dueño"),
        "editor" => Pick(lang, "Editor", "Editor", "Editor"),
        "viewer" => Pick(lang, "Leitor", "Viewer", "Lector"),
        _ => role ?? string.Empty,
    };

    public static string PendingInvite(string lang, string? role)
        => Pick(lang, "Convite pendente · expira em 7 dias", "Pending invite · expires in 7 days", "Invitación pendiente · expira en 7 días") +
           (role is null ? string.Empty : $" · {Role(lang, role)}");

    public static string Skipped(string lang, int n)
        => Pick(lang, $"{n} linhas ignoradas", $"{n} rows skipped", $"{n} filas ignoradas");

    public static string Restorable(string lang)
        => Pick(lang, "restaurável por 30 dias", "can be restored for 30 days", "restaurable por 30 días");

    public static string Import(string lang, int count, string file)
        => Pick(lang, $"importou {count} movimentos de {file}", $"imported {count} movements from {file}",
            $"importó {count} movimientos de {file}");

    public static string Movement(string lang, MovementEventAction action, string name, string? amount)
    {
        var tail = amount is null ? $"\"{name}\"" : $"\"{name}\" ({amount})";
        return action switch
        {
            MovementEventAction.Created => Pick(lang, $"lançou o movimento {tail}", $"added the movement {tail}", $"registró el movimiento {tail}"),
            MovementEventAction.Edited => Pick(lang, $"editou o movimento {tail}", $"edited the movement {tail}", $"editó el movimiento {tail}"),
            MovementEventAction.Deleted => Pick(lang, $"excluiu o movimento {tail}", $"deleted the movement {tail}", $"eliminó el movimiento {tail}"),
            _ => Pick(lang, $"restaurou o movimento {tail}", $"restored the movement {tail}", $"restauró el movimiento {tail}"),
        };
    }

    public static string CardCashAdvance(string lang, string card, string? amount)
    {
        var tail = amount is null ? card : $"{card} ({amount})";
        return Pick(lang, $"lançou um saque no cartão {tail}", $"added a cash advance on the card {tail}",
            $"registró un retiro de efectivo con la tarjeta {tail}");
    }

    public static string Account(string lang, string action, string? subject, string? target)
    {
        var s = subject ?? string.Empty;
        var t = target ?? Pick(lang, "um membro", "a member", "un miembro");
        string Item(string pt, string en, string es) => Pick(lang, $"{pt} \"{s}\"", $"{en} \"{s}\"", $"{es} \"{s}\"");
        return action switch
        {
            AccountEventActions.Created => Pick(lang, "criou a conta", "created the account", "creó la cuenta"),
            AccountEventActions.Updated => Pick(lang, "alterou os dados da conta", "changed the account details", "cambió los datos de la cuenta"),
            AccountEventActions.Invited => Pick(lang, $"convidou {s}", $"invited {s}", $"invitó a {s}"),
            AccountEventActions.InviteAccepted => Pick(lang, "aceitou o convite e entrou na conta", "accepted the invite and joined",
                "aceptó la invitación y entró en la cuenta"),
            AccountEventActions.InviteDeclined => Pick(lang, "recusou o convite", "declined the invite", "rechazó la invitación"),
            AccountEventActions.InviteCancelled => Pick(lang, $"cancelou o convite de {s}", $"cancelled the invite of {s}",
                $"canceló la invitación de {s}"),
            AccountEventActions.InviteResent => Pick(lang, $"reenviou o convite de {s}", $"resent the invite of {s}",
                $"reenvió la invitación de {s}"),
            AccountEventActions.RoleChanged => Pick(lang, $"mudou o papel de {t}", $"changed the role of {t}", $"cambió el rol de {t}"),
            AccountEventActions.Removed => Pick(lang, $"removeu {t} da conta", $"removed {t} from the account", $"quitó a {t} de la cuenta"),
            AccountEventActions.Left => Pick(lang, "saiu da conta", "left the account", "salió de la cuenta"),
            AccountEventActions.Added => Pick(lang, $"adicionou {t} à conta", $"added {t} to the account", $"agregó a {t} a la cuenta"),
            "category_created" => Item("criou a categoria", "created the category", "creó la categoría"),
            "category_updated" => Item("editou a categoria", "edited the category", "editó la categoría"),
            "category_deleted" => Item("excluiu a categoria", "deleted the category", "eliminó la categoría"),
            "category_activated" => Item("ativou a categoria", "activated the category", "activó la categoría"),
            "category_deactivated" => Item("desativou a categoria", "deactivated the category", "desactivó la categoría"),
            "subcategory_created" => Item("criou a subcategoria", "created the subcategory", "creó la subcategoría"),
            "subcategory_updated" => Item("editou a subcategoria", "edited the subcategory", "editó la subcategoría"),
            "subcategory_deleted" => Item("excluiu a subcategoria", "deleted the subcategory", "eliminó la subcategoría"),
            "subcategory_activated" => Item("ativou a subcategoria", "activated the subcategory", "activó la subcategoría"),
            "subcategory_deactivated" => Item("desativou a subcategoria", "deactivated the subcategory", "desactivó la subcategoría"),
            "payment_method_created" => Item("criou a forma de pagamento", "created the payment method", "creó la forma de pago"),
            "payment_method_updated" => Item("editou a forma de pagamento", "edited the payment method", "editó la forma de pago"),
            "payment_method_deleted" => Item("excluiu a forma de pagamento", "deleted the payment method", "eliminó la forma de pago"),
            "payment_method_activated" => Item("ativou a forma de pagamento", "activated the payment method", "activó la forma de pago"),
            "payment_method_deactivated" => Item("desativou a forma de pagamento", "deactivated the payment method", "desactivó la forma de pago"),
            _ => action,
        };
    }
}
