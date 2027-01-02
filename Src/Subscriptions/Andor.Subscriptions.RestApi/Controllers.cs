using System.Net.Mime;
using Andor.Authorizations.Domain;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Application.Services;
using Andor.Subscriptions.Contracts.Requests;
using Andor.Subscriptions.Contracts.Responses;
using Andor.Subscriptions.Domain.Subscriptions;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Subscriptions.RestApi;

/// <summary>Authorization policy names and OAuth2 scopes of the subscriptions API (ADR-0010).</summary>
public static class SubscriptionPolicies
{
    /// <summary>Admin Portal: scope <see cref="AdminScope"/> and a platform administrator group.</summary>
    public const string Admin = "subscriptions.admin";

    /// <summary>Other services reading a billing owner's entitlements: scope <see cref="ReadScope"/> or <see cref="AdminScope"/>.</summary>
    public const string Read = "subscriptions.read";

    public const string AdminScope = "subscriptions.admin";

    public const string ReadScope = "subscriptions.read";
}

public static class ApiExtensions
{
    public static IServiceCollection UseApi(this IServiceCollection services)
    {
        services.AddControllers()
            .PartManager.ApplicationParts.Add(new AssemblyPart(typeof(PlansController).Assembly));

        return services;
    }

    /// <summary>Optional display name of the administrator, forwarded URL-escaped by the Admin Portal (like Communications).</summary>
    public const string ChangedByHeader = "X-Changed-By";

    internal static string? ChangedBy(HttpRequest request)
    {
        if (!request.Headers.TryGetValue(ChangedByHeader, out var value) || value.Count == 0)
        {
            return null;
        }

        try { return Uri.UnescapeDataString(value.ToString()); }
        catch (UriFormatException) { return value.ToString(); }
    }
}

/// <summary>Plans screen of the Admin Portal: prices, active flag, limits and features of every plan.</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize(Policy = SubscriptionPolicies.Admin)]
[Route("v{version:apiVersion}/plans")]
[Produces(MediaTypeNames.Application.Json)]
public class PlansController(IPlanCatalogService plans, ICurrentUserService currentUser) : BaseController
{
    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<PlanCatalogOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken)
        => Result(await plans.GetAsync(cancellationToken));

    /// <summary>
    /// Saves every plan at once. <c>version</c> must be the one that was loaded; otherwise the save is rejected so
    /// another administrator's changes are not overwritten.
    /// </summary>
    [HttpPut]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<PlanCatalogOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateAsync([FromBody] UpdatePlanCatalogInput input, CancellationToken cancellationToken)
        => Result(await plans.UpdateAsync(input, ApiExtensions.ChangedBy(Request), currentUser.GetCurrentUser(), cancellationToken));

    [HttpGet("changes")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<IReadOnlyList<PlanChangeOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ChangesAsync([FromQuery] int take = 50, CancellationToken cancellationToken = default)
        => Result(await plans.GetChangeLogAsync(take, cancellationToken));
}

/// <summary>
/// Plans of the public pricing page (landing). Anonymous and cacheable: a price or limit change shows within a few
/// minutes. Only active plans, without administrator data.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[AllowAnonymous]
[Route("v{version:apiVersion}/plans/public")]
[Produces(MediaTypeNames.Application.Json)]
public class PublicPlansController(IPlanCatalogService plans) : BaseController
{
    public const string CacheControl = "public, max-age=300, stale-while-revalidate=600";

    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<IReadOnlyList<PublicPlanOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken)
    {
        var result = await plans.GetPublicAsync(cancellationToken);
        if (!result.IsFailure)
        {
            Response.Headers.CacheControl = CacheControl;
        }

        return Result(result);
    }
}

/// <summary>Administrator view and manual grants of a paying user's subscription.</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize(Policy = SubscriptionPolicies.Admin)]
[Route("v{version:apiVersion}/subscriptions/users/{userId:guid}")]
[Produces(MediaTypeNames.Application.Json)]
public class SubscriptionsAdministrationController(ISubscriptionService subscriptions, ICurrentUserService currentUser)
    : BaseController
{
    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<EntitlementsOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAsync(Guid userId, CancellationToken cancellationToken)
        => Result(await subscriptions.GetEntitlementsAsync(userId, cancellationToken));

    [HttpPut]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<EntitlementsOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GrantAsync(Guid userId, [FromBody] GrantSubscriptionInput input,
        CancellationToken cancellationToken)
        => Result(await subscriptions.GrantAsync(userId, input, currentUser.GetCurrentUser(), cancellationToken));

    [HttpDelete]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<EntitlementsOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CancelAsync(Guid userId, CancellationToken cancellationToken)
        => Result(await subscriptions.CancelAsync(userId, currentUser.GetCurrentUser(), cancellationToken));
}

/// <summary>Service-to-service read of a billing owner's entitlements (used by Budget, Goals, Tasks, ...).</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize(Policy = SubscriptionPolicies.Read)]
[Route("v{version:apiVersion}/entitlements/users/{userId:guid}")]
[Produces(MediaTypeNames.Application.Json)]
public class EntitlementsController(ISubscriptionService subscriptions) : BaseController
{
    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<EntitlementsOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAsync(Guid userId, CancellationToken cancellationToken)
        => Result(await subscriptions.GetEntitlementsAsync(userId, cancellationToken));
}

