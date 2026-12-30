using System.Diagnostics;
using Akka.Actor;
using Andor.Foundation.Domain.ValuesObjects;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Contracts.Results;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Application.Ai;

/// <summary>Persistence of drafts and usage (not part of the Account aggregate: a draft is never a movement).</summary>
public interface IAiDraftRepository
{
    Task<AiDraft?> GetAsync(Guid accountId, Guid draftId, CancellationToken cancellationToken);

    Task<AiDraft?> FindByHashAsync(Guid accountId, string fileHash, DateTime utcNow, CancellationToken cancellationToken);

    Task<IReadOnlyList<AiDraft>> ExpiredAsync(DateTime utcNow, int take, CancellationToken cancellationToken);

    void Add(AiDraft draft);

    void Remove(AiDraft draft);

    /// <summary>Up to <paramref name="take"/> statement names of the last 12 months with their most used subcategory and method.</summary>
    Task<IReadOnlyList<KnownMerchant>> KnownMerchantsAsync(Guid accountId, DateTime since, int take, CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public interface IAiDraftService
{
    Task<ApplicationResult<AiStatusOutput?>> StatusAsync(AccountId accountId, CancellationToken cancellationToken);

    Task<ApplicationResult<AiDraftOutput?>> CreateAsync(AccountId accountId, DocumentFile file, ApplicationUser user,
        CancellationToken cancellationToken);

    /// <summary>
    /// The same draft again with the rules of the account as they are now, without <paramref name="ignoredRules"/> ("Ignorar
    /// desta vez"). No new reading.
    /// </summary>
    Task<ApplicationResult<AiDraftOutput?>> RebuildAsync(AccountId accountId, Guid draftId, IReadOnlyCollection<Guid> ignoredRules,
        CancellationToken cancellationToken);

    Task<ApplicationResult<object?>> DiscardAsync(AccountId accountId, Guid draftId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads a statement (many transactions) for the import review. Counts one AI import; nothing is stored: the rows go
    /// to the spreadsheet preview and are saved by the import.
    /// </summary>
    Task<ApplicationResult<StatementReading?>> ReadStatementAsync(AccountId accountId, DocumentFile file, ApplicationUser user,
        CancellationToken cancellationToken);

    /// <summary>
    /// Saves the movement from a draft: origin <c>pdf_import_ai</c> with the file name, and the file becomes its
    /// attachment (Fatura, or Comprovante when the AI classified it so). The draft is gone afterwards.
    /// </summary>
    Task<ApplicationResult<FinancialMovementOutput?>> AddFromDraftAsync(AddFinancialMovementCommand command, Guid draftId, AttachmentKind? attachmentKind = null);

    /// <summary>
    /// Saves several movements from one draft (a payslip: the gross income and each deduction), all or nothing, with
    /// origin <c>pdf_import_ai</c>; the file becomes the attachment of the first movement.
    /// </summary>
    Task<ApplicationResult<Contracts.FinancialMovements.Import.ImportResultOutput?>> AddManyFromDraftAsync(AccountId accountId, Guid draftId,
        IReadOnlyList<MovementData> rows, ApplicationUser user, CancellationToken cancellationToken,
        IReadOnlySet<int>? repeatingRows = null);
}

/// <summary>A statement read by the AI, before it is resolved against the account by the import preview.</summary>
public sealed record StatementReading(ProposedStatement Statement, string FileName, AiUsageOutput Usage);

public partial class AiDraftService(
    IDocumentExtractor extractor,
    IStatementExtractor statementExtractor,
    IAiDraftRepository drafts,
    IAttachmentStorage storage,
    IEntitlementService entitlements,
    IAiMeter meter,
    IExtractionContexts contexts,
    Documents.IDocumentRuleRepository rules,
    Interfaces.IAccountQueriesRepository accounts,
    IFinancialMovementCommandsService movements,
    Akka.Hosting.ActorRegistry actorRegistry,
    ILogger<AiDraftService> logger,
    Movements.IAttachmentQueries attachmentQueries) : IAiDraftService
{
    public const long MaxSizeBytes = 10 * 1024 * 1024;
    public const int MaxPages = 10;
    public const int MaxStatementPages = 20;

    public static readonly IReadOnlySet<string> AllowedContentTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "application/pdf", "image/jpeg", "image/png", "image/webp" };

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static ApplicationResult<T?> Fail<T>(ErrorModel error) where T : class => ApplicationResult<T?>.Failure([error]);

    private static AiUsageOutput UsageOf(AiBalance balance, int more = 0) => new(balance.Imports + more, balance.EffectiveImportLimit);

    /// <summary>Why an import cannot start: no credits, or no readings left in a plan without credits.</summary>
    private static ErrorModel? Blocked(AiBalance balance)
        => !balance.HasCredits ? AccountErrors.AiNoCredits(balance.RenewsOn)
            : balance.CanImport ? null
            : AccountErrors.AiQuota(balance.EffectiveImportLimit ?? 0);

    public async Task<ApplicationResult<AiStatusOutput?>> StatusAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, Interfaces.AccountParts.None, cancellationToken);
        if (account is null)
        {
            return Fail<AiStatusOutput>(AccountErrors.AccountNotFound());
        }

        var balance = await meter.BalanceAsync(account.BillingOwnerUserId, cancellationToken);
        return ApplicationResult<AiStatusOutput?>.Success()
            .SetData(new AiStatusOutput(extractor.IsConfigured, balance.Imports, balance.EffectiveImportLimit));
    }

