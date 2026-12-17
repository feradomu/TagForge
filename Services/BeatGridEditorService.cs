namespace CueForge.Services;

public static class BeatGridEditorService
{
    public static (List<double> Beats, List<double> Downbeats) Build(double bpm, double firstBeatOffset, double duration)
    {
        if (bpm <= 0 || duration <= 0) return ([], []);
        var interval = 60d / bpm;
        var beats = new List<double>();
        var downbeats = new List<double>();
        var anchor = Math.Max(0, firstBeatOffset);
        var firstIndex = (int)Math.Ceiling(-anchor / interval);
        for (var index = firstIndex; ; index++)
        {
            var time = anchor + index * interval;
            if (time > duration + 0.000001) break;
            if (time < 0) continue;
            var rounded = Math.Round(time, 6);
            beats.Add(rounded);
            if (index % 4 == 0) downbeats.Add(rounded);
        }
        return (beats, downbeats);
    }

    public static double Snap(double seconds, IReadOnlyList<double> beats)
    {
        if (beats.Count == 0) return Math.Max(0, seconds);
        return beats.Aggregate((best, next) => Math.Abs(next - seconds) < Math.Abs(best - seconds) ? next : best);
    }

    public static double BpmFromDraggedBeat(double firstBeatOffset, int beatIndex, double newBeatPosition, double currentBpm)
    {
        if (beatIndex == 0) return currentBpm;
        var interval = Math.Abs(newBeatPosition - firstBeatOffset) / Math.Abs(beatIndex);
        return interval <= 0 ? currentBpm : Math.Clamp(60d / interval, 30, 300);
    }
}
