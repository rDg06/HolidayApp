using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>Guardar publicações e viagens para ver mais tarde.</summary>
public sealed class SavedTests : IAsyncLifetime
{
    private readonly AppFactory _factory = new();
    private HttpClient _ana = default!;
    private HttpClient _rui = default!;

    public async Task InitializeAsync()
    {
        _ana = await _factory.SignedInAsync("ana@example.com", "Ana", "ana");
        _rui = await _factory.SignedInAsync("rui@example.com", "Rui", "rui");
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<Guid> TripAsync(HttpClient client, string title, bool isPublic = true)
    {
        var response = await client.PostAsJsonAsync("api/events",
            new SaveCalendarEventRequest(title, new DateOnly(2027, 8, 3), new DateOnly(2027, 8, 7), EventType.Vacation, null));
        var id = (await response.Content.ReadFromJsonAsync<CalendarEventDto>())!.Id;
        await VisibilityAsync(client, id, isPublic);
        return id;
    }

    private static async Task VisibilityAsync(HttpClient client, Guid trip, bool isPublic) =>
        (await client.PutAsJsonAsync($"api/events/{trip}/sharing", new SetTripVisibilityRequest(isPublic))).EnsureSuccessStatusCode();

    private static async Task<Guid> PostAsync(HttpClient client, string caption)
    {
        var content = new ByteArrayContent(TestImages.Encode(100, 100));
        content.Headers.ContentType = new("application/octet-stream");
        var photo = (await (await client.PostAsync("api/posts/photos", content)).Content.ReadFromJsonAsync<PhotoDto>())!;
        var response = await client.PostAsJsonAsync("api/posts", new CreatePostRequest(caption, null, [photo.Id]));
        return (await response.Content.ReadFromJsonAsync<PostDto>())!.Id;
    }

    private static async Task<HttpStatusCode> SaveAsync(HttpClient client, string what) => (await client.PutAsync($"api/{what}/save", null)).StatusCode;

    private static async Task<string[]> SavedAsync(HttpClient client, int skip = 0) =>
        [.. (await client.GetFromJsonAsync<FeedPageDto>($"api/saved?skip={skip}"))!.Items.Select(i => i.Trip?.Title ?? i.Post?.Caption ?? "")];

    [Fact]
    public async Task Shows_what_i_saved_newest_save_first_and_only_to_me()
    {
        var post = await PostAsync(_ana, "Praia");
        var trip = await TripAsync(_ana, "Açores");
        await TripAsync(_ana, "Roma");

        Assert.Equal(HttpStatusCode.NoContent, await SaveAsync(_rui, $"events/{trip}"));
        Assert.Equal(HttpStatusCode.NoContent, await SaveAsync(_rui, $"posts/{post}"));
        Assert.Equal(HttpStatusCode.NoContent, await SaveAsync(_rui, $"events/{trip}")); // repetir não muda a ordem

        Assert.Equal(["Praia", "Açores"], await SavedAsync(_rui));
        Assert.Equal(["Açores"], await SavedAsync(_rui, skip: 1));
        Assert.Empty(await SavedAsync(_ana));

        static async Task<string> Marks(HttpClient client) =>
            string.Join(" ", (await client.GetFromJsonAsync<FeedPageDto>("api/feed"))!.Items.Select(i => i.Trip?.SavedByMe ?? i.Post!.SavedByMe));
        Assert.Equal("False True True", await Marks(_rui)); // Roma, Açores, Praia
        Assert.Equal("False False False", await Marks(_ana));

        await _rui.DeleteAsync($"api/events/{trip}/save");
        await _rui.DeleteAsync($"api/posts/{post}/save");
        Assert.Empty(await SavedAsync(_rui));
    }

    [Fact]
    public async Task What_i_can_no_longer_see_leaves_the_list()
    {
        var trip = await TripAsync(_ana, "Açores");
        var post = await PostAsync(_ana, "Praia");
        await SaveAsync(_rui, $"events/{trip}");
        await SaveAsync(_rui, $"posts/{post}");

        await VisibilityAsync(_ana, trip, false);
        Assert.Equal(["Praia"], await SavedAsync(_rui));

        await _ana.PutAsJsonAsync("api/me/privacy", new PrivacyDto(PrivateProfile: true));
        Assert.Empty(await SavedAsync(_rui));

        // Volta a aparecer se voltar a ser visível
        await _ana.PutAsJsonAsync("api/me/privacy", new PrivacyDto());
        await VisibilityAsync(_ana, trip, true);
        Assert.Equal(["Praia", "Açores"], await SavedAsync(_rui));

        (await _ana.DeleteAsync($"api/posts/{post}")).EnsureSuccessStatusCode();
        (await _ana.DeleteAsync($"api/events/{trip}")).EnsureSuccessStatusCode();
        Assert.Empty(await SavedAsync(_rui));
        Assert.Equal(0, await _factory.WithDbAsync(db => db.SavedPosts.CountAsync()));
        Assert.Equal(0, await _factory.WithDbAsync(db => db.SavedTrips.CountAsync()));
    }

    [Fact]
    public async Task Cannot_save_what_i_cannot_see()
    {
        var trip = await TripAsync(_ana, "Segredo", isPublic: false);

        Assert.Equal(HttpStatusCode.NotFound, await SaveAsync(_rui, $"events/{trip}"));
        Assert.Equal(HttpStatusCode.NotFound, await SaveAsync(_rui, $"posts/{Guid.NewGuid()}"));
        Assert.Equal(HttpStatusCode.Unauthorized, await SaveAsync(_factory.Browser(), $"events/{trip}"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.Browser().GetAsync("api/saved")).StatusCode);

        // Uma viagem privada em que participo, sim
        await _ana.PostAsJsonAsync($"api/events/{trip}/sharing/members", new AddTripMemberRequest("rui", false));
        Assert.Equal(HttpStatusCode.NoContent, await SaveAsync(_rui, $"events/{trip}"));
        Assert.Equal(["Segredo"], await SavedAsync(_rui));
    }

    [Fact]
    public async Task Saving_twice_at_once_keeps_one_and_the_export_and_account_deletion_include_it()
    {
        var trip = await TripAsync(_ana, "Açores");
        var post = await PostAsync(_ana, "Praia");

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => SaveAsync(_rui, i % 2 == 0 ? $"events/{trip}" : $"posts/{post}")));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.NoContent, r));
        Assert.Equal(2, (await SavedAsync(_rui)).Length);

        var export = System.Text.Json.JsonDocument.Parse(await _rui.GetStringAsync("api/me/export")).RootElement;
        Assert.Contains(trip.ToString(), export.GetProperty("savedTrips").GetRawText());
        Assert.Contains(post.ToString(), export.GetProperty("savedPosts").GetRawText());

        (await _rui.DeleteAsync("api/me")).EnsureSuccessStatusCode();
        Assert.Equal(0, await _factory.WithDbAsync(db => db.SavedTrips.CountAsync()));
        Assert.Single((await _ana.GetFromJsonAsync<FeedPageDto>("api/feed"))!.Trips);
    }
}
