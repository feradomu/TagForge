using CueForge.Models;

namespace CueForge.Services;

/// <summary>Manual catalog proposals never inherit popularity as identity confidence.</summary>
public sealed class EnrichmentProposalService
{
    public IReadOnlyList<FieldDecision> Build(TrackItem track, MetadataCandidate candidate, bool emptyOnly)
    {
        // Textual agreement cannot prove a bootleg's recording/release identity.
        var protectedVersion = HasProtectedVersion(track);
        var values = new (MetadataField Field, string Current, string Proposed)[]
        {
            (MetadataField.Artist, track.Artist, CreditDeduplication.Names(candidate.Artist)),
            (MetadataField.Title, track.Title, CreditDeduplication.Title(candidate.Title)),
            (MetadataField.Album, track.Album, candidate.Album),
            (MetadataField.AlbumArtist, track.AlbumArtist, candidate.AlbumArtist),
            (MetadataField.Genre, track.Genre, candidate.Genre),
            (MetadataField.Year, track.Year > 0 ? track.Year.ToString() : "", candidate.Year > 0 ? candidate.Year.ToString() : ""),
            (MetadataField.TrackNumber, track.TrackNumber > 0 ? track.TrackNumber.ToString() : "", candidate.TrackNumber > 0 ? candidate.TrackNumber.ToString() : ""),
            (MetadataField.Isrc, track.Isrc, candidate.Isrc),
            (MetadataField.RecordingId, track.MusicBrainzRecordingId, candidate.RecordingId),
            (MetadataField.ReleaseId, track.MusicBrainzReleaseId, candidate.ReleaseId)
        };
        return values.Where(v => !string.IsNullOrWhiteSpace(v.Proposed) && v.Current.Trim() != v.Proposed.Trim())
            .Select(v =>
            {
                var blocked = protectedVersion && v.Field != MetadataField.Genre;
                return new FieldDecision
                {
                    Field = v.Field, CurrentValue = v.Current, ProposedValue = v.Proposed,
                    Permission = blocked ? DecisionPermission.Blocked : DecisionPermission.Review,
                    IsSelected = !blocked && (!emptyOnly || string.IsNullOrWhiteSpace(v.Current)),
                    HasConflict = blocked,
                    Reason = blocked ? "Versão DJ local: confirme a gravação no fluxo de identificação antes de trocar identidade ou edição."
                        : $"Proposta de {candidate.Source}; confirme a faixa e o campo. Popularidade não comprova identidade.",
                    Evidence = [new(EvidenceFamily.Catalog, candidate.Source, 0, candidate.SourceUrl)]
                };
            }).ToArray();
    }

    public int Apply(TrackItem track, MetadataCandidate candidate, IEnumerable<FieldDecision> decisions)
    {
        var chosen = decisions.Where(d => d.IsSelected && d.CanSelect).ToArray();
        var fresh = Build(track, candidate, false).ToDictionary(d => d.Field);
        if (chosen.Any(d => !fresh.TryGetValue(d.Field, out var now) || !now.CanSelect || now.CurrentValue != d.CurrentValue || now.ProposedValue != d.ProposedValue))
            throw new InvalidOperationException("A faixa mudou desde a prévia. Selecione novamente o resultado antes de aplicar.");
        if (chosen.Length == 0) return 0;
        var previous = track.Suggestion;
        var previousDecisions = track.FieldDecisions.ToArray();
        var previousConfidence = track.Confidence;
        try
        {
            track.Suggestion = candidate;
            track.SetFieldDecisions(chosen);
            track.ApplySuggestion();
        }
        catch { track.Suggestion = previous; track.SetFieldDecisions(previousDecisions); throw; }
        finally { track.Confidence = previousConfidence; }
        track.Suggestion = null;
        track.SetFieldDecisions([]);
        track.Status = "Enriquecimento revisado — aguardando gravação";
        return chosen.Length;
    }

    private static bool HasVersion(ParsedMetadata p) => p.IsBootleg || p.IsMashup || !string.IsNullOrWhiteSpace(p.Remixer) || !string.IsNullOrWhiteSpace(p.Version);
    public bool HasProtectedVersion(TrackItem track)
    {
        var parser = new BatchFilenameParser();
        return HasVersion(parser.ParsePath(track.FilePath)) || HasVersion(parser.ParsePath($"{track.Artist} - {track.Title} ({track.CustomTags}).mp3"));
    }
}
