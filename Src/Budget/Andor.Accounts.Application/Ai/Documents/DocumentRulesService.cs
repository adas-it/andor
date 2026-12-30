using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Domain.Members;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Ai.Documents;

public interface IDocumentRuleRepository
{
    /// <summary>Every rule of the account, read-only, newest first. There are few: they are matched in memory (the texts are encrypted).</summary>
    Task<IReadOnlyList<DocumentRule>> ListAsync(Guid accountId, CancellationToken cancellationToken);

    Task<DocumentRule?> GetAsync(Guid accountId, Guid ruleId, CancellationToken cancellationToken);

    void Add(DocumentRule rule);

    void Remove(DocumentRule rule);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>"Memória do Larito": the rules every member of the account shares. The callers check the permission.</summary>
public interface IDocumentRulesService
{
    Task<IReadOnlyList<DocumentRuleOutput>> ListAsync(AccountId accountId, CancellationToken cancellationToken);

    /// <summary>What the rule would be, with the names; nothing is saved.</summary>
    Task<ApplicationResult<DocumentRuleOutput?>> PreviewAsync(AccountId accountId, DocumentRuleInput input, CancellationToken cancellationToken);

    /// <summary>
    /// Saves a rule. One that says the same thing about the same supplier (how to split it, which defaults, the same item) is
    /// replaced, so two rules never contradict each other and saving twice keeps one.
    /// </summary>
    Task<ApplicationResult<DocumentRuleOutput?>> SaveAsync(AccountId accountId, Guid userId, DocumentRuleInput input, CancellationToken cancellationToken);

    Task<ApplicationResult<DocumentRuleOutput?>> UpdateAsync(AccountId accountId, Guid ruleId, DocumentRuleInput input,
        CancellationToken cancellationToken);

    /// <summary>False when the rule does not exist in this account.</summary>
    Task<bool> DeleteAsync(AccountId accountId, Guid ruleId, CancellationToken cancellationToken);
}

public sealed class DocumentRulesService(
    IDocumentRuleRepository rules,
    IExtractionContexts contexts,
    IMemberProfileRepository profiles,
    TimeProvider clock) : IDocumentRulesService
{
    public const int MaxParts = 10;
    private const int MaxName = 120;

    private static ApplicationResult<DocumentRuleOutput?> Fail(ErrorModel error) => ApplicationResult<DocumentRuleOutput?>.Failure([error]);

    private static ApplicationResult<DocumentRuleOutput?> Done(DocumentRuleOutput output)
        => ApplicationResult<DocumentRuleOutput?>.Success().SetData(output);

    private Task<ExtractionContext> ContextAsync(AccountId accountId, CancellationToken cancellationToken)
        => contexts.GetAsync(accountId, string.Empty, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), cancellationToken);

    public async Task<IReadOnlyList<DocumentRuleOutput>> ListAsync(AccountId accountId, CancellationToken cancellationToken)
    {
        var all = await rules.ListAsync(accountId.Value, cancellationToken);
        if (all.Count == 0)
        {
            return [];
        }

        var context = await ContextAsync(accountId, cancellationToken);
        var names = await profiles.GetManyAsync([.. all.Select(r => r.CreatedByUserId).Distinct()], cancellationToken);
        return [.. all.Select(r => Output(r, context, names.GetValueOrDefault(r.CreatedByUserId)?.Name))];
    }

    public async Task<ApplicationResult<DocumentRuleOutput?>> PreviewAsync(AccountId accountId, DocumentRuleInput input,
        CancellationToken cancellationToken)
    {
        var context = await ContextAsync(accountId, cancellationToken);
        var (data, problem) = Validate(input, context);
        return data is null
            ? Fail(AccountErrors.DocumentRuleInvalid(problem!))
            : Done(Output(DocumentRule.New(accountId.Value, Guid.Empty, data, clock.GetUtcNow().UtcDateTime), context, null));
    }

