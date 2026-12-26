namespace Triply.Infrastructure.Storage;

/// <summary>A fotografia de uma publicação, pronta a guardar: a versão grande e uma pequena.</summary>
public sealed record PhotoFiles(byte[] Large, byte[] Thumbnail, int Width, int Height);

/// <summary>Reduz a fotografia enviada e converte-a para WebP, sem a cortar.</summary>
public static class PhotoImage
{
    public const int MaxSide = 1600;
    public const int ThumbnailMaxSide = 640;

    /// <summary>As duas versões, ou o erro a mostrar.</summary>
    public static Task<(PhotoFiles? Photo, string? Error)> CreateAsync(byte[] file, CancellationToken ct = default) =>
        UploadedImage.ProcessAsync(file,
            scale: (width, height) => 1.5f * MaxSide / Math.Max(width, height),
            draw: image =>
            {
                var (width, height) = Fit(image.Width, image.Height, MaxSide);
                var (smallWidth, smallHeight) = Fit(image.Width, image.Height, ThumbnailMaxSide);
                return new PhotoFiles(
                    UploadedImage.ToWebp(image, width, height, 82),
                    UploadedImage.ToWebp(image, smallWidth, smallHeight, 78),
                    width, height);
            }, ct);

    /// <summary>As dimensões com o lado maior até <paramref name="max"/>. Nunca aumenta a imagem.</summary>
    private static (int Width, int Height) Fit(int width, int height, int max)
    {
        var scale = Math.Min(1f, (float)max / Math.Max(width, height));
        return (Math.Max(1, (int)MathF.Round(width * scale)), Math.Max(1, (int)MathF.Round(height * scale)));
    }
}
