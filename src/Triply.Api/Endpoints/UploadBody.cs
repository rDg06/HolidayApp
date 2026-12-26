namespace Triply.Api.Endpoints;

/// <summary>
/// Ficheiros enviados: vão no corpo do pedido, tal como estão (application/octet-stream, sem
/// multipart). Um formulário de outro site não consegue fazer um pedido assim (CSRF).
/// </summary>
internal static class UploadBody
{
    /// <summary>O corpo do pedido, ou null se passar do máximo (para de ler assim que o ultrapassa).</summary>
    public static async Task<byte[]?> ReadAsync(HttpRequest request, int maxBytes, CancellationToken ct)
    {
        if (request.ContentLength > maxBytes)
            return null;

        using var body = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await request.Body.ReadAsync(buffer, ct)) > 0)
        {
            if (body.Length + read > maxBytes)
                return null;
            body.Write(buffer, 0, read);
        }
        return body.ToArray();
    }
}