    /// <summary>Counts <c>/Type /Page</c> objects; 0 when the page tree is compressed (then the API is the judge).</summary>
    public static int CountPdfPages(byte[] content)
        => PdfPage().Matches(Encoding.Latin1.GetString(content)).Count;

    [GeneratedRegex(@"/Type\s*/Page(?![a-zA-Z])")]
    private static partial Regex PdfPage();

    public async Task<ApplicationResult<AiDraftOutput?>> CreateAsync(AccountId accountId, DocumentFile file, ApplicationUser user,
        CancellationToken cancellationToken)
    {
        if (file.Content.Length == 0 || file.Content.Length > MaxSizeBytes || !AllowedContentTypes.Contains(file.ContentType))
        {
            return Fail<AiDraftOutput>(AccountErrors.AiFileInvalid());
        }

        var isPdf = string.Equals(file.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase);
        if (isPdf && CountPdfPages(file.Content) > MaxPages)
        {
            return Fail<AiDraftOutput>(AccountErrors.AiTooManyPages());
        }

        if (!extractor.IsConfigured)
        {
            return Fail<AiDraftOutput>(AccountErrors.AiNotConfigured());
        }

        var account = await accounts.GetPartialAsync(accountId, Interfaces.AccountParts.Currency, cancellationToken);
        if (account is null)
        {
            return Fail<AiDraftOutput>(AccountErrors.AccountNotFound());
        }

        var now = DateTime.UtcNow;
        var hash = Convert.ToHexString(SHA256.HashData(file.Content));
        var balance = await meter.BalanceAsync(account.BillingOwnerUserId, cancellationToken);

        // same file in 24 h: same reading, no new call, no quota; the rules are the ones of now
        if (await drafts.FindByHashAsync(accountId.Value, hash, now, cancellationToken) is { } cached)
        {
            return ApplicationResult<AiDraftOutput?>.Success()
                .SetData(await OutputOfAsync(cached, account, [], UsageOf(balance), cancellationToken));
        }

        if (Blocked(balance) is { } blocked)
        {
            return Fail<AiDraftOutput>(blocked);
        }

        var context = await contexts.GetAsync(accountId, account.Currency.Iso, DateOnly.FromDateTime(now), cancellationToken);
        var watch = Stopwatch.StartNew();
        var extraction = await extractor.ExtractAsync(file, context, cancellationToken);
        logger.LogInformation("AI extraction for account {AccountId}: {Status} in {Elapsed} ms, {Input} in / {Output} out tokens ({Model})",
            accountId.Value, extraction.Status, watch.ElapsedMilliseconds, extraction.InputTokens, extraction.OutputTokens, extraction.Model);

        var use = new AiUse(accountId.Value, account.BillingOwnerUserId, user.UserId, AiUsageKinds.DocumentRead);
        if (!extraction.IsOk)
        {
            await meter.RecordAsync(use, CallsOf(extraction.Model, extraction.InputTokens, extraction.OutputTokens), charged: false);
            return Fail<AiDraftOutput>(extraction.Status == ExtractionStatus.NotConfigured
                ? AccountErrors.AiNotConfigured()
                : AccountErrors.AiUnavailable());
        }

        var applied = Documents.DocumentRules.Apply(extraction.Proposal!, await rules.ListAsync(accountId.Value, cancellationToken), [], context);
        var built = MovementDraftBuilder.Build(applied, context);
        await meter.RecordAsync(use, CallsOf(extraction.Model, extraction.InputTokens, extraction.OutputTokens), charged: !built.IsUnreadable);
        if (built.IsUnreadable)
        {
            return Fail<AiDraftOutput>(AccountErrors.AiUnreadable());
        }

        var draftId = Guid.NewGuid();
        var blobName = $"ai-drafts/{accountId.Value}/{draftId:N}{Path.GetExtension(file.FileName)}";
        using (var stream = new MemoryStream(file.Content, false))
        {
            await storage.UploadAsync(blobName, stream, file.ContentType, cancellationToken);
        }

        drafts.Add(AiDraft.New(draftId, accountId.Value, account.BillingOwnerUserId, hash, file.FileName, file.ContentType,
            file.Content.Length, blobName, built.Draft.DocumentType, JsonSerializer.Serialize(built.Draft, Json),
            JsonSerializer.Serialize(built.WarningCodes, Json), user.UserId, now, JsonSerializer.Serialize(extraction.Proposal, Json)));
        await drafts.SaveChangesAsync(cancellationToken);

        return ApplicationResult<AiDraftOutput?>.Success().SetData(new AiDraftOutput(draftId.ToString(), Path.GetFileName(file.FileName),
            file.Content.Length, built.Draft, built.WarningCodes, UsageOf(balance, 1), false)
        {
            AppliedRules = applied.Rules,
            Question = Documents.OddItems.Question(applied.Proposal, built.Draft, context),
        });
    }

