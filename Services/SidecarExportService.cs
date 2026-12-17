using System.IO;
using System.Text.Json;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Sidecar opcional .tagforge.json — ao lado de cada música, guarda HotCues/Grids/Tags protegidas.
/// Permite recriar biblioteca se pendrive/DB for corrompido (só áudio + sidecars).
/// </summary>
public sealed class SidecarExportService
{
    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };
    private const string Extension = ".tagforge.json";

    public bool IsEnabled { get; set; }

    public string GetSidecarPath(string audioPath) => audioPath + Extension;

    public async Task WriteAsync(TrackItem track, CancellationToken ct)
    {
        if (!IsEnabled) return;
        var sidecar = new SidecarData
        {
            FilePath = track.FilePath,
            FileHash = ComputeHash(track.FilePath),
            Artist = track.Artist, Title = track.Title, Album = track.Album, Genre = track.Genre,
            Key = track.Key, Bpm = track.Bpm, Energy = track.Energy, Rating = track.Rating,
            CustomTags = track.CustomTags, Comment = track.Comment,
            CuePoints = track.CuePoints.ToList(),
            BeatTimes = track.BeatTimes.ToList(),
            DownbeatTimes = track.DownbeatTimes.ToList(),
            BeatGridOffset = track.BeatGridOffset,
            VersionClassification = track.VersionClassification,
            FamilyId = track.FamilyId,
            WrittenAtUtc = DateTime.UtcNow,
            TagForgeVersion = "2.24.0"
        };
        var path = GetSidecarPath(track.FilePath);
        var tmp = path + $".{Guid.NewGuid():N}.tmp";
        var json = JsonSerializer.Serialize(sidecar, Opts);
        await File.WriteAllTextAsync(tmp, json, ct);
        File.Move(tmp, path, true);
        try { File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden); } catch { }
    }

    public async Task<TrackItem?> ReadAsync(string audioPath, CancellationToken ct)
    {
        var path = GetSidecarPath(audioPath);
        if (!File.Exists(path)) return null;
        try
        {
            var json = await File.ReadAllTextAsync(path, ct);
            var data = JsonSerializer.Deserialize<SidecarData>(json);
            if (data == null) return null;
            // Verifica hash para não restaurar sidecar desatualizado
            var currentHash = ComputeHash(audioPath);
            if (data.FileHash != null && currentHash != null && data.FileHash != currentHash)
                return null; // áudio mudou
            var track = new TrackItem { FilePath = audioPath, Artist = data.Artist, Title = data.Title, Album = data.Album, Genre = data.Genre, Key = data.Key, Bpm = data.Bpm, Energy = data.Energy, Rating = data.Rating, CustomTags = data.CustomTags, Comment = data.Comment, VersionClassification = data.VersionClassification, FamilyId = data.FamilyId, BeatGridOffset = data.BeatGridOffset };
            foreach (var c in data.CuePoints) track.CuePoints.Add(c);
            track.BeatTimes = data.BeatTimes; track.DownbeatTimes = data.DownbeatTimes;
            return track;
        }
        catch { return null; }
    }

    public async Task<IReadOnlyList<TrackItem>> RestoreLibraryAsync(string folder, CancellationToken ct)
    {
        if (!Directory.Exists(folder)) return [];
        var sidecars = Directory.GetFiles(folder, "*" + Extension, SearchOption.AllDirectories);
        var list = new List<TrackItem>();
        foreach (var sc in sidecars)
        {
            var audio = sc[..^Extension.Length];
            if (!File.Exists(audio)) continue;
            var t = await ReadAsync(audio, ct);
            if (t != null) list.Add(t);
        }
        return list;
    }

    private static string? ComputeHash(string audioPath)
    {
        try
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            using var s = File.OpenRead(audioPath);
            // Hash só dos primeiros 1MB para performance
            var buf = new byte[Math.Min(1_048_576, (int)s.Length)];
            var read = 0;
            while (read < buf.Length)
            {
                var count = s.Read(buf, read, buf.Length - read);
                if (count == 0) break;
                read += count;
            }
            return Convert.ToHexString(sha.ComputeHash(buf, 0, read));
        }
        catch { return null; }
    }

    private sealed class SidecarData
    {
        public string FilePath { get; set; } = "";
        public string? FileHash { get; set; }
        public string Artist { get; set; } = "";
        public string Title { get; set; } = "";
        public string Album { get; set; } = "";
        public string Genre { get; set; } = "";
        public string Key { get; set; } = "";
        public double Bpm { get; set; }
        public double Energy { get; set; }
        public int Rating { get; set; }
        public string CustomTags { get; set; } = "";
        public string Comment { get; set; } = "";
        public List<CuePoint> CuePoints { get; set; } = [];
        public List<double> BeatTimes { get; set; } = [];
        public List<double> DownbeatTimes { get; set; } = [];
        public double BeatGridOffset { get; set; }
        public string VersionClassification { get; set; } = "";
        public string FamilyId { get; set; } = "";
        public DateTime WrittenAtUtc { get; set; }
        public string TagForgeVersion { get; set; } = "";
    }
}

