using NAudio.Dsp;

namespace CueForge.Services;

internal static class ClapFeatureExtractor
{
    public const int FrameCount = 1001;
    public const int MelCount = 64;
    private const int SampleRate = 48_000;
    private const int FftSize = 1024;
    private const int Hop = 480;
    private const int FrequencyBins = 513;
    private const int Padding = 512;
    private static readonly double[] Window = BuildWindow();
    private static readonly double[][] MelFilters = BuildMelFilters();

    public static float[] Extract(float[] waveform)
    {
        if (waveform.Length != SampleRate * 10) throw new ArgumentException("O CLAP requer exatamente 10 segundos a 48 kHz.", nameof(waveform));
        var padded = ReflectPad(waveform);
        var output = new float[FrameCount * MelCount];
        var fft = new Complex[FftSize];
        var power = new double[FrequencyBins];

        for (var frame = 0; frame < FrameCount; frame++)
        {
            var start = frame * Hop;
            for (var index = 0; index < FftSize; index++)
            {
                fft[index].X = (float)(padded[start + index] * Window[index]);
                fft[index].Y = 0;
            }
            FastFourierTransform.FFT(true, 10, fft);
            for (var bin = 0; bin < FrequencyBins; bin++) power[bin] = fft[bin].X * fft[bin].X + fft[bin].Y * fft[bin].Y;

            for (var mel = 0; mel < MelCount; mel++)
            {
                double sum = 0;
                var filter = MelFilters[mel];
                for (var bin = 0; bin < FrequencyBins; bin++) sum += filter[bin] * power[bin];
                output[frame * MelCount + mel] = (float)(10 * Math.Log10(Math.Max(1e-10, sum)));
            }
        }
        return output;
    }

    private static float[] ReflectPad(float[] source)
    {
        var padded = new float[source.Length + Padding * 2];
        Array.Copy(source, 0, padded, Padding, source.Length);
        var last = source.Length - 1;
        for (var index = 1; index <= Padding; index++)
        {
            padded[Padding - index] = source[Reflect(index, last)];
            padded[last + Padding + index] = source[Reflect(last - index, last)];
        }
        return padded;
    }

    private static int Reflect(int index, int width) => Math.Abs((index + width) % (2 * width) - width);

    private static double[] BuildWindow()
    {
        var result = new double[FftSize];
        for (var index = 0; index < result.Length; index++) result[index] = .5 - .5 * Math.Cos(2 * Math.PI * index / FftSize);
        return result;
    }

    private static double[][] BuildMelFilters()
    {
        var melMin = HertzToSlaneyMel(50);
        var melMax = HertzToSlaneyMel(14_000);
        var centers = Enumerable.Range(0, MelCount + 2)
            .Select(index => SlaneyMelToHertz(melMin + (melMax - melMin) * index / (MelCount + 1d)))
            .ToArray();
        var fftFrequencies = Enumerable.Range(0, FrequencyBins)
            .Select(index => 24_000d * index / (FrequencyBins - 1d)).ToArray();
        var filters = new double[MelCount][];
        for (var mel = 0; mel < MelCount; mel++)
        {
            filters[mel] = new double[FrequencyBins];
            var lowerWidth = centers[mel + 1] - centers[mel];
            var upperWidth = centers[mel + 2] - centers[mel + 1];
            var energyScale = 2d / (centers[mel + 2] - centers[mel]);
            for (var bin = 0; bin < FrequencyBins; bin++)
            {
                var down = (fftFrequencies[bin] - centers[mel]) / lowerWidth;
                var up = (centers[mel + 2] - fftFrequencies[bin]) / upperWidth;
                filters[mel][bin] = Math.Max(0, Math.Min(down, up)) * energyScale;
            }
        }
        return filters;
    }

    private static double HertzToSlaneyMel(double frequency) => frequency >= 1000
        ? 15 + Math.Log(frequency / 1000) * (27 / Math.Log(6.4))
        : 3 * frequency / 200;

    private static double SlaneyMelToHertz(double mel) => mel >= 15
        ? 1000 * Math.Exp(Math.Log(6.4) / 27 * (mel - 15))
        : 200 * mel / 3;
}
