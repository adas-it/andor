using System.Text.Json;
using Akka.Actor;
using Akka.Hosting;
using Andor.Accounts.Application.Actors;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.FinancialMovements.Import;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Commands;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Import;

/// <summary>One row to save, already resolved to ids (validated again by the actor).</summary>
public sealed record ImportRowData(int Line, MovementData Data, bool RepeatMonthly = false);

/// <summary>All-or-nothing: every row is validated; one invalid row and nothing is saved.</summary>
public record ImportFinancialMovementsCommand(
    AccountId Id,
    string IdempotencyKey,
    string FileName,
    IReadOnlyList<ImportRowData> Rows,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    /// <summary>Spreadsheet import by default; a payslip read by the AI uses <c>PdfImportAi</c>.</summary>
    public MovementOrigin Origin { get; init; } = MovementOrigin.SpreadsheetImport;

    /// <summary>Raises "N movements imported" (spreadsheet and statement); a payslip saved from a draft does not.</summary>
    public bool AnnounceImport { get; init; } = true;

    /// <summary>Rows left out in the review, for the account history.</summary>
    public int Skipped { get; init; }
}

public interface IMovementImportService
{
    Task<ApplicationResult<ImportTemplateFile?>> TemplateAsync(AccountId accountId, string? lang, string? format, CancellationToken cancellationToken);

    Task<ApplicationResult<ImportPreviewOutput?>> PreviewAsync(AccountId accountId, byte[] content, string fileName,
        CancellationToken cancellationToken);

    /// <summary>A statement (PDF/image) read by the AI, as a preview of the same shape as a spreadsheet. Nothing is saved.</summary>
    Task<ApplicationResult<ImportPreviewOutput?>> PreviewStatementAsync(AccountId accountId, Ai.DocumentFile file, ApplicationUser user,
        CancellationToken cancellationToken);

    Task<ApplicationResult<ImportResultOutput?>> ImportAsync(AccountId accountId, string? idempotencyKey, ImportMovementsInput input,
        ApplicationUser user, CancellationToken cancellationToken);
}