    private static IReadOnlyList<AiCall> CallsOf(string model, long input, long output)
        => input + output == 0 ? [] : [new AiCall(model, new AiTokens(input, output))];

    public async Task<ApplicationResult<AiDraftOutput?>> RebuildAsync(AccountId accountId, Guid draftId, IReadOnlyCollection<Guid> ignoredRules,
        CancellationToken cancellationToken)
    {
        var draft = await drafts.GetAsync(accountId.Value, draftId, cancellationToken);
        var account = await accounts.GetPartialAsync(accountId, Interfaces.AccountParts.Currency, cancellationToken);
        if (account is null || draft is null || draft.IsExpired(DateTime.UtcNow))
        {
            return Fail<AiDraftOutput>(AccountErrors.AiDraftNotFound());
        }

        var usage = UsageOf(await meter.BalanceAsync(account.BillingOwnerUserId, cancellationToken));
        return ApplicationResult<AiDraftOutput?>.Success().SetData(await OutputOfAsync(draft, account, ignoredRules, usage, cancellationToken));
    }

    /// <summary>A kept draft with the rules of now; one from before the proposal was kept stays as it was built.</summary>
    private async Task<AiDraftOutput> OutputOfAsync(AiDraft draft, Domain.Accounts.Account account, IReadOnlyCollection<Guid> ignoredRules,
        AiUsageOutput usage, CancellationToken cancellationToken)
    {
        if (draft.ProposalJson is not { } json || JsonSerializer.Deserialize<ProposedMovement>(json, Json) is not { } proposal)
        {
            return new AiDraftOutput(draft.Id.ToString(), draft.FileName, draft.SizeBytes,
                JsonSerializer.Deserialize<MovementDraftOutput>(draft.DraftJson, Json)!,
                JsonSerializer.Deserialize<List<string>>(draft.WarningsJson, Json) ?? [], usage, true);
        }

        var context = await contexts.GetAsync(account.Id, account.Currency.Iso, DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);
        var applied = Documents.DocumentRules.Apply(proposal, await rules.ListAsync(account.Id.Value, cancellationToken), ignoredRules, context);
        var built = MovementDraftBuilder.Build(applied, context);
        return new AiDraftOutput(draft.Id.ToString(), draft.FileName, draft.SizeBytes, built.Draft, built.WarningCodes, usage, true)
        {
            AppliedRules = applied.Rules,
            Question = Documents.OddItems.Question(applied.Proposal, built.Draft, context),
        };
    }

