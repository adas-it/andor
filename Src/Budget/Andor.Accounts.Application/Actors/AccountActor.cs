using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Entitlements;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Categories.Repositories;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.Repositories;
using Andor.Accounts.Domain.SubCategories.Repositories;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Application.Actors;

public partial class AccountActor : ReceiveActor, IWithUnboundedStash
{
    private readonly AccountId _id;
    private Account? _account;
    private readonly IServiceProvider _serviceProvider;

    public IStash? Stash { get; set; }

    public AccountActor(AccountId id, IServiceProvider serviceProvider)
    {
        _id = id;
        _serviceProvider = serviceProvider;

        Become(Loading);
    }

    /// <summary>
    /// The aggregate is kept between commands: start every message with a clean set of notifications, otherwise one
    /// failed command (validation, plan limit, ...) made every later command on this account fail.
    /// </summary>
    protected override bool AroundReceive(Receive receive, object message)
    {
        _account?.ResetNotifications();
        return base.AroundReceive(receive, message);
    }

    /// <summary>A limit of the plan of this budget's billing owner (ADR-0010).</summary>
    private static async Task<LimitValue?> LimitAsync(IServiceProvider services, Guid billingOwnerId, string key,
        CancellationToken cancellationToken)
        => (await services.GetRequiredService<IEntitlementService>()
            .GetForBillingOwnerAsync(billingOwnerId, cancellationToken)).EnforceableLimit(key);

    protected override void PreStart()
    {
        Self.Tell(new PreLoadAccount(_id));
        base.PreStart();
    }

    private void Loading()
    {
        ReceiveAsync<PreLoadAccount>(async _ =>
        {
            if (await TryLoadAsync())
                Become(Ready);
            else
                Become(Missing);

            Stash!.UnstashAll();
        });

        ReceiveAsync<CreateAccountCommand>(HandleCreateAsync);

        ReceiveAny(_ => Stash!.Stash());
    }

    /// <summary>
    /// There is no account with this id (yet). Only its creation is expected; anything else looks again and, without an
    /// account, fails the caller's Ask: left unanswered it would wait forever, and a consumer waiting on it stops its
    /// whole subscription.
    /// </summary>
    private void Missing()
    {
        ReceiveAsync<CreateAccountCommand>(HandleCreateAsync);

        ReceiveAsync<object>(async _ =>
        {
            if (!await TryLoadAsync())
            {
                Sender.Tell(new Status.Failure(new InvalidOperationException($"Account {_id.Value} not found.")));
                return;
            }

            Stash!.Stash();
            Become(Ready);
            Stash.UnstashAll();
        });
    }

