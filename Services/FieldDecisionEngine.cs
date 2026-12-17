using CueForge.Models;

namespace CueForge.Services;

/// <summary>Converte candidatos completos em decisões independentes, explicáveis e limitadas pelo risco de cada campo.</summary>
public sealed class FieldDecisionEngine
{
    public IReadOnlyList<FieldDecision> Evaluate(TrackItem track, MetadataCandidate? candidate)
    {
        if (candidate is null) return [];
        var evidence = EvidenceFor(candidate);
        var values = new (MetadataField Field, string Current, string Proposed)[]
        {
            (MetadataField.Artist, track.Artist, CreditDeduplication.Names(candidate.Artist)),
            (MetadataField.Title, track.Title, CreditDeduplication.Title(candidate.Title)),
            (MetadataField.Album, track.Album, candidate.Album),
            (MetadataField.AlbumArtist, track.AlbumArtist, candidate.AlbumArtist),
            (MetadataField.Genre, track.Genre, candidate.Genre),
            (MetadataField.Comment, track.Comment, candidate.Comment),
            (MetadataField.CustomTags, track.CustomTags, candidate.CustomTags),
            (MetadataField.Year, track.Year > 0 ? track.Year.ToString() : "", candidate.Year > 0 ? candidate.Year.ToString() : ""),
            (MetadataField.TrackNumber, track.TrackNumber > 0 ? track.TrackNumber.ToString() : "", candidate.TrackNumber > 0 ? candidate.TrackNumber.ToString() : ""),
            (MetadataField.Isrc, track.Isrc, candidate.Isrc),
            (MetadataField.RecordingId, track.MusicBrainzRecordingId, candidate.RecordingId),
            (MetadataField.ReleaseId, track.MusicBrainzReleaseId, candidate.ReleaseId)
        };

        return values.Where(value => !string.IsNullOrWhiteSpace(value.Proposed) &&
                !Normalize(value.Current).Equals(Normalize(value.Proposed), StringComparison.Ordinal))
            .Select(value => Create(value.Field, value.Current, value.Proposed, candidate, evidence)).ToArray();
    }

    private static FieldDecision Create(MetadataField field, string current, string proposed, MetadataCandidate candidate, IReadOnlyList<DecisionEvidence> evidence)
    {
        var risk = Risk(field);
        var conflict = candidate.HasVersionConflict && field is MetadataField.Artist or MetadataField.Title or MetadataField.Album;
        var permission = Permission(risk, candidate, conflict);
        var selected = permission is DecisionPermission.SafeForBatch or DecisionPermission.ApplyIndividual or DecisionPermission.Review;
        return new FieldDecision
        {
            Field = field, CurrentValue = current, ProposedValue = proposed, Confidence = candidate.Confidence,
            Risk = risk, Permission = permission, HasConflict = conflict, Evidence = evidence, IsSelected = selected,
            Reason = conflict ? "Conflito de versão: o valor foi bloqueado para preservar a identidade local."
                : permission == DecisionPermission.SafeForBatch ? "Evidência forte e independente; campo elegível para lote reversível."
                : permission == DecisionPermission.ApplyIndividual ? "Boa evidência, mas o risco do campo exige aplicação individual."
                : "Evidência insuficiente para automação; preservar ou revisar manualmente."
        };
    }

    private static DecisionPermission Permission(DecisionRisk risk, MetadataCandidate candidate, bool conflict)
    {
        if (conflict) return DecisionPermission.Blocked;
        if (candidate.Confidence < 35) return DecisionPermission.Abstain;
        // MELHORAR #10/20: margem 7 pontos — quase empate nunca é SafeForBatch, exceto identidade forte (ISRC/fingerprint/BaseTagForge)
        if (candidate.RunnerUpGap < 7 && !StrongIdentity(candidate) && candidate.IsSafeForBatch)
            return DecisionPermission.Review;
        if (candidate.IsSafeForBatch && candidate.Confidence >= 90)
        {
            if (risk == DecisionRisk.High && !StrongIdentity(candidate)) return DecisionPermission.ApplyIndividual;
            return DecisionPermission.SafeForBatch;
        }
        if (candidate.Confidence >= 70) return DecisionPermission.ApplyIndividual;
        return DecisionPermission.Review;
    }

    private static bool StrongIdentity(MetadataCandidate candidate) => candidate.ExactIsrcMatch || candidate.FingerprintConfidence >= 80 ||
        candidate.IsLocallyConfirmed || candidate.Source.Contains("BaseTagForge", StringComparison.OrdinalIgnoreCase);

    private static DecisionRisk Risk(MetadataField field) => field switch
    {
        MetadataField.Genre or MetadataField.Comment or MetadataField.CustomTags or MetadataField.Year or MetadataField.TrackNumber or MetadataField.Album or MetadataField.AlbumArtist => DecisionRisk.Medium,
        MetadataField.Artist or MetadataField.Title or MetadataField.Isrc or MetadataField.RecordingId or MetadataField.ReleaseId => DecisionRisk.High,
        _ => DecisionRisk.Low
    };

    private static IReadOnlyList<DecisionEvidence> EvidenceFor(MetadataCandidate candidate)
    {
        var values = new List<DecisionEvidence>();
        foreach (var source in candidate.Source.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var family = source.Contains("BaseTagForge", StringComparison.OrdinalIgnoreCase) ? EvidenceFamily.LocalMemory
                : source.Contains("AcoustID", StringComparison.OrdinalIgnoreCase) ? EvidenceFamily.AcousticIdentity
                : source.Contains("MusicBrainz", StringComparison.OrdinalIgnoreCase) || source.Contains("Deezer", StringComparison.OrdinalIgnoreCase) || source.Contains("Apple", StringComparison.OrdinalIgnoreCase) || source.Contains("Discogs", StringComparison.OrdinalIgnoreCase) ? EvidenceFamily.Catalog
                : source.Contains("Nome", StringComparison.OrdinalIgnoreCase) ? EvidenceFamily.Text : EvidenceFamily.Context;
            if (values.All(value => value.Family != family)) values.Add(new DecisionEvidence(family, source, candidate.Confidence, candidate.MatchReason));
        }
        if (candidate.FingerprintConfidence > 0 && values.All(value => value.Family != EvidenceFamily.AcousticIdentity))
            values.Add(new DecisionEvidence(EvidenceFamily.AcousticIdentity, "Fingerprint", candidate.FingerprintConfidence, "Correspondência acústica da gravação."));
        return values;
    }

    private static string Normalize(string value) => EntityLexiconService.Normalize(value);
}