    public async Task<ApplicationResult<StatementReading?>> ReadStatementAsync(AccountId accountId, DocumentFile file, ApplicationUser user,
        CancellationToken cancellationToken)
    {
        if (file.Content.Length == 0 || file.Content.Length > MaxSizeBytes || !AllowedContentTypes.Contains(file.ContentType))
        {
            return Fail<StatementReading>(AccountErrors.AiFileInvalid());
        }

        var isPdf = string.Equals(file.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase);
        if (isPdf && CountPdfPages(file.Content) > MaxStatementPages)
        {
            return Fail<StatementReading>(AccountErrors.AiTooManyPages());
        }

        if (!statementExtractor.IsConfigured)
        {
            return Fail<StatementReading>(AccountErrors.AiNotConfigured());
        }

        var account = await accounts.GetPartialAsync(accountId, Interfaces.AccountParts.Currency, cancellationToken);
        if (account is null)
        {
            return Fail<StatementReading>(AccountErrors.AccountNotFound());
        }

        var now = DateTime.UtcNow;
        var balance = await meter.BalanceAsync(account.BillingOwnerUserId, cancellationToken);
        if (Blocked(balance) is { } blocked)
        {
            return Fail<StatementReading>(blocked);
        }

        var context = await contexts.GetAsync(accountId, account.Currency.Iso, DateOnly.FromDateTime(now), cancellationToken);
        var watch = Stopwatch.StartNew();
        var extraction = await statementExtractor.ExtractStatementAsync(file, context, cancellationToken);
        logger.LogInformation(
            "AI statement extraction for account {AccountId}: {Status}, {Rows} rows in {Elapsed} ms, {Input} in / {Output} out tokens ({Model})",
            accountId.Value, extraction.Status, extraction.Statement?.Rows?.Count ?? 0, watch.ElapsedMilliseconds, extraction.InputTokens,
            extraction.OutputTokens, extraction.Model);

        // like a draft: only a usable reading is charged
        var usable = extraction is { IsOk: true, Statement.Rows.Count: > 0 };
        await meter.RecordAsync(new AiUse(accountId.Value, account.BillingOwnerUserId, user.UserId, AiUsageKinds.StatementRead),
            CallsOf(extraction.Model, extraction.InputTokens, extraction.OutputTokens), usable);
        if (!extraction.IsOk)
        {
            return Fail<StatementReading>(extraction.Status == ExtractionStatus.NotConfigured
                ? AccountErrors.AiNotConfigured()
                : AccountErrors.AiUnavailable());
        }

        if (extraction.Statement!.Rows is not { Count: > 0 })
        {
            return Fail<StatementReading>(AccountErrors.AiUnreadable());
        }

        return ApplicationResult<StatementReading?>.Success().SetData(new StatementReading(extraction.Statement, Path.GetFileName(file.FileName),
            UsageOf(balance, 1)));
    }

    public async Task<ApplicationResult<object?>> DiscardAsync(AccountId accountId, Guid draftId, CancellationToken cancellationToken)
    {
        var draft = await drafts.GetAsync(accountId.Value, draftId, cancellationToken);
        if (draft is null)
        {
            return ApplicationResult<object?>.Success();
        }

        drafts.Remove(draft);
        await drafts.SaveChangesAsync(cancellationToken);
        await storage.DeleteAsync(draft.BlobName, cancellationToken);
        return ApplicationResult<object?>.Success();
    }