public class MovementImportService(
    ActorRegistry registry,
    ISpreadsheetReader reader,
    IImportTemplateWriter writer,
    IMovementHistoryLookup history,
    Interfaces.IAccountQueriesRepository accounts,
    IAccountSubCategoriesQueriesService subCategories,
    IAccountPaymentMethodQueriesService paymentMethods,
    Ai.IAiDraftService ai,
    Entitlements.IHistoryWindowService historyWindow) : IMovementImportService
{
    public const string HistoryLockedCode = "history_locked";

    private async Task<Entitlements.HistoryWindow> WindowAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, Interfaces.AccountParts.None, cancellationToken);
        return account is null
            ? Entitlements.HistoryWindow.Unlimited
            : await historyWindow.ForBillingOwnerAsync(account.BillingOwnerUserId, cancellationToken);
    }

    /// <summary>Spec avisos-limite §1d: a row in a month out of the plan's history is an error ("Período fora do histórico do plano").</summary>
    private static ImportPreviewOutput LockRows(ImportPreviewOutput preview, Entitlements.HistoryWindow window)
    {
        if (window.IsUnlimited)
        {
            return preview;
        }

        var rows = preview.Rows
            .Select(r => r.Date is { } d && window.IsLocked(DateTime.Parse(d, System.Globalization.CultureInfo.InvariantCulture))
                ? r with { Errors = [.. r.Errors, new ImportRowErrorOutput(ImportColumns.Date, HistoryLockedCode, "Out of the plan's history.")] }
                : r)
            .ToList();
        var ready = rows.Where(r => r.Errors.Count == 0 && r.DuplicateOf is null).ToList();
        return preview with
        {
            Rows = rows,
            Summary = preview.Summary with
            {
                WithErrors = rows.Count(r => r.Errors.Count > 0),
                Ready = ready.Count,
                Net = ready.Sum(r => r.Type == "income" ? r.Value ?? 0 : -(r.Value ?? 0)),
            },
        };
    }

    private readonly IActorRef _accountActor = registry.Get<AccountManagerActor>();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static ApplicationResult<T?> Fail<T>(ErrorModel error) where T : class => ApplicationResult<T?>.Failure([error]);

    private static string KindCode(int kind) => (PaymentMethodKind)kind switch
    {
        PaymentMethodKind.Cash => "cash",
        PaymentMethodKind.Debit => "debit",
        PaymentMethodKind.Credit => "credit",
        PaymentMethodKind.Pix => "pix",
        PaymentMethodKind.Transfer => "transfer",
        PaymentMethodKind.AutomaticDebit => "automatic_debit",
        PaymentMethodKind.Boleto => "boleto",
        PaymentMethodKind.WithheldAtSource => "withheld_at_source",
        PaymentMethodKind.InvoicePayment => "invoice_payment",
        PaymentMethodKind.MbWay => "mbway",
        PaymentMethodKind.MultibancoReference => "multibanco",
        _ => "other",
    };

    private async Task<ImportContext?> ContextAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, Interfaces.AccountParts.Currency, cancellationToken);
        if (account is null)
        {
            return null;
        }

        var subs = (await subCategories.GetByAccountIdAndSubCategoryAsync(
            new ListSubCategoriesQuery { AccountId = accountId, Page = 0, PerPage = 2000 }, cancellationToken)).Data?.Items ?? [];
        var methods = (await paymentMethods.GetByAccountIdAndPaymentMethodAsync(
            new ListPaymentMethodsQuery { AccountId = accountId, Page = 0, PerPage = 1000, IncludeInactive = true }, cancellationToken)).Data?.Items ?? [];
        var (names, usage) = await history.NamesAsync(accountId.Value, DateTime.UtcNow.AddMonths(-12), cancellationToken);

        static string TypeOf(int key) => key == MovementType.MoneyDeposit.Key ? "income" : "expense";
        var importSubs = subs.Select(s =>
        {
            var (from, to) = PeriodText.Both((s.ValidFrom, s.ValidTo), (s.Category.ValidFrom, s.Category.ValidTo));
            return new ImportSubCategory(Guid.Parse(s.Id), s.Name, Guid.Parse(s.Category.Id), s.Category.Name,
                TypeOf(s.Category.Type.Key), s.Order ?? 0)
            { ValidFrom = from, ValidTo = to };
        }).ToList();
        var categories = subs.GroupBy(s => s.Category.Id)
            .Select(g => g.First().Category)
            .Select(c => new ImportCategory(Guid.Parse(c.Id), c.Name, TypeOf(c.Type.Key), c.Order ?? 0))
            .ToList();
        var importMethods = methods
            .Where(m => m.IsAvailable)
            .Select(m => new ImportPaymentMethod(Guid.Parse(m.Id), m.Name, m.Kind, KindCode(m.Kind), m.IsActive, m.ClosingDay)
            {
                ValidFrom = PeriodText.Month(m.ValidFrom),
                ValidTo = PeriodText.Month(m.ValidTo),
            })
            .ToList();

        return new ImportContext(account.Name.Value ?? string.Empty, account.Currency.Iso, categories, importSubs, importMethods, names, usage);
    }

    public async Task<ApplicationResult<ImportTemplateFile?>> TemplateAsync(AccountId accountId, string? lang, string? format,
        CancellationToken cancellationToken)
    {
        var context = await ContextAsync(accountId, cancellationToken);
        return context is null
            ? Fail<ImportTemplateFile>(AccountErrors.AccountNotFound())
            : ApplicationResult<ImportTemplateFile?>.Success().SetData(writer.Write(context, lang ?? "pt-BR", format ?? "xlsx", DateTime.UtcNow));
    }

    public async Task<ApplicationResult<ImportPreviewOutput?>> PreviewAsync(AccountId accountId, byte[] content, string fileName,
        CancellationToken cancellationToken)
    {
        var spreadsheet = reader.Read(content, fileName);
        switch (spreadsheet.Error)
        {
            case SpreadsheetError.InvalidType:
                return Fail<ImportPreviewOutput>(AccountErrors.ImportFileInvalid());
            case SpreadsheetError.TooLarge:
                return Fail<ImportPreviewOutput>(AccountErrors.ImportFileTooLarge());
            case SpreadsheetError.TooManyRows:
                return Fail<ImportPreviewOutput>(AccountErrors.ImportTooManyRows());
            case SpreadsheetError.MissingColumns:
                return Fail<ImportPreviewOutput>(AccountErrors.ImportMissingColumns(spreadsheet.MissingColumns));
            case SpreadsheetError.Corrupted:
                return Fail<ImportPreviewOutput>(AccountErrors.ImportFileCorrupted());
        }

        var context = await ContextAsync(accountId, cancellationToken);
        if (context is null)
        {
            return Fail<ImportPreviewOutput>(AccountErrors.AccountNotFound());
        }

        var dates = spreadsheet.Rows.Select(r => ImportParsing.Date(r.Cell(ImportColumns.Date))).OfType<DateOnly>().ToList();
        var existing = dates.Count == 0
            ? []
            : await history.BetweenAsync(accountId.Value, dates.Min(), dates.Max(), cancellationToken);
        var preview = ImportPreviewBuilder.Build(fileName, spreadsheet, context, existing, DateOnly.FromDateTime(DateTime.UtcNow));
        return ApplicationResult<ImportPreviewOutput?>.Success().SetData(LockRows(preview, await WindowAsync(accountId, cancellationToken)));
    }

    public async Task<ApplicationResult<ImportPreviewOutput?>> PreviewStatementAsync(AccountId accountId, Ai.DocumentFile file,
        ApplicationUser user, CancellationToken cancellationToken)
    {
        var reading = await ai.ReadStatementAsync(accountId, file, user, cancellationToken);
        if (reading.IsFailure || reading.Data is null)
        {
            return ApplicationResult<ImportPreviewOutput?>.Failure(reading.Errors.ToList());
        }

        var context = await ContextAsync(accountId, cancellationToken);
        if (context is null)
        {
            return Fail<ImportPreviewOutput>(AccountErrors.AccountNotFound());
        }

        var dates = (reading.Data.Statement.Rows ?? []).Select(r => StatementPreviewBuilder.ParseDate(r.Date)).OfType<DateOnly>().ToList();
        var existing = dates.Count == 0
            ? []
            : await history.BetweenAsync(accountId.Value, dates.Min(), dates.Max(), cancellationToken);
        var preview = StatementPreviewBuilder.Build(reading.Data, context, existing, DateOnly.FromDateTime(DateTime.UtcNow));
        return ApplicationResult<ImportPreviewOutput?>.Success().SetData(LockRows(preview, await WindowAsync(accountId, cancellationToken)));
    }

    public async Task<ApplicationResult<ImportResultOutput?>> ImportAsync(AccountId accountId, string? idempotencyKey,
        ImportMovementsInput input, ApplicationUser user, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Fail<ImportResultOutput>(AccountErrors.ImportIdempotencyKeyRequired());
        }

        if (await history.ImportResultAsync(accountId.Value, idempotencyKey, cancellationToken) is { } stored)
        {
            return ApplicationResult<ImportResultOutput?>.Success().SetData(JsonSerializer.Deserialize<ImportResultOutput>(stored, Json)!);
        }

        if (input.Rows.Count == 0 || input.Rows.Count > ISpreadsheetReader.MaxRows)
        {
            return Fail<ImportResultOutput>(AccountErrors.ImportTooManyRows());
        }

        var context = await ContextAsync(accountId, cancellationToken);
        if (context is null)
        {
            return Fail<ImportResultOutput>(AccountErrors.AccountNotFound());
        }

        var (rows, errors) = Validate(input.Rows, context, DateOnly.FromDateTime(DateTime.UtcNow));
        var window = await WindowAsync(accountId, cancellationToken);
        errors.AddRange(input.Rows.Where(r => window.IsLocked(r.Date))
            .Select(r => new ImportLineErrorOutput(r.Line, ImportColumns.Date, "Out of the plan's history.")));
        if (errors.Count > 0)
        {
            return Invalid(errors);
        }

        var command = new ImportFinancialMovementsCommand(accountId, idempotencyKey.Trim(), input.FileName, rows, user, cancellationToken)
        {
            Origin = string.Equals(input.Source, ImportSources.Statement, StringComparison.OrdinalIgnoreCase)
                ? MovementOrigin.PdfImportAi
                : MovementOrigin.SpreadsheetImport,
            Skipped = Math.Max(0, input.Skipped),
        };
        var (result, output) = await _accountActor.Ask<(DomainResult, ImportResultOutput?)>(command, TimeSpan.FromMinutes(2), cancellationToken);
        if (output is { Errors.Count: > 0 })
        {
            return Invalid(output.Errors.ToList());
        }

        if (result.IsFailure || output is null)
        {
            var response = ApplicationResult<ImportResultOutput?>.Success();
            await HandleAccountResult.HandleResultAccount(result, response);
            return response;
        }

        return ApplicationResult<ImportResultOutput?>.Success().SetData(output);
    }

    private static ApplicationResult<ImportResultOutput?> Invalid(List<ImportLineErrorOutput> errors)
        => ApplicationResult<ImportResultOutput?>.Success()
            .SetData(new ImportResultOutput(0, null, 0, [], errors))
            .AddError(AccountErrors.ImportRowsInvalid(errors.Select(e => e.Line).Distinct().Count()));

    /// <summary>The same rules as the preview, again on the server: ids of the account, active methods, dates, values.</summary>
    public static (List<ImportRowData> Rows, List<ImportLineErrorOutput> Errors) Validate(IReadOnlyList<ImportMovementRowInput> input,
        ImportContext context, DateOnly today)
    {
        var rows = new List<ImportRowData>();
        var errors = new List<ImportLineErrorOutput>();
        foreach (var row in input)
        {
            var before = errors.Count;
            void Error(string field, string message) => errors.Add(new ImportLineErrorOutput(row.Line, field, message));

            var name = row.Name?.Trim() ?? string.Empty;
            CheckValues(row, name, Error);
            CheckReferences(row, context, Error);
            if (row.Status is { Length: > 0 } s && s is not ("realized" or "planned"))
            {
                Error(ImportColumns.Status, "Invalid status.");
            }

            if (errors.Skip(before).Any())
            {
                continue;
            }

            var date = DateTime.SpecifyKind(row.Date.Date.AddHours(12), DateTimeKind.Utc);
            var status = (row.Status ?? ImportParsing.StatusByDate(DateOnly.FromDateTime(date), today)) == "planned"
                ? MovementStatus.Expected
                : MovementStatus.Accomplished;
            rows.Add(new ImportRowData(row.Line, new MovementData(date, name, string.IsNullOrWhiteSpace(row.Description) ? null : row.Description.Trim(),
                row.Value, status, SubCategoryId.Load(row.SubCategoryId), null, PaymentMethodId.Load(row.PaymentMethodId), null, null, null, null)));
        }

        return (rows, errors);
    }

    private static void CheckValues(ImportMovementRowInput row, string name, Action<string, string> error)
    {
        if (name.Length is 0 or > 120)
        {
            error(ImportColumns.Name, "Name is required (up to 120).");
        }

        if (row.Description is { Length: > 500 })
        {
            error(ImportColumns.Description, "Up to 500 characters.");
        }

        if (row.Value <= 0 || decimal.Round(row.Value, 2) != row.Value)
        {
            error(ImportColumns.Value, "Use a value greater than zero, with 2 decimals.");
        }

        if (row.Date == default || row.Date.Year < 2000 || row.Date.Year > 2100)
        {
            error(ImportColumns.Date, "Invalid date.");
        }
    }

    /// <summary>The type, and the subcategory and payment method of the account.</summary>
    private static void CheckReferences(ImportMovementRowInput row, ImportContext context, Action<string, string> error)
    {
        var type = row.Type?.ToLowerInvariant();
        if (type is not ("expense" or "income"))
        {
            error(ImportColumns.Type, "Invalid type.");
        }

        var sub = context.SubCategories.FirstOrDefault(s => s.Id == row.SubCategoryId);
        if (sub is null)
        {
            error(ImportColumns.SubCategory, "Subcategory not found.");
        }
        else if (type is not null && sub.Type != type)
        {
            error(ImportColumns.SubCategory, "The subcategory is not of this type.");
        }

        var method = context.PaymentMethods.FirstOrDefault(m => m.Id == row.PaymentMethodId);
        if (method is null || !method.IsActive)
        {
            error(ImportColumns.Payment, "Payment method not found or deactivated.");
        }
        else if (method.Kind == (int)PaymentMethodKind.InvoicePayment)
        {
            error(ImportColumns.Payment, "Use the movement screen for invoice payments.");
        }
    }
}
