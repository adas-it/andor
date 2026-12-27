using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

public class CommandsAccountRepository(AccountsContext context) : ICommandsAccountRepository
{
    protected readonly DbSet<Account> DbSet = context.Set<Account>();

    public Task<Account?> GetByIdAsync(AccountId id, CancellationToken cancellationToken)
    {
        var entity = DbSet
            .Include(x => x.Categories)
            .Include(x => x.SubCategories)
            .Include(x => x.PaymentMethods)
            .Include(x => x.Members)
            .Include(x => x.Invites)
            .Include(x => x.Currency)
            // One query per collection: joined, they multiply every category by every member, invite...
            .AsSplitQuery()
            .FirstOrDefault(x => x.Id == id);

        return Task.FromResult<Account?>(entity);
    }

    public Task<FinancialMovement?> GetFinancialMovementByIdAsync(FinancialMovementId id, CancellationToken cancellationToken)
    {
        // IgnoreAutoIncludes (here and in the other movement loads): the account's collections are AutoInclude, so
        // Include(x => x.Account) joined every category, subcategory, payment method, member and invite in one query.
        // AsNoTracking: FinancialMovement.Validate() requires Account (and Edit() requires
        // SubCategory/PaymentMethod) to be non-null, so the Include below can't just be dropped —
        // but loading it as a *tracked* query used to eagerly track a second, freshly-loaded
        // Account instance in this context. PersistAsync's TrackOrMergeState would then find that
        // instance already tracked under the same key as the actor's long-lived _account and
        // silently merge into it instead of attaching _account itself — dropping whatever domain
        // events _account had just raised (e.g. RemoveFinancialMovement's
        // AccountFinancialMovementRemovedDomainEvent never reached the Outbox). Loading untracked
        // keeps the navigations populated for domain validation while leaving PersistAsync free to
        // attach the real, event-carrying instances explicitly.
        var entity = context.Set<FinancialMovement>()
            .IgnoreQueryFilters()
            .Include(x => x.SubCategory!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory.Category)
            .Include(x => x.PaymentMethod)
            .Include(x => x.Account)
            .IgnoreAutoIncludes()
            .AsNoTracking()
            .FirstOrDefault(x => x.Id.Equals(id));

        return Task.FromResult(entity);
    }

    public Task<bool> UserHasAnyAccountAsync(Guid userId, CancellationToken cancellationToken)
        => context.Set<AccountUser>().AnyAsync(x => x.UserId == userId, cancellationToken);

