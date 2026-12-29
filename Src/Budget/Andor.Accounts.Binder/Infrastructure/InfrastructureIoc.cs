using Andor.Accounts.Application.History;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.History;
using Andor.Accounts.Binder.Outbox;
using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.AnnualBudgets.Repositories;
using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.CashFlows.Repositories;
using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.Categories.Repositories;
using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.FinancialMovements.Repositories;
using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.PaymentMethods.Repositories;
using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.SubCategories.Repositories;
using Andor.Accounts.Application.History;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.History;
using Andor.Accounts.Infrastructure;
using Andor.Accounts.Application.History;
using Andor.Accounts.Infrastructure.Entitlements;
using Andor.Authorizations.Application;
using Andor.Foundation.Infrastructure.Messaging;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Accounts.Binder.Infrastructure;

internal static class InfrastructureIoc
{
    internal static IServiceCollection WithAccountsInfrastructure(this IServiceCollection services,
        IConfiguration configuration)
    {
        _ = services.WithAccountsDbContext(configuration);

        _ = services.WithAzureServiceBusMessaging(configuration);

        _ = services.AddScoped<ICommandsAccountRepository, CommandsAccountRepository>();

        // Handlers of the account events (one per consumer).
        _ = services.AddScoped<HistoryStore>();
        _ = services.AddScoped<IHistoryStore>(x => x.GetRequiredService<HistoryStore>());
        _ = services.AddScoped<INoticeAudienceQuery>(x => x.GetRequiredService<HistoryStore>());
        _ = services.AddScoped<MovementHistoryWriter>();
        _ = services.AddScoped<AccountHistoryWriter>();
        _ = services.AddScoped<MovementNoticesSender>();
        _ = services.AddScoped<UpgradeRequestNoticesHandler>();
        _ = services.AddScoped<Andor.Accounts.Application.Movements.CardInvoicesReassigner>();
        _ = services.AddScoped<Andor.Accounts.Application.Movements.AutoRealizedMovementNoticesHandler>();
        _ = services.AddScoped<Andor.Accounts.Application.Movements.ImportedRecurrencesHandler>();
        _ = services.AddScoped<Andor.Accounts.Application.Movements.ReceiptAttachmentRealizer>();
        _ = services.AddScoped<Andor.Accounts.Application.Realtime.AccountRealtimeHandler>();

        _ = services.AddScoped<ICommandsCurrencyRepository, CommandsCurrencyRepository>();

        _ = services.AddScoped<ICommandsCategoryRepository, CommandsCategoryRepository>();

        _ = services.AddScoped<ICommandsSubCategoryRepository, CommandsSubCategoryRepository>();

        _ = services.AddScoped<ICommandsPaymentMethodRepository, CommandsPaymentMethodRepository>();

        _ = services.AddScoped<ICommandsCashFlowRepository, CommandsCashFlowRepository>();

        _ = services.AddScoped<ICommandsAnnualBudgetRepository, CommandsAnnualBudgetRepository>();
        _ = services.AddScoped<Andor.Accounts.Domain.BudgetAreas.Repositories.ICommandsBudgetAreaRepository, CommandsBudgetAreaRepository>();
        _ = services.AddScoped<Andor.Accounts.Domain.CategoryLinks.Repositories.ICategoryLinkRepository, CategoryLinkRepository>();
        _ = services.AddScoped<Andor.Accounts.Application.Planning.IPlanningQueriesRepository, PlanningQueriesRepository>();
        _ = services.AddScoped<Andor.Accounts.Application.Planning.TaskMovementRoleBackfillRunner>();
        _ = services.AddHttpClient<Andor.Accounts.Application.Planning.IAssetTypeLookup, AssetsServiceTypeLookup>(client =>
        {
            var raw = string.IsNullOrWhiteSpace(configuration["Assets:BaseUrl"])
                ? "https+http://assets-service"
                : configuration["Assets:BaseUrl"]!.Trim();
            client.BaseAddress = new Uri(raw.EndsWith('/') ? raw : $"{raw}/");
        });
        _ = services.AddHostedService<TaskMovementRoleBackfillJob>();
        _ = services.AddHttpContextAccessor();
        _ = services.AddScoped<Andor.Accounts.Application.Planning.IPlanningModules, PlanningModules>();
        var planningClient = services.AddHttpClient(PlanningModules.ClientName, client => client.Timeout = TimeSpan.FromSeconds(30));
#pragma warning disable EXTEXP0001 // the default handler repeats a POST that was slow to answer, and a task would be created twice
        _ = planningClient.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        _ = services.AddScoped<Andor.Accounts.Application.Budgets.IBudgetActualsQueries, BudgetActualsQueries>();
        _ = services.AddScoped<Andor.Accounts.Application.Budgets.IBudgetPaymentsQueries, BudgetPaymentsQueries>();
        _ = services.AddScoped<Andor.Accounts.Application.Dashboard.IDashboardQueries, DashboardQueries>();
        _ = services.AddScoped<Andor.Accounts.Application.Queries.IAccountHistoryQueries, AccountHistoryQueries>();
        _ = services.AddScoped<Andor.Accounts.Application.Invites.IInviteReadRepository, InviteReadRepository>();
        _ = services.Configure<Andor.Accounts.Application.Invites.AppLinkOptions>(configuration.GetSection(Andor.Accounts.Application.Invites.AppLinkOptions.SectionName));
        _ = services.AddHostedService<AccountEventRetentionJob>();
        _ = services.AddScoped<Andor.Accounts.Application.Entitlements.IAccountExporter, Andor.Accounts.Infrastructure.Import.AccountExporter>();
        _ = services.AddScoped<Andor.Accounts.Application.Entitlements.IUsageQueries, Andor.Accounts.Infrastructure.Entitlements.UsageQueries>();

        _ = services.AddScoped<Andor.Accounts.Domain.Members.IMemberProfileRepository, MemberProfileRepository>();

        _ = services.AddScoped<Andor.Accounts.Application.Queries.IMovementAttachmentsReader, MovementAttachmentsReader>();

        _ = services.AddScoped<Andor.Accounts.Application.Movements.IAttachmentQueries, AttachmentQueries>();

        _ = services.AddScoped<Andor.Accounts.Application.Movements.IRecurringMovementQueries, RecurringMovementQueries>();
        _ = services.AddScoped<Andor.Accounts.Application.Movements.IPlannedMovementQueries, PlannedMovementQueries>();

        // spreadsheet import (ClosedXML / CsvHelper)
        _ = services.AddSingleton<Andor.Accounts.Application.Import.ISpreadsheetReader, Andor.Accounts.Infrastructure.Import.SpreadsheetReader>();
        _ = services.AddSingleton<Andor.Accounts.Application.Import.IImportTemplateWriter, Andor.Accounts.Infrastructure.Import.ImportTemplateWriter>();
        _ = services.AddScoped<Andor.Accounts.Application.Import.IMovementHistoryLookup, Andor.Accounts.Infrastructure.Import.MovementHistoryLookup>();

        // Azure Blob when the movements-blob-connection secret is set; otherwise in memory (local runs, tests).
        _ = services.Configure<AttachmentStorageOptions>(configuration.GetSection(AttachmentStorageOptions.SectionName));
        if (!string.IsNullOrWhiteSpace(configuration[$"{AttachmentStorageOptions.SectionName}:ConnectionString"]))
        {
            _ = services.AddSingleton<Andor.Accounts.Application.Movements.IAttachmentStorage, AzureBlobAttachmentStorage>();
        }
        else
        {
            _ = services.AddSingleton<Andor.Accounts.Application.Movements.IAttachmentStorage, InMemoryAttachmentStorage>();
        }

        _ = services.AddScoped<Andor.Accounts.Application.Movements.IMovementTrashRepository, MovementTrashRepository>();
        _ = services.AddHostedService<FinancialMovementPurgeJob>();

        // AI import: Claude through the official SDK; without the anthropic-api-key secret the endpoint answers "not configured".
        _ = services.AddOptions<Andor.Accounts.Application.Ai.AiOptions>()
            .Bind(configuration.GetSection(Andor.Accounts.Application.Ai.AiOptions.SectionName))
            .ValidateOnStart();
        _ = services.AddSingleton<Microsoft.Extensions.Options.IValidateOptions<Andor.Accounts.Application.Ai.AiOptions>,
            Andor.Accounts.Application.Ai.AiPricesValidator>();
        _ = services.Configure<Andor.Accounts.Application.Ai.Assistant.AssistantOptions>(
            configuration.GetSection(Andor.Accounts.Application.Ai.Assistant.AssistantOptions.SectionName));
        _ = services.AddSingleton<Andor.Accounts.Application.Ai.Assistant.IAssistantModel, Andor.Accounts.Infrastructure.Ai.AnthropicAssistantModel>();
        _ = services.AddSingleton<Andor.Accounts.Infrastructure.Ai.AnthropicDocumentExtractor>();
        _ = services.AddSingleton<Andor.Accounts.Application.Ai.IDocumentExtractor>(sp =>
            sp.GetRequiredService<Andor.Accounts.Infrastructure.Ai.AnthropicDocumentExtractor>());
        _ = services.AddSingleton<Andor.Accounts.Application.Ai.IStatementExtractor>(sp =>
            sp.GetRequiredService<Andor.Accounts.Infrastructure.Ai.AnthropicDocumentExtractor>());
        _ = services.AddSingleton<Andor.Accounts.Application.Ai.Documents.IDocumentReader, Andor.Accounts.Infrastructure.Ai.AnthropicDocumentReader>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.Documents.IDocumentReadingRepository, Andor.Accounts.Infrastructure.Ai.DocumentReadingRepository>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.Documents.IDocumentRuleRepository, Andor.Accounts.Infrastructure.Ai.DocumentRuleRepository>();
        _ = services.AddHostedService<Andor.Accounts.Infrastructure.Ai.DocumentReadingCleanupJob>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.IAiUsageRepository, Andor.Accounts.Infrastructure.Ai.AiUsageRepository>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.IAiDraftRepository, Andor.Accounts.Infrastructure.Ai.AiDraftRepository>();
        _ = services.AddHostedService<Andor.Accounts.Infrastructure.Ai.AiDraftCleanupJob>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.Assistant.IAssistantSessionRepository, Andor.Accounts.Infrastructure.Ai.AssistantSessionRepository>();
        _ = services.AddHostedService<Andor.Accounts.Infrastructure.Ai.AssistantSessionCleanupJob>();

        _ = services.AddScoped<IOutboxContextProvider, AccountsOutboxContextProvider>();

        _ = services.AddOutboxDispatcher();

        // Plans, roles and entitlements (ADR-0010).
        _ = services.AddMemoryCache();
        services.TryAddSingleton(TimeProvider.System);
        _ = services.AddScoped<IAccountAccessResolver, AccountAccessResolver>();
        _ = services.AddScoped<PermissionService>();
        _ = services.AddScoped<IPermissionService>(sp => sp.GetRequiredService<PermissionService>());
        _ = services.AddScoped<IEntitlementService, EntitlementService>();
        _ = services.AddScoped<IEntitlementsProjection, EntitlementsProjection>();
        _ = services.AddScoped<IAccountUsageQueries, AccountUsageQueries>();
        _ = services.AddScoped<IAccountRolesService, AccountRolesService>();
        _ = services.AddScoped<IBudgetQuota, BudgetQuota>();
        _ = services.AddScoped<Andor.Accounts.Application.ISharedBudgets, SharedBudgets>();
        _ = services.AddScoped<Andor.Accounts.Application.OwnUserDeactivation>();
        _ = services.AddAccountAuthorization();

        _ = services.AddScoped<IAccountQueriesRepository, AccountQueriesRepository>();
        _ = services.AddScoped<IFinancialMovementQueriesRepository, FinancialMovementQueriesRepository>();

        return services;
    }
}
