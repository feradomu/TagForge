namespace CueForge.Models;

public sealed class ParsedMetadata
{
    public string Artist { get; init; } = "";
    public string Title { get; init; } = "";
    public string LookupTitle { get; init; } = "";
    public string Comment { get; init; } = "";
    public string Remixer { get; init; } = "";
    public string GenreTag { get; init; } = "";
    public string Version { get; init; } = "";
    public string Key { get; init; } = "";
    public string Featuring { get; init; } = "";
    public string VsArtist { get; init; } = "";
    public string MashupTitle { get; init; } = "";
    public string ReleaseType { get; init; } = "";
    public string ReleaseStatus { get; init; } = "";
    public int Year { get; init; }
    public string ContextEvidence { get; init; } = "";
    public double ContextConfidence { get; init; }
    public bool IsMashup { get; init; }
    public bool IsBootleg { get; init; }
    public bool IsExclusive { get; init; }
    public int TrackNumber { get; init; }
    public double Confidence { get; init; }
    public string Pattern { get; init; } = "";
}
