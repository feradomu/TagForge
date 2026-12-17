using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Revisor opcional para desempatar candidatos que já foram encontrados pelo
/// TagForge. Implementações não recebem áudio e nunca podem criar candidatos.
/// </summary>
public interface IAiCandidateReviewer
{
    string DisplayName { get; }
    Task TestConnectionAsync(string apiKey, string model, CancellationToken cancellationToken);
    Task<int?> SelectCandidateAsync(TrackItem track, ParsedMetadata parsed,
        IReadOnlyList<MetadataCandidate> candidates, string apiKey, string model, CancellationToken cancellationToken,
        bool useWebSearch = false);
}