    public async Task<long> CountMovementsAsync(AccountId accountId, IReadOnlyCollection<SubCategoryId>? subCategoryIds,
        PaymentMethodId? paymentMethodId, CancellationToken cancellationToken)
    {
        var query = context.Set<FinancialMovement>().AsNoTracking().Where(x => x.AccountId == accountId && !x.IsDeleted);
        if (subCategoryIds is { Count: > 0 })
        {
            var nullable = subCategoryIds.Select(x => (SubCategoryId?)x).ToList();
            var plain = subCategoryIds.ToList();
            query = query.Where(x => nullable.Contains(x.SubCategoryId) || x.Lines.Any(l => plain.Contains(l.SubCategoryId)));
        }
        else if (subCategoryIds is { Count: 0 } && paymentMethodId is null)
        {
            return 0;
        }

        if (paymentMethodId is { } pm)
        {
            query = query.Where(x => x.PaymentMethodId == pm);
        }

        return await query.LongCountAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<FinancialMovement>> TrashedMovementsAsync(AccountId accountId,
        IReadOnlyCollection<SubCategoryId>? subCategoryIds, PaymentMethodId? paymentMethodId, DateTime utcNow,
        CancellationToken cancellationToken)
    {
        var limit = utcNow.AddDays(-FinancialMovement.TrashDays);
        var trash = context.Set<FinancialMovement>()
            .IgnoreQueryFilters()
            .Include(x => x.SubCategory!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory.Category)
            .Include(x => x.PaymentMethod)
            .Include(x => x.Account)
            .IgnoreAutoIncludes()
            .AsNoTracking()
            .Where(x => x.AccountId == accountId && x.IsDeleted && (x.DeletedAt == null || x.DeletedAt >= limit));

        List<FinancialMovement> found;
        if (paymentMethodId is { } method)
        {
            var card = (PaymentMethodId?)method;
            found = await trash.Where(x => x.PaymentMethodId == method || x.InvoiceCardId == card).ToListAsync(cancellationToken);
        }
        else if (subCategoryIds is { Count: > 0 })
        {
            var nullable = subCategoryIds.Select(x => (SubCategoryId?)x).ToList();
            var plain = subCategoryIds.ToList();
            found = await trash.Where(x => nullable.Contains(x.SubCategoryId) || x.Lines.Any(l => plain.Contains(l.SubCategoryId)))
                .ToListAsync(cancellationToken);
        }
        else
        {
            return [];
        }

        // a child deleted with its parent (the other payment of a purchase) comes back only with it: the group goes as a whole
        var parentIds = found.Where(x => x.ParentMovementId is not null).Select(x => x.ParentMovementId!.Value).Distinct().ToList();
        if (parentIds.Count > 0)
        {
            var parents = await trash.Where(x => parentIds.Contains(x.Id)).ToListAsync(cancellationToken);
            Add(parents.Where(p => found.Any(c => c.ParentMovementId == p.Id && c.DeletedAt == p.DeletedAt)));
        }

        var above = found.Select(x => (FinancialMovementId?)x.Id).ToList();
        while (above.Count > 0)
        {
            var parentsNow = above;
            above = Add(await trash.Where(x => parentsNow.Contains(x.ParentMovementId)).ToListAsync(cancellationToken));
        }

        return found;

        List<FinancialMovementId?> Add(IEnumerable<FinancialMovement> more)
        {
            var added = more.Where(m => found.TrueForAll(f => f.Id != m.Id)).ToList();
            found.AddRange(added);
            return added.ConvertAll(x => (FinancialMovementId?)x.Id);
        }
    }

    public void AddUpgradeRequest(UpgradeRequest request) => context.Set<UpgradeRequest>().Add(request);

    public Task<UpgradeRequest?> LastUpgradeRequestAsync(AccountId accountId, Guid requestedBy, string reason, CancellationToken cancellationToken)
        => context.Set<UpgradeRequest>().AsNoTracking()
            .Where(x => x.AccountId == accountId.Value && x.RequestedBy == requestedBy && x.Reason == reason)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public void AddImportBatch(Andor.Accounts.Domain.Imports.ImportBatch batch)
        => context.Set<Andor.Accounts.Domain.Imports.ImportBatch>().Add(batch);

    public void AddRecurrence(Andor.Accounts.Domain.RecurringMovements.RecurringMovement recurrence)
        => context.Set<Andor.Accounts.Domain.RecurringMovements.RecurringMovement>().Add(recurrence);

    public void UpdateRecurrence(Andor.Accounts.Domain.RecurringMovements.RecurringMovement recurrence)
        => context.Entry(recurrence).State = EntityState.Modified;

    public Task<Andor.Accounts.Domain.RecurringMovements.RecurringMovement?> GetRecurrenceAsync(Guid recurrenceId,
        CancellationToken cancellationToken)
        => context.Set<Andor.Accounts.Domain.RecurringMovements.RecurringMovement>()
            .FirstOrDefaultAsync(x => x.Id == recurrenceId, cancellationToken);

    public async Task<IReadOnlyList<Andor.Accounts.Domain.RecurringMovements.RecurringMovement>> ActiveRecurrencesAsync(AccountId accountId,
        CancellationToken cancellationToken)
        => await context.Set<Andor.Accounts.Domain.RecurringMovements.RecurringMovement>()
            .Where(x => x.AccountId == accountId.Value && x.IsActive)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<FinancialMovement>> GetChildMovementsAsync(FinancialMovementId parentId, CancellationToken cancellationToken)
    {
        FinancialMovementId? parent = parentId;
        return await context.Set<FinancialMovement>()
            .IgnoreQueryFilters()
            .Include(x => x.SubCategory!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory.Category)
            .Include(x => x.PaymentMethod)
            .Include(x => x.Account)
            .IgnoreAutoIncludes()
            .AsNoTracking()
            .Where(x => x.ParentMovementId == parent)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<FinancialMovement>> RecurrenceMovementsAsync(Guid recurrenceId, CancellationToken cancellationToken)
        => await context.Set<FinancialMovement>()
            .IgnoreQueryFilters()
            .Include(x => x.SubCategory!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory.Category)
            .Include(x => x.PaymentMethod)
            .Include(x => x.Account)
            .IgnoreAutoIncludes()
            .AsNoTracking()
            .Where(x => x.RecurrenceId == recurrenceId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<FinancialMovement>> AutoRealizableMovementsAsync(AccountId accountId, DateOnly today,
        CancellationToken cancellationToken)
    {
        var limit = today.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        return await context.Set<FinancialMovement>()
            .IgnoreQueryFilters()
            .Include(x => x.SubCategory!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory.Category)
            .Include(x => x.PaymentMethod)
            .Include(x => x.Account)
            .IgnoreAutoIncludes()
            .AsNoTracking()
            .Where(x => x.AccountId == accountId && !x.IsDeleted && x.AutoRealize &&
                        x.Status == Andor.Accounts.Domain.MovementStatuses.MovementStatus.Expected && x.Date < limit)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<FinancialMovement>> CardInvoiceMovementsAsync(AccountId accountId, PaymentMethodId cardId,
        CancellationToken cancellationToken)
        => await context.Set<FinancialMovement>()
            .IgnoreQueryFilters()
            .Include(x => x.SubCategory!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory.Category)
            .Include(x => x.PaymentMethod)
            .Include(x => x.Account)
            .IgnoreAutoIncludes()
            .AsNoTracking()
            .Where(x => x.AccountId == accountId && !x.IsDeleted && x.PaymentMethodId == cardId &&
                        x.InvoiceYear != null && x.InvoiceMonth != null)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlySet<InvoicePeriod.Invoice>> PaidInvoicesAsync(AccountId accountId, PaymentMethodId cardId,
        CancellationToken cancellationToken)
    {
        var card = (PaymentMethodId?)cardId;
        var rows = await context.Set<FinancialMovement>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(x => x.AccountId == accountId && !x.IsDeleted && x.InvoiceCardId == card &&
                        x.Status == Andor.Accounts.Domain.MovementStatuses.MovementStatus.Accomplished && x.InvoiceYear != null && x.InvoiceMonth != null)
            .Select(x => new { Year = x.InvoiceYear!.Value, Month = x.InvoiceMonth!.Value })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new InvoicePeriod.Invoice(r.Year, r.Month)).ToHashSet();
    }

    public Task<IReadOnlySet<InvoicePeriod.Invoice>> SettledInvoicesAsync(AccountId accountId, PaymentMethodId cardId,
        CancellationToken cancellationToken)
        => InvoiceSettlement.SettledAsync(context.Set<FinancialMovement>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(x => x.AccountId == accountId && !x.IsDeleted),
            context.Set<CardInvoiceStatement>().AsNoTracking().Where(x => x.AccountId == accountId.Value), cardId, cancellationToken);

    public async Task<IReadOnlyList<FinancialMovement>> InstallmentMovementsAsync(AccountId accountId, Guid groupId,
        CancellationToken cancellationToken)
        => await context.Set<FinancialMovement>()
            .IgnoreQueryFilters()
            .Include(x => x.SubCategory!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory.Category)
            .Include(x => x.PaymentMethod)
            .Include(x => x.Account)
            .IgnoreAutoIncludes()
            .AsNoTracking()
            .Where(x => x.AccountId == accountId && x.InstallmentGroupId == groupId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<FinancialMovement>> PayslipMovementsAsync(AccountId accountId, Guid payslipId,
        CancellationToken cancellationToken)
        => await context.Set<FinancialMovement>()
            .IgnoreQueryFilters()
            .Include(x => x.SubCategory!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory.Category)
            .Include(x => x.PaymentMethod)
            .Include(x => x.Account)
            .IgnoreAutoIncludes()
            .AsNoTracking()
            .Where(x => x.AccountId == accountId && x.PayslipId == payslipId)
            .ToListAsync(cancellationToken);

    public void AddAttachment(FinancialMovementAttachment attachment)
        => context.Set<FinancialMovementAttachment>().Add(attachment);

    public void RemoveAttachment(FinancialMovementAttachment attachment)
        => context.Entry(attachment).State = EntityState.Deleted;

    public Task<FinancialMovementAttachment?> GetAttachmentAsync(Guid attachmentId, CancellationToken cancellationToken)
        => context.Set<FinancialMovementAttachment>().FirstOrDefaultAsync(x => x.Id == attachmentId, cancellationToken);

    public async Task<IReadOnlyList<FinancialMovementEvent>> GetMovementEventsAsync(FinancialMovementId movementId,
        CancellationToken cancellationToken)
        => await context.Set<FinancialMovementEvent>().AsNoTracking()
            .Where(x => x.FinancialMovementId == movementId.Value)
            .OrderByDescending(x => x.OccurredAt)
            .ToListAsync(cancellationToken);

    public async Task UpsertFinancialMovement(FinancialMovement entity, CancellationToken cancellationToken)
    {
        // SubCategory/PaymentMethod/Account (and everything reachable from them, e.g.
        // SubCategory.Category) are loaded in a different DbContext instance (actor's Loading
        // scope) than this one, so they arrive detached even though they already exist in the
        // database, and may share a row with something already tracked here. Reconciling state
        // by hand still isn't enough on its own: EF's automatic change detection walks every
        // navigation property of every tracked entity and tries to auto-attach whatever it finds
        // there too, which re-triggers the same "already tracked" conflict for entities we never
        // touched directly (e.g. SubCategory.Category). WithManualStateManagement suspends that
        // so only the explicit Entry().State assignments below take effect.
        using var manualStateManagement = WithManualStateManagement();

        if (entity.SubCategory != null)
        {
            TrackOrMergeState(entity.SubCategory, EntityState.Unchanged);
        }

        TrackOrMergeState(entity.RequiredPaymentMethod, EntityState.Unchanged);
        foreach (var line in entity.Lines)
        {
            TrackOrMergeState(line.SubCategory, EntityState.Unchanged);
        }

        // Don't use context.Upsert/Update here: it cascades into the same reachable navigations
        // above (SubCategory/PaymentMethod/Account) and would try to re-attach whichever instance
        // TrackOrMergeState above didn't end up tracking (e.g. because a different-but-same-key
        // instance from a sibling movement upserted moments earlier is already tracked), throwing the
        // same "already tracked" conflict. Mark this entity's own entry directly instead; its
        // SubCategoryId/PaymentMethodId/AccountId scalar FKs are already set, so the related
        // navigations don't need to be walked for the FK columns to persist correctly.
        var exists = await context.Set<FinancialMovement>().AsNoTracking()
            .AnyAsync(x => x.Id.Equals(entity.Id), cancellationToken);

        context.Entry(entity).State = exists ? EntityState.Modified : EntityState.Added;

        // Lines are replaced as a whole (new ids on every edit).
        var current = entity.Lines.Select(x => x.Id).ToHashSet();
        if (exists)
        {
            var stale = await context.Set<FinancialMovementLine>().AsNoTracking()
                .Where(x => x.FinancialMovementId == entity.Id)
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);
            foreach (var line in entity.Lines)
            {
                context.Entry(line).State = stale.Contains(line.Id) ? EntityState.Unchanged : EntityState.Added;
            }

            // Delete the replaced lines only after the new ones are tracked: tracking a new line runs EF's fixup on the
            // movement's lines, which brought the already-Deleted old lines back to Unchanged, so every edit of a split
            // movement kept the old lines and added the new ones (the lines doubled on each save).
            foreach (var id in stale.Where(id => !current.Contains(id)))
            {
                var row = context.Set<FinancialMovementLine>().Local.FirstOrDefault(x => x.Id == id)
                          ?? await context.Set<FinancialMovementLine>().FirstAsync(x => x.Id == id, cancellationToken);
                context.Entry(row).State = EntityState.Deleted;
            }
        }
        else
        {
            foreach (var line in entity.Lines)
            {
                context.Entry(line).State = EntityState.Added;
            }
        }
    }

    /// <summary>
    /// Tracks <paramref name="entity"/> under the given state, unless a *different* instance for
    /// the same row is already tracked in this context — e.g. this FinancialMovement's own
    /// SubCategory/Account (Include-loaded alongside it) versus the SubCategory/Account instance
    /// handed in from a separate load (the actor's Loading scope, or a sibling entity upserted
    /// moments earlier in the same persist operation). EF's identity map only allows one tracked
    /// instance per key, so when that happens, fold this instance's current values into the one
    /// already tracked instead of attaching a duplicate (which would throw "already tracked").
    /// </summary>
    private void TrackOrMergeState<TEntity>(TEntity entity, EntityState state)
        where TEntity : class
    {
        var entry = context.Entry(entity);

        if (entry.State != EntityState.Detached)
        {
            entry.State = state;
            return;
        }

        var key = entry.Metadata.FindPrimaryKey()!;
        var keyValues = key.Properties.Select(p => entry.Property(p.Name).CurrentValue).ToArray();

        var existing = context.ChangeTracker.Entries<TEntity>().FirstOrDefault(e =>
            !ReferenceEquals(e.Entity, entity) &&
            key.Properties.Select(p => e.Property(p.Name).CurrentValue).SequenceEqual(keyValues));

        if (existing != null)
        {
            existing.CurrentValues.SetValues(entity);

            // Only an explicit "this changed" request should override the existing tracking's
            // state; a mere Unchanged request (the FK-navigation case above) shouldn't downgrade
            // an existing Added/Modified entry back to Unchanged.
            if (state != EntityState.Unchanged)
                existing.State = state;

            return;
        }

        entry.State = state;
    }

    public async Task PersistAsync(Account entity, CancellationToken cancellationToken)
    {
        var exists = await DbSet.AsNoTracking().AnyAsync(x => x.Id == entity.Id, cancellationToken);

        if (!exists)
        {
            _ = DbSet.Add(entity);
            _ = await context.SaveChangesAsync(cancellationToken);
            return;
        }

        // Account is loaded/mutated in a different DbContext instance than the one used to
        // persist it (fresh scope per actor command), so the child collections (join entities
        // with client-assigned, non-DB-generated composite keys) arrive detached. A blind
        // context.Upsert/Update on the root would walk the whole graph and mark every reachable
        // entity as Modified (EF can't tell "new" from "existing" once the key is already set),
        // which turns newly-added rows (e.g. AccountCategory) into no-op UPDATEs that silently
        // affect zero rows. Reconcile each collection explicitly instead.
        //
        // Mark the root's own entry directly rather than context.Attach(entity): Attach cascades
        // into every reachable navigation, including AccountSubCategory.SubCategory/AccountPaymentMethod.PaymentMethod
        // master rows, which may already be tracked under a different instance in this context
        // (e.g. a financial movement upserted earlier in the same persist operation). See
        // WithManualStateManagement for why that's also not enough on its own.
        //
        // Use TrackOrMergeState rather than a direct Entry().State assignment: this same context
        // could in principle already be tracking a *different* Account instance for this row —
        // attaching this one directly would throw "already tracked". (GetFinancialMovementByIdAsync
        // loads its Account Include with AsNoTracking so this doesn't happen on the edit/delete-movement
        // paths; see the comment there.)
        using var manualStateManagement = WithManualStateManagement();

        // The pending events say what changed: only that is read and written.
        var write = AccountChanges.Of(entity);

        if (write.HasFlag(AccountWrite.Root))
        {
            TrackOrMergeState(entity, EntityState.Modified);
        }
        else
        {
            // tracked so its events reach the Outbox; a movement only moves the last update time
            TrackOrMergeState(entity, EntityState.Unchanged);
            context.Entry(entity).Property(x => x.LastUpdate).IsModified = true;
        }

        if (write.HasFlag(AccountWrite.Categories))
        {
            await ReconcileCategoriesAsync(entity, cancellationToken);
        }

        if (write.HasFlag(AccountWrite.SubCategories))
        {
            await ReconcileSubCategoriesAsync(entity, cancellationToken);
        }

        if (write.HasFlag(AccountWrite.PaymentMethods))
        {
            await ReconcilePaymentMethodsAsync(entity, cancellationToken);
        }

        if (write.HasFlag(AccountWrite.Members))
        {
            await ReconcileMembersAsync(entity, cancellationToken);
        }

        _ = await context.SaveChangesAsync(cancellationToken);
        entity.ClearModifiedClassification();
    }

    private async Task ReconcileCategoriesAsync(Account entity, CancellationToken cancellationToken)
    {
        // Links and entities edited or soft-deleted by the account (UpdateCategory, DeletePaymentMethod, ...) are saved
        // as Modified; everything else stays Unchanged. The master lookups ignore the soft-delete filter: a row deleted
        // in an earlier command is still in the table, and treating it as new would insert it again.
        await ReconcileChildStatesAsync(
            entity.Categories,
            x => x.CategoryId,
            context.Set<AccountCategory>().Where(x => x.AccountId == entity.Id).Select(x => x.CategoryId),
            cancellationToken,
            isModified: x => entity.ModifiedCategoryIds.Contains(x.CategoryId.Value));

        // The join row above (AccountCategory) is one thing; for a *custom* category (as opposed
        // to attaching an already-seeded template) the master Category row itself is also new and
        // needs its own Added state — TrackOrMergeState only ever touches the entity passed to it,
        // so without this the join row would insert a CategoryId that never got a matching Category
        // row, and the category would silently vanish from Includes on the next read.
        var categoryIds = entity.Categories.Select(x => x.CategoryId).ToList();
        await ReconcileChildStatesAsync(
            entity.Categories.Select(x => x.Category).OfType<Category>(),
            x => x.Id,
            context.Set<Category>().IgnoreQueryFilters().Where(x => categoryIds.Contains(x.Id)).Select(x => x.Id),
            cancellationToken,
            isModified: x => entity.ModifiedCategoryIds.Contains(x.Id.Value) && !x.IsTemplate);

    }

    private async Task ReconcileSubCategoriesAsync(Account entity, CancellationToken cancellationToken)
    {
        await ReconcileChildStatesAsync(
            entity.SubCategories,
            x => x.SubCategoryId,
            context.Set<AccountSubCategory>().Where(x => x.AccountId == entity.Id).Select(x => x.SubCategoryId),
            cancellationToken,
            isModified: x => entity.ModifiedSubCategoryIds.Contains(x.SubCategoryId.Value));

        var subCategoryIds = entity.SubCategories.Select(x => x.SubCategoryId).ToList();
        await ReconcileChildStatesAsync(
            entity.SubCategories.Select(x => x.SubCategory).OfType<SubCategory>(),
            x => x.Id,
            context.Set<SubCategory>().IgnoreQueryFilters().Where(x => subCategoryIds.Contains(x.Id)).Select(x => x.Id),
            cancellationToken,
            isModified: x => entity.ModifiedSubCategoryIds.Contains(x.Id.Value) && !x.IsTemplate);

    }

    private async Task ReconcilePaymentMethodsAsync(Account entity, CancellationToken cancellationToken)
    {
        await ReconcileChildStatesAsync(
            entity.PaymentMethods,
            x => x.PaymentMethodId,
            context.Set<AccountPaymentMethod>().Where(x => x.AccountId == entity.Id).Select(x => x.PaymentMethodId),
            cancellationToken,
            isModified: x => entity.ModifiedPaymentMethodIds.Contains(x.PaymentMethodId.Value));

        var paymentMethodIds = entity.PaymentMethods.Select(x => x.PaymentMethodId).ToList();
        await ReconcileChildStatesAsync(
            entity.PaymentMethods.Select(x => x.PaymentMethod).OfType<PaymentMethod>(),
            x => x.Id,
            context.Set<PaymentMethod>().IgnoreQueryFilters().Where(x => paymentMethodIds.Contains(x.Id)).Select(x => x.Id),
            cancellationToken,
            isModified: x => entity.ModifiedPaymentMethodIds.Contains(x.Id.Value) && !x.IsTemplate);

    }

    private async Task ReconcileMembersAsync(Account entity, CancellationToken cancellationToken)
    {
        // Members and invites change after creation (role, accepted/rejected/cancelled invite), so existing rows are
        // saved as Modified; as Unchanged an accepted invite stayed pending in the database.
        await ReconcileChildStatesAsync(
            entity.Members,
            x => x.UserId,
            context.Set<AccountUser>().Where(x => x.AccountId == entity.Id).Select(x => x.UserId),
            cancellationToken,
            EntityState.Modified);

        // members removed from the collection (remove member, leave) are deleted: reconciling only sees the ones still there
        var memberIds = entity.Members.Select(x => x.UserId).ToList();
        var removedMembers = await context.Set<AccountUser>()
            .Where(x => x.AccountId == entity.Id && !memberIds.Contains(x.UserId))
            .ToListAsync(cancellationToken);
        foreach (var removed in removedMembers)
        {
            context.Entry(removed).State = EntityState.Deleted;
        }

        await ReconcileChildStatesAsync(
            entity.Invites,
            x => x.Id,
            context.Set<Invite>().Where(x => x.AccountId == entity.Id).Select(x => x.Id),
            cancellationToken,
            EntityState.Modified);
    }

    /// <summary>
    /// Suspends EF's automatic change detection for the returned scope's lifetime. Every entity
    /// touched by UpsertFinancialMovement/PersistAsync gets an explicit Entry().State assignment,
    /// so automatic detection isn't needed for correctness — and it's actively harmful here: EF
    /// runs it lazily (on the next ChangeTracker.Entries()/SaveChanges() call) and, as part of it,
    /// walks every navigation property of every tracked entity and auto-attaches whatever it
    /// finds, which throws the same "already tracked under a different instance" conflict for
    /// entities never explicitly touched (e.g. a tracked SubCategory's own Category navigation
    /// pointing at yet another detached, different-context instance of an already-tracked row).
    /// SaveChangesAsync still honors this flag, so it's kept disabled through the trailing save.
    /// </summary>
    private IDisposable WithManualStateManagement()
    {
        var previous = context.ChangeTracker.AutoDetectChangesEnabled;
        context.ChangeTracker.AutoDetectChangesEnabled = false;

        return new Restorer(() => context.ChangeTracker.AutoDetectChangesEnabled = previous);
    }

    private sealed class Restorer(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }

    private async Task ReconcileChildStatesAsync<TChild, TKey>(
        IEnumerable<TChild> children,
        Func<TChild, TKey> keySelector,
        IQueryable<TKey> existingKeysQuery,
        CancellationToken cancellationToken,
        EntityState existingState = EntityState.Unchanged,
        Func<TChild, bool>? isModified = null)
        where TChild : class
    {
        var childList = children.ToList();

        if (childList.Count == 0)
            return;

        var existingKeys = (await existingKeysQuery.ToListAsync(cancellationToken)).ToHashSet();

        foreach (var child in childList)
        {
            // TrackOrMergeState, not a direct Entry().State assignment: Account (and its
            // AutoInclude-configured navigations) may already have brought a *different* instance
            // of this same join row into this context — e.g. via FinancialMovement.Account,
            // Include-loaded moments earlier in the same operation — which would otherwise throw
            // "already tracked" here exactly as it does for the FK-navigation entities above.
            EntityState state;
            if (existingKeys.Contains(keySelector(child)))
            {
                state = isModified?.Invoke(child) == true ? EntityState.Modified : existingState;
            }
            else
            {
                state = EntityState.Added;
            }

            TrackOrMergeState(child, state);
        }
    }
}
