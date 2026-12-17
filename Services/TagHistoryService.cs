using System.Text.Json;
using System.IO;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>Histórico leve de tags: restaura metadados sem manter uma cópia do áudio.</summary>
public sealed class TagHistoryService
{
    private readonly string _path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "BaseTagForge", "historico-tags.jsonl");
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task RecordAsync(TrackItem track, CancellationToken token = default)
    {
        await _gate.WaitAsync(token);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var entry = new Entry { FilePath = Path.GetFullPath(track.FilePath), Snapshot = track.Snapshot(), TimestampUtc = DateTime.UtcNow };
            await File.AppendAllTextAsync(_path, JsonSerializer.Serialize(entry) + Environment.NewLine, token);
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> RestoreLatestAsync(TrackItem track, TagService tags, CancellationToken token = default)
    {
        await _gate.WaitAsync(token);
        try
        {
            if (!File.Exists(_path)) return false;
            var path = Path.GetFullPath(track.FilePath);
            var available = new List<Entry>();
            await using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var reader = new StreamReader(stream);
            while (await reader.ReadLineAsync(token) is { } line)
            {
                try
                {
                    var entry = JsonSerializer.Deserialize<Entry>(line);
                    if (entry is null || !string.Equals(entry.FilePath, path, StringComparison.OrdinalIgnoreCase)) continue;
                    if (entry.IsRestoreMarker) { if (available.Count > 0) available.RemoveAt(available.Count - 1); }
                    else available.Add(entry);
                }
                catch (JsonException ex) { System.Diagnostics.Debug.WriteLine($"Entrada de histórico ignorada: {ex.Message}"); }
            }
            var latest = available.LastOrDefault();
            if (latest is null) return false;
            track.Restore(latest.Snapshot);
            await tags.WriteSafelyAsync(track, false, token);
            track.Original = track.Snapshot();
            var marker = new Entry { FilePath = path, IsRestoreMarker = true, TimestampUtc = DateTime.UtcNow };
            await File.AppendAllTextAsync(_path, JsonSerializer.Serialize(marker) + Environment.NewLine, token);
            return true;
        }
        finally { _gate.Release(); }
    }

    private sealed class Entry
    {
        public string FilePath { get; set; } = "";
        public TagSnapshot Snapshot { get; set; } = new();
        public DateTime TimestampUtc { get; set; }
        public bool IsRestoreMarker { get; set; }
    }
}
