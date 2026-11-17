using Andor.Foundation.Domain;

namespace Andor.Configurations.Domain.ValueObjects;

/// <summary>
/// Type of the configuration value. Every version of a name has the same value type, and the value is
/// validated against it.
/// </summary>
public record ConfigurationValueType : Enumeration<int>
{
    private ConfigurationValueType(int id, string name) : base(id, name)
    {
    }

    public static readonly ConfigurationValueType Int = new(1, nameof(Int));
    public static readonly ConfigurationValueType String = new(2, nameof(String));
    public static readonly ConfigurationValueType Url = new(3, nameof(Url));
    public static readonly ConfigurationValueType Json = new(4, nameof(Json));

    public static ConfigurationValueType? FromKey(int key)
        => GetAll<ConfigurationValueType>().FirstOrDefault(x => x.Key == key);
}
