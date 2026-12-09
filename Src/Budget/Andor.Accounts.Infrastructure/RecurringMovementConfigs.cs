using Andor.Accounts.Application.Movements;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.RecurringMovements;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Andor.Accounts.Infrastructure;

public class RecurringMovementConfig : IEntityTypeConfiguration<RecurringMovement>
{
    public void Configure(EntityTypeBuilder<RecurringMovement> entity)
    {
        _ = entity.ToTable(nameof(RecurringMovement), "Accounts");
        _ = entity.HasKey(x => x.Id);
        _ = entity.Property(x => x.Id).ValueGeneratedNever();
        _ = entity.Property(x => x.Name)
            .HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.RecurringMovement.Name"))
            .HasMaxLength(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.EncryptedLength(120))
            .IsRequired();
        _ = entity.Property(x => x.Description)
            .HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.RecurringMovement.Description"))
            .HasMaxLength(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.EncryptedLength(500));
        _ = entity.Property(x => x.Value).HasPrecision(18, 2);
        _ = entity.Property(x => x.LinesJson).HasConversion(Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Converter("Accounts.RecurringMovement.LinesJson")).IsRequired();
        _ = entity.Ignore(x => x.Lines);
        _ = entity.HasIndex(x => new { x.AccountId, x.IsActive });
    }
}

public class RecurringMovementQueries(AccountsContext context) : IRecurringMovementQueries
{
    public Task<RecurringMovement?> GetAsync(AccountId accountId, Guid recurrenceId, CancellationToken cancellationToken)
        => context.Set<RecurringMovement>().AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == recurrenceId && x.AccountId == accountId.Value, cancellationToken);

    public async Task<IReadOnlyList<Guid>> AccountsWithActiveAsync(CancellationToken cancellationToken)
        => await context.Set<RecurringMovement>().Where(x => x.IsActive).Select(x => x.AccountId).Distinct()
            .ToListAsync(cancellationToken);
}
