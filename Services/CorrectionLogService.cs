using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.IO;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>Histórico local de ajustes para calibrar o motor; não envia nem expõe o caminho do arquivo.</summary>
public sealed class CorrectionLogService
{
    private readonly string _folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "Correções DJ");
    private readonly JsonSerializerOptions _json = new() { WriteIndented = false };

    public async Task RecordAsync(TrackItem track, string action, CancellationToken cancellationToken = default)
    {
        var trackId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(track.FilePath).ToUpperInvariant())));
        var entry = new CorrectionLogEntry
        {
            TrackId = trackId,
            Genre = track.Genre,
            Action = action,
            OriginalDecision = track.GridDecision,
            JuryConfidence = track.GridJuryConfidence,
            JurorVotes = new Dictionary<string, double>
            {
                ["GridJury.Bpm"] = track.Bpm,
                ["GridJury.FirstBeatMs"] = Math.Round(track.BeatGridOffset * 1000, 1),
                ["StructEngine.Confidence"] = track.StructureConfidence
            },
            UserCorrectedBpm = track.Bpm,
            UserCorrectedFirstBeatMs = Math.Round(track.BeatGridOffset * 1000, 1),
            UserCorrectedCues = track.CuePoints.Select(cue => cue.Clone()).ToList()
        };
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, $"{DateTime.UtcNow:yyyy-MM}.jsonl");
        await File.AppendAllTextAsync(path, JsonSerializer.Serialize(entry, _json) + Environment.NewLine, Encoding.UTF8, cancellationToken);
    }
}
