using Akka.Actor;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Onboarding.Application.Commands;
using Andor.Onboarding.Application.Interfaces;
using Andor.Onboarding.Domain;
using Andor.Onboarding.Domain.Errors;
using Andor.Onboarding.Domain.Repositories;
using Andor.Onboarding.Domain.ValueObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Onboarding.Application.Actors;

public class SignupActor : ReceiveActor, IWithUnboundedStash
{
    private readonly SignupRequestId _id;
    private SignupRequest? _signupRequest;
    private readonly IServiceProvider _serviceProvider;

    public IStash? Stash { get; set; }

    public SignupActor(SignupRequestId id, IServiceProvider serviceProvider)
    {
        _id = id;
        _serviceProvider = serviceProvider;

        Become(Loading);
    }

    protected override void PreStart()
    {
        Self.Tell(new PreLoadSignupRequest(_id));
        base.PreStart();
    }

    private void Loading()
    {
        ReceiveAsync<PreLoadSignupRequest>(async _ =>
        {
            using var scope = _serviceProvider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsSignupRequestRepository>();

            var result = await repo.GetByIdAsync(_id, CancellationToken.None);

            if (result == null)
                return;

            _signupRequest = result;

            Become(Ready);
            Stash!.UnstashAll();
        });

        ReceiveAsync<StartSignupCommand>(HandleStartAsync);
        ReceiveAsync<InviteSignupCommand>(HandleInviteSignupAsync);

        ReceiveAny(_ => Stash!.Stash());
    }

    private async Task HandleStartAsync(StartSignupCommand cmd)
    {
        using var scope = _serviceProvider.CreateScope();

        var validator = scope.ServiceProvider.GetRequiredService<IOnboardingValidator>();
        var repo = scope.ServiceProvider.GetRequiredService<ICommandsSignupRequestRepository>();

        var (domainResult, signupRequest) = await SignupRequest.NewAsync(
            _id,
            cmd.Name,
            cmd.Email,
            cmd.PreferredLanguage,
            validator,
            cmd.CancellationToken);

        if (signupRequest?.Events.Count > 0)
            await repo.PersistAsync(signupRequest, cmd.CancellationToken);

        _signupRequest = signupRequest;
        Sender.Tell((domainResult, signupRequest));

        if (signupRequest != null)
        {
            Become(Ready);
            Stash!.UnstashAll();
        }
    }

    private void Ready()
    {
        ReceiveAsync<VerifySignupCommand>(HandleVerifyAsync);
        ReceiveAsync<StartSignupCommand>(HandleRestartAsync);
        ReceiveAsync<InviteSignupCommand>(HandleInviteSignupAsync);
    }

    /// <summary>
    /// Sign-up from an invite link. The row is read here when the preload has not run yet, so a pending sign-up of the
    /// same e-mail is completed instead of overwritten.
    /// </summary>
    private async Task HandleInviteSignupAsync(InviteSignupCommand cmd)
    {
        using var scope = _serviceProvider.CreateScope();
        var validator = scope.ServiceProvider.GetRequiredService<IOnboardingValidator>();
        var repo = scope.ServiceProvider.GetRequiredService<ICommandsSignupRequestRepository>();

        _signupRequest ??= await repo.GetByIdAsync(_id, cmd.CancellationToken);

        DomainResult result;
        if (_signupRequest is null)
        {
            (result, _signupRequest) = await SignupRequest.NewFromInviteAsync(_id, cmd.Name, cmd.Email, cmd.PreferredLanguage,
                cmd.Invite, validator, cmd.UtcNow, cmd.CancellationToken);
        }
        else
        {
            _signupRequest.ResetNotifications();
            result = await _signupRequest.VerifyFromInviteAsync(cmd.Name, cmd.PreferredLanguage, cmd.Invite, validator,
                cmd.CancellationToken);
        }

        if (result.IsSuccess && _signupRequest is not null)
        {
            await repo.PersistAsync(_signupRequest, cmd.CancellationToken);
        }

        Sender.Tell((result, _signupRequest));

        if (_signupRequest is not null)
        {
            Become(Ready);
            Stash!.UnstashAll();
        }
    }

    private async Task HandleRestartAsync(StartSignupCommand cmd)
    {
        using var scope = _serviceProvider.CreateScope();
        var validator = scope.ServiceProvider.GetRequiredService<IOnboardingValidator>();
        var repo = scope.ServiceProvider.GetRequiredService<ICommandsSignupRequestRepository>();

        _signupRequest!.ResetNotifications();
        var result = await _signupRequest.RestartAsync(cmd.Name, cmd.PreferredLanguage, validator, cmd.CancellationToken);

        if (result.IsSuccess && _signupRequest.Events.Count > 0)
            await repo.PersistAsync(_signupRequest, cmd.CancellationToken);

        Sender.Tell((result, _signupRequest));
    }

    private async Task HandleVerifyAsync(VerifySignupCommand cmd)
    {
        if (_signupRequest is null)
        {
            DomainResult notFound = DomainResult.Failure(
                errors: new[] {
                    new Notification(nameof(_id), $"Signup request '{_id}' not found", SignupErrorCodes.SignupNotFound)
                });

            Sender.Tell((notFound, (SignupRequest?)null));
            return;
        }

        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ICommandsSignupRequestRepository>();

        // User/Identity/Account provisioning is no longer a synchronous dependency of Verify: it
        // happens out-of-band, triggered by consumers reacting to the SignupVerifiedDomainEvent
        // raised below. The user id comes from SignupCommandsService so it can also be returned to
        // the browser, and Users.Service creates its User row with this same id.
        _signupRequest.ResetNotifications();
        var result = _signupRequest.Verify(cmd.Code, cmd.UserId, cmd.PasswordSetupTicketHash,
            cmd.PasswordSetupTicketExpiresAt, cmd.PreferredLanguage, cmd.MarketingOptIn, cmd.TermsAndConditionsAccepted,
            cmd.PrivacyPolicyAccepted, country: cmd.Country);

        // also after a failure: the wrong attempt was counted
        await repo.PersistAsync(_signupRequest, cmd.CancellationToken);

        Sender.Tell((result, _signupRequest));
    }

    private sealed record PreLoadSignupRequest(SignupRequestId Id);
}
