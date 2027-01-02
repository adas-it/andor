using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Actors;

public partial class AccountActor
{
    /// <summary>
    /// The movement as it is plus what changed, through the same path as an edit in the app, so invoices, cashback and
    /// installments follow the same rules. What needs the app's screen (transfers, split payments, fees) is refused.
    /// </summary>
    private async Task HandlePatchFinancialMovementAsync(PatchFinancialMovementCommand cmd)
    {
        MovementData data;
        {
            var (_, movement, scope) = await LoadMovementAsync(cmd.FinancialMovementId, cmd.CancellationToken);
            using var _ = scope;
            if (movement == null || movement.IsDeleted)
            {
                Sender.Tell((MovementNotFound(), (FinancialMovement?)null));
                return;
            }

            if (PatchRefusal(movement, cmd) is { } refusal)
            {
                Sender.Tell((DomainResult.Failure(errors: [refusal]), (FinancialMovement?)null));
                return;
            }

            data = Patched(movement, cmd);
        }

        await HandleEditFinancialMovementAsync(new EditFinancialMovementCommand(cmd.Id, cmd.FinancialMovementId, data,
            cmd.CurrentUser, cmd.CancellationToken)
        {
            Scope = cmd.Scope,
            OriginDetail = cmd.OriginDetail,
            Repeat = cmd.Repeat,
            RepeatMonthly = cmd.StopRepeating ? false : null,
            ApplyToFuture = cmd.ApplyToFuture,
        });
    }

    private Notification? PatchRefusal(FinancialMovement movement, PatchFinancialMovementCommand cmd)
    {
        if (movement.IsTransfer || movement.IsMultiPayment || movement.IsAdvanceFee || movement.IsAdvanceRepayment ||
            movement.IsCashbackCredit ||
            (movement.Lines.Count > 0 && ((cmd.Value is not null && cmd.Lines is null) || cmd.SubCategoryId is not null)) ||
            (cmd.Lines is not null && cmd.SubCategoryId is not null))
        {
            return new("movement", FinancialMovementErrorMessages.EditedInApp, FinancialMovementErrorCode.EditedInApp);
        }

        if (cmd.Scope != InstallmentScope.This &&
            (cmd.Value is not null || cmd.Date is not null || cmd.Lines is not null || cmd.Discount is not null || cmd.ClearDiscount))
        {
            return new("scope", FinancialMovementErrorMessages.OneInstallmentAtATime, FinancialMovementErrorCode.OneInstallmentAtATime);
        }

        if (cmd.Repeat is not null && (movement.Installment is not null || movement.IsInvoicePayment || movement.CardCreditKind is not null))
        {
            return new("repeat", FinancialMovementErrorMessages.EditedInApp, FinancialMovementErrorCode.EditedInApp);
        }

        if (cmd.Lines is not null)
        {
            if (movement.IsInvoicePayment)
            {
                return new("lines", FinancialMovementErrorMessages.InvoicePaymentShape, FinancialMovementErrorCode.InvoicePaymentShape);
            }

            foreach (var line in cmd.Lines)
            {
                var lineSub = _account!.SubCategories.FirstOrDefault(x => x.SubCategoryId == line.SubCategoryId)?.SubCategory;
                if (lineSub is not null && lineSub.Type != movement.Type)
                {
                    return new("lines", FinancialMovementErrorMessages.CategoryTypeMismatch, FinancialMovementErrorCode.CategoryTypeMismatch);
                }
            }
        }

        if (cmd.SubCategoryId is not { } subCategoryId)
        {
            return null;
        }

        if (movement.IsInvoicePayment)
        {
            return new("subcategory_id", FinancialMovementErrorMessages.InvoicePaymentShape,
                FinancialMovementErrorCode.InvoicePaymentShape);
        }

        var subCategory = _account!.SubCategories.FirstOrDefault(x => x.SubCategoryId == subCategoryId)?.SubCategory;
        // the type of a movement never changes, and it comes from the category
        return subCategory is not null && subCategory.Type != movement.Type
            ? new("subcategory_id", FinancialMovementErrorMessages.CategoryTypeMismatch, FinancialMovementErrorCode.CategoryTypeMismatch)
            : null;
    }

    private static MovementData Patched(FinancialMovement movement, PatchFinancialMovementCommand cmd)
    {
        var current = DataOf(movement, MovementState.Of(movement));
        var date = cmd.Date is { } day ? day.ToDateTime(TimeOnly.FromDateTime(movement.Date), movement.Date.Kind) : current.Date;
        var lines = cmd.Lines ?? current.Lines;
        var subCategoryId = cmd.Lines is not null ? null : cmd.SubCategoryId ?? current.SubCategoryId;
        var value = cmd.Value ?? (cmd.Lines is not null ? cmd.Lines.Sum(l => l.Value) : current.Value);
        var discount = cmd.ClearDiscount ? null : cmd.Discount ?? current.Discount;
        return current with
        {
            Name = cmd.Name ?? current.Name,
            Description = cmd.Description ?? current.Description,
            Value = value,
            Date = date,
            SubCategoryId = subCategoryId,
            Lines = lines,
            Discount = discount,
            // a new date moves a purchase to its bill, unless the bill was chosen by hand
            Invoice = date.Date != movement.Date.Date && movement.IsOnCardInvoice && !movement.InvoiceIsManual ? null : current.Invoice,
        };
    }
}
