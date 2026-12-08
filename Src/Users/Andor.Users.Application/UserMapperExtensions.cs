using System.Diagnostics.CodeAnalysis;
using Andor.Users.Contracts.Responses;
using Andor.Users.Domain.Users;

namespace Andor.Users.Application;

internal static class UserMapperExtensions
{
    [return: NotNullIfNotNull(nameof(user))]
    public static UserPreferencesOutput? ToUserPreferencesOutput(this User? user)
    {
        if (user is null)
        {
            return null;
        }

        return new UserPreferencesOutput(
            user.Id,
            user.FirstName.Value ?? string.Empty,
            user.LastName.Value ?? string.Empty,
            user.Email.Value,
            user.PreferredCurrencyId,
            user.PreferredLanguageId,
            user.Avatar,
            user.AvatarThumbnail,
            user.Phone,
            user.Birthday,
            user.Country);
    }

    public static UserPublicData? ToUserPublicData(this User? user)
    {
        if (user is null)
        {
            return null;
        }

        return new UserPublicData(
            user.Id,
            user.FirstName.Value ?? string.Empty,
            user.Avatar,
            user.AvatarThumbnail);
    }
}
