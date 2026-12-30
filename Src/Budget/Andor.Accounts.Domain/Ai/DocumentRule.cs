namespace Andor.Accounts.Domain.Ai;

/// <summary>
/// How this account records the documents of a supplier, or its payslips. Shared by every member of the account and
/// applied by the code to each new document (never by the AI). The texts are stored encrypted.
/// </summary>
public class DocumentRule
{
    public const int MaxPerAccount = 50;
    public const int MaxSupplier = 120;
    public const int MaxTaxId = 30;
    public const int MaxText = 300;

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }

    /// <summary>One of <see cref="DocumentRuleKinds"/>.</summary>
    public string Kind { get; private set; } = DocumentRuleKinds.Note;

    /// <summary>The name of the supplier; empty when the rule is for any.</summary>
    public string Supplier { get; private set; } = string.Empty;

    /// <summary>The tax number of the supplier: recognizes it even when the name on the document is another.</summary>
    public string SupplierTaxId { get; private set; } = string.Empty;

    /// <summary><c>payslip</c>, or empty for the other documents.</summary>
    public string DocumentType { get; private set; } = string.Empty;

    /// <summary>What the person wrote about it (the whole rule, in a note).</summary>
    public string Text { get; private set; } = string.Empty;

    /// <summary>JSON of what the kind needs (categories, parts, name, payment method, the item to leave out).</summary>
    public string ParamsJson { get; private set; } = "{}";
    public Guid CreatedByUserId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    protected DocumentRule()
    {
    }

    public static DocumentRule New(Guid accountId, Guid userId, DocumentRuleData data, DateTime utcNow)
    {
        var rule = new DocumentRule { Id = Guid.NewGuid(), AccountId = accountId, CreatedByUserId = userId, CreatedAt = utcNow };
        rule.Update(data, utcNow);
        return rule;
    }

    public void Update(DocumentRuleData data, DateTime utcNow)
    {
        Kind = data.Kind;
        Supplier = data.Supplier;
        SupplierTaxId = data.SupplierTaxId;
        DocumentType = data.DocumentType;
        Text = data.Text;
        ParamsJson = data.ParamsJson;
        UpdatedAt = utcNow;
    }
}

public sealed record DocumentRuleData(string Kind, string Supplier, string SupplierTaxId, string DocumentType, string Text, string ParamsJson);

public static class DocumentRuleKinds
{
    /// <summary>The document is one movement with one category, whatever parts it shows.</summary>
    public const string SingleLine = "single_line";

    /// <summary>The total goes split by service, each with its category.</summary>
    public const string SplitByService = "split_by_service";

    /// <summary>A deduction of the payslip that is not recorded.</summary>
    public const string IgnoreItem = "ignore_item";

    /// <summary>The name, the category or the payment method to use.</summary>
    public const string Defaults = "defaults";

    /// <summary>Free text Larito takes into account in the chat; the code does nothing with it.</summary>
    public const string Note = "note";

    /// <summary>Items of one group (<see cref="ItemGroups"/>) in a purchase of any store: the category they go to, or none to not be asked.</summary>
    public const string ItemGroup = "item_group";

    public static readonly IReadOnlyList<string> All = [SingleLine, SplitByService, IgnoreItem, Defaults, Note, ItemGroup];
}

/// <summary>What may look out of place in a purchase (perfume in the supermarket receipt).</summary>
public static class ItemGroups
{
    public const string Cosmetics = "cosmetics";
    public const string Toys = "toys";
    public const string Clothing = "clothing";
    public const string Medicine = "medicine";
    public const string Pets = "pets";
    public const string Electronics = "electronics";

    public static readonly IReadOnlyList<string> All = [Cosmetics, Toys, Clothing, Medicine, Pets, Electronics];
}
