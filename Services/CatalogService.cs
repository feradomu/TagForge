using System.Net.Http;
using System.Text.Json;
using CueForge.Models;

namespace CueForge.Services;

public sealed class CatalogService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(25) };

    public CatalogService() => _http.DefaultRequestHeaders.UserAgent.ParseAdd("TagForge/2.43.0-beta.2");

    public async Task<IReadOnlyList<MetadataCandidate>> SearchDeezerAsync(string artist, string title, CancellationToken cancellationToken)
    {
        var query = string.Join(' ', new[] { artist, title }.Where(value => !string.IsNullOrWhiteSpace(value)));
        if (string.IsNullOrWhiteSpace(query)) return [];
        var url = $"https://api.deezer.com/search?q={Uri.EscapeDataString(query)}&limit=10";
        using var response = await _http.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
        if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return [];

        var results = new List<MetadataCandidate>();
        foreach (var item in data.EnumerateArray())
            results.Add(ParseDeezer(item, "Deezer"));
        return results;
    }

    public async Task<IReadOnlyList<MetadataCandidate>> LookupDeezerIsrcAsync(string isrc, CancellationToken cancellationToken)
    {
        var clean = new string(isrc.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (clean.Length != 12) return [];
        using var response = await _http.GetAsync($"https://api.deezer.com/track/isrc:{Uri.EscapeDataString(clean)}", cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
        if (document.RootElement.TryGetProperty("error", out _)) return [];
        return [ParseDeezer(document.RootElement, "Deezer (ISRC)")];
    }

    public async Task<IReadOnlyList<MetadataCandidate>> SearchAppleAsync(string artist, string title, CancellationToken cancellationToken)
    {
        var query = string.Join(' ', new[] { artist, title }.Where(value => !string.IsNullOrWhiteSpace(value)));
        if (string.IsNullOrWhiteSpace(query)) return [];
        var url = $"https://itunes.apple.com/search?term={Uri.EscapeDataString(query)}&media=music&entity=song&limit=10&country=BR";
        using var response = await _http.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
        if (!document.RootElement.TryGetProperty("results", out var data) || data.ValueKind != JsonValueKind.Array) return [];

        var results = new List<MetadataCandidate>();
        foreach (var item in data.EnumerateArray())
        {
            var releaseDate = item.TryGetProperty("releaseDate", out var date) ? date.GetString() ?? "" : "";
            var candidate = new MetadataCandidate
            {
                Title = item.TryGetProperty("trackName", out var trackTitle) ? trackTitle.GetString() ?? "" : "",
                Artist = item.TryGetProperty("artistName", out var artistName) ? artistName.GetString() ?? "" : "",
                Album = item.TryGetProperty("collectionName", out var albumTitle) ? albumTitle.GetString() ?? "" : "",
                Genre = item.TryGetProperty("primaryGenreName", out var genre) ? genre.GetString() ?? "" : "",
                TrackNumber = item.TryGetProperty("trackNumber", out var trackNumber) && trackNumber.TryGetInt32(out var number) ? number : 0,
                DurationSeconds = item.TryGetProperty("trackTimeMillis", out var duration) && duration.TryGetDouble(out var milliseconds) ? milliseconds / 1000d : 0,
                Year = releaseDate.Length >= 4 && int.TryParse(releaseDate[..4], out var year) ? year : 0,
                RemoteScore = 70,
                Source = "Apple Music/iTunes",
                ArtworkUrl = item.TryGetProperty("artworkUrl100", out var art) ? art.GetString() ?? "" : "",
                SourceUrl = item.TryGetProperty("trackViewUrl", out var trackUrl) ? trackUrl.GetString() ?? "" : ""
            };
            candidate.AlbumArtist = candidate.Artist;
            results.Add(candidate);
        }
        return results;
    }

    public async Task<IReadOnlyList<MetadataCandidate>> SearchDiscogsAsync(
        string artist, string title, string token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(token)) return [];
        var url = $"https://api.discogs.com/database/search?type=release&per_page=6&artist={Uri.EscapeDataString(artist)}&track={Uri.EscapeDataString(title)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Discogs", $"token={token.Trim()}");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var search = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
        if (!search.RootElement.TryGetProperty("results", out var releases) || releases.ValueKind != JsonValueKind.Array) return [];

        var results = new List<MetadataCandidate>();
        foreach (var hit in releases.EnumerateArray().Take(4))
        {
            if (!hit.TryGetProperty("id", out var id) || !id.TryGetInt64(out var releaseId)) continue;
            using var releaseRequest = new HttpRequestMessage(HttpMethod.Get, $"https://api.discogs.com/releases/{releaseId}");
            releaseRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Discogs", $"token={token.Trim()}");
            using var releaseResponse = await _http.SendAsync(releaseRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!releaseResponse.IsSuccessStatusCode) continue;
            using var release = JsonDocument.Parse(await releaseResponse.Content.ReadAsStreamAsync(cancellationToken));
            var root = release.RootElement;
            var releaseArtist = ReadDiscogsArtists(root);
            var album = root.TryGetProperty("title", out var albumTitle) ? albumTitle.GetString() ?? "" : "";
            var year = root.TryGetProperty("year", out var yearElement) && yearElement.TryGetInt32(out var parsedYear) ? parsedYear : 0;
            var genres = ReadStringArray(root, "genres").Concat(ReadStringArray(root, "styles")).Distinct(StringComparer.OrdinalIgnoreCase);
            if (!root.TryGetProperty("tracklist", out var tracklist) || tracklist.ValueKind != JsonValueKind.Array) continue;
            foreach (var track in tracklist.EnumerateArray())
            {
                var trackTitle = track.TryGetProperty("title", out var trackTitleElement) ? trackTitleElement.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(trackTitle)) continue;
                var trackArtists = ReadDiscogsArtists(track);
                var duration = track.TryGetProperty("duration", out var durationElement) ? ParseDiscogsDuration(durationElement.GetString()) : 0;
                results.Add(new MetadataCandidate
                {
                    Artist = string.IsNullOrWhiteSpace(trackArtists) ? releaseArtist : trackArtists,
                    AlbumArtist = releaseArtist, Title = trackTitle, Album = album, Genre = string.Join("; ", genres.Take(4)),
                    Year = year, DurationSeconds = duration, RemoteScore = 64, Source = "Discogs",
                    SourceUrl = root.TryGetProperty("uri", out var uri) ? $"https://www.discogs.com{uri.GetString()}" : ""
                });
            }
        }
        return results;
    }

    private static IEnumerable<string> ReadStringArray(JsonElement root, string name) =>
        root.TryGetProperty(name, out var values) && values.ValueKind == JsonValueKind.Array
            ? values.EnumerateArray().Select(value => value.GetString() ?? "").Where(value => !string.IsNullOrWhiteSpace(value)).ToArray()
            : [];

    private static string ReadDiscogsArtists(JsonElement root)
    {
        if (!root.TryGetProperty("artists", out var artists) || artists.ValueKind != JsonValueKind.Array) return "";
        return string.Concat(artists.EnumerateArray().Select(artist =>
        {
            var name = artist.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? "" : "";
            var join = artist.TryGetProperty("join", out var joinElement) ? joinElement.GetString() ?? "" : "";
            return System.Text.RegularExpressions.Regex.Replace(name, @"\s+\(\d+\)$", "") + (string.IsNullOrWhiteSpace(join) ? "" : $" {join} ");
        })).Trim();
    }

    private static double ParseDiscogsDuration(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return 0;
        var parts = value.Split(':');
        if (parts.Length != 2 || !double.TryParse(parts[0], out var minutes) || !double.TryParse(parts[1], out var seconds)) return 0;
        return minutes * 60 + seconds;
    }

    private static MetadataCandidate ParseDeezer(JsonElement item, string source)
    {
        var candidate = new MetadataCandidate
        {
            Title = item.TryGetProperty("title", out var trackTitle) ? trackTitle.GetString() ?? "" : "",
            Artist = item.TryGetProperty("artist", out var artistObject) && artistObject.TryGetProperty("name", out var artistName) ? artistName.GetString() ?? "" : "",
            Album = item.TryGetProperty("album", out var albumObject) && albumObject.TryGetProperty("title", out var albumTitle) ? albumTitle.GetString() ?? "" : "",
            Isrc = item.TryGetProperty("isrc", out var isrc) ? isrc.GetString() ?? "" : "",
            DurationSeconds = item.TryGetProperty("duration", out var duration) && duration.TryGetDouble(out var seconds) ? seconds : 0,
            RemoteScore = item.TryGetProperty("rank", out var rank) && rank.TryGetDouble(out var popularity) ? Math.Clamp(popularity / 10_000d, 0, 100) : 70,
            Source = source
        };
        candidate.SourceUrl = item.TryGetProperty("link", out var link) ? link.GetString() ?? "" : "";
        if (item.TryGetProperty("album", out var coverAlbum) && coverAlbum.TryGetProperty("cover_xl", out var cover))
            candidate.ArtworkUrl = cover.GetString() ?? "";
        candidate.AlbumArtist = candidate.Artist;
        return candidate;
    }

    public void Dispose() => _http.Dispose();
}
