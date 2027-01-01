using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MauveBar;

internal static class UpdateService
{
    private static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false}){Timeout=TimeSpan.FromSeconds(9)};
    public static Version Current
    {
        get{var v=typeof(UpdateService).Assembly.GetName().Version!;return new Version(v.Major,v.Minor,Math.Max(0,v.Build));}
    }
    public static async Task<Version> CheckAsync(CancellationToken cancellation)
    {
        using var cts=CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        using var request=new HttpRequestMessage(HttpMethod.Get,UpdatePolicy.Endpoint);
        request.Headers.UserAgent.ParseAdd("MauveBar/"+Current);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cts.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        const int max=512*1024;
        if(response.Content.Headers.ContentLength>max)throw new InvalidOperationException();
        using var input=await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
        using var output=new MemoryStream();
        byte[] buffer=new byte[8192];int read;
        while((read=await input.ReadAsync(buffer.AsMemory(),cts.Token).ConfigureAwait(false))>0)
        {if(output.Length+read>max)throw new InvalidOperationException();output.Write(buffer,0,read);}
        return UpdatePolicy.ReadRelease(Encoding.UTF8.GetString(output.ToArray()))??throw new InvalidOperationException("Versione non valida.");
    }
}
