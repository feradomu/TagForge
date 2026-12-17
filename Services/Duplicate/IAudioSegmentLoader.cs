namespace CueForge.Services.Duplicate;

public interface IAudioSegmentLoader
{
    double GetDurationSeconds(string filePath);
    AudioSegment? Load(string filePath, int skipSeconds = 90, int takeSeconds = 30);
}
