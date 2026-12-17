using CueForge.Models;

namespace CueForge.Services;

/// <summary>Camada de decisão acima da escolha de hipótese (original, metade ou dobro de BPM).</summary>
public sealed class GridJuryPolicy
{
    public GridJuryVerdict Arbitrate(double gridBpm, double localBpm, IReadOnlyList<double> beats,
        IReadOnlyList<double> downbeats, double gridConfidence, StructEngineResult structure)
    {
        var bpmAgreement = localBpm <= 0 || gridBpm <= 0
            ? .5
            : Math.Exp(-Math.Abs(Math.Log2(gridBpm / localBpm)) * 4.5);
        var firstBeat = downbeats.FirstOrDefault(beats.FirstOrDefault());
        var startDelta = Math.Abs(firstBeat - structure.FirstMusicalSeconds);
        var confidence = Math.Clamp(gridConfidence * .78 + structure.StructureConfidence * .22, 0, 100);

        if (beats.Count < 8 || gridConfidence < 55 || bpmAgreement < .48)
            return Verdict(GridDecision.Review, confidence, "jurados locais divergem ou a grade é curta", structure);

        // Há grade utilizável, mas o primeiro compasso não é comprovado: nunca desloca sozinho.
        if (startDelta > 1.2 && structure.FirstMusicalSeconds > .45)
            return Verdict(GridDecision.ConfirmStart, confidence, "BPM consistente; confirme o primeiro beat", structure);

        return Verdict(GridDecision.AutoApply, confidence, "BPM, onsets e estrutura local concordam", structure);
    }

    private static GridJuryVerdict Verdict(GridDecision decision, double confidence, string reason, StructEngineResult structure) =>
        new(decision, Math.Round(confidence, 1), reason, structure);
}
