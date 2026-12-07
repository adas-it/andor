using Microsoft.AspNetCore.Http;

namespace Andor.Accounts.RestApi;

internal static class RequestHeaders
{
    /// <summary><c>X-Client: mobile|web</c> (default web): the origin written in the movement and its history.</summary>
    public static bool IsFromMobile(this HttpRequest request)
        => string.Equals(request.Headers["X-Client"].ToString(), "mobile", StringComparison.OrdinalIgnoreCase);

    /// <summary>The value of an URL-encoded header, or null without it.</summary>
    public static string? DecodedHeader(this HttpRequest request, string name)
    {
        if (!request.Headers.TryGetValue(name, out var value) || value.Count == 0)
        {
            return null;
        }

        try { return Uri.UnescapeDataString(value.ToString()); }
        catch (UriFormatException) { return value.ToString(); }
    }
}
