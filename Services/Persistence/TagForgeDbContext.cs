using System.IO;
using Microsoft.EntityFrameworkCore;

namespace CueForge.Services.Persistence;

public sealed class TagForgeTrackEntity
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FilePath { get; set; } = "";
    public long FileSize { get; set; }
    public long LastWriteTicks { get; set; }
    public string Hash { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Title { get; set; } = "";
    public string Album { get; set; } = "";
    public string Genre { get; set; } = "";
    public string Key { get; set; } = "";
    public double Bpm { get; set; }
    public double Energy { get; set; }
    public int Bitrate { get; set; }
    public string Status { get; set; } = "";
    public int DuplicateGroupId { get; set; }
    public string FingerprintJson { get; set; } = ""; // uint[] serializado
    public DateTime LastAnalyzedAt { get; set; } = DateTime.UtcNow;
    public bool FileExists { get; set; } = true;
}

public sealed class TagForgeDbContext : DbContext
{
    public DbSet<TagForgeTrackEntity> Tracks => Set<TagForgeTrackEntity>();

    private readonly string _dbPath;
    public TagForgeDbContext(string? dbPath = null)
    {
        _dbPath = dbPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "tagforge.db");
        Directory.CreateDirectory(Path.GetDirectoryName(_dbPath)!);
    }
    protected override void OnConfiguring(DbContextOptionsBuilder options)
        => options.UseSqlite($"Data Source={_dbPath}");

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<TagForgeTrackEntity>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.FilePath).IsUnique();
            e.HasIndex(x => x.Bpm);
            e.HasIndex(x => x.Key);
            e.HasIndex(x => x.Genre);
            e.HasIndex(x => x.DuplicateGroupId);
            e.HasIndex(x => x.Status);
        });
    }

    // Health queries em ms, sem ler áudio
    public Task<int> CountMissingBpmAsync(CancellationToken ct) => Tracks.CountAsync(t => t.Bpm <= 0, ct);
    public Task<int> CountMissingGenreAsync(CancellationToken ct) => Tracks.CountAsync(t => string.IsNullOrEmpty(t.Genre), ct);
    public Task<int> CountMissingArtworkAsync(CancellationToken ct) => Tracks.CountAsync(t => t.Status.Contains("sem capa"), ct);
    public Task<int> CountDuplicatesAsync(CancellationToken ct) => Tracks.CountAsync(t => t.DuplicateGroupId > 0, ct);
    public Task<int> CountCorruptedAsync(CancellationToken ct) => Tracks.CountAsync(t => !t.FileExists, ct);
}

