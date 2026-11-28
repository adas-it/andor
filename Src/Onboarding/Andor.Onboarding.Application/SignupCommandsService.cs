using System.Security.Cryptography;
using System.Text;
using Akka.Actor;
using Akka.Hosting;
using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Onboarding.Application.Actors;
using Andor.Onboarding.Application.Commands;
using Andor.Onboarding.Application.Interfaces;
using Andor.Onboarding.Contracts.Responses;
using Andor.Onboarding.Domain;
using Andor.Onboarding.Domain.Repositories;
using Andor.Onboarding.Domain.ValueObjects;

namespace Andor.Onboarding.Application;

public class SignupCommandsService(ActorRegistry registry, ICommandsSignupRequestRepository repository,
    TimeProvider? timeProvider = null) : ISignupCommandsService
{
    /// <summary>How long the browser has to create the password after verifying the e-mail.</summary>
    public static readonly TimeSpan PasswordSetupTicketLifetime = TimeSpan.FromMinutes(30);

    private readonly IActorRef _signupActor = registry.Get<SignupManagerActor>();
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;

    public async Task<ApplicationResult<object?>> StartSignupAsync(string name, string email, string preferredLanguage,
        ApplicationUser currentUser, CancellationToken cancellationToken)
    {
        var existing = await repository.GetByEmailAsync(email, cancellationToken);
        var id = existing != null && !existing.IsVerified ? existing.Id : SignupRequestId.New();

        var command = new StartSignupCommand(id, name, email, preferredLanguage, currentUser, cancellationToken);

        return await Handler(command);
    }

    public async Task<ApplicationResult<VerifySignupOutput?>> VerifySignupAsync(string email, string code,
        string preferredLanguage, bool marketingOptIn, bool termsAndConditionsAccepted,
        bool privacyPolicyAccepted, ApplicationUser currentUser, CancellationToken cancellationToken)
    {
        var response = ApplicationResult<VerifySignupOutput?>.Success();

        var signupRequest = await repository.GetByEmailAsync(email, cancellationToken);

        if (signupRequest == null)
        {
            _ = response.AddError(SignupErrors.SignupNotFound());
            return response;
        }

        // The id is minted here so the same one is returned to the browser (it needs it for the Identity call), carried
        // by the event and used by Users.Service and Identity for their rows.
        var userId = Guid.NewGuid();
        var ticket = NewPasswordSetupTicket();
        var expiresAt = _clock.GetUtcNow().UtcDateTime.Add(PasswordSetupTicketLifetime);

        var command = new VerifySignupCommand(signupRequest.Id, code, userId, HashPasswordSetupTicket(ticket), expiresAt,
            preferredLanguage, marketingOptIn, termsAndConditionsAccepted, privacyPolicyAccepted, currentUser,
            cancellationToken);

        var result = await Handler(command);
        if (result.IsFailure)
        {
            foreach (var error in result.Errors)
                _ = response.AddError(error);
            return response;
        }

        return response.SetData(new VerifySignupOutput(userId, ticket, expiresAt));
    }

    /// <summary>32 random bytes, base64url without padding.</summary>
    public static string NewPasswordSetupTicket()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Lowercase hex SHA-256 of the UTF-8 ticket string, the format Identity compares against.</summary>
    public static string HashPasswordSetupTicket(string ticket)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ticket)));

    private async Task<ApplicationResult<object?>> Handler(Andor.Foundation.Application.Commands.ICommands<SignupRequestId> command)
    {
        var response = ApplicationResult<object?>.Success();

        var (result, _) = await _signupActor.Ask<(DomainResult, SignupRequest?)>(command,
            command.CancellationToken);

        if (result.IsFailure)
        {
            await HandleSignupResult.HandleResultSignup(result, response);
        }

        return response;
    }
}
