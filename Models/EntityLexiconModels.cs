namespace CueForge.Models;

public enum LexiconEntityRole { Artist, Remixer, Producer }
public enum TextResolutionKind { None, ExactCanonical, ExactAlias, Normalized, FuzzySuggestion, Ambiguous, Rejected }

public sealed class EntityLexiconDocument
{
    public int SchemaVersion { get; set; } = 1;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public List<LexiconEntity> Entities { get; set; } = [];
    public List<LexiconRejection> Rejections { get; set; } = [];
}

public sealed class LexiconEntity
{
    public string Id { get; set; } = "";
    public string EntityType { get; set; } = "PersonOrAct";
    public string Canonical { get; set; } = "";
    public string NormalizedCanonical { get; set; } = "";
    public HashSet<LexiconEntityRole> Roles { get; set; } = [];
    public List<LexiconAlias> Aliases { get; set; } = [];
    public int ConfirmedCount { get; set; }
    public DateTime LastConfirmedUtc { get; set; }
}

public sealed class LexiconAlias
{
    public string Value { get; set; } = "";
    public string Normalized { get; set; } = "";
    public int ConfirmedCount { get; set; }
    public DateTime LastConfirmedUtc { get; set; }
}

public sealed class LexiconRejection
{
    public LexiconEntityRole Role { get; set; }
    public string Input { get; set; } = "";
    public string NormalizedInput { get; set; } = "";
    public string RejectedCanonicalId { get; set; } = "";
    public DateTime RejectedUtc { get; set; }
}

public sealed record TextResolution(
    TextResolutionKind Kind,
    LexiconEntityRole Role,
    string Input,
    string Canonical,
    string EntityId,
    double TextSimilarity,
    double RunnerUpSimilarity,
    int ConfirmedCount,
    string Evidence)
{
    public bool IsResolved => Kind is TextResolutionKind.ExactCanonical or TextResolutionKind.ExactAlias or TextResolutionKind.Normalized;
    public bool RequiresReview => Kind is TextResolutionKind.FuzzySuggestion or TextResolutionKind.Ambiguous;
    public double Margin => Math.Max(0, TextSimilarity - RunnerUpSimilarity);
}
