using Andor.Subscriptions.Application.Billing;
using SubscriptionStatus = Andor.Subscriptions.Domain.Subscriptions.SubscriptionStatus;
using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace Andor.Subscriptions.Infrastructure.Billing;

/// <summary>
/// <c>Stripe</c> configuration section. <see cref="ApiKey"/> and <see cref="WebhookSecret"/> come from ConfigVault
/// (secrets <c>stripe-api-key</c> and <c>stripe-webhook-secret</c>); the URLs are pages of the SaaS front end.
/// </summary>
public sealed class StripeOptions
{
    public const string SectionName = "Stripe";

    public string? ApiKey { get; set; }

    public string? WebhookSecret { get; set; }

    /// <summary>Front end address (<c>App:PublicUrl</c>); the return pages below are appended to it.</summary>
    public string PublicUrl { get; set; } = "http://localhost:3000";

    /// <summary>Where checkout returns after payment (screen 07). <c>{CHECKOUT_SESSION_ID}</c> is filled in by Stripe.</summary>
    public string SuccessUrl => PageUrl("assinatura/confirmada?session_id={CHECKOUT_SESSION_ID}");

    /// <summary>Where an abandoned checkout returns (screen 05).</summary>
    public string CancelUrl => PageUrl("assinatura/escolher");

    public string PortalReturnUrl => PageUrl("assinatura/gerenciar");

    /// <summary>Coupon of the "discount" retention offer (screen 10). Without it the offer is not shown.</summary>
    public string? RetentionCouponId { get; set; }

    /// <summary>
    /// Stripe Managed Payments (Stripe as merchant of record) does not support setup-mode Checkout, which the trial-to-paid
    /// flow needs. <c>false</c> disables it on every Checkout session; <c>null</c> sends nothing (accounts without it).
    /// </summary>
    public bool? ManagedPaymentsEnabled { get; set; }

    /// <summary>Webhooks older than this are rejected (replay protection), as Stripe recommends.</summary>
    public long WebhookToleranceSeconds { get; set; } = 300;

    private string PageUrl(string path) => $"{PublicUrl.TrimEnd('/')}/{path}";
}

/// <summary>
/// Stripe through Stripe.net. Never creates or edits prices. Metadata <c>user_id</c> on the customer, the checkout session
/// and the subscription ties every Stripe object back to the paying user.
/// </summary>
public sealed class StripePaymentProvider(IOptions<StripeOptions> options) : IPaymentProvider
{
    public const string UserIdMetadata = "user_id";
    public const string PlanCodeMetadata = "plan_code";
    public const string SubscriptionIdMetadata = "subscription_id";

