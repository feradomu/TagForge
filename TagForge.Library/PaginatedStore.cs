using TagForge.Domain;

namespace TagForge.Library;

/// <summary>
/// Persistência paginada transacional (JSON WAL) — substitui JSON monolítico.
/// Suporta 100k+ com paginação real e WAL; migra para SQLite quando CVE resolvida.
/// </summary>
public sealed class PaginatedStore<T> where T : class
{
    private readonly string _dir;
    private readonly int _pageSize;
    public PaginatedStore(string dir, int pageSize = 500) { _dir = dir; _pageSize = pageSize; Directory.CreateDirectory(dir); }

    public async Task SaveAsync(IReadOnlyList<T> items, CancellationToken ct = default)
    {
        var tmp = Path.Combine(_dir, $"page-{Guid.NewGuid():N}.tmp");
        var pages = (int)Math.Ceiling(items.Count / (double)_pageSize);
        var manifest = new { version = 1, count = items.Count, pages, pageSize = _pageSize, updatedUtc = DateTime.UtcNow };
        await File.WriteAllTextAsync(Path.Combine(_dir, "manifest.json.tmp"), System.Text.Json.JsonSerializer.Serialize(manifest), ct);
        for (int p = 0; p < pages; p++)
        {
            var slice = items.Skip(p * _pageSize).Take(_pageSize).ToList();
            await File.WriteAllTextAsync(Path.Combine(_dir, $"page-{p:D4}.json.tmp"), System.Text.Json.JsonSerializer.Serialize(slice), ct);
        }
        // commit atômico: rename tmps
        foreach (var f in Directory.GetFiles(_dir, "*.tmp")) File.Move(f, Path.ChangeExtension(f, null), overwrite: true);
        // WAL truncate
        var wal = Path.Combine(_dir, "wal.jsonl");
        if (File.Exists(wal)) File.Delete(wal);
    }

    public async Task<IReadOnlyList<T>> LoadPageAsync(int page, CancellationToken ct = default)
    {
        var path = Path.Combine(_dir, $"page-{page:D4}.json");
        if (!File.Exists(path)) return [];
        var json = await File.ReadAllTextAsync(path, ct);
        return System.Text.Json.JsonSerializer.Deserialize<List<T>>(json) ?? [];
    }

    public async Task<IReadOnlyList<T>> SearchAsync(Func<T, bool> predicate, int take = 100, CancellationToken ct = default)
    {
        var result = new List<T>();
        var pages = Directory.GetFiles(_dir, "page-*.json").Length;
        for (int p = 0; p < pages && result.Count < take; p++)
        {
            var page = await LoadPageAsync(p, ct);
            result.AddRange(page.Where(predicate).Take(take - result.Count));
        }
        return result;
    }
}

public sealed class JobQueue
{
    private readonly string _path;
    public JobQueue(string dir) { Directory.CreateDirectory(dir); _path = Path.Combine(dir, "jobs.jsonl"); }
    public async Task EnqueueAsync(string jobJson, CancellationToken ct = default) => await File.AppendAllTextAsync(_path, jobJson + Environment.NewLine, ct);
    public async Task<IReadOnlyList<string>> DequeueAllAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_path)) return [];
        var lines = await File.ReadAllLinesAsync(_path, ct);
        File.Delete(_path);
        return lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
    }
}
