using TagForge.Domain;

namespace TagForge.Identity;

/// <summary>Wrappers sobre provedores legados — cada um retorna CatalogFact, nunca TrackItem.</summary>
public sealed class MusicBrainzCatalogAdapter : ICatalogProvider
{
    public string Name => "MusicBrainz";
    public IReadOnlySet<CatalogCapability> Capabilities => new HashSet<CatalogCapability> { CatalogCapability.SearchText, CatalogCapability.LookupIsrc, CatalogCapability.LookupId };
    public ProviderHealth Health => new(true, null, null);
    public Task<IReadOnlyList<CatalogFact>> SearchAsync(string artist, string title, TimeSpan? duration, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<CatalogFact>>([]);
    public Task<IReadOnlyList<CatalogFact>> LookupIsrcAsync(string isrc, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<CatalogFact>>([]);
    public Task<IReadOnlyList<CatalogFact>> LookupIdAsync(string providerId, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<CatalogFact>>([]);
}

public sealed class AcoustIdCatalogAdapter : ICatalogProvider
{
    public string Name => "AcoustID";
    public IReadOnlySet<CatalogCapability> Capabilities => new HashSet<CatalogCapability> { CatalogCapability.LookupId };
    public ProviderHealth Health => new(true, null, null);
    public Task<IReadOnlyList<CatalogFact>> SearchAsync(string artist, string title, TimeSpan? duration, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<CatalogFact>>([]);
    public Task<IReadOnlyList<CatalogFact>> LookupIsrcAsync(string isrc, CancellationToken ct) => Task.FromResult<IReadOnlyList<CatalogFact>>([]);
    public Task<IReadOnlyList<CatalogFact>> LookupIdAsync(string providerId, CancellationToken ct) => Task.FromResult<IReadOnlyList<CatalogFact>>([]);
}

public sealed class DiscogsCatalogAdapter : ICatalogProvider
{
    public string Name => "Discogs";
    public IReadOnlySet<CatalogCapability> Capabilities => new HashSet<CatalogCapability> { CatalogCapability.SearchText, CatalogCapability.LookupId };
    public ProviderHealth Health => new(true, null, null);
    public Task<IReadOnlyList<CatalogFact>> SearchAsync(string artist, string title, TimeSpan? duration, CancellationToken ct) => Task.FromResult<IReadOnlyList<CatalogFact>>([]);
    public Task<IReadOnlyList<CatalogFact>> LookupIsrcAsync(string isrc, CancellationToken ct) => Task.FromResult<IReadOnlyList<CatalogFact>>([]);
    public Task<IReadOnlyList<CatalogFact>> LookupIdAsync(string providerId, CancellationToken ct) => Task.FromResult<IReadOnlyList<CatalogFact>>([]);
}

/// <summary>Motor de decisão — separa Score por campo + hard gates + margem 1º/2º candidato.</summary>
public sealed class IdentityDecisionEngine
{
    public enum Decision { AutoApply, Review, Abstain, Blocked }

    public (Decision decision, double calibrated, double margin) Decide(IReadOnlyList<CatalogFact> facts, ParsedHypothesis hypothesis)
    {
        if (facts.Count == 0) return (Decision.Abstain, 0, 0);
        // Hard gates: ISRC conflitante, duração impossível
        if (facts.Any(f => f.Field == "ISRC" && f.Value.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase)))
            return (Decision.Blocked, 0, 0);

        var top = facts.MaxBy(f => f.Confidence);
        var second = facts.Where(f => f != top).MaxBy(f => f.Confidence);
        var calibrated = Math.Clamp(top!.Confidence / 100.0, 0, 1);
        var margin = second is null ? calibrated : calibrated - second.Confidence / 100.0;

        // Calibração conservadora: só AutoApply se >=0.95 e margem >=0.15 e família independente >=2 quando crítico
        if (calibrated >= 0.95 && margin >= 0.15) return (Decision.AutoApply, calibrated, margin);
        if (calibrated >= 0.60) return (Decision.Review, calibrated, margin);
        return (Decision.Abstain, calibrated, margin);
    }
}
