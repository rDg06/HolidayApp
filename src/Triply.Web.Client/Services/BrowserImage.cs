using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace Triply.Web.Client.Services;

/// <summary>Reduz as imagens no browser antes de as enviar: uma fotografia de telemóvel tem vários MB.</summary>
public static class BrowserImage
{
    /// <summary>Até este tamanho não compensa reduzir: segue o original.</summary>
    private const int SmallEnough = 1024 * 1024;

    /// <summary>
    /// A imagem com o lado maior até <paramref name="maxSide"/>. Se o browser não conseguir, segue o
    /// original e é a API que diz se serve. O limite de tempo é preciso porque o Blazor fica à espera
    /// para sempre de uma imagem que o browser não abre.
    /// </summary>
    public static async Task<IBrowserFile> ShrinkAsync(IBrowserFile file, int maxSide)
    {
        if (file.Size <= SmallEnough)
            return file;

        // O Safari não cria WebP e devolveria um PNG, enorme numa fotografia: um JPEG continua JPEG
        var format = file.ContentType == "image/jpeg" ? "image/jpeg" : "image/webp";
        try
        {
            var smaller = await file.RequestImageFileAsync(format, maxSide, maxSide).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            return smaller.Size < file.Size ? smaller : file;
        }
        catch (Exception ex) when (ex is JSException or TimeoutException or InvalidOperationException or OperationCanceledException)
        {
            return file;
        }
    }
}
