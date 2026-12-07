namespace Andor.Communications.Contracts.Requests;

/// <summary>"Contact us": who writes is taken from the signed-in user, never from the body.</summary>
public record ContactInput(string? Subject, string? Message);
