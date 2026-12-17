using System.IO;
using CueForge.Models;
using System.Xml.Linq;

namespace CueForge.Services.DjInterop;

/// <summary>
/// Adapter Traktor — parsing collection.nml (XML). Leitura + UpdateFilePaths.
/// </summary>
public sealed class TraktorAdapter : IDjLibraryProvider
{
    public string ProviderId => "traktor";
    public string DisplayName => "Traktor";
    public LibraryCapabilities Capabilities => new(true, true, true, true, true, "collection.nml parsing; cues TEMPO/CUE_V2 preservados em leitura");

    public async Task<IReadOnlyList<TrackItem>> ReadLibraryAsync(string libraryPath, CancellationToken ct)
    {
        var nml = FindNml(libraryPath);
        if (nml == null) return [];
        var doc = XDocument.Load(nml, LoadOptions.None);
        var tracks = new List<TrackItem>();
        foreach (var entry in doc.Descendants("ENTRY"))
        {
            ct.ThrowIfCancellationRequested();
            var loc = entry.Element("LOCATION");
            if (loc == null) continue;
            var dir = loc.Attribute("DIR")?.Value ?? "";
            var file = loc.Attribute("FILE")?.Value ?? "";
            var volume = loc.Attribute("VOLUME")?.Value ?? "";
            var full = Path.Combine(volume, dir.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar), file);
            if (!string.IsNullOrWhiteSpace(full))
                tracks.Add(new TrackItem { FilePath = full });
        }
        await Task.CompletedTask;
        return tracks;
    }

    public async Task<ExportResult> ExportPlaylistsAsync(ExportRequest request, CancellationToken ct)
    {
        // Exporta NML simples com PLAYLISTS
        try
        {
            var doc = new XDocument(new XElement("NML", new XAttribute("VERSION", "19"),
                new XElement("COLLECTION", request.Tracks.Select(t => new XElement("ENTRY",
                    new XElement("LOCATION", new XAttribute("DIR", Path.GetDirectoryName(t.FilePath) ?? ""), new XAttribute("FILE", Path.GetFileName(t.FilePath)))))),
                new XElement("PLAYLISTS", request.Playlists.Select(pl => new XElement("NODE", new XAttribute("NAME", pl.Name),
                    pl.FilePaths.Select(fp => new XElement("ENTRY", new XElement("LOCATION", new XAttribute("FILE", fp)))))))));
            var outPath = Path.Combine(request.DestinationFolder, "collection_export.nml");
            Directory.CreateDirectory(request.DestinationFolder);
            await File.WriteAllTextAsync(outPath, doc.ToString(), ct);
            return new ExportResult(true, request.Tracks.Count, request.Playlists.Count, $"Traktor NML exportado: {outPath}", []);
        }
        catch (Exception ex) { return new ExportResult(false, 0, 0, ex.Message, []); }
    }

    public async Task<int> UpdateFilePathsAsync(IReadOnlyDictionary<string, string> oldToNew, CancellationToken ct)
    {
        if (oldToNew.Count == 0) return 0;
        var nml = FindNml(oldToNew.Values.FirstOrDefault() ?? "");
        if (nml == null) { // tenta padrão Traktor
            nml = FindNml(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Native Instruments", "Traktor"));
        }
        if (nml == null || !File.Exists(nml)) return 0;
        var txt = await File.ReadAllTextAsync(nml, ct);
        var orig = txt;
        foreach (var kv in oldToNew) txt = txt.Replace(kv.Key, kv.Value, StringComparison.OrdinalIgnoreCase);
        if (txt != orig)
        {
            var tmp = nml + $".{Guid.NewGuid():N}.tmp";
            await File.WriteAllTextAsync(tmp, txt, ct);
            File.Move(tmp, nml, true);
            return oldToNew.Count;
        }
        return 0;
    }
    private static string? FindNml(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (File.Exists(path) && path.EndsWith(".nml", StringComparison.OrdinalIgnoreCase)) return path;
        if (Directory.Exists(path))
        {
            var cand = Path.Combine(path, "collection.nml");
            if (File.Exists(cand)) return cand;
            return Directory.GetFiles(path, "*.nml", SearchOption.AllDirectories).FirstOrDefault();
        }
        return null;
    }
}
