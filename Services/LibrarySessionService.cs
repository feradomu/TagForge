using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Memória incremental de uma pasta. Não copia áudio: guarda somente o estado da
/// ficha e invalida a entrada quando tamanho ou data do arquivo mudam.
/// </summary>
public sealed class LibrarySessionService
{
    private readonly string _folder;
    private readonly JsonSerializerOptions _json = new() { WriteIndented = false };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, string> _lastContentHashes = new(StringComparer.OrdinalIgnoreCase);

    public LibrarySessionService(string? folder = null)
    {
        _folder = string.IsNullOrWhiteSpace(folder)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "Sessões de biblioteca")
            : Path.GetFullPath(folder);
    }

    public async Task<LibrarySessionRestoreResult> RestoreAsync(string libraryFolder, IReadOnlyList<string> paths,
        CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var document = await ReadAsync(libraryFolder, token).ConfigureAwait(false);
            if (document is null) return new(new Dictionary<string, TrackItem>(StringComparer.OrdinalIgnoreCase), 0);
            // Micro-opt: capacity evita rehash (10k faixas) + GetFullPath 1x por path.
            var entries = new Dictionary<string, LibrarySessionEntry>(document.Entries.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var e in document.Entries) entries[e.FilePath] = e;
            var restored = new Dictionary<string, TrackItem>(Math.Min(paths.Count, entries.Count) + 1, StringComparer.OrdinalIgnoreCase);
            var changed = 0;
            foreach (var path in paths)
            {
                token.ThrowIfCancellationRequested();
                var full = Path.GetFullPath(path);
                if (!entries.TryGetValue(full, out var entry)) continue;
                var file = new FileInfo(path);
                if (!file.Exists || file.Length != entry.FileSize || file.LastWriteTimeUtc != entry.LastWriteUtc)
                {
                    changed++;
                    continue;
                }
                restored[path] = RestoreTrack(path, file, entry);
            }
            return new(restored, changed);
        }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(string libraryFolder, IEnumerable<TrackItem> tracks, CancellationToken token = default)
    {
        // Micro-opt: single-pass sem Where+Select+ToList (evita 2 enumerações + File.Exists 2x).
        List<LibrarySessionEntry>? snapshot = null;
        var count = tracks is ICollection<TrackItem> c ? c.Count : 1024;
        snapshot = new List<LibrarySessionEntry>(count);
        foreach (var track in tracks)
        {
            if (!File.Exists(track.FilePath)) continue;
            if (track.Status.StartsWith("Erro de leitura", StringComparison.OrdinalIgnoreCase)) continue;
            snapshot.Add(CreateEntry(track));
        }
        var document = new LibrarySessionDocument
        {
            LibraryFolder = Path.GetFullPath(libraryFolder),
            SavedUtc = DateTime.UtcNow,
            Entries = snapshot
        };
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_folder);
            var path = SessionPath(libraryFolder);
            var contentHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(snapshot, _json)));
            if (_lastContentHashes.TryGetValue(path, out var previousHash) && previousHash == contentHash) return;
            var temporary = path + $".{Guid.NewGuid():N}.tmp";
            try
            {
                // Micro-opt: FileStream direto (sem string gigante em LOH). Dispose antes do Move.
                await using (var fs = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 8192, useAsync: true))
                {
                    await JsonSerializer.SerializeAsync(fs, document, _json, token).ConfigureAwait(false);
                    await fs.FlushAsync(token).ConfigureAwait(false);
                }
                File.Move(temporary, path, true);
                _lastContentHashes[path] = contentHash;
            }
            finally
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(ex.Message); }
            }
        }
        finally { _gate.Release(); }
    }

    private async Task<LibrarySessionDocument?> ReadAsync(string libraryFolder, CancellationToken token)
    {
        var path = SessionPath(libraryFolder);
        if (!File.Exists(path)) return null;
        try
        {
            // Micro-opt: Deserialize via FileStream (sem ReadAllText string gigante).
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: true);
            var document = await JsonSerializer.DeserializeAsync<LibrarySessionDocument>(fs, _json, token).ConfigureAwait(false);
            if (document is not { SchemaVersion: 1 } ||
                !string.Equals(Path.GetFullPath(document.LibraryFolder), Path.GetFullPath(libraryFolder), StringComparison.OrdinalIgnoreCase))
                return null;
            _lastContentHashes[path] = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(document.Entries, _json)));
            return document;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Debug.WriteLine($"Sessão de biblioteca ignorada: {ex.Message}");
            return null;
        }
    }

    private string SessionPath(string libraryFolder)
    {
        var normalized = Path.GetFullPath(libraryFolder).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
        return Path.Combine(_folder, hash + ".json");
    }

    private static LibrarySessionEntry CreateEntry(TrackItem track)
    {
        var file = new FileInfo(track.FilePath);
        return new LibrarySessionEntry
        {
            FilePath = file.FullName, FileSize = file.Length, LastWriteUtc = file.LastWriteTimeUtc,
            Format = track.Format, DurationTicks = track.Duration.Ticks, Bitrate = track.Bitrate,
            HasEmbeddedArtwork = track.HasEmbeddedArtwork,
            Current = track.Snapshot(), Original = track.Original, Status = track.Status,
            Confidence = track.Confidence, AnalysisSource = track.AnalysisSource,
            IsChecked = track.IsChecked, Suggestions = track.Suggestions.ToList(),
            FieldDecisions = track.FieldDecisions.ToList(), TextResolution = track.TextResolution,
            VersionClassification = track.VersionClassification, VersionConfidence = track.VersionConfidence,
            VersionEvidence = track.VersionEvidence, FamilyId = track.FamilyId, FamilyRole = track.FamilyRole,
            FamilyEvidence = track.FamilyEvidence, LoudnessLufs = track.LoudnessLufs,
            ReplayGainDb = track.ReplayGainDb, TruePeakDb = track.TruePeakDb, ReplayGainApplied = track.ReplayGainApplied,
            AudioQualityState = track.AudioQualityState, AudioQualitySummary = track.AudioQualitySummary,
            IntelligenceClusterId = track.IntelligenceClusterId, IntelligenceClusterSummary = track.IntelligenceClusterSummary,
            SmartCratesSummary = track.SmartCratesSummary, SimilarTracksSummary = track.SimilarTracksSummary
        };
    }

    private static TrackItem RestoreTrack(string path, FileInfo file, LibrarySessionEntry entry)
    {
        var track = new TrackItem
        {
            FilePath = path, Format = entry.Format, Duration = TimeSpan.FromTicks(Math.Max(0, entry.DurationTicks)),
            Bitrate = entry.Bitrate, FileSize = file.Length, LastModified = file.LastWriteTime,
            HasEmbeddedArtwork = entry.HasEmbeddedArtwork,
            Original = entry.Original, Status = string.IsNullOrWhiteSpace(entry.Status) ? "Restaurada da memória local" : entry.Status,
            Confidence = entry.Confidence, AnalysisSource = entry.AnalysisSource,
            VersionClassification = entry.VersionClassification, VersionConfidence = entry.VersionConfidence,
            VersionEvidence = entry.VersionEvidence, FamilyId = entry.FamilyId, FamilyRole = entry.FamilyRole,
            FamilyEvidence = entry.FamilyEvidence, LoudnessLufs = entry.LoudnessLufs,
            ReplayGainDb = entry.ReplayGainDb, TruePeakDb = entry.TruePeakDb, ReplayGainApplied = entry.ReplayGainApplied,
            AudioQualityState = string.IsNullOrWhiteSpace(entry.AudioQualityState) ? "Não analisado" : entry.AudioQualityState,
            AudioQualitySummary = string.IsNullOrWhiteSpace(entry.AudioQualitySummary) ? "Qualidade ainda não analisada" : entry.AudioQualitySummary,
            IntelligenceClusterId = entry.IntelligenceClusterId,
            IntelligenceClusterSummary = string.IsNullOrWhiteSpace(entry.IntelligenceClusterSummary) ? "Organização sonora ainda não analisada" : entry.IntelligenceClusterSummary,
            SmartCratesSummary = string.IsNullOrWhiteSpace(entry.SmartCratesSummary) ? "Smart crates ainda não calculadas" : entry.SmartCratesSummary,
            SimilarTracksSummary = string.IsNullOrWhiteSpace(entry.SimilarTracksSummary) ? "Faixas similares ainda não calculadas" : entry.SimilarTracksSummary
        };
        track.Restore(entry.Current);
        track.IsChecked = entry.IsChecked;
        track.SetSuggestions(entry.Suggestions);
        track.SetFieldDecisions(entry.FieldDecisions);
        track.TextResolution = entry.TextResolution;
        return track;
    }

    private sealed class LibrarySessionDocument
    {
        public int SchemaVersion { get; set; } = 1;
        public string LibraryFolder { get; set; } = "";
        public DateTime SavedUtc { get; set; }
        public List<LibrarySessionEntry> Entries { get; set; } = [];
    }

    private sealed class LibrarySessionEntry
    {
        public string FilePath { get; set; } = "";
        public long FileSize { get; set; }
        public DateTime LastWriteUtc { get; set; }
        public string Format { get; set; } = "";
        public long DurationTicks { get; set; }
        public int Bitrate { get; set; }
        public bool? HasEmbeddedArtwork { get; set; }
        public TagSnapshot Current { get; set; } = new();
        public TagSnapshot Original { get; set; } = new();
        public string Status { get; set; } = "Pronto";
        public double Confidence { get; set; }
        public bool IsChecked { get; set; } = true;
        public List<MetadataCandidate> Suggestions { get; set; } = [];
        public List<FieldDecision> FieldDecisions { get; set; } = [];
        public TextResolution? TextResolution { get; set; }
        public string AnalysisSource { get; set; } = "Ainda não analisada";
        public string VersionClassification { get; set; } = "Sem análise de versão DJ";
        public double VersionConfidence { get; set; }
        public string VersionEvidence { get; set; } = "";
        public string FamilyId { get; set; } = "";
        public string FamilyRole { get; set; } = "";
        public string FamilyEvidence { get; set; } = "";
        public double? LoudnessLufs { get; set; }
        public double? ReplayGainDb { get; set; }
        public double? TruePeakDb { get; set; }
        public bool ReplayGainApplied { get; set; }
        public string AudioQualityState { get; set; } = "Não analisado";
        public string AudioQualitySummary { get; set; } = "Qualidade ainda não analisada";
        public int IntelligenceClusterId { get; set; }
        public string IntelligenceClusterSummary { get; set; } = "";
        public string SmartCratesSummary { get; set; } = "";
        public string SimilarTracksSummary { get; set; } = "";
    }
}

public sealed record LibrarySessionRestoreResult(IReadOnlyDictionary<string, TrackItem> Tracks, int ChangedEntries);
