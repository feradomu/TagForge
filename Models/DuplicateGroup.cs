namespace CueForge.Models;

public sealed class DuplicateGroup
{
    public int Id { get; init; }
    public string Kind { get; init; } = "";
    public double Confidence { get; init; }
    public string ConfidenceLabel { get; init; } = "Revisar";
    public string Reason { get; init; } = "";
    public required List<TrackItem> Tracks { get; init; }
    public TrackItem Keeper => Tracks.First(t => t.IsRecommendedKeeper);
    public DuplicateSafetyAssessment Safety => DuplicateSafetyPolicy.Evaluate(ConfidenceLabel, Kind, Reason);
    public bool CanAutoSelect => Safety.CanAutoSelect;
    public string SafetyLabel => Safety.Label;
    public string DecisionGuidance => Safety.Guidance;

    // "Recuperável" representa apenas o que pode entrar na seleção segura em lote.
    // O espaço potencial de grupos ambíguos permanece visível separadamente, sem
    // induzir o DJ a considerar uma versão musical como sobra descartável.
    public long RecoverableBytes => CanAutoSelect
        ? Tracks.Where(t => !t.IsRecommendedKeeper && !t.IsCleanupProtected).Sum(t => t.FileSize)
        : 0;
    public long PotentialRecoverableBytes => Tracks
        .Where(t => !t.IsRecommendedKeeper && !t.IsCleanupProtected)
        .Sum(t => t.FileSize);
}

public enum DuplicateSafetyLevel
{
    ExactEvidence,
    HighConfidence,
    ManualReview,
    DjVersionProtected
}

public sealed record DuplicateSafetyAssessment(
    DuplicateSafetyLevel Level,
    string Label,
    string Guidance,
    bool CanAutoSelect);

/// <summary>
/// Política única para todas as ações de duplicatas. Evita que a interface,
/// exportadores e decisões em massa interpretem a mesma evidência de maneiras
/// diferentes.
/// </summary>
public static class DuplicateSafetyPolicy
{
    public static DuplicateSafetyAssessment Evaluate(string confidenceLabel, string kind, string reason)
    {
        var evidence = $"{kind} {reason}";
        var versionConflict = evidence.Contains("versões declaradas diferentes", StringComparison.OrdinalIgnoreCase) ||
                              evidence.Contains("preservar remix", StringComparison.OrdinalIgnoreCase) ||
                              evidence.Contains("preservar a identidade", StringComparison.OrdinalIgnoreCase);
        if (versionConflict)
            return new(DuplicateSafetyLevel.DjVersionProtected, "VERSÃO DJ PROTEGIDA",
                "Os áudios se relacionam, mas os nomes declaram remix, edit, bootleg ou outra versão. Somente uma decisão manual pode marcar uma cópia.", false);

        if (confidenceLabel.Equals("Exata", StringComparison.OrdinalIgnoreCase))
            return new(DuplicateSafetyLevel.ExactEvidence, "EXATA · AUTOMAÇÃO SEGURA",
                "Bytes ou áudio PCM são idênticos. A melhor cópia pode ser selecionada em lote; nada é removido sem confirmação.", true);

        if (confidenceLabel.Equals("Alta", StringComparison.OrdinalIgnoreCase))
            return new(DuplicateSafetyLevel.HighConfidence, "ALTA · AUTOMAÇÃO CONTROLADA",
                "A evidência acústica é forte. O TagForge pode preparar a decisão, preservando playlists e exigindo confirmação antes da quarentena.", true);

        return new(DuplicateSafetyLevel.ManualReview, "REVISÃO OBRIGATÓRIA",
            "A semelhança não prova que seja a mesma gravação. O grupo fica fora de qualquer decisão automática.", false);
    }
}

public sealed record DuplicateProgress(
    int Completed,
    int Total,
    string Message,
    string? CurrentFile = null,
    int Failed = 0);

public sealed record DuplicateAnalysisResult(
    List<DuplicateGroup> Groups,
    int TrackCount,
    int AcousticCandidateCount,
    int FingerprintsGenerated,
    int FingerprintsFromCache,
    int FingerprintFailures,
    bool FingerprintToolAvailable,
    string? CacheWarning = null);
