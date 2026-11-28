using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Andor.Identity.Tests;

public sealed class AuditTrailTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Record_stores_the_entry_with_names_resolved_from_the_database()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        var actor = await AccountFixture.CreateAsync(accounts, "alice");
        var target = await AccountFixture.CreateAsync(accounts, "bob");
        var audit = AccountFixture.Audit(db, clock);

        await audit.RecordAsync(
            new AuditRecord(AuditCategories.Account, AuditActions.UserDisabled, AuditOutcomes.Success, actor.Id,
                TargetType: AuditTargets.User, TargetId: target.Id.ToString("D")),
            Ct);

        var entry = await db.AuditEntries.SingleAsync(Ct);
        entry.ActorName.Should().Be("alice");
        entry.TargetName.Should().Be("bob");
        entry.OccurredAt.Should().Be(clock.Now.UtcDateTime);
    }

    [Fact]
    public async Task List_returns_newest_first_and_pages()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var audit = AccountFixture.Audit(db, clock);
        for (var index = 0; index < 5; index++)
        {
            await audit.RecordAsync(new AuditRecord(AuditCategories.Account, AuditActions.UserEnabled, AuditOutcomes.Success, Details: $"n{index}"), Ct);
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        var page = await audit.ListAsync(new AuditFilter(Page: 2, PageSize: 2), Ct);

        page.Total.Should().Be(5);
        page.Items.Select(item => item.Details).Should().Equal("n2", "n1");
    }

    [Fact]
    public async Task List_filters_by_category_outcome_and_period()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var audit = AccountFixture.Audit(db, clock);
        await audit.RecordAsync(new AuditRecord(AuditCategories.Group, AuditActions.GroupMemberAdded, AuditOutcomes.Denied), Ct);
        clock.Advance(TimeSpan.FromDays(2));
        await audit.RecordAsync(new AuditRecord(AuditCategories.Authentication, AuditActions.SignInFailed, AuditOutcomes.Failure), Ct);

        (await audit.ListAsync(new AuditFilter(Category: AuditCategories.Group), Ct)).Total.Should().Be(1);
        (await audit.ListAsync(new AuditFilter(Outcome: AuditOutcomes.Failure), Ct)).Total.Should().Be(1);
        (await audit.ListAsync(new AuditFilter(From: clock.Now.UtcDateTime.AddDays(-1)), Ct)).Total.Should().Be(1);
        (await audit.ListAsync(new AuditFilter(To: clock.Now.UtcDateTime.AddDays(-1)), Ct)).Total.Should().Be(1);
    }

    [Fact]
    public async Task List_clamps_the_page_size()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var audit = AccountFixture.Audit(db, clock);

        var page = await audit.ListAsync(new AuditFilter(Page: 0, PageSize: 100000), Ct);

        page.PageSize.Should().Be(AuditTrail.MaximumPageSize);
        page.Page.Should().Be(1);
    }

    [Fact]
    public async Task A_failure_to_audit_never_breaks_the_operation()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var audit = AccountFixture.Audit(db, clock);
        await db.DisposeAsync();

        var act = () => audit.RecordAsync(new AuditRecord(AuditCategories.Account, AuditActions.UserCreated, AuditOutcomes.Success), Ct);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Adding_a_member_to_a_group_is_audited_with_actor_and_target()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var audit = AccountFixture.Audit(db, clock);
        var accounts = AccountFixture.Service(db, clock, audit: audit);
        var groups = AccountFixture.Groups(db, clock, audit: audit);
        var admin = await AccountFixture.CreateAsync(accounts, "root", IdentityGroups.Admin);
        var user = await AccountFixture.CreateAsync(accounts, "carol");

        var result = await groups.AddAsync(admin.Id, user.Id, IdentityGroups.Admin, Ct);

        result.Succeeded.Should().BeTrue();
        var entry = await db.AuditEntries.SingleAsync(item => item.Action == AuditActions.GroupMemberAdded, Ct);
        entry.Outcome.Should().Be(AuditOutcomes.Success);
        entry.ActorName.Should().Be("root");
        entry.TargetName.Should().Be("carol");
        entry.Details.Should().Contain(IdentityGroups.Admin);
    }

    [Fact]
    public async Task A_non_administrator_attempting_to_elevate_themselves_is_denied_and_audited()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var audit = AccountFixture.Audit(db, clock);
        var accounts = AccountFixture.Service(db, clock, audit: audit);
        var groups = AccountFixture.Groups(db, clock, audit: audit);
        var user = await AccountFixture.CreateAsync(accounts, "mallory");

        var result = await groups.AddAsync(user.Id, user.Id, IdentityGroups.Admin, Ct);

        result.Succeeded.Should().BeFalse();
        (await groups.IsAdministratorAsync(user.Id, Ct)).Should().BeFalse();
        var entry = await db.AuditEntries.SingleAsync(item => item.Action == AuditActions.GroupMemberAdded, Ct);
        entry.Outcome.Should().Be(AuditOutcomes.Denied);
        entry.ActorName.Should().Be("mallory");
    }

    [Fact]
    public async Task Removing_a_member_from_a_group_is_audited()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var audit = AccountFixture.Audit(db, clock);
        var accounts = AccountFixture.Service(db, clock, audit: audit);
        var groups = AccountFixture.Groups(db, clock, audit: audit);
        var admin = await AccountFixture.CreateAsync(accounts, "root", IdentityGroups.Admin);
        var other = await AccountFixture.CreateAsync(accounts, "dave", IdentityGroups.Admin);

        var result = await groups.RemoveAsync(admin.Id, other.Id, IdentityGroups.Admin, Ct);

        result.Succeeded.Should().BeTrue();
        (await db.AuditEntries.SingleAsync(item => item.Action == AuditActions.GroupMemberRemoved, Ct))
            .Outcome.Should().Be(AuditOutcomes.Success);
    }

    [Fact]
    public async Task Failed_and_successful_sign_ins_and_lockout_are_audited()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var audit = AccountFixture.Audit(db, clock);
        var accounts = AccountFixture.Service(db, clock, audit: audit);
        var user = await AccountFixture.CreateAsync(accounts, "erin");

        var attempts = accounts.Options.Lockout.MaxFailedAttempts;
        for (var attempt = 0; attempt < attempts; attempt++)
            await accounts.CheckPasswordAsync("erin", "wrong-password", Ct);

        (await db.AuditEntries.CountAsync(item => item.Action == AuditActions.SignInFailed, Ct)).Should().Be(Math.Max(1, attempts));
        (await db.AuditEntries.CountAsync(item => item.Action == AuditActions.AccountLocked, Ct)).Should().Be(1);

        clock.Advance(TimeSpan.FromMinutes(accounts.Options.Lockout.DurationMinutes + 1));
        var (status, signedIn) = await accounts.CheckPasswordAsync("erin", AccountFixture.StrongPassword, Ct);
        status.Should().Be(PasswordCheckStatus.Succeeded);
        await accounts.CompleteSignInAsync(signedIn!, Ct);

        (await db.AuditEntries.CountAsync(item => item.Action == AuditActions.SignInSucceeded && item.ActorId == user.Id, Ct)).Should().Be(1);
    }

    [Fact]
    public async Task Failures_for_unknown_accounts_are_not_stored()
    {
        var clock = AccountFixture.Clock();
        await using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock, audit: AccountFixture.Audit(db, clock));

        var (status, _) = await accounts.CheckPasswordAsync("nobody", "whatever-1", Ct);

        status.Should().Be(PasswordCheckStatus.Failed);
        (await db.AuditEntries.CountAsync(Ct)).Should().Be(0);
    }

    [Fact]
    public async Task Recording_a_forbidden_result_stores_a_denied_entry_with_the_error_codes()
    {
        var clock = AccountFixture.Clock();
        await using var db = AccountFixture.Database();
        var audit = AccountFixture.Audit(db, clock);
        var forbidden = new AccountResult(AccountOutcome.Forbidden, [AccountErrors.GroupManagementForbidden]);

        await audit.RecordResultAsync(
            AuditCategories.ExternalProvider, AuditActions.MappingCreated, forbidden, Guid.NewGuid(),
            AuditTargets.GroupMapping, Guid.NewGuid().ToString("D"), "entra", cancellationToken: Ct);

        var entry = await db.AuditEntries.SingleAsync(Ct);
        entry.Outcome.Should().Be(AuditOutcomes.Denied);
        entry.Details.Should().Contain(AccountErrors.GroupManagementForbidden);
    }
}
