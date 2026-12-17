namespace CueForge.Models;

/// <summary>Resultado seguro da arbitragem: a aplicação só automatiza o que possui evidência suficiente.</summary>
public enum GridDecision
{
    AutoApply,
    ConfirmStart,
    Review
}

public sealed record StructEngineResult(
    double FirstMusicalSeconds,
    double IntroEndSeconds,
    double StrongestBoundarySeconds,
    double StructureConfidence,
    bool HasLongLowEnergyIntro,
    string Summary);

public sealed record GridJuryVerdict(
    GridDecision Decision,
    double Confidence,
    string Reason,
    StructEngineResult Structure);

public sealed class CorrectionLogEntry
{
    public int SchemaVersion { get; set; } = 1;
    public string AlgorithmVersion { get; set; } = "CueForge StructEngine v3";
    public string TrackId { get; set; } = "";
    public string Genre { get; set; } = "";
    public string Action { get; set; } = "";
    public GridDecision OriginalDecision { get; set; }
    public double JuryConfidence { get; set; }
    public Dictionary<string, double> JurorVotes { get; set; } = [];
    public double? UserCorrectedBpm { get; set; }
    public double? UserCorrectedFirstBeatMs { get; set; }
    public List<CuePoint> UserCorrectedCues { get; set; } = [];
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
}
