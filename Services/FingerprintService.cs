using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace CueForge.Services;

public sealed class FingerprintService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(2);
    private DateTime _lastRequest = DateTime.MinValue;

    public string FpcalcPath => Path.Combine(AppContext.BaseDirectory, "Tools", "fpcalc.exe");
    public bool IsAvailable => File.Exists(FpcalcPath);

    public async Task<FingerprintMatch?> IdentifyAsync(string filePath, string apiKey, CancellationToken cancellationToken)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(apiKey)) return null;
        var startInfo = new ProcessStartInfo
        {
            FileName = FpcalcPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-json");
        startInfo.ArgumentList.Add(filePath);

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Não foi possível iniciar o Chromaprint.");
        // Os streams precisam ser drenados mesmo após o cancelamento para o processo
        // nativo conseguir encerrar sem bloquear os buffers redirecionados.
        var outputTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errorTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProcessTimeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                Debug.WriteLine($"Não foi possível encerrar o Chromaprint: {ex.Message}");
            }
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException("A impressão digital excedeu dois minutos para uma faixa.");
        }
        var output = await outputTask;
        var error = await errorTask;
        if (process.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? "Falha ao analisar a impressão digital." : error.Trim());

        using var fingerprintJson = JsonDocument.Parse(output);
        var root = fingerprintJson.RootElement;
        var duration = root.GetProperty("duration").GetInt32();
        var fingerprint = root.GetProperty("fingerprint").GetString() ?? "";
        if (string.IsNullOrWhiteSpace(fingerprint)) return null;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var wait = TimeSpan.FromMilliseconds(350) - (DateTime.UtcNow - _lastRequest);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellationToken);
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client"] = apiKey.Trim(), ["duration"] = duration.ToString(), ["fingerprint"] = fingerprint,
                ["meta"] = "recordingids", ["format"] = "json"
            });
            using var response = await _http.PostAsync("https://api.acoustid.org/v2/lookup", content, cancellationToken);
            _lastRequest = DateTime.UtcNow;
            response.EnsureSuccessStatusCode();
            using var result = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken));
            if (!result.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0) return null;
            var top = results[0];
            if (!top.TryGetProperty("recordings", out var recordings) || recordings.GetArrayLength() == 0) return null;
            var score = top.TryGetProperty("score", out var scoreElement) ? scoreElement.GetDouble() * 100 : 0;
            var id = recordings[0].TryGetProperty("id", out var idElement) ? idElement.GetString() ?? "" : "";
            return string.IsNullOrWhiteSpace(id) ? null : new FingerprintMatch(id, score);
        }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        _http.Dispose();
        _gate.Dispose();
    }
}

public sealed record FingerprintMatch(string RecordingId, double Confidence);
