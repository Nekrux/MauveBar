using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace MauveBar;

internal static class PlaylistCoverService
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false, AutomaticDecompression=System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(8) };
    internal sealed record Result(string Title,string? Art,string Status);

    private sealed record CachedArt(string Base64,int Width,int Height)
    {
        public bool Square=>PlaylistCoverPolicy.IsSquare(Width,Height);
        public double AspectScore=>Math.Min(Width,Height)/(double)Math.Max(Width,Height);
    }

    public static async Task<Result> FetchAsync(string link,CancellationToken cancellation)
    {
        var page=PlaylistCoverPolicy.PublicUri(link)??throw new InvalidOperationException("Link playlist non valido.");
        var metadata=PlaylistCoverPolicy.MetadataUri(link)!;
        using var total=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        total.CancelAfter(TimeSpan.FromSeconds(24));
        string title="",firstError="";
        CachedArt? fallback=null;
        string fallbackSource="";
        // Prefer the current public page's image over an embed preview when it
        // is actually square. Never invent CDN URLs or crop social cards.
        try
        {
            var bytes=await Download(page,2*1024*1024,"text/html",u=>PlaylistCoverPolicy.IsPublicPage(u,page),total.Token).ConfigureAwait(false);
            var (t,img)=PlaylistCoverPolicy.ParsePublicMetadata(Encoding.UTF8.GetString(bytes));title=t;
            if(img!=null)
            {
                var art=await LoadImage(img,total.Token).ConfigureAwait(false);
                if(art.Square)return new(title,art.Base64,"Copertina recuperata dalla pagina pubblica.");
                fallback=art;fallbackSource="pagina pubblica";
            }
            else firstError="Pagina senza miniatura";
        }
        catch(Exception ex) when(!cancellation.IsCancellationRequested)
        {firstError="Pagina: "+Describe(ex);}
        try
        {
            var bytes=await Download(metadata,128*1024,"application/json",u=>u==metadata,total.Token).ConfigureAwait(false);
            var (t,img)=PlaylistCoverPolicy.Parse(Encoding.UTF8.GetString(bytes));if(title.Length==0)title=t;
            if(img!=null)
            {
                var art=await LoadImage(img,total.Token).ConfigureAwait(false);
                if(art.Square)return new(title,art.Base64,"Copertina recuperata via oEmbed.");
                if(fallback==null||art.AspectScore>fallback.AspectScore){fallback=art;fallbackSource="oEmbed";}
            }
            else if(fallback==null)return new(title,null,firstError+"; oEmbed non restituisce la copertina. Verifica che la playlist sia pubblica.");
        }
        catch(Exception ex) when(!cancellation.IsCancellationRequested)
        {if(fallback==null)return new(title,null,firstError+"; oEmbed: "+Describe(ex)+". Puoi scegliere un file.");}
        if(fallback!=null)return new(title,fallback.Base64,"Anteprima non quadrata da "+fallbackSource+"; proporzioni conservate.");
        return new(title,null,"Copertina non disponibile. Puoi scegliere un file.");
    }

    private static string Describe(Exception ex)=>ex switch
    {
        HttpRequestException h when h.StatusCode.HasValue => "HTTP "+(int)h.StatusCode.Value,
        OperationCanceledException => "tempo esaurito", HttpRequestException => "rete non disponibile",
        NotSupportedException => "formato immagine non supportato",
        System.Text.Json.JsonException => "risposta non valida",
        _ => "risposta o immagine non utilizzabile"
    };
    private static async Task<CachedArt> LoadImage(Uri uri,CancellationToken token)
    {
        var data=await Download(uri,4*1024*1024,"image/jpeg,image/png;q=0.9,image/*;q=0.5",PlaylistCoverPolicy.IsThumbnail,token).ConfigureAwait(false);
        using var stream=new MemoryStream(data);
        return EncodeArt(stream);
    }
    private static async Task<byte[]> Download(Uri uri,int max,string accept,Func<Uri,bool> allowed,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        for(int attempt=0;attempt<4;attempt++)
        {
            if(!allowed(uri))throw new InvalidOperationException("Origine non supportata.");
            using var request=new HttpRequestMessage(HttpMethod.Get,uri);
            request.Headers.UserAgent.ParseAdd("MauveBar/0.9.2");request.Headers.Accept.ParseAdd(accept);
            using var response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token).ConfigureAwait(false);
            if((int)response.StatusCode is >=300 and <400 && response.Headers.Location is Uri location)
            {uri=new Uri(uri,location);continue;}
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength>max)throw new InvalidOperationException("Risposta troppo grande.");
            using var input=await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var output=new MemoryStream();
            byte[] buffer=new byte[8192];int read;
            while((read=await input.ReadAsync(buffer.AsMemory(),timeout.Token).ConfigureAwait(false))>0)
            {if(output.Length+read>max)throw new InvalidOperationException("Risposta troppo grande.");output.Write(buffer,0,read);}
            return output.ToArray();
        }
        throw new InvalidOperationException("Troppi reindirizzamenti.");
    }

    public static string EncodeThumbnail(Stream stream)=>EncodeArt(stream).Base64;

    private static CachedArt EncodeArt(Stream stream)
    {
        var image=new BitmapImage();
        image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
        image.DecodePixelWidth=160;image.StreamSource=stream;image.EndInit();image.Freeze();
        if(image.PixelHeight>384||image.PixelWidth>160||image.PixelWidth<=0||image.PixelHeight<=0)
            throw new InvalidOperationException("Dimensioni non supportate.");
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using var output=new MemoryStream();encoder.Save(output);
        if(output.Length>49152)
        {
            // Keep the larger, faithful preview within the local settings limit.
            output.SetLength(0);output.Position=0;
            var jpeg=new JpegBitmapEncoder{QualityLevel=92};jpeg.Frames.Add(BitmapFrame.Create(image));jpeg.Save(output);
        }
        if(output.Length>49152)throw new InvalidOperationException("Miniatura troppo grande.");
        return new CachedArt(Convert.ToBase64String(output.ToArray()),image.PixelWidth,image.PixelHeight);
    }
}
