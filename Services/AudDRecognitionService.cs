using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CueForge.Models;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace CueForge.Services;

/// <summary>Reconhecimento acústico comercial de fallback. Envia somente um recorte WAV curto.</summary>
public sealed class AudDRecognitionService : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _cacheFolder;

    public AudDRecognitionService(HttpClient? httpClient = null, string? cacheFolder = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(35) };
        _cacheFolder = cacheFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "Cache", "AudD");
        Directory.CreateDirectory(_cacheFolder);
    }

    public async Task<MetadataCandidate?> IdentifyAsync(string path, string apiToken, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(apiToken) || !File.Exists(path)) return null;
        var info = new FileInfo(path);
        var cacheKey = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        var cachePath = Path.Combine(_cacheFolder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cacheKey))) + ".json");
        var cached = await ReadCacheAsync(cachePath, token);
        if (cached is not null) return cached;

        var clipPath = Path.Combine(Path.GetTempPath(), $"tagforge-audd-{Guid.NewGuid():N}.wav");
        try
        {
            await Task.Run(() => CreateRecognitionClip(path, clipPath), token);
            await using var stream = File.OpenRead(clipPath);
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(apiToken.Trim()), "api_token");
            form.Add(new StringContent("musicbrainz,apple_music,spotify,deezer"), "return");
            using var audio = new StreamContent(stream);
            audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
            form.Add(audio, "file", "tagforge-recognition.wav");
            using var response = await _http.PostAsync("https://api.audd.io/", form, token);
            response.EnsureSuccessStatusCode();
            await using var responseStream = await response.Content.ReadAsStreamAsync(token);
            using var document = await JsonDocument.ParseAsync(responseStream, cancellationToken: token);
            var root = document.RootElement;
            if (!root.TryGetProperty("status", out var status) || status.GetString() != "success")
                throw new InvalidDataException(ReadApiError(root));
            if (!root.TryGetProperty("result", out var result) || result.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                return null;
            var candidate = Parse(result);
            await File.WriteAllTextAsync(cachePath, JsonSerializer.Serialize(candidate), token);
            return candidate;
        }
        finally
        {
            try { if (File.Exists(clipPath)) File.Delete(clipPath); } catch { }
        }
    }

    private static void CreateRecognitionClip(string sourcePath, string destinationPath)
    {
        using var reader = new AudioFileReader(sourcePath);
        var start = reader.TotalTime.TotalSeconds >= 75 ? Math.Min(45, reader.TotalTime.TotalSeconds * 0.30) : Math.Max(0, reader.TotalTime.TotalSeconds * 0.18);
        reader.CurrentTime = TimeSpan.FromSeconds(start);
        ISampleProvider samples = reader;
        if (reader.WaveFormat.Channels > 1)
            samples = new StereoToMonoSampleProvider(samples) { LeftVolume = 0.5f, RightVolume = 0.5f };
        samples = new WdlResamplingSampleProvider(samples, 11025);
        var limited = new OffsetSampleProvider(samples) { Take = TimeSpan.FromSeconds(22) };
        WaveFileWriter.CreateWaveFile16(destinationPath, limited);
    }

    private static MetadataCandidate Parse(JsonElement result)
    {
        var artist = Text(result, "artist");
        var candidate = new MetadataCandidate
        {
            Artist = artist, AlbumArtist = artist, Title = Text(result, "title"), Album = Text(result, "album"),
            Isrc = ReadIsrc(result), Year = ReadYear(Text(result, "release_date")),
            Source = "AudD (áudio)", SourceUrl = Text(result, "song_link"),
            RemoteScore = 94, FingerprintConfidence = 92, IndependentSourceCount = 1,
            MatchReason = "áudio reconhecido na base comercial AudD"
        };
        if (result.TryGetProperty("spotify", out var spotify))
        {
            if (string.IsNullOrWhiteSpace(candidate.Isrc)) candidate.Isrc = ReadIsrc(spotify);
            if (spotify.TryGetProperty("duration_ms", out var duration) && duration.TryGetDouble(out var ms)) candidate.DurationSeconds = ms / 1000d;
        }
        return candidate;
    }

    private static string ReadIsrc(JsonElement value)
    {
        if (value.TryGetProperty("isrc", out var direct)) return direct.GetString() ?? "";
        if (value.TryGetProperty("external_ids", out var ids) && ids.TryGetProperty("isrc", out var nested)) return nested.GetString() ?? "";
        return "";
    }

    private static int ReadYear(string date) => date.Length >= 4 && int.TryParse(date[..4], out var year) ? year : 0;
    private static string Text(JsonElement value, string name) => value.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() ?? "" : "";
    private static string ReadApiError(JsonElement root) => root.TryGetProperty("error", out var error) && error.TryGetProperty("error_message", out var message) ? message.GetString() ?? "AudD recusou a consulta." : "AudD recusou a consulta.";

    private static async Task<MetadataCandidate?> ReadCacheAsync(string path, CancellationToken token)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<MetadataCandidate>(await File.ReadAllTextAsync(path, token)) : null; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public void Dispose() => _http.Dispose();
}
