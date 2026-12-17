using System.IO;
using System.Text.Json;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>Cache persistente, limitado e recuperável das consultas públicas de metadados.</summary>
public sealed class CatalogQueryCache
{
    private const int MaximumEntries = 5000;
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _json = new() { WriteIndented = false };
    private Dictionary<string, Entry>? _entries;

    public CatalogQueryCache(string? folder = null)
    {
        folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "CatalogCache");
        _path = Path.Combine(folder, "queries-v1.json");
    }

    public async Task<CatalogCacheResult?> FindAsync(string key, TimeSpan freshFor, TimeSpan staleFor, CancellationToken token)
    {
        await _gate.WaitAsync(token);
        try
        {
            var entries = await LoadAsync(token);
            if (!entries.TryGetValue(key, out var entry)) return null;
            var age = DateTime.UtcNow - entry.CreatedUtc;
            if (age > staleFor) return null;
            return new CatalogCacheResult(entry.Candidates, age <= freshFor, entry.CreatedUtc);
        }
        finally { _gate.Release(); }
    }

    public async Task StoreAsync(string key, IReadOnlyList<MetadataCandidate> candidates, CancellationToken token)
    {
        await _gate.WaitAsync(token);
        try
        {
            var entries = await LoadAsync(token);
            entries[key] = new Entry { CreatedUtc = DateTime.UtcNow, Candidates = candidates.ToArray() };
            if (entries.Count > MaximumEntries)
            {
                // Micro-opt: evita OrderBy+Select+ToArray (O(n log n) com closures) — Array.Sort sobre snapshot.
                var overflow = entries.Count - MaximumEntries;
                var snapshot = new KeyValuePair<string, Entry>[entries.Count];
                var i = 0;
                foreach (var kv in entries) snapshot[i++] = kv;
                Array.Sort(snapshot, static (a, b) => a.Value.CreatedUtc.CompareTo(b.Value.CreatedUtc));
                for (var r = 0; r < overflow; r++) entries.Remove(snapshot[r].Key);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + $".{Guid.NewGuid():N}.tmp";
            try
            {
                // Micro-opt: serializa direto p/ FileStream (sem string intermediária gigante em LOH).
                // Nota: flush+dispose ANTES do Move (Windows bloqueia Move com handle aberto).
                await using (var fs = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 8192, useAsync: true))
                {
                    await JsonSerializer.SerializeAsync(fs, entries, _json, token).ConfigureAwait(false);
                    await fs.FlushAsync(token).ConfigureAwait(false);
                }
                File.Move(temporary, _path, true);
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(ex.Message); }
            }
        }
        finally { _gate.Release(); }
    }

    private async Task<Dictionary<string, Entry>> LoadAsync(CancellationToken token)
    {
        if (_entries is not null) return _entries;
        try
        {
            if (!File.Exists(_path))
            {
                _entries = new Dictionary<string, Entry>(MaximumEntries + 1);
            }
            else
            {
                // Micro-opt: Deserialize via FileStream (sem ReadAllText string gigante) + capacity inicial.
                await using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true);
                _entries = await JsonSerializer.DeserializeAsync<Dictionary<string, Entry>>(fs, _json, token).ConfigureAwait(false)
                    ?? new Dictionary<string, Entry>(MaximumEntries + 1);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Debug.WriteLine($"Cache de catálogos ignorado: {ex.Message}");
            _entries = [];
        }
        return _entries;
    }

    private sealed class Entry
    {
        public DateTime CreatedUtc { get; set; }
        public MetadataCandidate[] Candidates { get; set; } = [];
    }
}

public sealed record CatalogCacheResult(IReadOnlyList<MetadataCandidate> Candidates, bool IsFresh, DateTime CreatedUtc);
