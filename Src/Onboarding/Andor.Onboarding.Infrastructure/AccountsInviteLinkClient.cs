using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Onboarding.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Andor.Onboarding.Infrastructure;

/// <summary>
/// Asks Accounts (<c>POST v1/invites/preview</c>, anonymous) about an invite link token. Its error codes 16113/16114/16115
/// mean invalid/expired/used; anything else (non-JSON, 429, 5xx, timeout) is "unavailable". The token is never logged.
/// </summary>
public sealed class AccountsInviteLinkClient(HttpClient http, ILogger<AccountsInviteLinkClient> logger) : IInviteLinkClient
{
    public const string PreviewPath = "v1/invites/preview";

    /// <summary>Base URL of Accounts (appsettings: the Aspire service discovery name).</summary>
    public const string BaseUrlSetting = "Accounts:BaseUrl";
    public const int TokenInvalidCode = 16_113;
    public const int TokenExpiredCode = 16_114;
    public const int TokenUsedCode = 16_115;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<InviteLink> CheckAsync(string token, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(PreviewPath, new { token }, Json, cancellationToken);
            if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.BadRequest))
            {
                logger.LogWarning("Accounts answered {Status} to an invite preview.", (int)response.StatusCode);
                return InviteLink.Of(InviteLinkStatus.Unavailable);
            }

            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            return response.StatusCode == HttpStatusCode.OK ? Valid(body.RootElement) : Rejected(body.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException or InvalidOperationException
                                       or KeyNotFoundException or FormatException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            logger.LogWarning(ex, "The invite preview of Accounts could not be read.");
            return InviteLink.Of(InviteLinkStatus.Unavailable);
        }
    }

    private static InviteLink Valid(JsonElement root)
    {
        var data = root.GetProperty("data");
        var email = data.TryGetProperty("email", out var mail) && mail.ValueKind == JsonValueKind.String ? mail.GetString() : null;
        return new InviteLink(InviteLinkStatus.Valid, data.GetProperty("inviteId").GetGuid(), data.GetProperty("accountId").GetGuid(),
            email);
    }

    private static InviteLink Rejected(JsonElement root)
    {
        var codes = root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array
            ? errors.EnumerateArray().Select(CodeOf).ToList()
            : [];

        if (codes.Contains(TokenUsedCode))
        {
            return InviteLink.Of(InviteLinkStatus.Used);
        }

        if (codes.Contains(TokenExpiredCode))
        {
            return InviteLink.Of(InviteLinkStatus.Expired);
        }

        return InviteLink.Of(codes.Contains(TokenInvalidCode) ? InviteLinkStatus.Invalid : InviteLinkStatus.Unavailable);
    }

    /// <summary>The error code is serialized as <c>{"value": n}</c>; a plain number is accepted too.</summary>
    private static int CodeOf(JsonElement error)
    {
        if (!error.TryGetProperty("code", out var code))
        {
            return 0;
        }

        return code.ValueKind switch
        {
            JsonValueKind.Number => code.GetInt32(),
            JsonValueKind.Object when code.TryGetProperty("value", out var value) => value.GetInt32(),
            _ => 0,
        };
    }
}
