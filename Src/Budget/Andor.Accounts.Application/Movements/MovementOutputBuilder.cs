using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovementStatuses;
using Andor.Accounts.Contracts.MovementTypes;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.Members;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;

namespace Andor.Accounts.Application.Movements;

/// <summary>Builds the list items (spec "Lista de Movimentos" §3.3) with members' names and the account's effective names.</summary>
public interface IMovementOutputBuilder
{
    Task<List<FinancialMovementOutput>> BuildAsync(Account account, IReadOnlyList<FinancialMovement> movements,
        IReadOnlyDictionary<Guid, List<MovementAttachmentOutput>>? attachments, CancellationToken cancellationToken);
}

public class MovementOutputBuilder(IMemberProfileRepository members) : IMovementOutputBuilder
{
    public static string OriginCode(MovementOrigin origin) => origin switch
    {
        MovementOrigin.Mobile => "mobile",
        MovementOrigin.Recurrence => "recurrence",
        MovementOrigin.SpreadsheetImport => "spreadsheet_import",
        MovementOrigin.PdfImportAi => "pdf_import_ai",
        MovementOrigin.System => "system",
        _ => "manual",
    };

    public static MovementMemberOutput? Member(Guid? userId, IReadOnlyDictionary<Guid, MemberProfile> profiles)
    {
        if (userId is not { } id || id == Guid.Empty)
        {
            return null;
        }

        var profile = profiles.GetValueOrDefault(id);
        var name = profile?.Name ?? MemberProfile.Unknown;
        return new MovementMemberOutput(id.ToString(), name, profile?.Initials ?? MemberProfile.InitialsOf(name));
    }

    public async Task<List<FinancialMovementOutput>> BuildAsync(Account account, IReadOnlyList<FinancialMovement> movements,
        IReadOnlyDictionary<Guid, List<MovementAttachmentOutput>>? attachments, CancellationToken cancellationToken)
    {
        var ids = movements.SelectMany(m => new[] { m.CreatedByUserId, m.UpdatedByUserId ?? Guid.Empty, m.DeletedByUserId ?? Guid.Empty })
            .Where(x => x != Guid.Empty).Distinct().ToList();
        var profiles = await members.GetManyAsync(ids, cancellationToken);
        return movements.Select(m => Map(account, m, profiles, attachments?.GetValueOrDefault(m.Id.Value))).ToList();
    }

    private static FinancialMovementOutput Map(Account account, FinancialMovement m, IReadOnlyDictionary<Guid, MemberProfile> profiles,
        List<MovementAttachmentOutput>? attachments)
    {
        string NameOfSub(Andor.Accounts.Domain.SubCategories.SubCategory s)
            => account.SubCategories.FirstOrDefault(x => x.SubCategoryId == s.Id)?.EffectiveName ?? s.Name?.Value ?? string.Empty;

        MovementCategoryOutput? CategoryOf(Andor.Accounts.Domain.SubCategories.SubCategory s)
        {
            var link = account.Categories.FirstOrDefault(x => x.CategoryId == s.CategoryId);
            var category = link?.Category ?? s.Category;
            return category is null
                ? null
                : new MovementCategoryOutput(category.Id.ToString(), link?.EffectiveName ?? category.Name?.Value ?? string.Empty,
                    link?.EffectiveAvatar ?? category.Avatar, link?.EffectiveColor ?? category.Color);
        }

        var pmLink = account.PaymentMethods.FirstOrDefault(x => x.PaymentMethodId == m.PaymentMethodId);
        var paymentMethod = pmLink is not null
            ? pmLink.ToPaymentMethodOutput(account)
            : m.PaymentMethod.ToPaymentMethodOutput(null)!;

        MovementSplitOutput? split = null;
        MovementCategoryOutput? commonCategory = null;
        if (m.IsSplit)
        {
            var lines = m.Lines.OrderBy(x => x.Order).ToList();
            split = new MovementSplitOutput(lines.Count, lines.Select(l =>
            {
                var cat = CategoryOf(l.SubCategory);
                return new MovementSplitLineOutput(l.SubCategoryId.ToString(), NameOfSub(l.SubCategory), cat?.Id ?? string.Empty,
                    cat?.Name ?? string.Empty, l.Value, l.Description);
            }).ToList());
            var categories = lines.Select(l => l.SubCategory.CategoryId).Distinct().ToList();
            commonCategory = categories.Count == 1 ? CategoryOf(lines[0].SubCategory) : null;
        }
        else if (m.SubCategory is { } sub)
        {
            commonCategory = CategoryOf(sub);
        }

        MovementInvoiceOutput? invoice = null;
        if (m.InvoiceYear is { } y && m.InvoiceMonth is { } mo)
        {
            var cardId = m.IsInvoicePayment ? m.InvoiceCardId?.ToString() : m.PaymentMethodId.ToString();
            if (cardId != null)
            {
                invoice = new MovementInvoiceOutput(cardId, y, mo);
            }
        }

        var subOutput = m.SubCategory is { } s
            ? account.SubCategories.FirstOrDefault(x => x.SubCategoryId == s.Id)?.ToSubCategoryOutput(account) ?? s.ToSubCategoryOutput(0)
            : null;

        return new FinancialMovementOutput
        {
            Id = m.Id.Value,
            Date = m.Date,
            Name = m.Name,
            Description = m.Description,
            Value = m.Value,
            SubCategory = subOutput,
            Type = new MovementTypeOutput(m.Type.Key, m.Type.Name),
            Kind = m.Type == MovementType.MoneyDeposit ? "income" : "expense",
            Status = new FinancialMovementStatusOutput(m.Status.Key, m.Status.Name),
            StatusCode = m.Status == MovementStatus.Accomplished ? "realized" : "planned",
            PaymentMethod = paymentMethod,
            Category = commonCategory,
            Split = split,
            Invoice = invoice,
            IsInvoicePayment = m.IsInvoicePayment,
            Installment = m.Installment is { } i ? new MovementInstallmentOutput(i.Number, i.Total) : null,
            IsRecurring = m.RecurrenceId.HasValue,
            Origin = OriginCode(m.Origin),
            OriginDetail = m.OriginDetail,
            Attachments = attachments ?? [],
            CreatedBy = Member(m.CreatedByUserId, profiles),
            CreatedAt = m.CreatedAt,
            LastEditedBy = Member(m.UpdatedByUserId, profiles),
            LastEditedAt = m.UpdatedAt,
            EditedByOther = m.EditedByOther,
            DeletedBy = Member(m.DeletedByUserId, profiles),
            DeletedAt = m.DeletedAt,
            PurgeAt = m.PurgeAt,
        };
    }
}
