namespace CueForge.Models;

public enum AudioQualityState
{
    Healthy,
    Attention,
    ConfirmedProblem,
    UnableToEvaluate
}

public enum AudioQualityIssueKind
{
    DecodeError,
    Clipping,
    ExcessiveSilence,
    DcOffset,
    LowDynamics,
    ChannelImbalance,
    PhaseRisk,
    SuspiciousLossySource
}

public sealed record AudioQualityIssue(
    AudioQualityIssueKind Kind,
    string Severity,
    string Message,
    double Measurement);

public sealed record AudioQualityReport(
    string FilePath,
    AudioQualityState State,
    string Format,
    int SampleRate,
    int Channels,
    TimeSpan Duration,
    long FileSize,
    double Peak,
    double PeakDb,
    double Rms,
    double EstimatedLufs,
    double DynamicRangeDb,
    double DcOffset,
    double SilenceRatio,
    double ClippedSampleRatio,
    double ChannelCorrelation,
    IReadOnlyList<AudioQualityIssue> Issues,
    bool DecodeCompleted,
    string Summary)
{
    public bool HasProblems => Issues.Count > 0;
    public string StateLabel => State switch
    {
        AudioQualityState.Healthy => "Saudável",
        AudioQualityState.Attention => "Atenção",
        AudioQualityState.ConfirmedProblem => "Problema confirmado",
        _ => "Não foi possível avaliar"
    };
}
