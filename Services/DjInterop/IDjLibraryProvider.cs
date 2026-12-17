using CueForge.Models;

namespace CueForge.Services.DjInterop;

/// <summary>
/// Contrato universal para interoperabilidade DJ. Toda leitura de software externo
/// é convertida para TrackItem antes de qualquer manipulação (isola UI).
/// Padrão Adapter/Repository — Fase 7 antecipada.
/// </summary>
public interface IDjLibraryProvider
{
    string ProviderId { get; } // "rekordbox" | "serato" | "traktor" | "engine"
    string DisplayName { get; }
    LibraryCapabilities Capabilities { get; }

    Task<IReadOnlyList<TrackItem>> ReadLibraryAsync(string libraryPath, CancellationToken ct);
    Task<ExportResult> ExportPlaylistsAsync(ExportRequest request, CancellationToken ct);
    Task<int> UpdateFilePathsAsync(IReadOnlyDictionary<string, string> oldToNew, CancellationToken ct);
}

public sealed record LibraryCapabilities(
    bool CanRead,
    bool CanExport,
    bool CanUpdatePaths,
    bool PreservesCues,
    bool PreservesGrids,
    string Notes);

public sealed record ExportRequest(
    string SourceLibraryPath,
    string DestinationFolder,
    IReadOnlyList<TrackItem> Tracks,
    IReadOnlyList<PlaylistExport> Playlists);

public sealed record PlaylistExport(string Name, IReadOnlyList<string> FilePaths);

public sealed record ExportResult(
    bool Success,
    int TracksExported,
    int PlaylistsExported,
    string Message,
    IReadOnlyList<string> Warnings);
