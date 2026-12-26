namespace Triply.Infrastructure.Storage;

/// <summary>Transforma a fotografia enviada num avatar: um quadrado pequeno em WebP, cortado ao centro.</summary>
public static class AvatarImage
{
    /// <summary>O avatar aparece no máximo com 96px: 320 chega para ecrãs de alta densidade.</summary>
    public const int Size = 320;

    private const int Quality = 82;

    /// <summary>O avatar em WebP, ou o erro a mostrar.</summary>
    public static Task<(byte[]? Image, string? Error)> CreateAsync(byte[] file, CancellationToken ct = default) =>
        UploadedImage.ProcessAsync(file,
            scale: (width, height) => 2f * Size / Math.Min(width, height),
            draw: image => UploadedImage.ToWebp(image, Size, Size, Quality), ct);
}