/// <summary>
/// Online payment of the signed-in user (the SaaS front end). The browser is sent to Stripe's hosted pages; the plan
/// changes only when Stripe confirms it through the webhook.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/me/billing")]
[Produces(MediaTypeNames.Application.Json)]
public class MyBillingController(IBillingService billing, ICurrentUserService currentUser) : BaseController
{
    /// <summary>Starts buying a plan: returns the Stripe Checkout URL.</summary>
    [HttpPost("checkout")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<BillingRedirectOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CheckoutAsync([FromBody] CheckoutInput input, CancellationToken cancellationToken)
    {
        var user = currentUser.GetCurrentUser();
        if (!user.IsAuthenticated)
        {
            return Unauthorized();
        }

        // The email only pre-fills Stripe's form and receipts; it is never used to identify the user.
        var email = User.FindFirst("email")?.Value;
        return Result(await billing.CheckoutAsync(user, email, input.PlanCode, cancellationToken, input.Interval));
    }

    /// <summary>Stripe's billing portal: change plan, payment method, invoices, cancel.</summary>
    [HttpPost("portal")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<BillingRedirectOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> PortalAsync(CancellationToken cancellationToken)
    {
        var user = currentUser.GetCurrentUser();
        if (!user.IsAuthenticated)
        {
            return Unauthorized();
        }

        return Result(await billing.PortalAsync(user, cancellationToken));
    }

    /// <summary>"Plano e uso" › Faturas: the caller's latest invoices from Stripe (empty when they never paid).</summary>
    [HttpGet("invoices")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<IReadOnlyList<Andor.Subscriptions.Application.Billing.ProviderInvoiceItem>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> InvoicesAsync([FromQuery] int take = 12, CancellationToken cancellationToken = default)
    {
        var user = currentUser.GetCurrentUser();
        if (!user.IsAuthenticated)
        {
            return Unauthorized();
        }

        return Result(await billing.MyInvoicesAsync(user, take, cancellationToken));
    }
}

/// <summary>
/// The signed-in user's own subscription and its self-service changes (screens 03, 05, 07, 08 and 10). The user always
/// comes from the token. Changes are made at Stripe; the local plan follows through the webhook only.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/me")]
[Produces(MediaTypeNames.Application.Json)]
public class MySubscriptionController(IBillingService billing, ICurrentUserService currentUser) : BaseController
{
    /// <summary>Starts the 14-day trial (no card). 202: the plan applies once Stripe's webhook arrives.</summary>
    [HttpPost("billing/trial")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<TrialOutput>), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> TrialAsync([FromBody] TrialInput input, CancellationToken cancellationToken)
    {
        var user = currentUser.GetCurrentUser();
        if (!user.IsAuthenticated)
        {
            return Unauthorized();
        }

        var result = await billing.StartTrialAsync(user, User.FindFirst("email")?.Value, input.PlanCode, cancellationToken, input.Interval);
        if (result.IsFailure)
        {
            return Result(result);
        }

        return StatusCode(StatusCodes.Status202Accepted, new DefaultResponse<TrialOutput?>
        {
            Data = result.Data,
            TraceId = System.Diagnostics.Activity.Current?.TraceId.ToString() ?? string.Empty,
        });
    }

    /// <summary>The subscription for the billing screens; 204 without one.</summary>
    [HttpGet("subscription")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<MySubscriptionOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> GetAsync(CancellationToken cancellationToken)
        => RunAsync(user => billing.GetMySubscriptionAsync(user, cancellationToken));

    [HttpPost("billing/change-plan/preview")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<ChangePlanPreviewOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> PreviewChangePlanAsync([FromBody] ChangePlanInput input, CancellationToken cancellationToken)
        => RunAsync(user => billing.PreviewChangePlanAsync(user, input.PlanCode, cancellationToken));

    /// <summary>Upgrade now (prorated invoice), downgrade at the period end, or the free plan at the period end.</summary>
    [HttpPost("billing/change-plan")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<MySubscriptionOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> ChangePlanAsync([FromBody] ChangePlanInput input, CancellationToken cancellationToken)
        => RunAsync(user => billing.ChangePlanAsync(user, input.PlanCode, cancellationToken));

    [HttpPost("billing/cancel")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<MySubscriptionOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> CancelAsync([FromBody] CancelSubscriptionInput input, CancellationToken cancellationToken)
        => RunAsync(user => billing.CancelAsync(user, input.Reason, input.Comment, cancellationToken));

    [HttpPost("billing/retention")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<MySubscriptionOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> RetentionAsync([FromBody] RetentionInput input, CancellationToken cancellationToken)
        => RunAsync(user => billing.RetentionAsync(user, input.Offer, cancellationToken));

    /// <summary>Undoes a cancellation at the period end or a pause.</summary>
    [HttpPost("billing/resume")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<MySubscriptionOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public Task<IActionResult> ResumeAsync(CancellationToken cancellationToken)
        => RunAsync(user => billing.ResumeAsync(user, cancellationToken));

    private async Task<IActionResult> RunAsync<T>(Func<ApplicationUser, Task<ApplicationResult<T>>> action) where T : class?
    {
        var user = currentUser.GetCurrentUser();
        if (!user.IsAuthenticated)
        {
            return Unauthorized();
        }

        return Result(await action(user));
    }
}

/// <summary>
/// Stripe webhooks. Anonymous: authenticated by the <c>Stripe-Signature</c> header (webhook secret). Answers 2xx for
/// handled, duplicate or irrelevant events and non-2xx when Stripe should retry.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[AllowAnonymous]
[Route("v{version:apiVersion}/webhooks/stripe")]
public class StripeWebhookController(IBillingService billing) : ControllerBase
{
    /// <summary>Stripe signs the raw body, so it is read as is (no model binding). Bigger bodies are not Stripe events.</summary>
    private const int MaxBodyBytes = 512 * 1024;

    [HttpPost]
    [MapToApiVersion("1.0")]
    [RequestSizeLimit(MaxBodyBytes)]
    public async Task<IActionResult> ReceiveAsync(CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(Request.Body);
        var payload = await reader.ReadToEndAsync(cancellationToken);
        var outcome = await billing.HandleWebhookAsync(payload, Request.Headers["Stripe-Signature"].ToString(), cancellationToken);

        return WebhookAnswer.From(outcome);
    }
}

/// <summary>
/// Plans bought inside the mobile app, at the App Store (<c>apple</c>) or Google Play (<c>google</c>). The user always comes
/// from the token; the plan comes from what the store answers about the purchase.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/me/billing/store/{store:regex(^(apple|google)$)}")]
[Produces(MediaTypeNames.Application.Json)]
public class MyStoreBillingController(IStoreBillingService billing, ICurrentUserService currentUser) : BaseController
{
    /// <summary>Products the app may sell to this user.</summary>
    [HttpGet("products")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<StoreCatalogOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ProductsAsync(string store, CancellationToken cancellationToken)
    {
        var user = currentUser.GetCurrentUser();
        return user.IsAuthenticated
            ? Result(await billing.GetCatalogAsync(user, StoreRoute.Parse(store), cancellationToken))
            : Unauthorized();
    }

    /// <summary>Applies a new or restored purchase. The app finishes it at the store only after a 200.</summary>
    [HttpPost("purchases")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<MySubscriptionOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> PurchaseAsync(string store, [FromBody] StorePurchaseInput input, CancellationToken cancellationToken)
    {
        var user = currentUser.GetCurrentUser();
        return user.IsAuthenticated
            ? Result(await billing.SubmitPurchaseAsync(user, StoreRoute.Parse(store), input.Token, cancellationToken))
            : Unauthorized();
    }
}

internal static class StoreRoute
{
    public static BillingProvider Parse(string store) => store == "apple" ? BillingProvider.Apple : BillingProvider.Google;
}

/// <summary>
/// App Store Server Notifications (version 2) and Google Play notifications (Pub/Sub push). Google's are authenticated by
/// the push token; Apple's only make the service read a subscription it already knows from Apple again.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[AllowAnonymous]
[Route("v{version:apiVersion}/webhooks/{store:regex(^(apple|google)$)}")]
public class StoreWebhookController(IStoreBillingService billing) : ControllerBase
{
    private const int MaxBodyBytes = 512 * 1024;

    [HttpPost]
    [MapToApiVersion("1.0")]
    [RequestSizeLimit(MaxBodyBytes)]
    public async Task<IActionResult> ReceiveAsync(string store, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(Request.Body);
        var payload = await reader.ReadToEndAsync(cancellationToken);
        return WebhookAnswer.From(await billing.HandleNotificationAsync(StoreRoute.Parse(store), payload,
            Request.Headers.Authorization.ToString(), cancellationToken));
    }
}

/// <summary>2xx: done, nothing to send again. Anything else makes the provider retry, except 400.</summary>
internal static class WebhookAnswer
{
    public static IActionResult From(WebhookOutcome outcome) => outcome switch
    {
        WebhookOutcome.Invalid => new BadRequestResult(),
        WebhookOutcome.NotConfigured => new StatusCodeResult(StatusCodes.Status503ServiceUnavailable),
        WebhookOutcome.Retry => new StatusCodeResult(StatusCodes.Status500InternalServerError),
        _ => new OkObjectResult(new { received = true, outcome = outcome.ToString() }),
    };
}

/// <summary>
/// The signed-in user's own plan, as a paying user. Entitlements of a specific budget (whose billing owner may be
/// someone else) come from the Budget API.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/me/plan")]
[Produces(MediaTypeNames.Application.Json)]
public class MyPlanController(ISubscriptionService subscriptions, ICurrentUserService currentUser) : BaseController
{
    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<EntitlementsOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken)
    {
        var user = currentUser.GetCurrentUser();
        if (!user.IsAuthenticated)
        {
            return Unauthorized();
        }

        return Result(await subscriptions.GetEntitlementsAsync(user.UserId, cancellationToken));
    }
}
