using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.IO;
using NAudio.Dsp;
using NAudio.Wave;

namespace CueForge.Services;

public sealed record WaveformPoint(double Amplitude, double Low, double Mid, double High);

public sealed class WaveformData
{
    public List<WaveformPoint> Points { get; set; } = [];
    public List<double> SegmentEnergy { get; set; } = [];
    public static WaveformData Empty { get; } = new();
}

public sealed class WaveformService
{
    private const int FftSize = 2048;
    private readonly string _cacheFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "Waveforms");
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };
    // Micro-opt: Hamming pré-computada (NAudio.HammingWindow faz Cos+div por frame = 2.8M ops por waveform).
    private static readonly float[] HammingCache = CreateHamming(FftSize);
    private static float[] CreateHamming(int size)
    {
        var w = new float[size];
        for (var i = 0; i < size; i++) w[i] = (float)(0.54 - 0.46 * Math.Cos(2 * Math.PI * i / (size - 1)));
        return w;
    }

    public Task<WaveformData> ReadAsync(string filePath, int points, CancellationToken cancellationToken) =>
        Task.Run(() => Read(filePath, points, cancellationToken), cancellationToken);

    // Compatibilidade para integrações antigas.
    public async Task<double[]> ReadPeaksAsync(string filePath, int points, CancellationToken cancellationToken) =>
        (await ReadAsync(filePath, points, cancellationToken)).Points.Select(point => point.Amplitude).ToArray();

    private WaveformData Read(string filePath, int pointCount, CancellationToken cancellationToken)
    {
        pointCount = Math.Clamp(pointCount, 64, 1400);
        var file = new FileInfo(filePath);
        var cachePath = CachePath(filePath, pointCount);
        try
        {
            if (File.Exists(cachePath))
            {
                var cached = JsonSerializer.Deserialize<CachedWaveform>(File.ReadAllText(cachePath), _jsonOptions);
                if (cached is not null && cached.FileSize == file.Length && cached.LastWriteUtc == file.LastWriteTimeUtc && cached.Data.Points.Count == pointCount)
                    return cached.Data;
            }
        }
        catch { }

        using var reader = new AudioFileReader(filePath);
        var data = new WaveformData();
        var sampleRate = reader.WaveFormat.SampleRate;
        var channels = reader.WaveFormat.Channels;
        var duration = Math.Max(.001, reader.TotalTime.TotalSeconds);
        // Lei 2: pooling evita GC no caminho crítico de áudio (Carmack)
        var floatPool = System.Buffers.ArrayPool<float>.Shared;
        var complexPool = System.Buffers.ArrayPool<Complex>.Shared;
        var buffer = floatPool.Rent(FftSize * channels);
        var fft = complexPool.Rent(FftSize);
        try
        {

        for (var pointIndex = 0; pointIndex < pointCount; pointIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var center = duration * pointIndex / Math.Max(1, pointCount - 1);
            reader.CurrentTime = TimeSpan.FromSeconds(Math.Max(0, center - FftSize / (2d * sampleRate)));
            Array.Clear(buffer);
            var read = reader.Read(buffer, 0, buffer.Length);
            var frames = Math.Min(FftSize, read / Math.Max(1, channels));
            var peak = 0d;
            for (var frame = 0; frame < FftSize; frame++)
            {
                var mono = 0d;
                if (frame < frames)
                {
                    for (var channel = 0; channel < channels; channel++) mono += buffer[frame * channels + channel];
                    mono /= channels;
                }
                peak = Math.Max(peak, Math.Abs(mono));
                var windowed = mono * HammingCache[frame];
                fft[frame].X = (float)windowed;
                fft[frame].Y = 0;
            }

            FastFourierTransform.FFT(true, 11, fft);
            var low = 0d;
            var mid = 0d;
            var high = 0d;
            for (var bin = 1; bin < FftSize / 2; bin++)
            {
                var frequency = bin * sampleRate / (double)FftSize;
                var magnitude = Math.Sqrt(fft[bin].X * fft[bin].X + fft[bin].Y * fft[bin].Y);
                if (frequency < 250) low += magnitude;
                else if (frequency < 4000) mid += magnitude;
                else high += magnitude;
            }
            data.Points.Add(new WaveformPoint(peak, low, mid, high));
        }

        Normalize(data);
        // Micro-opt: single-pass sem Skip/Take/Average (16x enumeradores + closures).
        data.SegmentEnergy = new List<double>(16);
        var total = data.Points.Count;
        for (var segment = 0; segment < 16; segment++)
        {
            var start = segment * total / 16;
            var end = Math.Max(start + 1, (segment + 1) * total / 16);
            var sum = 0d;
            for (var i = start; i < end && i < total; i++) sum += data.Points[i].Amplitude;
            data.SegmentEnergy.Add(sum / Math.Max(1, end - start));
        }

        string? temporary = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(_cacheFolder);
            var cached = new CachedWaveform { FileSize = file.Length, LastWriteUtc = file.LastWriteTimeUtc, Data = data };
            temporary = cachePath + $".{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(cached, _jsonOptions), Encoding.UTF8);
            File.Move(temporary, cachePath, true);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Debug.WriteLine($"Cache de waveform ignorado: {ex.Message}");
        }
        finally
        {
            try { if (temporary is not null && File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        }
        }
        finally
        {
            floatPool.Return(buffer);
            complexPool.Return(fft);
        }
        return data;
    }

    private static void Normalize(WaveformData data)
    {
        // Micro-opt: 1 passada coleta 4 colunas (antes: 4x Select+closure+enumerador) + Sort pooled fundido.
        var n = data.Points.Count;
        if (n == 0) return;
        var pool = System.Buffers.ArrayPool<double>.Shared;
        var amp = pool.Rent(n);
        var low = pool.Rent(n);
        var mid = pool.Rent(n);
        var high = pool.Rent(n);
        try
        {
            for (var i = 0; i < n; i++)
            {
                var p = data.Points[i];
                amp[i] = p.Amplitude; low[i] = p.Low; mid[i] = p.Mid; high[i] = p.High;
            }
            var amplitudeScale = PercentileSorted(amp, n, .97);
            var lowScale = PercentileSorted(low, n, .95);
            var midScale = PercentileSorted(mid, n, .95);
            var highScale = PercentileSorted(high, n, .95);
            var reshaped = new List<WaveformPoint>(n);
            foreach (var point in data.Points)
                reshaped.Add(new WaveformPoint(
                    Shape(point.Amplitude / amplitudeScale), Shape(point.Low / lowScale),
                    Shape(point.Mid / midScale), Shape(point.High / highScale)));
            data.Points = reshaped;
        }
        finally
        {
            pool.Return(amp); pool.Return(low); pool.Return(mid); pool.Return(high);
        }
    }

    private static double PercentileSorted(double[] values, int count, double percentile)
    {
        var span = new Span<double>(values, 0, count);
        span.Sort();
        var k = (int)Math.Clamp(Math.Round((count - 1) * percentile), 0, count - 1);
        return Math.Max(1e-9, span[k]);
    }

    // Regra Mestra: medir primeiro — n=64..1400, Array.Sort O(n log n) é simples e suficiente; pool evita LINQ alloc
    private static double Percentile(IEnumerable<double> values, double percentile)
    {
        var pool = System.Buffers.ArrayPool<double>.Shared;
        double[] rented;
        int count;
        if (values is ICollection<double> c)
        {
            rented = pool.Rent(c.Count);
            count = c.Count;
            var i = 0;
            foreach (var v in c) rented[i++] = v;
        }
        else
        {
            var tmp = values.ToArray();
            rented = pool.Rent(tmp.Length);
            Array.Copy(tmp, rented, tmp.Length);
            count = tmp.Length;
        }
        if (count == 0) { pool.Return(rented); return 1e-9; }
        try
        {
            var span = new Span<double>(rented, 0, count);
            span.Sort();
            var k = (int)Math.Clamp(Math.Round((count - 1) * percentile), 0, count - 1);
            return Math.Max(1e-9, span[k]);
        }
        finally { pool.Return(rented); }
    }

    private static double Shape(double value) => Math.Clamp(Math.Sqrt(Math.Max(0, value)), 0, 1);

    private string CachePath(string filePath, int points)
    {
        var identity = Path.GetFullPath(filePath).ToUpperInvariant() + "|" + points + "|v2";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return Path.Combine(_cacheFolder, hash + ".json");
    }

    private sealed class CachedWaveform
    {
        public long FileSize { get; set; }
        public DateTime LastWriteUtc { get; set; }
        public WaveformData Data { get; set; } = new();
    }
}
