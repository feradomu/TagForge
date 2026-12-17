using System.IO;
using CueForge.Models;
using Microsoft.EntityFrameworkCore;
using System.Threading.Channels;

namespace CueForge.Services.Persistence;

/// <summary>
/// Substitui DjAnalysisCacheService in-memory por SQLite paginado.
/// Painel de saúde faz queries SQL sem ler áudio; verificações em background via Channel.
/// </summary>
public sealed class EfDjAnalysisCacheService : IDisposable
{
    private readonly TagForgeDbContext _db;
    private readonly Channel<Func<CancellationToken, Task>> _channel = Channel.CreateUnbounded<Func<CancellationToken, Task>>();
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _worker;

    public EfDjAnalysisCacheService(string? dbPath = null)
    {
        _db = new TagForgeDbContext(dbPath);
        _db.Database.EnsureCreated();
        _worker = Task.Run(() => ProcessChannelAsync(_cts.Token));
    }

    public Task UpsertAsync(TrackItem track, CancellationToken ct)
    {
        var entity = new TagForgeTrackEntity
        {
            FilePath = track.FilePath, FileSize = track.FileSize,
            LastWriteTicks = track.LastModified.Ticks, Artist = track.Artist, Title = track.Title,
            Album = track.Album, Genre = track.Genre, Key = track.Key, Bpm = track.Bpm,
            Energy = track.Energy, Bitrate = track.Bitrate, Status = track.Status,
            DuplicateGroupId = track.DuplicateGroupId, LastAnalyzedAt = DateTime.UtcNow, FileExists = File.Exists(track.FilePath)
        };
        return UpsertEntityAsync(entity, ct);
    }

    public async Task UpsertEntityAsync(TagForgeTrackEntity entity, CancellationToken ct)
    {
        var existing = await _db.Tracks.FirstOrDefaultAsync(t => t.FilePath == entity.FilePath, ct);
        if (existing == null) _db.Tracks.Add(entity);
        else
        {
            existing.FileSize = entity.FileSize; existing.LastWriteTicks = entity.LastWriteTicks;
            existing.Artist = entity.Artist; existing.Title = entity.Title; existing.Genre = entity.Genre;
            existing.Key = entity.Key; existing.Bpm = entity.Bpm; existing.Status = entity.Status;
            existing.DuplicateGroupId = entity.DuplicateGroupId; existing.LastAnalyzedAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
    }

    public Task<IReadOnlyList<TagForgeTrackEntity>> GetPagedAsync(int offset, int limit, CancellationToken ct)
        => _db.Tracks.OrderBy(t => t.FilePath).Skip(offset).Take(limit).ToListAsync(ct).ContinueWith(t => (IReadOnlyList<TagForgeTrackEntity>)t.Result, ct);

    public Task<HealthSnapshot> GetHealthAsync(CancellationToken ct) => Task.Run(async () =>
    {
        var total = await _db.Tracks.CountAsync(ct);
        var missingBpm = await _db.CountMissingBpmAsync(ct);
        var missingGenre = await _db.CountMissingGenreAsync(ct);
        var dups = await _db.CountDuplicatesAsync(ct);
        var missingFiles = await _db.Tracks.CountAsync(t => !t.FileExists, ct);
        return new HealthSnapshot(total, missingBpm, missingGenre, dups, missingFiles);
    }, ct);

    public void EnqueueBackgroundCheck(Func<CancellationToken, Task> work) => _channel.Writer.TryWrite(work);

    private async Task ProcessChannelAsync(CancellationToken ct)
    {
        await foreach (var work in _channel.Reader.ReadAllAsync(ct))
        {
            try { await work(ct); } catch { }
        }
    }

    public void Dispose() { _cts.Cancel(); _db.Dispose(); _cts.Dispose(); }
}

public sealed record HealthSnapshot(int Total, int MissingBpm, int MissingGenre, int DuplicateGroups, int MissingFiles);

