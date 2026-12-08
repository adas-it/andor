using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Onboarding.Domain.Errors;
using Andor.Onboarding.Domain.Events;
using Andor.Onboarding.Domain.ValueObjects;
using Andor.Shared.Lookups;

namespace Andor.Onboarding.Domain;

/// <summary>
/// Represents a pending sign-up started from the public landing page: a name/email pair
/// waiting for the 6-digit code (sent by e-mail) to be confirmed. The password is not part of it: it is set on
/// Identity afterwards, authorized by the one-time ticket whose hash this aggregate publishes.
/// </summary>
public class SignupRequest : AggregateRoot<SignupRequestId>
{
    /// <summary>Started on the landing page and confirmed by the e-mail code.</summary>
    public const string OriginSelf = "self";

    /// <summary>Created from an invite link: the invite proves the e-mail (Epic #278).</summary>
    public const string OriginInvite = "invite";

    /// <summary>How long an e-mailed code can be used.</summary>
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(15);

    /// <summary>Wrong codes accepted before a new code has to be requested.</summary>
    public const int MaxCodeAttempts = 5;

    /// <summary>Codes one e-mail can receive per <see cref="CodeWindow"/>, so the attempts cannot be renewed at will.</summary>
    public const int MaxCodesPerWindow = 5;

    public static readonly TimeSpan CodeWindow = TimeSpan.FromHours(1);

    public Name Name { get; private set; }
    public Email Email { get; private set; }
    public VerificationCode VerificationCode { get; private set; }
    public string PreferredLanguage { get; private set; }
    public Guid PreferredLanguageId => Language.GetByISO(PreferredLanguage).Id;
    public DateTime? CodeExpiresAt { get; private set; }
    public int FailedAttempts { get; private set; }
    public DateTime? CodeWindowStartedAt { get; private set; }
    public int CodesInWindow { get; private set; }
    public bool IsVerified { get; private set; }
    public DateTime CreatedAt { get; private set; }

    /// <summary><see cref="OriginSelf"/> or <see cref="OriginInvite"/>.</summary>
    public string Origin { get; private set; } = OriginSelf;

    /// <summary>The invite of a sign-up from an invite link; null for a self sign-up.</summary>
    public Guid? InviteId { get; private set; }

    /// <summary>
    /// Default parameter less constructor for ORM usage.
    /// </summary>
    protected SignupRequest()
    {
        Name = Name.Empty;
        Email = Email.Empty;
        VerificationCode = VerificationCode.Empty;
        PreferredLanguage = string.Empty;
    }

    private SignupRequest(
        SignupRequestId id,
        Name name,
        Email email,
        VerificationCode verificationCode,
        string preferredLanguage,
        DateTime createdAt)
    {
        Id = id;
        Name = name;
        Email = email;
        VerificationCode = verificationCode;
        PreferredLanguage = preferredLanguage;
        CreatedAt = createdAt;
        IsVerified = false;
    }

    /// <summary>
    /// Starts a new signup request: generates the 6-digit verification code and, on
    /// success, raises <see cref="SignupCodeGenerated"/> so the code gets e-mailed to the
    /// user via the Communications module.
    /// </summary>
    public static async Task<(DomainResult, SignupRequest?)> NewAsync(
        SignupRequestId id,
        Name name,
        Email email,
        string preferredLanguage,
        IOnboardingValidator validator,
        CancellationToken cancellationToken,
        DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;

        var entity = new SignupRequest(
            id,
            name,
            email,
            VerificationCode.Empty,
            preferredLanguage,
            now);
        entity.IssueCode(now);

        var result = await entity.ValidateAsync(validator, cancellationToken);

        if (result.IsSuccess)
        {
            entity.RaiseDomainEvent(SignupCodeGenerated.FromSignupRequest(entity));
        }

        return (result, result.IsSuccess ? entity : null);
    }

    /// <summary>
    /// Creates the sign-up of an invite link, already verified: the invite proved the e-mail, so no code is generated or
    /// sent. On success raises <see cref="SignupVerifiedDomainEvent"/> with the invite and without a personal account.
    /// </summary>
    public static async Task<(DomainResult, SignupRequest?)> NewFromInviteAsync(
        SignupRequestId id,
        Name name,
        Email email,
        string preferredLanguage,
        InviteSignup invite,
        IOnboardingValidator validator,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        var entity = new SignupRequest(id, name, email, VerificationCode.Empty, preferredLanguage, utcNow);

        var result = await entity.ValidateAsync(validator, cancellationToken);
        if (result.IsFailure)
        {
            return (result, null);
        }

        entity.MarkVerifiedFromInvite(invite);
        return (result, entity);
    }

