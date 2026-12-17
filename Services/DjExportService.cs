using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using System.IO;
using CueForge.Models;

namespace CueForge.Services;

public sealed class DjExportService
{
    public void ExportRekordboxXml(string destination, IReadOnlyList<TrackItem> tracks)
    {
        var validTracks = tracks.Where(track => File.Exists(track.FilePath)).ToList();
        var collection = new XElement("COLLECTION", new XAttribute("Entries", validTracks.Count));
        for (var index = 0; index < validTracks.Count; index++)
        {
            var track = validTracks[index];
            var id = index + 1;
            var node = new XElement("TRACK",
                new XAttribute("TrackID", id),
                new XAttribute("Name", track.Title),
                new XAttribute("Artist", track.Artist),
                new XAttribute("Album", track.Album),
                new XAttribute("Genre", track.Genre),
                new XAttribute("Kind", RekordboxKind(track.FilePath)),
                new XAttribute("Size", track.FileSize),
                new XAttribute("TotalTime", Math.Round(track.Duration.TotalSeconds)),
                new XAttribute("TrackNumber", track.TrackNumber),
                new XAttribute("Year", track.Year),
                new XAttribute("AverageBpm", Number(track.Bpm)),
                new XAttribute("DateAdded", track.LastModified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                new XAttribute("BitRate", track.Bitrate),
                new XAttribute("Comments", track.Comment),
                new XAttribute("Grouping", track.Grouping),
                new XAttribute("Label", track.Label),
                new XAttribute("Rating", track.Rating * 51),
                new XAttribute("Tonality", track.Key),
                new XAttribute("Location", BuildRekordboxLocation(track.FilePath)));

            if (track.Bpm > 0)
                node.Add(new XElement("TEMPO",
                    new XAttribute("Inizio", Number(track.BeatGridOffset)),
                    new XAttribute("Bpm", Number(track.Bpm)),
                    new XAttribute("Metro", "4/4"),
                    new XAttribute("Battito", "1")));

            foreach (var cue in track.CuePoints.OrderBy(cue => cue.HotCueSlot < 0 ? 99 : cue.HotCueSlot).ThenBy(cue => cue.PositionSeconds).Take(16))
            {
                var (red, green, blue) = ParseColor(cue.ColorHex);
                var isHotCue = cue.HotCueSlot >= 0;
                node.Add(new XElement("POSITION_MARK",
                    new XAttribute("Name", cue.Name),
                    new XAttribute("Type", "0"),
                    new XAttribute("Start", Number(cue.PositionSeconds)),
                    new XAttribute("Num", isHotCue ? cue.HotCueSlot : -1),
                    new XAttribute("Red", red),
                    new XAttribute("Green", green),
                    new XAttribute("Blue", blue)));
            }
            collection.Add(node);
        }

        var playlistTracks = validTracks.Select((_, index) => new XElement("TRACK", new XAttribute("Key", index + 1)));
        var root = new XElement("DJ_PLAYLISTS",
            new XAttribute("Version", "1.0.0"),
            new XElement("PRODUCT", new XAttribute("Name", "CueForge"), new XAttribute("Version", "2.0.0"), new XAttribute("Company", "CueForge")),
            collection,
            new XElement("PLAYLISTS", new XElement("NODE",
                new XAttribute("Type", "0"), new XAttribute("Name", "ROOT"), new XAttribute("Count", "1"),
                new XElement("NODE", new XAttribute("Name", "CueForge - Preparadas"), new XAttribute("Type", "1"),
                    new XAttribute("KeyType", "0"), new XAttribute("Entries", validTracks.Count), playlistTracks))));

        new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root).Save(destination);
    }

    public async Task ExportUniversalJsonAsync(string destination, IReadOnlyList<TrackItem> tracks, CancellationToken cancellationToken = default)
    {
        var document = new
        {
            format = "CueForge DJ Interchange",
            version = 1,
            exportedAt = DateTimeOffset.Now,
            tracks = tracks.Select(track => new
            {
                path = track.FilePath,
                track.Artist,
                track.Title,
                track.Album,
                track.Genre,
                bpm = track.Bpm,
                key = track.Key,
                energy = track.Energy,
                rating = track.Rating,
                grouping = track.Grouping,
                label = track.Label,
                mood = track.Mood,
                customTags = track.CustomTags,
                analysisSource = track.AnalysisSource,
                beatGridOffset = track.BeatGridOffset,
                beats = track.BeatTimes,
                downbeats = track.DownbeatTimes,
                cues = track.CuePoints.Select(cue => new
                {
                    cue.Name,
                    cue.Type,
                    time = cue.PositionSeconds,
                    color = cue.ColorHex,
                    confidence = cue.Confidence,
                    hotCueSlot = cue.HotCueSlot,
                    locked = cue.IsLocked
                })
            })
        };
        await using var output = File.Create(destination);
        await JsonSerializer.SerializeAsync(output, document, new JsonSerializerOptions { WriteIndented = true }, cancellationToken);
    }

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    public static string BuildRekordboxLocation(string filePath)
    {
        var normalized = Path.GetFullPath(filePath).Replace('\\', '/');
        if (normalized.StartsWith("//", StringComparison.Ordinal))
        {
            var uncParts = normalized.TrimStart('/').Split('/');
            if (uncParts.Length >= 2)
                return "file://" + uncParts[0] + "/" + string.Join("/", uncParts.Skip(1).Select(Uri.EscapeDataString));
        }
        var parts = normalized.Split('/').Select((part, index) => index == 0 && part.Length == 2 && part[1] == ':'
            ? part
            : Uri.EscapeDataString(part));
        return "file://localhost/" + string.Join("/", parts);
    }
    private static string RekordboxKind(string filePath) => Path.GetExtension(filePath).ToUpperInvariant() switch
    {
        ".MP3" => "MP3 File", ".WAV" => "WAV File", ".FLAC" => "FLAC File", ".M4A" => "M4A File",
        ".AAC" => "AAC File", ".AIFF" or ".AIF" => "AIFF File", ".OGG" => "OGG File", _ => "Audio File"
    };
    private static (int red, int green, int blue) ParseColor(string? value)
    {
        var text = (value ?? "").TrimStart('#');
        if (text.Length != 6 || !int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var color)) return (169, 249, 54);
        return ((color >> 16) & 255, (color >> 8) & 255, color & 255);
    }
}
