using System.Xml.Linq;
using System.IO;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Produz uma cópia do XML com o Location de faixas duplicadas apontando para a cópia escolhida.
/// Os TRACK IDs e os nós de playlist não são alterados, preservando referências, cues e beatgrids.
/// </summary>
public sealed class RekordboxDuplicateRelinkService
{
    public RekordboxRelinkResult ExportRelinkedXml(string sourceXml, string destinationXml,
        IReadOnlyList<DuplicateGroup> groups, IReadOnlyList<TrackItem>? availableTracks = null,
        IReadOnlyDictionary<string, string>? renamedPaths = null, string? scopeFolder = null)
    {
        var document = XDocument.Load(sourceXml, LoadOptions.PreserveWhitespace);
        var byPath = groups
            .Where(group => group.CanAutoSelect)
            // Detectar não é autorizar. Somente uma cópia que o DJ marcou
            // explicitamente para remoção pode ser religada ao keeper.
            .SelectMany(group => group.Tracks
                .Where(track => track.IsMarkedForDeletion && !track.IsCleanupProtected)
                .Select(track => (Path: Normalize(track.FilePath), Group: group)))
            .GroupBy(value => value.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Group, StringComparer.OrdinalIgnoreCase);

        var changed = new List<RekordboxRelinkChange>();
        var skipped = 0;
        var recoveredMissing = 0;
        var ambiguousMissing = 0;
        var unresolvedMissing = 0;
        var metadataUpdated = 0;
        var renamedPathsUpdated = 0;
        var trackList = availableTracks ?? [];
        var available = BuildAvailableIndex(trackList);
        var tracksByPath = trackList.Where(track => File.Exists(track.FilePath))
            .GroupBy(track => Normalize(track.FilePath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        renamedPaths ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in document.Descendants("COLLECTION").Elements("TRACK"))
        {
            var previousLocation = (string?)node.Attribute("Location") ?? "";
            var previousPath = Normalize(RekordboxImportService.DecodeLocation(previousLocation));
            if (renamedPaths.TryGetValue(previousPath, out var renamedPath) &&
                tracksByPath.TryGetValue(Normalize(renamedPath), out var renamedTrack) && File.Exists(renamedTrack.FilePath))
            {
                node.SetAttributeValue("Location", DjExportService.BuildRekordboxLocation(renamedTrack.FilePath));
                if (UpdateMetadata(node, renamedTrack)) metadataUpdated++;
                changed.Add(new RekordboxRelinkChange(previousPath, renamedTrack.FilePath, 0, "Renomeada",
                    "histórico transacional de renomeação do TagForge"));
                renamedPathsUpdated++;
                continue;
            }
            if (byPath.TryGetValue(previousPath, out var group))
            {
                var keeper = group.Keeper;
                if (string.Equals(previousPath, Normalize(keeper.FilePath), StringComparison.OrdinalIgnoreCase)) continue;
                if (!File.Exists(keeper.FilePath)) { skipped++; continue; }

                node.SetAttributeValue("Location", DjExportService.BuildRekordboxLocation(keeper.FilePath));
                if (UpdateMetadata(node, keeper)) metadataUpdated++;
                changed.Add(new RekordboxRelinkChange(previousPath, keeper.FilePath, group.Id, group.ConfidenceLabel,
                    "melhor cópia do grupo de duplicatas"));
                continue;
            }

            if (File.Exists(previousPath))
            {
                if (tracksByPath.TryGetValue(previousPath, out var currentTrack) && UpdateMetadata(node, currentTrack)) metadataUpdated++;
                continue;
            }
            if (available.Count == 0) continue;
            var matches = FindMissingMatches(node, previousPath, available);
            if (matches.Count == 0) { unresolvedMissing++; continue; }
            if (matches.Count > 1 && matches[0].Score - matches[1].Score < 8) { ambiguousMissing++; continue; }
            var best = matches[0];
            if (best.Score < 92) { unresolvedMissing++; continue; }

            node.SetAttributeValue("Location", DjExportService.BuildRekordboxLocation(best.Track.FilePath));
            if (UpdateMetadata(node, best.Track)) metadataUpdated++;
            changed.Add(new RekordboxRelinkChange(previousPath, best.Track.FilePath, 0, "Recuperada", best.Reason));
            recoveredMissing++;
        }

        if (!string.IsNullOrWhiteSpace(scopeFolder)) RestrictToFolder(document, scopeFolder);
        SaveAtomically(document, destinationXml);
        return new RekordboxRelinkResult(changed, skipped, recoveredMissing, ambiguousMissing, unresolvedMissing,
            metadataUpdated, renamedPathsUpdated);
    }

    private static void RestrictToFolder(XDocument document, string scopeFolder)
    {
        var root = Path.GetFullPath(scopeFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var collection = document.Descendants("COLLECTION").FirstOrDefault();
        if (collection is null) return;
        var keptIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var track in collection.Elements("TRACK").ToArray())
        {
            var path = Normalize(RekordboxImportService.DecodeLocation((string?)track.Attribute("Location") ?? ""));
            var inside = path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(path);
            if (!inside) { track.Remove(); continue; }
            var id = (string?)track.Attribute("TrackID");
            if (!string.IsNullOrWhiteSpace(id)) keptIds.Add(id);
        }
        collection.SetAttributeValue("Entries", collection.Elements("TRACK").Count());

        var playlists = document.Descendants("PLAYLISTS").FirstOrDefault();
        if (playlists is null) return;
        foreach (var reference in playlists.Descendants("TRACK").ToArray())
            if (!keptIds.Contains((string?)reference.Attribute("Key") ?? "")) reference.Remove();
        PruneEmptyPlaylistNodes(playlists);
    }

    private static bool PruneEmptyPlaylistNodes(XElement parent)
    {
        foreach (var child in parent.Elements("NODE").ToArray())
            if (!PruneEmptyPlaylistNodes(child)) child.Remove();
        var directTracks = parent.Elements("TRACK").Count();
        if (parent.Name.LocalName == "NODE")
        {
            if (parent.Attribute("Entries") is not null) parent.SetAttributeValue("Entries", directTracks);
            if (parent.Attribute("Count") is not null) parent.SetAttributeValue("Count", parent.Elements("NODE").Count());
        }
        return parent.Name.LocalName != "NODE" || directTracks > 0 || parent.Elements("NODE").Any();
    }

    private static bool UpdateMetadata(XElement node, TrackItem track)
    {
        var changed = false;
        Set("Name", track.Title);
        Set("Artist", track.Artist);
        Set("Album", track.Album);
        Set("AlbumArtist", track.AlbumArtist);
        Set("Genre", track.Genre);
        Set("Comments", track.Comment);
        Set("Grouping", track.Grouping);
        Set("Label", track.Label);
        Set("Tonality", track.Key);
        Set("Year", track.Year > 0 ? track.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");
        Set("TrackNumber", track.TrackNumber > 0 ? track.TrackNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");
        Set("Rating", track.Rating > 0 ? (track.Rating * 51).ToString(System.Globalization.CultureInfo.InvariantCulture) : "");
        return changed;

        void Set(string name, string value)
        {
            // Ausência de informação local nunca apaga uma tag boa do XML.
            if (string.IsNullOrWhiteSpace(value)) return;
            var current = (string?)node.Attribute(name) ?? "";
            if (string.Equals(current, value ?? "", StringComparison.Ordinal)) return;
            node.SetAttributeValue(name, value ?? "");
            changed = true;
        }
    }

    private static void SaveAtomically(XDocument document, string destinationXml)
    {
        var fullDestination = Path.GetFullPath(destinationXml);
        Directory.CreateDirectory(Path.GetDirectoryName(fullDestination)!);
        var temporary = fullDestination + $".{Guid.NewGuid():N}.tmp";
        try
        {
            document.Save(temporary);
            _ = XDocument.Load(temporary, LoadOptions.PreserveWhitespace);
            File.Move(temporary, fullDestination, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static AvailableIndex BuildAvailableIndex(IReadOnlyList<TrackItem> tracks)
    {
        var byStem = new Dictionary<string, List<AvailableTrack>>(StringComparer.Ordinal);
        var byTitle = new Dictionary<string, List<AvailableTrack>>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parser = new BatchFilenameParser();
        var count = 0;
        foreach (var track in tracks)
        {
            if (!File.Exists(track.FilePath) || !seen.Add(Normalize(track.FilePath))) continue;
            var parsed = parser.ParsePath(track.FilePath);
            var value = new AvailableTrack(track, Clean(Path.GetFileNameWithoutExtension(track.FilePath)),
                Clean(track.Title), Clean(track.Artist), Clean(parsed.LookupTitle),
                DjVersionTitleGuard.VersionLabelSignature($"{track.FileName} {track.Title} {track.CustomTags} {parsed.Version}"),
                Clean(parsed.Remixer));
            Add(byStem, value.Stem, value);
            Add(byTitle, value.Title, value);
            if (value.BaseTitle != value.Title) Add(byTitle, value.BaseTitle, value);
            count++;
        }
        return new AvailableIndex(byStem, byTitle, count);

        static void Add(Dictionary<string, List<AvailableTrack>> index, string key, AvailableTrack value)
        {
            if (key.Length == 0) return;
            if (!index.TryGetValue(key, out var list)) index[key] = list = [];
            list.Add(value);
        }
    }

    private static List<MissingMatch> FindMissingMatches(XElement node, string previousPath, AvailableIndex available)
    {
        var oldStem = Clean(Path.GetFileNameWithoutExtension(previousPath));
        var xmlTitle = Clean((string?)node.Attribute("Name") ?? "");
        var xmlArtist = Clean((string?)node.Attribute("Artist") ?? "");
        var missingParsed = new BatchFilenameParser().ParsePath(previousPath);
        var expectedVersion = DjVersionTitleGuard.VersionLabelSignature($"{oldStem} {xmlTitle} {missingParsed.Version}");
        var expectedRemixer = Clean(missingParsed.Remixer);
        var xmlSeconds = double.TryParse((string?)node.Attribute("TotalTime"),
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds) ? seconds : 0;

        var candidates = new Dictionary<string, AvailableTrack>(StringComparer.OrdinalIgnoreCase);
        if (available.ByStem.TryGetValue(oldStem, out var stemMatches))
            foreach (var match in stemMatches) candidates[match.Track.FilePath] = match;
        if (available.ByTitle.TryGetValue(xmlTitle, out var titleMatches))
            foreach (var match in titleMatches) candidates[match.Track.FilePath] = match;

        var matches = new List<MissingMatch>();
        foreach (var candidate in candidates.Values)
        {
            var track = candidate.Track;
            var exactStem = oldStem.Length > 0 && oldStem == candidate.Stem;
            var exactTitle = xmlTitle.Length > 0 && (xmlTitle == candidate.Title || xmlTitle == candidate.BaseTitle);
            var exactArtist = xmlArtist.Length > 0 && xmlArtist == candidate.Artist;
            if (!expectedVersion.Equals(candidate.VersionLabels, StringComparison.Ordinal) ||
                (expectedRemixer.Length > 0 && expectedRemixer != candidate.Remixer)) continue;
            var durationClose = xmlSeconds <= 0 || track.Duration.TotalSeconds <= 0 || Math.Abs(xmlSeconds - track.Duration.TotalSeconds) <= 2;
            if (!durationClose || (!exactStem && !exactTitle)) continue;

            var score = exactStem ? 96d : 0;
            if (exactTitle) score += 62;
            if (exactArtist) score += 30;
            if (xmlSeconds > 0 && track.Duration.TotalSeconds > 0) score += 8;
            score = Math.Min(100, score);
            var reason = exactStem
                ? "mesmo nome de arquivo e duração compatível"
                : exactArtist ? "artista, título e duração compatíveis" : "título e duração compatíveis";
            matches.Add(new MissingMatch(track, score, reason));
        }
        return matches.OrderByDescending(match => match.Score)
            .ThenBy(match => match.Track.FilePath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Normalize(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return path; }
    }

    private static string Clean(string value) => EntityLexiconService.Normalize(value ?? "");
    private sealed record AvailableTrack(TrackItem Track, string Stem, string Title, string Artist, string BaseTitle,
        string VersionLabels, string Remixer);
    private sealed record AvailableIndex(Dictionary<string, List<AvailableTrack>> ByStem,
        Dictionary<string, List<AvailableTrack>> ByTitle, int Count);
    private sealed record MissingMatch(TrackItem Track, double Score, string Reason);
}

public sealed record RekordboxRelinkChange(string PreviousPath, string KeeperPath, int GroupId, string Confidence, string Reason);
public sealed record RekordboxRelinkResult(IReadOnlyList<RekordboxRelinkChange> Changes, int SkippedMissingKeeper,
    int MissingRecovered, int MissingAmbiguous, int MissingUnresolved, int MetadataUpdated = 0, int RenamedPathsUpdated = 0);
