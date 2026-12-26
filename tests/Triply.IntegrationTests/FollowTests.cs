using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Triply.Application;

namespace Triply.IntegrationTests;

/// <summary>Seguir pessoas: perfis públicos, pedidos nos privados, listas e o feed de quem sigo.</summary>
public sealed class FollowTests : IAsyncLifetime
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

    private static async Task<Guid> PublicTripAsync(HttpClient client, string title)
    {
        var response = await client.PostAsJsonAsync("api/events",
            new SaveCalendarEventRequest(title, new DateOnly(2027, 8, 3), new DateOnly(2027, 8, 7), EventType.Vacation, null));
        var id = (await response.Content.ReadFromJsonAsync<CalendarEventDto>())!.Id;
        (await client.PutAsJsonAsync($"api/events/{id}/sharing", new SetTripVisibilityRequest(true))).EnsureSuccessStatusCode();
        return id;
    }

    private static async Task PrivacyAsync(HttpClient client, PrivacyDto privacy) =>
        (await client.PutAsJsonAsync("api/me/privacy", privacy)).EnsureSuccessStatusCode();

    private static async Task<FollowState> FollowAsync(HttpClient client, string username)
    {
        var response = await client.PutAsync($"api/profiles/{username}/follow", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<FollowDto>())!.State;
    }

    private static async Task<string[]> PeopleAsync(HttpClient client, string url) =>
        [.. (await client.GetFromJsonAsync<PeoplePageDto>(url))!.People.Select(p => p.Username)];

    private static async Task<string[]> FeedAsync(HttpClient client, string query = "") =>
        [.. (await client.GetFromJsonAsync<FeedPageDto>($"api/feed{query}"))!.Trips.Select(t => t.Title)];

    private static async Task<ProfileDto> ProfileAsync(HttpClient client, string username) =>
        (await client.GetFromJsonAsync<ProfileDto>($"api/profiles/{username}"))!;

    private static async Task<int> RequestsAsync(HttpClient client) => (await client.GetFromJsonAsync<AccountDto>("api/me"))!.FollowRequests;

    [Fact]
    public async Task Following_a_public_profile_is_immediate()
    {
        Assert.Equal(FollowState.Following, await FollowAsync(_rui, "ana"));
        Assert.Equal(FollowState.Following, await FollowAsync(_rui, "ANA")); // repetir não muda nada
        await FollowAsync(_eva, "ana");

        var seen = await ProfileAsync(_rui, "ana");
        Assert.Equal((2, 0, FollowState.Following), (seen.Followers, seen.Following, seen.Follow));
        Assert.Equal((0, 1, FollowState.None), await ProfileAsync(_ana, "rui") is var r ? (r.Followers, r.Following, r.Follow) : default);
        Assert.Equal(["eva", "rui"], await PeopleAsync(_rui, "api/profiles/ana/followers"));
        Assert.Equal(["ana"], await PeopleAsync(_ana, "api/profiles/rui/following"));
        Assert.Equal(["rui"], await PeopleAsync(_rui, "api/profiles/ana/followers?skip=1"));

        var undone = await (await _rui.DeleteAsync("api/profiles/ana/follow")).Content.ReadFromJsonAsync<FollowDto>();
        Assert.Equal(FollowState.None, undone!.State);
        Assert.Equal(["eva"], await PeopleAsync(_rui, "api/profiles/ana/followers"));
    }

    [Fact]
    public async Task The_feed_can_show_only_who_i_follow()
    {
        await PublicTripAsync(_ana, "Açores");
        await PublicTripAsync(_eva, "Roma");
        await PublicTripAsync(_rui, "Minha");
        await FollowAsync(_rui, "ana");

        Assert.Equal(["Açores"], await FeedAsync(_rui, "?following=true"));
        Assert.Equal(["Minha", "Roma", "Açores"], await FeedAsync(_rui));
        Assert.Empty(await FeedAsync(_ana, "?following=true"));
    }

    [Fact]
    public async Task A_private_profile_only_opens_after_accepting()
    {
        var trip = await PublicTripAsync(_ana, "Açores");
        await PrivacyAsync(_ana, new(PrivateProfile: true));

        Assert.Equal(FollowState.Requested, await FollowAsync(_rui, "ana"));

        var waiting = await ProfileAsync(_rui, "ana");
        Assert.Equal((true, FollowState.Requested, 0), (waiting.IsHidden, waiting.Follow, waiting.Followers));
        Assert.Empty(await FeedAsync(_rui));
        Assert.Empty(await FeedAsync(_rui, "?following=true"));
        foreach (var url in new[] { $"api/events/{trip}", "api/profiles/ana/followers", "api/profiles/ana/following" })
            Assert.Equal(HttpStatusCode.NotFound, (await _rui.GetAsync(url)).StatusCode);

        // Um pedido não conta como seguidor
        Assert.Equal(1, await RequestsAsync(_ana));
        Assert.Equal(["rui"], await PeopleAsync(_ana, "api/me/follow-requests"));
        Assert.Empty(await PeopleAsync(_ana, "api/profiles/ana/followers"));
        Assert.Equal(0, (await ProfileAsync(_ana, "rui")).Following);

        Assert.Equal(HttpStatusCode.NoContent, (await _ana.PutAsync("api/me/followers/rui", null)).StatusCode);

        Assert.Equal((false, FollowState.Following, 1), await ProfileAsync(_rui, "ana") is var p ? (p.IsHidden, p.Follow, p.Followers) : default);
        Assert.Equal(["Açores"], await FeedAsync(_rui, "?following=true"));
        Assert.Equal(HttpStatusCode.OK, (await _rui.GetAsync($"api/events/{trip}")).StatusCode);
        Assert.Equal(0, await RequestsAsync(_ana));
        Assert.Empty(await FeedAsync(_eva));

        // Tirado dos seguidores, deixa de ver
        Assert.Equal(HttpStatusCode.NoContent, (await _ana.DeleteAsync("api/me/followers/rui")).StatusCode);
        Assert.True((await ProfileAsync(_rui, "ana")).IsHidden);
        Assert.Empty(await FeedAsync(_rui));
    }

    [Fact]
    public async Task Only_the_owner_answers_and_a_declined_request_is_gone()
    {
        await PrivacyAsync(_ana, new(PrivateProfile: true));
        await FollowAsync(_rui, "ana");

        // Ninguém se aceita a si próprio, nem aceita pelos outros
        Assert.Equal(HttpStatusCode.NotFound, (await _rui.PutAsync("api/me/followers/ana", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _rui.PutAsync("api/me/followers/rui", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _eva.PutAsync("api/me/followers/rui", null)).StatusCode);
        Assert.Equal(1, await RequestsAsync(_ana));

        Assert.Equal(HttpStatusCode.NoContent, (await _ana.DeleteAsync("api/me/followers/rui")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _ana.PutAsync("api/me/followers/rui", null)).StatusCode);
        Assert.Equal(FollowState.None, (await ProfileAsync(_rui, "ana")).Follow);

        // Quem pediu também pode desistir
        await FollowAsync(_rui, "ana");
        (await _rui.DeleteAsync("api/profiles/ana/follow")).EnsureSuccessStatusCode();
        Assert.Equal(0, await RequestsAsync(_ana));
    }

    [Fact]
    public async Task Changing_the_privacy_keeps_followers_and_accepts_waiting_requests()
    {
        await FollowAsync(_rui, "ana");
        await PrivacyAsync(_ana, new(PrivateProfile: true));
        Assert.False((await ProfileAsync(_rui, "ana")).IsHidden); // já seguia

        await FollowAsync(_eva, "ana");
        await PrivacyAsync(_ana, new(PrivateProfile: true, HideFromEmailSearch: true));
        Assert.Equal(1, await RequestsAsync(_ana)); // continua privado: o pedido continua à espera

        await PrivacyAsync(_ana, new());
        Assert.Equal(0, await RequestsAsync(_ana));
        Assert.Equal(["eva", "rui"], await PeopleAsync(_ana, "api/profiles/ana/followers"));
    }

    [Fact]
    public async Task Following_does_not_let_me_add_people_to_trips()
    {
        await PrivacyAsync(_ana, new(OnlyTrustedCanAdd: true));
        await FollowAsync(_rui, "ana");
        var trip = await PublicTripAsync(_rui, "Do Rui");

        var refused = await _rui.PostAsJsonAsync($"api/events/{trip}/sharing/members", new AddTripMemberRequest("ana", false));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task Refuses_what_makes_no_sense()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _ana.PutAsync("api/profiles/ana/follow", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _ana.PutAsync("api/profiles/nobody/follow", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _ana.GetAsync("api/profiles/nobody/followers")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.Browser().PutAsync("api/profiles/ana/follow", null)).StatusCode);

        var unconfirmed = await _factory.SignedInAsync("novo@example.com", "Novo", confirmed: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await unconfirmed.PutAsync("api/profiles/ana/follow", null)).StatusCode);
    }

    [Fact]
    public async Task Following_twice_at_once_counts_once()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _rui.PutAsync("api/profiles/ana/follow", null)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, (await ProfileAsync(_rui, "ana")).Followers);
    }

    [Fact]
    public async Task The_export_has_the_follows_and_deleting_the_account_removes_them()
    {
        await FollowAsync(_rui, "ana");
        await FollowAsync(_ana, "eva");
        var export = System.Text.Json.JsonDocument.Parse(await _ana.GetStringAsync("api/me/export")).RootElement;
        Assert.Contains("eva", export.GetProperty("following").GetRawText());
        Assert.Contains("rui", export.GetProperty("followers").GetRawText());

        (await _ana.DeleteAsync("api/me")).EnsureSuccessStatusCode();

        Assert.Equal(0, await _factory.WithDbAsync(db => db.Follows.CountAsync()));
        Assert.Equal(0, (await ProfileAsync(_rui, "rui")).Following);
    }
}
