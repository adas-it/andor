namespace Andor.Configurations.Contracts.Requests;

/// <summary>Type of a configuration value. Json values must be objects whose arrays hold only simple values.</summary>
public enum ConfigurationValueType
{
    Undefined = 0,
    Int = 1,
    String = 2,
    Url = 3,
    Json = 4,
}
