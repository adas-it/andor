namespace Andor.Users.WebApi.Contracts;

/// <summary>Envelope returned by the identity administration endpoints, for success and failure.</summary>
public sealed record DefaultResponse<T>
{
    public T? Data { get; init; }

    public string? TraceId { get; init; }

    public IReadOnlyList<ResponseMessage> Errors { get; init; } = [];

    public IReadOnlyList<ResponseMessage> Warnings { get; init; } = [];

    public IReadOnlyList<ResponseMessage> Infos { get; init; } = [];
}

/// <param name="Code">Stable error id, for example <c>Identity.Conflict.LastActiveAdministrator</c>.</param>
public sealed record ResponseMessage(string Code, string Message, IReadOnlyList<ResponseMessage>? Details = null);
