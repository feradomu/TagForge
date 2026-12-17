namespace CueForge.Models;

public sealed class MetadataCandidate
{
    public string Artist { get; set; } = "";
    public string Title { get; set; } = "";
    public string Album { get; set; } = "";
    public string AlbumArtist { get; set; } = "";
    public string Genre { get; set; } = "";
    public string Comment { get; set; } = "";
    public string CustomTags { get; set; } = "";
    public int Year { get; set; }
    public int TrackNumber { get; set; }
    public double Confidence { get; set; }
    public double RemoteScore { get; set; }
    public double DurationSeconds { get; set; }
    public double FingerprintConfidence { get; set; }
    public string RecordingId { get; set; } = "";
    public string ReleaseId { get; set; } = "";
    public string Isrc { get; set; } = "";
    public string MatchReason { get; set; } = "";
    public string Source { get; set; } = "MusicBrainz";
    public string SourceUrl { get; set; } = "";
    public string ArtworkUrl { get; set; } = "";
    public int IndependentSourceCount { get; set; } = 1;
    public bool ExactIsrcMatch { get; set; }
    /// <summary>Identidade previamente confirmada pelo DJ na base privada local.</summary>
    public bool IsLocallyConfirmed { get; set; }
    /// <summary>Empate resolvido por dois jurados de IA com apoio de evidência objetiva.</summary>
    public bool IsJuryApproved { get; set; }
    public bool HasVersionConflict { get; set; }
    public bool IsSafeForBatch { get; set; }
    public double RunnerUpGap { get; set; }
    public string EvidenceLevel { get; set; } = "Revisar";
    public string Summary => $"{Artist} — {Title}\n{Album}{(Year > 0 ? $" · {Year}" : "")}";
    public string ConfidenceLevel => Confidence >= 90 ? "Alta" : Confidence >= 70 ? "Média" : "Baixa";
    public string ChoiceLabel => $"{EvidenceLevel} · {Confidence:0}% · {Artist} — {Title} · {Source}";
    public string ConfidenceText => $"{EvidenceLevel} · {Confidence:0}% de confiança · {IndependentSourceCount} fonte(s) independente(s) · {Source}{(RunnerUpGap > 0 ? $" · vantagem {RunnerUpGap:0} pontos" : "")}{(string.IsNullOrWhiteSpace(MatchReason) ? "" : $"\n{MatchReason}")}";
}
