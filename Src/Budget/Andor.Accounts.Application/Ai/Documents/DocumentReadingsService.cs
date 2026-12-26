using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Import;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Contracts.FinancialMovements.Import;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Ai.Documents;

/// <summary><paramref name="Calls"/>: every call made, a second try included.</summary>
public sealed record DocumentReadResult(ExtractionStatus Status, DocumentContent? Content, IReadOnlyList<AiCall> Calls);

public sealed record DocumentDetailResult(ExtractionStatus Status, IReadOnlyList<DocumentFact> Facts, IReadOnlyList<AiCall> Calls);

/// <summary>Reads a whole document into <see cref="DocumentContent"/>, without knowing the account.</summary>
public interface IDocumentReader
{
    bool IsConfigured { get; }

    Task<DocumentReadResult> ReadAsync(DocumentFile file, CancellationToken cancellationToken);

    /// <summary>Reads again only what answers the question.</summary>
    Task<DocumentDetailResult> ReadDetailAsync(DocumentFile file, string question, CancellationToken cancellationToken);
}

/// <summary>The readings of a person in an account: every query has both.</summary>
public interface IDocumentReadingRepository
{
    Task<DocumentReading?> GetAsync(Guid accountId, Guid userId, Guid readingId, DateTime utcNow, CancellationToken cancellationToken);

    Task<DocumentReading?> FindByHashAsync(Guid accountId, Guid userId, string fileHash, DateTime utcNow, CancellationToken cancellationToken);

    void Add(DocumentReading reading);

    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Deletes the reading, unless a conversation still uses it.</summary>
    Task DeleteUnusedAsync(Guid accountId, Guid userId, Guid readingId, CancellationToken cancellationToken);

    /// <summary>Deletes up to <paramref name="take"/> expired readings; returns how many.</summary>
    Task<int> DeleteExpiredAsync(DateTime utcNow, int take, CancellationToken cancellationToken);
}

/// <summary>A proposal, or what is missing for one.</summary>
public sealed record MovementProposal(MovementProposalOutput? Output, IReadOnlyList<string> Missing, IReadOnlyList<string> LinesWithoutSubCategory);

/// <summary>The documents a person sends to Larito (or Claude reads for them): read once, then used as JSON.</summary>
public interface IDocumentReadingsService
{
    /// <summary>Reads a file, or returns the kept reading of the same file. The file is not kept.</summary>
    Task<ApplicationResult<DocumentReadingOutput?>> ReadAsync(AccountId accountId, ApplicationUser user, DocumentFile file,
        CancellationToken cancellationToken);

    /// <summary>Adds to the reading what the same file says about <paramref name="question"/>.</summary>
    Task<ApplicationResult<DocumentReadingOutput?>> ReadDetailAsync(AccountId accountId, ApplicationUser user, Guid readingId, DocumentFile file,
        string question, CancellationToken cancellationToken);

    /// <summary>Keeps a document the person's own Claude read. No AI call, no credits.</summary>
    Task<ApplicationResult<DocumentReading?>> SubmitAsync(AccountId accountId, Guid userId, string fileName, DocumentContent content,
        CancellationToken cancellationToken);

    /// <summary>The kept reading of the person; null when it does not exist, expired or is someone else's.</summary>
    Task<DocumentReading?> FindAsync(AccountId accountId, Guid userId, Guid readingId, CancellationToken cancellationToken);

    Task<DocumentReadingOutput> OutputAsync(DocumentReading reading, bool fromCache, CancellationToken cancellationToken);

    /// <summary>Builds and keeps the movements to propose; nothing is saved as a movement.</summary>
    Task<MovementProposal> ProposeAsync(AccountId accountId, DocumentReading reading, MovementChoices choices, CancellationToken cancellationToken);

    /// <summary>The last proposal again, without the rules the person ignores this time.</summary>
    Task<ApplicationResult<MovementProposalOutput?>> ProposeAgainAsync(AccountId accountId, Guid userId, Guid readingId,
        IReadOnlyList<Guid> ignoreRuleIds, CancellationToken cancellationToken);

    /// <summary>Saves the proposal the person confirmed. Confirming it again gives the same movements, never new ones.</summary>
    Task<ApplicationResult<ImportResultOutput?>> ConfirmAsync(AccountId accountId, ApplicationUser user, Guid readingId, Guid proposalId,
        CancellationToken cancellationToken);
}

