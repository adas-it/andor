using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Andor.Foundation.Infrastructure;

public static class Converters
{
    /// <summary>A <see cref="Name"/> kept encrypted (see <see cref="Encryption.FieldEncryption"/>); plain text already stored still reads.</summary>
    public static ValueConverter<Name, string?> GetEncryptedNameConverter(string purpose)
        => new(id => Encryption.FieldEncryption.Protect(id.Value, purpose),
            value => string.IsNullOrEmpty(value) ? Name.Empty : new Name(Encryption.FieldEncryption.Unprotect(value, purpose)!));

    public static ValueConverter<Name, string?> GetNameConverter()
        => new(id => id.Value, value => string.IsNullOrEmpty(value) ? Name.Empty : new Name(value));

    public static ValueConverter<Description, string?> GetDescriptionConverter()
        => new(id => id.Value, value => string.IsNullOrEmpty(value) ? Description.Empty : new Description(value));

    public static ValueConverter<Value, string?> GetValueConverter()
        => new(id => id.Value, value => string.IsNullOrEmpty(value) ? Value.Empty : new Value(value));

    public static ValueConverter<Email, string> GetEmailConverter()
        => new(id => id.Value, value => string.IsNullOrEmpty(value) ? Email.Empty : new Email(value));

    /// <summary>Same conversion for a property declared nullable (EF does not pass null model values to converters).</summary>
    public static ValueConverter<Description?, string?> GetNullableDescriptionConverter()
        => new(id => id == null ? null : id.Value, value => string.IsNullOrEmpty(value) ? Description.Empty : new Description(value));

    /// <summary>Same conversion for a property declared nullable (EF does not pass null model values to converters).</summary>
    public static ValueConverter<Email?, string?> GetNullableEmailConverter()
        => new(id => id == null ? null : id.Value, value => string.IsNullOrEmpty(value) ? Email.Empty : new Email(value));
}
