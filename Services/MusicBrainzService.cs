using System.Net.Http;
using System.Text.Json;
using CueForge.Models;

namespace CueForge.Services;

public sealed class MusicBrainzService : IDisposable
{
    private readonly HttpClient _http = new()
    {
        BaseAddress = new Uri("https://musicbrainz.org/ws/2/"),
        Timeout = TimeSpan.FromSeconds(25)
    };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _lastRequest = DateTime.MinValue;

    public void SetContact(string contact)
    {
        _http.DefaultRequestHeaders.UserAgent.Clear();
        var clean = new string((contact ?? "").Where(character => character is >= ' ' and <= '~' && character is not '(' and not ')').ToArray()).Trim();
        var value = string.IsNullOrWhiteSpace(clean) ? "TagForge/2.43.0-beta.2" : $"TagForge/2.43.0-beta.2 ({clean[..Math.Min(clean.Length, 120)]})";
        if (!_http.DefaultRequestHeaders.UserAgent.TryParseAdd(value))
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("TagForge/2.43.0-beta.2");
    }

    public async Task<MetadataCandidate?> SearchAsync(string artist, string title, CancellationToken cancellationToken)
        => (await SearchCandidatesAsync(artist, title, cancellationToken)).FirstOrDefault();

    public async Task<IReadOnlyList<MetadataCandidate>> SearchCandidatesAsync(string artist, string title, CancellationToken cancellationToken)
        => await SearchCandidatesAsync(artist, title, 0, cancellationToken);

    public async Task<IReadOnlyList<MetadataCandidate>> SearchCandidatesAsync(string artist, string title, double durationSeconds, CancellationToken cancellationToken)
    {
        var query = string.IsNullOrWhiteSpace(artist)
            ? $"recording:\"{Escape(title)}\""
            : $"recording:\"{Escape(title)}\" AND artist:\"{Escape(artist)}\"";
        if (durationSeconds > 0)
            query += $" AND qdur:{Math.Round(durationSeconds / 2d, MidpointRounding.AwayFromZero):0}";
        var url = $"recording?query={Uri.EscapeDataString(query)}&fmt=json&limit=10";
        using var document = await GetJsonAsync(url, cancellationToken);
        if (!document.RootElement.TryGetProperty("recordings", out var recordings)) return [];

        var candidates = new List<MetadataCandidate>();
        foreach (var recording in recordings.EnumerateArray())
        {
            var candidate = ParseRecording(recording, "MusicBrainz");
            if (candidate is not null) candidates.Add(candidate);
        }
        if (candidates.Count > 0 || durationSeconds <= 0) return candidates;
        // Metadados de duração podem divergir em intros/outros; uma segunda busca preserva
        // a descoberta, mas o ranking local continuará penalizando a diferença.
        var fallbackQuery = string.IsNullOrWhiteSpace(artist)
            ? $"recording:\"{Escape(title)}\""
            : $"recording:\"{Escape(title)}\" AND artistname:\"{Escape(artist)}\"";
        using var fallback = await GetJsonAsync($"recording?query={Uri.EscapeDataString(fallbackQuery)}&fmt=json&limit=10", cancellationToken);
        if (!fallback.RootElement.TryGetProperty("recordings", out var fallbackRecordings)) return [];
        return fallbackRecordings.EnumerateArray().Select(recording => ParseRecording(recording, "MusicBrainz (busca ampliada)"))
            .Where(candidate => candidate is not null).Cast<MetadataCandidate>().ToArray();
    }

    public async Task<MetadataCandidate?> LookupRecordingAsync(string recordingId, double confidence, CancellationToken cancellationToken)
    {
        var url = $"recording/{Uri.EscapeDataString(recordingId)}?inc=artist-credits+releases+release-groups+isrcs+genres+tags&fmt=json";
        using var document = await GetJsonAsync(url, cancellationToken);
        var result = ParseRecording(document.RootElement, "AcoustID + MusicBrainz");
        if (result is not null)
        {
            result.Confidence = confidence;
            result.FingerprintConfidence = confidence;
        }
        return result;
    }

