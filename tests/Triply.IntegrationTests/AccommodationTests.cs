using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>O alojamento: a reserva e o ponto no mapa num só registo.</summary>
public sealed class AccommodationTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new();
    private HttpClient _ana = default!;
    private Guid _trip;

    public async Task InitializeAsync()
    {
        _ana = await _factory.SignedInAsync("ana@example.com", "Ana", "ana");
        _trip = (await (await _ana.PostAsJsonAsync("api/trips", new SaveTripRequest("Roma", May(3), May(7)))).Content.ReadFromJsonAsync<TripDto>())!.Id;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static DateOnly May(int day) => new(2027, 5, day);

    private async Task<VacationPlanDto> SaveAsync(params PlanPlaceDto[] places)
    {
        var response = await _ana.PutAsJsonAsync($"api/trips/{_trip}/plan", new VacationPlanDto { Places = [.. places] });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<VacationPlanDto>())!;
    }

    private async Task<VacationPlanDto> LoadAsync(HttpClient? client = null) =>
        (await (client ?? _ana).GetFromJsonAsync<VacationPlanDto>($"api/trips/{_trip}/plan"))!;

    private static PlanPlaceDto Hotel() => new()
    {
        Name = "Hotel Roma", Kind = PlaceKind.Lodging, Date = May(3), EndDate = May(7), Address = " Via Cavour 1 ", Reference = "ABC123",
        Cost = 420.25m, Url = "https://example.com", Notes = "Pequeno-almoço", Latitude = 41.9, Longitude = 12.5,
    };

    [Fact]
    public async Task Keeps_the_booking_and_the_location_and_counts_in_the_budget()
    {
        var saved = await SaveAsync(new() { Name = "Coliseu", Reference = "x", Address = "x", Cost = 9 }, Hotel());
        var loaded = await LoadAsync();

        Assert.Equal(JsonSerializer.Serialize(saved), JsonSerializer.Serialize(loaded));
        var hotel = loaded.Lodgings.Single();
        Assert.Equal(("Via Cavour 1", "ABC123", 420.25m, "Pequeno-almoço"), (hotel.Address, hotel.Reference, hotel.Cost, hotel.Notes));
        Assert.Equal((May(3), May(7), true), (hotel.Date, hotel.EndDate, hotel.HasLocation));
        var visit = loaded.Places.Single(p => p.IsVisit);
        Assert.Equal((null, null, null), (visit.Address, visit.Reference, visit.Cost)); // só o alojamento tem reserva
        var money = (await _ana.GetFromJsonAsync<TripExpensesDto>($"api/trips/{_trip}/expenses"))!;
        Assert.Equal(new CategoryAmountDto(ExpenseCategory.Lodging, 420.25m), money.SpentByCategory(loaded).Single());

        var summary = Assert.Single((await _ana.GetFromJsonAsync<List<VacationSummaryDto>>("api/trips"))!);
        Assert.Equal((1, 0m, 420.25m), (summary.Bookings, summary.Planned, summary.Spent));
    }

    [Fact]
    public async Task Keeps_its_id_and_may_turn_into_a_visit_and_back()
    {
        var hotel = (await SaveAsync(Hotel())).Lodgings.Single();
        var id = hotel.Id;
        Assert.NotNull(id);

        hotel.Name = "Hotel Trevi";
        Assert.Equal(id, (await SaveAsync(hotel)).Places.Single().Id);

        hotel.Kind = PlaceKind.Visit;
        var visit = (await SaveAsync(hotel)).Places.Single();
        Assert.Equal((1, 0), await CountAsync());

        visit.Kind = PlaceKind.Lodging;
        await SaveAsync(visit);
        Assert.Equal((0, 1), await CountAsync());

        (await _ana.DeleteAsync($"api/trips/{_trip}")).EnsureSuccessStatusCode();
        Assert.Equal((0, 0), await CountAsync());
    }

    private Task<(int, int)> CountAsync() =>
        _factory.WithDbAsync(async db => (await db.TripActivities.CountAsync(), await db.TripAccommodations.CountAsync()));

    [Fact]
    public async Task Strangers_do_not_get_the_reference_nor_the_address()
    {
        await SaveAsync(Hotel());
        (await _ana.PutAsJsonAsync($"api/trips/{_trip}/sharing", new SetTripVisibilityRequest(true))).EnsureSuccessStatusCode();
        var eva = await _factory.SignedInAsync("eva@example.com", "Eva", "eva");

        var seen = (await LoadAsync(eva)).Lodgings.Single();
        Assert.Equal(("Hotel Roma", null, null), (seen.Name, seen.Reference, seen.Address));

        var feed = await eva.GetStringAsync("api/feed");
        Assert.Contains("Hotel Roma", feed);
        Assert.DoesNotContain("ABC123", feed);
        Assert.DoesNotContain("Via Cavour", feed);
        Assert.Contains("ABC123", await _ana.GetStringAsync("api/me/export"));
    }

    [Theory]
    [InlineData("""{"places":[{"name":"x","kind":"Lodging","cost":-1}]}""")]
    [InlineData("""{"places":[{"name":"x","kind":"Lodging","date":"2027-05-05","endDate":"2027-05-04"}]}""")]
    [InlineData("""{"bookings":[{"name":"x","type":"Lodging"}]}""")] // o alojamento já não é um tipo de reserva
    public async Task Invalid_lodgings_are_rejected(string body) =>
        Assert.Equal(HttpStatusCode.BadRequest,
            (await _ana.PutAsync($"api/trips/{_trip}/plan", new StringContent(body, System.Text.Encoding.UTF8, "application/json"))).StatusCode);

    [Fact]
    public async Task The_old_booking_and_the_place_on_the_map_become_one_and_can_go_back()
    {
        await MigrateAsync("Itinerario");
        var content = """
            {"routeMode":"Car","tasks":[{"text":"Malas","done":true}],
             "bookings":[{"type":"Flight","name":"TP834","cost":120},
                         {"type":"Lodging","name":" hotel ROMA ","date":"2027-05-03","reference":"ABC123","cost":420.25,"url":"https://b.example.com","notes":"Pago"},
                         {"type":"Lodging","name":"Casa da Rita","date":"2027-05-06","reference":null,"notes":"Levar vinho"},
                         {"type":"Lodging","name":"Hotel Lisboa","date":"2027-05-07","cost":80},
                         {"type":"Lodging","name":"Repetido","reference":"R1"},
                         {"type":"Lodging","name":"Repetido","reference":"R2"}],
             "places":[{"name":"Hotel Roma","kind":"Lodging","isLodging":true,"date":"2027-05-03","endDate":"2027-05-05","latitude":41.9,"longitude":12.5,"notes":"Terraço","url":"https://m.example.com"},
                       {"name":"Hotel Lisboa","isLodging":true,"date":"2027-05-05","endDate":"2027-05-06","latitude":38.7,"longitude":-9.1},
                       {"name":"Só no mapa","kind":"Lodging","latitude":0,"longitude":0,"date":"2027-05-06","endDate":"2027-05-07"},
                       {"name":"Repetido","kind":"Lodging","latitude":41.1,"longitude":12.1}]}
            """;
        await _factory.WithDbAsync(db => db.Database.ExecuteSqlAsync($"""
            INSERT INTO "VacationPlans" ("TripId", "UserId", "Content", "UpdatedAtUtc")
            SELECT "Id", "UserId", {content}::jsonb, now() FROM "Trips" WHERE "Id" = {_trip}
            """));

        async Task CheckAsync()
        {
            var plan = await LoadAsync();
            Assert.Equal(("TP834", RouteMode.Car, "Malas"), (plan.Bookings.Single().Name, plan.RouteMode, plan.Tasks.Single().Text));
            var byName = plan.Lodgings.ToLookup(l => l.Name);
            Assert.Equal(6, plan.Places.Count);

            var roma = byName["Hotel Roma"].Single();
            Assert.Equal((May(3), May(5), "ABC123", 420.25m, 41.9), (roma.Date, roma.EndDate, roma.Reference, roma.Cost, roma.Latitude));
            Assert.Equal(("https://b.example.com", "Terraço\nPago\nOutro link: https://m.example.com"), (roma.Url, roma.Notes));

            var lisboa = byName["Hotel Lisboa"].Single(); // as datas do mapa, e o dia da reserva nas notas
            Assert.Equal((May(5), May(6), 80m, "Dia da reserva: 07/05/2027"), (lisboa.Date, lisboa.EndDate, lisboa.Cost, lisboa.Notes));

            var rita = byName["Casa da Rita"].Single();
            Assert.Equal((May(6), May(6), false, "Levar vinho"), (rita.Date, rita.EndDate, rita.HasLocation, rita.Notes));

            var onlyMap = byName["Só no mapa"].Single();
            Assert.Equal((false, May(6), May(7)), (onlyMap.HasLocation, onlyMap.Date, onlyMap.EndDate)); // 0,0 = sem sítio

            Assert.Equal([("R1", true), ("R2", false)], byName["Repetido"].Select(l => (l.Reference!, l.HasLocation)));
        }

        await MigrateAsync(null);
        await CheckAsync();

        await MigrateAsync("Itinerario");
        await MigrateAsync(null);
        await CheckAsync(); // ida e volta sem perder nem repetir nada
        var again = await LoadAsync();
        Assert.Equal(HttpStatusCode.OK, (await _ana.PutAsJsonAsync($"api/trips/{_trip}/plan", again)).StatusCode);
    }

    private Task<bool> MigrateAsync(string? target) => _factory.WithDbAsync(async db =>
    {
        await db.GetService<IMigrator>().MigrateAsync(target);
        return true;
    });
}
