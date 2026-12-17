using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;

namespace CueForge.Services;

public sealed class EnrichmentArtworkService
{
    public async Task<(string Path, BitmapImage Image)> DownloadAsync(string address, CancellationToken token)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort ||
            !(uri.Host.EndsWith(".mzstatic.com", StringComparison.OrdinalIgnoreCase) || uri.Host.Equals("cdn-images.dzcdn.net", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Esta fonte de capa não está habilitada para download.");
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        const int limit = 8 * 1024 * 1024;
        if (response.Content.Headers.ContentLength > limit) throw new InvalidOperationException("Capa maior que 8 MB.");
        using var bytes = new MemoryStream();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        var buffer = new byte[8192];
        int read;
        while ((read = await input.ReadAsync(buffer, token)) > 0)
        {
            if (bytes.Length + read > limit) throw new InvalidOperationException("Capa maior que 8 MB.");
            await bytes.WriteAsync(buffer.AsMemory(0, read), token);
        }
        bytes.Position = 0;
        var image = new BitmapImage();
        image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.DecodePixelWidth = 1200; image.StreamSource = bytes; image.EndInit(); image.Freeze();
        if (image.PixelWidth < 100 || image.PixelHeight < 100) throw new InvalidOperationException("Capa pequena demais para incorporar.");
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "EnrichmentArtwork");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".png");
        // Re-encode validated pixels so tag writing never embeds an arbitrary response body.
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using (var file = new FileStream(path, FileMode.CreateNew)) encoder.Save(file);
        return (path, image);
    }
}
