using SoundFingerprinting.Query;

namespace CueForge.Services.Duplicate;

public interface IFingerprintIndexService
{
    Task AddTrackAsync(string trackId, AudioSegment audio, CancellationToken ct = default);
    Task<AVQueryResult> QueryAsync(AudioSegment audio, CancellationToken ct = default);
    void Clear();
    int Count { get; }
}
