using System.Text;

namespace Andor.Identity.Domain;

/// <summary>Stable error codes returned by account operations and mapped to messages by the UIs.</summary>
public static class AccountErrors
{
    public const string PasswordRequired = "Identity.Validation.PasswordRequired";
    public const string PasswordTooShort = "Identity.Validation.PasswordTooShort";
    public const string PasswordNotStrong = "Identity.Validation.PasswordNotStrong";
    public const string PasswordReused = "Identity.Validation.PasswordReused";
    public const string CurrentPasswordIncorrect = "Identity.Validation.CurrentPasswordIncorrect";
    public const string InvalidGroup = "Identity.Validation.InvalidGroup";
    public const string AccountLocked = "Identity.Conflict.AccountLocked";
    public const string UserNameTaken = "Identity.Conflict.UserNameTaken";
    public const string CannotDisableSelf = "Identity.Conflict.CannotDisableSelf";
    public const string LastActiveAdministrator = "Identity.Conflict.LastActiveAdministrator";
    public const string UserNotFound = "Identity.NotFound.User";
    public const string ExternalAccount = "Identity.Conflict.ExternalAccount";
    public const string InvalidMappingGroup = "Identity.Validation.InvalidMappingGroup";
    public const string DuplicateMapping = "Identity.Conflict.DuplicateMapping";
    public const string ProviderNotFound = "Identity.NotFound.ExternalProvider";
    public const string MappingNotFound = "Identity.NotFound.GroupMapping";
    public const string GroupManagementForbidden = "Identity.Forbidden.GroupManagement";
    public const string CannotChangeOwnGroups = "Identity.Conflict.CannotChangeOwnGroups";
    public const string DefaultGroupRequired = "Identity.Conflict.DefaultGroupRequired";
    public const string InvalidProviderKey = "Identity.Validation.InvalidProviderKey";
    public const string InvalidProviderAuthority = "Identity.Validation.InvalidProviderAuthority";
    public const string InvalidProviderField = "Identity.Validation.InvalidProviderField";
    public const string ProviderSecretRequired = "Identity.Validation.ProviderSecretRequired";
    public const string ProviderKeyTaken = "Identity.Conflict.ProviderKeyTaken";
}

public static class PasswordPolicy
{
    /// <summary>Returns the policy error codes for <paramref name="password"/>; empty when it is acceptable.</summary>
    public static IReadOnlyList<string> Validate(string? password, PasswordPolicyOptions policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (string.IsNullOrEmpty(password))
            return [AccountErrors.PasswordRequired];

        for (var i = 0; i < password.Length;)
        {
            if (!Rune.TryGetRuneAt(password, i, out var rune))
                return [AccountErrors.PasswordRequired];
            i += rune.Utf16SequenceLength;
        }

        var length = 0;
        bool upper = false, lower = false, digit = false, symbol = false;
        foreach (var rune in password.EnumerateRunes())
        {
            length++;
            upper |= Rune.IsUpper(rune);
            lower |= Rune.IsLower(rune);
            digit |= Rune.IsDigit(rune);
            symbol |= Rune.IsPunctuation(rune) || Rune.IsSymbol(rune);
        }

        var errors = new List<string>();
        if (length < policy.MinimumLength)
            errors.Add(AccountErrors.PasswordTooShort);
        if (policy.RequireStrongPassword && !(upper && lower && digit && symbol))
            errors.Add(AccountErrors.PasswordNotStrong);
        return errors;
    }
}
