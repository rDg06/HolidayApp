using System.Net;
using System.Net.Http.Json;
using Triply.Application;
using Triply.Infrastructure.ExchangeRates;

namespace Triply.IntegrationTests;

/// <summary>As taxas de câmbio automáticas: pedidos ao serviço, falhas e preenchimento das que faltam.</summary>
public sealed class ExchangeRateTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new();
    private HttpClient _ana = default!;
    private Guid _trip;
    private static readonly DateOnly May1 = new(2026, 5, 1);

    public async Task InitializeAsync()
    {
        _ana = await _factory.SignedInAsync("ana@example.com", "Ana", "ana");
        _trip = (await (await _ana.PostAsJsonAsync("api/trips", new SaveTripRequest("Roma", May1, May1.AddDays(4)))).Content.ReadFromJsonAsync<TripDto>())!.Id;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private Task<ExchangeRateDto?> RateAsync(string query) => _ana.GetFromJsonAsync<ExchangeRateDto>($"api/exchange-rates?{query}");

    private async Task AddAsync(decimal amount, string currency, DateOnly? date = null, decimal? rate = null) =>
        (await _ana.PostAsJsonAsync($"api/trips/{_trip}/expenses", new SaveExpenseRequest(ExpenseCategory.Food, null, amount, currency, rate, date))).EnsureSuccessStatusCode();

    private static async Task<TripExpensesDto> FillAsync(HttpClient client, Guid trip) =>
        (await (await client.PostAsync($"api/trips/{trip}/expenses/fill-rates", null)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<TripExpensesDto>())!;

    [Fact]
    public async Task Gives_the_rate_of_the_day_and_asks_the_service_only_once()
    {
        Assert.Equal(new ExchangeRateDto(0.8m, May1), await RateAsync("from=USD&to=EUR&date=2026-05-01"));
        Assert.Equal(new ExchangeRateDto(1.25m, May1), await RateAsync("from=EUR&to=USD&date=2026-05-01"));
        Assert.Equal(new ExchangeRateDto(0.0000625m, new(2026, 4, 30)), await RateAsync("from=IDR&to=USD&date=2026-05-01")); // o dia mais antigo das duas
        var request = Assert.Single(_factory.Rates.Requests);
        Assert.StartsWith("/v2/rates?base=EUR&quotes=THB,", request);

        // Sem dia, ou com um dia futuro, é a mais recente
        Assert.Equal(0.909091m, (await RateAsync("from=USD&to=EUR"))!.Rate);
        Assert.Equal(0.909091m, (await RateAsync("from=USD&to=EUR&date=2099-01-01"))!.Rate);
        Assert.Equal(2, _factory.Rates.Requests.Count);
        Assert.DoesNotContain("date=", _factory.Rates.Requests[1]);
    }

    [Theory]
    [InlineData("from=MZN&to=EUR", HttpStatusCode.NotFound)]
    [InlineData("from=XXX&to=EUR", HttpStatusCode.BadRequest)]
    [InlineData("from=EUR&to=EUR", HttpStatusCode.BadRequest)]
    [InlineData("from=USD&to=EUR&date=0002-05-01", HttpStatusCode.BadRequest)]
    public async Task Refuses_what_it_does_not_know(string query, HttpStatusCode expected) =>
        Assert.Equal(expected, (await _ana.GetAsync($"api/exchange-rates?{query}")).StatusCode);

    [Fact]
    public async Task Needs_an_account() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.Browser().GetAsync("api/exchange-rates?from=USD&to=EUR")).StatusCode);

    [Fact]
    public async Task When_the_service_is_down_it_does_not_insist_and_expenses_still_work()
    {
        _factory.Rates.Down = true;
        Assert.Equal(HttpStatusCode.NotFound, (await _ana.GetAsync("api/exchange-rates?from=USD&to=EUR")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _ana.GetAsync("api/exchange-rates?from=USD&to=EUR&date=2026-05-01")).StatusCode);
        Assert.Single(_factory.Rates.Requests);

        await AddAsync(10, "USD");
        Assert.Null((await FillAsync(_ana, _trip)).Expenses.Single().Converted);
    }

    [Fact]
    public async Task Fills_only_the_missing_rates_with_the_one_of_each_day()
    {
        await AddAsync(100, "USD", May1);
        await AddAsync(110, "USD");
        await AddAsync(50, "USD", May1, rate: 0.9m); // a do banco
        await AddAsync(7, "EUR");
        await AddAsync(5, "MZN");

        var money = await FillAsync(_ana, _trip);
        Assert.Equal([5m, 7m, 50m, 100m, 110m], money.Expenses.Select(e => e.Amount).Order());
        var converted = money.Expenses.ToDictionary(e => e.Amount, e => e.Converted);
        Assert.Equal((80m, 100m, 45m, 7m, null), (converted[100], converted[110], converted[50], converted[7], converted[5]));
    }

    [Fact]
    public async Task Only_whoever_can_edit_fills_the_rates()
    {
        await AddAsync(100, "USD", May1);
        var rui = await _factory.SignedInAsync("rui@example.com", "Rui", "rui");
        Assert.Equal(HttpStatusCode.NotFound, (await rui.PostAsync($"api/trips/{_trip}/expenses/fill-rates", null)).StatusCode);
        (await _ana.PostAsJsonAsync($"api/trips/{_trip}/sharing/members", new AddTripMemberRequest("rui", false))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await rui.PostAsync($"api/trips/{_trip}/expenses/fill-rates", null)).StatusCode);
        Assert.Empty(_factory.Rates.Requests);
    }

    [Fact]
    public async Task Can_be_turned_off()
    {
        await using var factory = new AppFactory(settings: new() { ["ExchangeRates:BaseUrl"] = "" });
        var ana = await factory.SignedInAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync("api/exchange-rates?from=USD&to=EUR")).StatusCode);
        Assert.Empty(factory.Rates.Requests);
    }

    [Theory]
    [InlineData("0.93545369504209541627689429", "0.935454")]
    [InlineData("0.0000507365660615116", "0.00005074")]
    [InlineData("19709.6612345", "19709.7")]
    [InlineData("0.02757327", "0.0275733")]
    public void Rounds_to_what_matters(string rate, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            FrankfurterRates.Round(decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture)));
}
