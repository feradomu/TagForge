using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CueForge.Models;

namespace CueForge.Services;

public sealed class DuplicateQuarantineService
{
    private const string ManifestName = "manifesto-tagforge.json";
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };

    public async Task<DuplicateQuarantineResult> QuarantineAsync(
        string libraryRoot,
        IReadOnlyCollection<DuplicateGroup> groups,
        IReadOnlyCollection<TrackItem> targets,
        CancellationToken token = default)
    {
        var root = Path.GetFullPath(libraryRoot);
        var operationId = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";
        var operationFolder = Path.Combine(GetQuarantineRoot(root), operationId);
        var filesFolder = Path.Combine(operationFolder, "arquivos");
        Directory.CreateDirectory(filesFolder);

        var byId = groups.ToDictionary(group => group.Id);
        var manifest = new DuplicateQuarantineManifest
        {
            OperationId = operationId,
            CreatedUtc = DateTime.UtcNow,
            LibraryRoot = root,
            Entries = targets.Select(track => CreateEntry(root, filesFolder, track, byId)).ToList()
        };
        var manifestPath = Path.Combine(operationFolder, ManifestName);
        await SaveManifestAsync(manifestPath, manifest, token);

        foreach (var entry in manifest.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Status == QuarantineStatus.Blocked) continue;
            try
            {
                var destinationFolder = Path.GetDirectoryName(entry.QuarantinePath)!;
                Directory.CreateDirectory(destinationFolder);
                File.Move(entry.OriginalPath, entry.QuarantinePath, false);

                if (!string.IsNullOrWhiteSpace(entry.OriginalBackupPath) && File.Exists(entry.OriginalBackupPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(entry.QuarantineBackupPath)!);
                    File.Move(entry.OriginalBackupPath, entry.QuarantineBackupPath, false);
                }
                entry.Status = QuarantineStatus.Quarantined;
                entry.ChangedUtc = DateTime.UtcNow;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                entry.Status = File.Exists(entry.QuarantinePath) && !File.Exists(entry.OriginalPath)
                    ? QuarantineStatus.Quarantined
                    : QuarantineStatus.Failed;
                entry.Error = ex.Message;
                entry.ChangedUtc = DateTime.UtcNow;
            }
            await SaveManifestAsync(manifestPath, manifest, token);
        }

        return new DuplicateQuarantineResult(manifestPath,
            manifest.Entries.Where(entry => entry.Status == QuarantineStatus.Quarantined).Select(entry => entry.OriginalPath).ToArray(),
            manifest.Entries.Count(entry => entry.Status == QuarantineStatus.Blocked),
            manifest.Entries.Count(entry => entry.Status == QuarantineStatus.Failed));
    }

    public string? FindLatestManifest(string libraryRoot)
    {
        var quarantineRoot = GetQuarantineRoot(Path.GetFullPath(libraryRoot));
        if (!Directory.Exists(quarantineRoot)) return null;
        return Directory.EnumerateFiles(quarantineRoot, ManifestName, SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    public async Task<DuplicateRestoreResult> RestoreAsync(string manifestPath, CancellationToken token = default)
    {
        var manifest = JsonSerializer.Deserialize<DuplicateQuarantineManifest>(
            await File.ReadAllTextAsync(manifestPath, token), _json)
            ?? throw new InvalidDataException("Manifesto de quarentena inválido.");
        var restored = 0;
        var conflicts = 0;
        var missing = 0;

        foreach (var entry in manifest.Entries.Where(entry => entry.Status != QuarantineStatus.Restored && entry.Status != QuarantineStatus.Blocked))
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(entry.QuarantinePath))
            {
                entry.Status = QuarantineStatus.Missing;
                entry.Error = "Arquivo não encontrado na quarentena.";
                missing++;
            }
            else if (File.Exists(entry.OriginalPath))
            {
                entry.Status = QuarantineStatus.RestoreConflict;
                entry.Error = "Já existe um arquivo no caminho original; nada foi sobrescrito.";
                conflicts++;
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(entry.OriginalPath)!);
                File.Move(entry.QuarantinePath, entry.OriginalPath, false);
                if (!string.IsNullOrWhiteSpace(entry.QuarantineBackupPath) && File.Exists(entry.QuarantineBackupPath) &&
                    !File.Exists(entry.OriginalBackupPath))
                {
                    File.Move(entry.QuarantineBackupPath, entry.OriginalBackupPath, false);
                }
                entry.Status = QuarantineStatus.Restored;
                entry.Error = "";
                entry.ChangedUtc = DateTime.UtcNow;
                restored++;
            }
            await SaveManifestAsync(manifestPath, manifest, token);
        }
        return new DuplicateRestoreResult(manifestPath, restored, conflicts, missing);
    }

    private static DuplicateQuarantineEntry CreateEntry(
        string libraryRoot,
        string filesFolder,
        TrackItem track,
        IReadOnlyDictionary<int, DuplicateGroup> groups)
    {
        groups.TryGetValue(track.DuplicateGroupId, out var group);
        var blockedReason = !File.Exists(track.FilePath) ? "O arquivo não existe mais."
            : group is null ? "O grupo de duplicata não existe mais."
            : ReferenceEquals(group.Keeper, track) || track.IsRecommendedKeeper ? "A melhor cópia nunca pode ir para a quarentena."
            : track.IsCleanupProtected ? "A cópia está protegida."
            : !track.IsMarkedForDeletion ? "A cópia não foi marcada pelo DJ."
            : "";
        var relative = SafeRelativePath(libraryRoot, track.FilePath);
        var destination = Path.Combine(filesFolder, $"grupo-{track.DuplicateGroupId}", relative);
        return new DuplicateQuarantineEntry
        {
            GroupId = track.DuplicateGroupId,
            OriginalPath = Path.GetFullPath(track.FilePath),
            QuarantinePath = destination,
            OriginalBackupPath = track.FilePath + ".cueforge.bak",
            QuarantineBackupPath = destination + ".cueforge.bak",
            KeeperPath = group?.Keeper.FilePath ?? "",
            Safety = group?.SafetyLabel ?? "GRUPO AUSENTE",
            Reason = group?.Reason ?? track.DuplicateReason,
            FileSize = track.FileSize,
            Status = blockedReason.Length == 0 ? QuarantineStatus.Planned : QuarantineStatus.Blocked,
            Error = blockedReason
        };
    }

    private static string SafeRelativePath(string libraryRoot, string filePath)
    {
        var root = Path.GetFullPath(libraryRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(filePath);
        if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            var relative = Path.GetRelativePath(root, full);
            if (!relative.StartsWith("..", StringComparison.Ordinal)) return relative;
        }
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..16];
        return Path.Combine("externos", key, Path.GetFileName(full));
    }

    private static string GetQuarantineRoot(string libraryRoot)
    {
        var trimmed = libraryRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parent = Directory.GetParent(trimmed)?.FullName ?? trimmed;
        var libraryName = Path.GetFileName(trimmed);
        if (string.IsNullOrWhiteSpace(libraryName)) libraryName = "Biblioteca";
        foreach (var invalid in Path.GetInvalidFileNameChars()) libraryName = libraryName.Replace(invalid, '_');
        return Path.Combine(parent, "TagForge Quarentena", libraryName);
    }

    private async Task SaveManifestAsync(string path, DuplicateQuarantineManifest manifest, CancellationToken token)
    {
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(manifest, _json), new UTF8Encoding(false), token);
            File.Move(temporary, path, true);
        }
        finally { try { if (File.Exists(temporary)) File.Delete(temporary); } catch { } }
    }
}

