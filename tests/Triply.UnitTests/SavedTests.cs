using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Triply.Web.Client.Pages;
using Triply.Web.Client.Services;

namespace Triply.UnitTests;

/// <summary>Guardar publicações e viagens, e a vista "Guardados".</summary>
public sealed class SavedTests : BunitContext
{
    private readonly FakeApi _api = new(Guid.NewGuid()) { Me = new AccountDto("Ana", "ana@example.com", "ana") };

    public SavedTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.SetupModule("./js/plan-map.js").Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICalendarApi>(_api);
        _api.FeedTrips.Add(new(Guid.NewGuid(), "Açores", new(2027, 6, 1), new(2027, 6, 8), null, new("rui", "Rui"), false, DateTime.UtcNow, [], 0, false, 0, []));
        _api.Posts.Add(new(Guid.NewGuid(), new("rui", "Rui"), false, "Que dia!", [new(Guid.NewGuid(), "/1.webp", "/1-s.webp", 1600, 1200)],
            null, DateTime.UtcNow, 0, false, 0, []));
    }

    private IRenderedComponent<Feed> OpenSaved()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("feed?view=saved");
        return Render<Feed>();
    }

    [Fact]
    public void Saves_posts_and_trips_from_the_feed()
    {
        var cut = Render<Feed>();
        cut.WaitForElement(".post-save");

        cut.Find(".photo-post .post-save").Click();
        cut.Find(".feed-post .post-save").Click();

        Assert.Equal([(FeedKind.Trip, _api.FeedTrips[0].Id), (FeedKind.Post, _api.Posts[0].Id)], _api.Saved);
        Assert.All(cut.FindAll(".post-save"), b => Assert.Equal("true", b.GetAttribute("aria-pressed")));

        // No feed, deixar de guardar não tira a publicação
        cut.Find(".photo-post .post-save").Click();
        Assert.Equal("false", cut.Find(".photo-post .post-save").GetAttribute("aria-pressed"));
        Assert.Single(_api.Saved);
    }

    [Fact]
    public void The_saved_view_shows_only_what_i_saved_and_unsaving_takes_it_out()
    {
        _api.Saved.Add((FeedKind.Post, _api.Posts[0].Id));
        var cut = OpenSaved();
        cut.WaitForElement(".photo-post");
        Assert.Empty(cut.FindAll(".feed-post"));
        Assert.Equal("Guardados", cut.Find(".feed-view[aria-current]").TextContent);

        cut.Find(".post-save").Click();

        cut.WaitForAssertion(() => Assert.Contains("Ainda não guardaste nada", cut.Find(".empty-state").TextContent));
        Assert.Empty(_api.Saved);
    }

    [Fact]
    public void Unsaving_the_last_one_shown_loads_the_older_ones()
    {
        _api.FeedPageSize = 1;
        _api.Saved.AddRange([(FeedKind.Post, _api.Posts[0].Id), (FeedKind.Trip, _api.FeedTrips[0].Id)]);
        var cut = OpenSaved();
        cut.WaitForElement(".photo-post .post-save").Click();

        cut.WaitForAssertion(() => Assert.Equal("Açores", cut.Find(".post-title").TextContent));
        Assert.Empty(cut.FindAll(".photo-post"));
    }

    [Fact]
    public void A_save_the_server_refuses_goes_back()
    {
        _api.FailSaves = true;
        var cut = Render<Feed>();
        cut.WaitForElement(".post-save").Click();

        Assert.Equal("false", cut.Find(".post-save").GetAttribute("aria-pressed"));
        Assert.Contains("Sem ligação", cut.Find(".form-errors").TextContent);
    }
}
