using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CueForge.Models;

namespace CueForge.Services;

public sealed record EnrichmentCheckpoint(DateTime SavedUtc, List<MetadataCandidate> Candidates, string Error);

/// <summary>One atomic result per source, query and file revision. Failed queries are checkpoints too.</summary>
public sealed class EnrichmentCheckpointService
{
    private readonly string _folder;
    public EnrichmentCheckpointService(string? folder = null) => _folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "EnrichmentCheckpoints");

    public string Key(string path, string source, string artist, string title)
    {
        var file = new FileInfo(path);
        var revision = file.Exists ? $"{file.Length}:{file.LastWriteTimeUtc.Ticks}" : "missing";
        var identity = JsonSerializer.Serialize(new[] { "v1", Path.GetFullPath(path).ToUpperInvariant(), revision, source, artist, title });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    public async Task<EnrichmentCheckpoint?> LoadAsync(string key, CancellationToken token)
    {
        var path = PathFor(key);
        if (!File.Exists(path)) return null;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, true);
            var result = await JsonSerializer.DeserializeAsync<EnrichmentCheckpoint>(stream, cancellationToken: token);
            if (result is null || result.Candidates is null || result.SavedUtc < DateTime.UtcNow.AddDays(-30) ||
                !string.IsNullOrWhiteSpace(result.Error) && result.SavedUtc < DateTime.UtcNow.AddMinutes(-15)) return null;
            return result;
        }
        catch (JsonException) { return null; }
        catch (IOException) { return null; }
    }

    public async Task SaveAsync(string key, EnrichmentCheckpoint result, CancellationToken token)
    {
        var path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, true))
            {
                await JsonSerializer.SerializeAsync(stream, result, cancellationToken: token);
                await stream.FlushAsync(token);
                stream.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private string PathFor(string key)
    {
        if (key.Length != 64 || !key.All(Uri.IsHexDigit)) throw new ArgumentException("Invalid checkpoint key.", nameof(key));
        return Path.Combine(_folder, key[..2], key + ".json");
    }
}
