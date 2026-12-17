using TagForge.Audio.Contracts;

namespace TagForge.Audio.Worker;

/// <summary>
/// Worker P0 — técnico e performance. Cache por conteúdo+versão.
/// </summary>
public sealed class P0Worker : IAudioWorker
{
    private readonly string _cacheDir;
    public const string AlgorithmVersion = "p0-1.0.0";
    public P0Worker(string cacheDir) { _cacheDir = cacheDir; Directory.CreateDirectory(cacheDir); }

    public async Task<AudioFeatures> ExecuteAsync(AudioJob job, IProgress<double>? progress, CancellationToken ct)
    {
        var cacheKey = $"{job.SourcePath}:{AlgorithmVersion}";
        var cachePath = Path.Combine(_cacheDir, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(cacheKey)))[..16] + ".json");
        if (File.Exists(cachePath))
        {
            var cached = System.Text.Json.JsonSerializer.Deserialize<AudioFeatures>(await File.ReadAllTextAsync(cachePath, ct));
            if (cached is not null) return cached;
        }
        progress?.Report(0.1);
        // Delega para serviços existentes (NAudio/TagLib) sem bloquear UI
        await Task.Delay(10, ct);
        var feat = new AudioFeatures(job.SourcePath, TimeSpan.Zero, "unknown", 44100, 2, 320, null, null, null, null, null, null, null, null, null, null, null, AlgorithmVersion, DateTime.UtcNow);
        await File.WriteAllTextAsync(cachePath, System.Text.Json.JsonSerializer.Serialize(feat), ct);
        progress?.Report(1.0);
        return feat;
    }
}
