namespace CueForge.Models;

/// <summary>
/// Critérios combináveis da biblioteca. Campos de texto fazem uma busca parcial
/// sem diferenciar maiúsculas/minúsculas; facetas e faixas numéricas são AND.
/// </summary>
public sealed record LibraryFilterCriteria
{
    public string Search { get; init; } = "";
    public string Genre { get; init; } = "";
    public string Key { get; init; } = "";
    public string Format { get; init; } = "";
    public string Folder { get; init; } = "";
    public double? MinimumBpm { get; init; }
    public double? MaximumBpm { get; init; }
    public int? MinimumEnergy { get; init; }
    public int? MaximumEnergy { get; init; }
    public LibraryFacet[] Facets { get; init; } = [];
}

public sealed record SavedLibraryFilter(string Name, LibraryFilterCriteria Criteria);

public enum LibraryFacet
{
    NeedsAttention,
    Review,
    MissingGenre,
    MissingArtwork,
    MissingBpm,
    MissingCues,
    AudioProblems,
    AudioNotAnalyzed,
    VolumeNotMeasured,
    DjVersion,
    PlaylistProtected,
    Duplicates,
    VerifiedSuggestion,
    AiReview,
    CleanupPending,
    Ready,
    HasErrors
}
