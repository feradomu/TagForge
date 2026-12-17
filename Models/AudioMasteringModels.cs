namespace CueForge.Models;

public enum AudioMasteringPreset { DjClub, DjHeadphones, StreamingReference, PreserveDynamics }

public sealed record AudioMasteringRecommendation(
    AudioMasteringPreset Preset,
    double TargetLufs,
    double RecommendedGainDb,
    double MaximumSafeGainDb,
    bool ShouldProcess,
    bool RequiresReview,
    string Summary,
    IReadOnlyList<string> Reasons);
