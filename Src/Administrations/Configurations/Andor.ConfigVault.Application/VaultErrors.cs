using Andor.ConfigVault.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.ConfigVault.Application;

public sealed record VaultErrorCodes : ApplicationErrorCode
{
    private VaultErrorCodes(int value) : base(value)
    {
    }

    public static readonly VaultErrorCodes NotFound = new(11_000);
    public static readonly VaultErrorCodes Invalid = new(11_001);
    public static readonly VaultErrorCodes Conflict = new(11_002);
    public static readonly VaultErrorCodes Forbidden = new(11_003);
}

/// <summary>New <see cref="ErrorModel"/> per call: ErrorModel is mutable, so instances are never shared.</summary>
public static class VaultErrors
{
    public static ErrorModel NotFound(string message) => new(VaultErrorCodes.NotFound, message);

    public static ErrorModel Invalid(string message) => new(VaultErrorCodes.Invalid, message);

    public static ErrorModel Conflict() => new(VaultErrorCodes.Conflict, "The vault changed. Reload before retrying.");

    public static ErrorModel Forbidden() => new(VaultErrorCodes.Forbidden, "The credential cannot perform this operation.");

    public static ApplicationResult<T> Fail<T>(ErrorModel error) where T : class?
        => ApplicationResult<T>.Failure([error]);

    /// <summary>Maps a failed <see cref="DomainResult"/> to the application layer.</summary>
    public static ApplicationResult<T> FromDomain<T>(DomainResult result) where T : class?
    {
        ArgumentNullException.ThrowIfNull(result);

        return ApplicationResult<T>.Failure(result.Errors
            .Select(e => e.Error == VaultDomainErrors.AlreadyRevoked
                ? new ErrorModel(VaultErrorCodes.Conflict, e.Message)
                : new ErrorModel(VaultErrorCodes.Invalid, e.Message))
            .ToList());
    }
}
