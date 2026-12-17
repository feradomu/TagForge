using System.IO;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Descobre e lê uma biblioteca fora da camada visual. Leituras novas usam
/// paralelismo limitado; a ordem final dos arquivos permanece determinística.
/// </summary>
public sealed class LibraryImportService
{
    private readonly TagService _tags;
    private readonly LibrarySessionService _sessions;

    public LibraryImportService(TagService tags, LibrarySessionService sessions)
    {
        _tags = tags;
        _sessions = sessions;
    }

    public async Task<LibraryImportResult> ImportAsync(string folder, bool includeSubfolders,
        IProgress<LibraryImportProgress>? progress, CancellationToken cancellationToken)
    {
        var discovery = await Task.Run(
            () => Discover(folder, includeSubfolders, count =>
                progress?.Report(new LibraryImportProgress(LibraryImportPhase.Discovering, count, 0)), cancellationToken),
            cancellationToken).ConfigureAwait(false);
        var remembered = await _sessions.RestoreAsync(folder, discovery.Paths, cancellationToken).ConfigureAwait(false);
        var tracks = new TrackItem[discovery.Paths.Length];
        var reused = 0;
        var reread = 0;
        var processed = 0;
        var parallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 6);

        await Parallel.ForEachAsync(Enumerable.Range(0, discovery.Paths.Length),
            new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = parallelism },
            (index, token) =>
            {
                var path = discovery.Paths[index];
                try
                {
                    if (remembered.Tracks.TryGetValue(path, out var cached))
                    {
                        // Sessões anteriores não guardavam a presença da capa. Complete
                        // só esse dado e mantenha tags, revisão e dados DJ da sessão.
                        if (cached.HasEmbeddedArtwork is null)
                            cached.HasEmbeddedArtwork = _tags.TryReadEmbeddedArtwork(path);
                        tracks[index] = cached;
                        Interlocked.Increment(ref reused);
                    }
                    else
                    {
                        // Micro-opt: sem Task.Run aninhado (Parallel já usa threadpool; hop duplo rouba threads).
                        token.ThrowIfCancellationRequested();
                        tracks[index] = _tags.Read(path, includeArtwork: false);
                        Interlocked.Increment(ref reread);
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    tracks[index] = new TrackItem { FilePath = path, Status = $"Erro de leitura: {Friendly(ex)}" };
                    Interlocked.Increment(ref reread);
                }
                finally
                {
                    var completed = Interlocked.Increment(ref processed);
                    progress?.Report(new LibraryImportProgress(LibraryImportPhase.Reading, completed, discovery.Paths.Length));
                }
                return ValueTask.CompletedTask;
            }).ConfigureAwait(false);

        return new LibraryImportResult(tracks, reused, reread, discovery.SkippedDirectories);
    }

    internal static FolderDiscoveryResult Discover(string root, bool includeSubfolders,
        Action<int>? progress, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException($"A pasta não existe: {root}");
        // Micro-opt: capacity inicial evita realocações em bibliotecas grandes.
        var paths = new List<string>(8192);
        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(root));
        var skippedDirectories = 0;

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            try
            {
                foreach (var path in Directory.EnumerateFiles(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!TagService.SupportedExtensions.Contains(Path.GetExtension(path))) continue;
                    paths.Add(path);
                    if ((paths.Count & 127) == 0) progress?.Invoke(paths.Count);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                skippedDirectories++;
                continue;
            }

            if (!includeSubfolders) continue;
            try
            {
                foreach (var child in Directory.EnumerateDirectories(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (Path.GetFileName(child).Equals("TagForge Quarentena", StringComparison.OrdinalIgnoreCase)) continue;
                    pending.Push(child);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                skippedDirectories++;
            }
        }

        // Micro-opt: OrdinalIgnoreCase é ~3x mais rápido que CurrentCulture (sem colação) e suficiente p/ ordenar paths.
        paths.Sort(StringComparer.OrdinalIgnoreCase);
        progress?.Invoke(paths.Count);
        return new FolderDiscoveryResult(paths.ToArray(), skippedDirectories);
    }

    private static string Friendly(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "sem permissão de leitura",
        IOException => ex.Message,
        _ => ex.Message
    };
}

public enum LibraryImportPhase { Discovering, Reading }

public sealed record LibraryImportProgress(LibraryImportPhase Phase, int Processed, int Total)
{
    public double Percentage => Total <= 0 ? 0 : Processed * 100d / Total;
}

public sealed record LibraryImportResult(IReadOnlyList<TrackItem> Tracks, int Reused, int Reread, int SkippedDirectories);

internal sealed record FolderDiscoveryResult(string[] Paths, int SkippedDirectories);
