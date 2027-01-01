using System;

namespace MauveBar;

// Only the capture thread writes samples/FFT state. Publishing is one short, fixed-size copy.
internal sealed class Spectrum
{
    public const int Bands = 20;
    public const int WavePoints = 64;
    internal const int Size = 2048;
    private const int SampleRate = 44100;
    private readonly double[] _ring = new double[Size];
    private readonly double[] _real = new double[Size];
    private readonly double[] _imag = new double[Size];
    private readonly double[] _window = new double[Size];
    private readonly double[] _cos = new double[Size / 2];
    private readonly double[] _sin = new double[Size / 2];
    private readonly int[] _reverse = new int[Size];
    private readonly int[] _edges = new int[Bands + 1];
    private readonly float[] _published = new float[Bands];
    private readonly float[] _next = new float[Bands];
    private readonly float[] _wavePublished = new float[WavePoints], _waveNext = new float[WavePoints];
    private readonly object _gate = new();
    private int _write, _filled;

    public Spectrum()
    {
        for (int i = 0; i < Size; i++)
        {
            _window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Size - 1));
            int x = i, r = 0;
            for (int bits = 1; bits < Size; bits <<= 1) { r = (r << 1) | (x & 1); x >>= 1; }
            _reverse[i] = r;
        }
        for (int i = 0; i < Size / 2; i++)
        {
            double angle = -2 * Math.PI * i / Size;
            _cos[i] = Math.Cos(angle); _sin[i] = Math.Sin(angle);
        }
        for (int i = 0; i <= Bands; i++)
        {
            int bin = (int)Math.Round(65 * Math.Pow(14000.0 / 65.0, i / (double)Bands) * Size / SampleRate);
            _edges[i] = Math.Clamp(i == 0 ? bin : Math.Max(bin, _edges[i - 1] + 1), 1, Size / 2);
        }
    }

    public void Push(double sample)
    {
        _ring[_write] = double.IsFinite(sample) ? Math.Clamp(sample, -1.0, 1.0) : 0;
        _write = (_write + 1) & (Size - 1);
        _filled = Math.Min(Size, _filled + 1);
    }

    public void Calculate()
    {
        if (_filled < Size) { ClearPublished(); return; }
        for (int i = 0; i < Size; i++)
        {
            int j = _reverse[i];
            _real[j] = _ring[(_write + i) & (Size - 1)] * _window[i];
            _imag[j] = 0;
        }

        for (int length = 2; length <= Size; length <<= 1)
        {
            int half = length / 2, step = Size / length;
            for (int start = 0; start < Size; start += length)
            for (int k = 0; k < half; k++)
            {
                int a = start + k, b = a + half, twiddle = k * step;
                double tr = _real[b] * _cos[twiddle] - _imag[b] * _sin[twiddle];
                double ti = _real[b] * _sin[twiddle] + _imag[b] * _cos[twiddle];
                _real[b] = _real[a] - tr; _imag[b] = _imag[a] - ti;
                _real[a] += tr; _imag[a] += ti;
            }
        }
        for (int b = 0; b < Bands; b++)
        {
            double max = 0;
            for (int i = _edges[b]; i < _edges[b + 1]; i++)
                max = Math.Max(max, _real[i] * _real[i] + _imag[i] * _imag[i]);
            double amplitude = 4 * Math.Sqrt(max) / Size;
            double decibels = 20 * Math.Log10(Math.Max(0.000001, amplitude));
            _next[b] = (float)Math.Clamp((decibels + 60) / 55, 0, 1);
        }
        // Preserve the signed peak for each small block of actual PCM. No synthetic motion.
        for (int i=0;i<WavePoints;i++)
        {
            double peak=0;
            for (int j=i*Size/WavePoints;j<(i+1)*Size/WavePoints;j++)
            { double sample=_ring[(_write+j)&(Size-1)]; if (Math.Abs(sample)>Math.Abs(peak)) peak=sample; }
            _waveNext[i]=(float)peak;
        }
        lock (_gate) { Array.Copy(_next, _published, Bands); Array.Copy(_waveNext,_wavePublished,WavePoints); }
    }

    public void CopyTo(float[] destination)
    {
        if (destination.Length != Bands) throw new ArgumentException("Unexpected spectrum band count.");
        lock (_gate) Array.Copy(_published, destination, Bands);
    }

    public void CopyWaveTo(float[] destination)
    {
        if (destination.Length != WavePoints) throw new ArgumentException("Unexpected waveform point count.");
        lock (_gate) Array.Copy(_wavePublished,destination,WavePoints);
    }

    public void ClearPublished()
    {
        lock (_gate) { Array.Clear(_published); Array.Clear(_wavePublished); }
    }

    public void Reset()
    {
        Array.Clear(_ring); _write = 0; _filled = 0;
        ClearPublished();
    }
}
