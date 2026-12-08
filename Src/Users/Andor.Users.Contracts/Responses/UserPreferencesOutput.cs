namespace Andor.Users.Contracts.Responses;

public record UserPreferencesOutput(
    Guid Id,
    string FirstName,
    string LastName,
    string Email,
    Guid PreferredCurrencyId,
    Guid PreferredLanguageId,
    string Avatar,
    string AvatarThumbnail,
    string? Phone = null,
    DateOnly? Birthday = null,
    string? Country = null);
