namespace CueForge.Services.Duplicate;

/// <summary>
/// Simula variação de pitch via reamostragem linear (estica/comprime no tempo).
/// Sem dependência de MediaFoundation — interpolação linear pura, adequada para teste offline.
/// O fingerprint é gerado com a taxa original, interpretando o esticamento como mudança de pitch.
/// </summary>
public sealed class PitchShiftResampler : IPitchShiftResampler
{
    public AudioSegment ApplyPitchShift(AudioSegment original, float shiftPercent)
    {
        if (original.IsEmpty) return original;
        if (Math.Abs(shiftPercent) < 1e-6f) return original;

        // shiftPercent = +0.03 → áudio 3% mais curto (pitch mais agudo), taxa efetiva maior
        // Simulamos reamostrando com fator 1/(1+shift) na dimensão temporal.
        // Ex.: shift +6% → newLength = original.Length / 1.06
        double factor = 1.0 + shiftPercent;
        if (factor <= 0.1) factor = 0.1;
        if (factor >= 3.0) factor = 3.0;

        int newLength = (int)(original.Samples.Length / factor);
        if (newLength <= 0) return original;

        var resampled = new float[newLength];
        for (int i = 0; i < newLength; i++)
        {
            double srcIndex = i * factor;
            int lo = (int)srcIndex;
            int hi = Math.Min(lo + 1, original.Samples.Length - 1);
            double frac = srcIndex - lo;
            resampled[i] = (float)(original.Samples[lo] * (1 - frac) + original.Samples[hi] * frac);
        }

        return new AudioSegment { Samples = resampled, SampleRate = original.SampleRate };
    }
}
