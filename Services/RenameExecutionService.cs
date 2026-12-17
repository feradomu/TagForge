using System.IO;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Executa um RenamePlan já congelado. A interface apenas acompanha o progresso e
/// recebe os caminhos concluídos; decisões de escrita, journal e verificação ficam aqui.
/// </summary>
public sealed class RenameExecutionService
{
    private readonly TagService _tags;
    private readonly TagHistoryService _history;
    private readonly BaseTagForgeService _baseTagForge;
    private readonly OperationJournalService _operations;
    private readonly RenameJournalService _renames;

    public RenameExecutionService(TagService tags, TagHistoryService history, BaseTagForgeService baseTagForge,
        OperationJournalService operations, RenameJournalService renames)
    {
        _tags = tags;
        _history = history;
        _baseTagForge = baseTagForge;
        _operations = operations;
        _renames = renames;
    }

    public async Task<RenameExecutionResult> ExecuteAsync(RenamePlan plan,
        IReadOnlyDictionary<TrackItem, TagSnapshot> previewSnapshots,
        Action<TrackItem, string, string>? onRenamed,
        IProgress<RenameExecutionProgress>? progress,
        CancellationToken cancellationToken)
    {
        var renamed = 0;
        var skipped = 0;
        var failed = 0;
        var mappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var journalId = await _operations.BeginAsync("RenameFiles", $"Renomeação de {plan.Items.Count:N0} arquivo(s)", cancellationToken);

        for (var index = 0; index < plan.Items.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = plan.Items[index];
            var track = item.Track;
            if (item.IsBlocked)
            {
                if (previewSnapshots.TryGetValue(track, out var snapshot)) track.Restore(snapshot);
                track.Status = $"Ignorada · {item.Reason}";
                skipped++;
                Report(progress, index, plan.Items.Count);
                continue;
            }

            var sameExactPath = string.Equals(item.SourcePath, item.DestinationPath, StringComparison.Ordinal);
            if (!sameExactPath && File.Exists(item.DestinationPath) &&
                !string.Equals(item.SourcePath, item.DestinationPath, StringComparison.OrdinalIgnoreCase))
            {
                track.Status = $"Ignorada · já existe: {Path.GetFileName(item.DestinationPath)}";
                skipped++;
                Report(progress, index, plan.Items.Count);
                continue;
            }

            string? journalItemId = null;
            var moved = false;
            try
            {
                var diskBefore = _tags.Read(item.SourcePath, includeArtwork: false).Snapshot();
                journalItemId = await _operations.PrepareItemAsync(journalId, track, diskBefore, cancellationToken);
                if (!sameExactPath)
                    await _operations.MarkRenamePlannedAsync(journalId, journalItemId, item.DestinationPath, cancellationToken);
                await _history.RecordAsync(track, cancellationToken);
                await _tags.WriteSafelyAsync(track, false, cancellationToken);
                await _baseTagForge.SaveConfirmedAsync(track, cancellationToken);

                if (!sameExactPath)
                {
                    MoveIncludingCaseOnly(item.SourcePath, item.DestinationPath);
                    moved = true;
                    mappings[item.SourcePath] = item.DestinationPath;
                    await _operations.MarkRenamedAsync(journalId, journalItemId, track, item.DestinationPath, CancellationToken.None);
                    await _operations.MarkVerifiedAsync(journalId, journalItemId, CancellationToken.None);
                    try { MoveBackup(item.SourcePath, item.DestinationPath); }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Arquivo renomeado, mas o backup auxiliar não foi movido: {ex.Message}"); }
                    try { onRenamed?.Invoke(track, item.SourcePath, item.DestinationPath); }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Arquivo renomeado, mas a proteção de playlists não foi atualizada em memória: {ex.Message}"); }
                    try { await _renames.RecordAsync(item.SourcePath, item.DestinationPath, CancellationToken.None); }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Renomeação concluída, mas o diário auxiliar falhou: {ex.Message}"); }
                    track.Status = "Tags corrigidas e arquivo renomeado";
                    renamed++;
                }
                else
                {
                    await _operations.MarkAppliedAsync(journalId, journalItemId, track, cancellationToken);
                    track.Status = "Nome já estava correto";
                    skipped++;
                }
                if (sameExactPath)
                    await _operations.MarkVerifiedAsync(journalId, journalItemId, CancellationToken.None);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                if (journalItemId is not null && !moved)
                    await _operations.MarkFailedAsync(journalId, journalItemId, ex, CancellationToken.None);
                track.Status = sameExactPath ? $"Erro ao gravar tags: {Friendly(ex)}" : $"Não renomeada: {Friendly(ex)}";
                failed++;
            }
            Report(progress, index, plan.Items.Count);
        }

        await _operations.CompleteAsync(journalId, CancellationToken.None);
        return new RenameExecutionResult(renamed, skipped, failed, mappings, journalId);
    }

