using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NAudio.Wave;

namespace CueForge.Services;

public sealed record DecodedAudioHash(
    string Sha256,
    string NormalizedSha256,
    int SampleRate,
    int Channels,
    long SampleCount,
    long AudibleSampleCount,
    TimeSpan Duration,
    double Peak)
{
    public bool FromCache { get; init; }
}

/// <summary>
/// Hash do PCM canônico, independente de tags. É uma prova forte para fontes
/// lossless com mesma taxa/canais; codecs lossy devem ser comparados por fingerprint.
/// </summary>
public sealed class DecodedAudioHashService
{
    private const float AudibleHashThreshold = 0.000001f;
    private const string CacheVersion = "decoded-audio-hash-v2";
    private readonly string? _cacheFolder;
    private readonly JsonSerializerOptions _json = new() { WriteIndented = false };

    public DecodedAudioHashService(string? cacheFolder = null)
    {
        var folder = cacheFolder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CueForge", "Cache", "DecodedAudioHash");
        try
        {
            Directory.CreateDirectory(folder);
            _cacheFolder = folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Cache de hash PCM desativado: {ex.Message}");
            _cacheFolder = null;
        }
    }

    public async Task<DecodedAudioHash> ComputeAsync(string path, CancellationToken token = default)
    {
        var cached = await TryReadCacheAsync(path, token).ConfigureAwait(false);
        if (cached is not null) return cached with { FromCache = true };

        var result = await Task.Run(() => Compute(path, token), token).ConfigureAwait(false);
        await TryWriteCacheAsync(path, result, token).ConfigureAwait(false);
        return result;
    }

    private static DecodedAudioHash Compute(string path, CancellationToken token)
    {
        using var reader = new AudioFileReader(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header, reader.WaveFormat.SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], reader.WaveFormat.Channels);
        hash.AppendData(header);

        var samples = new float[16_384];
        var bytes = new byte[samples.Length * 3];
        long count = 0;
        long firstAudible = -1;
        long lastAudible = -1;
        var peak = 0f;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var read = reader.Read(samples, 0, samples.Length);
            if (read <= 0) break;
            for (var index = 0; index < read; index++)
            {
                var quantized = (int)Math.Round(Math.Clamp(samples[index], -1f, 1f) * 8_388_607d);
                bytes[index * 3] = (byte)quantized;
                bytes[index * 3 + 1] = (byte)(quantized >> 8);
                bytes[index * 3 + 2] = (byte)(quantized >> 16);
                var absolute = Math.Abs(samples[index]);
                if (absolute > AudibleHashThreshold)
                {
                    firstAudible = firstAudible < 0 ? count + index : firstAudible;
                    lastAudible = count + index;
                }
                peak = Math.Max(peak, absolute);
            }
            hash.AppendData(bytes, 0, read * 3);
            count += read;
        }
        var duration = TimeSpan.FromSeconds(count / (double)(reader.WaveFormat.SampleRate * reader.WaveFormat.Channels));
        var rawHash = Convert.ToHexString(hash.GetHashAndReset());
        var audibleCount = firstAudible >= 0 && lastAudible >= firstAudible ? lastAudible - firstAudible + 1 : 0;
        var normalizedHash = audibleCount <= 0 || peak <= AudibleHashThreshold
            ? ""
            : ComputeNormalizedHash(path, reader.WaveFormat.SampleRate, reader.WaveFormat.Channels, firstAudible, lastAudible, peak, token);
        return new(rawHash, normalizedHash, reader.WaveFormat.SampleRate,
            reader.WaveFormat.Channels, count, audibleCount, duration, peak);
    }

    private static string ComputeNormalizedHash(
        string path,
        int sampleRate,
        int channels,
        long firstAudible,
        long lastAudible,
        float peak,
        CancellationToken token)
    {
        using var reader = new AudioFileReader(path);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> header = stackalloc byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(header, sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], channels);
        BinaryPrimitives.WriteInt64LittleEndian(header[8..], lastAudible - firstAudible + 1);
        hash.AppendData(header);

        const int windowSize = 1024;
        var samples = new float[16_384];
        var bytes = new byte[samples.Length / windowSize + 2];
        long offset = 0;
        var windowEnergy = 0d;
        var windowSamples = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var read = reader.Read(samples, 0, samples.Length);
            if (read <= 0) break;
            var written = 0;
            for (var index = 0; index < read; index++)
            {
                var sampleIndex = offset + index;
                if (sampleIndex < firstAudible || sampleIndex > lastAudible) continue;
                var normalized = samples[index] / peak;
                windowEnergy += normalized * normalized;
                windowSamples++;
                if (windowSamples < windowSize) continue;

                bytes[written++] = QuantizeWindowEnergy(windowEnergy, windowSamples);
                windowEnergy = 0;
                windowSamples = 0;
            }
            if (written > 0) hash.AppendData(bytes, 0, written);
            offset += read;
        }
        if (windowSamples >= windowSize / 4)
        {
            bytes[0] = QuantizeWindowEnergy(windowEnergy, windowSamples);
            hash.AppendData(bytes, 0, 1);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static byte QuantizeWindowEnergy(double energy, int samples)
    {
        var rms = Math.Sqrt(energy / Math.Max(1, samples));
        return (byte)Math.Clamp((int)Math.Round(rms * 255d), 0, 255);
    }

    private async Task<DecodedAudioHash?> TryReadCacheAsync(string path, CancellationToken token)
    {
        try
        {
            if (_cacheFolder is null) return null;
            var file = new FileInfo(path);
            var cachePath = CachePath(path);
            if (!file.Exists || !File.Exists(cachePath)) return null;
            await using var stream = File.OpenRead(cachePath);
            var cached = await JsonSerializer.DeserializeAsync<CachedDecodedAudioHash>(stream, _json, token).ConfigureAwait(false);
            return cached is not null &&
                   cached.Version == CacheVersion &&
                   cached.FileSize == file.Length &&
                   cached.LastWriteUtc == file.LastWriteTimeUtc
                ? cached.Hash
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Debug.WriteLine($"Cache de hash PCM ignorado: {ex.Message}");
            return null;
        }
    }

    private async Task TryWriteCacheAsync(string path, DecodedAudioHash hash, CancellationToken token)
    {
        try
        {
            if (_cacheFolder is null) return;
            var file = new FileInfo(path);
            if (!file.Exists) return;
            var cached = new CachedDecodedAudioHash(CacheVersion, file.Length, file.LastWriteTimeUtc, hash with { FromCache = false });
            var destination = CachePath(path);
            var temporary = destination + ".tmp";
            await using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 8192, FileOptions.Asynchronous))
                await JsonSerializer.SerializeAsync(stream, cached, _json, token).ConfigureAwait(false);
            File.Move(temporary, destination, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Cache de hash PCM não gravado: {ex.Message}");
        }
    }

    private string CachePath(string path) => Path.Combine(_cacheFolder!,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant()))) + ".json");

    private sealed record CachedDecodedAudioHash(string Version, long FileSize, DateTime LastWriteUtc, DecodedAudioHash Hash);
}
