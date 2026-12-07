using Andor.Foundation.Domain.ValuesObjects;
using Andor.Onboarding.Domain.Errors;
using Andor.Onboarding.Domain.Events;
using Andor.Onboarding.Domain.ValueObjects;
using Andor.Shared.Lookups;

namespace Andor.Onboarding.Domain.Tests.SignupRequests;

/// <summary>Epic #278: a sign-up from an invite link is verified by the invite, never by a code.</summary>
public class SignupRequestFromInviteTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

    private static InviteSignup Invite(Guid? inviteId = null) => new(inviteId ?? Guid.NewGuid(), Guid.NewGuid(), "ticket-hash",
        Now.AddMinutes(30), MarketingOptIn: false, TermsAndConditionsAccepted: true, PrivacyPolicyAccepted: true);

    [Fact]
    public async Task NewFromInvite_IsVerified_AndRaisesTheVerifiedEventWithTheInvite_WithoutAPersonalAccount()
    {
        var invite = Invite();

        var (result, request) = await SignupRequest.NewFromInviteAsync(SignupRequestId.New(), "Bia Souza", "bia@example.com", "es",
            invite, SignupRequestFixture.CreateDefaultValidator().Object, Now, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.True(request!.IsVerified);
        Assert.Equal(SignupRequest.OriginInvite, request.Origin);
        Assert.Equal(invite.InviteId, request.InviteId);
        Assert.Equal(Now, request.CreatedAt);
        Assert.Empty(request.Events.OfType<SignupCodeGenerated>());
        var verified = Assert.Single(request.Events.OfType<SignupVerifiedDomainEvent>());
        Assert.Equal(invite.UserId, verified.UserId);
        Assert.Equal("bia@example.com", verified.Email);
        Assert.Equal("Bia Souza", verified.Name);
        Assert.Equal("ticket-hash", verified.PasswordSetupTicketHash);
        Assert.Equal(invite.PasswordSetupTicketExpiresAt, verified.PasswordSetupTicketExpiresAt);
        Assert.Equal(Language.GetByISO("es").Id, verified.PreferredLanguageId);
        Assert.Equal(invite.InviteId, verified.InviteId);
        Assert.True(verified.SkipPersonalAccount);
        Assert.True(verified.TermsAndConditionsAccepted);
        Assert.False(verified.MarketingOptIn);
    }

    [Fact]
    public async Task NewFromInvite_WhenValidationFails_CreatesNothing()
    {
        var validator = SignupRequestFixture.CreateFailingValidator([new Notification("Name", "required", SignupErrorCodes.InvalidCode)]);

        var (result, request) = await SignupRequest.NewFromInviteAsync(SignupRequestId.New(), "Bia", "bia@example.com", "en", Invite(),
            validator.Object, Now, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Null(request);
    }

    [Fact]
    public async Task VerifyFromInvite_CompletesAPendingSignup_RefreshingNameAndLanguage()
    {
        var (_, pending) = await SignupRequestFixture.CreateValidSignupRequestAsync(email: "bia@example.com",
            cancellationToken: TestContext.Current.CancellationToken);
        pending!.ClearEvents();
        var invite = Invite();

        var result = await pending.VerifyFromInviteAsync("Bia S.", "br", invite, SignupRequestFixture.CreateDefaultValidator().Object,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.True(pending.IsVerified);
        Assert.Equal(SignupRequest.OriginInvite, pending.Origin);
        Assert.Equal("Bia S.", pending.Name.Value);
        Assert.Equal("br", pending.PreferredLanguage);
        var verified = Assert.Single(pending.Events.OfType<SignupVerifiedDomainEvent>());
        Assert.Equal(invite.InviteId, verified.InviteId);
        Assert.True(verified.SkipPersonalAccount);
    }

    [Fact]
    public async Task VerifyFromInvite_KeepsTheLanguage_WhenNoneIsGiven()
    {
        var (_, pending) = await SignupRequestFixture.CreateValidSignupRequestAsync(preferredLanguage: "es",
            cancellationToken: TestContext.Current.CancellationToken);

        var result = await pending!.VerifyFromInviteAsync("Bia", " ", Invite(), SignupRequestFixture.CreateDefaultValidator().Object,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal("es", pending.PreferredLanguage);
    }

    [Fact]
    public async Task VerifyFromInvite_OfAVerifiedSignup_Fails()
    {
        var (_, request) = await SignupRequestFixture.CreateValidSignupRequestAsync(cancellationToken: TestContext.Current.CancellationToken);
        _ = request!.Verify(request.VerificationCode, Guid.NewGuid(), "hash", Now.AddMinutes(30), "en", true, true, true);
        request.ClearEvents();

        var result = await request.VerifyFromInviteAsync("Bia", "en", Invite(), SignupRequestFixture.CreateDefaultValidator().Object,
            TestContext.Current.CancellationToken);

        Assert.Contains(result.Errors, e => e.Error == SignupErrorCodes.AlreadyVerified);
        Assert.Empty(request.Events);
        Assert.Equal(SignupRequest.OriginSelf, request.Origin);
    }

    [Fact]
    public async Task VerifyFromInvite_WhenValidationFails_StaysPending()
    {
        var (_, pending) = await SignupRequestFixture.CreateValidSignupRequestAsync(cancellationToken: TestContext.Current.CancellationToken);
        pending!.ClearEvents();
        var validator = SignupRequestFixture.CreateFailingValidator([new Notification("Name", "required", SignupErrorCodes.InvalidCode)]);

        var result = await pending.VerifyFromInviteAsync("Bia", "en", Invite(), validator.Object, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.False(pending.IsVerified);
        Assert.Empty(pending.Events);
    }

    [Fact]
    public async Task SelfSignup_KeepsTheEventWithoutInvite_AndWithThePersonalAccount()
    {
        var (_, request) = await SignupRequestFixture.CreateValidSignupRequestAsync(cancellationToken: TestContext.Current.CancellationToken);

        _ = request!.Verify(request.VerificationCode, Guid.NewGuid(), "hash", Now.AddMinutes(30), "en", true, true, true);

        var verified = Assert.Single(request.Events.OfType<SignupVerifiedDomainEvent>());
        Assert.Null(verified.InviteId);
        Assert.False(verified.SkipPersonalAccount);
        Assert.Equal(SignupRequest.OriginSelf, request.Origin);
        Assert.Null(request.InviteId);
    }
}
