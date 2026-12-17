namespace TagForge.Domain;

/// <summary>Contrato único da prévia antes de gravar tags ou renomear arquivo.</summary>
public sealed record IdentityPreview(
    string CurrentPath,
    string ProposedPath,
    VersionIdentity Identity,
    double Confidence,
    bool RequiresReview,
    IReadOnlyList<Evidence> Evidence,
    IReadOnlyList<string> Conflicts)
{
    public string DecisionLabel => RequiresReview ? "Revisão necessária" : Confidence >= .90 ? "Pronto para confirmar" : "Sugestão";
}
