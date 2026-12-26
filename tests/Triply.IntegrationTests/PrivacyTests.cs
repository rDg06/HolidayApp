using System.Net;
using System.Net.Http.Json;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>Perfil privado, procura por email e quem pode adicionar quem.</summary>
public sealed class PrivacyTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new();
    private HttpClient _ana = default!;
    private HttpClient _rui = default!;
    private HttpClient _eva = default!;

    public async Task InitializeAsync()
    {
        _ana = await _factory.SignedInAsync("ana@example.com", "Ana", "ana");
        _rui = await _factory.SignedInAsync("rui@example.com", "Rui", "rui");
        _eva = await _factory.SignedInAsync("eva@example.com", "Eva", "eva");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<Guid> TripAsync(HttpClient client, string title, bool isPublic = false)
    {
        var response = await client.PostAsJsonAsync("api/events",
            new SaveCalendarEventRequest(title, new DateOnly(2027, 8, 3), new DateOnly(2027, 8, 7), EventType.Vacation, null));
        var id = (await response.Content.ReadFromJsonAsync<CalendarEventDto>())!.Id;
        if (isPublic)
            (await client.PutAsJsonAsync($"api/events/{id}/sharing", new SetTripVisibilityRequest(true))).EnsureSuccessStatusCode();
        return id;
    }

    private static async Task SetAsync(HttpClient client, PrivacyDto privacy) =>
        (await client.PutAsJsonAsync("api/me/privacy", privacy)).EnsureSuccessStatusCode();

    private static Task<HttpResponseMessage> AddAsync(HttpClient client, Guid trip, string person) =>
        client.PostAsJsonAsync($"api/events/{trip}/sharing/members", new AddTripMemberRequest(person, false));

    private static async Task<string[]> FeedAsync(HttpClient client, string query = "") =>
        [.. (await client.GetFromJsonAsync<FeedPageDto>($"api/feed{query}"))!.Trips.Select(t => t.Title)];

    private static async Task<ProfileDto> ProfileAsync(HttpClient client, string username) =>
        (await client.GetFromJsonAsync<ProfileDto>($"api/profiles/{username}"))!;

    [Fact]
    public async Task A_private_profile_hides_the_public_trips_everywhere()
    {
        await _ana.PutAsJsonAsync("api/me/profile", new UpdateProfileRequest("Ilhas", "PT"));
        var trip = await TripAsync(_ana, "Açores", isPublic: true);
        await TripAsync(_eva, "Roma", isPublic: true);
        await SetAsync(_ana, new(PrivateProfile: true));

        Assert.Equal(["Roma"], await FeedAsync(_rui));
        Assert.Empty(await FeedAsync(_rui, "?user=ana"));

        var profile = await ProfileAsync(_rui, "ana");
        Assert.Equal(("Ana", true, true), (profile.Name, profile.IsPrivate, profile.IsHidden));
        Assert.Equal((null, null, null, 0), (profile.Bio, profile.CountryCode, profile.MemberSince, profile.PublicTrips));

        // Nem com o endereço direto da viagem
        foreach (var url in new[] { "", "/plan", "/sharing", "/comments" })
            Assert.Equal(HttpStatusCode.NotFound, (await _rui.GetAsync($"api/events/{trip}{url}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _rui.PutAsync($"api/events/{trip}/like", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _rui.PostAsJsonAsync($"api/events/{trip}/comments", new AddTripCommentRequest("Olá"))).StatusCode);

        // A própria continua a ver tudo
        Assert.Equal(["Roma", "Açores"], await FeedAsync(_ana));
        var mine = await ProfileAsync(_ana, "ana");
        Assert.Equal(("Ilhas", 1, true, false), (mine.Bio, mine.PublicTrips, mine.IsPrivate, mine.IsHidden));

        await SetAsync(_ana, new());
        Assert.Equal(["Roma", "Açores"], await FeedAsync(_rui));
    }

    [Fact]
    public async Task People_i_added_to_a_trip_see_my_private_profile()
    {
        var open = await TripAsync(_ana, "Açores", isPublic: true);
        await SetAsync(_ana, new(PrivateProfile: true));
        var together = await TripAsync(_ana, "Juntos");
        (await AddAsync(_ana, together, "rui")).EnsureSuccessStatusCode();

        Assert.Equal(["Açores"], await FeedAsync(_rui));
        Assert.False((await ProfileAsync(_rui, "ana")).IsHidden);
        var sharing = (await _rui.GetFromJsonAsync<TripSharingDto>($"api/events/{open}/sharing"))!;
        Assert.Equal((TripRole.PublicViewer, true), (sharing.MyRole, sharing.OwnerIsPrivate));

        // Tirada da viagem, deixa de ver
        (await _ana.DeleteAsync($"api/events/{together}/sharing/members/rui")).EnsureSuccessStatusCode();
        Assert.Empty(await FeedAsync(_rui));
        Assert.True((await ProfileAsync(_rui, "ana")).IsHidden);
    }

    [Fact]
    public async Task Adding_someone_to_my_trip_does_not_open_their_private_profile()
    {
        await TripAsync(_ana, "Açores", isPublic: true);
        await SetAsync(_ana, new(PrivateProfile: true));

        (await AddAsync(_eva, await TripAsync(_eva, "Isco"), "ana")).EnsureSuccessStatusCode();

        Assert.True((await ProfileAsync(_eva, "ana")).IsHidden);
        Assert.Empty(await FeedAsync(_eva));
    }

    [Fact]
    public async Task Hidden_from_email_search_answers_like_an_email_without_an_account()
    {
        await SetAsync(_ana, new(HideFromEmailSearch: true));
        var trip = await TripAsync(_rui, "Roma");

        var hidden = await AddAsync(_rui, trip, "ana@example.com");
        var unknown = await AddAsync(_rui, trip, "ninguem@example.com");

        Assert.Equal(HttpStatusCode.BadRequest, hidden.StatusCode);
        Assert.Equal(await ErrorAsync(unknown), await ErrorAsync(hidden));
        Assert.Equal(HttpStatusCode.OK, (await AddAsync(_rui, trip, "ana")).StatusCode); // pelo nome continua a dar
    }

    [Fact]
    public async Task Only_people_i_added_first_can_add_me()
    {
        await SetAsync(_ana, new(OnlyTrustedCanAdd: true));
        (await AddAsync(_ana, await TripAsync(_ana, "Juntos"), "rui")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await AddAsync(_rui, await TripAsync(_rui, "Do Rui"), "ana")).StatusCode);
        var refused = await AddAsync(_eva, await TripAsync(_eva, "Da Eva"), "ana");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("só aceita convites", await ErrorAsync(refused));
    }

    [Fact]
    public async Task The_options_are_saved_and_go_in_the_export()
    {
        var chosen = new PrivacyDto(true, false, true);
        await SetAsync(_ana, chosen);

        Assert.Equal(chosen, (await _ana.GetFromJsonAsync<AccountDto>("api/me"))!.Privacy);
        Assert.Equal(new PrivacyDto(), (await _rui.GetFromJsonAsync<AccountDto>("api/me"))!.Privacy);
        Assert.Contains("\"onlyTrustedCanAdd\": true", await _ana.GetStringAsync("api/me/export"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.Browser().PutAsJsonAsync("api/me/privacy", chosen)).StatusCode);
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response)
    {
        using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return string.Join(" ", json.RootElement.GetProperty("errors").EnumerateObject().SelectMany(e => e.Value.EnumerateArray()).Select(e => e.GetString()));
    }
}
