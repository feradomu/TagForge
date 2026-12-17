namespace CueForge.Models;

public enum JournalOperationState { Prepared, Running, Completed, PartiallyCompleted, Failed, RollingBack, RolledBack, PartialRollback }
public enum JournalItemState { Prepared, Applied, Verified, Failed, RolledBack, RollbackConflict }

public sealed class JournalOperation
{
    public int SchemaVersion { get; set; } = 1;
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public string Description { get; set; } = "";
    public string ApplicationVersion { get; set; } = "";
    public DateTime StartedUtc { get; set; }
    public DateTime? CompletedUtc { get; set; }
    public JournalOperationState State { get; set; }
    public List<JournalOperationItem> Items { get; set; } = [];
}

public sealed class JournalOperationItem
{
    public string Id { get; set; } = "";
    public string FilePathBefore { get; set; } = "";
    public string FilePathAfter { get; set; } = "";
    public JournalItemState State { get; set; }
    public TagSnapshot Before { get; set; } = new();
    public TagSnapshot? After { get; set; }
    public string Error { get; set; } = "";
    public DateTime UpdatedUtc { get; set; }
}

public sealed record JournalRollbackResult(int Restored, int Conflicts, int Failed, string Message);
