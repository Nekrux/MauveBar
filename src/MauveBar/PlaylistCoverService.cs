using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace MauveBar;

internal static class PlaylistCoverService
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false }) { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<(string Title, string? Art)> FetchAsync(string link, CancellationToken cancellation)
    {
        var uri = PlaylistCoverPolicy.MetadataUri(link) ?? throw new InvalidOperationException("Link playlist non valido.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        cts.CancelAfter(TimeSpan.FromSeconds(12));
        var metadata = await Download(uri, 128*1024, false, cts.Token).ConfigureAwait(false);
        var (title, image) = PlaylistCoverPolicy.Parse(Encoding.UTF8.GetString(metadata));
        if (image == null) return (title,null);
        var data = await Download(image, 2*1024*1024, true, cts.Token).ConfigureAwait(false);
        using var stream = new MemoryStream(data);
        return (title, EncodeThumbnail(stream));
    }

    private static async Task<byte[]> Download(Uri uri, int max, bool image, CancellationToken token)
    {
        for (int attempt=0;attempt<3;attempt++)
        {
            using var response = await Client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
            if ((int)response.StatusCode is >=300 and <400 && image && response.Headers.Location is Uri location)
            {
                uri = new Uri(uri,location);
                if (!PlaylistCoverPolicy.IsThumbnail(uri)) throw new InvalidOperationException("Origine miniatura non supportata.");
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > max) throw new InvalidOperationException("Risposta troppo grande.");
            using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var output = new MemoryStream();
            byte[] buffer = new byte[8192];
            int read;
            while ((read = await input.ReadAsync(buffer.AsMemory(),token).ConfigureAwait(false)) > 0)
            {
                if (output.Length + read > max) throw new InvalidOperationException("Risposta troppo grande.");
                output.Write(buffer,0,read);
            }
            return output.ToArray();
        }
        throw new InvalidOperationException("Troppi reindirizzamenti.");
    }

    public static string EncodeThumbnail(Stream stream)
    {
        var image = new BitmapImage();
        image.BeginInit(); image.CacheOption=BitmapCacheOption.OnLoad;
        image.DecodePixelWidth=96; image.StreamSource=stream; image.EndInit(); image.Freeze();
        if (image.PixelHeight > 384 || image.PixelWidth > 96) throw new InvalidOperationException("Dimensioni non supportate.");
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = new MemoryStream(); encoder.Save(output);
        if (output.Length>49152) throw new InvalidOperationException("Miniatura troppo grande.");
        return Convert.ToBase64String(output.ToArray());
    }
}
