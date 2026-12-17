using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Journal append-only por operação. Cada transição acrescenta uma linha JSON pequena;
/// lotes grandes não reescrevem o histórico inteiro. Arquivos legados .json continuam legíveis.
/// </summary>
public sealed class OperationJournalService
{
    private const int SchemaVersion = 1;
    private readonly string _folder;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _json = new();

    public OperationJournalService(string? folder = null) => _folder = string.IsNullOrWhiteSpace(folder)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "BaseTagForge", "journal")
        : Path.GetFullPath(folder);

    public async Task<string> BeginAsync(string type, string description, CancellationToken token = default)
    {
        var operation = new JournalOperation
        {
            Id = $"OP-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..33], Type = type,
            Description = description, StartedUtc = DateTime.UtcNow, State = JournalOperationState.Prepared,
            ApplicationVersion = Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "desconhecida"
        };
        await AppendAsync(operation.Id, new JournalEvent { Kind = "Operation", Operation = operation }, token);
        return operation.Id;
    }

    public Task<string> PrepareItemAsync(string operationId, TrackItem track, CancellationToken token = default) =>
        PrepareItemAsync(operationId, track, track.Original, token);

    public async Task<string> PrepareItemAsync(string operationId, TrackItem track, TagSnapshot beforeSnapshot, CancellationToken token = default)
    {
        var item = new JournalOperationItem
        {
            Id = $"ITEM-{Guid.NewGuid():N}", FilePathBefore = Path.GetFullPath(track.FilePath),
            FilePathAfter = Path.GetFullPath(track.FilePath), State = JournalItemState.Prepared,
            Before = Clone(beforeSnapshot), UpdatedUtc = DateTime.UtcNow
        };
        await AppendAsync(operationId, new JournalEvent { Kind = "Item", Item = item, OperationState = JournalOperationState.Running }, token);
        return item.Id;
    }

    public Task MarkAppliedAsync(string operationId, string itemId, TrackItem track, CancellationToken token = default) =>
        AppendAsync(operationId, ItemEvent(itemId, JournalItemState.Applied, after: track.Snapshot(), pathAfter: track.FilePath), token);

    public Task MarkRenamedAsync(string operationId, string itemId, TrackItem track, string destinationPath, CancellationToken token = default) =>
        AppendAsync(operationId, ItemEvent(itemId, JournalItemState.Applied, after: track.Snapshot(), pathAfter: destinationPath), token);

    public Task MarkRenamePlannedAsync(string operationId, string itemId, string destinationPath, CancellationToken token = default) =>
        AppendAsync(operationId, ItemEvent(itemId, JournalItemState.Prepared, pathAfter: destinationPath), token);

    public Task MarkVerifiedAsync(string operationId, string itemId, CancellationToken token = default) =>
        AppendAsync(operationId, ItemEvent(itemId, JournalItemState.Verified), token);

    public Task MarkFailedAsync(string operationId, string itemId, Exception error, CancellationToken token = default) =>
        AppendAsync(operationId, ItemEvent(itemId, JournalItemState.Failed, error: $"{error.GetType().Name}: {error.Message}"), token);

    public async Task CompleteAsync(string operationId, CancellationToken token = default)
    {
        var operation = await ReadAsync(operationId, token);
        var success = operation.Items.Count(item => item.State == JournalItemState.Verified);
        var incomplete = operation.Items.Count - success;
        var state = incomplete == 0 && success > 0 ? JournalOperationState.Completed
            : success > 0 ? JournalOperationState.PartiallyCompleted : JournalOperationState.Failed;
        await AppendAsync(operationId, new JournalEvent { Kind = "State", OperationState = state, CompletedUtc = DateTime.UtcNow }, token);
    }

    public async Task<IReadOnlyList<JournalOperation>> ListAsync(CancellationToken token = default)
    {
        if (!Directory.Exists(_folder)) return [];
        var ids = Directory.EnumerateFiles(_folder, "OP-*.jsonl").Select(Path.GetFileNameWithoutExtension)
            .Concat(Directory.EnumerateFiles(_folder, "OP-*.json").Select(Path.GetFileNameWithoutExtension))
            .Where(id => id is not null).Distinct(StringComparer.Ordinal).OrderByDescending(id => id).ToArray();
        var results = new List<JournalOperation>(ids.Length);
        foreach (var id in ids)
        {
            token.ThrowIfCancellationRequested();
            try { results.Add(await ReadAsync(id!, token)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        }
        return results;
    }

    public async Task<JournalRollbackResult> RollbackTagsAsync(string operationId, TagService tags, CancellationToken token = default)
    {
        var operation = await ReadAsync(operationId, token);
        await AppendAsync(operationId, new JournalEvent { Kind = "State", OperationState = JournalOperationState.RollingBack }, token);
        var restored = 0; var conflicts = 0; var failed = 0;
        foreach (var item in operation.Items.Where(value => value.State is JournalItemState.Prepared or JournalItemState.Applied or JournalItemState.Verified).Reverse())
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var plannedRename = !string.Equals(item.FilePathBefore, item.FilePathAfter, StringComparison.Ordinal);
                var caseOnlyRename = plannedRename &&
                                     string.Equals(item.FilePathBefore, item.FilePathAfter, StringComparison.OrdinalIgnoreCase);
                var currentPath = File.Exists(item.FilePathAfter)
                    ? item.FilePathAfter
                    : File.Exists(item.FilePathBefore) ? item.FilePathBefore : "";
                if (string.IsNullOrWhiteSpace(currentPath))
                {
                    await AppendAsync(operationId, ItemEvent(item.Id, JournalItemState.RollbackConflict, error: "Arquivo posterior e caminho anterior indisponíveis."), token);
                    conflicts++; continue;
                }
                var current = tags.Read(currentPath, includeArtwork: false);
                if (item.After is not null && !SnapshotsEqual(current.Snapshot(), item.After))
                {
                    await AppendAsync(operationId, ItemEvent(item.Id, JournalItemState.RollbackConflict, error: "O arquivo foi editado após esta operação."), token);
                    conflicts++; continue;
                }
                var wasRenamed = plannedRename && string.Equals(currentPath, item.FilePathAfter, StringComparison.OrdinalIgnoreCase);
                if (wasRenamed && !caseOnlyRename && File.Exists(item.FilePathBefore))
                {
                    await AppendAsync(operationId, ItemEvent(item.Id, JournalItemState.RollbackConflict, error: "O caminho anterior está ocupado."), token);
                    conflicts++; continue;
                }
                current.Restore(item.Before);
                await tags.WriteSafelyAsync(current, false, token);
                if (wasRenamed)
                {
                    MoveIncludingCaseOnly(item.FilePathAfter, item.FilePathBefore);
                    var backup = item.FilePathAfter + ".cueforge.bak";
                    if (File.Exists(backup)) File.Move(backup, item.FilePathBefore + ".cueforge.bak", true);
                }
                await AppendAsync(operationId, ItemEvent(item.Id, JournalItemState.RolledBack), token);
                restored++;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                await AppendAsync(operationId, ItemEvent(item.Id, JournalItemState.RollbackConflict, error: ex.Message), CancellationToken.None);
                failed++;
            }
        }
        var final = conflicts == 0 && failed == 0 ? JournalOperationState.RolledBack : JournalOperationState.PartialRollback;
        await AppendAsync(operationId, new JournalEvent { Kind = "State", OperationState = final, CompletedUtc = DateTime.UtcNow }, token);
        return new(restored, conflicts, failed, $"{restored} restaurado(s), {conflicts} conflito(s), {failed} falha(s).");
    }

    private static void MoveIncludingCaseOnly(string source, string destination)
    {
        if (!string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
        {
            File.Move(source, destination);
            return;
        }
        var folder = Path.GetDirectoryName(source) ?? throw new InvalidOperationException("Pasta de origem inválida.");
        var temporary = Path.Combine(folder, $".tagforge-rollback-{Guid.NewGuid():N}{Path.GetExtension(source)}");
        File.Move(source, temporary);
        try { File.Move(temporary, destination); }
        catch
        {
            if (File.Exists(temporary) && !File.Exists(source)) File.Move(temporary, source);
            throw;
        }
    }

    private async Task<JournalOperation> ReadAsync(string id, CancellationToken token)
    {
        ValidateId(id);
        var eventPath = EventPath(id);
        if (!File.Exists(eventPath))
        {
            var legacyPath = Path.Combine(_folder, id + ".json");
            var legacy = JsonSerializer.Deserialize<JournalOperation>(await File.ReadAllTextAsync(legacyPath, token), _json)
                ?? throw new InvalidDataException("Operação legada inválida.");
            if (legacy.SchemaVersion != SchemaVersion) throw new InvalidDataException("Versão do journal não suportada.");
            return legacy;
        }

        JournalOperation? operation = null;
        var items = new Dictionary<string, JournalOperationItem>(StringComparer.Ordinal);
        await using var stream = new FileStream(eventPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (await reader.ReadLineAsync(token) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            JournalEvent? value;
            try { value = JsonSerializer.Deserialize<JournalEvent>(line, _json); }
            catch (JsonException) { continue; } // Linha final incompleta após queda de energia.
            if (value?.Operation is not null) operation = value.Operation;
            if (value?.Item is not null)
            {
                if (items.TryGetValue(value.Item.Id, out var existing)) Merge(existing, value.Item);
                else items[value.Item.Id] = value.Item;
            }
            if (operation is not null && value?.OperationState is { } state) operation.State = state;
            if (operation is not null && value?.CompletedUtc is { } completed) operation.CompletedUtc = completed;
        }
        if (operation is null || operation.SchemaVersion != SchemaVersion) throw new InvalidDataException("Cabeçalho do journal ausente ou incompatível.");
        operation.Items = items.Values.ToList();
        return operation;
    }

    private async Task AppendAsync(string operationId, JournalEvent value, CancellationToken token)
    {
        ValidateId(operationId);
        await _gate.WaitAsync(token);
        try
        {
            Directory.CreateDirectory(_folder);
            var line = JsonSerializer.Serialize(value, _json) + Environment.NewLine;
            await File.AppendAllTextAsync(EventPath(operationId), line, Encoding.UTF8, token);
        }
        finally { _gate.Release(); }
    }

    private string EventPath(string id) => Path.Combine(_folder, id + ".jsonl");
    private static void ValidateId(string id)
    {
        if (!id.StartsWith("OP-", StringComparison.Ordinal) || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("ID de operação inválido.", nameof(id));
    }

    private static JournalEvent ItemEvent(string id, JournalItemState state, TagSnapshot? after = null, string? pathAfter = null, string? error = null) => new()
    {
        Kind = "Item", Item = new JournalOperationItem
        {
            Id = id, State = state, After = after is null ? null : Clone(after),
            FilePathAfter = string.IsNullOrWhiteSpace(pathAfter) ? "" : Path.GetFullPath(pathAfter), Error = error ?? "", UpdatedUtc = DateTime.UtcNow
        }
    };

    private static void Merge(JournalOperationItem target, JournalOperationItem update)
    {
        target.State = update.State; target.UpdatedUtc = update.UpdatedUtc;
        if (update.After is not null) target.After = update.After;
        if (!string.IsNullOrWhiteSpace(update.FilePathAfter)) target.FilePathAfter = update.FilePathAfter;
        if (!string.IsNullOrWhiteSpace(update.FilePathBefore)) target.FilePathBefore = update.FilePathBefore;
        if (!string.IsNullOrWhiteSpace(update.Error)) target.Error = update.Error;
        if (!SnapshotIsEmpty(update.Before)) target.Before = update.Before;
    }

    private static bool SnapshotIsEmpty(TagSnapshot value) => SnapshotsEqual(value, new TagSnapshot());
    private static TagSnapshot Clone(TagSnapshot value) => JsonSerializer.Deserialize<TagSnapshot>(JsonSerializer.Serialize(value))!;
    private static bool SnapshotsEqual(TagSnapshot left, TagSnapshot right) => JsonSerializer.Serialize(left) == JsonSerializer.Serialize(right);

    private sealed class JournalEvent
    {
        public string Kind { get; set; } = "";
        public JournalOperation? Operation { get; set; }
        public JournalOperationItem? Item { get; set; }
        public JournalOperationState? OperationState { get; set; }
        public DateTime? CompletedUtc { get; set; }
    }
}