    private async Task<bool> TryLoadAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
        _account = await repo.GetByIdAsync(_id, CancellationToken.None);
        return _account is not null;
    }

    private void Ready()
    {
        ReceiveAsync<SeedAccountDefaultsCommand>(HandleSeedDefaultsAsync);
        ReceiveAsync<AddFinancialMovementCommand>(HandleAddFinancialMovementAsync);
        ReceiveAsync<EditFinancialMovementCommand>(HandleEditFinancialMovementAsync);
        ReceiveAsync<EditPayslipCommand>(HandleEditPayslipAsync);
        ReceiveAsync<PatchFinancialMovementCommand>(HandlePatchFinancialMovementAsync);
        ReceiveAsync<DeleteFinancialMovementCommand>(HandleDeleteFinancialMovementAsync);
        ReceiveAsync<RestoreFinancialMovementCommand>(HandleRestoreFinancialMovementAsync);
        ReceiveAsync<RevertFinancialMovementEditCommand>(HandleRevertFinancialMovementEditAsync);
        ReceiveAsync<InviteMemberByEmailCommand>(HandleInviteMemberByEmailAsync);
        ReceiveAsync<InviteMemberByUserCommand>(HandleInviteMemberByUserAsync);
        ReceiveAsync<AnswerInviteCommand>(HandleAnswerInviteAsync);
        ReceiveAsync<CreateCustomCategoryCommand>(HandleCreateCustomCategoryAsync);
        ReceiveAsync<CreateCustomSubCategoryCommand>(HandleCreateCustomSubCategoryAsync);
        ReceiveAsync<CreateCustomPaymentMethodCommand>(HandleCreateCustomPaymentMethodAsync);
        ReceiveAsync<UpdateAccountDetailsCommand>(HandleUpdateAccountDetailsAsync);
        ReceiveAsync<SetAccountStartMonthCommand>(HandleSetStartMonthAsync);
        ReceiveAsync<SetAccountOpeningBalanceCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.SetOpeningBalance(cmd.OpeningBalance, cmd.CurrentUser.UserId))));
        ReadyClassification();
        ReadyMembers();
        ReadyAttachments();
        ReadyRecurrences();
        ReadyImport();
    }

    private async Task HandleSetStartMonthAsync(SetAccountStartMonthCommand cmd)
    {
        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();

        var domainResult = _account!.SetStartMonth(cmd.Year, cmd.Month, cmd.CurrentUser.UserId);

        if (_account.Events.Count > 0)
            await repo.PersistAsync(_account, cmd.CancellationToken);

        Sender.Tell((domainResult, _account));
    }


    private async Task HandleUpdateAccountDetailsAsync(UpdateAccountDetailsCommand cmd)
    {
        using var scope = _serviceProvider.CreateScope();

        var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
        var currencyRepo = scope.ServiceProvider.GetRequiredService<ICommandsCurrencyRepository>();
        var validator = scope.ServiceProvider.GetRequiredService<IAccountValidator>();

        var currency = await currencyRepo.GetByIdAsync(cmd.CurrencyId, cmd.CancellationToken);

        if (currency == null)
        {
            var notFound = DomainResult.Failure(errors: new List<Notification>
            {
                new(nameof(cmd.CurrencyId), "Currency not found.", AccountErrorCode.CurrencyNotFound),
            });

            Sender.Tell((notFound, (Account?)null));
            return;
        }

        var templates = await scope.ServiceProvider.GetRequiredService<ICommandsPaymentMethodRepository>()
            .GetTemplatesAsync(cmd.CancellationToken);

        var domainResult = await _account!.UpdateAccountDetailsAsync(
            cmd.Name,
            cmd.Description,
            currency,
            cmd.CurrentUser.UserId,
            validator,
            cmd.CancellationToken,
            cmd.Country,
            templates);

        if (_account?.Events.Count > 0)
            await repo.PersistAsync(_account, cmd.CancellationToken);

        Sender.Tell((domainResult, _account));
    }

    /// <summary>Attempts at creating a budget when other budgets of the same billing owner are created concurrently.</summary>
    private const int CreateAttempts = 5;

    private async Task HandleCreateAsync(CreateAccountCommand cmd)
    {
        // Each attempt recounts the owner's budgets in a fresh unit of work; a concurrency conflict on the owner's quota
        // row (another budget saved first) means "count again", not "limit reached".
        DomainResult domainResult = DomainResult.Empty;
        Account? account = null;

        using var gate = await BillingOwnerGate.EnterAsync(cmd.CurrentUser.UserId, cmd.CancellationToken);
        for (var attempt = 1; attempt <= CreateAttempts; attempt++)
        {
            using var scope = _serviceProvider.CreateScope();

            var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            var currencyRepo = scope.ServiceProvider.GetRequiredService<ICommandsCurrencyRepository>();
            var validator = scope.ServiceProvider.GetRequiredService<IAccountValidator>();

            var currency = await currencyRepo.GetByIdAsync(cmd.CurrencyId, cmd.CancellationToken);

            if (currency == null)
            {
                var notFound = DomainResult.Failure(errors: new List<Notification>
                {
                    new(nameof(cmd.CurrencyId), "Currency not found.", AccountErrorCode.CurrencyNotFound),
                });

                Sender.Tell((notFound, (Account?)null));
                return;
            }

            // budgets.max of the creator, who becomes the billing owner.
            var quota = scope.ServiceProvider.GetRequiredService<IBudgetQuota>();
            var budgetLimit = await LimitAsync(scope.ServiceProvider, cmd.CurrentUser.UserId,
                EntitlementCatalog.Limits.BudgetsMax, cmd.CancellationToken);
            var ownedBudgets = await quota.CountAndLockAsync(cmd.CurrentUser.UserId, cmd.CancellationToken);

            (domainResult, account) = await Account.NewAsync(
                _id,
                cmd.Name,
                cmd.Description,
                currency,
                cmd.CurrentUser.UserId,
                validator,
                cmd.CancellationToken,
                budgetLimit,
                ownedBudgets,
                cmd.Country);

            if (account is null || account.Events.Count == 0)
            {
                break;
            }

            try
            {
                await repo.PersistAsync(account, cmd.CancellationToken);
                break;
            }
            catch (Exception ex) when (quota.IsConcurrencyConflict(ex))
            {
                account = null;
                domainResult = DomainResult.Failure(errors:
                [
                    new Notification(EntitlementCatalog.Limits.BudgetsMax,
                        "Too many budgets were created at the same time. Try again.",
                        AccountErrorCode.PlanLimitReached),
                ]);
                await Task.Delay(TimeSpan.FromMilliseconds(20 * attempt), cmd.CancellationToken);
            }
        }

        if (account is null && domainResult.IsFailure && !domainResult.Errors.Any(e => e.Error == AccountErrorCode.CurrencyNotFound))
        {
            // Nothing was created: let the next command for this id start from scratch.
            Sender.Tell((domainResult, (Account?)null));
            Context.Stop(Self);
            return;
        }

        _account = account;
        Sender.Tell((domainResult, account));

        if (account != null)
        {
            Become(Ready);
            Stash!.UnstashAll();
        }
    }

    private const string DefaultCardName = "Credit Card";
    private const int DefaultCardClosingDay = 30;
    private const int DefaultCardDueDay = 10;

    /// <summary>Attaches the templates one by one and stops at the first failure.</summary>
    private static DomainResult AttachEach<T>(DomainResult previous, IEnumerable<T> templates, Func<T, DomainResult> attach)
    {
        var result = previous;
        foreach (var template in templates.TakeWhile(_ => result.IsSuccess))
        {
            result = attach(template);
        }

        return result;
    }

    private async Task HandleSeedDefaultsAsync(SeedAccountDefaultsCommand cmd)
    {
        using var scope = _serviceProvider.CreateScope();

        var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
        var categoryRepo = scope.ServiceProvider.GetRequiredService<ICommandsCategoryRepository>();
        var paymentMethodRepo = scope.ServiceProvider.GetRequiredService<ICommandsPaymentMethodRepository>();
        var subCategoryRepo = scope.ServiceProvider.GetRequiredService<ICommandsSubCategoryRepository>();

        var categories = (await categoryRepo.GetTemplatesAsync(cmd.CancellationToken))
            .OrderBy(x => DefaultClassificationOrder.OfCategory(x.Id.Value)).ToList();
        var paymentMethods = (await paymentMethodRepo.GetTemplatesAsync(cmd.CancellationToken))
            .Where(x => !x.IsDeleted && x.Kind.IsAvailableFor(_account!.Country)).ToList();
        var subCategories = (await subCategoryRepo.GetTemplatesAsync(cmd.CancellationToken))
            .OrderBy(x => DefaultClassificationOrder.OfSubCategory(x.Id.Value)).ToList();

        // Categories and payment methods must be attached before subcategories: Account.AddTemplateSubCategory
        // validates that both the subcategory's category and its default payment method already belong to the account.
        var result = AttachEach(DomainResult.Success(), categories, x => _account!.AddTemplateCategory(x, cmd.CurrentUser.UserId));
        result = AttachEach(result, paymentMethods, x => _account!.AddTemplatePaymentMethod(x, cmd.CurrentUser.UserId));
        result = AttachEach(result, subCategories, x => _account!.AddTemplateSubCategory(x, cmd.CurrentUser.UserId));

        // Every account starts with a card of its own, to be adjusted by the user.
        if (result.IsSuccess)
        {
            result = _account!.CreateCustomPaymentMethod(DefaultCardName, Description.Empty, PaymentMethodKind.Credit,
                new CreditCardDetails(DefaultCardClosingDay, DefaultCardDueDay, null, null, null), null, cmd.CurrentUser.UserId);
        }

        if (result.IsSuccess && _account?.Events.Count > 0)
            await repo.PersistAsync(_account, cmd.CancellationToken);

        Sender.Tell((result, _account));
    }

    private async Task HandleInviteMemberByEmailAsync(InviteMemberByEmailCommand cmd)
    {
        using var limitScope = _serviceProvider.CreateScope();
        var memberLimit = await LimitAsync(limitScope.ServiceProvider, _account!.BillingOwnerUserId,
            EntitlementCatalog.Limits.MembersMax, cmd.CancellationToken);
        var result = _account.InviteMemberByEmail(cmd.Email, cmd.Permission, cmd.CurrentUser.UserId, memberLimit, cmd.Notice,
            cmd.Notice?.InviterEmail, UtcNow());

        if (result.IsSuccess && _account.Events.Count > 0)
        {
            using var scope = _serviceProvider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, _account));
    }

    private async Task HandleInviteMemberByUserAsync(InviteMemberByUserCommand cmd)
    {
        using var limitScope = _serviceProvider.CreateScope();
        var memberLimit = await LimitAsync(limitScope.ServiceProvider, _account!.BillingOwnerUserId,
            EntitlementCatalog.Limits.MembersMax, cmd.CancellationToken);
        var result = _account.InviteMemberByUser(cmd.InvitedUserId, cmd.Permission, cmd.CurrentUser.UserId, memberLimit, cmd.Notice,
            UtcNow());

        if (result.IsSuccess && _account.Events.Count > 0)
        {
            using var scope = _serviceProvider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, _account));
    }

    private async Task HandleAnswerInviteAsync(AnswerInviteCommand cmd)
    {
        var result = cmd.Accept
            ? _account!.RespondInvite(cmd.InviteId, cmd.CurrentUser.UserId, cmd.UserEmail, UtcNow())
            : _account!.RejectInvite(cmd.InviteId, cmd.CurrentUser.UserId, cmd.UserEmail);

        if (result.IsSuccess && _account.Events.Count > 0)
        {
            using var scope = _serviceProvider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, _account));
    }

    private async Task HandleCreateCustomCategoryAsync(CreateCustomCategoryCommand cmd)
    {
        using var limitScope = _serviceProvider.CreateScope();
        var categoryLimit = await LimitAsync(limitScope.ServiceProvider, _account!.BillingOwnerUserId,
            EntitlementCatalog.Limits.CustomCategoriesMax, cmd.CancellationToken);
        var result = _account.CreateCustomCategory(cmd.Name, cmd.Description, cmd.Type, cmd.CurrentUser.UserId, categoryLimit,
            cmd.Avatar, cmd.Color, cmd.CategoryId);

        if (result.IsSuccess && _account.Events.Count > 0)
        {
            using var scope = _serviceProvider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, _account));
    }

    private async Task HandleCreateCustomPaymentMethodAsync(CreateCustomPaymentMethodCommand cmd)
    {
        var result = _account!.CreateCustomPaymentMethod(cmd.Name, cmd.Description, cmd.Kind, cmd.Card, cmd.Color,
            cmd.CurrentUser.UserId, cmd.PaymentMethodId);

        if (result.IsSuccess && _account.Events.Count > 0)
        {
            using var scope = _serviceProvider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, _account));
    }

    private async Task HandleCreateCustomSubCategoryAsync(CreateCustomSubCategoryCommand cmd)
    {
        // Resolve the Category/PaymentMethod instances already hanging off _account (same
        // reasoning as HandleAddFinancialMovementAsync) instead of fetching separate copies -
        // Account.CreateCustomSubCategory needs the real domain objects, not just their ids.
        var accountCategory = _account!.Categories.FirstOrDefault(x => x.CategoryId == cmd.CategoryId);

        if (accountCategory == null)
        {
            var notFound = DomainResult.Failure(errors: new List<Notification>
            {
                new(nameof(cmd.CategoryId), "Category not found.", AccountErrorCode.SubCategoryCategoryNotFound),
            });

            Sender.Tell((notFound, _account));
            return;
        }

        PaymentMethod? defaultPaymentMethod = null;

        if (cmd.DefaultPaymentMethodId.HasValue)
        {
            var accountPaymentMethod = _account.PaymentMethods.FirstOrDefault(x => x.PaymentMethodId == cmd.DefaultPaymentMethodId.Value);

            if (accountPaymentMethod == null)
            {
                var notFound = DomainResult.Failure(errors: new List<Notification>
                {
                    new(nameof(cmd.DefaultPaymentMethodId), "Default payment method not found.", AccountErrorCode.SubCategoryDefaultPaymentMethodNotFound),
                });

                Sender.Tell((notFound, _account));
                return;
            }

            defaultPaymentMethod = accountPaymentMethod.PaymentMethod;
        }

        var result = _account.CreateCustomSubCategory(cmd.Name, cmd.Description, accountCategory.Category, defaultPaymentMethod, cmd.CurrentUser.UserId, cmd.SubCategoryId);

        if (result.IsSuccess && _account.Events.Count > 0)
        {
            using var scope = _serviceProvider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            await repo.PersistAsync(_account, cmd.CancellationToken);
        }

        Sender.Tell((result, _account));
    }

    private sealed record PreLoadAccount(AccountId Id);
}