    /// <summary>
    /// Completes a pending (unverified) sign-up of the same e-mail through an invite link instead of the code: the name and
    /// language are refreshed and it is verified as in <see cref="NewFromInviteAsync"/>.
    /// </summary>
    public async Task<DomainResult> VerifyFromInviteAsync(Name name, string preferredLanguage, InviteSignup invite,
        IOnboardingValidator validator, CancellationToken cancellationToken)
    {
        if (IsVerified)
        {
            AddNotification(nameof(IsVerified), "This sign-up request was already verified.", SignupErrorCodes.AlreadyVerified);
            return Validate();
        }

        Name = name;
        if (!string.IsNullOrWhiteSpace(preferredLanguage))
        {
            PreferredLanguage = preferredLanguage;
        }

        var result = await ValidateAsync(validator, cancellationToken);
        if (result.IsSuccess)
        {
            MarkVerifiedFromInvite(invite);
        }

        return result;
    }

    private void MarkVerifiedFromInvite(InviteSignup invite)
    {
        Origin = OriginInvite;
        InviteId = invite.InviteId;
        IsVerified = true;
        RaiseDomainEvent(SignupVerifiedDomainEvent.FromSignupRequest(this, invite.UserId, invite.PasswordSetupTicketHash,
            invite.PasswordSetupTicketExpiresAt, invite.MarketingOptIn, invite.TermsAndConditionsAccepted,
            invite.PrivacyPolicyAccepted, invite.Country));
    }

    /// <summary>
    /// Restarts a still-pending sign-up request: regenerates the verification code (and
    /// refreshes the name, in case it changed) and, on success, raises
    /// <see cref="SignupCodeGenerated"/> again so a fresh code gets e-mailed. The previous code stops working.
    /// </summary>
    public async Task<DomainResult> RestartAsync(Name name, string preferredLanguage, IOnboardingValidator validator,
        CancellationToken cancellationToken, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        if (IsVerified)
        {
            AddNotification(nameof(IsVerified), "This sign-up request was already verified.", SignupErrorCodes.AlreadyVerified);
            return Validate();
        }

        if (InCodeWindow(now) && CodesInWindow >= MaxCodesPerWindow)
        {
            AddNotification(nameof(VerificationCode), "Too many codes were requested. Try again later.", SignupErrorCodes.TooManyCodes);
            return Validate();
        }

        Name = name;
        PreferredLanguage = preferredLanguage;
        IssueCode(now);

        var result = await ValidateAsync(validator, cancellationToken);

        if (result.IsSuccess)
        {
            RaiseDomainEvent(SignupCodeGenerated.FromSignupRequest(this));
        }

        return result;
    }

    private bool InCodeWindow(DateTime utcNow) => CodeWindowStartedAt is { } started && utcNow - started < CodeWindow;

    private void IssueCode(DateTime utcNow)
    {
        if (!InCodeWindow(utcNow))
        {
            CodeWindowStartedAt = utcNow;
            CodesInWindow = 0;
        }

        CodesInWindow++;
        FailedAttempts = 0;
        CodeExpiresAt = utcNow.Add(CodeLifetime);
        VerificationCode = VerificationCode.New();
    }

    /// <summary>A wrong code is counted: the caller has to persist the request also when this fails.</summary>
    private DomainResult CheckCode(VerificationCode code, DateTime utcNow)
    {
        if (IsVerified)
        {
            AddNotification(nameof(IsVerified), "This sign-up request was already verified.", SignupErrorCodes.AlreadyVerified);
            return Validate();
        }

        if (FailedAttempts >= MaxCodeAttempts)
        {
            AddNotification(nameof(VerificationCode), "Too many wrong attempts. Request a new code.", SignupErrorCodes.TooManyAttempts);
            return Validate();
        }

        // rows from before the codes expired have no date: they need a new code
        if (CodeExpiresAt is null || utcNow >= CodeExpiresAt)
        {
            AddNotification(nameof(VerificationCode), "The verification code has expired. Request a new one.", SignupErrorCodes.CodeExpired);
            return Validate();
        }

        if (VerificationCode != code)
        {
            FailedAttempts++;
            AddNotification(nameof(VerificationCode), "The verification code is invalid.", SignupErrorCodes.InvalidCode);
            return Validate();
        }

        return DomainResult.Success();
    }

    /// <summary>
    /// Confirms the code and, on success, raises <see cref="SignupVerifiedDomainEvent"/> carrying the user id and the
    /// SHA-256 of the one-time password setup ticket (never the ticket itself, never a password), so Users/Identity can
    /// provision the account and Communications can react to it too.
    /// </summary>
    public DomainResult Verify(VerificationCode code, Guid userId, string passwordSetupTicketHash,
        DateTime passwordSetupTicketExpiresAt, string preferredLanguage, bool marketingOptIn,
        bool termsAndConditionsAccepted, bool privacyPolicyAccepted, DateTime? utcNow = null, string? country = null)
    {
        var precondition = CheckCode(code, utcNow ?? DateTime.UtcNow);

        if (precondition.IsFailure)
        {
            return precondition;
        }

        if (!string.IsNullOrWhiteSpace(preferredLanguage))
        {
            PreferredLanguage = preferredLanguage;
        }

        IsVerified = true;
        RaiseDomainEvent(SignupVerifiedDomainEvent.FromSignupRequest(this, userId, passwordSetupTicketHash,
            passwordSetupTicketExpiresAt, marketingOptIn, termsAndConditionsAccepted, privacyPolicyAccepted, country));

        return DomainResult.Success();
    }
}
