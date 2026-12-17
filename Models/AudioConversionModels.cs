namespace CueForge.Models;

public sealed record AudioConversionOptions(
    string OutputExtension = ".wav",
    double GainDb = 0,
    double TrimStartSeconds = 0,
    double? TrimEndSeconds = null,
    bool PreventClipping = true,
    bool CopyTags = true)
{
    public string NormalizedExtension => OutputExtension.StartsWith('.') ? OutputExtension.ToLowerInvariant() : "." + OutputExtension.ToLowerInvariant();
}

public sealed record AudioConversionResult(
    bool Success,
    string SourcePath,
    string OutputPath,
    long SourceBytes,
    long OutputBytes,
    TimeSpan OutputDuration,
    double AppliedGainDb,
    bool ClippingPrevented,
    string? ManifestPath,
    string Message);

public sealed record AudioConversionManifest(
    int SchemaVersion,
    DateTime CreatedUtc,
    string SourcePath,
    string DestinationPath,
    string SourceSha256,
    long SourceBytes,
    long OutputBytes,
    string Options,
    bool ClippingPrevented);
