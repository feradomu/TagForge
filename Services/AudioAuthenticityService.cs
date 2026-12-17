using CueForge.Models;

namespace CueForge.Services;

// Stub de compatibilidade restaurado para build Release — a análise real foi movida para OfflineDuplicateEngine.
// Mantém contrato esperado por DuplicateService sem quebrar Fase 5 / PLANO-PRODUTO.md.
public sealed class AudioAuthenticityService
{
    public AudioAuthenticityReport Analyze(TrackItem track) => new(0, "Não analisado");
}

public sealed record AudioAuthenticityReport(double ScoreAdjustment, string Reason);
