using System.Globalization;
using System.Text;
using TagForge.Domain;

namespace TagForge.Identity;

public sealed record IdentityFieldDecision(
    string Field,
    string Value,
    double Confidence,
    bool MayApplyAutomatically,
    bool HasConflict,
    string Explanation,
    IReadOnlyList<Evidence> SupportingEvidence,
    IReadOnlyList<Evidence> ConflictingEvidence);

/// <summary>
/// Resolve cada campo separadamente. Fontes da mesma família contam uma vez,
/// evitando que vários catálogos derivados da mesma informação inflem a confiança.
/// </summary>
public sealed class FieldIdentityDecisionEngine
{
    private const double AutomaticThreshold = .90;
    private const double StrongConflictThreshold = .72;

    public IdentityFieldDecision Resolve(string field, IEnumerable<Evidence> evidence, string currentValue = "",
        bool preserveCurrentWhenUncertain = false)
    {
        var usable = evidence.Where(e => FieldEquals(e.Field, field) && !string.IsNullOrWhiteSpace(e.Value)).ToList();
        var user = usable.Where(e => e.Family == EvidenceFamily.UserOverride)
            .OrderByDescending(e => e.CalibratedConfidence).FirstOrDefault();
        if (user is not null)
            return Decision(field, user.Value, 1, true, false, "Valor confirmado pelo usuário.", [user], []);

        var candidates = usable.GroupBy(e => Normalize(e.Value)).Where(g => g.Key.Length > 0)
            .Select(g => new Candidate(g.Key, PreferredDisplay(g),
                g.GroupBy(e => e.Family).Select(f => f.MaxBy(e => e.CalibratedConfidence)!).ToList()))
            .Select(c => c with { Score = Combine(c.Evidence.Select(e => Math.Clamp(e.CalibratedConfidence, 0, 1))) })
            .OrderByDescending(c => c.Score).ThenByDescending(c => c.Evidence.Count).ToList();

        if (candidates.Count == 0)
            return Decision(field, currentValue, 0, false, false, "Sem evidência suficiente; valor atual preservado.", [], []);

        var winner = candidates[0];
        var conflicts = candidates.Skip(1).Where(c => c.Score >= StrongConflictThreshold)
            .SelectMany(c => c.Evidence).ToList();
        var independentFamilies = winner.Evidence.Select(e => e.Family).Distinct().Count();
        var currentDisagrees = !string.IsNullOrWhiteSpace(currentValue) && Normalize(currentValue) != winner.Key;
        var hasConflict = conflicts.Count > 0 || currentDisagrees && preserveCurrentWhenUncertain;
        var confidence = hasConflict ? winner.Score * .72 : winner.Score;
        var automatic = confidence >= AutomaticThreshold && independentFamilies >= 2 && !hasConflict;

        if (preserveCurrentWhenUncertain && currentDisagrees && !automatic)
            return Decision(field, currentValue, confidence, false, true,
                $"{field} existente preservado; a alternativa '{winner.Display}' ainda não tem confirmação independente suficiente.",
                winner.Evidence, conflicts);

        var explanation = automatic
            ? $"Confirmado por {independentFamilies} famílias independentes de evidência."
            : hasConflict ? "Existem evidências conflitantes; revisão necessária."
            : "Melhor hipótese disponível, mantida apenas como sugestão.";
        return Decision(field, winner.Display, confidence, automatic, hasConflict, explanation, winner.Evidence, conflicts);
    }

    public IdentityFieldDecision ResolveRemixer(IEnumerable<Evidence> evidence, string currentRemixer) =>
        Resolve("Remixer", evidence, currentRemixer, preserveCurrentWhenUncertain: true);

    private static IdentityFieldDecision Decision(string field, string value, double confidence, bool automatic,
        bool conflict, string explanation, IReadOnlyList<Evidence> supporting, IReadOnlyList<Evidence> conflicting) =>
        new(field, value.Trim(), confidence, automatic, conflict, explanation, supporting, conflicting);

    private static double Combine(IEnumerable<double> values)
    {
        var miss = 1d;
        foreach (var value in values) miss *= 1 - value;
        return 1 - miss;
    }

    private static bool FieldEquals(string left, string right) =>
        string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string PreferredDisplay(IEnumerable<Evidence> evidence) => evidence
        .OrderByDescending(e => e.Family == EvidenceFamily.UserOverride)
        .ThenByDescending(e => e.CalibratedConfidence).ThenByDescending(e => e.Value.Length)
        .First().Value.Trim();

    private static string Normalize(string value)
    {
        var decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(character)) builder.Append(char.ToLowerInvariant(character));
        }
        return builder.ToString();
    }

    private sealed record Candidate(string Key, string Display, IReadOnlyList<Evidence> Evidence, double Score = 0);
}
