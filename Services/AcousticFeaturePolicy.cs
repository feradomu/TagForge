using CueForge.Models;

namespace CueForge.Services;

/// <summary>12.B — Precedência para BPM/Key/Energy sem sobrescrever análise travada.</summary>
public static class AcousticFeaturePolicy
{
    public enum SourceTier { UserLocked = 4, LocalAnalysis = 3, TagForgeAnalysis = 2, ExternalApi = 1, None = 0 }

    public static bool ShouldOverwrite(SourceTier existing, SourceTier proposed, bool isUserExplicit)
    {
        if (isUserExplicit) return true;
        return proposed > existing;
    }

    public static SourceTier TierFor(TrackItem track, MetadataCandidate? candidate, bool isBpmOrKey)
    {
        if (!isBpmOrKey) return SourceTier.None;
        // Heurística: se track tem Bpm/Key e vem de Rekordbox/Serato import, trata como LocalAnalysis
        var hasLocal = track.Bpm > 0 || !string.IsNullOrWhiteSpace(track.Key);
        var isExternal = candidate is not null && candidate.Source.Contains("Beatport", StringComparison.OrdinalIgnoreCase);
        if (hasLocal && isExternal) return SourceTier.LocalAnalysis;
        return hasLocal ? SourceTier.LocalAnalysis : SourceTier.None;
    }
}
