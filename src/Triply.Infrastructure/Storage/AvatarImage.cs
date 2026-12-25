using SkiaSharp;

namespace Triply.Infrastructure.Storage;

/// <summary>
/// Transforma a fotografia enviada num avatar: um quadrado pequeno em WebP, cortado ao centro.
/// </summary>
/// <remarks>
/// O ficheiro original nunca é guardado. Voltar a desenhar a imagem tira os metadados (as
/// fotografias dos telemóveis trazem as coordenadas GPS) e tudo o que venha escondido no ficheiro.
/// </remarks>
public static class AvatarImage
{
    public const string ContentType = "image/webp";
    public const string Extension = "webp";

    /// <summary>O avatar aparece no máximo com 96px: 320 chega para ecrãs de alta densidade.</summary>
    public const int Size = 320;

    private const int MinSide = 64;
    private const int MaxSide = 12_000;
    private const long MaxDecodedPixels = 25_000_000; // cerca de 100 MB de memória
    private const int Quality = 82;

    public const string InvalidFile = "Não conseguimos ler esta imagem. Usa um ficheiro JPEG, PNG ou WebP.";
    public const string TooSmall = "A imagem é demasiado pequena: precisa de pelo menos 64 píxeis de lado.";
    public const string TooBig = "A imagem tem dimensões demasiado grandes. Escolhe uma mais pequena.";

    // Descodificar gasta memória: no máximo duas imagens ao mesmo tempo
    private static readonly SemaphoreSlim Slots = new(2);

    /// <summary>O avatar em WebP, ou o erro a mostrar.</summary>
    public static async Task<(byte[]? Image, string? Error)> CreateAsync(byte[] file, CancellationToken ct = default)
    {
        await Slots.WaitAsync(ct);
        try
        {
            return Create(file);
        }
        finally
        {
            Slots.Release();
        }
    }

    private static (byte[]?, string?) Create(byte[] file)
    {
        // O formato vem do conteúdo do ficheiro, e não do nome nem do Content-Type
        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
            return (null, InvalidFile);

        // As dimensões vêm do cabeçalho: verificá-las antes de descodificar protege de ficheiros
        // pequenos que ocupam gigabytes em memória
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        var shortSide = Math.Min(width, height);
        if (shortSide < MinSide)
            return (null, TooSmall);
        if (Math.Max(width, height) > MaxSide)
            return (null, TooBig);

        // O JPEG e o WebP podem ser logo descodificados mais pequenos
        var decoded = codec.GetScaledDimensions(Math.Min(1f, 2f * Size / shortSide));
        if ((long)decoded.Width * decoded.Height > MaxDecodedPixels)
            return (null, TooBig);

        using var srgb = SKColorSpace.CreateSrgb();
        using var bitmap = new SKBitmap();
        if (!bitmap.TryAllocPixels(new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Rgba8888, SKAlphaType.Premul, srgb))
            || codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            return (null, InvalidFile);

        using var surface = SKSurface.Create(new SKImageInfo(Size, Size, SKColorType.Rgba8888, SKAlphaType.Premul, srgb));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White); // as zonas transparentes ficam brancas
        canvas.Translate(Size / 2f, Size / 2f);
        Orient(canvas, codec.EncodedOrigin);
        canvas.Scale((float)Size / Math.Min(bitmap.Width, bitmap.Height));

        using var image = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(image, -bitmap.Width / 2f, -bitmap.Height / 2f, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));

        using var result = surface.Snapshot();
        using var webp = result.Encode(SKEncodedImageFormat.Webp, Quality);
        return (webp.ToArray(), null);
    }

    /// <summary>Os telemóveis guardam a fotografia deitada e dizem no EXIF como a rodar.</summary>
    private static void Orient(SKCanvas canvas, SKEncodedOrigin origin)
    {
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.BottomRight: canvas.RotateDegrees(180); break;
            case SKEncodedOrigin.BottomLeft: canvas.Scale(1, -1); break;
            case SKEncodedOrigin.LeftTop: canvas.RotateDegrees(90); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop: canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: canvas.RotateDegrees(90); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.LeftBottom: canvas.RotateDegrees(270); break;
        }
    }
}
