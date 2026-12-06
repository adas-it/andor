using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Domain.Events;
using Andor.ConfigVault.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace Andor.ConfigVault.Tests.Infrastructure;

public class VaultRepositoryTests
{
    private readonly string _database = $"vault-repository-{Guid.NewGuid():N}";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private VaultContext NewContext()
    {
        var options = new DbContextOptionsBuilder<VaultContext>()
            .UseInMemoryDatabase(_database)
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var context = new VaultContext(options);
        context.Database.EnsureCreated();
        return context;
    }

    private static VaultRepository Repository(VaultContext context) => new(context, NullLogger<VaultRepository>.Instance);

    private static VaultSecretVersion AddSecretWithValue(VaultRepository repository, VaultSecret secret, string protectedValue)
    {
        var version = secret.SetValue(VaultSecretVersion.NewId(), protectedValue, VaultFixture.Admin, VaultFixture.Now);
        repository.Add(secret);
        repository.Add(version);
        return version;
    }

    [Fact]
    public async Task IsEmpty_ShouldBeTrueOnlyUntilASecretOrCredentialIsSaved()
    {
        await using var context = NewContext();
        var repository = Repository(context);
        (await repository.IsEmptyAsync(Ct)).Should().BeTrue();

        repository.Add(VaultFixture.Credential());
        (await repository.SaveAsync(Ct)).Should().BeTrue();

        (await repository.IsEmptyAsync(Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task Secrets_ShouldBeFoundByNameAndListedInNameOrder()
    {
        await using var context = NewContext();
        var repository = Repository(context);
        repository.Add(VaultFixture.Secret("zeta-secret", ("users", "Zeta:Key")));
        repository.Add(VaultFixture.Secret("alpha-secret", ("users", "Alpha:Key")));
        (await repository.SaveAsync(Ct)).Should().BeTrue();

        (await repository.FindSecretAsync("alpha-secret", Ct))!.Assignments
            .Should().ContainSingle(a => a.ConfigurationKey == "Alpha:Key");
        (await repository.FindSecretAsync("missing", Ct)).Should().BeNull();
        (await repository.ListSecretsAsync(Ct)).Select(s => s.Name).Should().Equal("alpha-secret", "zeta-secret");
    }

    [Fact]
    public async Task Versions_ShouldBeFoundByIdWithTheirProtectedValue()
    {
        await using var context = NewContext();
        var repository = Repository(context);
        var version = AddSecretWithValue(repository, VaultFixture.Secret(), "test-protected-value");
        (await repository.SaveAsync(Ct)).Should().BeTrue();

        (await repository.FindVersionAsync(version.Id, Ct))!.ProtectedValue.Should().Be("test-protected-value");
        (await repository.FindVersionAsync(Guid.NewGuid(), Ct)).Should().BeNull();
    }

    [Fact]
    public async Task Credentials_ShouldBeFoundByIdAndListed()
    {
        await using var context = NewContext();
        var repository = Repository(context);
        var credential = VaultFixture.Credential("users");
        repository.Add(credential);
        repository.Add(VaultFixture.Credential("identity"));
        (await repository.SaveAsync(Ct)).Should().BeTrue();

        (await repository.FindCredentialAsync(credential.Id, Ct))!.Service.Should().Be("users");
        (await repository.FindCredentialAsync(VaultCredentialId.New(), Ct)).Should().BeNull();
        (await repository.ListCredentialsAsync(Ct)).Select(c => c.Service).Should().BeEquivalentTo("users", "identity");
    }

    [Fact]
    public async Task ListAssignments_ShouldReturnOnlyTheServicesAssignmentsOfSecretsThatHaveAValue()
    {
        await using var context = NewContext();
        var repository = Repository(context);
        AddSecretWithValue(repository, VaultFixture.Secret("with-value", ("users", "Users:Key"), ("identity", "Identity:Key")), "test-protected-value");
        repository.Add(VaultFixture.Secret("without-value", ("users", "Other:Key")));
        (await repository.SaveAsync(Ct)).Should().BeTrue();

        var assignments = await repository.ListAssignmentsAsync("users", Ct);

        assignments.Should().ContainSingle().Which.Should().Match<VaultAssignment>(
            a => a.SecretName == "with-value" && a.ConfigurationKey == "Users:Key");
        (await repository.ListAssignmentsAsync("unknown-service", Ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task Revision_ShouldStartEmptyAndSurviveARenewalAcrossContexts()
    {
        Guid renewed;
        await using (var context = NewContext())
        {
            var repository = Repository(context);
            (await repository.GetRevisionAsync(Ct)).Should().BeEmpty();

            await repository.RenewRevisionAsync(Ct);
            renewed = await repository.GetRevisionAsync(Ct);
            (await repository.SaveAsync(Ct)).Should().BeTrue();
        }

        renewed.Should().NotBeEmpty();
        await using var other = NewContext();
        (await Repository(other).GetRevisionAsync(Ct)).Should().Be(renewed);
    }

    [Fact]
    public async Task Save_ShouldWriteTheAggregateAuditEventsToTheOutbox()
    {
        await using var context = NewContext();
        var repository = Repository(context);
        AddSecretWithValue(repository, VaultFixture.Secret(), "test-protected-value");

        (await repository.SaveAsync(Ct)).Should().BeTrue();

        var messages = await context.OutboxMessages.ToListAsync(Ct);
        messages.Should().NotBeEmpty();
        messages.Should().OnlyContain(m => m.Type.Contains(nameof(VaultAuditEvent)));
        messages.Should().OnlyContain(m => !m.Content.Contains("test-protected-value"));
    }

    [Fact]
    public async Task AddAudit_ShouldQueueADeniedAuditInTheOutboxOnSave()
    {
        await using var context = NewContext();
        var repository = Repository(context);
        var actor = new VaultActor("credential-1", "users", VaultActor.Service);
        repository.AddAudit(VaultAuditEvent.Create(actor, "bootstrap.read", "users", Guid.NewGuid(), VaultFixture.Now, VaultAuditEvent.Denied));

        (await repository.SaveAsync(Ct)).Should().BeTrue();

        var message = (await context.OutboxMessages.ToListAsync(Ct)).Should().ContainSingle().Subject;
        message.Content.Should().Contain("bootstrap.read").And.Contain(VaultAuditEvent.Denied);
    }

    [Fact]
    public async Task Save_WhenAnotherWriterChangedTheSameCredential_ShouldReportAConflictInsteadOfThrowing()
    {
        var credential = VaultFixture.Credential();
        await using (var seed = NewContext())
        {
            var repository = Repository(seed);
            repository.Add(credential);
            (await repository.SaveAsync(Ct)).Should().BeTrue();
        }

        await using var first = NewContext();
        await using var second = NewContext();
        var firstRepository = Repository(first);
        var secondRepository = Repository(second);
        var firstCopy = await firstRepository.FindCredentialAsync(credential.Id, Ct);
        var secondCopy = await secondRepository.FindCredentialAsync(credential.Id, Ct);

        firstCopy!.MarkUsed(VaultFixture.Now.AddMinutes(1));
        (await firstRepository.SaveAsync(Ct)).Should().BeTrue();
        secondCopy!.Revoke(VaultFixture.Admin, VaultFixture.Now.AddMinutes(2));

        (await secondRepository.SaveAsync(Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task InTransaction_ShouldReturnTheResultOfTheWork()
    {
        await using var context = NewContext();
        var repository = Repository(context);
        var succeededCalls = 0;

        var result = await repository.InTransactionAsync(() => Task.FromResult(42), value =>
        {
            succeededCalls++;
            return value == 42;
        }, Ct);

        result.Should().Be(42);
        succeededCalls.Should().Be(1);
    }

    [Fact]
    public async Task InTransaction_WhenTheWorkFails_ShouldStillReturnItsResult()
    {
        await using var context = NewContext();

        var result = await Repository(context).InTransactionAsync(() => Task.FromResult("failed"), _ => false, Ct);

        result.Should().Be("failed");
    }

    [Fact]
    public async Task InTransaction_WithoutWorkOrPredicate_ShouldThrow()
    {
        await using var context = NewContext();
        var repository = Repository(context);

        var noWork = () => repository.InTransactionAsync<int>(null!, _ => true, Ct);
        var noPredicate = () => repository.InTransactionAsync(() => Task.FromResult(1), null!, Ct);

        await noWork.Should().ThrowAsync<ArgumentNullException>();
        await noPredicate.Should().ThrowAsync<ArgumentNullException>();
    }
}
