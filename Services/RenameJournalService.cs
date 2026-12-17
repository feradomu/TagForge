using System.Text.Json;
using System.Text.Json.Serialization;
using System.IO;

namespace CueForge.Services;

/// <summary>Registro local recuperável de cada renomeação, salvo junto da BaseTagForge.</summary>
public sealed class RenameJournalService
{
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public RenameJournalService(string? path = null) => _path = string.IsNullOrWhiteSpace(path)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "BaseTagForge", "renomeacoes.jsonl")
        : Path.GetFullPath(path);

    public async Task RecordAsync(string previousPath, string newPath, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var entry = new RenameEntry { TimestampUtc = DateTime.UtcNow, PreviousPath = Path.GetFullPath(previousPath), NewPath = Path.GetFullPath(newPath) };
            await File.AppendAllTextAsync(_path, JsonSerializer.Serialize(entry) + Environment.NewLine, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task<RenameUndoResult> UndoLatestAsync(string currentPath, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_path)) return new(false, "Sem histórico de renomeação.", currentPath);
            var fullCurrentPath = Path.GetFullPath(currentPath);
            var available = new List<RenameEntry>();
            await using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 32 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var reader = new StreamReader(stream);
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                try
                {
                    var entry = JsonSerializer.Deserialize<RenameEntry>(line);
                    if (entry is null) continue;
                    if (entry.IsUndoMarker)
                    {
                        var matched = available.FindLastIndex(candidate =>
                            string.Equals(candidate.PreviousPath, entry.PreviousPath, StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(candidate.NewPath, entry.NewPath, StringComparison.OrdinalIgnoreCase));
                        if (matched >= 0) available.RemoveAt(matched);
                    }
                    else available.Add(entry);
                }
                catch (JsonException ex) { System.Diagnostics.Debug.WriteLine($"Entrada de renomeação ignorada: {ex.Message}"); }
            }
            var latest = available.LastOrDefault(entry => string.Equals(entry.NewPath, fullCurrentPath, StringComparison.OrdinalIgnoreCase));
            if (latest is null) return new(false, "Nenhuma renomeação reversível encontrada para este arquivo.", currentPath);
            if (!File.Exists(fullCurrentPath)) return new(false, "O arquivo renomeado não existe mais.", currentPath);
            if (File.Exists(latest.PreviousPath)) return new(false, "O nome anterior já está ocupado; nada foi alterado.", currentPath);
            File.Move(fullCurrentPath, latest.PreviousPath);
            var backup = fullCurrentPath + ".cueforge.bak";
            if (File.Exists(backup)) File.Move(backup, latest.PreviousPath + ".cueforge.bak", true);
            var marker = new RenameEntry { TimestampUtc = DateTime.UtcNow, PreviousPath = latest.PreviousPath, NewPath = latest.NewPath, IsUndoMarker = true };
            await File.AppendAllTextAsync(_path, JsonSerializer.Serialize(marker) + Environment.NewLine, cancellationToken);
            return new(true, "Nome anterior restaurado.", latest.PreviousPath);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Retorna os caminhos antigos ainda ativos, incluindo cadeias A→B→C como A→C.</summary>
    public IReadOnlyDictionary<string, string> GetActiveMappings()
    {
        if (!File.Exists(_path)) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var active = new List<RenameEntry>();
        foreach (var line in File.ReadLines(_path))
        {
            try
            {
                var entry = JsonSerializer.Deserialize<RenameEntry>(line);
                if (entry is null) continue;
                if (entry.IsUndoMarker)
                {
                    var matched = active.FindLastIndex(candidate =>
                        string.Equals(candidate.PreviousPath, entry.PreviousPath, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(candidate.NewPath, entry.NewPath, StringComparison.OrdinalIgnoreCase));
                    if (matched >= 0) active.RemoveAt(matched);
                }
                else active.Add(entry);
            }
            catch (JsonException ex) { System.Diagnostics.Debug.WriteLine($"Entrada de renomeação ignorada: {ex.Message}"); }
        }

        var direct = active.GroupBy(entry => entry.PreviousPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().NewPath, StringComparer.OrdinalIgnoreCase);
        var resolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (oldPath, firstTarget) in direct)
        {
            var target = firstTarget;
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { oldPath };
            while (visited.Add(target) && direct.TryGetValue(target, out var next)) target = next;
            resolved[oldPath] = target;
        }
        return resolved;
    }

    private sealed class RenameEntry
    {
        [JsonPropertyName("timestampUtc")]
        public DateTime TimestampUtc { get; set; }
        [JsonPropertyName("previousPath")]
        public string PreviousPath { get; set; } = "";
        [JsonPropertyName("newPath")]
        public string NewPath { get; set; } = "";
        [JsonPropertyName("isUndoMarker")]
        public bool IsUndoMarker { get; set; }
    }
}

public sealed record RenameUndoResult(bool Success, string Message, string RestoredPath);
