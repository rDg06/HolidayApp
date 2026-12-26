using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;
using Triply.Application;
using Triply.Application.Services;
using Triply.Application.Validation;
using Triply.Infrastructure.Persistence;
using Triply.Infrastructure.Services;
using Triply.Infrastructure.Storage;

namespace Triply.IntegrationTests;

/// <summary>Publicações com fotografias: publicar, ver, reagir e apagar, e quem pode ver o quê.</summary>
public sealed class PostTests : IAsyncLifetime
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

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] file, string type = "application/octet-stream")
    {
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        return client.PostAsync("api/posts/photos", content);
    }

    private static async Task<PhotoDto> PhotoAsync(HttpClient client, int width = 200, int height = 100)
    {
        var response = await UploadAsync(client, TestImages.Encode(width, height));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PhotoDto>())!;
    }

    private static Task<HttpResponseMessage> TryPostAsync(HttpClient client, string? caption, Guid? trip, params Guid[] photos) =>
        client.PostAsJsonAsync("api/posts", new CreatePostRequest(caption, trip, photos));

    private static async Task<PostDto> PostAsync(HttpClient client, string caption = "Olá", Guid? trip = null)
    {
        var response = await TryPostAsync(client, caption, trip, (await PhotoAsync(client)).Id);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PostDto>())!;
    }

    private static async Task<Guid> TripAsync(HttpClient client, string title, bool isPublic = false)
    {
        var response = await client.PostAsJsonAsync("api/events",
            new SaveCalendarEventRequest(title, new DateOnly(2027, 8, 3), new DateOnly(2027, 8, 7), EventType.Vacation, null));
        var id = (await response.Content.ReadFromJsonAsync<CalendarEventDto>())!.Id;
        if (isPublic)
            (await client.PutAsJsonAsync($"api/events/{id}/sharing", new SetTripVisibilityRequest(true))).EnsureSuccessStatusCode();
        return id;
    }

    private static async Task<FeedPageDto> FeedAsync(HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<FeedPageDto>($"api/feed{query}"))!;

    private string[] StoredFiles() =>
        Directory.Exists(_factory.StoragePath) ? Directory.GetFiles(_factory.StoragePath, "*", SearchOption.AllDirectories) : [];

    [Fact]
    public async Task Publishes_photos_in_the_chosen_order()
    {
        var first = await PhotoAsync(_ana, 3000, 1500);
        var second = await PhotoAsync(_ana);
        Assert.Equal((1600, 800), (first.Width, first.Height));

        var created = await TryPostAsync(_ana, "  Que dia!  ", null, second.Id, first.Id);

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var post = Assert.Single((await FeedAsync(_rui)).Posts);
        Assert.Equal(("Que dia!", "ana", false), (post.Caption, post.Author.Username, post.IsMine));
        Assert.Equal([second.Id, first.Id], post.Photos.Select(p => p.Id));
        Assert.True(Assert.Single((await FeedAsync(_ana)).Posts).IsMine);
        Assert.Equal(1, (await _rui.GetFromJsonAsync<ProfileDto>("api/profiles/ana"))!.Posts);

        foreach (var url in new[] { post.Photos[1].Url, post.Photos[1].ThumbnailUrl })
        {
            var file = await _rui.GetAsync(url);
            Assert.Equal("image/webp", file.Content.Headers.ContentType!.MediaType);
            Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.Browser().GetAsync(url)).StatusCode);
        }
    }

    [Fact]
    public async Task Trips_and_posts_share_the_feed_newest_first()
    {
        await PostAsync(_ana, "Primeira");
        await TripAsync(_ana, "Açores", isPublic: true);
        await PostAsync(_rui, "Última");

        static string? Name(FeedItemDto item) => item.Trip?.Title ?? item.Post?.Caption;
        Assert.Equal(["Última", "Açores", "Primeira"], (await FeedAsync(_rui)).Items.Select(Name));
        Assert.Equal(["Açores", "Primeira"], (await FeedAsync(_rui, "?user=ana")).Items.Select(Name));
        Assert.Equal(["Primeira"], (await FeedAsync(_rui, "?skip=2")).Items.Select(Name));
    }

    [Fact]
    public async Task A_photo_is_only_mine_until_published()
    {
        var photo = await PhotoAsync(_ana);

        Assert.Equal(HttpStatusCode.OK, (await _ana.GetAsync(photo.Url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _rui.GetAsync(photo.Url)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await TryPostAsync(_rui, "Roubada", null, photo.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _rui.DeleteAsync($"api/posts/photos/{photo.Id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await _ana.DeleteAsync($"api/posts/photos/{photo.Id}")).StatusCode);
        Assert.Empty(StoredFiles());
    }

    [Fact]
    public async Task A_published_photo_cannot_be_reused_or_removed_as_a_draft()
    {
        var post = await PostAsync(_ana);
        var photo = post.Photos[0];

        Assert.Equal(HttpStatusCode.BadRequest, (await TryPostAsync(_ana, null, null, photo.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _ana.DeleteAsync($"api/posts/photos/{photo.Id}")).StatusCode);
        Assert.Equal(2, StoredFiles().Length);
    }

    [Fact]
    public async Task Publishing_the_same_photo_twice_at_once_makes_one_post()
    {
        var photo = await PhotoAsync(_ana);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => TryPostAsync(_ana, "Uma", null, photo.Id)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
        Assert.Single((await FeedAsync(_ana)).Posts);
    }

    [Fact]
    public async Task A_private_profile_hides_the_posts_and_the_files()
    {
        var post = await PostAsync(_ana);
        (await _ana.PutAsJsonAsync("api/me/privacy", new PrivacyDto(PrivateProfile: true))).EnsureSuccessStatusCode();

        Assert.Empty((await FeedAsync(_rui)).Items);
        Assert.Empty((await FeedAsync(_rui, "?user=ana")).Items);
        Assert.Equal(0, (await _rui.GetFromJsonAsync<ProfileDto>("api/profiles/ana"))!.Posts);
        foreach (var url in new[] { $"api/posts/{post.Id}", $"api/posts/{post.Id}/comments", post.Photos[0].Url, post.Photos[0].ThumbnailUrl })
            Assert.Equal(HttpStatusCode.NotFound, (await _rui.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _rui.PutAsync($"api/posts/{post.Id}/like", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _rui.PostAsJsonAsync($"api/posts/{post.Id}/comments", new AddCommentRequest("Olá"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _ana.GetAsync(post.Photos[0].Url)).StatusCode);

        // Quem a Ana adiciona a uma viagem passa a ver
        var trip = await TripAsync(_ana, "Juntos");
        (await _ana.PostAsJsonAsync($"api/events/{trip}/sharing/members", new AddTripMemberRequest("rui", false))).EnsureSuccessStatusCode();
        Assert.Single((await FeedAsync(_rui)).Posts);
        Assert.Equal(HttpStatusCode.OK, (await _rui.GetAsync(post.Photos[0].Url)).StatusCode);
    }

    [Fact]
    public async Task The_trip_only_shows_to_those_who_can_see_it()
    {
        var trip = await TripAsync(_ana, "Surpresa");
        var post = await PostAsync(_ana, trip: trip);
        Assert.Equal(new PostTripDto(trip, "Surpresa", true), post.Trip);
        Assert.Null((await _rui.GetFromJsonAsync<PostDto>($"api/posts/{post.Id}"))!.Trip);

        (await _ana.PutAsJsonAsync($"api/events/{trip}/sharing", new SetTripVisibilityRequest(true))).EnsureSuccessStatusCode();
        Assert.Equal(new PostTripDto(trip, "Surpresa", false), (await _rui.GetFromJsonAsync<PostDto>($"api/posts/{post.Id}"))!.Trip);

        // Uma viagem pública de outra pessoa não se pode associar
        Assert.Equal(HttpStatusCode.BadRequest, (await TryPostAsync(_rui, null, trip, (await PhotoAsync(_rui)).Id)).StatusCode);

        // Apagar a viagem deixa a publicação
        (await _ana.DeleteAsync($"api/events/{trip}")).EnsureSuccessStatusCode();
        Assert.Null((await _ana.GetFromJsonAsync<PostDto>($"api/posts/{post.Id}"))!.Trip);
    }

    [Fact]
    public async Task Likes_and_comments()
    {
        var post = await PostAsync(_ana);
        var url = $"api/posts/{post.Id}";

        await _rui.PutAsync($"{url}/like", null);
        var twice = await (await _rui.PutAsync($"{url}/like", null)).Content.ReadFromJsonAsync<LikesDto>();
        Assert.Equal(new LikesDto(1, true), twice);

        var comments = new List<CommentDto>();
        foreach (var text in new[] { "Um", "Dois", "Três" })
            comments.Add((await (await _rui.PostAsJsonAsync($"{url}/comments", new AddCommentRequest(text))).Content.ReadFromJsonAsync<CommentDto>())!);
        var mine = (await (await _ana.PostAsJsonAsync($"{url}/comments", new AddCommentRequest("Obrigada"))).Content.ReadFromJsonAsync<CommentDto>())!;

        var seen = Assert.Single((await FeedAsync(_ana)).Posts);
        Assert.Equal((1, false, 4), (seen.Likes, seen.LikedByMe, seen.CommentCount));
        Assert.Equal(["Três", "Obrigada"], seen.LatestComments.Select(c => c.Text));

        Assert.Equal(HttpStatusCode.Forbidden, (await _rui.DeleteAsync($"{url}/comments/{mine.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _ana.DeleteAsync($"{url}/comments/{comments[0].Id}")).StatusCode); // é a publicação dela
        Assert.Equal(["Dois", "Três", "Obrigada"], (await _rui.GetFromJsonAsync<List<CommentDto>>($"{url}/comments"))!.Select(c => c.Text));

        Assert.Equal(new LikesDto(0, false), await (await _rui.DeleteAsync($"{url}/like")).Content.ReadFromJsonAsync<LikesDto>());
    }

    [Fact]
    public async Task Only_the_author_deletes_and_the_files_go_too()
    {
        var post = await PostAsync(_ana);
        await _rui.PutAsync($"api/posts/{post.Id}/like", null);
        Assert.Equal(2, StoredFiles().Length);

        Assert.Equal(HttpStatusCode.NotFound, (await _rui.DeleteAsync($"api/posts/{post.Id}")).StatusCode);
        Assert.Equal(2, StoredFiles().Length);

        Assert.Equal(HttpStatusCode.NoContent, (await _ana.DeleteAsync($"api/posts/{post.Id}")).StatusCode);
        Assert.Empty(StoredFiles());
        Assert.Empty((await FeedAsync(_ana)).Items);
    }

    [Fact]
    public async Task Deleting_the_account_deletes_posts_drafts_and_files_and_the_export_has_the_posts()
    {
        var post = await PostAsync(_ana, "Para levar");
        await PhotoAsync(_ana);
        var export = await _ana.GetStringAsync("api/me/export");
        Assert.Contains("Para levar", export);
        Assert.Contains(post.Photos[0].Url, export);

        (await _ana.DeleteAsync("api/me")).EnsureSuccessStatusCode();

        Assert.Empty(StoredFiles());
        Assert.Equal(0, await _factory.WithDbAsync(db => db.PostMedia.CountAsync()));
        Assert.Empty((await FeedAsync(_rui)).Items);
    }

    [Fact]
    public async Task Refuses_bad_requests()
    {
        var photo = await PhotoAsync(_ana);

        Assert.Equal(HttpStatusCode.BadRequest, (await TryPostAsync(_ana, "Sem fotografias", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await TryPostAsync(_ana, null, null, photo.Id, photo.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await TryPostAsync(_ana, new string('a', PostRules.CaptionMaxLength + 1), null, photo.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _ana.PostAsJsonAsync("api/posts", new { caption = "sem lista" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(_ana, "<svg/>"u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await UploadAsync(_ana, TestImages.Encode(100, 100), "text/plain")).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await UploadAsync(_ana, new byte[PostRules.MaxPhotoBytes + 1])).StatusCode);

        var unconfirmed = await _factory.SignedInAsync("eva@example.com", "Eva", confirmed: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(unconfirmed, TestImages.Encode(100, 100))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await UploadAsync(_factory.Browser(), TestImages.Encode(100, 100))).StatusCode);
    }

    [Fact]
    public async Task Old_drafts_are_cleaned_but_posts_stay()
    {
        var post = await PostAsync(_ana);
        await PhotoAsync(_ana);
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TriplyDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorageService>();

        await DraftPhotos.DeleteOldAsync(db, storage, NullLogger.Instance, DateTime.UtcNow.AddHours(-1), default);
        Assert.Equal(4, StoredFiles().Length);

        await DraftPhotos.DeleteOldAsync(db, storage, NullLogger.Instance, DateTime.UtcNow.AddHours(1), default);
        Assert.Equal(2, StoredFiles().Length);
        Assert.Equal(HttpStatusCode.OK, (await _rui.GetAsync(post.Photos[0].Url)).StatusCode);
    }
}

/// <summary>O tratamento das fotografias, sem servidor nem base de dados.</summary>
public sealed class PhotoImageTests
{
    [Theory]
    [InlineData(3200, 1600, 1600, 800, 640, 320)]
    [InlineData(500, 1000, 500, 1000, 320, 640)] // já é pequena: não aumenta
    public async Task Keeps_the_shape_and_limits_the_size(int width, int height, int largeWidth, int largeHeight, int smallWidth, int smallHeight)
    {
        var (photo, error) = await PhotoImage.CreateAsync(TestImages.Encode(width, height));

        Assert.Null(error);
        Assert.Equal((largeWidth, largeHeight), (photo!.Width, photo.Height));
        Assert.Equal((largeWidth, largeHeight), SizeOf(photo.Large));
        Assert.Equal((smallWidth, smallHeight), SizeOf(photo.Thumbnail));
    }

    [Fact]
    public async Task Turns_phone_photos_and_drops_the_metadata()
    {
        var (photo, _) = await PhotoImage.CreateAsync(TestImages.WithExif(TestImages.Encode(600, 400), 6));

        Assert.Equal((400, 600), (photo!.Width, photo.Height));
        Assert.DoesNotContain("Exif", System.Text.Encoding.Latin1.GetString(photo.Large), StringComparison.OrdinalIgnoreCase);
    }

    private static (int, int) SizeOf(byte[] image)
    {
        using var codec = SKCodec.Create(new MemoryStream(image));
        return (codec.Info.Width, codec.Info.Height);
    }
}
