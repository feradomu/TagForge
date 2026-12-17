using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Evidência estrutural local e explicável. Trabalha em envelopes já extraídos,
/// portanto não adiciona modelo, telemetria ou dependência externa ao aplicativo.
/// </summary>
public sealed class StructEngineService
{
    public StructEngineResult Analyze(double duration, IReadOnlyList<double> energy, IReadOnlyList<double> onset, double firstAudible)
    {
        if (duration <= 0 || energy.Count == 0)
            return new StructEngineResult(0, 0, 0, 0, false, "StructEngine sem evidência suficiente");

        var firstMusical = Math.Clamp(firstAudible, 0, duration);
        var introLimit = Math.Min(90, Math.Max(12, duration * .28));
        var introEnd = FindPositiveBoundary(energy, 0, introLimit);
        var boundary = FindPositiveBoundary(energy, Math.Min(4, duration), Math.Max(5, duration * .94));
        var introAverage = Average(energy, 0, Math.Min(energy.Count, Math.Max(1, (int)Math.Ceiling(introEnd))));
        var trackAverage = energy.Average();
        var hasLongLowEnergyIntro = introEnd >= 8 && introAverage < Math.Max(.13, trackAverage * .72);
        var onsetStability = onset.Count == 0 ? .45 : Math.Clamp(onset.OrderBy(x => x).ElementAt((int)((onset.Count - 1) * .75)) * 6, 0, 1);
        var boundaryStrength = BoundaryStrength(energy, boundary);
        var confidence = Math.Clamp(42 + boundaryStrength * 34 + onsetStability * 18 + (hasLongLowEnergyIntro ? 6 : 0), 35, 94);
        var summary = hasLongLowEnergyIntro
            ? $"StructEngine: intro baixa até {TimeSpan.FromSeconds(introEnd):m\\:ss}"
            : $"StructEngine: transição principal em {TimeSpan.FromSeconds(boundary):m\\:ss}";
        return new StructEngineResult(firstMusical, introEnd, boundary, Math.Round(confidence, 1), hasLongLowEnergyIntro, summary);
    }

    private static double FindPositiveBoundary(IReadOnlyList<double> values, double from, double to)
    {
        var start = Math.Clamp((int)Math.Floor(from), 1, values.Count - 1);
        var end = Math.Clamp((int)Math.Ceiling(to), start, values.Count - 1);
        var best = start;
        var bestScore = double.MinValue;
        for (var index = start; index <= end; index++)
        {
            var score = BoundaryStrength(values, index);
            if (score > bestScore) { bestScore = score; best = index; }
        }
        return best;
    }

    private static double BoundaryStrength(IReadOnlyList<double> values, double position)
    {
        var index = Math.Clamp((int)Math.Round(position), 0, values.Count - 1);
        var before = Average(values, Math.Max(0, index - 4), index);
        var after = Average(values, index, Math.Min(values.Count, index + 5));
        return Math.Clamp((after - before) * 1.8 + Math.Abs(after - before) * .45, 0, 1);
    }

    private static double Average(IReadOnlyList<double> values, int start, int end)
    {
        if (end <= start) return 0;
        var total = 0d;
        for (var i = start; i < end; i++) total += values[i];
        return total / (end - start);
    }
}
