using SoundFingerprinting.Query;

namespace CueForge.Services.Duplicate;

/// <summary>
/// Orquestrador da cascata offline: AudioSegmentLoader → FingerprintIndexService → decisão por thresholds.
/// Aplica DjVersionTitleGuard via callback opcional antes de confirmar duplicata.
/// Pitch gate é condicional e só executa se EnablePitchShiftSearch == true.
/// </summary>
public sealed class OfflineDuplicateEngine : IOfflineDuplicateEngine
{
    public const float HighConfidenceThreshold = 0.95f;
    public const float MediumConfidenceThreshold = 0.80f;

    /// <summary>
    /// Variações de pitch testadas quando o gate está ativo. ±2%, ±4%, ±6% cobre reamostragem DJ típica.
    /// </summary>
    public static readonly float[] PitchShiftPercentages = [-0.06f, -0.04f, -0.02f, 0.02f, 0.04f, 0.06f];

    private readonly IFingerprintIndexService _fingerprintIndex;
    private readonly IAudioSegmentLoader _segmentLoader;
    private readonly IPitchShiftResampler? _pitchResampler;

    // Independent windows reduce misses caused by short intros/outros or edits.
    private const int WindowSeconds = 30;
    private const int WindowStrideSeconds = 20;

    /// <summary>
    /// Quando true, após falha direta tenta reamostrar o query em cada pitch e reconsultar.
    /// Padrão desligado — só ligar se Fase 1 provar recall pitch &lt;80% e demanda real.
    /// </summary>
    public bool EnablePitchShiftSearch { get; set; } = false;

    /// <summary>
    /// Callback para verificar se duas faixas têm identidade DJ distinta (bootleg/remix). Se retornar true, não agrupa.
    /// Assinatura (queryTrackId, matchedTrackId) → true se versões distintas.
    /// </summary>
    public Func<string, string, bool>? HasDistinctVersion { get; set; }

    public OfflineDuplicateEngine(IFingerprintIndexService fingerprintIndex, IAudioSegmentLoader segmentLoader, IPitchShiftResampler? pitchResampler = null)
    {
        _fingerprintIndex = fingerprintIndex;
        _segmentLoader = segmentLoader;
        _pitchResampler = pitchResampler;
    }

    public async Task<DuplicateResult> CheckDuplicateAsync(string queryFilePath, string queryTrackId, CancellationToken ct = default)
    {
        var sawUsableAudio = false;
        foreach (var skipSeconds in EnumerateWindowOffsets(queryFilePath))
        {
            ct.ThrowIfCancellationRequested();
            var audioSegment = _segmentLoader.Load(queryFilePath, skipSeconds, WindowSeconds);
            if (audioSegment == null || audioSegment.IsEmpty) continue;
            sawUsableAudio = true;

            var queryResult = await _fingerprintIndex.QueryAsync(audioSegment, ct);
            var best = queryResult.BestMatch;
            if (best?.Audio != null)
            {
                var confidence = best.Audio.Confidence;
                var matchedId = best.TrackId;
                var matchedTrackId = matchedId?.Split("#window-", StringSplitOptions.None)[0];
                if (!string.IsNullOrEmpty(matchedTrackId) && HasDistinctVersion?.Invoke(queryTrackId, matchedTrackId) == true)
                {
                    // Guardião DJ bloqueia agrupamento mesmo com confiança alta
                }
                else if (confidence >= HighConfidenceThreshold)
                    return DuplicateResult.Duplicate(matchedTrackId!, confidence, "Acústico");
                else if (confidence >= MediumConfidenceThreshold)
                    return DuplicateResult.Review(matchedTrackId!, confidence, "Acústico");
            }
        }

        if (EnablePitchShiftSearch && _pitchResampler != null)
        {
            if (sawUsableAudio) foreach (var shift in PitchShiftPercentages)
            {
                foreach (var skipSeconds in EnumerateWindowOffsets(queryFilePath))
                {
                    ct.ThrowIfCancellationRequested();
                    var segment = _segmentLoader.Load(queryFilePath, skipSeconds, WindowSeconds);
                    if (segment == null || segment.IsEmpty) continue;
                    var shifted = _pitchResampler.ApplyPitchShift(segment, shift);
                    if (shifted.IsEmpty) continue;
                    var shiftedResult = await _fingerprintIndex.QueryAsync(shifted, ct);
                    var shiftedBest = shiftedResult.BestMatch;
                    if (shiftedBest?.Audio == null) continue;
                    var conf = shiftedBest.Audio.Confidence;
                    var mid = shiftedBest.TrackId;
                    var matchedTrackId = mid?.Split("#window-", StringSplitOptions.None)[0];
                    if (!string.IsNullOrEmpty(matchedTrackId) && HasDistinctVersion?.Invoke(queryTrackId, matchedTrackId) == true)
                        continue;
                    if (conf >= HighConfidenceThreshold)
                        return DuplicateResult.Duplicate(matchedTrackId!, conf, "PitchShift", shift);
                    if (conf >= MediumConfidenceThreshold)
                        return DuplicateResult.Review(matchedTrackId!, conf, "PitchShift", shift);
                }
            }
        }

        return DuplicateResult.NoMatch("Nenhuma correspondência");
    }

    /// <summary>
    /// Indexa uma faixa no modelo LSH para consultas futuras.
    /// </summary>
    public async Task AddToIndexAsync(string trackId, string filePath, CancellationToken ct = default)
    {
        foreach (var skipSeconds in EnumerateWindowOffsets(filePath))
        {
            ct.ThrowIfCancellationRequested();
            var segment = _segmentLoader.Load(filePath, skipSeconds, WindowSeconds);
            if (segment == null || segment.IsEmpty) continue;
            await _fingerprintIndex.AddTrackAsync($"{trackId}#window-{skipSeconds}", segment, ct);
        }
    }

    private IEnumerable<int> EnumerateWindowOffsets(string filePath)
    {
        var duration = _segmentLoader.GetDurationSeconds(filePath);
        if (!double.IsFinite(duration) || duration < 2) yield break;
        var lastStart = Math.Max(0, (int)Math.Floor(duration - Math.Min(WindowSeconds, duration - 1)));
        if (lastStart <= WindowStrideSeconds * 3)
        {
            yield return Math.Max(0, (int)((duration - Math.Min(WindowSeconds, duration - 1)) / 2));
            yield break;
        }

        var count = Math.Min(8, Math.Max(2, (lastStart + WindowStrideSeconds - 1) / WindowStrideSeconds + 1));
        var previous = -1;
        for (var i = 0; i < count; i++)
        {
            var offset = (int)Math.Round(lastStart * (i / (double)(count - 1)));
            if (offset == previous) continue;
            previous = offset;
            yield return offset;
        }
    }
}
