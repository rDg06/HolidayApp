using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>Os dias e as atividades, que estão em tabelas próprias, e a passagem dos planos antigos para lá.</summary>
public sealed class ItineraryTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new();
    private HttpClient _ana = default!;
    private Guid _trip;

    public async Task InitializeAsync()
    {
        _ana = await _factory.SignedInAsync("ana@example.com", "Ana", "ana");
        _trip = await CreateTripAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static DateOnly May(int day) => new(2027, 5, day);

    private async Task<Guid> CreateTripAsync() =>
        (await (await _ana.PostAsJsonAsync("api/trips", new SaveTripRequest("Roma", May(3), May(7)))).Content.ReadFromJsonAsync<TripDto>())!.Id;

    private Task<HttpResponseMessage> PutAsync(VacationPlanDto plan, Guid? trip = null) => _ana.PutAsJsonAsync($"api/trips/{trip ?? _trip}/plan", plan);

    private async Task<VacationPlanDto> SaveAsync(VacationPlanDto plan, Guid? trip = null)
    {
        var response = await PutAsync(plan, trip);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<VacationPlanDto>())!;
    }

    private async Task<VacationPlanDto> LoadAsync() => (await _ana.GetFromJsonAsync<VacationPlanDto>($"api/trips/{_trip}/plan"))!;

    private static VacationPlanDto Plan() => new()
    {
        Places =
        [
            new() { Name = "Coliseu", Date = May(4), StartTime = new(10, 0), EndTime = new(12, 30), Latitude = 41.89, Longitude = 12.49, Visited = true },
            new() { Name = "Hotel Roma", Kind = PlaceKind.Lodging, Date = May(3), EndDate = May(7), Latitude = 41.9, Longitude = 12.5, StartTime = new(15, 0) },
            new() { Name = "Jantar com a Marta", Date = May(4), StartTime = new(20, 0), Notes = "Reservar" },
            new() { Name = "Fiumicino", Kind = PlaceKind.Airport, Latitude = 41.8, Longitude = 12.25 },
        ],
        Days = [new() { Date = May(4), Place = "Roma", Notes = "Levar água" }],
    };

    [Fact]
    public async Task Activities_keep_the_order_the_time_and_may_have_no_place_on_the_map()
    {
        var saved = await SaveAsync(Plan());
        var loaded = await LoadAsync();

        Assert.Equal(JsonSerializer.Serialize(saved), JsonSerializer.Serialize(loaded)); // o que se guarda é o que se lê
        Assert.Equal(["Hotel Roma", "Coliseu", "Jantar com a Marta", "Fiumicino"], loaded.Places.Select(p => p.Name));
        Assert.Null(loaded.Places[0].StartTime); // o alojamento não tem horas
        Assert.Equal((new TimeOnly(10, 0), new TimeOnly(12, 30), true), (loaded.Places[1].StartTime, loaded.Places[1].EndTime, loaded.Places[1].Visited));
        Assert.Equal((false, new TimeOnly(20, 0), "Reservar"), (loaded.Places[2].HasLocation, loaded.Places[2].StartTime, loaded.Places[2].Notes));
        Assert.Equal((May(4), "Roma", "Levar água"), (loaded.Days.Single().Date, loaded.Days.Single().Place, loaded.Days.Single().Notes));

        var summary = Assert.Single((await _ana.GetFromJsonAsync<List<VacationSummaryDto>>("api/trips"))!);
        Assert.Equal((1, 1), (summary.Places, summary.PlacesVisited)); // só o que está no mapa conta como local
    }

    [Fact]
    public async Task Activities_keep_their_id_while_they_exist()
    {
        var first = await SaveAsync(Plan());
        var dinner = first.Places.Single(p => p.Name.StartsWith("Jantar"));

        first.Places.RemoveAll(p => p.Name == "Coliseu");
        dinner.Name = "Jantar";
        first.Places.Reverse();
        first.Days.Clear();
        var second = await SaveAsync(first);

        Assert.Equal(dinner.Id, second.Places.Single(p => p.Name == "Jantar").Id);
        Assert.Equal(["Hotel Roma", "Fiumicino", "Jantar"], (await LoadAsync()).Places.Select(p => p.Name));
        Assert.Equal((2, 0), await _factory.WithDbAsync(async db => (await db.TripActivities.CountAsync(), await db.TripDays.CountAsync())));
    }

    [Fact]
    public async Task The_id_of_another_trips_activity_does_not_touch_that_trip()
    {
        var mine = await SaveAsync(Plan());
        var other = await CreateTripAsync();

        var copy = await SaveAsync(new() { Places = [new() { Id = mine.Places[1].Id, Name = "Roubado" }] }, other);

        Assert.NotEqual(mine.Places[1].Id, copy.Places.Single().Id);
        Assert.Equal("Coliseu", (await LoadAsync()).Places[1].Name);
    }

    [Theory]
    [InlineData("""{"places":[{"name":"x","latitude":41.9}]}""")]
    [InlineData("""{"places":[{"name":"x","endTime":"10:00:00"}]}""")]
    [InlineData("""{"places":[{"name":"x","date":"2027-05-09"}]}""")]
    public async Task Half_a_location_an_end_without_a_start_or_a_day_outside_the_trip_are_rejected(string body) =>
        Assert.Equal(HttpStatusCode.BadRequest,
            (await _ana.PutAsync($"api/trips/{_trip}/plan", new StringContent(body, System.Text.Encoding.UTF8, "application/json"))).StatusCode);

    [Fact]
    public async Task Saving_at_the_same_time_never_mixes_two_plans()
    {
        // Sem versão, guarda sempre: ganha o último, mas inteiro
        await Task.WhenAll(Enumerable.Range(0, 6).Select(n => PutAsync(new()
        {
            Places = [.. Enumerable.Range(0, 5).Select(i => new PlanPlaceDto { Name = $"{n}-{i}" })],
            Days = [new() { Date = May(4), Notes = $"{n}" }],
        })));

        var plan = await LoadAsync();
        var winner = plan.Days.Single().Notes;
        Assert.Equal(Enumerable.Range(0, 5).Select(i => $"{winner}-{i}"), plan.Places.Select(p => p.Name));
    }

    [Fact]
    public async Task Only_one_of_two_saves_from_the_same_version_wins()
    {
        var version = (await SaveAsync(Plan())).Version;

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(n =>
            PutAsync(new() { Version = version, Places = [new() { Name = $"{n}" }] })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Changing_the_dates_of_the_trip_only_unschedules_what_was_outside()
    {
        var before = await SaveAsync(Plan());

        (await _ana.PutAsJsonAsync($"api/trips/{_trip}", new SaveTripRequest("Roma", May(5), May(7)))).EnsureSuccessStatusCode();

        var plan = await LoadAsync();
        Assert.NotEqual(before.Version, plan.Version); // quem o tinha aberto tem de o recarregar
        Assert.Empty(plan.Days);
        Assert.Equal((null, new TimeOnly(10, 0)), (plan.Places.Single(p => p.Name == "Coliseu").Date, plan.Places.Single(p => p.Name == "Coliseu").StartTime));
        Assert.Equal((May(5), May(7)), (plan.Places[0].Date, plan.Places[0].EndDate)); // o hotel foi cortado
    }

    [Fact]
    public async Task Deleting_the_trip_deletes_the_itinerary_and_the_export_has_it()
    {
        await SaveAsync(Plan());
        var export = await _ana.GetStringAsync("api/me/export");
        Assert.Contains("Jantar com a Marta", export);
        Assert.Contains("Hotel Roma", export);

        (await _ana.DeleteAsync($"api/trips/{_trip}")).EnsureSuccessStatusCode();

        Assert.Equal((0, 0), await _factory.WithDbAsync(async db => (await db.TripActivities.CountAsync(), await db.TripDays.CountAsync())));
    }

    [Fact]
    public async Task Old_plans_move_to_the_tables_and_can_go_back()
    {
        var old = await CreateTripAsync();
        await MigrateAsync("CapaDaViagem");

        // Como a versão anterior os guardava, incluindo planos muito antigos, sem "kind"
        var content = """
            {"routeMode":"Car","tasks":[{"text":"Malas","done":true}],
             "bookings":[{"type":"Flight","name":"TP834","date":"2027-05-03","cost":120}],
             "expenses":[{"category":"Food","planned":50}],
             "days":[{"date":"2027-05-04","place":"Roma","activities":"Levar água"},
                     {"date":"2027-05-05","place":null,"activities":" "},
                     {"date":"2027-06-01","place":"Fora da viagem","activities":null}],
             "places":[{"name":"Coliseu","kind":"Visit","date":"2027-05-04","latitude":41.89,"longitude":12.49,"visited":true,"notes":"Cedo","url":"https://example.com","isLodging":false},
                       {"name":"Hotel Roma","kind":"Lodging","isLodging":true,"date":"2027-05-03","endDate":"2027-05-07","latitude":41.9,"longitude":12.5},
                       {"name":"Casa antiga","isLodging":true,"latitude":41.7,"longitude":12.3},
                       {"name":"Panteão","latitude":41.8986,"longitude":12.4769},
                       {"name":"Termini","kind":"Train","latitude":41.901,"longitude":12.501}]}
            """;
        await SqlAsync($$"""
            INSERT INTO "VacationPlans" ("TripId", "UserId", "Content", "UpdatedAtUtc")
            SELECT '{{old}}', "UserId", {0}::jsonb, '2026-10-03T10:00:00Z' FROM "Trips" WHERE "Id" = '{{old}}'
            """, content);
        await SqlAsync($$"""
            INSERT INTO "VacationPlans" ("TripId", "UserId", "Content", "UpdatedAtUtc")
            SELECT '{{_trip}}', "UserId", {0}::jsonb, now() FROM "Trips" WHERE "Id" = '{{_trip}}'
            """, """{"places":null}""");

        async Task CheckAsync()
        {
            var plan = (await _ana.GetFromJsonAsync<VacationPlanDto>($"api/trips/{old}/plan"))!;
            Assert.Equal(
                [("Hotel Roma", PlaceKind.Lodging, May(3)), ("Casa antiga", PlaceKind.Lodging, null),
                 ("Coliseu", PlaceKind.Visit, May(4)), ("Panteão", PlaceKind.Visit, null), ("Termini", PlaceKind.Train, (DateOnly?)null)],
                plan.Places.Select(p => (p.Name, p.Kind, p.Date)));
            var colosseum = plan.Places[2];
            Assert.Equal((41.89, 12.49, true, "Cedo", "https://example.com"), (colosseum.Latitude, colosseum.Longitude, colosseum.Visited, colosseum.Notes, colosseum.Url));
            Assert.Equal((May(4), "Roma", "Levar água"), (plan.Days.Single().Date, plan.Days.Single().Place, plan.Days.Single().Notes));
            Assert.Equal((RouteMode.Car, "Malas", "TP834"), (plan.RouteMode, plan.Tasks.Single().Text, plan.Bookings.Single().Name));
            Assert.Equal(50m, (await _ana.GetFromJsonAsync<TripExpensesDto>($"api/trips/{old}/expenses"))!.Budget.Single(b => b.Category == ExpenseCategory.Food).Amount);
            Assert.Empty((await LoadAsync()).Places);
        }

        await MigrateAsync(null);
        await CheckAsync();

        // Voltar atrás também não perde nada do que já existia
        await MigrateAsync("CapaDaViagem");
        var back = await _factory.WithDbAsync(db => db.Database
            .SqlQuery<string>($"""SELECT "Content"::text AS "Value" FROM "VacationPlans" WHERE "TripId" = {old}""").SingleAsync());
        Assert.Contains("Levar água", back);
        Assert.Contains("Coliseu", back);
        await MigrateAsync(null);
        await CheckAsync();
    }

    private Task<bool> MigrateAsync(string? target) => _factory.WithDbAsync(async db =>
    {
        await db.GetService<IMigrator>().MigrateAsync(target);
        return true;
    });

    private Task<int> SqlAsync(string sql, string content) => _factory.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(sql, content));
}
