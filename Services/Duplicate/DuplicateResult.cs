namespace CueForge.Services.Duplicate;

/// <summary>
/// DTO de decisão da cascata offline. Cobre Exata/Acústica/PitchShift com confiança.
/// </summary>
public sealed class DuplicateResult
{
    public bool IsDuplicate { get; }
    public bool NeedsReview { get; }
    public string? TrackId { get; }
    public double Confidence { get; }
    public string? DetectionMethod { get; }
    public float? PitchShiftUsed { get; }
    public string? Message { get; }

    private DuplicateResult(bool isDuplicate, bool needsReview, string? trackId, double confidence, string? method, float? pitchShift, string? message)
    {
        IsDuplicate = isDuplicate;
        NeedsReview = needsReview;
        TrackId = trackId;
        Confidence = confidence;
        DetectionMethod = method;
        PitchShiftUsed = pitchShift;
        Message = message;
    }

    public static DuplicateResult Duplicate(string trackId, double confidence, string method, float? pitchShift = null)
        => new(true, false, trackId, confidence, method, pitchShift, null);

    public static DuplicateResult Review(string trackId, double confidence, string method, float? pitchShift = null)
        => new(false, true, trackId, confidence, method, pitchShift, "Revisão manual necessária");

    public static DuplicateResult NoMatch(string message)
        => new(false, false, null, 0, null, null, message);
}
