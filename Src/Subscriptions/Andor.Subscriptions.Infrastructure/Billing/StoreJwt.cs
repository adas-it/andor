using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Andor.Subscriptions.Infrastructure.Billing;

/// <summary>The small part of JWT the app stores need: signing our API tokens and reading the payload of theirs.</summary>
internal static class StoreJwt
{
    /// <summary>A secret pasted on one line has <c>\n</c> written out instead of line breaks.</summary>
    public static string NormalizePem(string pem) => pem.Replace("\\n", "\n", StringComparison.Ordinal).Trim();

    public static string SignEs256(string pem, string keyId, object claims)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(NormalizePem(pem));
        return Sign(new ECDsaSecurityKey(key) { KeyId = keyId }, SecurityAlgorithms.EcdsaSha256, claims);
    }

    public static string SignRs256(string pem, string? keyId, object claims)
    {
        using var key = RSA.Create();
        key.ImportFromPem(NormalizePem(pem));
        return Sign(new RsaSecurityKey(key) { KeyId = keyId }, SecurityAlgorithms.RsaSha256, claims);
    }

    /// <summary>
    /// Payload of a JWS <b>without</b> checking its signature. Only for payloads received from the store's API over TLS, or to
    /// take an id that is then looked up there.
    /// </summary>
    public static JsonObject? ReadPayload(string? jws)
    {
        var parts = jws?.Split('.');
        if (parts is not { Length: 3 })
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(Base64UrlEncoder.DecodeBytes(parts[1])) as JsonObject;
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            return null;
        }
    }

    private static string Sign(SecurityKey key, string algorithm, object claims)
    {
        // The key is disposed right after signing, so nothing may keep a signer that uses it.
        key.CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false };
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }
            .CreateToken(JsonSerializer.Serialize(claims), new SigningCredentials(key, algorithm));
    }
}