    public async Task<IReadOnlyList<MetadataCandidate>> LookupIsrcAsync(string isrc, CancellationToken cancellationToken)
    {
        var clean = new string(isrc.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (clean.Length != 12) return [];
        var query = $"isrc:{clean}";
        var url = $"recording?query={Uri.EscapeDataString(query)}&fmt=json&limit=10";
        using var document = await GetJsonAsync(url, cancellationToken);
        if (!document.RootElement.TryGetProperty("recordings", out var recordings) || recordings.ValueKind != JsonValueKind.Array) return [];
        var candidates = recordings.EnumerateArray().Select(recording => ParseRecording(recording, "MusicBrainz (ISRC)"))
            .Where(candidate => candidate is not null).Cast<MetadataCandidate>().ToArray();
        foreach (var candidate in candidates)
            if (string.IsNullOrWhiteSpace(candidate.Isrc)) candidate.Isrc = clean;
        return candidates;
    }

    private async Task<JsonDocument> GetJsonAsync(string relativeUrl, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            Exception? lastError = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    var wait = TimeSpan.FromMilliseconds(1100) - (DateTime.UtcNow - _lastRequest);
                    if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellationToken);
                    using var response = await _http.GetAsync(relativeUrl, cancellationToken);
                    _lastRequest = DateTime.UtcNow;
                    if ((int)response.StatusCode is 429 or 502 or 503 or 504)
                    {
                        lastError = new HttpRequestException($"MusicBrainz indisponível ({(int)response.StatusCode}).");
                        if (attempt < 2)
                        {
                            var retry = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMilliseconds(1400 * (attempt + 1));
                            await Task.Delay(retry, cancellationToken);
                            continue;
                        }
                    }
                    response.EnsureSuccessStatusCode();
                    return JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
                }
                catch (HttpRequestException ex) when (attempt < 2)
                {
                    lastError = ex;
                    await Task.Delay(TimeSpan.FromMilliseconds(900 * (attempt + 1)), cancellationToken);
                }
            }
            throw lastError ?? new HttpRequestException("MusicBrainz não respondeu após três tentativas.");
        }
        finally { _gate.Release(); }
    }

    private static MetadataCandidate? ParseRecording(JsonElement recording, string source)
    {
        if (!recording.TryGetProperty("title", out var titleElement)) return null;
        var artist = ReadArtistCredit(recording);
        JsonElement release = default;
        var hasRelease = recording.TryGetProperty("releases", out var releases) && releases.ValueKind == JsonValueKind.Array && releases.GetArrayLength() > 0;
        if (hasRelease) release = ChooseRelease(releases);
        var date = recording.TryGetProperty("first-release-date", out var firstDate) ? firstDate.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(date) && hasRelease && release.TryGetProperty("date", out var dateElement)) date = dateElement.GetString() ?? "";
        var year = date.Length >= 4 && int.TryParse(date[..4], out var parsedYear) ? parsedYear : 0;
        var score = recording.TryGetProperty("score", out var scoreElement) ? scoreElement.GetDouble() : 100;

        var genre = "";
        if (recording.TryGetProperty("genres", out var genres) && genres.ValueKind == JsonValueKind.Array && genres.GetArrayLength() > 0)
            genre = string.Join("; ", genres.EnumerateArray().Take(3).Select(g => g.TryGetProperty("name", out var n) ? n.GetString() : null).Where(v => !string.IsNullOrWhiteSpace(v)));
        if (string.IsNullOrWhiteSpace(genre) && recording.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array)
            genre = string.Join("; ", tags.EnumerateArray().OrderByDescending(t => t.TryGetProperty("count", out var c) ? c.GetInt32() : 0).Take(3)
                .Select(t => t.TryGetProperty("name", out var n) ? n.GetString() : null).Where(v => !string.IsNullOrWhiteSpace(v)));

        var isrc = recording.TryGetProperty("isrcs", out var isrcs) && isrcs.ValueKind == JsonValueKind.Array && isrcs.GetArrayLength() > 0
            ? isrcs[0].GetString() ?? "" : "";

        var recordingId = recording.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "";
        return new MetadataCandidate
        {
            Title = titleElement.GetString() ?? "",
            Artist = artist,
            AlbumArtist = hasRelease ? ReadArtistCredit(release) : artist,
            Album = hasRelease && release.TryGetProperty("title", out var album) ? album.GetString() ?? "" : "",
            Year = year,
            Genre = genre,
            RecordingId = recordingId,
            ReleaseId = hasRelease && release.TryGetProperty("id", out var releaseId) ? releaseId.GetString() ?? "" : "",
            Confidence = Math.Clamp(score, 0, 100),
            RemoteScore = Math.Clamp(score, 0, 100),
            DurationSeconds = recording.TryGetProperty("length", out var length) && length.TryGetDouble(out var milliseconds) ? milliseconds / 1000d : 0,
            Isrc = isrc,
            Source = source,
            SourceUrl = string.IsNullOrWhiteSpace(recordingId) ? "" : $"https://musicbrainz.org/recording/{recordingId}"
        };
    }

    private static JsonElement ChooseRelease(JsonElement releases) => releases.EnumerateArray()
        .OrderByDescending(release => release.TryGetProperty("status", out var status) && status.GetString()?.Equals("Official", StringComparison.OrdinalIgnoreCase) == true)
        .ThenBy(release => release.TryGetProperty("date", out var date) ? date.GetString() ?? "9999" : "9999", StringComparer.Ordinal)
        .First();

    private static string ReadArtistCredit(JsonElement element)
    {
        if (!element.TryGetProperty("artist-credit", out var credits)) return "";
        return string.Concat(credits.EnumerateArray().Select(c =>
        {
            var name = c.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            var join = c.TryGetProperty("joinphrase", out var j) ? j.GetString() ?? "" : "";
            return name + join;
        }));
    }

    private static string Escape(string text) => text.Replace("\\", " ").Replace("\"", " ").Trim();
    public void Dispose() { _http.Dispose(); _gate.Dispose(); }
}
