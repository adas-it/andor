using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Accounts;

public partial class Account
{
    /// <summary>
    /// Puts the listed categories in the given order. They swap places among themselves: one that is not listed (another
    /// type, an inactive one) stays where it was.
    /// </summary>
    public DomainResult ReorderCategories(IReadOnlyList<CategoryId> ids, Guid userId)
    {
        ValidateMember(userId);
        var listed = ids.Distinct().Select(ActiveCategory).ToList();
        if (listed.Count == 0 || listed.Contains(null))
        {
            AddNotification(nameof(Category), AccountErrorMessages.CategoryNotFound, AccountErrorCode.CategoryNotFound);
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        Reorder(_categories, listed!, x => x.Order, (x, order) =>
        {
            x.Order = order;
            _modifiedCategories.Add(x.CategoryId.Value);
        });
        Reordered(nameof(Category), listed[0]!.CategoryId.Value, userId);
        return result;
    }

    /// <summary>Same as <see cref="ReorderCategories"/>, for subcategories.</summary>
    public DomainResult ReorderSubCategories(IReadOnlyList<SubCategoryId> ids, Guid userId)
    {
        ValidateMember(userId);
        var listed = ids.Distinct().Select(ActiveSubCategory).ToList();
        if (listed.Count == 0 || listed.Contains(null))
        {
            AddNotification(nameof(SubCategory), AccountErrorMessages.SubCategoryNotFound, AccountErrorCode.SubCategoryNotFound);
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        Reorder(_subCategories, listed!, x => x.Order, (x, order) =>
        {
            x.Order = order;
            _modifiedSubCategories.Add(x.SubCategoryId.Value);
        });
        Reordered(nameof(SubCategory), listed[0]!.SubCategoryId.Value, userId);
        return result;
    }

    private static void Reorder<T>(IEnumerable<T> all, List<T> listed, Func<T, int> orderOf, Action<T, int> setOrder)
        where T : class
    {
        var sequence = all.OrderBy(orderOf).ToList();
        var next = 0;
        for (var position = 0; position < sequence.Count; position++)
        {
            setOrder(listed.Contains(sequence[position]) ? listed[next++] : sequence[position], position);
        }
    }

    private void Reordered(string entity, Guid id, Guid userId)
    {
        LastUpdate = DateTime.UtcNow;
        RaiseDomainEvent(AccountClassificationChangedDomainEvent.FromAggregator(this, entity, id, "reordered", userId));
    }
}
