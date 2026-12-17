using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.IO;
using CueForge.Models;

namespace CueForge.Services;

public sealed class DjAnalysisCacheService
{
    private readonly string _cacheFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "Análises DJ");
    // Micro-opt: sem indentação (-25% I/O) — cache quente por faixa.
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = false };
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _pathCache = new(StringComparer.OrdinalIgnoreCase);

    public void LoadInto(TrackItem track)
    {
        try
        {
            var path = CachePath(track.FilePath);
            if (!File.Exists(path)) return;
            CachedDjAnalysis? cached;
            // Micro-opt: FileStream sync (LoadInto é sync) sem string intermediária.
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: false);
            cached = JsonSerializer.Deserialize<CachedDjAnalysis>(fs, _jsonOptions);
            var file = new FileInfo(track.FilePath);
            if (cached is null || cached.FileSize != file.Length || cached.LastWriteUtc != file.LastWriteTimeUtc) return;

            if (cached.Bpm > 0) track.Bpm = cached.Bpm;
            if (!string.IsNullOrWhiteSpace(cached.Key)) track.Key = cached.Key;
            if (cached.Energy > 0) track.Energy = cached.Energy;
            track.AnalysisSource = cached.AnalysisSource;
            track.BeatGridOffset = cached.BeatGridOffset;
            track.LoopStartSeconds = cached.LoopStartSeconds;
            track.LoopEndSeconds = cached.LoopEndSeconds;
            track.GridDecision = cached.GridDecision;
            track.GridJuryConfidence = cached.GridJuryConfidence;
            track.StructureConfidence = cached.StructureConfidence;
            track.StructureSummary = cached.StructureSummary;
            track.BeatTimes = cached.Beats ?? [];
            track.DownbeatTimes = cached.Downbeats ?? [];
            track.CuePoints.Clear();
            foreach (var cue in cached.Cues ?? []) track.CuePoints.Add(cue);
            // Micro-opt: single-pass sem LINQ (evita 2x Where + Range+Where por faixa).
            var usedSlots = new HashSet<int>();
            foreach (var cue in track.CuePoints) if (cue.HotCueSlot >= 0) usedSlots.Add(cue.HotCueSlot);
            var nextFree = 0;
            foreach (var cue in track.CuePoints)
            {
                if (cue.HotCueSlot >= 0) continue;
                while (nextFree < 16 && usedSlots.Contains(nextFree)) nextFree++;
                cue.HotCueSlot = nextFree < 16 ? nextFree : -1;
                if (cue.HotCueSlot >= 0) { usedSlots.Add(cue.HotCueSlot); nextFree++; }
            }
        }
        catch { }
    }

    public async Task SaveAsync(TrackItem track, CancellationToken cancellationToken = default)
    {
        var file = new FileInfo(track.FilePath);
        var cached = new CachedDjAnalysis
        {
            FileSize = file.Length,
            LastWriteUtc = file.LastWriteTimeUtc,
            Bpm = track.Bpm,
            Key = track.Key,
            Energy = track.Energy,
            AnalysisSource = track.AnalysisSource,
            BeatGridOffset = track.BeatGridOffset,
            LoopStartSeconds = track.LoopStartSeconds,
            LoopEndSeconds = track.LoopEndSeconds,
            GridDecision = track.GridDecision,
            GridJuryConfidence = track.GridJuryConfidence,
            StructureConfidence = track.StructureConfidence,
            StructureSummary = track.StructureSummary,
            Beats = track.BeatTimes,
            Downbeats = track.DownbeatTimes,
            Cues = CloneCues(track)
        };
        Directory.CreateDirectory(_cacheFolder);
        var path = CachePath(track.FilePath);
        var temp = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            // Micro-opt: Serialize direto p/ FileStream (sem string LOH). Dispose antes do Move.
            await using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 8192, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(fs, cached, _jsonOptions, cancellationToken).ConfigureAwait(false);
                await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            File.Move(temp, path, true);
        }
        finally
        {
            try
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"Não foi possível remover o cache temporário: {ex.Message}");
            }
        }
    }

    private string CachePath(string filePath)
    {
        // Micro-opt: memoiza hash por path (SHA256+ToUpper+GetFullPath por faixa é caro em restore).
        return _pathCache.GetOrAdd(filePath, static (fp, self) =>
        {
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(fp).ToUpperInvariant())));
            return Path.Combine(self._cacheFolder, hash + ".json");
        }, this);
    }

    private static List<CuePoint> CloneCues(TrackItem track)
    {
        var list = new List<CuePoint>(track.CuePoints.Count);
        foreach (var cue in track.CuePoints) list.Add(cue.Clone());
        return list;
    }

    private sealed class CachedDjAnalysis
    {
        public long FileSize { get; set; }
        public DateTime LastWriteUtc { get; set; }
        public double Bpm { get; set; }
        public string Key { get; set; } = "";
        public double Energy { get; set; }
        public string AnalysisSource { get; set; } = "Análise local CueForge";
        public double BeatGridOffset { get; set; }
        public double LoopStartSeconds { get; set; } = -1;
        public double LoopEndSeconds { get; set; } = -1;
        public GridDecision GridDecision { get; set; } = GridDecision.Review;
        public double GridJuryConfidence { get; set; }
        public double StructureConfidence { get; set; }
        public string StructureSummary { get; set; } = "";
        public List<double>? Beats { get; set; }
        public List<double>? Downbeats { get; set; }
        public List<CuePoint>? Cues { get; set; }
    }
}