    /// <summary>Renomeia nomes aprovados sem escrever tags nem copiar o arquivo de áudio.</summary>
    public async Task<RenameExecutionResult> ExecuteNamesOnlyAsync(RenamePlan plan,
        Action<TrackItem, string, string>? onRenamed,
        IProgress<RenameExecutionProgress>? progress, CancellationToken cancellationToken)
    {
        var renamed = 0;
        var skipped = 0;
        var failed = 0;
        var mappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var journalId = await _operations.BeginAsync("RenameFiles", $"Somente nomes de arquivos: {plan.Items.Count:N0} arquivo(s)", cancellationToken);
        for (var index = 0; index < plan.Items.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = plan.Items[index];
            if (item.State != RenamePlanState.Ready) { skipped++; Report(progress, index, plan.Items.Count); continue; }
            string? journalItemId = null;
            try
            {
                // Revalida a situação em disco depois da prévia exibida ao DJ.
                if (!File.Exists(item.SourcePath) ||
                    (File.Exists(item.DestinationPath) &&
                     !string.Equals(item.SourcePath, item.DestinationPath, StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("A origem ou o destino mudou desde a prévia.");
                var diskTrack = _tags.Read(item.SourcePath, includeArtwork: false);
                var diskBefore = diskTrack.Snapshot();
                journalItemId = await _operations.PrepareItemAsync(journalId, item.Track, diskBefore, cancellationToken);
                await _operations.MarkRenamePlannedAsync(journalId, journalItemId, item.DestinationPath, cancellationToken);
                MoveIncludingCaseOnly(item.SourcePath, item.DestinationPath);
                mappings[item.SourcePath] = item.DestinationPath;
                await _operations.MarkRenamedAsync(journalId, journalItemId, diskTrack, item.DestinationPath, CancellationToken.None);
                await _operations.MarkVerifiedAsync(journalId, journalItemId, CancellationToken.None);
                try { await _renames.RecordAsync(item.SourcePath, item.DestinationPath, CancellationToken.None); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Diário auxiliar: {ex.Message}"); }
                try { onRenamed?.Invoke(item.Track, item.SourcePath, item.DestinationPath); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Proteção de playlists: {ex.Message}"); }
                item.Track.Status = "Nome do arquivo atualizado; tags preservadas";
                renamed++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                if (journalItemId is not null && !mappings.ContainsKey(item.SourcePath))
                    await _operations.MarkFailedAsync(journalId, journalItemId, ex, CancellationToken.None);
                item.Track.Status = $"Não renomeada: {Friendly(ex)}";
                failed++;
            }
            Report(progress, index, plan.Items.Count);
        }
        await _operations.CompleteAsync(journalId, CancellationToken.None);
        return new RenameExecutionResult(renamed, skipped, failed, mappings, journalId);
    }

    private static void MoveIncludingCaseOnly(string source, string destination)
    {
        if (!string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
        {
            File.Move(source, destination);
            return;
        }

        var folder = Path.GetDirectoryName(source) ?? throw new InvalidOperationException("Pasta de origem inválida.");
        var temporary = Path.Combine(folder, $".tagforge-case-{Guid.NewGuid():N}{Path.GetExtension(source)}");
        File.Move(source, temporary);
        try { File.Move(temporary, destination); }
        catch
        {
            if (File.Exists(temporary) && !File.Exists(source)) File.Move(temporary, source);
            throw;
        }
    }

    private static void MoveBackup(string source, string destination)
    {
        var backup = source + ".cueforge.bak";
        if (File.Exists(backup)) File.Move(backup, destination + ".cueforge.bak", true);
    }

    private static void Report(IProgress<RenameExecutionProgress>? progress, int index, int total) =>
        progress?.Report(new RenameExecutionProgress(index + 1, total));

    private static string Friendly(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "sem permissão para alterar o arquivo",
        IOException => ex.Message,
        _ => ex.Message
    };
}

public sealed record RenameExecutionProgress(int Processed, int Total)
{
    public double Percentage => Total == 0 ? 100 : Processed * 100d / Total;
}

public sealed record RenameExecutionResult(int Renamed, int Skipped, int Failed,
    IReadOnlyDictionary<string, string> Mappings, string JournalId);
