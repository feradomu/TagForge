using System.IO;
using CueForge.Models;

namespace CueForge.Services.DjInterop;

/// <summary>
/// Adapter Engine DJ (Denon) — Database2/m.db SQLite.
/// </summary>
public sealed class EngineDjAdapter : IDjLibraryProvider
{
    public string ProviderId => "engine";
    public string DisplayName => "Engine DJ";
    // A biblioteca SQLite nativa anterior foi removida por vulnerabilidade sem
    // patch publicado. O adaptador permanece visível, mas não abre nem altera
    // o banco proprietário até existir uma implementação segura.
    public LibraryCapabilities Capabilities => new(false, false, false, false, false,
        "Engine DJ temporariamente indisponível: aguardando adaptador SQLite seguro");

    public Task<IReadOnlyList<TrackItem>> ReadLibraryAsync(string libraryPath, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<TrackItem>>([]);
    }

    public Task<ExportResult> ExportPlaylistsAsync(ExportRequest request, CancellationToken ct)
    {
        // Export universal M3U + JSON CueForge já cobre Engine; aqui stub para DB
        try
        {
            Directory.CreateDirectory(request.DestinationFolder);
            var m3u = Path.Combine(request.DestinationFolder, "Engine_Export.m3u");
            File.WriteAllLines(m3u, request.Tracks.Select(t=>t.FilePath));
            return Task.FromResult(new ExportResult(true, request.Tracks.Count, request.Playlists.Count, $"Engine M3U: {m3u}", []));
        }
        catch (Exception ex) { return Task.FromResult(new ExportResult(false,0,0,ex.Message,[])); }
    }

    public Task<int> UpdateFilePathsAsync(IReadOnlyDictionary<string, string> oldToNew, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(0);
    }
}
