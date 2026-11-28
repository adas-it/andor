namespace Andor.Users.Contracts.Requests;

public record CreateUserInput(
    Guid UserId,
    string Email,
    string FirstName,
    string LastName,
    string? PasswordSetupTicketHash,
    DateTime? PasswordSetupTicketExpiresAt,
    bool MarketingOptIn,
    bool TermsAndConditionsAccepted,
    bool PrivacyPolicyAccepted);
