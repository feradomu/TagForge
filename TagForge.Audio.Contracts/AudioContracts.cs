namespace TagForge.Audio.Contracts;

public enum AudioJobType { AnalyzeP0, AnalyzeP1, Convert, DspChain, QualityScan }

public sealed record AudioJob(
    Guid Id,
    AudioJobType Type,
    string SourcePath,
    string? DestPath,
    IReadOnlyDictionary<string,string> Params,
    int Priority = 0);

public sealed record AudioFeatures(
    string SourcePath,
    TimeSpan Duration,
    string Codec, int SampleRate, int Channels, int Bitrate,
    double? LufsIntegrated, double? TruePeakDb, double? LoudnessRange, double? CrestFactor,
    double? Bpm, double? BpmConfidence, string? Key, double? KeyConfidence,
    double? Energy01,
    string? QualityState, string? QualitySummary,
    string AlgorithmVersion, DateTime AnalyzedUtc);

public interface IAudioWorker
{
    Task<AudioFeatures> ExecuteAsync(AudioJob job, IProgress<double>? progress, CancellationToken ct);
}
