using CueForge.Models;

namespace CueForge.Services;

public sealed record AiArbitrationResult(
    int? SelectedIndex,
    bool RequiresManualReview,
    bool AutoApproved = false,
    string Reason = "");

public static class AiArbitrationPolicy
{
    /// <summary>Um único provedor pode priorizar evidência, mas não autoaprova caso ambíguo.</summary>
    public static AiArbitrationResult ResolveSingle(IReadOnlyList<MetadataCandidate> candidates,
        bool requiresConsensus, bool attempted, int? decision, string reviewerName)
    {
        if (!attempted)
            return new AiArbitrationResult(null, requiresConsensus, false,
                $"{reviewerName} não foi configurado; as evidências locais permanecem.");
        if (decision is not int selected || selected < 0 || selected >= candidates.Count)
            return new AiArbitrationResult(null, requiresConsensus, false,
                $"{reviewerName} se absteve; nenhuma evidência foi alterada.");
        return new AiArbitrationResult(selected, requiresConsensus, false,
            requiresConsensus
                ? $"{reviewerName} indicou uma evidência, mas o caso continua para revisão manual."
                : $"{reviewerName} priorizou uma evidência já existente; confirme antes de gravar.");
    }

    public static bool RequiresConsensus(IReadOnlyList<MetadataCandidate> candidates)
    {
        if (candidates.Any(IsAuthoritativeLocal)) return false;
        if (candidates.Count < 2) return false;

        var top = candidates.OrderByDescending(candidate => candidate.Confidence).Take(2).ToArray();
        if (top[0].HasVersionConflict) return true;
        return top[1].Confidence >= 70 && Math.Abs(top[0].Confidence - top[1].Confidence) < 5;
    }

    private static bool IsAuthoritativeLocal(MetadataCandidate candidate) =>
        candidate.IsLocallyConfirmed ||
        candidate.Source.Contains("BaseTagForge", StringComparison.OrdinalIgnoreCase);
}
