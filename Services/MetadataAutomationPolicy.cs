using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Um único critério para decidir quando a evidência já é forte o bastante para
/// preparar campos na tela sem criar uma revisão humana artificial.
/// </summary>
public static class MetadataAutomationPolicy
{
    public static bool MeetsAutomaticThreshold(MetadataCandidate candidate, double configuredThreshold)
    {
        if (!candidate.IsSafeForBatch || candidate.HasVersionConflict) return false;
        if (candidate.IsLocallyConfirmed || candidate.IsJuryApproved) return true;
        if (candidate.ExactIsrcMatch && candidate.Confidence >= 93) return true;
        if (candidate.FingerprintConfidence >= 95 && candidate.Confidence >= 92) return true;
        return candidate.Confidence >= Math.Clamp(configuredThreshold, 70, 100);
    }
}
