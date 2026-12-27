using System.Net;
using System.Net.Http.Json;
using Andor.Accounts.Contracts.Categories;
using Andor.Accounts.Contracts.Categories.Response;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Contracts.SubCategories;
using Andor.Accounts.Contracts.SubCategories.Responses;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.Members;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Infrastructure.Context;
using Andor.ComponentTests.Common;
using Andor.Foundation.Domain.ValuesObjects;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>Categories / subcategories / payment methods: edit, delete, (de)activate (spec "Categorias e Pagamentos").</summary>
public sealed class ClassificationEndpointsTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    // ------------------------------------------------------------ periods

    [Fact]
    public async Task Period_RefusesNewMovementsOutsideIt_AndKeepsTheOnesRecorded()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Casa");
        var rent = await CreateSubCategoryAsync(owner, accountId, category.Id, "Aluguel", null);
        var pm = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        (await AddMovementAsync(owner, accountId, rent.Id, pm.Id, 30)).EnsureSuccessStatusCode();
        var lastYear = DateTime.UtcNow.Year - 1;

        Task<HttpResponseMessage> SetAsync(string path, string? from, string? to) => owner.PutAsJsonAsync($"v1/account/{accountId}/{path}/period",
            new SetClassificationPeriodInput(from, to), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        var ended = await ReadAsync<SubCategoryOutput>(await SetAsync($"sub-category/{rent.Id}", $"{lastYear}-01", $"{lastYear}-12"));

        (ended.ValidFrom, ended.ValidTo).Should().Be(($"{lastYear}-01", $"{lastYear}-12"));
        (await ErrorAsync(await AddMovementAsync(owner, accountId, rent.Id, pm.Id, 30))).Code.Should().Be(16_202);
        (await ListAsync<SubCategoryOutput>(owner, $"v1/account/{accountId}/sub-category")).Should().Contain(x => x.Id == rent.Id && x.ValidTo != null);

        // the same through the category and through the payment method
        (await SetAsync($"sub-category/{rent.Id}", null, null)).EnsureSuccessStatusCode();
        (await ReadAsync<CategoryOutput>(await SetAsync($"category/{category.Id}", null, $"{lastYear}-12"))).ValidTo.Should().Be($"{lastYear}-12");
        (await ErrorAsync(await AddMovementAsync(owner, accountId, rent.Id, pm.Id, 30))).Code.Should().Be(16_202);
        (await SetAsync($"category/{category.Id}", null, null)).EnsureSuccessStatusCode();

        (await ReadAsync<PaymentMethodOutput>(await SetAsync($"payment-method/{pm.Id}", $"{lastYear + 2}-01", null))).ValidFrom.Should().Be($"{lastYear + 2}-01");
        (await ErrorAsync(await AddMovementAsync(owner, accountId, rent.Id, pm.Id, 30))).Code.Should().Be(16_202);
        (await SetAsync($"payment-method/{pm.Id}", null, null)).EnsureSuccessStatusCode();
        (await AddMovementAsync(owner, accountId, rent.Id, pm.Id, 30)).EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData("2026-05", "2026-04")]
    [InlineData("05/2026", null)]
    public async Task Period_ThatEndsBeforeItStarts_OrIsNotAMonth_IsRejected(string from, string? to)
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Casa");

        var response = await owner.PutAsJsonAsync($"v1/account/{accountId}/category/{category.Id}/period",
            new SetClassificationPeriodInput(from, to), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        (await ErrorAsync(response)).Code.Should().Be(16_201);
    }

    // ------------------------------------------------------------ categories

    [Fact]
    public async Task Category_CreateWithIcon_ThenUpdate_ThenDelete()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();

        var created = await CreateCategoryAsync(owner, accountId, "Lazer", avatar: "Movie", color: "#BA68C8");
        created.Avatar.Should().Be("Movie");
        created.Id.Should().NotBeNullOrEmpty();
        _ = await CreateSubCategoryAsync(owner, accountId, created.Id, "Cinema");

        var listed = (await ListAsync<CategoryOutput>(owner, $"v1/account/{accountId}/category?per_page=100")).Single(c => c.Id == created.Id);
        listed.SubCategoryCount.Should().Be(1);

        var updated = await ReadAsync<CategoryOutput>(await owner.PutAsJsonAsync($"v1/account/{accountId}/category/{created.Id}",
            new UpdateCategoryInput { Name = "Diversão", Avatar = "Movie", Color = "#4FC3F7" }, ComponentTestJson.Options, TestContext.Current.CancellationToken));
        updated.Name.Should().Be("Diversão");
        updated.Color.Should().Be("#4FC3F7");

        (await owner.DeleteAsync($"v1/account/{accountId}/category/{created.Id}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ListAsync<CategoryOutput>(owner, $"v1/account/{accountId}/category")).Should().NotContain(c => c.Id == created.Id);
        (await ListAsync<SubCategoryOutput>(owner, $"v1/account/{accountId}/sub-category")).Should().BeEmpty();
    }

    [Fact]
    public async Task Category_WithMovements_IsNotDeleted_AndTheCountComesBack()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Mercado");
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Feira");
        var pm = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        (await AddMovementAsync(owner, accountId, sub.Id, pm.Id, 30)).EnsureSuccessStatusCode();

        var response = await owner.DeleteAsync($"v1/account/{accountId}/category/{category.Id}", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorAsync(response)).Should().Be((16_034, "1"));
    }

    [Theory]
    [InlineData("category")]
    [InlineData("sub-category")]
    [InlineData("payment-method")]
    public async Task Delete_WithMovementsInTheTrash_WarnsFirst_ThenTheyAreGoneForGood(string what)
    {
        var ct = TestContext.Current.CancellationToken;
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Mercado");
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Feira");
        var other = await CreateSubCategoryAsync(owner, accountId, (await CreateCategoryAsync(owner, accountId, "Casa")).Id, "Luz");
        var pm = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        var cash = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Boleto", Kind = 7 });
        var linked = await ReadAsync<FinancialMovementOutput>(await AddMovementAsync(owner, accountId, sub.Id, pm.Id, 30));
        var unrelated = await ReadAsync<FinancialMovementOutput>(await AddMovementAsync(owner, accountId, other.Id, cash.Id, 40));
        var movements = $"v1/account/{accountId}/financial-movement";
        (await owner.DeleteAsync($"{movements}/{linked.Id}", ct)).EnsureSuccessStatusCode();
        (await owner.DeleteAsync($"{movements}/{unrelated.Id}", ct)).EnsureSuccessStatusCode();
        var url = $"v1/account/{accountId}/{what}/" + what switch { "category" => category.Id, "sub-category" => sub.Id, _ => pm.Id };

        (await ErrorAsync(await owner.DeleteAsync(url, ct))).Should().Be((16_215, "1"));

        (await owner.DeleteAsync($"{url}?discardTrashed=true", ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ListAsync<CategoryOutput>(owner, $"v1/account/{accountId}/category")).Any(x => x.Id == category.Id).Should().Be(what != "category");
        (await ListAsync<SubCategoryOutput>(owner, $"v1/account/{accountId}/sub-category")).Any(x => x.Id == sub.Id).Should().Be(what == "payment-method");
        (await ListAsync<PaymentMethodOutput>(owner, $"v1/account/{accountId}/payment-method")).Any(x => x.Id == pm.Id).Should().Be(what != "payment-method");
        (await owner.PostAsync($"{movements}/{linked.Id}/restore", null, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var today = DateTime.UtcNow;
        (await ListAsync<FinancialMovementOutput>(owner, $"{movements}?year={today.Year}&month={today.Month}&audit=deleted"))
            .Should().ContainSingle(x => x.Id == unrelated.Id);

        var job = new Andor.Accounts.Infrastructure.FinancialMovementPurgeJob(_factory.Services.GetRequiredService<IServiceScopeFactory>(),
            _factory.Services.GetRequiredService<Andor.Accounts.Application.Movements.IAttachmentStorage>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Andor.Accounts.Infrastructure.FinancialMovementPurgeJob>.Instance);
        (await job.PurgeAsync(DateTime.UtcNow, ct)).Should().Be(1);
        (await owner.PostAsync($"{movements}/{unrelated.Id}/restore", null, ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Category_RepeatedName_IsRejected()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        _ = await CreateCategoryAsync(owner, accountId, "Lazer");

        var again = await owner.PostAsJsonAsync($"v1/account/{accountId}/category",
            new CreateCategoryInput { Name = "lazer", TypeId = MovementType.MoneySpending.Key }, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        (await ErrorAsync(again)).Code.Should().Be(16_031);
    }

    [Fact]
    public async Task Viewer_CannotEditOrDelete_EditorCreatesAndEditsButDoesNotDelete()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Lazer");
        var (viewer, _) = await Api.AddMemberAsync(owner, accountId, PermissionType.Viewer);
        var (editor, _) = await Api.AddMemberAsync(owner, accountId, PermissionType.Editor);
        var body = new UpdateCategoryInput { Name = "Outro nome" };

        (await viewer.PutAsJsonAsync($"v1/account/{accountId}/category/{category.Id}", body, ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.DeleteAsync($"v1/account/{accountId}/category/{category.Id}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        // Default role matrix: editors create and edit categories, only owners delete (configurable in the Admin Portal).
        (await editor.PutAsJsonAsync($"v1/account/{accountId}/category/{category.Id}", body, ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await editor.DeleteAsync($"v1/account/{accountId}/category/{category.Id}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await editor.PostAsJsonAsync($"v1/account/{accountId}/category",
            new CreateCategoryInput { Name = "Do editor", TypeId = MovementType.MoneySpending.Key }, ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OtherAccount_CannotTouchTheCategory()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Lazer");
        var (_, outsider, _) = await Api.CreateBudgetAsync();

        (await outsider.PutAsJsonAsync($"v1/account/{accountId}/category/{category.Id}", new UpdateCategoryInput { Name = "X x x" },
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
        (await outsider.DeleteAsync($"v1/account/{accountId}/category/{category.Id}", TestContext.Current.CancellationToken)).StatusCode
            .Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task TemplateOverride_DoesNotLeakToOtherAccounts()
    {
        var templateId = await SeedTemplateCategoryAsync("feeding");
        var (a, ownerA, _) = await Api.CreateBudgetAsync();
        var (b, ownerB, _) = await Api.CreateBudgetAsync();
        (await ownerA.PostAsync($"v1/account/{a}/seed", null, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await ownerB.PostAsync($"v1/account/{b}/seed", null, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var renamed = await ReadAsync<CategoryOutput>(await ownerA.PutAsJsonAsync($"v1/account/{a}/category/{templateId}",
            new UpdateCategoryInput { Name = "Mercado", Avatar = "ShoppingCart" }, ComponentTestJson.Options, TestContext.Current.CancellationToken));
        var deleted = await ownerA.DeleteAsync($"v1/account/{a}/category/{templateId}", TestContext.Current.CancellationToken);

        renamed.Name.Should().Be("Mercado");
        renamed.IsTemplate.Should().BeTrue();
        (await ErrorAsync(deleted)).Code.Should().Be(16_033);
        (await ListAsync<CategoryOutput>(ownerB, $"v1/account/{b}/category")).Single(c => c.Id == templateId.ToString())
            .Name.Should().Be("feeding");
    }

    // ------------------------------------------------------------ subcategories

    [Fact]
    public async Task SubCategory_MovesWithinTheSameType_AndRejectsAnotherType()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var leisure = await CreateCategoryAsync(owner, accountId, "Lazer");
        var home = await CreateCategoryAsync(owner, accountId, "Casa");
        var salary = await CreateCategoryAsync(owner, accountId, "Salário", MovementType.MoneyDeposit);
        var sub = await CreateSubCategoryAsync(owner, accountId, leisure.Id, "Streaming");

        var moved = await ReadAsync<SubCategoryOutput>(await owner.PutAsJsonAsync($"v1/account/{accountId}/sub-category/{sub.Id}",
            new UpdateSubCategoryInput { Name = "Streaming", CategoryId = Guid.Parse(home.Id) }, ComponentTestJson.Options, TestContext.Current.CancellationToken));
        var wrongType = await owner.PutAsJsonAsync($"v1/account/{accountId}/sub-category/{sub.Id}",
            new UpdateSubCategoryInput { Name = "Streaming", CategoryId = Guid.Parse(salary.Id) }, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        moved.Category.Id.Should().Be(home.Id);
        (await ErrorAsync(wrongType)).Code.Should().Be(16_038);
        (await owner.DeleteAsync($"v1/account/{accountId}/sub-category/{sub.Id}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    // ------------------------------------------------------------ payment methods

    [Fact]
    public async Task CreditCard_ComesBackWithHolderAndOpenInvoice()
    {
        var (accountId, owner, user) = await Api.CreateBudgetAsync();
        await SeedProfileAsync(user.Id, "Marina", "Oliveira");

        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput
        {
            Name = "Nubank", Kind = 3, ClosingDay = 18, DueDay = 25, Limit = 5000, HolderUserId = user.Id, Color = "#7E57C2",
        });

        card.Kind.Should().Be(3);
        card = (await ListAsync<PaymentMethodOutput>(owner, $"v1/account/{accountId}/payment-method")).Single(x => x.Id == card.Id);
        card.Holder!.Name.Should().Be("Marina Oliveira");
        card.Holder.Initials.Should().Be("MO");
        card.OpenInvoice.Should().NotBeNull();
        card.OpenInvoice!.Used.Should().Be(0);
        card.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task CreditCard_WithoutClosingDay_IsRejected()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();

        var response = await owner.PostAsJsonAsync($"v1/account/{accountId}/payment-method",
            new CreatePaymentMethodInput { Name = "Nubank", Kind = 3, DueDay = 25 }, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        (await ErrorAsync(response)).Code.Should().Be(16_043);
    }

    [Fact]
    public async Task Pix_IsRejectedOutsideBrl()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync("EUR");

        var response = await owner.PostAsJsonAsync($"v1/account/{accountId}/payment-method",
            new CreatePaymentMethodInput { Name = "Pix", Kind = 4 }, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        (await ErrorAsync(response)).Code.Should().Be(16_037);
    }

    [Fact]
    public async Task Deactivated_LeavesThePickers_ButNotTheSettings()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var pm = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito Inter", Kind = 2 });

        var off = await ReadAsync<PaymentMethodOutput>(await owner.PatchAsJsonAsync($"v1/account/{accountId}/payment-method/{pm.Id}/active",
            new SetPaymentMethodActiveInput(false), ComponentTestJson.Options, TestContext.Current.CancellationToken));

        off.IsActive.Should().BeFalse();
        (await ListAsync<PaymentMethodOutput>(owner, $"v1/account/{accountId}/payment-method")).Should().NotContain(x => x.Id == pm.Id);
        (await ListAsync<PaymentMethodOutput>(owner, $"v1/account/{accountId}/payment-method?includeInactive=true"))
            .Should().Contain(x => x.Id == pm.Id && !x.IsActive);
    }

    [Fact]
    public async Task DeactivatedCategory_TakesItsSubCategoriesOutOfThePickers()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Mercado");
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Feira", null);

        var off = await ReadAsync<CategoryOutput>(await owner.PatchAsJsonAsync($"v1/account/{accountId}/category/{category.Id}/active",
            new SetClassificationActiveInput(false), ComponentTestJson.Options, TestContext.Current.CancellationToken));

        off.IsActive.Should().BeFalse();
        (await ListAsync<CategoryOutput>(owner, $"v1/account/{accountId}/category")).Should().NotContain(x => x.Id == category.Id);
        (await ListAsync<SubCategoryOutput>(owner, $"v1/account/{accountId}/sub-category")).Should().NotContain(x => x.Id == sub.Id);
        (await ListAsync<CategoryOutput>(owner, $"v1/account/{accountId}/category?includeInactive=true"))
            .Should().Contain(x => x.Id == category.Id && !x.IsActive);
        (await ListAsync<SubCategoryOutput>(owner, $"v1/account/{accountId}/sub-category?includeInactive=true"))
            .Should().Contain(x => x.Id == sub.Id && x.IsActive && !x.Category.IsActive);
    }

    [Fact]
    public async Task DeactivatedSubCategory_LeavesThePickers_ButNotTheSettings()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Mercado");
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Feira", null);

        var off = await ReadAsync<SubCategoryOutput>(await owner.PatchAsJsonAsync($"v1/account/{accountId}/sub-category/{sub.Id}/active",
            new SetClassificationActiveInput(false), ComponentTestJson.Options, TestContext.Current.CancellationToken));

        off.IsActive.Should().BeFalse();
        (await ListAsync<SubCategoryOutput>(owner, $"v1/account/{accountId}/sub-category")).Should().NotContain(x => x.Id == sub.Id);
        (await ListAsync<SubCategoryOutput>(owner, $"v1/account/{accountId}/sub-category?includeInactive=true"))
            .Should().Contain(x => x.Id == sub.Id && !x.IsActive);
    }

    [Fact]
    public async Task NewAccount_HasAnEditableCreditCard()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        (await owner.PostAsync($"v1/account/{accountId}/seed", null, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var card = (await ListAsync<PaymentMethodOutput>(owner, $"v1/account/{accountId}/payment-method?per_page=100"))
            .Single(x => x.Name == "Credit Card");

        card.Kind.Should().Be(3);
        card.ClosingDay.Should().Be(30);
        card.DueDay.Should().Be(10);
        card.IsTemplate.Should().BeFalse();
    }

    [Fact]
    public async Task UsageCount_AndDeleteRules()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Mercado");
        var used = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        var unused = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Boleto", Kind = 7 });
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Feira", unused.Id);
        (await AddMovementAsync(owner, accountId, sub.Id, used.Id, 10)).EnsureSuccessStatusCode();
        (await AddMovementAsync(owner, accountId, sub.Id, used.Id, 20)).EnsureSuccessStatusCode();

        var listed = await ListAsync<PaymentMethodOutput>(owner, $"v1/account/{accountId}/payment-method");
        listed.Single(x => x.Id == used.Id).UsageCount.Should().Be(2);

        var blocked = await owner.DeleteAsync($"v1/account/{accountId}/payment-method/{used.Id}", TestContext.Current.CancellationToken);
        (await ErrorAsync(blocked)).Should().Be((16_034, "2"));

        (await owner.DeleteAsync($"v1/account/{accountId}/payment-method/{unused.Id}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var feira = (await ListAsync<SubCategoryOutput>(owner, $"v1/account/{accountId}/sub-category")).Single(x => x.Id == sub.Id);
        feira.DefaultPaymentMethod.Should().BeNull();
    }

    [Fact]
    public async Task CreditCardPurchases_CountAsUsedInTheOpenInvoice()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Mercado");
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Feira");
        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput
        {
            Name = "Nubank", Kind = 3, ClosingDay = 31, DueDay = 10, Limit = 1000,
        });
        (await AddMovementAsync(owner, accountId, sub.Id, card.Id, 73.80m)).EnsureSuccessStatusCode();

        var listed = (await ListAsync<PaymentMethodOutput>(owner, $"v1/account/{accountId}/payment-method")).Single(x => x.Id == card.Id);

        listed.OpenInvoice!.Used.Should().Be(73.80m);
    }

    [Fact]
    public async Task Viewer_CannotChangePaymentMethods()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var pm = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        var (viewer, _) = await Api.AddMemberAsync(owner, accountId, PermissionType.Viewer);

        (await viewer.PatchAsJsonAsync($"v1/account/{accountId}/payment-method/{pm.Id}/active", new SetPaymentMethodActiveInput(false),
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.DeleteAsync($"v1/account/{accountId}/payment-method/{pm.Id}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.GetAsync($"v1/account/{accountId}/payment-method", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task<Guid> SeedTemplateCategoryAsync(string name)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
        var (_, category) = Category.New(name, Description.Empty, MovementType.MoneySpending, null);
        _ = context.Set<Category>().Add(category!);
        _ = await context.SaveChangesAsync();
        return category!.Id.Value;
    }

    private async Task SeedProfileAsync(Guid userId, string first, string last)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IMemberProfileRepository>().UpsertAsync(userId, first, last, CancellationToken.None);
    }
}
