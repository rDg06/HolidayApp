using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>Criar, mudar e apagar viagens, e a ligação com o calendário.</summary>
public sealed class TripTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new();
    private HttpClient _ana = default!;
    private HttpClient _rui = default!;

    private static readonly SaveTripRequest Azores = new("Açores", new(2027, 8, 2), new(2027, 8, 6), "  São Miguel ", "PT", "EUR", "Lagoas e queijo.", "Levar impermeável");

    public async Task InitializeAsync()
    {
        _ana = await _factory.SignedInAsync("ana@example.com", "Ana", "ana");
        _rui = await _factory.SignedInAsync("rui@example.com", "Rui", "rui");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private async Task<TripDto> CreateAsync(SaveTripRequest? request = null)
    {
        var response = await _ana.PostAsJsonAsync("api/trips", request ?? Azores);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TripDto>())!;
    }

    private Task<HttpResponseMessage> AddRuiAsync(Guid trip, bool canEdit) =>
        _ana.PostAsJsonAsync($"api/trips/{trip}/sharing/members", new AddTripMemberRequest("rui", canEdit));

    [Fact]
    public async Task Creates_a_private_trip_that_shows_on_the_calendar_and_uses_vacation_days()
    {
        var trip = await CreateAsync();

        Assert.Equal(("São Miguel", "PT", "EUR", TripRole.Owner), (trip.Destination, trip.CountryCode, trip.Currency, trip.Role));
        var entry = Assert.Single((await _ana.GetFromJsonAsync<List<CalendarEventDto>>("api/events?year=2027"))!);
        Assert.Equal((trip.Id, "Açores", EventType.Vacation), (entry.Id, entry.Title, entry.Type));
        Assert.Equal(5, (await _ana.GetFromJsonAsync<YearSummaryDto>("api/calendar/2027/summary"))!.UsedVacationDays);
        Assert.Equal("São Miguel", Assert.Single((await _ana.GetFromJsonAsync<List<VacationSummaryDto>>("api/trips"))!).Destination);

        Assert.Equal(HttpStatusCode.NotFound, (await _rui.GetAsync($"api/trips/{trip.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _rui.PutAsJsonAsync($"api/trips/{trip.Id}", Azores)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _rui.DeleteAsync($"api/trips/{trip.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.Browser().GetAsync($"api/trips/{trip.Id}")).StatusCode);
    }

    [Theory]
    [InlineData("", "PT", "EUR")]
    [InlineData("Açores", "XX", "EUR")]
    [InlineData("Açores", "PT", "ABC")]
    public async Task Invalid_details_are_rejected(string title, string country, string currency) =>
        Assert.Equal(HttpStatusCode.BadRequest,
            (await _ana.PostAsJsonAsync("api/trips", Azores with { Title = title, CountryCode = country, Currency = currency })).StatusCode);

    [Fact]
    public async Task Changing_the_dates_fits_the_plan()
    {
        var trip = await CreateAsync();
        await _ana.PutAsJsonAsync($"api/trips/{trip.Id}/plan", new VacationPlanDto { Bookings = [new() { Name = "Hotel", Date = new(2027, 8, 6) }] });

        var response = await _ana.PutAsJsonAsync($"api/trips/{trip.Id}", Azores with { EndDate = new(2027, 8, 4) });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null((await _ana.GetFromJsonAsync<VacationPlanDto>($"api/trips/{trip.Id}/plan"))!.Bookings.Single().Date);
    }

    [Fact]
    public async Task Overwriting_details_someone_else_saved_is_rejected()
    {
        var trip = await CreateAsync();
        var first = await _ana.PutAsJsonAsync($"api/trips/{trip.Id}", Azores with { Destination = "Faial", Version = trip.Version });
        var second = await _ana.PutAsJsonAsync($"api/trips/{trip.Id}", Azores with { Destination = "Pico", Version = trip.Version });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var saved = (await first.Content.ReadFromJsonAsync<TripDto>())!;
        Assert.Equal("Faial", (await _ana.GetFromJsonAsync<TripDto>($"api/trips/{trip.Id}"))!.Destination);
        Assert.Equal(HttpStatusCode.OK, (await _ana.PutAsJsonAsync($"api/trips/{trip.Id}", Azores with { Version = saved.Version })).StatusCode);
    }

    [Fact]
    public async Task Editors_change_the_destination_but_not_the_title_or_dates_and_viewers_nothing()
    {
        var trip = await CreateAsync();
        await AddRuiAsync(trip.Id, canEdit: true);

        Assert.Equal(HttpStatusCode.OK, (await _rui.PutAsJsonAsync($"api/trips/{trip.Id}", Azores with { Destination = "Terceira" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _rui.PutAsJsonAsync($"api/trips/{trip.Id}", Azores with { Title = "Minha" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _rui.PutAsJsonAsync($"api/trips/{trip.Id}", Azores with { EndDate = new(2027, 8, 9) })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _rui.DeleteAsync($"api/trips/{trip.Id}")).StatusCode);

        await _ana.PutAsJsonAsync($"api/trips/{trip.Id}/sharing/members/rui", new SetTripMemberRequest(false));
        Assert.Equal(HttpStatusCode.Forbidden, (await _rui.PutAsJsonAsync($"api/trips/{trip.Id}", Azores)).StatusCode);
        Assert.Equal("Terceira", (await _ana.GetFromJsonAsync<TripDto>($"api/trips/{trip.Id}"))!.Destination);
    }

    [Fact]
    public async Task Strangers_on_a_public_trip_see_the_description_but_not_the_notes()
    {
        var trip = await CreateAsync();
        await _ana.PutAsJsonAsync($"api/trips/{trip.Id}/sharing", new SetTripVisibilityRequest(true));

        var seen = (await _rui.GetFromJsonAsync<TripDto>($"api/trips/{trip.Id}"))!;
        Assert.Equal(("Lagoas e queijo.", null, TripRole.PublicViewer), (seen.Description, seen.Notes, seen.Role));
        Assert.Equal(HttpStatusCode.NotFound, (await _rui.GetAsync($"api/events/{trip.Id}")).StatusCode); // o calendário é só meu

        await AddRuiAsync(trip.Id, canEdit: false);
        Assert.Equal("Levar impermeável", (await _rui.GetFromJsonAsync<TripDto>($"api/trips/{trip.Id}"))!.Notes);
    }

    [Fact]
    public async Task Changing_a_trip_on_the_calendar_keeps_its_other_details()
    {
        var trip = await CreateAsync(Azores with { Currency = "USD" });
        (await _ana.PutAsJsonAsync($"api/events/{trip.Id}",
            new SaveCalendarEventRequest("Ilhas", new(2027, 8, 3), new(2027, 8, 5), EventType.Vacation, null))).EnsureSuccessStatusCode();

        var after = (await _ana.GetFromJsonAsync<TripDto>($"api/trips/{trip.Id}"))!;
        Assert.Equal(("Ilhas", "São Miguel", "PT", "USD", "Lagoas e queijo.", null),
            (after.Title, after.Destination, after.CountryCode, after.Currency, after.Description, after.Notes));
    }

    [Fact]
    public async Task An_entry_becomes_a_trip_and_back_only_while_the_trip_is_empty()
    {
        SaveCalendarEventRequest Entry(EventType type) => new("Dias", new(2027, 9, 1), new(2027, 9, 2), type, "nota");
        var entry = (await (await _ana.PostAsJsonAsync("api/events", Entry(EventType.Personal))).Content.ReadFromJsonAsync<CalendarEventDto>())!;
        Assert.Empty((await _ana.GetFromJsonAsync<List<VacationSummaryDto>>("api/trips"))!);

        async Task<HttpStatusCode> ChangeAsync(EventType type) => (await _ana.PutAsJsonAsync($"api/events/{entry.Id}", Entry(type))).StatusCode;
        async Task<EventType> TypeAsync() => Assert.Single((await _ana.GetFromJsonAsync<List<CalendarEventDto>>("api/events?year=2027"))!).Type;

        Assert.Equal(HttpStatusCode.OK, await ChangeAsync(EventType.Vacation));
        Assert.Equal(EventType.Vacation, await TypeAsync());
        Assert.Equal(entry.Id, Assert.Single((await _ana.GetFromJsonAsync<List<VacationSummaryDto>>("api/trips"))!).Id);
        Assert.Equal(HttpStatusCode.OK, await ChangeAsync(EventType.Other));
        Assert.Equal(EventType.Other, await TypeAsync());

        await ChangeAsync(EventType.Vacation);
        await _ana.PutAsJsonAsync($"api/trips/{entry.Id}/plan", new VacationPlanDto { Tasks = [new() { Text = "Malas" }] });
        Assert.Equal(HttpStatusCode.BadRequest, await ChangeAsync(EventType.Personal));
        Assert.Equal("Malas", (await _ana.GetFromJsonAsync<VacationPlanDto>($"api/trips/{entry.Id}/plan"))!.Tasks.Single().Text);
    }

    [Fact]
    public async Task Deleting_a_trip_deletes_what_belongs_to_it_and_the_export_has_the_details()
    {
        var trip = await CreateAsync();
        await _ana.PutAsJsonAsync($"api/trips/{trip.Id}/plan", new VacationPlanDto { Tasks = [new() { Text = "Malas" }] });
        await AddRuiAsync(trip.Id, canEdit: true);

        var export = System.Text.Json.JsonDocument.Parse(await _ana.GetStringAsync("api/me/export")).RootElement;
        var exported = Assert.Single(export.GetProperty("trips").EnumerateArray());
        Assert.Equal("São Miguel", exported.GetProperty("destination").GetString());
        Assert.Contains("Malas", exported.GetProperty("plan").GetRawText());

        Assert.Equal(HttpStatusCode.NoContent, (await _ana.DeleteAsync($"api/trips/{trip.Id}")).StatusCode);
        Assert.Equal(0, await _factory.WithDbAsync(db => db.VacationPlans.IgnoreQueryFilters().CountAsync()));
        Assert.Equal(0, await _factory.WithDbAsync(db => db.TripMembers.CountAsync()));
    }
}
