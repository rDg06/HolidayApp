using System.Net;
using System.Net.Http.Json;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>A fotografia de capa das viagens: quem a muda, quem a vê e quando são apagados os ficheiros.</summary>
public sealed class TripCoverTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new();
    private HttpClient _ana = default!;
    private HttpClient _rui = default!;
    private Guid _trip;

    public async Task InitializeAsync()
    {
        _ana = await _factory.SignedInAsync("ana@example.com", "Ana", "ana");
        _rui = await _factory.SignedInAsync("rui@example.com", "Rui", "rui");
        var created = await _ana.PostAsJsonAsync("api/trips", new SaveTripRequest("Açores", new(2027, 8, 2), new(2027, 8, 6)));
        _trip = (await created.Content.ReadFromJsonAsync<TripDto>())!.Id;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[]? file = null) =>
        client.PutAsync($"api/trips/{_trip}/cover", new ByteArrayContent(file ?? TestImages.Encode(800, 600)));

    private async Task<CoverDto> CoverAsync()
    {
        var response = await UploadAsync(_ana);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TripDto>())!.Cover!;
    }

    private async Task PublishAsync(bool isPublic = true) =>
        (await _ana.PutAsJsonAsync($"api/trips/{_trip}/sharing", new SetTripVisibilityRequest(isPublic))).EnsureSuccessStatusCode();

    private async Task AddRuiAsync(bool canEdit) =>
        (await _ana.PostAsJsonAsync($"api/trips/{_trip}/sharing/members", new AddTripMemberRequest("rui", canEdit))).EnsureSuccessStatusCode();

    private string[] StoredFiles() =>
        Directory.Exists(_factory.StoragePath) ? Directory.GetFiles(_factory.StoragePath, "*", SearchOption.AllDirectories) : [];

    [Fact]
    public async Task The_landscape_is_automatic_until_someone_who_can_edit_chooses_one()
    {
        async Task<VacationSummaryDto> Card(HttpClient client) =>
            (await client.GetFromJsonAsync<List<VacationSummaryDto>>("api/trips"))!.Single(t => t.Id == _trip);
        Task<HttpResponseMessage> Choose(HttpClient client, Landscape? landscape) =>
            client.PutAsJsonAsync($"api/trips/{_trip}/landscape", new SetLandscapeRequest(landscape));

        await _ana.PutAsJsonAsync($"api/trips/{_trip}", new SaveTripRequest("Verão", new(2027, 8, 2), new(2027, 8, 6), "Açores"));
        Assert.Equal(Landscape.Island, (await Card(_ana)).Landscape);

        Assert.Equal(HttpStatusCode.NotFound, (await Choose(_rui, Landscape.Snow)).StatusCode);
        await AddRuiAsync(canEdit: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await Choose(_rui, Landscape.Snow)).StatusCode);

        var version = (await _ana.GetFromJsonAsync<TripDto>($"api/trips/{_trip}"))!.Version;
        var chosen = await (await Choose(_ana, Landscape.Forest)).Content.ReadFromJsonAsync<TripDto>();
        Assert.Equal((Landscape.Forest, version), (chosen!.Landscape, chosen.Version)); // não estraga detalhes abertos
        Assert.Equal(Landscape.Forest, (await Card(_rui)).Landscape);

        Assert.Equal(HttpStatusCode.BadRequest, (await _ana.PutAsJsonAsync($"api/trips/{_trip}/landscape", new { landscape = 99 })).StatusCode);

        await PublishAsync();
        var feed = await _rui.GetFromJsonAsync<FeedPageDto>("api/feed");
        Assert.Equal(Landscape.Forest, feed!.Items.Single().Trip!.Landscape);

        (await Choose(_ana, null)).EnsureSuccessStatusCode();
        Assert.Equal(Landscape.Island, (await Card(_ana)).Landscape);
    }

    [Fact]
    public async Task Only_who_can_see_the_trip_can_open_the_cover()
    {
        var cover = await CoverAsync();

        Assert.Equal("image/webp", (await _ana.GetAsync(cover.Url)).Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.OK, (await _ana.GetAsync(cover.ThumbnailUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _rui.GetAsync(cover.Url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _rui.GetAsync(cover.ThumbnailUrl)).StatusCode);

        await PublishAsync();
        Assert.Equal(HttpStatusCode.OK, (await _rui.GetAsync(cover.Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.Browser().GetAsync(cover.Url)).StatusCode);

        await PublishAsync(false);
        Assert.Equal(HttpStatusCode.NotFound, (await _rui.GetAsync(cover.Url)).StatusCode);
    }

    [Fact]
    public async Task Shows_on_the_trip_the_list_the_feed_and_the_export()
    {
        var cover = await CoverAsync();
        await PublishAsync();

        Assert.Equal(cover, (await _rui.GetFromJsonAsync<TripDto>($"api/trips/{_trip}"))!.Cover);
        Assert.Equal(cover, Assert.Single((await _ana.GetFromJsonAsync<List<VacationSummaryDto>>("api/trips"))!).Cover);
        Assert.Equal(cover, Assert.Single((await _rui.GetFromJsonAsync<FeedPageDto>("api/feed"))!.Trips).Cover);
        Assert.Contains(cover.Url, await _ana.GetStringAsync("api/me/export"));
    }

    [Fact]
    public async Task Editors_can_change_it_but_viewers_and_strangers_cannot()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await UploadAsync(_rui)).StatusCode);

        await AddRuiAsync(canEdit: false);
        await CoverAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(_rui)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _rui.DeleteAsync($"api/trips/{_trip}/cover")).StatusCode);

        (await _ana.PutAsJsonAsync($"api/trips/{_trip}/sharing/members/rui", new SetTripMemberRequest(true))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await UploadAsync(_rui)).StatusCode);
    }

    [Fact]
    public async Task Changing_and_removing_it_deletes_the_files_and_keeps_the_version()
    {
        var first = await CoverAsync();
        var second = await CoverAsync();

        Assert.NotEqual(first, second);
        Assert.Equal(2, StoredFiles().Length); // a grande e a pequena
        Assert.Equal(HttpStatusCode.NotFound, (await _ana.GetAsync(first.Url)).StatusCode);

        var removed = await (await _ana.DeleteAsync($"api/trips/{_trip}/cover")).Content.ReadFromJsonAsync<TripDto>();
        Assert.Null(removed!.Cover);
        Assert.Equal(0, removed.Version); // os detalhes abertos noutro lado continuam certos
        Assert.Empty(StoredFiles());
        Assert.Equal(HttpStatusCode.OK, (await _ana.DeleteAsync($"api/trips/{_trip}/cover")).StatusCode); // repetir não falha
    }

    [Fact]
    public async Task Changes_at_the_same_time_leave_no_forgotten_files()
    {
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => UploadAsync(_ana)));

        var cover = (await _ana.GetFromJsonAsync<TripDto>($"api/trips/{_trip}"))!.Cover!;
        Assert.Equal(2, StoredFiles().Length);
        Assert.Equal(HttpStatusCode.OK, (await _ana.GetAsync(cover.Url)).StatusCode);
    }

    [Theory]
    [InlineData("api/trips/{0}")]
    [InlineData("api/events/{0}")] // apagar a partir do calendário
    [InlineData("api/me")]
    public async Task Deleting_the_trip_or_the_account_deletes_the_files(string url)
    {
        await CoverAsync();

        (await _ana.DeleteAsync(string.Format(url, _trip))).EnsureSuccessStatusCode();

        Assert.Empty(StoredFiles());
    }

    [Fact]
    public async Task Refused_files_leave_the_current_cover_alone()
    {
        var cover = await CoverAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(_ana, "não é uma imagem"u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await UploadAsync(_ana, new byte[10 * 1024 * 1024 + 1])).StatusCode);

        Assert.Equal(cover, (await _ana.GetFromJsonAsync<TripDto>($"api/trips/{_trip}"))!.Cover);
        Assert.Equal(2, StoredFiles().Length);
    }

    [Fact]
    public async Task On_a_public_trip_only_people_with_a_confirmed_email_can_change_it()
    {
        var eva = await _factory.SignedInAsync("eva@example.com", "Eva", "eva", confirmed: false);
        (await _ana.PostAsJsonAsync($"api/trips/{_trip}/sharing/members", new AddTripMemberRequest("eva", true))).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await UploadAsync(eva)).StatusCode);
        await PublishAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(eva)).StatusCode);
    }

    [Fact]
    public async Task A_trip_with_a_cover_cannot_become_another_kind_of_entry()
    {
        await CoverAsync();

        var response = await _ana.PutAsJsonAsync($"api/events/{_trip}",
            new SaveCalendarEventRequest("Açores", new(2027, 8, 2), new(2027, 8, 6), EventType.Personal, null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(2, StoredFiles().Length);
    }
}
