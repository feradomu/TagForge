using System.Globalization;
using System.Xml.Linq;
using System.IO;

namespace CueForge.Services;

public sealed class RekordboxXmlValidationService
{
    public RekordboxXmlValidationReport Validate(string xmlPath)
    {
        var document = XDocument.Load(xmlPath, LoadOptions.None);
        var errors = new List<string>();
        var warnings = new List<string>();
        var root = document.Root;
        if (root?.Name.LocalName != "DJ_PLAYLISTS") errors.Add("Raiz DJ_PLAYLISTS ausente.");
        var collection = root?.Element("COLLECTION");
        if (collection is null) errors.Add("COLLECTION ausente.");
        var tracks = collection?.Elements("TRACK").ToList() ?? [];
        if (int.TryParse((string?)collection?.Attribute("Entries"), out var entries) && entries != tracks.Count)
            errors.Add($"COLLECTION Entries={entries}, mas contém {tracks.Count} TRACK.");
        if (tracks.Select(track => (string?)track.Attribute("TrackID") ?? "").Where(id => id.Length > 0).Distinct().Count() != tracks.Count)
            errors.Add("TrackID duplicado ou ausente.");

        foreach (var track in tracks)
        {
            var label = (string?)track.Attribute("Name") ?? "sem título";
            var location = RekordboxImportService.DecodeLocation((string?)track.Attribute("Location") ?? "");
            if (string.IsNullOrWhiteSpace(location)) errors.Add($"{label}: Location ausente.");
            else if (!File.Exists(location)) warnings.Add($"{label}: arquivo não localizado neste computador.");
            var slots = track.Elements("POSITION_MARK").Select(mark => (string?)mark.Attribute("Num") ?? "-1").Where(slot => slot != "-1").ToList();
            if (slots.Distinct().Count() != slots.Count) errors.Add($"{label}: Hot Cue repetido.");
            foreach (var tempo in track.Elements("TEMPO"))
                if (!double.TryParse((string?)tempo.Attribute("Bpm"), NumberStyles.Float, CultureInfo.InvariantCulture, out var bpm) || bpm <= 0)
                    errors.Add($"{label}: BPM inválido no TEMPO.");
        }
        return new RekordboxXmlValidationReport(tracks.Count, errors, warnings);
    }

    public RekordboxPreservationReport ValidatePreservation(string sourceXml, string correctedXml)
    {
        var source = XDocument.Load(sourceXml, LoadOptions.None);
        var corrected = XDocument.Load(correctedXml, LoadOptions.None);
        var sourceTracks = source.Descendants("COLLECTION").Elements("TRACK").ToArray();
        var correctedTracks = corrected.Descendants("COLLECTION").Elements("TRACK").ToArray();
        var sourceIds = sourceTracks.Select(track => (string?)track.Attribute("TrackID") ?? "").ToArray();
        var correctedIds = correctedTracks.Select(track => (string?)track.Attribute("TrackID") ?? "").ToArray();
        var playlistsPreserved = XNode.DeepEquals(
            source.Descendants("PLAYLISTS").FirstOrDefault(),
            corrected.Descendants("PLAYLISTS").FirstOrDefault());
        var trackIdsPreserved = sourceIds.SequenceEqual(correctedIds, StringComparer.Ordinal);
        return new RekordboxPreservationReport(playlistsPreserved, trackIdsPreserved,
            source.Descendants("PLAYLISTS").Descendants("TRACK").Count(), sourceTracks.Length);
    }
}

public sealed record RekordboxXmlValidationReport(int TrackCount, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public bool IsValid => Errors.Count == 0;
}

public sealed record RekordboxPreservationReport(bool PlaylistsPreserved, bool TrackIdsPreserved,
    int PlaylistReferenceCount, int CollectionTrackCount)
{
    public bool IsSafe => PlaylistsPreserved && TrackIdsPreserved;
}
