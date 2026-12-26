using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>Dividir despesas e reservas, quem deve a quem e os pagamentos entre pessoas.</summary>
public sealed class GroupAccountTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new();
    private HttpClient _ana = default!;
    private HttpClient _rui = default!;
    private Guid _trip;

    public async Task InitializeAsync()
    {
        _ana = await _factory.SignedInAsync("ana@example.com", "Ana", "ana");
        _trip = (await (await _ana.PostAsJsonAsync("api/trips", new SaveTripRequest("Roma", May(3), May(7)))).Content.ReadFromJsonAsync<TripDto>())!.Id;
        _rui = await MemberAsync("rui", canEdit: true);
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static DateOnly May(int day) => new(2027, 5, day);

    private async Task<HttpClient> MemberAsync(string name, bool canEdit)
    {
        var client = await _factory.SignedInAsync($"{name}@example.com", name, name);
        (await _ana.PostAsJsonAsync($"api/trips/{_trip}/sharing/members", new AddTripMemberRequest(name, canEdit))).EnsureSuccessStatusCode();
        return client;
    }

    private async Task<TripExpensesDto> LoadAsync(HttpClient? client = null) => (await (client ?? _ana).GetFromJsonAsync<TripExpensesDto>($"api/trips/{_trip}/expenses"))!;
    private async Task<VacationPlanDto> PlanAsync(HttpClient? client = null) => (await (client ?? _ana).GetFromJsonAsync<VacationPlanDto>($"api/trips/{_trip}/plan"))!;
    private Task<HttpResponseMessage> SavePlanAsync(VacationPlanDto plan) => _ana.PutAsJsonAsync($"api/trips/{_trip}/plan", plan);

    private Task<HttpResponseMessage> AddAsync(decimal amount, string? paidBy, string[] split, string currency = "EUR", decimal? rate = null) =>
        _ana.PostAsJsonAsync($"api/trips/{_trip}/expenses", new SaveExpenseRequest(ExpenseCategory.Food, "x", amount, currency, rate, null, paidBy, split));

    private Task<HttpResponseMessage> PayAsync(string from, string to, decimal amount, HttpClient? client = null) =>
        (client ?? _ana).PostAsJsonAsync($"api/trips/{_trip}/payments", new SavePaymentRequest(from, to, amount, May(5)));

    private static (string, string, decimal)[] Debts(TripExpensesDto money) => money.Debts.Select(d => (d.From.Username, d.To.Username, d.Amount)).ToArray();

    [Fact]
    public async Task Expenses_bookings_and_lodging_are_split_and_payments_settle_them()
    {
        (await SavePlanAsync(new()
        {
            Bookings = [new() { Name = "TP1", Cost = 100, PaidBy = "rui", SplitBetween = ["ana", "rui"] }, new() { Name = "Sem custo", PaidBy = "rui", SplitBetween = ["ana"] }],
            Places = [new() { Kind = PlaceKind.Lodging, Name = "Hotel", Cost = 300, PaidBy = "ana", SplitBetween = ["ana", "rui"] }],
        })).EnsureSuccessStatusCode();
        await AddAsync(50, "ana", ["rui"], "USD", 0.8m); // 40 € só do Rui
        await AddAsync(500, "ana", ["ana", "rui"], "USD"); // sem taxa não conta
        await AddAsync(30, null, ["rui"]); // sem quem pagou não conta
        await AddAsync(25, "rui", []); // só dele

        var money = await LoadAsync();
        Assert.Equal([("ana", 340m, 200m, 140m), ("rui", 125m, 265m, -140m)], money.Balances.Select(b => (b.Person.Username, b.Paid, b.Share, b.Balance)));
        Assert.Equal([("rui", "ana", 140m)], Debts(money));

        var plan = await PlanAsync();
        Assert.Equal(("rui", 2), (plan.Bookings[0].PaidBy, plan.Bookings[0].SplitBetween.Count));
        Assert.Equal((null, 0), (plan.Bookings[1].PaidBy, plan.Bookings[1].SplitBetween.Count));
        Assert.Equal("ana", plan.Lodgings.Single().PaidBy);
        var id = plan.Bookings[0].Id;
        (await SavePlanAsync(plan)).EnsureSuccessStatusCode();
        Assert.Equal(id, (await PlanAsync()).Bookings[0].Id); // o id mantém-se

        (await PayAsync("rui", "ana", 100, _rui)).EnsureSuccessStatusCode();
        Assert.Equal([("rui", "ana", 40m)], Debts(await LoadAsync()));
        (await PayAsync("rui", "ana", 40)).EnsureSuccessStatusCode();
        money = await LoadAsync();
        Assert.Empty(money.Debts);
        Assert.Equal(2, money.Payments.Count);

        // Com pagamentos registados a moeda não muda
        Assert.Equal(HttpStatusCode.BadRequest, (await _ana.PutAsJsonAsync($"api/trips/{_trip}", new SaveTripRequest("Roma", May(3), May(7), Currency: "USD"))).StatusCode);

        (await _ana.DeleteAsync($"api/trips/{_trip}/payments/{money.Payments[0].Id}")).EnsureSuccessStatusCode();
        Assert.Single((await LoadAsync()).Debts);
        Assert.Equal(HttpStatusCode.NotFound, (await _ana.DeleteAsync($"api/trips/{_trip}/payments/{money.Payments[0].Id}")).StatusCode);
    }

    [Fact]
    public async Task Someone_who_leaves_or_deletes_the_account_stays_in_the_accounts()
    {
        await AddAsync(60, "rui", ["ana", "rui"]);
        (await SavePlanAsync(new() { Bookings = [new() { Name = "TP1", Cost = 20, PaidBy = "ana", SplitBetween = ["ana", "rui"] }] })).EnsureSuccessStatusCode();
        (await _ana.DeleteAsync($"api/trips/{_trip}/sharing/members/rui")).EnsureSuccessStatusCode();

        var money = await LoadAsync();
        Assert.Equal(("ana", "rui"), (money.People.Single().Username, money.Former.Single().Username));
        Assert.Equal([("ana", "rui", 20m)], Debts(money));
        (await PayAsync("ana", "rui", 5)).EnsureSuccessStatusCode();

        (await _rui.DeleteAsync("api/me")).EnsureSuccessStatusCode();
        money = await LoadAsync();
        Assert.Equal(("Conta apagada", 15m), money.Debts.Select(d => (d.To.Name, d.Amount)).Single()); // o que a Ana deve não muda
        Assert.DoesNotContain("rui", await _ana.GetStringAsync($"api/trips/{_trip}/expenses"));

        // A despesa e o plano ainda se podem guardar sem perder nada
        var e = money.Expenses.Single();
        (await _ana.PutAsJsonAsync($"api/trips/{_trip}/expenses/{e.Id}", new SaveExpenseRequest(e.Category, "y", e.Amount, e.Currency, null, null, e.PaidBy!.Username, e.SplitBetween))).EnsureSuccessStatusCode();
        (await SavePlanAsync(await PlanAsync())).EnsureSuccessStatusCode();
        Assert.Equal(15m, (await LoadAsync()).Debts.Single().Amount);
    }

    [Fact]
    public async Task Only_people_from_the_trip_and_only_editors()
    {
        var eva = await _factory.SignedInAsync("eva@example.com", "Eva", "eva");
        var vera = await MemberAsync("vera", canEdit: false);
        Assert.Equal(HttpStatusCode.BadRequest, (await AddAsync(10, "ana", ["ana", "eva"])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PayAsync("ana", "eva", 1)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PayAsync("ana", "ana", 1)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PayAsync("ana", "rui", 0)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SavePlanAsync(new() { Bookings = [new() { Name = "x", Cost = 5, PaidBy = "eva" }] })).StatusCode);

        (await AddAsync(10, "ana", ["ana", "rui", "vera"])).EnsureSuccessStatusCode();
        (await PayAsync("rui", "ana", 1)).EnsureSuccessStatusCode();
        var payment = (await LoadAsync(vera)).Payments.Single().Id;
        Assert.Equal(HttpStatusCode.Forbidden, (await PayAsync("vera", "ana", 1, vera)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await vera.DeleteAsync($"api/trips/{_trip}/payments/{payment}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PayAsync("rui", "ana", 1, eva)).StatusCode);
        Assert.Contains("\"received\"", await _rui.GetStringAsync("api/me/export"));

        // Quem só vê a viagem por ser pública não sabe quem paga o quê
        (await SavePlanAsync(new() { Bookings = [new() { Name = "TP1", Cost = 5, PaidBy = "rui", SplitBetween = ["vera"] }] })).EnsureSuccessStatusCode();
        (await _ana.PutAsJsonAsync($"api/trips/{_trip}/sharing", new SetTripVisibilityRequest(true))).EnsureSuccessStatusCode();
        var seen = await LoadAsync(eva);
        Assert.Equal((0, 0, 0, 0), (seen.Balances.Count, seen.Debts.Count, seen.Payments.Count, seen.Former.Count));
        Assert.Empty(seen.Expenses.Single().SplitBetween);
        var booking = (await PlanAsync(eva)).Bookings.Single();
        Assert.Equal((null, 0), (booking.PaidBy, booking.SplitBetween.Count));
        Assert.Equal(HttpStatusCode.Forbidden, (await PayAsync("rui", "ana", 1, eva)).StatusCode);
    }

    [Fact]
    public async Task Old_bookings_move_to_the_table_and_can_go_back()
    {
        await MigrateAsync("Despesas");
        var content = """
            {"routeMode":"Car","tasks":[{"text":"Malas","done":true}],
             "bookings":[{"type":"Activity","name":"Museu","date":"2027-05-04","reference":"R1","url":"https://example.com","notes":"Cedo","cost":12.345},
                         {"name":"TP834","date":null,"cost":null}]}
            """;
        await _factory.WithDbAsync(db => db.Database.ExecuteSqlAsync($"""
            INSERT INTO "VacationPlans" ("TripId", "UserId", "Content", "UpdatedAtUtc")
            SELECT "Id", "UserId", {content}::jsonb, now() FROM "Trips" WHERE "Id" = {_trip}
            """));

        async Task CheckAsync()
        {
            var plan = await PlanAsync();
            Assert.Equal((RouteMode.Car, "Malas", 2), (plan.RouteMode, plan.Tasks.Single().Text, plan.Bookings.Count));
            var museum = plan.Bookings[0];
            Assert.Equal((BookingType.Activity, "Museu", May(4), "R1", "https://example.com", "Cedo", 12.35m),
                (museum.Type, museum.Name, museum.Date, museum.Reference, museum.Url, museum.Notes, museum.Cost));
            Assert.Equal((BookingType.Flight, "TP834", null, null, null), (plan.Bookings[1].Type, plan.Bookings[1].Name, plan.Bookings[1].Date, plan.Bookings[1].Cost, plan.Bookings[1].PaidBy));
        }

        await MigrateAsync(null);
        await CheckAsync();
        await AddAsync(10, "rui", ["ana", "rui"]);
        (await _rui.DeleteAsync("api/me")).EnsureSuccessStatusCode(); // ao voltar atrás, a foreign key não pode falhar

        await MigrateAsync("Despesas");
        await MigrateAsync(null);
        await CheckAsync();
        Assert.Null((await LoadAsync()).Expenses.Single().PaidBy);
    }

    private Task<bool> MigrateAsync(string? target) => _factory.WithDbAsync(async db =>
    {
        await db.GetService<IMigrator>().MigrateAsync(target);
        return true;
    });
}