public static class QuarantineStatus
{
    public const string Planned = "Planejado";
    public const string Quarantined = "Em quarentena";
    public const string Restored = "Restaurado";
    public const string Blocked = "Bloqueado";
    public const string Failed = "Falhou";
    public const string Missing = "Ausente";
    public const string RestoreConflict = "Conflito ao restaurar";
}

public sealed class DuplicateQuarantineManifest
{
    public string OperationId { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public string LibraryRoot { get; set; } = "";
    public List<DuplicateQuarantineEntry> Entries { get; set; } = [];
}

public sealed class DuplicateQuarantineEntry
{
    public int GroupId { get; set; }
    public string OriginalPath { get; set; } = "";
    public string QuarantinePath { get; set; } = "";
    public string OriginalBackupPath { get; set; } = "";
    public string QuarantineBackupPath { get; set; } = "";
    public string KeeperPath { get; set; } = "";
    public string Safety { get; set; } = "";
    public string Reason { get; set; } = "";
    public long FileSize { get; set; }
    public string Status { get; set; } = QuarantineStatus.Planned;
    public string Error { get; set; } = "";
    public DateTime? ChangedUtc { get; set; }
}

public sealed record DuplicateQuarantineResult(string ManifestPath, IReadOnlyList<string> QuarantinedOriginalPaths, int Blocked, int Failed);
public sealed record DuplicateRestoreResult(string ManifestPath, int Restored, int Conflicts, int Missing);
