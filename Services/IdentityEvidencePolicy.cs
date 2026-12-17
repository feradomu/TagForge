using CueForge.Models;

namespace CueForge.Services;

public enum IdentityDecisionKind { AutoApply, ReviewRequired, Blocked }

/// <summary>
/// Portão único para mudanças de identidade musical. Parsers e IAs podem propor;
/// somente este componente decide se artista/título podem ser aplicados em lote.
/// </summary>
public sealed record IdentityEvidenceDecision(IdentityDecisionKind Kind, string Reason)
{
    public bool CanAutoApply => Kind == IdentityDecisionKind.AutoApply;
}

public static class IdentityEvidencePolicy
{
    public static IdentityEvidenceDecision Evaluate(TrackItem track, ParsedMetadata parsed, MetadataCandidate candidate)
    {
        if (candidate.HasVersionConflict)
            return new IdentityEvidenceDecision(IdentityDecisionKind.Blocked,
                "Conflito de versão: artista e título permanecem protegidos.");

        var artistChanges = Different(track.Artist, candidate.Artist);
        var titleChanges = Different(CoreTitle(track.Title), CoreTitle(candidate.Title));
        if (!artistChanges && !titleChanges)
            return new IdentityEvidenceDecision(IdentityDecisionKind.AutoApply,
                "A identidade atual já coincide com a evidência encontrada.");

        var strongObjectiveProof = candidate.IsLocallyConfirmed || candidate.ExactIsrcMatch ||
                                   candidate.FingerprintConfidence >= 80 || candidate.IndependentSourceCount >= 2;
        var missingOriginalArtist = string.IsNullOrWhiteSpace(parsed.Artist) &&
                                    parsed.Remixer.StartsWith("DJ ", StringComparison.OrdinalIgnoreCase);
        if (missingOriginalArtist && !candidate.IsJuryApproved)
            return new IdentityEvidenceDecision(IdentityDecisionKind.ReviewRequired,
                "O arquivo só declara o DJ/remixer; confirme o artista original encontrado online ou use o júri IA.");

        if (!strongObjectiveProof)
            return new IdentityEvidenceDecision(IdentityDecisionKind.ReviewRequired,
                "A proposta não possui ISRC, impressão acústica, memória confirmada nem consenso entre fontes.");

        if (candidate.Confidence < 90)
            return new IdentityEvidenceDecision(IdentityDecisionKind.ReviewRequired,
                "A evidência é boa, mas a confiança ainda não alcançou o limite para alterar identidade em lote.");

        return new IdentityEvidenceDecision(IdentityDecisionKind.AutoApply,
            candidate.IsJuryApproved ? "Júri IA e evidência objetiva concordaram." : "Evidência objetiva forte confirmou a identidade.");
    }

    private static bool Different(string left, string right) =>
        !string.IsNullOrWhiteSpace(right) &&
        !EntityLexiconService.Normalize(left).Equals(EntityLexiconService.Normalize(right), StringComparison.Ordinal);

    private static string CoreTitle(string value) => System.Text.RegularExpressions.Regex.Replace(value ?? "",
        @"\s*[\(\[][\s\S]*?[\)\]]\s*|\s+[-–—]?\s*(feat\.?|ft\.?|featuring)\s+.*$", " ",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
}
