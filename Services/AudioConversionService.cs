using CueForge.Models;
using NAudio.Wave;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace CueForge.Services;

/// <summary>
/// Conversão derivada e não destrutiva. A primeira versão publica WAV PCM,
/// que permite validar completamente o resultado sem depender de encoder externo.
/// </summary>
public sealed class AudioConversionService
{
    public async Task<AudioConversionResult> ConvertAsync(
        string sourcePath,
        string destinationPath,
        AudioConversionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new AudioConversionOptions();
        Validate(sourcePath, destinationPath, options);
        var sourceInfo = new FileInfo(sourcePath);
        var temporary = destinationPath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationPath))!);
            var gain = Math.Pow(10, options.GainDb / 20d);
            var maxAbs = 0d;
            var clippingPrevented = false;
            using (var reader = new AudioFileReader(sourcePath))
            using (var writer = new WaveFileWriter(temporary, new WaveFormat(reader.WaveFormat.SampleRate, 16, reader.WaveFormat.Channels)))
            {
                var startSamples = checked((long)Math.Round(options.TrimStartSeconds * reader.WaveFormat.SampleRate) * reader.WaveFormat.Channels);
                var endSamples = options.TrimEndSeconds is null
                    ? long.MaxValue
                    : checked((long)Math.Round(options.TrimEndSeconds.Value * reader.WaveFormat.SampleRate) * reader.WaveFormat.Channels);
                if (startSamples > 0) SkipSamples(reader, startSamples, cancellationToken);
                var buffer = new float[16_384];
                var processed = startSamples;
                while (processed < endSamples)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var read = reader.Read(buffer, 0, (int)Math.Min(buffer.Length, endSamples - processed));
                    if (read <= 0) break;
                    for (var i = 0; i < read; i++)
                    {
                        var value = buffer[i] * gain;
                        maxAbs = Math.Max(maxAbs, Math.Abs(value));
                    }
                    var scale = options.PreventClipping && maxAbs > 1 ? 1 / maxAbs : 1;
                    if (scale < 1) clippingPrevented = true;
                    for (var i = 0; i < read; i++)
                    {
                        var value = Math.Clamp(buffer[i] * gain * scale, -1, 1);
                        writer.WriteSample((float)value);
                    }
                    processed += read;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            TimeSpan outputDuration;
            using (var verify = new WaveFileReader(temporary))
            {
                if (verify.Length <= 44 || verify.TotalTime <= TimeSpan.Zero)
                    throw new InvalidDataException("A saída WAV não contém áudio válido.");
                outputDuration = verify.TotalTime;
            }
            File.Move(temporary, destinationPath, overwrite: false);
                if (options.CopyTags)
                {
                    try
                    {
                        var source = new TagService().Read(sourcePath, includeArtwork: false);
                        var tags = new TrackItem { FilePath = destinationPath, Artist = source.Artist, Title = source.Title,
                            Album = source.Album, AlbumArtist = source.AlbumArtist, Genre = source.Genre, Comment = source.Comment,
                            Isrc = source.Isrc, MusicBrainzRecordingId = source.MusicBrainzRecordingId,
                            MusicBrainzReleaseId = source.MusicBrainzReleaseId, Year = source.Year, TrackNumber = source.TrackNumber,
                            Key = source.Key, Rating = source.Rating, Grouping = source.Grouping, Label = source.Label,
                            Mood = source.Mood, CustomTags = source.CustomTags };
                        await new TagService().WriteSafelyAsync(tags, createSafetyCopy: false, cancellationToken).ConfigureAwait(false);
                    }
                    catch { /* a conversão continua válida mesmo se tags não puderem ser copiadas */ }
                }
            var outputBytes = new FileInfo(destinationPath).Length;
            var manifestPath = destinationPath + ".tagforge-conversion.json";
            var sourceSha256 = await ComputeSha256Async(sourcePath, cancellationToken).ConfigureAwait(false);
            var manifest = new AudioConversionManifest(1, DateTime.UtcNow, Path.GetFullPath(sourcePath),
                Path.GetFullPath(destinationPath), sourceSha256,
                sourceInfo.Length, outputBytes, JsonSerializer.Serialize(options), clippingPrevented);
            await WriteManifestAtomicallyAsync(manifestPath, manifest, cancellationToken).ConfigureAwait(false);
            return new AudioConversionResult(true, sourcePath, destinationPath, sourceInfo.Length,
                outputBytes, outputDuration, options.GainDb, clippingPrevented, manifestPath,
                $"WAV PCM criado{(clippingPrevented ? " com proteção contra clipping" : "")}.");
        }
        catch (OperationCanceledException) { TryDelete(temporary); throw; }
        catch (Exception ex)
        {
            TryDelete(temporary);
            return new AudioConversionResult(false, sourcePath, destinationPath, sourceInfo.Length, 0,
                TimeSpan.Zero, options.GainDb, false, null, $"Conversão falhou: {ex.Message}");
        }
    }

    private static void Validate(string source, string destination, AudioConversionOptions options)
    {
        if (!File.Exists(source)) throw new FileNotFoundException("O áudio de origem não existe.", source);
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A conversão nunca pode sobrescrever a origem.", nameof(destination));
        if (options.NormalizedExtension != ".wav")
            throw new NotSupportedException("A primeira versão do conversor suporta somente saída .wav.");
        if (options.TrimStartSeconds < 0 || options.TrimEndSeconds is < 0 ||
            options.TrimEndSeconds is not null && options.TrimEndSeconds <= options.TrimStartSeconds)
            throw new ArgumentOutOfRangeException(nameof(options), "Intervalo de trim inválido.");
    }

    private static void SkipSamples(AudioFileReader reader, long samples, CancellationToken token)
    {
        var buffer = new float[16_384];
        while (samples > 0)
        {
            token.ThrowIfCancellationRequested();
            var read = reader.Read(buffer, 0, (int)Math.Min(buffer.Length, samples));
            if (read <= 0) break;
            samples -= read;
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 1024 * 1024, options: FileOptions.SequentialScan | FileOptions.Asynchronous);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    private static async Task WriteManifestAtomicallyAsync(string path, AudioConversionManifest manifest,
        CancellationToken cancellationToken)
    {
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(temporary, json, cancellationToken).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }
}
