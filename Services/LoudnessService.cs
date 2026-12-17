using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CueForge.Services;

public sealed record LoudnessResult(
    double LoudnessLufs,
    double GainDb,
    double PeakDb,
    bool UsesTruePeak,
    bool NeedsClippingAdjustment,
    bool FromCache = false);

public sealed record ReplayGainWriteResult(LoudnessResult? Analysis, bool Applied, bool ExistingTags, string Message);
public sealed record LoudnessOptions(int TargetLufs, double MaximumPeakDb, bool UseTruePeak, bool ProtectFromClipping)
{
    public static LoudnessOptions Safe { get; } = new(-18, -1, true, true);
    public string CacheKey => $"{TargetLufs}|{MaximumPeakDb.ToString("0.0", CultureInfo.InvariantCulture)}|{UseTruePeak}|{ProtectFromClipping}";
}

/// <summary>
/// ReplayGain 2.0/EBU R128 em modo não destrutivo. O rsgain altera somente
/// metadados; o fluxo de áudio não é reencodado. O diário permite remover apenas
/// valores cuja criação foi iniciada pelo TagForge.
/// </summary>
public sealed class LoudnessService
{
    private readonly string _toolPath;
    private readonly string _cacheFolder;
    private readonly string _journalFolder;
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };

    public LoudnessService(string? applicationFolder = null, string? dataFolder = null)
    {
        var root = applicationFolder ?? AppContext.BaseDirectory;
        _toolPath = Path.Combine(root, "Tools", "Rsgain", "rsgain.exe");
        var data = dataFolder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "Loudness");
        _cacheFolder = Path.Combine(data, "Cache");
        _journalFolder = Path.Combine(data, "Desfazer");
    }

    public bool IsAvailable => File.Exists(_toolPath);

    public async Task<LoudnessResult> AnalyzeAsync(string filePath, CancellationToken cancellationToken)
        => await AnalyzeAsync(filePath, LoudnessOptions.Safe, cancellationToken);

    public async Task<LoudnessResult> AnalyzeAsync(string filePath, LoudnessOptions options, CancellationToken cancellationToken)
    {
        ValidateInput(filePath);
        ValidateOptions(options);
        var cached = await TryLoadCacheAsync(filePath, options, cancellationToken);
        if (cached is not null) return cached with { FromCache = true };

        var result = await ScanAsync(filePath, options, writeTags: false, skipExisting: false, cancellationToken)
            ?? throw new InvalidOperationException("O motor não retornou a medição de volume desta faixa.");
        await SaveCacheAsync(filePath, options, result, cancellationToken);
        return result;
    }

    public async Task<ReplayGainWriteResult> ApplyReversibleAsync(string filePath, CancellationToken cancellationToken)
        => await ApplyReversibleAsync(filePath, LoudnessOptions.Safe, cancellationToken);

    public async Task<ReplayGainWriteResult> ApplyReversibleAsync(string filePath, LoudnessOptions options, CancellationToken cancellationToken)
    {
        ValidateInput(filePath);
        ValidateOptions(options);
        var journalPath = JournalPath(filePath);
        if (File.Exists(journalPath))
            return new ReplayGainWriteResult(await AnalyzeAsync(filePath, options, cancellationToken), false, false,
                "ReplayGain já foi aplicado pelo TagForge e pode ser desfeito.");

        // Com -S, ausência de uma linha de resultado significa que o arquivo já
        // possuía ReplayGain. Nesse caso não escrevemos nem criamos diário.
        var probe = await ScanAsync(filePath, options, writeTags: false, skipExisting: true, cancellationToken);
        if (probe is null)
            return new ReplayGainWriteResult(null, false, true,
                "ReplayGain existente preservado; o TagForge não sobrescreveu os valores.");

        Directory.CreateDirectory(_journalFolder);
        var entry = CreateJournal(filePath, "Pendente");
        await WriteJsonAtomicallyAsync(journalPath, entry, cancellationToken);
        try
        {
            var applied = await ScanAsync(filePath, options, writeTags: true, skipExisting: true, cancellationToken);
            if (applied is null)
            {
                TryDelete(journalPath);
                return new ReplayGainWriteResult(null, false, true,
                    "ReplayGain existente detectado durante a gravação e preservado.");
            }

            entry.State = "Aplicado";
            entry.CompletedUtc = DateTime.UtcNow;
            await WriteJsonAtomicallyAsync(journalPath, entry, cancellationToken);
            await SaveCacheAsync(filePath, options, applied, cancellationToken);
            return new ReplayGainWriteResult(applied, true, false,
                "ReplayGain 2.0 aplicado sem reencodificar o áudio.");
        }
        catch
        {
            // Mantemos o estado Pendente: se a ferramenta tiver escrito antes de
            // uma interrupção, o botão Desfazer continua capaz de limpar as tags.
            throw;
        }
    }

    public async Task<bool> UndoAsync(string filePath, CancellationToken cancellationToken)
    {
        ValidateInput(filePath);
        var journalPath = JournalPath(filePath);
        if (!File.Exists(journalPath)) return false;

        var arguments = new[] { "custom", "-s", "d", "-p", "-q", filePath };
        await RunAsync(arguments, cancellationToken);
        TryDelete(journalPath);
        TryDelete(CachePath(filePath));
        return true;
    }

    private async Task<LoudnessResult?> ScanAsync(string filePath, LoudnessOptions options, bool writeTags, bool skipExisting, CancellationToken cancellationToken)
    {
        var arguments = new List<string>
        {
            "custom", "-s", writeTags ? "i" : "s", "-l", options.TargetLufs.ToString(CultureInfo.InvariantCulture),
            "-c", options.ProtectFromClipping ? "a" : "n", "-m", options.MaximumPeakDb.ToString("0.0", CultureInfo.InvariantCulture),
            "-p", "-q", "-O"
        };
        if (options.UseTruePeak) arguments.Add("-t");
        if (skipExisting) arguments.Add("-S");
        arguments.Add(filePath);
        var output = await RunAsync(arguments, cancellationToken);
        return Parse(output.StandardOutput);
    }

    private async Task<ProcessOutput> RunAsync(IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        if (!IsAvailable) throw new FileNotFoundException("Motor ReplayGain não encontrado.", _toolPath);
        var startInfo = new ProcessStartInfo
        {
            FileName = _toolPath,
            WorkingDirectory = Path.GetDirectoryName(_toolPath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        startInfo.Environment["NO_COLOR"] = "1";
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start()) throw new InvalidOperationException("Não foi possível iniciar o motor ReplayGain.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException("A análise de volume excedeu 30 minutos para uma única faixa.");
        }

        var standardOutput = await stdoutTask;
        var standardError = await stderrTask;
        if (process.ExitCode != 0)
            throw new InvalidOperationException(FriendlyToolError(standardError, standardOutput));
        return new ProcessOutput(standardOutput, standardError);
    }

    private static LoudnessResult? Parse(string output)
    {
        var line = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault(value => value.Contains('\t') && !value.StartsWith("Filename\t", StringComparison.OrdinalIgnoreCase));
        if (line is null) return null;
        var columns = line.Split('\t');
        if (columns.Length < 7) return null;
        var offset = columns.Length - 7;
        if (!double.TryParse(columns[offset + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var loudness) ||
            !double.TryParse(columns[offset + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out var gain) ||
            !double.TryParse(columns[offset + 4], NumberStyles.Float, CultureInfo.InvariantCulture, out var peakDb)) return null;
        return new LoudnessResult(loudness, gain, peakDb,
            columns[offset + 5].Equals("True", StringComparison.OrdinalIgnoreCase),
            columns[offset + 6].Equals("Y", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<LoudnessResult?> TryLoadCacheAsync(string filePath, LoudnessOptions options, CancellationToken cancellationToken)
    {
        try
        {
            var path = CachePath(filePath);
            if (!File.Exists(path)) return null;
            await using var stream = File.OpenRead(path);
            var cached = await JsonSerializer.DeserializeAsync<CachedLoudness>(stream, _json, cancellationToken);
            var file = new FileInfo(filePath);
            return cached is not null && cached.FileSize == file.Length && cached.LastWriteUtc == file.LastWriteTimeUtc && cached.OptionsKey == options.CacheKey
                ? cached.Result : null;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Debug.WriteLine($"Cache de loudness ignorado: {ex.Message}");
            return null;
        }
    }

    private async Task SaveCacheAsync(string filePath, LoudnessOptions options, LoudnessResult result, CancellationToken cancellationToken)
    {
        try
        {
            var file = new FileInfo(filePath);
            var cached = new CachedLoudness(file.Length, file.LastWriteTimeUtc, options.CacheKey, result with { FromCache = false });
            Directory.CreateDirectory(_cacheFolder);
            await WriteJsonAtomicallyAsync(CachePath(filePath), cached, cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // O cache é apenas uma otimização: uma pasta de dados bloqueada não
            // pode impedir a análise nem a aplicação reversível de ReplayGain.
            Debug.WriteLine($"Cache de loudness não pôde ser salvo: {ex.Message}");
        }
    }

    private async Task WriteJsonAtomicallyAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        var temp = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(value, _json), Encoding.UTF8, cancellationToken);
            File.Move(temp, path, true);
        }
        finally { TryDelete(temp); }
    }

    private GainJournalEntry CreateJournal(string filePath, string state)
    {
        var file = new FileInfo(filePath);
        return new GainJournalEntry
        {
            FilePath = Path.GetFullPath(filePath), FileSizeBefore = file.Length,
            LastWriteUtcBefore = file.LastWriteTimeUtc, StartedUtc = DateTime.UtcNow, State = state
        };
    }

    private string CachePath(string filePath) => Path.Combine(_cacheFolder, PathHash(filePath) + ".json");
    private string JournalPath(string filePath) => Path.Combine(_journalFolder, PathHash(filePath) + ".json");
    private static string PathHash(string filePath) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(Path.GetFullPath(filePath).ToUpperInvariant())));

    private void ValidateInput(string filePath)
    {
        if (!File.Exists(filePath)) throw new FileNotFoundException("Arquivo de áudio não encontrado.", filePath);
        if (!IsAvailable) throw new FileNotFoundException("Motor ReplayGain não encontrado.", _toolPath);
    }

    private static void ValidateOptions(LoudnessOptions options)
    {
        if (options.TargetLufs is < -30 or > -5) throw new ArgumentOutOfRangeException(nameof(options), "O alvo deve ficar entre -30 e -5 LUFS.");
        if (options.MaximumPeakDb is < -9 or > 0) throw new ArgumentOutOfRangeException(nameof(options), "O teto de pico deve ficar entre -9 e 0 dBTP.");
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Debug.WriteLine(ex.Message); }
    }

    private static string FriendlyToolError(string stderr, string stdout)
    {
        var message = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
        var line = message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim();
        return string.IsNullOrWhiteSpace(line) ? "O motor ReplayGain não conseguiu processar o arquivo." : line;
    }

    private sealed record ProcessOutput(string StandardOutput, string StandardError);
    private sealed record CachedLoudness(long FileSize, DateTime LastWriteUtc, string OptionsKey, LoudnessResult Result);
    private sealed class GainJournalEntry
    {
        public string FilePath { get; set; } = "";
        public long FileSizeBefore { get; set; }
        public DateTime LastWriteUtcBefore { get; set; }
        public DateTime StartedUtc { get; set; }
        public DateTime? CompletedUtc { get; set; }
        public string State { get; set; } = "Pendente";
    }
}
