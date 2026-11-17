using System.Globalization;
using System.Text.Json;
using Andor.Configurations.Domain.Errors;
using Andor.Configurations.Domain.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Configurations.Domain;

/// <summary>Checks that a value matches its <see cref="ConfigurationValueType"/>.</summary>
public static class ConfigurationValueRules
{
    private static readonly JsonDocumentOptions JsonOptions = new() { MaxDepth = 8 };

    public static Notification? Validate(ConfigurationValueType type, string? value)
    {
        ArgumentNullException.ThrowIfNull(type);
        value ??= string.Empty;

        if (type == ConfigurationValueType.Int)
        {
            return int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)
                ? null
                : Fail(ConfigurationsErrorCodes.InvalidInt, "Value must be a whole number between -2147483648 and 2147483647.");
        }

        if (type == ConfigurationValueType.Url)
        {
            return Uri.TryCreate(value, UriKind.Absolute, out var uri)
                   && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
                ? null
                : Fail(ConfigurationsErrorCodes.InvalidUrl, "Value must be an absolute http or https URL.");
        }

        return type == ConfigurationValueType.Json ? ValidateJson(value) : null;
    }

    private static Notification? ValidateJson(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            return Fail(ConfigurationsErrorCodes.InvalidJson, $"Value is not valid JSON: {ex.Message}");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Fail(ConfigurationsErrorCodes.JsonNotObject,
                    "A JSON value must be an object, for example { \"host\": \"smtp.example.com\" }.");
            }

            return HasComplexList(document.RootElement)
                ? Fail(ConfigurationsErrorCodes.JsonComplexList,
                    "JSON arrays may only contain strings, numbers, booleans or null.")
                : null;
        }
    }

    private static bool HasComplexList(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().Any(p => HasComplexList(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().Any(i => i.ValueKind is JsonValueKind.Object or JsonValueKind.Array),
        _ => false,
    };

    private static Notification Fail(Andor.Domain.Common.ValuesObjects.DomainErrorCode code, string message)
        => new(nameof(Configuration.Value), message, code);
}
