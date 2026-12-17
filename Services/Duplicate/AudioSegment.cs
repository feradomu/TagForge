namespace CueForge.Services.Duplicate;

/// <summary>
/// Trecho mono de áudio carregado em memória para fingerprinting.
/// </summary>
public sealed class AudioSegment
{
    public required float[] Samples { get; init; }
    public required int SampleRate { get; init; }

    public double DurationSeconds => SampleRate > 0 ? Samples.Length / (double)SampleRate : 0;

    public bool IsEmpty => Samples.Length == 0;
}
