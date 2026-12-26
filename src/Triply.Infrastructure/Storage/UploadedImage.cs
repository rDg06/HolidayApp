using SkiaSharp;

namespace Triply.Infrastructure.Storage;

/// <summary>
/// Abre com segurança uma imagem enviada por um utilizador: verifica o formato e as dimensões e
/// põe-na direita. Usado pelos avatares e pelas fotografias das publicações.
/// </summary>
/// <remarks>
/// O ficheiro original nunca é guardado. Voltar a desenhar a imagem tira os metadados (as
/// fotografias dos telemóveis trazem as coordenadas GPS) e tudo o que venha escondido no ficheiro.
/// </remarks>
public static class UploadedImage
{
    public const string ContentType = "image/webp";
    public const string Extension = "webp";

    private const int MinSide = 64;
    private const int MaxSide = 12_000;
    private const long MaxDecodedPixels = 25_000_000; // cerca de 100 MB de memória

    public const string InvalidFile = "Não conseguimos ler esta imagem. Usa um ficheiro JPEG, PNG ou WebP.";
    public const string TooSmall = "A imagem é demasiado pequena: precisa de pelo menos 64 píxeis de lado.";
    public const string TooBig = "A imagem tem dimensões demasiado grandes. Escolhe uma mais pequena.";

    // Descodificar gasta memória: no máximo duas imagens ao mesmo tempo
    private static readonly SemaphoreSlim Slots = new(2);

    /// <summary>Abre a imagem e entrega-a a <paramref name="draw"/>. Devolve o resultado ou o erro a mostrar.</summary>
    /// <param name="scale">Até quanto se pode reduzir logo ao abrir (1 = tamanho original), conforme a largura e a altura.</param>
    internal static async Task<(T? Result, string? Error)> ProcessAsync<T>(
        byte[] file, Func<int, int, float> scale, Func<SKImage, T> draw, CancellationToken ct) where T : class
    {
        await Slots.WaitAsync(ct);
        try
        {
            var (image, error) = Open(file, scale);
            using (image)
                return image is null ? (null, error) : (draw(image), null);
        }
        finally
        {
            Slots.Release();
        }
    }

    /// <summary>Desenha a imagem num WebP com estas dimensões, cortando o que sobrar dos lados.</summary>
    internal static byte[] ToWebp(SKImage image, int width, int height, int quality)
    {
        using var srgb = SKColorSpace.CreateSrgb();
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul, srgb));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White); // as zonas transparentes ficam brancas
        canvas.Translate(width / 2f, height / 2f);
        canvas.Scale(Math.Max((float)width / image.Width, (float)height / image.Height));
        canvas.DrawImage(image, -image.Width / 2f, -image.Height / 2f, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));

        using var result = surface.Snapshot();
        using var webp = result.Encode(SKEncodedImageFormat.Webp, quality);
        return webp.ToArray();
    }

    private static (SKImage?, string?) Open(byte[] file, Func<int, int, float> scale)
    {
        // O formato vem do conteúdo do ficheiro, e não do nome nem do Content-Type
        using var data = SKData.CreateCopy(file);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
            return (null, InvalidFile);

        // As dimensões vêm do cabeçalho: verificá-las antes de descodificar protege de ficheiros
        // pequenos que ocupam gigabytes em memória
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (Math.Min(width, height) < MinSide)
            return (null, TooSmall);
        if (Math.Max(width, height) > MaxSide)
            return (null, TooBig);

        // O JPEG e o WebP podem ser logo descodificados mais pequenos
        var decoded = codec.GetScaledDimensions(Math.Min(1f, scale(width, height)));
        if ((long)decoded.Width * decoded.Height > MaxDecodedPixels)
            return (null, TooBig);

        using var srgb = SKColorSpace.CreateSrgb();
        using var bitmap = new SKBitmap();
        if (!bitmap.TryAllocPixels(new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Rgba8888, SKAlphaType.Premul, srgb))
            || codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            return (null, InvalidFile);

        bitmap.SetImmutable(); // a imagem usa a mesma memória, sem a copiar
        var image = SKImage.FromBitmap(bitmap);
        return (codec.EncodedOrigin == SKEncodedOrigin.TopLeft ? image : Upright(image, codec.EncodedOrigin), null);
    }

    /// <summary>Os telemóveis guardam a fotografia deitada e dizem no EXIF como a rodar.</summary>
    private static SKImage Upright(SKImage image, SKEncodedOrigin origin)
    {
        using var original = image;
        var sideways = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var (width, height) = sideways ? (image.Height, image.Width) : (image.Width, image.Height);

        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul, image.ColorSpace));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(width / 2f, height / 2f);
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
        canvas.DrawImage(image, -image.Width / 2f, -image.Height / 2f, new SKSamplingOptions(SKFilterMode.Nearest));
        return surface.Snapshot();
    }
}
