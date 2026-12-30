using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Storage.Streams;

namespace MauveBar;

// One in-flight thumbnail, one latest request, one decoded cover. No disk cache or network requests.
internal sealed class CoverService : IDisposable
{
    internal sealed record Result(string Key, BitmapSource? Image, string Status);
    private sealed record Request(string Key, IRandomAccessStreamReference? Thumbnail);
    private volatile Request? _request;
    private volatile Result _result = new("", null, "Nessuna copertina");
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly CancellationTokenSource _stop = new();
    public Result State => _result;
    public CoverService() { _ = Task.Run(RunAsync); }

    public void SetTrack(string key, IRandomAccessStreamReference? thumbnail)
    {
        var old = _request;
        if (old?.Key == key && (old.Thumbnail != null || thumbnail == null)) return;
        _request = new(key, thumbnail);
        _result = new(key, null, thumbnail == null ? "Copertina non fornita" : "Caricamento");
        try { _wake.Release(); } catch (SemaphoreFullException) { }
    }

    private async Task RunAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                await _wake.WaitAsync(_stop.Token);
                var request = _request;
                if (request?.Thumbnail == null || request.Key.Length == 0) continue;
                try
                {
                    using var stream = await request.Thumbnail.OpenReadAsync();
                    const ulong maxBytes = 6 * 1024 * 1024;
                    if (stream.Size == 0 || stream.Size > maxBytes)
                        throw new InvalidDataException("Dimensione copertina fuori limite");
                    uint size = (uint)stream.Size;
                    using var reader = new DataReader(stream.GetInputStreamAt(0));
                    uint loaded = await reader.LoadAsync(size);
                    if (loaded != size) throw new InvalidDataException("Copertina incompleta");
                    var bytes = new byte[(int)size];
                    reader.ReadBytes(bytes);
                    using var memory = new MemoryStream(bytes, writable: false);
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = 96;
                    bitmap.DecodePixelHeight = 96;
                    bitmap.StreamSource = memory;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    if (ReferenceEquals(request, _request) && !_stop.IsCancellationRequested)
                        _result = new(request.Key, bitmap, "Copertina disponibile");
                }
                catch (Exception ex)
                {
                    if (ReferenceEquals(request, _request))
                        _result = new(request.Key, null, $"Copertina non disponibile (0x{ex.HResult:X8})");
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose() => _stop.Cancel();
}
