using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Infrastructure.Context;
using Andor.Authorizations.Domain.Permissions;
using Andor.ComponentTests.Common;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.ComponentTests;

public sealed class AccountsApiFactory : ComponentTestWebApplicationFactory<Program, AccountsContext>
{
    /// <summary>Extra replacements for one test class (e.g. a fake AI extractor). Set before the first request.</summary>
    public Action<IServiceCollection>? TestServices { get; set; }

    protected override void ConfigureAdditionalTestServices(IServiceCollection services)
    {
        _ = services.AddControllers().AddApplicationPart(typeof(ExportProbeController).Assembly);
        _ = services.ConfigureDbContext<AccountsContext>((provider, options) => options.AddInterceptors(new InlineAccountBus(provider)));
        TestServices?.Invoke(services);
    }

    /// <summary>Applies a Subscriptions <c>PlanCatalogChanged</c> as the consumer would.</summary>
    public async Task PublishPlansAsync(int version, params PlanSnapshotInput[] plans)
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IEntitlementsProjection>()
            .ApplyPlanCatalogAsync(version, plans, CancellationToken.None);
    }

    /// <summary>Applies a Subscriptions <c>SubscriptionChanged</c> as the consumer would.</summary>
    public async Task PublishSubscriptionAsync(Guid billingOwnerId, string planCode, string status, DateTime? periodEnd = null)
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IEntitlementsProjection>()
            .ApplySubscriptionAsync(billingOwnerId, planCode, status, periodEnd, DateTime.UtcNow, CancellationToken.None);
    }
}

/// <summary>
/// Stand-in for a future export endpoint: the expressive declaration from ADR-0010. The policy alone checks membership,
/// the role's <c>reports.export</c> permission and the plan's <c>reports.export</c> feature.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/account/{accountId:guid}/reports/export")]
public sealed class ExportProbeController : ControllerBase
{
    [HttpPost]
    [MapToApiVersion("1.0")]
    [Authorize(Policy = AccountOperations.ReportsExport)]
    public IActionResult Export(Guid accountId) => Ok(new { accountId });
}
