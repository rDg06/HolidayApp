using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Triply.Application;
using Triply.Application.Services;
using Triply.Application.Validation;
using Triply.Infrastructure.Storage;

namespace Triply.IntegrationTests;

/// <summary>Fotografias de perfil: enviar, ver, trocar e apagar.</summary>
public sealed class AvatarTests : IAsyncLifetime
{
    // Com o intervalo normal: a zero, cada resposta renova o cookie, e o ASP.NET desliga-lhe a cache
    private readonly AppFactory _factory = new(settings: new() { ["Auth:SessionCheckInterval"] = "00:01:00" });

    public Task InitializeAsync() => Task.CompletedTask;
    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] file) =>
        client.PutAsync("api/me/avatar", new ByteArrayContent(file));

    private static async Task<string> UploadedUrlAsync(HttpClient client)
    {
        var response = await UploadAsync(client, TestImages.Encode(400, 300));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AccountDto>())!.AvatarUrl!;
    }

    private string[] StoredFiles() =>
        Directory.Exists(_factory.StoragePath) ? Directory.GetFiles(_factory.StoragePath, "*", SearchOption.AllDirectories) : [];

    [Fact]
    public async Task The_photo_shows_wherever_the_person_appears_but_only_to_signed_in_people()
    {
        var ana = await _factory.SignedInAsync(username: "ana");
        var rui = await _factory.SignedInAsync("rui@example.com", "Rui", "rui");
        var created = await ana.PostAsJsonAsync("api/events",
            new SaveCalendarEventRequest("Açores", new DateOnly(2027, 8, 3), new DateOnly(2027, 8, 7), EventType.Vacation, null));
        var id = (await created.Content.ReadFromJsonAsync<CalendarEventDto>())!.Id;
        (await ana.PutAsJsonAsync($"api/events/{id}/sharing", new SetTripVisibilityRequest(true))).EnsureSuccessStatusCode();

        var url = await UploadedUrlAsync(ana);

        Assert.Equal(url, (await ana.GetFromJsonAsync<AccountDto>("api/me"))!.AvatarUrl);
        Assert.Equal(url, (await rui.GetFromJsonAsync<ProfileDto>("api/profiles/ana"))!.AvatarUrl);
        Assert.Equal(url, Assert.Single((await rui.GetFromJsonAsync<FeedPageDto>("api/feed"))!.Trips).Owner.AvatarUrl);

        var photo = await rui.GetAsync(url);
        Assert.Equal("image/webp", photo.Content.Headers.ContentType!.MediaType);
        Assert.Equal("nosniff", photo.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.True(photo.Headers.CacheControl!.Private);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.Browser().GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Changing_and_removing_the_photo_deletes_the_old_file()
    {
        var ana = await _factory.SignedInAsync();
        var first = await UploadedUrlAsync(ana);
        var second = await UploadedUrlAsync(ana);

        Assert.NotEqual(first, second);
        Assert.Single(StoredFiles());
        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync(first)).StatusCode);

        var removed = await (await ana.DeleteAsync("api/me/avatar")).Content.ReadFromJsonAsync<AccountDto>();
        Assert.Null(removed!.AvatarUrl);
        Assert.Empty(StoredFiles());
        Assert.Equal(HttpStatusCode.OK, (await ana.DeleteAsync("api/me/avatar")).StatusCode); // repetir não falha
    }

    [Fact]
    public async Task Deleting_the_account_deletes_the_photo()
    {
        var ana = await _factory.SignedInAsync();
        await UploadedUrlAsync(ana);

        (await ana.DeleteAsync("api/me")).EnsureSuccessStatusCode();

        Assert.Empty(StoredFiles());
    }

    [Fact]
    public async Task Refused_files_leave_the_current_photo_alone()
    {
        var ana = await _factory.SignedInAsync();
        var url = await UploadedUrlAsync(ana);

        Assert.Equal(HttpStatusCode.BadRequest, (await UploadAsync(ana, "<svg onload='x'/>"u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await UploadAsync(ana, new byte[AvatarRules.MaxBytes + 1])).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await UploadAsync(_factory.Browser(), TestImages.Encode(100, 100))).StatusCode);

        Assert.Equal(url, (await ana.GetFromJsonAsync<AccountDto>("api/me"))!.AvatarUrl);
        Assert.Single(StoredFiles());
    }

    [Fact]
    public async Task Too_many_uploads_in_a_minute_are_refused_for_that_account_only()
    {
        await using var factory = new AppFactory(settings: new() { ["Storage:UploadsPerMinute"] = "1" });
        var ana = await factory.SignedInAsync();
        var rui = await factory.SignedInAsync("rui@example.com", "Rui");
        await UploadedUrlAsync(ana);

        var refused = await UploadAsync(ana, TestImages.Encode(100, 100));

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains("Espera um minuto", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await UploadAsync(rui, TestImages.Encode(100, 100))).StatusCode);
    }

    [Theory]
    [InlineData("..%2F..%2Fappsettings.json")]
    [InlineData("..%5C..%5Cappsettings.json")]
    [InlineData("nope.webp")]
    public async Task Only_avatars_can_be_read(string name)
    {
        var ana = await _factory.SignedInAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await ana.GetAsync($"api/files/avatars/{name}")).StatusCode);
    }

    [Theory]
    [InlineData("../fora.webp")]
    [InlineData("avatars/../../fora.webp")]
    [InlineData("/etc/passwd")]
    [InlineData("C:/fora.webp")]
    [InlineData("avatars/a.webp\n")]
    public async Task The_storage_never_leaves_its_folder(string key)
    {
        var storage = _factory.Services.GetRequiredService<IFileStorageService>();

        await Assert.ThrowsAsync<ArgumentException>(() => storage.UploadAsync(key, new MemoryStream([1]), "image/webp"));
        await Assert.ThrowsAsync<ArgumentException>(() => storage.DeleteAsync(key));
    }
}

