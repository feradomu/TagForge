namespace TagForge.Transactions;

/// <summary>
/// Hamilton/Lamport — nenhuma operação destrutiva sem preflight + journal.
/// </summary>
public enum OperationState { Prepared, Running, Completed, RollingBack, RolledBack, Failed }
public enum ItemState { Pending, Prepared, Applied, Verified, RolledBack, Failed }

public sealed record PreflightReport(
    IReadOnlyList<PlannedItem> Planned,
    IReadOnlyList<PlannedItem> Blocked,
    IReadOnlyList<PlannedItem> Unchanged,
    long RequiredBytes,
    long AvailableBytes);

public sealed record PlannedItem(
    string SourcePath,
    string DestPath,
    string Action,
    ItemState State,
    string? BlockReason);

public sealed class OperationJournal
{
    private readonly string _journalDir;
    public OperationJournal(string journalDir) { _journalDir = journalDir; Directory.CreateDirectory(journalDir); }

    public string JournalPath(Guid operationId) => Path.Combine(_journalDir, operationId + ".jsonl");

    public async Task<Guid> BeginAsync(string operation, string description, CancellationToken ct = default)
    {
        var id = Guid.NewGuid();
        var line = System.Text.Json.JsonSerializer.Serialize(new { id, operation, description, state = nameof(OperationState.Prepared), startedUtc = DateTime.UtcNow });
        await File.AppendAllTextAsync(JournalPath(id), line + Environment.NewLine, ct);
        return id;
    }

    public PreflightReport Preflight(IReadOnlyList<PlannedItem> items, long requiredBytes, long availableBytes)
    {
        var blocked = items.Where(i => i.BlockReason != null).ToList();
        var unchanged = items.Where(i => i.SourcePath.Equals(i.DestPath, StringComparison.OrdinalIgnoreCase) && i.BlockReason == null).ToList();
        var planned = items.Except(blocked).Except(unchanged).ToList();
        if (requiredBytes > availableBytes && planned.Count > 0)
            blocked.AddRange(planned.Select(p => p with { BlockReason = "Espaço insuficiente" }));
        return new PreflightReport(planned, blocked, unchanged, requiredBytes, availableBytes);
    }
}