    public async Task<ApplicationResult<DocumentRuleOutput?>> SaveAsync(AccountId accountId, Guid userId, DocumentRuleInput input,
        CancellationToken cancellationToken)
    {
        var context = await ContextAsync(accountId, cancellationToken);
        var (data, problem) = Validate(input, context);
        if (data is null)
        {
            return Fail(AccountErrors.DocumentRuleInvalid(problem!));
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var all = await rules.ListAsync(accountId.Value, cancellationToken);
        var rule = all.FirstOrDefault(r => SameSubject(r, data)) is { } same ? await rules.GetAsync(accountId.Value, same.Id, cancellationToken) : null;
        if (rule is not null)
        {
            rule.Update(data, now);
        }
        else if (all.Count >= DocumentRule.MaxPerAccount)
        {
            return Fail(AccountErrors.DocumentRulesFull(DocumentRule.MaxPerAccount));
        }
        else
        {
            rule = DocumentRule.New(accountId.Value, userId, data, now);
            rules.Add(rule);
        }

        await rules.SaveChangesAsync(cancellationToken);
        return Done(Output(rule, context, null));
    }

    public async Task<ApplicationResult<DocumentRuleOutput?>> UpdateAsync(AccountId accountId, Guid ruleId, DocumentRuleInput input,
        CancellationToken cancellationToken)
    {
        var rule = await rules.GetAsync(accountId.Value, ruleId, cancellationToken);
        if (rule is null)
        {
            return Fail(AccountErrors.DocumentRuleNotFound());
        }

        var context = await ContextAsync(accountId, cancellationToken);
        var (data, problem) = Validate(input, context);
        if (data is null)
        {
            return Fail(AccountErrors.DocumentRuleInvalid(problem!));
        }

        rule.Update(data, clock.GetUtcNow().UtcDateTime);
        await rules.SaveChangesAsync(cancellationToken);
        return Done(Output(rule, context, null));
    }

    public async Task<bool> DeleteAsync(AccountId accountId, Guid ruleId, CancellationToken cancellationToken)
    {
        var rule = await rules.GetAsync(accountId.Value, ruleId, cancellationToken);
        if (rule is null)
        {
            return false;
        }

        rules.Remove(rule);
        await rules.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static bool IsShape(string kind) => kind is DocumentRuleKinds.SingleLine or DocumentRuleKinds.SplitByService;

    /// <summary>The rule already says something about this: the same supplier and document, and the same matter.</summary>
    private static bool SameSubject(DocumentRule rule, DocumentRuleData data)
    {
        var sameSupplier = DocumentNames.SameTaxId(rule.SupplierTaxId, data.SupplierTaxId) ||
                           DocumentNames.Words(rule.Supplier).SetEquals(DocumentNames.Words(data.Supplier));
        if (rule.DocumentType != data.DocumentType || !sameSupplier || (rule.Kind != data.Kind && !(IsShape(rule.Kind) && IsShape(data.Kind))))
        {
            return false;
        }

        return data.Kind switch
        {
            DocumentRuleKinds.ItemGroup => DocumentRuleParams.Of(rule).Match == DocumentRuleParamsOf(data).Match,
            DocumentRuleKinds.IgnoreItem => DocumentNames.Words(DocumentRuleParams.Of(rule).Match)
                .SetEquals(DocumentNames.Words(DocumentRuleParamsOf(data).Match)),
            DocumentRuleKinds.Note => string.Equals(rule.Text, data.Text, StringComparison.OrdinalIgnoreCase),
            _ => true,
        };
    }

    private static DocumentRuleParams DocumentRuleParamsOf(DocumentRuleData data)
        => System.Text.Json.JsonSerializer.Deserialize<DocumentRuleParams>(data.ParamsJson, DocumentContents.Json) ?? new DocumentRuleParams();

    /// <summary>The rule as it is kept, or why it cannot be. Ids must be of this account; the texts are bounded.</summary>
    private static (DocumentRuleData? Data, string? Problem) Validate(DocumentRuleInput input, ExtractionContext context)
    {
        var kind = input.Kind?.Trim().ToLowerInvariant() ?? string.Empty;
        var (supplier, taxId, text) = (Trim(input.Supplier), Trim(input.SupplierTaxId), Trim(input.Text));
        var (match, name) = (Trim(input.Match), Trim(input.Name));
        if (kind == DocumentRuleKinds.ItemGroup)
        {
            return ValidateItemGroup(match, text, input.SubCategoryId, context);
        }

        var payslip = kind == DocumentRuleKinds.IgnoreItem || Trim(input.DocumentType).Equals(DocumentContents.Payslip, StringComparison.OrdinalIgnoreCase);
        if (!DocumentRuleKinds.All.Contains(kind))
        {
            return (null, $"The kind must be one of: {string.Join(", ", DocumentRuleKinds.All)}.");
        }

        if (supplier.Length > DocumentRule.MaxSupplier || taxId.Length > DocumentRule.MaxTaxId || text.Length > DocumentRule.MaxText ||
            match.Length > MaxName || name.Length > MaxName)
        {
            return (null, $"A text is too long: up to {DocumentRule.MaxText} characters, {MaxName} for names.");
        }

        if (kind is not (DocumentRuleKinds.IgnoreItem or DocumentRuleKinds.Note) && supplier.Length == 0 && taxId.Length == 0 && !payslip)
        {
            return (null, "Say which supplier the rule is for.");
        }

        if (payslip && IsShape(kind))
        {
            return (null, "This kind of rule is for bills, not for payslips.");
        }

        var sub = context.SubCategories.FirstOrDefault(s => s.Id == input.SubCategoryId);
        var method = context.PaymentMethods.FirstOrDefault(m => m.Id == input.PaymentMethodId);
        if ((input.SubCategoryId is not null && sub is null) || (input.PaymentMethodId is not null && method is null))
        {
            return (null, "The category or the payment method is not in use in this account.");
        }

        var parts = input.Parts ?? [];
        var problem = kind switch
        {
            DocumentRuleKinds.SplitByService when parts.Count is < 2 or > MaxParts => $"A split needs 2 to {MaxParts} parts.",
            DocumentRuleKinds.SplitByService when parts.Any(p => DocumentNames.Words(p.Match).Count == 0 || p.Match.Length > MaxName ||
                                                                 context.SubCategories.All(s => s.Id != p.SubCategoryId))
                => "Each part needs a name and a category of this account.",
            DocumentRuleKinds.IgnoreItem when DocumentNames.Words(match).All(w => w.Length < 3) => "Say which item of the payslip is left out.",
            DocumentRuleKinds.Defaults when sub is null && method is null && name.Length == 0 => "Say the name, the category or the payment method to use.",
            DocumentRuleKinds.Note when text.Length == 0 => "Write the note.",
            _ => null,
        };
        if (problem is not null)
        {
            return (null, problem);
        }

        // only what the kind uses is kept
        var parameters = kind switch
        {
            DocumentRuleKinds.SingleLine => new DocumentRuleParams { SubCategoryId = sub?.Id },
            DocumentRuleKinds.SplitByService => new DocumentRuleParams { Parts = [.. parts.Select(p => p with { Match = p.Match.Trim() })] },
            DocumentRuleKinds.IgnoreItem => new DocumentRuleParams { Match = match },
            DocumentRuleKinds.Defaults => new DocumentRuleParams { SubCategoryId = sub?.Id, PaymentMethodId = method?.Id, Name = name.Length == 0 ? null : name },
            _ => new DocumentRuleParams(),
        };
        return (new DocumentRuleData(kind, supplier, taxId, payslip ? DocumentContents.Payslip : string.Empty, text, parameters.ToJson()), null);
    }

    /// <summary>It is for any store: a supplier, if sent, is not kept.</summary>
    private static (DocumentRuleData? Data, string? Problem) ValidateItemGroup(string group, string text, Guid? subCategoryId,
        ExtractionContext context)
    {
        group = group.ToLowerInvariant();
        var problem = !ItemGroups.All.Contains(group) ? $"The match must be one of: {string.Join(", ", ItemGroups.All)}."
            : text.Length > DocumentRule.MaxText ? $"A text is too long: up to {DocumentRule.MaxText} characters."
            : subCategoryId is not null && DocumentRules.SubCategory(context, subCategoryId, income: false) is null
                ? "The category is not an expense in use in this account."
                : null;
        return problem is not null
            ? (null, problem)
            : (new DocumentRuleData(DocumentRuleKinds.ItemGroup, string.Empty, string.Empty, string.Empty, text,
                new DocumentRuleParams { Match = group, SubCategoryId = subCategoryId }.ToJson()), null);
    }

    private static string Trim(string? text) => string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static DocumentRuleOutput Output(DocumentRule rule, ExtractionContext context, string? createdBy)
    {
        var parameters = DocumentRuleParams.Of(rule);
        string? SubName(Guid? id) => context.SubCategories.FirstOrDefault(s => s.Id == id)?.Name;
        return new DocumentRuleOutput(rule.Id, rule.Kind, rule.Supplier, rule.SupplierTaxId, rule.DocumentType, rule.Text,
            parameters.SubCategoryId, SubName(parameters.SubCategoryId),
            [.. parameters.Parts.Select(p => new DocumentRulePartOutput(p.Match, p.SubCategoryId, SubName(p.SubCategoryId)))],
            parameters.Match, parameters.Name, parameters.PaymentMethodId,
            context.PaymentMethods.FirstOrDefault(m => m.Id == parameters.PaymentMethodId)?.Name, createdBy, rule.UpdatedAt);
    }
}