    private readonly StripeOptions _options = options.Value;
    private StripeClient? _client;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.ApiKey) && !string.IsNullOrWhiteSpace(_options.WebhookSecret);

    public string? RetentionCouponId => string.IsNullOrWhiteSpace(_options.RetentionCouponId) ? null : _options.RetentionCouponId;

    private StripeClient Client => _client ??= new StripeClient(_options.ApiKey);

    public async Task<ProviderPrice?> GetPriceAsync(string priceId, CancellationToken cancellationToken)
    {
        try
        {
            var price = await new PriceService(Client).GetAsync(priceId, cancellationToken: cancellationToken);
            return new ProviderPrice(price.Id, price.Active, price.Currency, price.UnitAmount, price.Recurring?.Interval,
                price.Recurring?.IntervalCount ?? 0);
        }
        catch (StripeException ex) when (ex.StripeError?.Code == "resource_missing")
        {
            return null;
        }
    }

    public async Task<string> CreateCustomerAsync(Guid userId, string? email, CancellationToken cancellationToken)
    {
        var customer = await new CustomerService(Client).CreateAsync(
            new CustomerCreateOptions
            {
                Email = string.IsNullOrWhiteSpace(email) ? null : email,
                Metadata = new Dictionary<string, string> { [UserIdMetadata] = userId.ToString("D") },
            },
            // Two concurrent checkouts of one user create a single customer (Stripe keeps idempotency keys for 24 h).
            new RequestOptions { IdempotencyKey = $"customer-{userId:N}" },
            cancellationToken);
        return customer.Id;
    }

    public async Task<string> CreateCheckoutSessionAsync(CheckoutRequest request, CancellationToken cancellationToken)
    {
        var metadata = Metadata(request.UserId, request.PlanCode);

        var sessionOptions = new SessionCreateOptions
        {
            Mode = "subscription",
            Customer = request.CustomerId,
            ClientReferenceId = request.UserId.ToString("D"),
            LineItems = [new SessionLineItemOptions { Price = request.PriceId, Quantity = 1 }],
            SubscriptionData = new SessionSubscriptionDataOptions { Metadata = metadata },
            Metadata = metadata,
            SuccessUrl = _options.SuccessUrl,
            CancelUrl = _options.CancelUrl,
        };
        var session = await new SessionService(Client).CreateAsync(WithManagedPayments(sessionOptions), cancellationToken: cancellationToken);
        return session.Url;
    }

    public async Task<string> CreateSetupCheckoutSessionAsync(SetupCheckoutRequest request, CancellationToken cancellationToken)
    {
        var metadata = Metadata(request.UserId, request.PlanCode);
        metadata[SubscriptionIdMetadata] = request.SubscriptionId;

        var sessionOptions = new SessionCreateOptions
        {
            Mode = "setup",
            Customer = request.CustomerId,
            // Required by setup mode with dynamic payment methods.
            Currency = request.Currency.ToLowerInvariant(),
            ClientReferenceId = request.UserId.ToString("D"),
            SetupIntentData = new SessionSetupIntentDataOptions { Metadata = metadata },
            Metadata = metadata,
            SuccessUrl = _options.SuccessUrl,
            CancelUrl = _options.CancelUrl,
        };
        var session = await new SessionService(Client).CreateAsync(WithManagedPayments(sessionOptions), cancellationToken: cancellationToken);
        return session.Url;
    }

    public async Task<string> CreateTrialSubscriptionAsync(TrialRequest request, CancellationToken cancellationToken)
    {
        var subscription = await new SubscriptionService(Client).CreateAsync(
            new SubscriptionCreateOptions
            {
                Customer = request.CustomerId,
                Items = [new SubscriptionItemOptions { Price = request.PriceId, Quantity = 1 }],
                TrialPeriodDays = request.TrialDays,
                TrialSettings = new SubscriptionTrialSettingsOptions
                {
                    EndBehavior = new SubscriptionTrialSettingsEndBehaviorOptions { MissingPaymentMethod = "cancel" },
                },
                PaymentSettings = new SubscriptionPaymentSettingsOptions { SaveDefaultPaymentMethod = "on_subscription" },
                Metadata = Metadata(request.UserId, request.PlanCode),
            },
            // A double click starts a single trial.
            new RequestOptions { IdempotencyKey = $"trial-{request.UserId:N}" },
            cancellationToken);
        return subscription.Id;
    }

    public async Task<string> CreatePortalSessionAsync(string customerId, CancellationToken cancellationToken)
    {
        var session = await new Stripe.BillingPortal.SessionService(Client).CreateAsync(
            new Stripe.BillingPortal.SessionCreateOptions { Customer = customerId, ReturnUrl = _options.PortalReturnUrl },
            cancellationToken: cancellationToken);
        return session.Url;
    }

    public ProviderWebhookEvent ParseWebhook(string payload, string? signature)
    {
        if (string.IsNullOrWhiteSpace(signature))
        {
            throw new InvalidWebhookException("The Stripe-Signature header is missing.");
        }

        Event stripeEvent;
        try
        {
            // The account's webhook API version may differ from the library's: only identifiers are read here and the
            // state is fetched again, so a version mismatch is not a reason to drop the event.
            stripeEvent = EventUtility.ConstructEvent(payload, signature, _options.WebhookSecret,
                _options.WebhookToleranceSeconds, throwOnApiVersionMismatch: false);
        }
        catch (StripeException ex)
        {
            throw new InvalidWebhookException(ex.Message, ex);
        }

        return stripeEvent.Data?.Object switch
        {
            Subscription subscription => new(stripeEvent.Id, stripeEvent.Type, subscription.Id, subscription.CustomerId, null,
                subscription.Id),
            Session session => new(stripeEvent.Id, stripeEvent.Type,
                session.SubscriptionId ?? MetadataValue(session.Metadata, SubscriptionIdMetadata),
                session.CustomerId, session.ClientReferenceId, session.Id, session.Mode),
            Invoice invoice => new(stripeEvent.Id, stripeEvent.Type, invoice.Parent?.SubscriptionDetails?.SubscriptionId,
                invoice.CustomerId, null, invoice.Id),
            _ => new(stripeEvent.Id, stripeEvent.Type, null, null, null),
        };
    }

    public async Task<ProviderSubscription?> GetSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken)
    {
        var subscription = await FindSubscriptionAsync(subscriptionId, null, cancellationToken);
        var item = subscription?.Items?.Data?.FirstOrDefault();
        if (subscription is null || item?.Price is null)
        {
            return null;
        }

        Guid? userId = Guid.TryParse(MetadataValue(subscription.Metadata, UserIdMetadata), out var parsed) ? parsed : null;

        return new ProviderSubscription(subscription.Id, subscription.CustomerId, item.Price.Id, MapStatus(subscription.Status),
            Utc(item.CurrentPeriodEnd), subscription.CancelAtPeriodEnd, userId, UtcOrNull(subscription.TrialEnd));
    }

    public async Task<IReadOnlyList<ProviderInvoiceItem>> ListInvoicesAsync(string customerId, int take, CancellationToken cancellationToken)
    {
        var invoices = await new InvoiceService(Client).ListAsync(new InvoiceListOptions { Customer = customerId, Limit = take },
            cancellationToken: cancellationToken);
        return invoices.Data
            .Select(i => new ProviderInvoiceItem(i.Id, i.Created, i.Lines?.Data?.FirstOrDefault()?.Description ?? i.Description,
                i.Total / 100m, i.Currency?.ToUpperInvariant() ?? string.Empty, i.Status ?? string.Empty, i.InvoicePdf))
            .ToList();
    }

    public async Task<ProviderSubscriptionDetails?> GetSubscriptionDetailsAsync(string subscriptionId,
        CancellationToken cancellationToken)
    {
        var subscription = await FindSubscriptionAsync(subscriptionId, ["default_payment_method", "schedule"], cancellationToken);
        var item = subscription?.Items?.Data?.FirstOrDefault();
        if (subscription is null || item?.Price is null)
        {
            return null;
        }

        var card = subscription.DefaultPaymentMethod?.Card;
        ProviderPaymentMethod? paymentMethod;
        if (card is null)
        {
            paymentMethod = subscription.DefaultPaymentMethod is { } other ? new ProviderPaymentMethod(other.Type, "") : null;
        }
        else
        {
            paymentMethod = new ProviderPaymentMethod(card.Brand, card.Last4);
        }

        // A pending downgrade is the price of the schedule phase that starts after the current one.
        string? scheduledPrice = null;
        if (subscription.Schedule is { } schedule && schedule.Status is "active" or "not_started")
        {
            scheduledPrice = schedule.Phases?
                .Where(phase => phase.StartDate > DateTime.UtcNow)
                .OrderBy(phase => phase.StartDate)
                .Select(phase => phase.Items?.FirstOrDefault()?.PriceId)
                .FirstOrDefault(price => price is not null && price != item.Price.Id);
        }

        return new ProviderSubscriptionDetails(
            subscription.Id,
            item.Id,
            item.Price.Id,
            MapStatus(subscription.Status),
            UtcOrNull(subscription.TrialEnd),
            Utc(item.CurrentPeriodEnd),
            subscription.CancelAtPeriodEnd,
            subscription.PauseCollection is { } pause ? UtcOrNull(pause.ResumesAt) ?? DateTime.MaxValue : null,
            paymentMethod,
            await NextInvoiceAsync(subscription, cancellationToken),
            subscription.ScheduleId ?? subscription.Schedule?.Id,
            scheduledPrice);
    }

    public async Task<ProviderSetupSession?> GetSetupSessionAsync(string sessionId, CancellationToken cancellationToken)
    {
        Session session;
        try
        {
            session = await new SessionService(Client).GetAsync(sessionId,
                new SessionGetOptions { Expand = ["setup_intent"] }, cancellationToken: cancellationToken);
        }
        catch (StripeException ex) when (ex.StripeError?.Code == "resource_missing")
        {
            return null;
        }

        var metadata = session.SetupIntent?.Metadata is { Count: > 0 } intentMetadata ? intentMetadata : session.Metadata;
        Guid? userId = Guid.TryParse(MetadataValue(metadata, UserIdMetadata), out var parsed) ? parsed : null;
        return new ProviderSetupSession(session.Id, MetadataValue(metadata, SubscriptionIdMetadata),
            MetadataValue(metadata, PlanCodeMetadata), session.SetupIntent?.PaymentMethodId, userId);
    }

    public Task SetDefaultPaymentMethodAsync(string subscriptionId, string paymentMethodId, CancellationToken cancellationToken)
        => new SubscriptionService(Client).UpdateAsync(subscriptionId,
            new SubscriptionUpdateOptions { DefaultPaymentMethod = paymentMethodId }, cancellationToken: cancellationToken);

    public async Task ChangePriceAsync(string subscriptionId, string newPriceId, bool prorate, CancellationToken cancellationToken)
    {
        var service = new SubscriptionService(Client);
        var subscription = await service.GetAsync(subscriptionId, cancellationToken: cancellationToken);
        var item = subscription.Items.Data[0];
        await service.UpdateAsync(subscriptionId, new SubscriptionUpdateOptions
        {
            Items = [new SubscriptionItemOptions { Id = item.Id, Price = newPriceId, Quantity = 1 }],
            ProrationBehavior = prorate ? "always_invoice" : "none",
        }, cancellationToken: cancellationToken);
    }

    public async Task SchedulePriceChangeAsync(string subscriptionId, string newPriceId, CancellationToken cancellationToken)
    {
        var subscription = await new SubscriptionService(Client).GetAsync(subscriptionId, cancellationToken: cancellationToken);
        var schedules = new SubscriptionScheduleService(Client);
        var schedule = subscription.ScheduleId is { } existing
            ? await schedules.GetAsync(existing, cancellationToken: cancellationToken)
            : await schedules.CreateAsync(new SubscriptionScheduleCreateOptions { FromSubscription = subscriptionId },
                cancellationToken: cancellationToken);

        var current = schedule.Phases.First(phase => phase.StartDate <= DateTime.UtcNow && phase.EndDate > DateTime.UtcNow);
        // Rewriting the phases without the trial end would end a running trial at once.
        var trialEnd = current.TrialEnd is { } end && end > DateTime.UtcNow ? end : (DateTime?)null;
        await schedules.UpdateAsync(schedule.Id, new SubscriptionScheduleUpdateOptions
        {
            EndBehavior = "release",
            ProrationBehavior = "none",
            Phases =
            [
                new SubscriptionSchedulePhaseOptions
                {
                    Items = current.Items
                        .Select(phaseItem => new SubscriptionSchedulePhaseItemOptions { Price = phaseItem.PriceId, Quantity = phaseItem.Quantity })
                        .ToList(),
                    StartDate = current.StartDate,
                    EndDate = current.EndDate,
                    TrialEnd = trialEnd,
                },
                new SubscriptionSchedulePhaseOptions
                {
                    Items = [new SubscriptionSchedulePhaseItemOptions { Price = newPriceId, Quantity = 1 }],
                    StartDate = current.EndDate,
                    Duration = new SubscriptionSchedulePhaseDurationOptions { Interval = "month", IntervalCount = 1 },
                },
            ],
        }, cancellationToken: cancellationToken);
    }

    public Task ReleaseScheduleAsync(string scheduleId, CancellationToken cancellationToken)
        => new SubscriptionScheduleService(Client).ReleaseAsync(scheduleId, cancellationToken: cancellationToken);

    public async Task<ProviderChangePreview> PreviewPriceChangeAsync(string subscriptionId, string itemId, string newPriceId,
        CancellationToken cancellationToken)
    {
        var invoice = await new InvoiceService(Client).CreatePreviewAsync(new InvoiceCreatePreviewOptions
        {
            Subscription = subscriptionId,
            SubscriptionDetails = new InvoiceSubscriptionDetailsOptions
            {
                Items = [new InvoiceSubscriptionDetailsItemOptions { Id = itemId, Price = newPriceId, Quantity = 1 }],
                ProrationBehavior = "always_invoice",
            },
        }, cancellationToken: cancellationToken);
        return new ProviderChangePreview(invoice.AmountDue, invoice.Currency);
    }

    public Task SetCancelAtPeriodEndAsync(string subscriptionId, bool cancel, string? feedback, string? comment,
        CancellationToken cancellationToken)
        => new SubscriptionService(Client).UpdateAsync(subscriptionId, new SubscriptionUpdateOptions
        {
            CancelAtPeriodEnd = cancel,
            CancellationDetails = cancel && (feedback is not null || comment is not null)
                ? new SubscriptionCancellationDetailsOptions { Feedback = feedback, Comment = comment }
                : null,
        }, cancellationToken: cancellationToken);

    public Task ApplyCouponAsync(string subscriptionId, string couponId, CancellationToken cancellationToken)
        => new SubscriptionService(Client).UpdateAsync(subscriptionId, new SubscriptionUpdateOptions
        {
            Discounts = [new SubscriptionDiscountOptions { Coupon = couponId }],
        }, cancellationToken: cancellationToken);

    public Task PauseCollectionAsync(string subscriptionId, DateTime resumesAt, CancellationToken cancellationToken)
        => new SubscriptionService(Client).UpdateAsync(subscriptionId, new SubscriptionUpdateOptions
        {
            PauseCollection = new SubscriptionPauseCollectionOptions { Behavior = "void", ResumesAt = resumesAt },
        }, cancellationToken: cancellationToken);

    public Task ResumeCollectionAsync(string subscriptionId, CancellationToken cancellationToken)
    {
        // An empty value unsets pause_collection.
        var updateOptions = new SubscriptionUpdateOptions();
        updateOptions.AddExtraParam("pause_collection", "");
        return new SubscriptionService(Client).UpdateAsync(subscriptionId, updateOptions, cancellationToken: cancellationToken);
    }

    /// <summary>Stripe statuses: only active, trialing and past_due keep the plan (see BillingRules).</summary>
    public static SubscriptionStatus MapStatus(string? status) => status switch
    {
        "active" => SubscriptionStatus.Active,
        "trialing" => SubscriptionStatus.Trialing,
        "past_due" => SubscriptionStatus.PastDue,
        "canceled" => SubscriptionStatus.Canceled,
        "incomplete" => SubscriptionStatus.Incomplete,
        // incomplete_expired, unpaid, paused and anything new: the plan does not apply.
        _ => SubscriptionStatus.Expired,
    };

    private async Task<Subscription?> FindSubscriptionAsync(string subscriptionId, List<string>? expand,
        CancellationToken cancellationToken)
    {
        try
        {
            return await new SubscriptionService(Client).GetAsync(subscriptionId,
                expand is null ? null : new SubscriptionGetOptions { Expand = expand }, cancellationToken: cancellationToken);
        }
        catch (StripeException ex) when (ex.StripeError?.Code == "resource_missing")
        {
            return null;
        }
    }

    /// <summary>The upcoming invoice; none when the subscription ends at the period end or is canceled.</summary>
    private async Task<ProviderInvoice?> NextInvoiceAsync(Subscription subscription, CancellationToken cancellationToken)
    {
        if (subscription.CancelAtPeriodEnd || subscription.Status is "canceled" or "incomplete_expired")
        {
            return null;
        }

        try
        {
            var invoice = await new InvoiceService(Client).CreatePreviewAsync(
                new InvoiceCreatePreviewOptions { Subscription = subscription.Id }, cancellationToken: cancellationToken);
            var date = invoice.NextPaymentAttempt ?? (invoice.PeriodEnd == default ? (DateTime?)null : invoice.PeriodEnd);
            return new ProviderInvoice(invoice.AmountDue, invoice.Currency, UtcOrNull(date));
        }
        catch (StripeException)
        {
            return null;
        }
    }

    private SessionCreateOptions WithManagedPayments(SessionCreateOptions options)
    {
        if (_options.ManagedPaymentsEnabled is { } enabled)
        {
            options.AddExtraParam("managed_payments", new Dictionary<string, object> { ["enabled"] = enabled });
        }

        return options;
    }

    private static Dictionary<string, string> Metadata(Guid userId, string planCode) => new()
    {
        [UserIdMetadata] = userId.ToString("D"),
        [PlanCodeMetadata] = planCode,
    };

    private static string? MetadataValue(IDictionary<string, string>? metadata, string key)
        => metadata is not null && metadata.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private static DateTime? Utc(DateTime value) => value == default ? null : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static DateTime? UtcOrNull(DateTime? value) => value is { } v ? Utc(v) : null;
}
