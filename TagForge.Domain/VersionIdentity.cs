namespace TagForge.Domain;

/// <summary>
/// VersionIdentity v1 — contrato canônico de versões (Parte 5 PLANO-MESTRE).
/// Estrutura interna imutável; renderização é idempotente.
/// </summary>
public enum VersionType
{
    Unknown = 0,
    Original = 1,
    Extended = 2,
    Radio = 3,
    Remix = 4,
    Bootleg = 5,
    Mashup = 6,
    Edit = 7,
    Vip = 8,
    Flip = 9,
    Rework = 10,
    Intro = 11,
    Outro = 12,
    Live = 13,
    Instrumental = 14,
    Acapella = 15,
    Transition = 16,
    Dub = 17
}

public enum ReleaseStatus { Unknown = 0, Official = 1, Independent = 2, Promo = 3, Unreleased = 4, WhiteLabel = 5 }
public enum RightsStatus { Unknown = 0, Verified = 1, UserDeclared = 2 }

public sealed record VersionIdentity(
    string[] PrimaryArtists,
    string[] FeaturedArtists,
    string BaseTitle,
    string[] Remixers,
    string MixName,
    VersionType VersionType,
    string[] VersionModifiers,
    string[][] MashupComponents,
    ReleaseStatus ReleaseStatus,
    RightsStatus RightsStatus,
    string RawTitle,
    string RawArtist,
    string RawFilename)
{
    public static VersionIdentity Empty(string rawFilename = "") => new(
        [], [], "", [], "", VersionType.Unknown, [], [], ReleaseStatus.Unknown, RightsStatus.Unknown, "", "", rawFilename);
}

public enum EntityRole { Work, Recording, Version, Asset }

public sealed record WorkId(Guid Value);
public sealed record RecordingId(Guid Value);
public sealed record VersionId(Guid Value);
public sealed record AssetId(Guid Value);
public sealed record ContributorId(Guid Value);

public sealed class Work
{
    public required WorkId Id { get; init; }
    public required string PrimaryTitle { get; init; }
    public string[] Aliases { get; init; } = [];
    public ContributorId[] ComposerIds { get; init; } = [];
}

public sealed class Recording
{
    public required RecordingId Id { get; init; }
    public required WorkId WorkId { get; init; }
    public TimeSpan? Duration { get; init; }
    public string[] Isrcs { get; init; } = [];
    public string? MusicBrainzRecordingId { get; init; }
    public string? ChromaprintFp { get; init; }
}

public sealed class Version
{
    public required VersionId Id { get; init; }
    public required RecordingId RecordingId { get; init; }
    public required VersionIdentity Identity { get; init; }
    public ReleaseStatus ReleaseStatus { get; init; } = ReleaseStatus.Unknown;
    public RightsStatus RightsStatus { get; init; } = RightsStatus.Unknown;
}

public sealed class Asset
{
    public required AssetId Id { get; init; }
    public required VersionId VersionId { get; init; }
    public required string FilePath { get; init; }
    public string Format { get; init; } = "";
    public long FileSize { get; init; }
    public string QuickHash { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public string Chromaprint { get; init; } = "";
    public DateTime LastModifiedUtc { get; init; }
}

public sealed record ExternalIdentity(
    string Provider,
    string EntityType,
    string ExternalId,
    string Url,
    DateTime QueriedUtc,
    TimeSpan? ValidFor);

public sealed record Evidence(
    string Field,
    string Value,
    string Source,
    EvidenceFamily Family,
    DateTime ObservedUtc,
    double RawConfidence,
    double CalibratedConfidence,
    string PositiveEvidence,
    string NegativeEvidence,
    string ModelOrRule,
    string ModelVersion);

public enum EvidenceFamily { LocalMemory, TextParsing, AcousticIdentity, CatalogLookup, NeuralAudio, UserOverride }

public sealed record UserOverride(AssetId AssetId, string Field, string Value, DateTime ConfirmedUtc, string ConfirmedBy);
