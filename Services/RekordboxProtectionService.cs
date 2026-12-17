using System.Xml.Linq;
using System.IO;

namespace CueForge.Services;

/// <summary>Protege arquivos referenciados por uma coleção Rekordbox antes da limpeza.</summary>
public sealed class RekordboxProtectionService
{
    public RekordboxUsageIndex ReadUsage(string xmlPath)
    {
        var document = XDocument.Load(xmlPath, LoadOptions.None);
        var byId = document.Descendants("COLLECTION").Elements("TRACK")
            .Where(track => !string.IsNullOrWhiteSpace((string?)track.Attribute("TrackID")))
            .GroupBy(track => (string)track.Attribute("TrackID")!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key,
                group => Normalize(RekordboxImportService.DecodeLocation((string?)group.First().Attribute("Location") ?? "")),
                StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var playlistRoot = document.Descendants("PLAYLISTS").FirstOrDefault();
        if (playlistRoot is not null)
        {
            foreach (var reference in playlistRoot.Descendants("TRACK"))
            {
                var key = (string?)reference.Attribute("Key") ?? "";
                if (!byId.TryGetValue(key, out var path) || string.IsNullOrWhiteSpace(path)) continue;
                counts[path] = counts.GetValueOrDefault(path) + 1;
            }
        }
        return new RekordboxUsageIndex(byId.Values.Where(path => !string.IsNullOrWhiteSpace(path)).ToHashSet(StringComparer.OrdinalIgnoreCase), counts);
    }

    public IReadOnlySet<string> ReadReferencedFiles(string xmlPath)
    {
        return ReadUsage(xmlPath).PlaylistReferenceCounts.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string Normalize(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return path; }
    }
}

public sealed record RekordboxUsageIndex(IReadOnlySet<string> CollectionPaths,
    IReadOnlyDictionary<string, int> PlaylistReferenceCounts);
