using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Users.Domain.Users.DomainEvents;
using Andor.Users.Domain.Users.Errors;
using Andor.Users.Domain.Users.ValueObjects;

namespace Andor.Users.Domain.Users;

public class User : AggregateRoot<UserId>
{
    public Name FirstName { get; private set; }
    public Name LastName { get; private set; }
    public Email Email { get; private set; }
    public const int PhoneMaxLength = 32;
    private static readonly DateOnly OldestBirthday = new(1900, 1, 1);

    /// <summary>Optional personal data: only the person reads it, and it is not published in domain events.</summary>
    public string? Phone { get; private set; }

    public DateOnly? Birthday { get; private set; }

    /// <summary>Where the person lives (<see cref="Countries"/>): picks the privacy rules. Null until informed.</summary>
    public string? Country { get; private set; }

    public Guid PreferredCurrencyId { get; private set; }
    public Guid PreferredLanguageId { get; private set; }
    public bool MarketingOptIn { get; private set; }
    public bool TermsAndConditionsAccepted { get; private set; }
    public bool PrivacyPolicyAccepted { get; private set; }
    public string Avatar { get; private set; }
    public string AvatarThumbnail { get; private set; }

    protected User()
    {
        FirstName = Name.Empty;
        LastName = Name.Empty;
        Email = Email.Empty;
        PreferredCurrencyId = Guid.Empty;
        PreferredLanguageId = Guid.Empty;
        Avatar = string.Empty;
        AvatarThumbnail = string.Empty;
    }

    private User(
        UserId id,
        Email email,
        Name firstName,
        Name lastName,
        Guid preferredCurrencyId,
        Guid preferredLanguageId,
        bool marketingOptIn,
        bool termsAndConditionsAccepted,
        bool privacyPolicyAccepted,
        string avatar,
        string avatarThumbnail)
    {
        Id = id;
        Email = email;
        FirstName = firstName;
        LastName = lastName;
        PreferredCurrencyId = preferredCurrencyId;
        PreferredLanguageId = preferredLanguageId;
        MarketingOptIn = marketingOptIn;
        TermsAndConditionsAccepted = termsAndConditionsAccepted;
        PrivacyPolicyAccepted = privacyPolicyAccepted;
        Avatar = avatar;
        AvatarThumbnail = avatarThumbnail;
    }

    public static async Task<(DomainResult, User?)> NewAsync(
        UserId userId,
        Email email,
        string firstName,
        string lastName,
        Guid preferredCurrencyId,
        Guid preferredLanguageId,
        bool marketingOptIn,
        bool termsAndConditionsAccepted,
        bool privacyPolicyAccepted,
        IUserValidator validator,
        CancellationToken cancellationToken,
        string? country = null)
    {
        var entity = new User(
            userId,
            email,
            firstName,
            lastName,
            preferredCurrencyId,
            preferredLanguageId,
            marketingOptIn,
            termsAndConditionsAccepted,
            privacyPolicyAccepted,
            string.Empty,
            string.Empty)
        {
            Country = Countries.Normalize(country),
        };

        var result = entity.Validate();

        if (result.IsFailure)
        {
            return (result, null);
        }

        result = await entity.ValidateAsync(validator, cancellationToken);

        if (result.IsFailure)
        {
            return (result, null);
        }

        entity.RaiseDomainEvent(UserCreatedDomainEvent.FromAggregateRoot(entity));

        return (result, entity);
    }

    /// <summary>
    /// Asks Identity and Accounts to provision this user. Re-requesting on an already provisioned user is intentional:
    /// both consumers are idempotent, so a retried call still nudges them if their own step did not complete.
    /// The requests ride the outbox, so they commit together with the aggregate.
    /// </summary>
    public void RequestProvisioning(
        string name, string? passwordSetupTicketHash, DateTime? passwordSetupTicketExpiresAt, Guid? inviteId,
        bool skipPersonalAccount, string? country)
    {
        RaiseDomainEvent(new IdentityProvisioningRequested
        {
            EventName = nameof(IdentityProvisioningRequested),
            Id = Id,
            UserId = Id,
            Email = Email.Value,
            Name = name,
            PasswordSetupTicketHash = passwordSetupTicketHash,
            PasswordSetupTicketExpiresAt = passwordSetupTicketExpiresAt,
        });
        RaiseDomainEvent(new AccountProvisioningRequested
        {
            EventName = nameof(AccountProvisioningRequested),
            Id = Id,
            UserId = Id,
            Email = Email.Value,
            Name = name,
            InviteId = inviteId,
            SkipPersonalAccount = skipPersonalAccount,
            Country = country,
        });
    }

    /// <summary>
    /// The user's own profile: name and preferred currency/language. The e-mail is the login and is not changed here.
    /// Raises <see cref="UserUpdatedDomainEvent"/> (same shape as the creation event) only when something changed, so
    /// Communications and Accounts refresh their copies of the name and language.
    /// </summary>
    public DomainResult Update(string firstName, string lastName, Guid preferredCurrencyId, Guid preferredLanguageId,
        string? phone = null, DateOnly? birthday = null, string? country = null)
    {
        var first = firstName?.Trim() ?? string.Empty;
        var last = lastName?.Trim() ?? string.Empty;

        var notifications = new List<Notification>();
        if (first.Length == 0)
        {
            notifications.Add(new Notification(nameof(FirstName), "First name is required.", UserErrorCode.InvalidProfile));
        }

        if (last.Length == 0)
        {
            notifications.Add(new Notification(nameof(LastName), "Last name is required.", UserErrorCode.InvalidProfile));
        }

        var number = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
        if (number is not null && !IsPhone(number))
        {
            notifications.Add(new Notification(nameof(Phone), "Invalid phone number.", UserErrorCode.InvalidProfile));
        }

        if (birthday is { } date && (date < OldestBirthday || date > DateOnly.FromDateTime(DateTime.UtcNow)))
        {
            notifications.Add(new Notification(nameof(Birthday), "Invalid birthday.", UserErrorCode.InvalidProfile));
        }

        if (notifications.Count != 0)
        {
            return DomainResult.Failure(errors: notifications);
        }

        Phone = number;
        Birthday = birthday;
        Country = Countries.Normalize(country) ?? Country;

        var changed = first != FirstName.Value
            || last != LastName.Value
            || preferredCurrencyId != PreferredCurrencyId
            || preferredLanguageId != PreferredLanguageId;

        FirstName = first;
        LastName = last;
        PreferredCurrencyId = preferredCurrencyId;
        PreferredLanguageId = preferredLanguageId;

        if (changed)
        {
            RaiseDomainEvent(UserUpdatedDomainEvent.FromAggregateRoot(this));
        }

        return DomainResult.Success();
    }

    private static bool IsPhone(string value)
        => value.Length <= PhoneMaxLength && value.Any(char.IsAsciiDigit)
            && value.All(c => char.IsAsciiDigit(c) || c is ' ' or '+' or '-' or '(' or ')' or '.');
}