    public async Task<ApplicationResult<FinancialMovementOutput?>> AddFromDraftAsync(AddFinancialMovementCommand command, Guid draftId,
        AttachmentKind? attachmentKind = null)
    {
        var draft = await drafts.GetAsync(command.Id.Value, draftId, command.CancellationToken);
        if (draft is null || draft.IsExpired(DateTime.UtcNow))
        {
            return Fail<FinancialMovementOutput>(AccountErrors.AiDraftNotFound());
        }

        var created = await movements.AddAsync(command with { Origin = MovementOrigin.PdfImportAi, OriginDetail = draft.FileName });
        if (created.IsFailure || created.Data is null)
        {
            return created;
        }

        // the movement never fails because of an accessory limit: no room for the file → saved without it
        var account = await accounts.GetPartialAsync(command.Id, Interfaces.AccountParts.None, command.CancellationToken);
        var storageLimit = account is null
            ? null
            : (await entitlements.GetForBillingOwnerAsync(account.BillingOwnerUserId, command.CancellationToken))
                .EnforceableLimit(EntitlementCatalog.Limits.AttachmentsStorageMb);
        if (account is not null && storageLimit is { Max: { } maxMb })
        {
            var usedBytes = await attachmentQueries.UsedBytesAsync(account.BillingOwnerUserId, command.CancellationToken);
            if (usedBytes + draft.SizeBytes > maxMb * 1024L * 1024L)
            {
                drafts.Remove(draft);
                await drafts.SaveChangesAsync(command.CancellationToken);
                await storage.DeleteAsync(draft.BlobName, command.CancellationToken);
                created.Data.AttachmentSkipped = new Contracts.FinancialMovements.Response.AttachmentSkippedOutput(
                    Math.Round(usedBytes / 1048576m, 1), maxMb, Math.Round(draft.SizeBytes / 1048576m, 1));
                return created;
            }
        }

        var attach = new AddMovementAttachmentCommand(command.Id, command.FinancialMovementId,
            attachmentKind ?? (draft.IsReceipt ? AttachmentKind.Receipt : AttachmentKind.Invoice), draft.FileName, draft.ContentType,
            draft.SizeBytes, draft.BlobName, command.CurrentUser, command.CancellationToken);
        var attached = await movements.RunAttachmentAsync(attach);

        // the blob now belongs to the attachment: only the draft row goes away
        drafts.Remove(draft);
        await drafts.SaveChangesAsync(command.CancellationToken);
        return attached.IsSuccess ? attached : created;
    }

    public const int MaxDraftMovements = 30;

    public async Task<ApplicationResult<Contracts.FinancialMovements.Import.ImportResultOutput?>> AddManyFromDraftAsync(AccountId accountId,
        Guid draftId, IReadOnlyList<MovementData> rows, ApplicationUser user, CancellationToken cancellationToken,
        IReadOnlySet<int>? repeatingRows = null)
    {
        var draft = await drafts.GetAsync(accountId.Value, draftId, cancellationToken);
        if (draft is null || draft.IsExpired(DateTime.UtcNow))
        {
            return Fail<Contracts.FinancialMovements.Import.ImportResultOutput>(AccountErrors.AiDraftNotFound());
        }

        if (rows.Count is 0 or > MaxDraftMovements)
        {
            return Fail<Contracts.FinancialMovements.Import.ImportResultOutput>(AccountErrors.ImportTooManyRows());
        }

        // the draft id is the idempotency key: saving twice never doubles the payslip
        var command = new Import.ImportFinancialMovementsCommand(accountId, $"ai-draft:{draftId:N}", draft.FileName,
            rows.Select((m, i) => new Import.ImportRowData(i + 1, rows.Count > 1 ? m with { PayslipId = draftId } : m,
                repeatingRows?.Contains(i) == true)).ToList(), user, cancellationToken)
        {
            Origin = MovementOrigin.PdfImportAi,
            AnnounceImport = false,
        };
        var manager = await actorRegistry.GetAsync<Actors.AccountManagerActor>(cancellationToken);
        var (result, output) = await manager
            .Ask<(DomainResult, Contracts.FinancialMovements.Import.ImportResultOutput?)>(command, TimeSpan.FromMinutes(1), cancellationToken);
        if (output is { Errors.Count: > 0 })
        {
            return ApplicationResult<Contracts.FinancialMovements.Import.ImportResultOutput?>.Success()
                .SetData(output)
                .AddError(AccountErrors.ImportRowsInvalid(output.Errors.Select(e => e.Line).Distinct().Count()));
        }

        if (result.IsFailure || output is null)
        {
            var response = ApplicationResult<Contracts.FinancialMovements.Import.ImportResultOutput?>.Success();
            await HandleAccountResult.HandleResultAccount(result, response);
            return response;
        }

        if (output.MovementIds.Count > 0)
        {
            var first = Domain.FinancialMovements.ValueObjects.FinancialMovementId.Load(Guid.Parse(output.MovementIds[0]));
            _ = await movements.RunAttachmentAsync(new AddMovementAttachmentCommand(accountId, first,
                draft.IsReceipt ? AttachmentKind.Receipt : AttachmentKind.Invoice, draft.FileName, draft.ContentType, draft.SizeBytes,
                draft.BlobName, user, cancellationToken));
        }

        drafts.Remove(draft);
        await drafts.SaveChangesAsync(cancellationToken);
        return ApplicationResult<Contracts.FinancialMovements.Import.ImportResultOutput?>.Success().SetData(output);
    }
}
