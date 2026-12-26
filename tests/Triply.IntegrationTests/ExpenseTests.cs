using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>As despesas e o orçamento: gravam-se um a um, com as regras de acesso da viagem.</summary>
public sealed class ExpenseTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new();
    private HttpClient _ana = default!;
    private Guid _trip;

    public async Task InitializeAsync()
    {
        _ana = await _factory.SignedInAsync("ana@example.com", "Ana", "ana");
        _trip = (await (await _ana.PostAsJsonAsync("api/trips", new SaveTripRequest("Praga", May(3), May(7)))).Content.ReadFromJsonAsync<TripDto>())!.Id;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static DateOnly May(int day) => new(2027, 5, day);
    private string Url => $"api/trips/{_trip}/expenses";

    private static SaveExpenseRequest Dinner(decimal amount = 20, string currency = "EUR", decimal? rate = null, string? paidBy = null) =>
        new(ExpenseCategory.Food, " Jantar ", amount, currency, rate, May(4), paidBy);

    private async Task<TripExpensesDto> LoadAsync(HttpClient? client = null) => (await (client ?? _ana).GetFromJsonAsync<TripExpensesDto>(Url))!;

    private async Task<TripExpensesDto> AddAsync(SaveExpenseRequest request, HttpClient? client = null)
    {
        var response = await (client ?? _ana).PostAsJsonAsync(Url, request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TripExpensesDto>())!;
    }

    private async Task<HttpClient> MemberAsync(string name, bool canEdit)
    {
        var client = await _factory.SignedInAsync($"{name}@example.com", name, name);
        (await _ana.PostAsJsonAsync($"api/trips/{_trip}/sharing/members", new AddTripMemberRequest(name, canEdit))).EnsureSuccessStatusCode();
        return client;
    }

    private async Task<VacationSummaryDto> CardAsync() => Assert.Single((await _ana.GetFromJsonAsync<List<VacationSummaryDto>>("api/trips"))!);

    [Fact]
    public async Task Add_change_and_delete()
    {
        var added = (await AddAsync(Dinner(20.5m, paidBy: "ana"))).Expenses.Single();
        Assert.Equal(("Jantar", 20.5m, "EUR", 20.5m, May(4), "ana"), (added.Description, added.Amount, added.Currency, added.Converted, added.Date, added.PaidBy?.Username));

        (await _ana.PutAsJsonAsync($"{Url}/{added.Id}", new SaveExpenseRequest(ExpenseCategory.Flights, null, 30, "EUR"))).EnsureSuccessStatusCode();
        var changed = (await LoadAsync()).Expenses.Single();
        Assert.Equal((added.Id, ExpenseCategory.Flights, null, 30m, null, null), (changed.Id, changed.Category, changed.Description, changed.Amount, changed.Date, changed.PaidBy));

        (await _ana.DeleteAsync($"{Url}/{added.Id}")).EnsureSuccessStatusCode();
        Assert.Empty((await LoadAsync()).Expenses);
        Assert.Equal(HttpStatusCode.NotFound, (await _ana.DeleteAsync($"{Url}/{added.Id}")).StatusCode);
    }

    [Fact]
    public async Task Another_currency_keeps_the_original_and_counts_with_the_rate()
    {
        await AddAsync(Dinner(1000, "CZK", 0.04m));
        var all = await AddAsync(Dinner(500, "CZK"));
        Assert.Equal([40m, null], all.Expenses.OrderByDescending(e => e.Amount).Select(e => e.Converted));
        Assert.Equal(40m, (await CardAsync()).Spent); // sem taxa não conta

        // Com outra moeda na viagem, os originais ficam e as taxas antigas deixam de servir
        await AddAsync(Dinner(10));
        (await _ana.PutAsJsonAsync($"api/trips/{_trip}", new SaveTripRequest("Praga", May(3), May(7), Currency: "CZK"))).EnsureSuccessStatusCode();
        var after = (await LoadAsync()).Expenses;
        Assert.Equal([(1000m, "CZK", 1000m), (500m, "CZK", 500m), (10m, "EUR", null)],
            after.OrderByDescending(e => e.Amount).Select(e => (e.Amount, e.Currency, e.Converted)));
        Assert.All(after, e => Assert.Null(e.Rate));
        Assert.Equal(1500m, (await CardAsync()).Spent);
    }

    [Fact]
    public async Task Two_people_add_at_the_same_time_and_the_plan_stays_open()
    {
        var rui = await MemberAsync("rui", canEdit: true);
        var plan = (await _ana.GetFromJsonAsync<VacationPlanDto>($"api/trips/{_trip}/plan"))!;

        await Task.WhenAll(Enumerable.Range(1, 10).Select(i => AddAsync(Dinner(i, paidBy: i % 2 == 0 ? "ana" : "rui"), i % 2 == 0 ? _ana : rui)));

        var money = await LoadAsync();
        Assert.Equal(55m, money.Expenses.Sum(e => e.Amount));
        Assert.Equal(["ana", "rui"], money.People.Select(p => p.Username));
        plan.Tasks.Add(new() { Text = "Malas" });
        (await _ana.PutAsJsonAsync($"api/trips/{_trip}/plan", plan)).EnsureSuccessStatusCode(); // sem conflito de versão
    }

    [Fact]
    public async Task Only_the_owner_and_editors_change_expenses()
    {
        var id = (await AddAsync(Dinner(paidBy: "ana"))).Expenses.Single().Id;
        (await _ana.PutAsJsonAsync($"api/trips/{_trip}/budget/Food", new SaveBudgetRequest(90, "segredo"))).EnsureSuccessStatusCode();
        var viewer = await MemberAsync("vera", canEdit: false);
        var stranger = await _factory.SignedInAsync("eva@example.com", "Eva", "eva");

        async Task CheckAsync(HttpClient client, HttpStatusCode expected)
        {
            Assert.Equal(expected, (await client.PostAsJsonAsync(Url, Dinner())).StatusCode);
            Assert.Equal(expected, (await client.PutAsJsonAsync($"{Url}/{id}", Dinner())).StatusCode);
            Assert.Equal(expected, (await client.DeleteAsync($"{Url}/{id}")).StatusCode);
            Assert.Equal(expected, (await client.PutAsJsonAsync($"api/trips/{_trip}/budget/Food", new SaveBudgetRequest(1))).StatusCode);
        }

        Assert.Equal("Jantar", (await LoadAsync(viewer)).Expenses.Single().Description);
        await CheckAsync(viewer, HttpStatusCode.Forbidden);

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(Url)).StatusCode);
        await CheckAsync(stranger, HttpStatusCode.NotFound);

        // Numa viagem pública veem-se os totais, mas não o que se comprou, quando nem quem pagou
        (await _ana.PutAsJsonAsync($"api/trips/{_trip}/sharing", new SetTripVisibilityRequest(true))).EnsureSuccessStatusCode();
        var seen = await LoadAsync(stranger);
        Assert.Equal((20m, null, null, null), (seen.Expenses.Single().Converted, seen.Expenses.Single().Description, seen.Expenses.Single().Date, seen.Expenses.Single().PaidBy));
        Assert.Null(seen.Budget.Single().Notes);
        Assert.Empty(seen.People);
        await CheckAsync(stranger, HttpStatusCode.Forbidden);

        // O id de uma despesa de outra viagem não serve
        var other = (await (await stranger.PostAsJsonAsync("api/trips", new SaveTripRequest("Oslo", May(3), May(7)))).Content.ReadFromJsonAsync<TripDto>())!.Id;
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync($"api/trips/{other}/expenses/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutAsJsonAsync($"api/trips/{other}/expenses/{id}", Dinner())).StatusCode);
    }

    [Fact]
    public async Task The_payer_is_someone_from_the_trip_and_the_expense_outlives_them()
    {
        await _factory.SignedInAsync("eva@example.com", "Eva", "eva");
        Assert.Equal(HttpStatusCode.BadRequest, (await _ana.PostAsJsonAsync(Url, Dinner(paidBy: "eva"))).StatusCode);

        var rui = await MemberAsync("rui", canEdit: true);
        var id = (await AddAsync(Dinner(paidBy: "rui"), rui)).Expenses.Single().Id;

        // Saiu da viagem: a despesa continua a ser dele e ainda se pode corrigir
        (await _ana.DeleteAsync($"api/trips/{_trip}/sharing/members/rui")).EnsureSuccessStatusCode();
        (await _ana.PutAsJsonAsync($"{Url}/{id}", Dinner(25, paidBy: "rui"))).EnsureSuccessStatusCode();
        Assert.Equal("rui", (await LoadAsync()).Expenses.Single().PaidBy?.Username);
        Assert.Equal(HttpStatusCode.BadRequest, (await _ana.PostAsJsonAsync(Url, Dinner(paidBy: "rui"))).StatusCode);
        var export = System.Text.Json.JsonDocument.Parse(await rui.GetStringAsync("api/me/export")).RootElement;
        Assert.Equal(1, export.GetProperty("expensesInOtherTrips").GetArrayLength());

        // Apagou a conta: fica a despesa, sem o nome dele
        (await rui.DeleteAsync("api/me")).EnsureSuccessStatusCode();
        var left = (await LoadAsync()).Expenses.Single();
        Assert.Equal((25m, "Conta apagada"), (left.Amount, left.PaidBy?.Name));

        (await _ana.DeleteAsync($"api/trips/{_trip}")).EnsureSuccessStatusCode();
        Assert.Equal(0, await _factory.WithDbAsync(db => db.TripExpenses.CountAsync()));
    }

    [Fact]
    public async Task One_budget_per_category()
    {
        async Task<TripExpensesDto> SetAsync(decimal? amount, string? notes = null) =>
            (await (await _ana.PutAsJsonAsync($"api/trips/{_trip}/budget/Food", new SaveBudgetRequest(amount, notes))).Content.ReadFromJsonAsync<TripExpensesDto>())!;

        await SetAsync(100, "Jantares");
        Assert.Equal(new BudgetDto(ExpenseCategory.Food, 150, "Jantares"), (await SetAsync(150, "Jantares")).Budget.Single());
        Assert.Equal((150m, 0m), ((await CardAsync()).Planned, (await CardAsync()).Spent));
        Assert.Contains("Jantares", await _ana.GetStringAsync("api/me/export"));
        Assert.Empty((await SetAsync(null)).Budget);
    }

    [Theory]
    [InlineData("""{"category":"Food","amount":0,"currency":"EUR"}""")]
    [InlineData("""{"category":"Food","amount":-5,"currency":"EUR"}""")]
    [InlineData("""{"category":"Food","amount":5,"currency":"XXX"}""")]
    [InlineData("""{"category":"Food","amount":5}""")]
    [InlineData("""{"category":"Food","amount":5,"currency":"USD","rate":0}""")]
    [InlineData("""{"category":77,"amount":5,"currency":"EUR"}""")]
    public async Task Invalid_expenses_are_rejected(string body)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _ana.PostAsync(Url, new StringContent(body, Encoding.UTF8, "application/json"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _ana.PutAsJsonAsync($"api/trips/{_trip}/budget/Food", new SaveBudgetRequest(-1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _ana.PutAsJsonAsync($"api/trips/{_trip}/budget/77", new SaveBudgetRequest(1))).StatusCode);
    }

    [Fact]
    public async Task Old_expenses_move_out_of_the_plan_and_can_go_back()
    {
        var other = (await (await _ana.PostAsJsonAsync("api/trips", new SaveTripRequest("Oslo", May(3), May(7)))).Content.ReadFromJsonAsync<TripDto>())!.Id;
        await MigrateAsync("Alojamento");
        await InsertPlanAsync(_trip, """
            {"tasks":[{"text":"Malas","done":true}],
             "bookings":[{"type":"Flight","name":"TP1","cost":120},{"type":"Other","name":"Sem custo","cost":null}],
             "expenses":[{"category":"Food","description":"Jantares","planned":200,"actual":150.5},
                         {"category":"Food","description":" Almoços ","planned":100,"actual":null},
                         {"category":"Transport","description":null,"planned":null,"actual":40},
                         {"category":"Shopping","description":"Nada","planned":0,"actual":0}]}
            """);
        await InsertPlanAsync(other, """{"bookings":[{"type":"Activity","name":"Museu","cost":10}],"expenses":null}""");

        async Task CheckAsync()
        {
            var money = await LoadAsync();
            Assert.Empty(money.Balances);
            Assert.Equal([("Jantares", 150.5m, "EUR"), (null, 40m, "EUR")], money.Expenses.Select(e => (e.Description, e.Amount, e.Currency)));
            Assert.All(money.Expenses, e => Assert.Null(e.PaidBy)); // os planos antigos não diziam quem pagou
            Assert.Equal((300m, "Jantares 200; Almoços 100"), money.Budget.Where(b => b.Category == ExpenseCategory.Food).Select(b => (b.Amount, b.Notes)).Single());
            Assert.Equal(120m, money.Budget.Single(b => b.Category == ExpenseCategory.Flights).Amount);
            Assert.Equal(2, money.Budget.Count);

            var plan = (await _ana.GetFromJsonAsync<VacationPlanDto>($"api/trips/{_trip}/plan"))!;
            Assert.Equal(("Malas", 2), (plan.Tasks.Single().Text, plan.Bookings.Count));

            // O que se via antes no cartão: 300 previstos + 120 do voo, 190,50 gastos + 120
            var cards = (await _ana.GetFromJsonAsync<List<VacationSummaryDto>>("api/trips"))!;
            Assert.Equal((420m, 310.5m), cards.Where(c => c.Id == _trip).Select(c => (c.Planned, c.Spent)).Single());
            Assert.Equal((0m, 10m), cards.Where(c => c.Id == other).Select(c => (c.Planned, c.Spent)).Single());
        }

        await MigrateAsync(null);
        await CheckAsync();

        await MigrateAsync("Alojamento");
        await MigrateAsync(null);
        await CheckAsync(); // ida e volta sem perder nem repetir nada
    }

    private Task<int> InsertPlanAsync(Guid trip, string content) => _factory.WithDbAsync(db => db.Database.ExecuteSqlAsync($"""
        INSERT INTO "VacationPlans" ("TripId", "UserId", "Content", "UpdatedAtUtc")
        SELECT "Id", "UserId", {content}::jsonb, now() FROM "Trips" WHERE "Id" = {trip}
        """));

    private Task<bool> MigrateAsync(string? target) => _factory.WithDbAsync(async db =>
    {
        await db.GetService<IMigrator>().MigrateAsync(target);
        return true;
    });
}
