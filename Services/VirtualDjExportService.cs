using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>Gera cópias corrigidas da base e das listas VirtualDJ sem tocar nos originais.</summary>
public sealed class VirtualDjExportService
{
    private static readonly BatchFilenameParser Parser = new();

    public VirtualDjExportResult ExportDatabase(string sourceXml, string destinationXml,
        IReadOnlyList<TrackItem> tracks, IReadOnlyDictionary<string, string>? renamedPaths = null)
    {
        var document = XDocument.Load(sourceXml, LoadOptions.PreserveWhitespace);
        if (document.Root?.Name.LocalName != "VirtualDJ_Database")
            throw new InvalidDataException("O arquivo escolhido não é um database.xml válido do VirtualDJ.");

        var songsBefore = document.Root.Elements("Song").Count();
        var poisBefore = document.Descendants("Poi").Count();
        var byPath = BuildTrackIndex(tracks);
        renamedPaths ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var paths = 0;
        var tags = 0;
        foreach (var song in document.Root.Elements("Song"))
        {
            var oldPath = Normalize((string?)song.Attribute("FilePath") ?? "");
            var targetPath = renamedPaths.TryGetValue(oldPath, out var renamed) ? Normalize(renamed) : oldPath;
            if (!byPath.TryGetValue(targetPath, out var track)) continue;
            if (!string.Equals(oldPath, Normalize(track.FilePath), StringComparison.OrdinalIgnoreCase))
            {
                song.SetAttributeValue("FilePath", Path.GetFullPath(track.FilePath));
                paths++;
            }
            if (track.FileSize > 0) song.SetAttributeValue("FileSize", track.FileSize.ToString(CultureInfo.InvariantCulture));
            if (UpdateTags(song, track)) tags++;
        }

        SaveValidated(document, destinationXml, songsBefore, poisBefore);
        return new VirtualDjExportResult(songsBefore, paths, tags, 0);
    }

