using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure.Config;

public class FinancialMovementConfig : IEntityTypeConfiguration<FinancialMovement>
{
    public void Configure(EntityTypeBuilder<FinancialMovement> entity)
    {
        _ = entity.ToTable(nameof(FinancialMovement), "Accounts");
        _ = entity.HasKey(k => k.Id);

        _ = entity.Property(k => k.Id)
            .HasConversion(id => id.Value, value => FinancialMovementId.Load(value));

        _ = entity.Property(k => k.Date);

        _ = entity.Property(k => k.Description)
            .HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.FinancialMovement.Description"))
            .HasMaxLength(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.EncryptedLength(250));

        _ = entity.Property(k => k.Name)
            .HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.FinancialMovement.Name"))
            .HasMaxLength(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.EncryptedLength(120))
            .IsRequired();

        _ = entity.Property(k => k.Type)
            .HasConversion(id => id.Key, value => Andor.Accounts.Domain.MovementTypes.MovementType.GetByKey<Andor.Accounts.Domain.MovementTypes.MovementType>(value));

        _ = entity.Property(k => k.SubCategoryId)
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value.Value,
                value => value == null ? (SubCategoryId?)null : SubCategoryId.Load(value.Value));

        // Optional: split movements and invoice payments have no subcategory. Not filtered by the subcategory's soft
        // delete (an old movement keeps its subcategory).
        _ = entity.HasOne(x => x.SubCategory)
            .WithMany()
            .HasForeignKey(x => x.SubCategoryId)
            .IsRequired(false);

        _ = entity.HasMany(x => x.Lines)
            .WithOne()
            .HasForeignKey(x => x.FinancialMovementId)
            .OnDelete(DeleteBehavior.Cascade);

        _ = entity.Navigation(x => x.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);