/// <summary>O tratamento da imagem, sem servidor nem base de dados.</summary>
public sealed class AvatarImageTests
{
    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg, 1600, 900)]
    [InlineData(SKEncodedImageFormat.Png, 300, 900)]
    [InlineData(SKEncodedImageFormat.Webp, 64, 64)]
    public async Task Any_shape_becomes_a_small_square(SKEncodedImageFormat format, int width, int height)
    {
        var (image, error) = await AvatarImage.CreateAsync(TestImages.Encode(width, height, format));

        Assert.Null(error);
        using var codec = SKCodec.Create(new MemoryStream(image!));
        Assert.Equal((SKEncodedImageFormat.Webp, AvatarImage.Size, AvatarImage.Size), (codec.EncodedFormat, codec.Info.Width, codec.Info.Height));
    }

    /// <summary>A imagem é vermelha à esquerda e azul à direita. Vê-se para onde foi o vermelho.</summary>
    [Theory]
    [InlineData(1, "left")]
    [InlineData(2, "right")]
    [InlineData(3, "right")]
    [InlineData(4, "left")]
    [InlineData(5, "top")]
    [InlineData(6, "top")]
    [InlineData(7, "bottom")]
    [InlineData(8, "bottom")]
    public async Task Phone_photos_are_turned_the_right_way_up_and_lose_the_metadata(byte orientation, string red)
    {
        var file = TestImages.WithExif(TestImages.Encode(600, 400), orientation);
        Assert.Contains("Exif", System.Text.Encoding.Latin1.GetString(file));

        var (image, _) = await AvatarImage.CreateAsync(file);

        using var bitmap = SKBitmap.Decode(image);
        const int near = 20, far = AvatarImage.Size - 20;
        bool IsRed(int x, int y) => bitmap.GetPixel(x, y) is { Red: > 200, Blue: < 60 };
        var found = IsRed(near, near) && IsRed(near, far) ? "left"
            : IsRed(far, near) && IsRed(far, far) ? "right"
            : IsRed(near, near) && IsRed(far, near) ? "top"
            : IsRed(near, far) && IsRed(far, far) ? "bottom" : "?";
        Assert.Equal(red, found);
        Assert.DoesNotContain("Exif", System.Text.Encoding.Latin1.GetString(image!), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Refuses_what_is_not_a_reasonable_image()
    {
        var photo = TestImages.Encode(600, 400);

        Assert.Equal(UploadedImage.InvalidFile, (await AvatarImage.CreateAsync([])).Error);
        Assert.Equal(UploadedImage.InvalidFile, (await AvatarImage.CreateAsync("GIF89a"u8.ToArray())).Error);
        Assert.Equal(UploadedImage.InvalidFile, (await AvatarImage.CreateAsync(photo[..(photo.Length / 2)])).Error); // cortado a meio
        Assert.Equal(UploadedImage.TooSmall, (await AvatarImage.CreateAsync(TestImages.Encode(63, 500))).Error);
        Assert.Equal(UploadedImage.TooBig, (await AvatarImage.CreateAsync(TestImages.Encode(12_001, 64))).Error);
        // Um PNG de uma só cor: poucos KB em disco, muitos MB em memória
        Assert.Equal(UploadedImage.TooBig, (await AvatarImage.CreateAsync(TestImages.Encode(5_100, 5_000, SKEncodedImageFormat.Png))).Error);
    }
}

internal static class TestImages
{
    /// <summary>Uma imagem com a metade esquerda vermelha e a direita azul.</summary>
    public static byte[] Encode(int width, int height, SKEncodedImageFormat format = SKEncodedImageFormat.Jpeg)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Blue);
            using var red = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(0, 0, width / 2f, height, red);
        }
        using var data = bitmap.Encode(format, 95);
        return data.ToArray();
    }

    /// <summary>Junta a um JPEG um bloco EXIF só com a orientação (1 a 8).</summary>
    public static byte[] WithExif(byte[] jpeg, byte orientation)
    {
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, // APP1, 34 bytes
            .. "Exif\0\0"u8,
            .. "MM\0*"u8, 0, 0, 0, 8, // TIFF big-endian
            0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, // uma entrada: Orientation
            0, 0, 0, 0,
        ];
        return [.. jpeg[..2], .. exif, .. jpeg[2..]];
    }
}
