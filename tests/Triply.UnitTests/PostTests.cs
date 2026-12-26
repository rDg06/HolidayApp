using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Triply.Web.Client.Pages;
using Triply.Web.Client.Services;

namespace Triply.UnitTests;

/// <summary>Publicar fotografias e vê-las no feed.</summary>
public sealed class PostTests : BunitContext
{
    private static readonly Guid TripId = Guid.NewGuid();
    private readonly FakeApi _api = new(TripId) { Me = new AccountDto("Ana", "ana@example.com", "ana") };

    public PostTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICalendarApi>(_api);
    }

    private static PostDto Post(int photos, bool isMine = false, PostTripDto? trip = null) => new(
        Guid.NewGuid(), isMine ? new PersonDto("ana", "Ana") : new PersonDto("rui", "Rui"), isMine, "Que dia!",
        [.. Enumerable.Range(1, photos).Select(i => new PhotoDto(Guid.NewGuid(), $"/{i}.webp", $"/{i}-s.webp", 1600, 1200))],
        trip, DateTime.UtcNow, 2, false, 0, []);

    private static InputFileContent[] Files(int count) =>
        [.. Enumerable.Range(1, count).Select(i => InputFileContent.CreateFromBinary([1], $"{i}.jpg", contentType: "image/jpeg"))];

    private static string[] Shown(IRenderedComponent<NewPost> cut) =>
        [.. cut.FindAll(".photo-grid img").Select(i => i.GetAttribute("src")!)];

    [Fact]
    public void The_feed_shows_the_photos_the_caption_and_the_trip()
    {
        var trip = new PostTripDto(Guid.NewGuid(), "Açores", false);
        _api.Posts.Add(Post(2, trip: trip));

        var cut = Render<Feed>();
        var post = cut.WaitForElement(".photo-post");

        Assert.Equal(["/1.webp", "/2.webp"], cut.FindAll(".photo-slide img").Select(i => i.GetAttribute("src")));
        Assert.Contains("/1-s.webp 640w, /1.webp 1600w", post.InnerHtml);
        Assert.Contains("Que dia!", post.TextContent);
        Assert.Equal($"trips/{trip.Id}?from=feed", post.QuerySelector(".photo-trip")!.GetAttribute("href"));
        Assert.Equal($"posts/{_api.Posts[0].Id}", post.QuerySelector(".post-when")!.GetAttribute("href"));
        Assert.Single(cut.FindAll(".photo-move.next"));
        Assert.Single(cut.FindAll(".photo-move.previous"));
        Assert.Empty(cut.FindAll(".photo-delete"));
    }

    [Fact]
    public void Likes_and_comments_go_to_the_post()
    {
        var post = Post(1);
        _api.Posts.Add(post);
        var cut = Render<Feed>();
        cut.WaitForElement(".post-like").Click();

        Assert.Equal((post.Id, true), _api.LastLike);
        Assert.Equal("3 gostos", cut.Find(".post-count").TextContent);

        cut.Find(".comment-form input").Input("Linda");
        cut.Find(".comment-form").Submit();
        Assert.Single(_api.Comments[post.Id]);
    }

    [Fact]
    public void Deleting_my_post_asks_first_and_takes_it_off_the_feed()
    {
        _api.Posts.Add(Post(1, isMine: true));
        var cut = Render<Feed>();
        cut.WaitForElement(".photo-delete").Click();

        Assert.Single(_api.Posts);
        Assert.Contains("Confirmar", cut.Find(".photo-delete").TextContent);

        cut.Find(".photo-delete").Click();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".photo-post")));
        Assert.Empty(_api.Posts);
    }

    [Fact]
    public void Publishes_the_photos_in_the_order_i_leave_them()
    {
        var cut = Render<NewPost>();
        Assert.True(cut.Find(".new-post-save").HasAttribute("disabled"));

        cut.FindComponent<InputFile>().UploadFiles(Files(3));
        cut.WaitForAssertion(() => Assert.Equal(["/p1-s.webp", "/p2-s.webp", "/p3-s.webp"], Shown(cut)));

        cut.Find("[aria-label='Pôr a fotografia 3 mais cedo']").Click();
        cut.Find("[aria-label='Tirar a fotografia 1']").Click();
        Assert.Equal(["/p3-s.webp", "/p2-s.webp"], Shown(cut));
        Assert.Single(_api.DeletedDrafts);

        cut.Find("textarea").Input("Roma!");
        cut.Find("select").Change(TripId.ToString());
        Assert.Contains("Esta viagem é privada", cut.Markup);
        cut.Find(".new-post-save").Click();

        cut.WaitForAssertion(() => Assert.EndsWith("/feed", Services.GetRequiredService<NavigationManager>().Uri));
        Assert.Equal(("Roma!", TripId, 2), (_api.CreatedPost!.Caption, _api.CreatedPost.TripId, _api.CreatedPost.PhotoIds.Count));
    }

    [Fact]
    public void Leaves_out_the_photos_over_the_limit_and_says_so()
    {
        var cut = Render<NewPost>();

        cut.FindComponent<InputFile>().UploadFiles(Files(12));

        cut.WaitForAssertion(() => Assert.Contains("ficaram de fora 2", cut.Markup));
        cut.WaitForAssertion(() => Assert.Equal(10, Shown(cut).Length));
        Assert.True(cut.Find("input[type=file]").HasAttribute("disabled"));
    }

    [Fact]
    public void Says_which_photo_failed()
    {
        _api.PhotoError = "Não conseguimos ler esta imagem.";
        var cut = Render<NewPost>();

        cut.FindComponent<InputFile>().UploadFiles(Files(1));

        cut.WaitForAssertion(() => Assert.Contains("1.jpg: Não conseguimos ler esta imagem.", cut.Find(".form-errors").TextContent));
        Assert.Empty(Shown(cut));
        Assert.True(cut.Find(".new-post-save").HasAttribute("disabled"));
    }

    [Fact]
    public void A_post_that_is_gone_is_explained()
    {
        var cut = Render<PostPage>(p => p.Add(x => x.Id, Guid.NewGuid()));

        Assert.Contains("Não encontrámos esta publicação", cut.WaitForElement(".empty-state").TextContent);
    }
}
