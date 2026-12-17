using CueForge.Models;

namespace CueForge.Services;

/// <summary>Decisão explicável e não destrutiva; não grava nem reencoda áudio.</summary>
public sealed class AudioMasteringRecommendationService
{
    public AudioMasteringRecommendation Recommend(AudioQualityReport report,
        AudioMasteringPreset preset = AudioMasteringPreset.DjClub, double? customTargetLufs = null)
    {
        var target = customTargetLufs is { } custom && double.IsFinite(custom) ? Math.Clamp(custom, -30, -6) : preset switch
        {
            AudioMasteringPreset.StreamingReference => -14d,
            AudioMasteringPreset.DjHeadphones => -16d,
            AudioMasteringPreset.PreserveDynamics => -18d,
            _ => -12d
        };
        if (!report.DecodeCompleted || !double.IsFinite(report.EstimatedLufs))
            return new(preset, target, 0, 0, false, true,
                "Não processar: a medição não é confiável.", ["Falha de decodificação ou loudness indisponível."]);

        var requested = target - report.EstimatedLufs;
        var peakLimit = -1.0 - report.PeakDb;
        var safe = Math.Max(-24, Math.Min(12, peakLimit));
        var gain = Math.Clamp(requested, -24, safe);
        var reasons = new List<string>();
        if (report.ClippedSampleRatio > 0) reasons.Add("A origem já contém clipping; não tentar recuperar por ganho.");
        if (report.DynamicRangeDb <= 3) reasons.Add("Dinâmica muito baixa; preservar transientes e revisar antes.");
        if (gain < requested - .01) reasons.Add("Ganho limitado pelo true peak para evitar clipping.");
        var review = report.HasProblems || report.State == AudioQualityState.UnableToEvaluate;
        var process = !review && Math.Abs(gain) >= .1;
        var summary = review ? "Revisão manual necessária antes do processamento."
            : process ? $"Aplicar aproximadamente {gain:+0.0;-0.0;0.0} dB com limitador true peak a -1 dBTP."
            : "Já está próximo do alvo; não é necessário processar.";
        return new(preset, target, gain, safe, process, review, summary, reasons);
    }
}
