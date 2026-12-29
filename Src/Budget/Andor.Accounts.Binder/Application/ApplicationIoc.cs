using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Application.Commands;
using Andor.Accounts.Application.Commands.Interfaces;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Domain.Accounts;
using Andor.Foundation.Binder;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Binder.Application;

internal static class ApplicationIoc
{
    public static IServiceCollection WithAccountsApplication(this IServiceCollection services)
    {
        _ = services.AddSingleton<IAkkaModule, ApplicationAkkaModule>();

        _ = services.AddScoped<IAccountValidator, AccountValidator>();

        _ = services.AddScoped<IAccountCommandsService, AccountCommandsService>();

        _ = services.AddScoped<IAnnualBudgetService, AnnualBudgetService>();
        _ = services.AddScoped<IBudgetVsActualService, BudgetVsActualService>();
        _ = services.AddScoped<IBudgetPaymentsService, BudgetPaymentsService>();
        _ = services.AddScoped<IBudgetAreasService, BudgetAreasService>();
        _ = services.AddScoped<Andor.Accounts.Application.Planning.ICategoryLinksService, Andor.Accounts.Application.Planning.CategoryLinksService>();
        _ = services.AddScoped<Andor.Accounts.Application.Planning.IPlanningSupportService, Andor.Accounts.Application.Planning.PlanningSupportService>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.Assistant.IAssistantService, Andor.Accounts.Application.Ai.Assistant.AssistantService>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.Assistant.IAssistantSessionsCleanupService, Andor.Accounts.Application.Ai.Assistant.AssistantSessionsCleanupService>();
        _ = services.AddScoped<Andor.Accounts.Application.Entitlements.IMemberPermissions, Andor.Accounts.Application.Entitlements.MemberPermissions>();
        _ = services.AddScoped<Andor.Accounts.Application.Queries.IAccountHistoryService, Andor.Accounts.Application.Queries.AccountHistoryService>();
        _ = services.AddScoped<Andor.Accounts.Application.Queries.IAccountHistoryRetentionService, Andor.Accounts.Application.Queries.AccountHistoryRetentionService>();
        _ = services.AddScoped<Andor.Accounts.Application.Entitlements.IUpgradeRequestService, Andor.Accounts.Application.Entitlements.UpgradeRequestService>();
        _ = services.AddScoped<Andor.Accounts.Application.Invites.IInviteService, Andor.Accounts.Application.Invites.InviteService>();
        _ = services.AddScoped<Andor.Accounts.Application.Entitlements.IAccountExportService, Andor.Accounts.Application.Entitlements.AccountExportService>();
        _ = services.AddScoped<Andor.Accounts.Application.Movements.IMovementLookupService, Andor.Accounts.Application.Movements.MovementLookupService>();
        _ = services.AddScoped<Andor.Accounts.Application.Entitlements.IUsageService, Andor.Accounts.Application.Entitlements.UsageService>();
        _ = services.AddScoped<Andor.Accounts.Application.Dashboard.IDashboardService, Andor.Accounts.Application.Dashboard.DashboardService>();
        _ = services.AddScoped<Andor.Accounts.Application.Movements.IMovementStatusService, Andor.Accounts.Application.Movements.MovementStatusService>();
        _ = services.AddScoped<Andor.Accounts.Application.Entitlements.IHistoryWindowService, Andor.Accounts.Application.Entitlements.HistoryWindowService>();

        _ = services.AddScoped<Andor.Accounts.Application.Movements.IMovementOutputBuilder, Andor.Accounts.Application.Movements.MovementOutputBuilder>();

        _ = services.AddScoped<Andor.Accounts.Application.Movements.IFinancialMovementCommandsService, Andor.Accounts.Application.Movements.FinancialMovementCommandsService>();

        _ = services.AddScoped<Andor.Accounts.Application.Movements.IMovementAttachmentsService, Andor.Accounts.Application.Movements.MovementAttachmentsService>();
        _ = services.AddScoped<Andor.Accounts.Application.Movements.IMovementTrashService, Andor.Accounts.Application.Movements.MovementTrashService>();

        _ = services.AddScoped<Andor.Accounts.Application.Ai.IPlanningAiUsageService, Andor.Accounts.Application.Ai.PlanningAiUsageService>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.IAiMeter, Andor.Accounts.Application.Ai.AiMeter>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.IExtractionContexts, Andor.Accounts.Application.Ai.ExtractionContexts>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.Documents.IDocumentRulesService, Andor.Accounts.Application.Ai.Documents.DocumentRulesService>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.Documents.IDocumentReadingsService, Andor.Accounts.Application.Ai.Documents.DocumentReadingsService>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.Documents.IDocumentReadingsCleanupService, Andor.Accounts.Application.Ai.Documents.DocumentReadingsCleanupService>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.IAiDraftService, Andor.Accounts.Application.Ai.AiDraftService>();
        _ = services.AddScoped<Andor.Accounts.Application.Ai.IAiDraftsCleanupService, Andor.Accounts.Application.Ai.AiDraftsCleanupService>();

        _ = services.AddScoped<Andor.Accounts.Application.Import.IMovementImportService, Andor.Accounts.Application.Import.MovementImportService>();

        _ = services.AddScoped<Andor.Accounts.Application.Movements.IRecurringMovementsService, Andor.Accounts.Application.Movements.RecurringMovementsService>();
        _ = services.AddScoped<Andor.Accounts.Application.Movements.IPlannedMovementsService, Andor.Accounts.Application.Movements.PlannedMovementsService>();
        _ = services.AddScoped<Andor.Accounts.Application.Movements.PlannedMovementNotices>();
        _ = services.AddScoped<Andor.Accounts.Application.Movements.PlannedMovementsRunner>();
        _ = services.AddScoped<Andor.Accounts.Application.Movements.RecurringMovementsRunner>();

        _ = services.AddScoped<IAccountQueriesService, AccountQueriesService>();
        _ = services.AddScoped<ICurrencyQueriesService, CurrencyQueriesService>();

        _ = services.AddScoped<IAccountSubCategoriesQueriesService, AccountSubCategoriesQueriesService>();

        _ = services.AddScoped<IAccountCategoriesQueriesService, AccountCategoriesQueriesService>();

        _ = services.AddScoped<IAccountPaymentMethodQueriesService, AccountPaymentMethodQueriesService>();

        _ = services.AddScoped<IAccountFinancialMovementsQueriesService, AccountFinancialMovementsQueriesService>();

        return services;
    }
}