        _ = entity.Property(k => k.InvoiceCardId)
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value.Value,
                value => value == null ? (PaymentMethodId?)null : PaymentMethodId.Load(value.Value));

        // Columns of the movement itself, not owned entities: movements are saved with manual state management, which
        // would skip an owned entry (nothing written on insert, the old values kept when removed).
        _ = entity.Property(k => k.PayslipId);
        _ = entity.HasIndex(x => new { x.AccountId, x.PayslipId })
            .HasFilter("[PayslipId] IS NOT NULL");
        _ = entity.Property(k => k.AssetId);
        _ = entity.Property(k => k.AssetRole);
        _ = entity.HasIndex(x => new { x.AccountId, x.AssetId })
            .HasFilter("[AssetId] IS NOT NULL");
        _ = entity.Property(k => k.GoalId);
        _ = entity.HasIndex(x => new { x.AccountId, x.GoalId })
            .HasFilter("[GoalId] IS NOT NULL");
        _ = entity.Property(k => k.PlanningTaskId);
        _ = entity.HasIndex(x => new { x.AccountId, x.PlanningTaskId })
            .HasFilter("[PlanningTaskId] IS NOT NULL");
        _ = entity.Property(k => k.RecurrenceDate);
        _ = entity.Ignore(k => k.EffectiveRecurrenceDate);
        _ = entity.HasIndex(x => new { x.AccountId, x.RecurrenceId, x.RecurrenceDate })
            .HasFilter("[RecurrenceId] IS NOT NULL");
        _ = entity.Ignore(k => k.Installment);
        _ = entity.Property(k => k.InstallmentNumber);
        _ = entity.Property(k => k.InstallmentTotal);
        _ = entity.Property(k => k.InstallmentGroupId);
        _ = entity.HasIndex(x => new { x.AccountId, x.InstallmentGroupId })
            .HasFilter("[InstallmentGroupId] IS NOT NULL");
        _ = entity.Ignore(k => k.Discount);
        _ = entity.Property(k => k.DiscountValue).HasPrecision(18, 2);
        _ = entity.Property(k => k.DiscountKind).HasConversion<int?>();
        _ = entity.Property(k => k.DiscountExpectedAt);
        _ = entity.Property(k => k.CashbackOnInvoice).HasDefaultValue(false);
        _ = entity.Property(k => k.CardCreditKind);
        _ = entity.Property(k => k.OriginalPurchaseId);
        _ = entity.Property(k => k.OffsetsExpense).HasDefaultValue(false);
        _ = entity.Ignore(k => k.CardCredit);
        _ = entity.Ignore(k => k.ReducesSpending);
        _ = entity.Ignore(k => k.GrossValue);
        _ = entity.Ignore(k => k.Cashback);
        _ = entity.Property(k => k.IsCashbackCredit).HasDefaultValue(false);
        _ = entity.Ignore(k => k.ResultType);
        _ = entity.Ignore(k => k.ResultValue);

        _ = entity.Property(k => k.Origin).HasConversion<int>().HasDefaultValue(Andor.Accounts.Domain.FinancialMovements.MovementOrigin.Manual);

        _ = entity.Property(x => x.OriginDetail)
            .HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.FinancialMovement.OriginDetail"))
            .HasMaxLength(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.EncryptedLength(260));

        // The dashboard reads (DashboardQueries, BudgetActualsQueries) seek on these and read no other column, so the
        // columns they use are included (no key lookup, no scan of the other accounts' movements).
        // By date: the movements of a month and of the upcoming window, the balance before a date, the actuals of a year.
        _ = entity.HasIndex(x => new { x.AccountId, x.Date })
            .IncludeProperties(x => new
            {
                x.Name, x.Value, x.Type, x.Status, x.PaymentMethodId, x.SubCategoryId, x.InvoiceYear, x.InvoiceMonth, x.IsDeleted,
            });

        // Invoice payments of the cards' invoices (a range on InvoiceYear).
        _ = entity.HasIndex(x => new { x.AccountId, x.InvoiceCardId, x.InvoiceYear, x.InvoiceMonth })
            .IncludeProperties(x => new { x.Status, x.PaymentMethodId, x.IsDeleted });

        // Card purchases of the cards' invoices (a range on InvoiceYear).
        _ = entity.HasIndex(x => new { x.AccountId, x.PaymentMethodId, x.InvoiceYear, x.InvoiceMonth })
            .IncludeProperties(x => new { x.Date, x.Name, x.Value, x.Type, x.Status, x.SubCategoryId, x.IsDeleted });

        // The latest movements of an account (dashboard "recent"): the first rows of this index.
        _ = entity.HasIndex(x => new { x.AccountId, x.CreatedAt }, "IX_FinancialMovement_AccountId_CreatedAt")
            .IsDescending(false, true)
            .HasFilter("[IsDeleted] = CAST(0 AS bit)");

        _ = entity.Property(k => k.PaymentMethodId)
            .HasConversion(id => id.Value, value => PaymentMethodId.Load(value));

        _ = entity.HasOne(x => x.PaymentMethod)
            .WithMany()
            .HasForeignKey(x => x.PaymentMethodId)
            .IsRequired();

        _ = entity.Property(k => k.AccountId)
            .HasConversion(id => id.Value, value => AccountId.Load(value));

        _ = entity.HasOne(x => x.Account)
            .WithMany()
            .HasForeignKey(x => x.AccountId)
            .IsRequired();

        _ = entity.Property(k => k.Value)
            .HasColumnType("decimal(18,2)");

        _ = entity.Property(k => k.Status)
            .HasConversion(id => id.Key, value => MovementStatus.GetByKey<MovementStatus>(value));

        _ = entity.Property(k => k.IsDeleted);

        _ = entity.Property(k => k.TransferKind).HasConversion<int?>();

        _ = entity.Property(k => k.IsRepaidInInstallments);
        _ = entity.Property(k => k.InvoiceIsManual);
        _ = entity.Property(k => k.SplitPayments);
        _ = entity.Property(k => k.AutoRealize);
        _ = entity.HasIndex(k => new { k.AutoRealize, k.Date });
        _ = entity.Property(k => k.PrincipalValue).HasColumnType("decimal(18,2)");
        _ = entity.Ignore(k => k.IsAdvanceRepayment);

        // The fee of a card cash advance points to the advance. No cascade in the database: deleting, restoring and
        // purging the parent takes its children along in the domain (and in the purge job).
        _ = entity.Property(k => k.ParentMovementId)
            .HasConversion(
                id => id == null ? (Guid?)null : id.Value.Value,
                value => value == null ? (FinancialMovementId?)null : FinancialMovementId.Load(value.Value));

        _ = entity.HasOne<FinancialMovement>()
            .WithMany()
            .HasForeignKey(x => x.ParentMovementId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        _ = entity.HasIndex(x => x.ParentMovementId);

        _ = entity.Ignore(x => x.IsMultiPayment);
        _ = entity.Ignore(x => x.IsExtraPayment);
        _ = entity.Ignore(x => x.IsTransfer);
        _ = entity.Ignore(x => x.IsCardCashAdvance);
        _ = entity.Ignore(x => x.IsAdvanceFee);
        _ = entity.Ignore(x => x.IsOnCardInvoice);
        _ = entity.Ignore(x => x.IsCreditPurchase);
        _ = entity.Ignore(x => x.IsInvoicePayment);
        _ = entity.Ignore(x => x.AffectsBalance);
        _ = entity.Ignore(x => x.CountsInCategories);
        _ = entity.Ignore(x => x.CountsInResult);
        _ = entity.Ignore(x => x.IsSplit);
        _ = entity.Ignore(x => x.EditedByOther);
        _ = entity.Ignore(x => x.PurgeAt);
    }
}