public sealed class DocumentReadingsService(
    IDocumentReader reader,
    IDocumentReadingRepository readings,
    IDocumentRuleRepository rules,
    IExtractionContexts contexts,
    IAccountQueriesRepository accounts,
    IMovementHistoryLookup history,
    IAiMeter meter,
    Akka.Hosting.ActorRegistry actorRegistry,
    TimeProvider clock) : IDocumentReadingsService
{
    public const int MaxQuestion = 300;

    /// <summary>A movement this close with the same value is likely the same one.</summary>
    private const int SameValueDays = 7;

    /// <summary>A movement of the same supplier this close may be the planned one of this bill.</summary>
    private const int SameNameDays = 20;
    private const int MaxDuplicates = 5;

    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;

    private static ApplicationResult<T?> Fail<T>(ErrorModel error) where T : class => ApplicationResult<T?>.Failure([error]);

    private static ApplicationResult<T?> Done<T>(T data) where T : class => ApplicationResult<T?>.Success().SetData(data);

    private static string HashOf(byte[] content) => Convert.ToHexString(SHA256.HashData(content));

    /// <summary>Why the file cannot be read; null when it can.</summary>
    private static ErrorModel? Refused(DocumentFile file)
    {
        if (file.Content.Length is 0 or > (int)AiDraftService.MaxSizeBytes || !AiDraftService.AllowedContentTypes.Contains(file.ContentType))
        {
            return AccountErrors.AiFileInvalid();
        }

        return AiDraftService.CountPdfPages(file.Content) > AiDraftService.MaxPages ? AccountErrors.AiTooManyPages() : null;
    }

    private Task<Account?> AccountAsync(AccountId accountId, CancellationToken cancellationToken)
        => accounts.GetPartialAsync(accountId, AccountParts.Currency, cancellationToken);

    public async Task<ApplicationResult<DocumentReadingOutput?>> ReadAsync(AccountId accountId, ApplicationUser user, DocumentFile file,
        CancellationToken cancellationToken)
    {
        if (Refused(file) is { } refused)
        {
            return Fail<DocumentReadingOutput>(refused);
        }

        if (!reader.IsConfigured)
        {
            return Fail<DocumentReadingOutput>(AccountErrors.AiNotConfigured());
        }

        if (await AccountAsync(accountId, cancellationToken) is not { } account)
        {
            return Fail<DocumentReadingOutput>(AccountErrors.AccountNotFound());
        }

        var hash = HashOf(file.Content);
        if (await readings.FindByHashAsync(accountId.Value, user.UserId, hash, UtcNow, cancellationToken) is { } kept)
        {
            return Done(await OutputAsync(kept, true, cancellationToken));
        }

        var balance = await meter.BalanceAsync(account.BillingOwnerUserId, cancellationToken);
        if (!balance.HasCredits)
        {
            return Fail<DocumentReadingOutput>(AccountErrors.AiNoCredits(balance.RenewsOn));
        }

        var read = await reader.ReadAsync(file, cancellationToken);
        var content = read.Content is null ? null : DocumentContents.Clean(read.Content);
        var usable = read.Status == ExtractionStatus.Ok && content is not null && !DocumentContents.IsUnreadable(content);
        await meter.RecordAsync(new AiUse(accountId.Value, account.BillingOwnerUserId, user.UserId, AiUsageKinds.ChatDocument), read.Calls, usable);
        if (!usable)
        {
            return Fail<DocumentReadingOutput>(read.Status == ExtractionStatus.Ok ? AccountErrors.AiUnreadable() : AccountErrors.AiUnavailable());
        }

        var reading = Keep(accountId, user.UserId, hash, file.FileName, DocumentReadingSources.Larito, content!);
        await readings.SaveChangesAsync(cancellationToken);
        return Done(await OutputAsync(reading, false, cancellationToken));
    }

    /// <summary>What the reading says, plus what the code found wrong in it.</summary>
    private sealed record KeptContent(DocumentContent Content, IReadOnlyList<string> Problems)
    {
        public string ToJson() => JsonSerializer.Serialize(this, DocumentContents.Json);

        public static KeptContent Of(DocumentReading reading)
            => JsonSerializer.Deserialize<KeptContent>(reading.ReadingJson, DocumentContents.Json) ?? new KeptContent(new DocumentContent(), []);
    }

    /// <summary>The content of a kept reading.</summary>
    public static DocumentContent ContentOf(DocumentReading reading) => KeptContent.Of(reading).Content;

    private DocumentReading Keep(AccountId accountId, Guid userId, string hash, string fileName, string source, DocumentContent content)
    {
        var problems = DocumentContents.Problems(content);
        var reading = DocumentReading.New(accountId.Value, userId, hash, fileName, source,
            new KeptContent(DocumentContents.Settle(content, problems), problems).ToJson(), UtcNow);
        readings.Add(reading);
        return reading;
    }

    public async Task<ApplicationResult<DocumentReadingOutput?>> ReadDetailAsync(AccountId accountId, ApplicationUser user, Guid readingId,
        DocumentFile file, string question, CancellationToken cancellationToken)
    {
        if (Refused(file) is { } refused)
        {
            return Fail<DocumentReadingOutput>(refused);
        }

        var reading = await FindAsync(accountId, user.UserId, readingId, cancellationToken);
        if (reading is null || string.IsNullOrWhiteSpace(question) || await AccountAsync(accountId, cancellationToken) is not { } account)
        {
            return Fail<DocumentReadingOutput>(AccountErrors.DocumentReadingNotFound());
        }

        if (HashOf(file.Content) != reading.FileHash)
        {
            return Fail<DocumentReadingOutput>(AccountErrors.DocumentIsAnother());
        }

        var balance = await meter.BalanceAsync(account.BillingOwnerUserId, cancellationToken);
        if (!balance.HasCredits)
        {
            return Fail<DocumentReadingOutput>(AccountErrors.AiNoCredits(balance.RenewsOn));
        }

        var asked = question.Trim();
        var detail = await reader.ReadDetailAsync(file, asked.Length > MaxQuestion ? asked[..MaxQuestion] : asked, cancellationToken);
        await meter.RecordAsync(new AiUse(accountId.Value, account.BillingOwnerUserId, user.UserId, AiUsageKinds.ChatDocument), detail.Calls,
            detail.Status == ExtractionStatus.Ok);
        if (detail.Status != ExtractionStatus.Ok)
        {
            return Fail<DocumentReadingOutput>(AccountErrors.AiUnavailable());
        }

        var kept = KeptContent.Of(reading);
        // the newest facts first: when the list is full, the older ones make room
        var facts = detail.Facts.Concat(kept.Content.Facts.Where(f => detail.Facts.All(d => d.Label != f.Label))).ToList();
        reading.Replace((kept with { Content = DocumentContents.Clean(kept.Content with { Facts = facts }) }).ToJson());
        await readings.SaveChangesAsync(cancellationToken);
        return Done(await OutputAsync(reading, false, cancellationToken));
    }

    public async Task<ApplicationResult<DocumentReading?>> SubmitAsync(AccountId accountId, Guid userId, string fileName, DocumentContent content,
        CancellationToken cancellationToken)
    {
        var clean = DocumentContents.Clean(content);
        if (DocumentContents.IsUnreadable(clean))
        {
            return Fail<DocumentReading>(AccountErrors.AiUnreadable());
        }

        var hash = HashOf(Encoding.UTF8.GetBytes(DocumentContents.Write(clean)));
        if (await readings.FindByHashAsync(accountId.Value, userId, hash, UtcNow, cancellationToken) is { } kept)
        {
            return Done(kept);
        }

        var reading = Keep(accountId, userId, hash, string.IsNullOrWhiteSpace(fileName) ? "document" : fileName, DocumentReadingSources.Claude, clean);
        await readings.SaveChangesAsync(cancellationToken);
        return Done(reading);
    }

    public Task<DocumentReading?> FindAsync(AccountId accountId, Guid userId, Guid readingId, CancellationToken cancellationToken)
        => readings.GetAsync(accountId.Value, userId, readingId, UtcNow, cancellationToken);

    public async Task<DocumentReadingOutput> OutputAsync(DocumentReading reading, bool fromCache, CancellationToken cancellationToken)
    {
        var kept = KeptContent.Of(reading);
        var active = DocumentRules.For(await rules.ListAsync(reading.AccountId, cancellationToken), kept.Content.Issuer.Name,
            kept.Content.Issuer.TaxId, kept.Content.IsPayslip());
        return new DocumentReadingOutput(reading.Id, reading.FileName, kept.Content.DocumentType, kept.Content.Issuer.Name, kept.Content.Total,
            kept.Content.Currency, DateTime.SpecifyKind(reading.ExpiresAt, DateTimeKind.Utc), fromCache, kept.Problems,
            [.. active.Select(DocumentRules.Output)]);
    }

    private static string KeyOf(Guid proposalId) => $"reading-proposal:{proposalId:N}";

    public async Task<MovementProposal> ProposeAsync(AccountId accountId, DocumentReading reading, MovementChoices choices,
        CancellationToken cancellationToken)
    {
        var account = await AccountAsync(accountId, cancellationToken);
        var kept = KeptContent.Of(reading);
        if (account is null || kept.Content.DocumentType == DocumentContents.Statement)
        {
            return new MovementProposal(null, ["statement_goes_to_import"], []);
        }

        var context = await contexts.GetAsync(accountId, account.Currency.Iso, DateOnly.FromDateTime(UtcNow), cancellationToken);
        var result = MovementProposals.Build(kept.Content, choices, await rules.ListAsync(accountId.Value, cancellationToken), context);
        if (result.Missing.Count > 0)
        {
            return new MovementProposal(null, result.Missing, result.LinesWithoutSubCategory);
        }

        var draft = result.Built.Draft;
        var saved = reading.ProposalId is { } last && await history.ImportResultAsync(accountId.Value, KeyOf(last), cancellationToken) is not null;
        var proposalId = reading.Propose(JsonSerializer.Serialize(new StoredProposal(draft, choices), DocumentContents.Json), saved);
        await readings.SaveChangesAsync(cancellationToken);
        return new MovementProposal(new MovementProposalOutput(reading.Id, proposalId, reading.FileName, draft, MovementProposals.Rows(draft).Count,
            result.Ruled.Rules, choices.IgnoreRuleIds, [.. kept.Problems.Concat(result.Built.WarningCodes).Distinct()],
            await DuplicatesAsync(accountId, draft.Name!, DateOnly.FromDateTime(draft.Date!.Value), draft.Value!.Value, cancellationToken)), [], []);
    }

    /// <summary>Movements that may be this one: the same value in the same days, or the same supplier around the date.</summary>
    private async Task<IReadOnlyList<MovementDuplicateOutput>> DuplicatesAsync(AccountId accountId, string name, DateOnly date, decimal value,
        CancellationToken cancellationToken)
        => [.. (await history.BetweenAsync(accountId.Value, date.AddDays(-SameNameDays), date.AddDays(SameNameDays), cancellationToken))
            .Where(m => DocumentNames.SameSupplier(m.Name, name) ||
                        (m.Value == value && Math.Abs(m.Date.DayNumber - date.DayNumber) <= SameValueDays))
            .OrderByDescending(m => m.Value == value).ThenBy(m => Math.Abs(m.Date.DayNumber - date.DayNumber))
            .Take(MaxDuplicates)
            .Select(m => new MovementDuplicateOutput(m.Id, m.Name, m.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), m.Value))];

    private static StoredProposal? Stored(DocumentReading reading)
        => reading.ProposalJson is { } json ? JsonSerializer.Deserialize<StoredProposal>(json, DocumentContents.Json) : null;

    public async Task<ApplicationResult<MovementProposalOutput?>> ProposeAgainAsync(AccountId accountId, Guid userId, Guid readingId,
        IReadOnlyList<Guid> ignoreRuleIds, CancellationToken cancellationToken)
    {
        var reading = await FindAsync(accountId, userId, readingId, cancellationToken);
        if (reading is null || Stored(reading) is not { } stored)
        {
            return Fail<MovementProposalOutput>(AccountErrors.DocumentReadingNotFound());
        }

        var again = await ProposeAsync(accountId, reading, stored.Choices with { IgnoreRuleIds = [.. ignoreRuleIds.Distinct()] }, cancellationToken);
        return again.Output is { } output ? Done(output) : Fail<MovementProposalOutput>(AccountErrors.MovementProposalIncomplete());
    }

    public async Task<ApplicationResult<ImportResultOutput?>> ConfirmAsync(AccountId accountId, ApplicationUser user, Guid readingId,
        Guid proposalId, CancellationToken cancellationToken)
    {
        var reading = await FindAsync(accountId, user.UserId, readingId, cancellationToken);
        if (reading is null)
        {
            return Fail<ImportResultOutput>(AccountErrors.DocumentReadingNotFound());
        }

        if (reading.ProposalId != proposalId || Stored(reading) is not { } stored)
        {
            return Fail<ImportResultOutput>(AccountErrors.MovementProposalChanged());
        }

        // the proposal id is the key: two clicks, or two tabs, save once
        var rows = MovementProposals.Rows(stored.Draft);
        var command = new ImportFinancialMovementsCommand(accountId, KeyOf(proposalId), reading.FileName,
            [.. rows.Select((row, i) => new ImportRowData(i + 1, rows.Count > 1 ? row with { PayslipId = proposalId } : row))], user, cancellationToken)
        {
            Origin = MovementOrigin.PdfImportAi,
            AnnounceImport = false,
        };
        var manager = await actorRegistry.GetAsync<Actors.AccountManagerActor>(cancellationToken);
        var (result, output) = await manager.Ask<(DomainResult, ImportResultOutput?)>(command, TimeSpan.FromMinutes(1), cancellationToken);
        if (output is { Errors.Count: > 0 })
        {
            return ApplicationResult<ImportResultOutput?>.Success().SetData(output)
                .AddError(AccountErrors.ImportRowsInvalid(output.Errors.Select(e => e.Line).Distinct().Count()));
        }

        if (result.IsFailure || output is null)
        {
            var response = ApplicationResult<ImportResultOutput?>.Success();
            await HandleAccountResult.HandleResultAccount(result, response);
            return response;
        }

        return Done(output);
    }
}