    public VirtualDjExportResult ExportLists(string sourceFolder, string destinationFolder,
        IReadOnlyList<TrackItem> tracks, IReadOnlyDictionary<string, string>? renamedPaths = null)
    {
        var byPath = BuildTrackIndex(tracks);
        renamedPaths ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var listCount = 0;
        var paths = 0;
        var tags = 0;
        foreach (var source in Directory.EnumerateFiles(sourceFolder, "*.xml", SearchOption.AllDirectories))
        {
            var document = XDocument.Load(source, LoadOptions.PreserveWhitespace);
            if (document.Root?.Name.LocalName != "VirtualFolder") continue;
            var songsBefore = document.Root.Descendants("song").Count();
            foreach (var song in document.Root.Descendants("song"))
            {
                var oldPath = Normalize((string?)song.Attribute("path") ?? "");
                var targetPath = renamedPaths.TryGetValue(oldPath, out var renamed) ? Normalize(renamed) : oldPath;
                if (!byPath.TryGetValue(targetPath, out var track)) continue;
                if (!string.Equals(oldPath, Normalize(track.FilePath), StringComparison.OrdinalIgnoreCase))
                {
                    song.SetAttributeValue("path", Path.GetFullPath(track.FilePath));
                    paths++;
                }
                song.SetAttributeValue("size", track.FileSize.ToString(CultureInfo.InvariantCulture));
                var (title, remix) = VirtualDjTitle(track);
                tags += SetIfChanged(song, "artist", track.Artist) | SetIfChanged(song, "title", title) |
                        SetIfChanged(song, "remix", remix);
            }
            var relative = Path.GetRelativePath(sourceFolder, source);
            var destination = Path.Combine(destinationFolder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            SaveListValidated(document, destination, songsBefore);
            listCount++;
        }
        return new VirtualDjExportResult(0, paths, tags, listCount);
    }

    public IReadOnlyDictionary<string, int> ReadListUsage(string listsFolder)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in Directory.EnumerateFiles(listsFolder, "*.xml", SearchOption.AllDirectories))
        {
            try
            {
                var document = XDocument.Load(source, LoadOptions.None);
                if (document.Root?.Name.LocalName != "VirtualFolder") continue;
                foreach (var song in document.Root.Descendants("song"))
                {
                    var path = Normalize((string?)song.Attribute("path") ?? "");
                    if (string.IsNullOrWhiteSpace(path) || path.Contains("://", StringComparison.Ordinal)) continue;
                    counts[path] = counts.GetValueOrDefault(path) + 1;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
            {
                System.Diagnostics.Debug.WriteLine($"Lista VirtualDJ ignorada: {source} — {ex.Message}");
            }
        }
        return counts;
    }

    private static bool UpdateTags(XElement song, TrackItem track)
    {
        var tags = song.Element("Tags");
        if (tags is null)
        {
            tags = new XElement("Tags");
            song.AddFirst(tags);
        }
        var (title, remix) = VirtualDjTitle(track);
        var changed = false;
        changed |= Set(tags, "Author", track.Artist);
        changed |= Set(tags, "Title", title);
        changed |= Set(tags, "Remix", remix);
        changed |= Set(tags, "Album", track.Album);
        changed |= Set(tags, "Genre", track.Genre);
        return changed;
    }

    private static (string Title, string Remix) VirtualDjTitle(TrackItem track)
    {
        var parsed = Parser.ParsePath(track.FilePath);
        if (string.IsNullOrWhiteSpace(parsed.Version) && string.IsNullOrWhiteSpace(parsed.Remixer))
        {
            var versionGroup = Regex.Matches(track.Title ?? "", @"[\(\[](?<content>[^\)\]]+)[\)\]]")
                .Cast<Match>()
                .FirstOrDefault(match => DjVersionTitleGuard.VersionLabelSignature(match.Groups["content"].Value).Length > 0);
            var taggedTitle = track.Title ?? "";
            if (versionGroup is null) return (taggedTitle, "");
            var baseTitle = Regex.Replace(taggedTitle, Regex.Escape(versionGroup.Value), "").Trim();
            return (baseTitle, versionGroup.Groups["content"].Value.Trim());
        }
        var remix = string.Join(" ", new[] { parsed.Remixer, parsed.Version }
            .Where(value => !string.IsNullOrWhiteSpace(value))).Trim();
        return (string.IsNullOrWhiteSpace(parsed.LookupTitle) ? track.Title : parsed.LookupTitle, remix);
    }

    private static Dictionary<string, TrackItem> BuildTrackIndex(IReadOnlyList<TrackItem> tracks) => tracks
        .Where(track => File.Exists(track.FilePath))
        .GroupBy(track => Normalize(track.FilePath), StringComparer.OrdinalIgnoreCase)
        .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

    private static bool Set(XElement node, string name, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var current = (string?)node.Attribute(name) ?? "";
        if (string.Equals(current, value ?? "", StringComparison.Ordinal)) return false;
        node.SetAttributeValue(name, value ?? "");
        return true;
    }

    private static int SetIfChanged(XElement node, string name, string value) => Set(node, name, value) ? 1 : 0;

    private static void SaveValidated(XDocument document, string destination, int expectedSongs, int expectedPois)
    {
        if (document.Root?.Elements("Song").Count() != expectedSongs || document.Descendants("Poi").Count() != expectedPois)
            throw new InvalidDataException("A validação bloqueou a exportação porque músicas ou pontos do VirtualDJ mudaram.");
        var fullDestination = Path.GetFullPath(destination);
        Directory.CreateDirectory(Path.GetDirectoryName(fullDestination)!);
        var temporary = fullDestination + $".{Guid.NewGuid():N}.tmp";
        try
        {
            document.Save(temporary, SaveOptions.DisableFormatting);
            var check = XDocument.Load(temporary, LoadOptions.None);
            if (check.Root?.Name.LocalName != "VirtualDJ_Database" || check.Root.Elements("Song").Count() != expectedSongs ||
                check.Descendants("Poi").Count() != expectedPois)
                throw new InvalidDataException("A cópia VirtualDJ não passou na validação final e foi descartada.");
            File.Move(temporary, fullDestination, true);
        }
        finally { try { if (File.Exists(temporary)) File.Delete(temporary); } catch { } }
    }

    private static void SaveListValidated(XDocument document, string destination, int expectedSongs)
    {
        var fullDestination = Path.GetFullPath(destination);
        Directory.CreateDirectory(Path.GetDirectoryName(fullDestination)!);
        var temporary = fullDestination + $".{Guid.NewGuid():N}.tmp";
        try
        {
            document.Save(temporary, SaveOptions.DisableFormatting);
            var check = XDocument.Load(temporary, LoadOptions.None);
            if (check.Root?.Name.LocalName != "VirtualFolder" || check.Root.Descendants("song").Count() != expectedSongs)
                throw new InvalidDataException("A validação bloqueou a lista porque a quantidade de músicas mudou.");
            File.Move(temporary, fullDestination, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains("://", StringComparison.Ordinal)) return path;
        try { return Path.GetFullPath(path); } catch { return path; }
    }
}

public sealed record VirtualDjExportResult(int Songs, int PathsUpdated, int TagsUpdated, int ListsExported);
