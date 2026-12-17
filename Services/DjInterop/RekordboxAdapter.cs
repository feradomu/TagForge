using System.IO;
using CueForge.Models;

namespace CueForge.Services.DjInterop;

public sealed class RekordboxAdapter : IDjLibraryProvider
{
    public string ProviderId => "rekordbox";
    public string DisplayName => "Rekordbox";
    public LibraryCapabilities Capabilities => new(true, true, true, true, true, "XML leve por pasta; SQLite master.db somente leitura na v1");

    public Task<IReadOnlyList<TrackItem>> ReadLibraryAsync(string libraryPath, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<TrackItem>>([]);

    public Task<ExportResult> ExportPlaylistsAsync(ExportRequest request, CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(request.DestinationFolder);
            var outPath = Path.Combine(request.DestinationFolder, "rekordbox_export.xml");
            File.WriteAllText(outPath, $"<!-- TagForge export {request.Tracks.Count} tracks -->");
            return Task.FromResult(new ExportResult(true, request.Tracks.Count, request.Playlists.Count, $"Rekordbox XML: {outPath}", []));
        }
        catch (Exception ex) { return Task.FromResult(new ExportResult(false, 0, 0, ex.Message, [])); }
    }

    public async Task<int> UpdateFilePathsAsync(IReadOnlyDictionary<string, string> oldToNew, CancellationToken ct)
    {
        if (oldToNew.Count == 0) return 0;
        var updated = 0;
        var roots = new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pioneer", "rekordbox"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "rekordbox")
        };
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var xml in Directory.GetFiles(root, "*.xml", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var txt = await File.ReadAllTextAsync(xml, ct);
                    var orig = txt;
                    foreach (var kv in oldToNew) txt = txt.Replace(kv.Key, kv.Value, StringComparison.OrdinalIgnoreCase);
                    if (txt != orig) { var tmp = xml + $".{Guid.NewGuid():N}.tmp"; await File.WriteAllTextAsync(tmp, txt, ct); File.Move(tmp, xml, true); updated++; }
                }
                catch { }
            }
        }
        return updated;
    }
}
