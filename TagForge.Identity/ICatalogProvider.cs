using TagForge.Domain;

namespace TagForge.Identity;

/// <summary>
/// Contrato canônico — nenhum provedor retorna TrackItem final, apenas fatos/evidências.
/// </summary>
public enum CatalogCapability { SearchText, LookupIsrc, LookupId, PlaylistRead, PlaylistWrite, Artwork, Credits }

public sealed record CatalogFact(
    string Field,
    string Value,
    string Provider,
    EvidenceFamily Family,
    DateTime QueriedUtc,
    double Confidence,
    string Url,
    string License);

public sealed record ProviderHealth(bool Healthy, string? Reason, TimeSpan? RetryAfter);

public interface ICatalogProvider
{
    string Name { get; }
    IReadOnlySet<CatalogCapability> Capabilities { get; }
    Task<IReadOnlyList<CatalogFact>> SearchAsync(string artist, string title, TimeSpan? duration, CancellationToken ct);
    Task<IReadOnlyList<CatalogFact>> LookupIsrcAsync(string isrc, CancellationToken ct);
    Task<IReadOnlyList<CatalogFact>> LookupIdAsync(string providerId, CancellationToken ct);
    ProviderHealth Health { get; }
}
