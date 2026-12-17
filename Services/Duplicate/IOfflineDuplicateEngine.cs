namespace CueForge.Services.Duplicate;
public interface IOfflineDuplicateEngine
{
    bool EnablePitchShiftSearch { get; set; }
    Task<DuplicateResult> CheckDuplicateAsync(string queryFilePath, string queryTrackId, CancellationToken ct = default);
    Task AddToIndexAsync(string trackId, string filePath, CancellationToken ct = default);
}

