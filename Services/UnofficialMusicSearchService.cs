using System.Diagnostics;
using System.IO;
using System.Text.Json;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>Best-effort public search only; yt-dlp extracts metadata and never downloads audio.</summary>
public sealed class UnofficialMusicSearchService
{
    private readonly string _executable;
    private const int MaxOutputChars = 4_000_000;

    public UnofficialMusicSearchService(string? executable = null) =>
        _executable = executable ?? Path.Combine(AppContext.BaseDirectory, "Tools", "YtDlp", "yt-dlp.exe");

    public async Task<IReadOnlyList<MetadataCandidate>> SearchAsync(string source, TrackItem track, CancellationToken token)
    {
        if (source is not ("YouTube" or "SoundCloud")) throw new ArgumentOutOfRangeException(nameof(source));
        if (!File.Exists(_executable)) throw new FileNotFoundException("O mecanismo de pesquisa não está instalado junto do TagForge.", _executable);
        var parsed = new BatchFilenameParser().ParsePath(track.FilePath);
        var artist = string.IsNullOrWhiteSpace(track.Artist) ? parsed.Artist : track.Artist;
        var title = string.IsNullOrWhiteSpace(track.Title) ? parsed.LookupTitle : track.Title;
        var terms = new[] { artist, title, parsed.Remixer, parsed.Version, parsed.IsBootleg ? "bootleg" : "", parsed.IsMashup ? "mashup" : "" }
            .Where(value => !string.IsNullOrWhiteSpace(value));
        var query = string.Join(' ', terms).Trim();
        if (query.Length == 0) return [];

        var hits = new List<MetadataCandidate>();
        var core = string.IsNullOrWhiteSpace(parsed.LookupTitle) ? title : parsed.LookupTitle;
        var version = new[] { parsed.Remixer, parsed.Version }.Where(v => !string.IsNullOrWhiteSpace(v)).ToArray();
        var queries = new[] { query, string.Join(" ", new[] { core }.Concat(version)), core };
        bool Matches(MetadataCandidate c, string value) => !string.IsNullOrWhiteSpace(value) &&
            $"{c.Artist} {c.Title}".Contains(value, StringComparison.OrdinalIgnoreCase);
        foreach (var term in queries.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase)
                     .Take(source == "SoundCloud" ? 3 : 2))
        {
            try { hits.AddRange(await QueryAsync(source, term, token)); }
            catch (Exception ex) when (hits.Count > 0 && ex is not OperationCanceledException)
            {
                hits[0].MatchReason += " · Consulta complementar indisponível";
                break;
            }
            if (hits.Any(c => Matches(c, core) && version.All(v => Matches(c, v))
                && (version.Length > 0 || Matches(c, artist)))) break;
        }
        return hits.DistinctBy(c => c.SourceUrl).OrderByDescending(c => Matches(c, core))
            .ThenByDescending(c => version.Count(v => Matches(c, v)))
            .ThenByDescending(c => Matches(c, artist))
            .ThenBy(c => c.DurationSeconds > 0 && track.Duration.TotalSeconds > 0
                ? Math.Abs(track.Duration.TotalSeconds - c.DurationSeconds) : double.MaxValue)
            .Take(10).ToArray();
    }

    internal async Task<IReadOnlyList<MetadataCandidate>> QueryAsync(string source, string query, CancellationToken token)
    {
        var prefix = source == "YouTube" ? "ytsearch8:" : "scsearch8:";
        var start = new ProcessStartInfo(_executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in new[] { "--ignore-config", "--skip-download", "--flat-playlist", "--dump-single-json", "--no-warnings", "--no-progress", "--no-playlist", prefix + query })
            start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        if (!process.Start()) throw new InvalidOperationException("Não foi possível iniciar a pesquisa pública.");
        using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { } });
        var stdout = process.StandardOutput.ReadToEndAsync(token);
        var stderr = process.StandardError.ReadToEndAsync(token);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(50));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"A pesquisa pública em {source} excedeu 50 segundos.");
        }
        var json = await stdout;
        var error = await stderr;
        token.ThrowIfCancellationRequested();
        if (json.Length > MaxOutputChars) throw new InvalidDataException("A resposta de pesquisa excedeu o limite de segurança.");
        if (process.ExitCode != 0 && string.IsNullOrWhiteSpace(json))
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? $"{source} não retornou resultados." : error.Trim());
        if (string.IsNullOrWhiteSpace(json)) return [];

        return ParseResults(source, "", json);
    }

    public static IReadOnlyList<MetadataCandidate> ParseResults(string source, string currentArtist, string json)
    {
        if (source is not ("YouTube" or "SoundCloud")) throw new ArgumentOutOfRangeException(nameof(source));
        if (json.Length > MaxOutputChars) throw new InvalidDataException("A resposta de pesquisa excedeu o limite de segurança.");
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var entries = root.TryGetProperty("entries", out var found) && found.ValueKind == JsonValueKind.Array
            ? found.EnumerateArray().ToArray() : [root];
        var output = new List<MetadataCandidate>();
        foreach (var entry in entries.Take(8))
        {
            var rawTitle = Read(entry, "title");
            var url = Read(entry, "webpage_url");
            if (string.IsNullOrWhiteSpace(url)) url = Read(entry, "url");
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(rawTitle)) continue;
            var parsedTitle = new BatchFilenameParser().ParsePath(rawTitle + ".mp3");
            var uploader = First(Read(entry, "uploader"), Read(entry, "channel"), Read(entry, "uploader_id"));
            var duration = entry.TryGetProperty("duration", out var durationNode) && durationNode.TryGetDouble(out var seconds) ? seconds : 0;
            var views = entry.TryGetProperty("view_count", out var viewNode) && viewNode.TryGetInt64(out var count) ? count : 0;
            output.Add(new MetadataCandidate
            {
                Artist = string.IsNullOrWhiteSpace(parsedTitle.Artist) ? currentArtist : parsedTitle.Artist,
                Title = parsedTitle.Title,
                DurationSeconds = duration,
                Source = $"{source} (busca pública; não oficial)",
                SourceUrl = url,
                RemoteScore = 0,
                Confidence = 0,
                IndependentSourceCount = 0,
                MatchReason = $"Título publicado: {rawTitle} · Perfil/canal: {uploader}{(views > 0 ? $" · {views:N0} visualizações" : "")}{(duration > 0 ? $" · {TimeSpan.FromSeconds(duration):m\\:ss}" : "")}"
            });
        }
        return output;
    }
    private static string Read(JsonElement item, string name) =>
        item.TryGetProperty(name, out var node) && node.ValueKind == JsonValueKind.String ? node.GetString() ?? "" : "";
    private static string First(params string[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "perfil não identificado";
}
