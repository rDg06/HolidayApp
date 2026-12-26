using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Triply.Web.Client.Pages;
using Triply.Web.Client.Services;

namespace Triply.UnitTests;

/// <summary>Seguir pessoas, os pedidos e o feed de quem sigo.</summary>
public sealed class FollowTests : BunitContext
{
    private readonly FakeApi _api = new(Guid.NewGuid()) { Me = new AccountDto("Ana", "ana@example.com", "ana") };

    public FollowTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./js/plan-map.js").Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICalendarApi>(_api);
        _api.Profiles["ana"] = new("ana", "Ana", null, null, new(2026, 11, 1), 0, true);
        _api.Profiles["rui"] = new("rui", "Rui", null, null, new(2026, 12, 25), 1, false);
        _api.Profiles["eva"] = new("eva", "Eva", null, null, null, 0, false, IsPrivate: true, IsHidden: true);
    }

    private static FeedTripDto Trip(string title, string owner) => new(Guid.NewGuid(), title, new(2027, 6, 1), new(2027, 6, 8), null,
        new PersonDto(owner, owner), false, DateTime.UtcNow, [], 0, false, 0, []);

    private IRenderedComponent<Profile> OpenProfile(string username)
    {
        var cut = Render<Profile>(p => p.Add(x => x.Username, username));
        cut.WaitForElement(".profile-card");
        return cut;
    }

    private IRenderedComponent<Follows> OpenList(string username, string list = "followers") =>
        Render<Follows>(p => p.Add(x => x.Username, username).Add(x => x.List, list));

    private static string[] Names(IRenderedComponent<Follows> cut, string label) =>
        [.. cut.FindAll($"ul[aria-label='{label}'] strong").Select(n => n.TextContent)];

    [Fact]
    public void Follows_at_once_and_asks_before_unfollowing()
    {
        var cut = OpenProfile("rui");

        cut.Find(".follow button").Click();
        Assert.Contains("A seguir", cut.Find(".follow button").TextContent);
        Assert.Contains("1 seguidor", cut.Find(".profile-facts").TextContent);

        cut.Find(".follow button").Click();
        Assert.Contains("Confirmar", cut.Find(".follow button").TextContent);
        Assert.Contains("rui", _api.Following);

        cut.Find(".follow button").Click();
        Assert.Equal("Seguir", cut.Find(".follow button").TextContent);
        Assert.Empty(_api.Following);
    }

    [Fact]
    public void A_private_profile_gets_a_request_that_can_be_cancelled()
    {
        var cut = OpenProfile("eva");
        Assert.Equal("Pedir para seguir", cut.Find(".follow button").TextContent);

        cut.Find(".follow button").Click();
        Assert.Equal("Cancelar pedido", cut.Find(".follow button").TextContent);
        Assert.Contains("O teu pedido foi enviado", cut.Find(".empty-state").TextContent);

        cut.Find(".follow button").Click();
        Assert.Equal("Pedir para seguir", cut.Find(".follow button").TextContent);
    }

    [Fact]
    public void Says_why_it_could_not_follow_and_my_profile_has_no_button()
    {
        _api.FollowError = "Confirma primeiro o teu email.";
        var cut = OpenProfile("rui");
        cut.Find(".follow button").Click();

        Assert.Equal(_api.FollowError, cut.Find(".follow .form-errors").TextContent);
        Assert.Equal("Seguir", cut.Find(".follow button").TextContent);
        Assert.Empty(OpenProfile("ana").FindAll(".follow"));
    }

    [Fact]
    public void Accepts_and_declines_requests()
    {
        _api.Me = _api.Me! with { FollowRequests = 2 };
        _api.FollowRequests.AddRange([new("rui", "Rui"), new("eva", "Eva")]);
        var cut = OpenList("ana");
        cut.WaitForAssertion(() => Assert.Equal(["Rui", "Eva"], Names(cut, "Pedidos para te seguir")));

        cut.FindAll("button").First(b => b.TextContent == "Aceitar").Click();
        cut.WaitForAssertion(() => Assert.Equal(["Rui"], Names(cut, "Seguidores")));
        Assert.Equal(["Eva"], Names(cut, "Pedidos para te seguir"));

        cut.FindAll("button").First(b => b.TextContent == "Recusar").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".follow-requests")));
        Assert.Equal(["Rui"], Names(cut, "Seguidores"));
    }

    [Fact]
    public void Removing_a_follower_asks_first()
    {
        _api.Followers.Add(new("rui", "Rui"));
        var cut = OpenList("ana");
        cut.WaitForElement(".people-actions button").Click();
        Assert.Single(_api.Followers);

        cut.Find(".people-actions button").Click();
        cut.WaitForAssertion(() => Assert.Contains("Ainda sem seguidores", cut.Markup));
        Assert.Empty(_api.Followers);
    }

    [Fact]
    public void Long_lists_load_more_and_others_followers_cannot_be_removed()
    {
        _api.Followers.AddRange([new("a", "A"), new("b", "B"), new("c", "C")]);
        var cut = OpenList("rui");
        cut.WaitForElement(".people-more").Click();

        cut.WaitForAssertion(() => Assert.Equal(["A", "B", "C"], Names(cut, "Seguidores")));
        Assert.Empty(cut.FindAll(".people-more"));
        Assert.Empty(cut.FindAll(".people-actions"));
    }

    [Fact]
    public void A_private_profile_does_not_show_its_lists()
    {
        var cut = OpenList("eva", "following");

        Assert.Contains("Este perfil é privado", cut.WaitForElement(".empty-state").TextContent);
    }

    [Fact]
    public void The_feed_can_show_only_who_i_follow_and_tells_about_requests()
    {
        _api.Me = _api.Me! with { FollowRequests = 1 };
        _api.Following.Add("rui");
        _api.FeedTrips.AddRange([Trip("Açores", "rui"), Trip("Roma", "eva")]);
        var cut = Render<Feed>();
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindAll(".feed-post").Count));
        Assert.Equal("profile/ana/followers", cut.Find(".feed-requests").GetAttribute("href"));

        Services.GetRequiredService<NavigationManager>().NavigateTo("feed?view=following");

        cut.WaitForAssertion(() => Assert.Equal(["Açores"], cut.FindAll(".post-title").Select(t => t.TextContent)));
        Assert.Equal("Quem sigo", cut.Find(".feed-view[aria-current]").TextContent);
    }
}
