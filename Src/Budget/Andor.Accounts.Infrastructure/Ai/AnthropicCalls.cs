using Andor.Accounts.Application.Ai;
using Andor.Accounts.Domain.Ai;
using Anthropic.Models.Messages;

namespace Andor.Accounts.Infrastructure.Ai;

/// <summary>What the callers of the Messages API share: the file block, the effort and the tokens used.</summary>
internal static class AnthropicCalls
{
    public static ContentBlockParam FileBlock(DocumentFile file)
    {
        var data = Convert.ToBase64String(file.Content);
        return string.Equals(file.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase)
            ? new DocumentBlockParam { Source = new Base64PdfSource { Data = data } }
            : new ImageBlockParam { Source = new Base64ImageSource { Data = data, MediaType = ImageMediaType(file.ContentType) } };
    }

    private static MediaType ImageMediaType(string contentType) => contentType.ToLowerInvariant() switch
    {
        "image/png" => MediaType.ImagePng,
        "image/webp" => MediaType.ImageWebP,
        _ => MediaType.ImageJpeg,
    };

    public static Effort EffortOf(string effort) => effort.ToLowerInvariant() switch
    {
        "high" => Effort.High,
        "medium" => Effort.Medium,
        _ => Effort.Low,
    };

    /// <summary>The API reports the cached tokens apart from the input ones.</summary>
    public static AiCall CallOf(string model, Message response)
        => new(model, new AiTokens(response.Usage.InputTokens, response.Usage.OutputTokens, response.Usage.CacheCreationInputTokens ?? 0,
            response.Usage.CacheReadInputTokens ?? 0));

    /// <summary>Compares the stop reason as the API wrote it ("tool_use"); null when there is none.</summary>
    public static bool? IsStop(Message response, string reason)
        => response.StopReason is { } stop ? string.Equals(stop.Raw(), reason, StringComparison.Ordinal) : null;

    public static string TextOf(Message response)
        => string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text));

    public static CancellationTokenSource Timeout(CancellationToken cancellationToken, int seconds)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(seconds, 1)));
        return timeout;
    }
}
