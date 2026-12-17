namespace CueForge.Models;

public sealed record SimilarTrackRecommendation(
    TrackItem Track,
    double Score,
    string Explanation);

public sealed record TrackOrganizationResult(
    TrackItem Track,
    int ClusterId,
    IReadOnlyList<string> SmartCrates,
    IReadOnlyList<SimilarTrackRecommendation> SimilarTracks);

public sealed record LibraryOrganizationResult(
    IReadOnlyList<TrackOrganizationResult> Tracks,
    int ClusterCount,
    int EmbeddingCount);
