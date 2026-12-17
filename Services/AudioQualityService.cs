using CueForge.Models;
using NAudio.Dsp;
using NAudio.Wave;
using System.IO;

namespace CueForge.Services;

/// <summary>
/// Diagnóstico local, somente leitura, de integridade e qualidade perceptual.
/// Não reencoda, não grava tags e não afirma que uma fonte lossy é lossless.
/// </summary>
public sealed class AudioQualityService
{
    private const int BufferSize = 16_384;
    private const float SilenceThreshold = 0.001f;
    private const float ClipThreshold = 0.999f;

    public Task<AudioQualityReport> AnalyzeAsync(string filePath, CancellationToken cancellationToken = default) =>
        Task.Run(() => Analyze(filePath, cancellationToken), cancellationToken);

    public AudioQualityReport Analyze(string filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("O caminho do áudio é obrigatório.", nameof(filePath));
        if (!File.Exists(filePath)) throw new FileNotFoundException("O arquivo de áudio não existe.", filePath);

        var file = new FileInfo(filePath);
        var issues = new List<AudioQualityIssue>();
        try
        {
            using var reader = new AudioFileReader(filePath);
            var channels = Math.Max(1, reader.WaveFormat.Channels);
            var sampleRate = reader.WaveFormat.SampleRate;
            var perChannelSum = new double[channels];
            var perChannelEnergy = new double[channels];
            var interleaved = new float[BufferSize * channels];
            var totalSamples = 0L;
            var clippedSamples = 0L;
            var silentSamples = 0L;
            var max = 0d;
            var sumSquares = 0d;
            var stereoProduct = 0d;
            var stereoLeftEnergy = 0d;
            var stereoRightEnergy = 0d;
            var previousLeft = 0f;
            var spectrum = new SpectralCutoffAnalyzer(sampleRate, reader.TotalTime);

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = reader.Read(interleaved, 0, interleaved.Length);
                if (read <= 0) break;
                for (var index = 0; index < read; index++)
                {
                    var value = interleaved[index];
                    var absolute = Math.Abs(value);
                    max = Math.Max(max, absolute);
                    sumSquares += value * value;
                    if (absolute >= ClipThreshold) clippedSamples++;
                    if (absolute <= SilenceThreshold) silentSamples++;
                    var channel = index % channels;
                    if (channel == 0) spectrum.Add(value);
                    perChannelSum[channel] += value;
                    perChannelEnergy[channel] += value * value;
                    if (channels == 2)
                    {
                        if (channel == 0) previousLeft = value;
                        else
                        {
                            stereoProduct += previousLeft * value;
                            stereoLeftEnergy += previousLeft * previousLeft;
                            stereoRightEnergy += value * value;
                        }
                    }
                    totalSamples++;
                }
            }

            if (totalSamples == 0)
                return Unavailable(filePath, file, "O decoder não retornou amostras.");

            var rms = Math.Sqrt(sumSquares / totalSamples);
            var peakDb = ToDb(max);
            var estimatedLufs = 20 * Math.Log10(Math.Max(rms, 1e-9)) - 0.691;
            var dynamicRange = Math.Max(0, peakDb - ToDb(rms));
            var dc = perChannelSum.Average(value => value / Math.Max(1, totalSamples / channels));
            var silenceRatio = silentSamples / (double)totalSamples;
            var clippedRatio = clippedSamples / (double)totalSamples;
            var correlationDenominator = Math.Sqrt(stereoLeftEnergy * stereoRightEnergy);
            var correlation = channels == 2 && correlationDenominator > 1e-12
                ? Math.Clamp(stereoProduct / correlationDenominator, -1, 1) : 0;

            if (clippedRatio >= 0.0001)
                issues.Add(new(AudioQualityIssueKind.Clipping, clippedRatio >= .01 ? "Alto" : "Médio",
                    $"Clipping detectado em {clippedRatio:P2} das amostras.", clippedRatio));
            if (silenceRatio >= .20)
                issues.Add(new(AudioQualityIssueKind.ExcessiveSilence, silenceRatio >= .50 ? "Alto" : "Médio",
                    $"Silêncio ocupa {silenceRatio:P1} do áudio.", silenceRatio));
            if (Math.Abs(dc) >= .01)
                issues.Add(new(AudioQualityIssueKind.DcOffset, Math.Abs(dc) >= .05 ? "Alto" : "Médio",
                    $"DC offset médio de {dc:0.000}.", dc));
            if (dynamicRange <= 3 && rms > .05)
                issues.Add(new(AudioQualityIssueKind.LowDynamics, "Médio",
                    $"Dinâmica muito comprimida (faixa aproximada de {dynamicRange:0.0} dB).", dynamicRange));
            if (channels > 1)
            {
                var channelRms = perChannelEnergy.Select(value => Math.Sqrt(value / Math.Max(1, totalSamples / channels))).ToArray();
                if (channelRms.Max() > .01 && channelRms.Min() / channelRms.Max() < .05)
                    issues.Add(new(AudioQualityIssueKind.ChannelImbalance, "Alto", "Um canal parece estar quase mudo.", channelRms.Min() / channelRms.Max()));
                if (correlation < -.92)
                    issues.Add(new(AudioQualityIssueKind.PhaseRisk, "Médio", "Canais apresentam correlação fortemente invertida.", correlation));
            }
            if (IsLosslessContainer(filePath) && spectrum.TryDetectSuspiciousCutoff(out var cutoffHz, out var cutoffConfidence))
                issues.Add(new(AudioQualityIssueKind.SuspiciousLossySource, "Médio",
                    $"Possível fonte lossy dentro de arquivo lossless: corte espectral próximo de {cutoffHz / 1000:0.0} kHz ({cutoffConfidence:P0} de confiança). Isso é indício, não prova.",
                    cutoffHz));

            var state = issues.Any(issue => issue.Severity == "Alto")
                ? AudioQualityState.ConfirmedProblem
                : issues.Count > 0 ? AudioQualityState.Attention : AudioQualityState.Healthy;
            var summary = issues.Count == 0 ? "Nenhum problema técnico evidente no scan." : string.Join(" · ", issues.Select(issue => issue.Message));
            return new AudioQualityReport(filePath, state, Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant(),
                sampleRate, channels, reader.TotalTime, file.Length, max, peakDb, rms, estimatedLufs,
                dynamicRange, dc, silenceRatio, clippedRatio, correlation, issues, true, summary);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return Unavailable(filePath, file, $"Falha na decodificação: {ex.Message}"); }
    }

    private static AudioQualityReport Unavailable(string path, FileInfo file, string message) =>
        new(path, AudioQualityState.UnableToEvaluate, Path.GetExtension(path).TrimStart('.').ToUpperInvariant(),
            0, 0, TimeSpan.Zero, file.Exists ? file.Length : 0, 0, double.NegativeInfinity, 0,
            double.NegativeInfinity, 0, 0, 0, 0, 0,
            [new(AudioQualityIssueKind.DecodeError, "Alto", message, 0)], false, message);

    private static double ToDb(double value) => value <= 1e-9 ? -120 : 20 * Math.Log10(value);

    private static bool IsLosslessContainer(string path) => Path.GetExtension(path).ToLowerInvariant() is ".wav" or ".wave" or ".flac" or ".aif" or ".aiff";

    private sealed class SpectralCutoffAnalyzer
    {
        private const int FftSize = 4096;
        private const int FftExponent = 12;
        private const int MaximumFrames = 256;
        private readonly int _sampleRate;
        private readonly int _stride;
        private readonly float[] _frame = new float[FftSize];
        private readonly double[] _power = new double[FftSize / 2];
        private long _sampleIndex;
        private int _frames;

        public SpectralCutoffAnalyzer(int sampleRate, TimeSpan duration)
        {
            _sampleRate = sampleRate;
            var estimatedFrames = Math.Max(1, (long)(duration.TotalSeconds * sampleRate / FftSize));
            _stride = (int)Math.Max(1, estimatedFrames / MaximumFrames);
        }

        public void Add(float sample)
        {
            var block = _sampleIndex / FftSize;
            var offset = (int)(_sampleIndex % FftSize);
            _sampleIndex++;
            if (block % _stride != 0 || _frames >= MaximumFrames) return;
            _frame[offset] = sample;
            if (offset == FftSize - 1) AnalyzeFrame();
        }

        public bool TryDetectSuspiciousCutoff(out double cutoffHz, out double confidence)
        {
            cutoffHz = 0;
            confidence = 0;
            if (_sampleRate < 40_000 || _frames < 8) return false;
            var nyquist = _sampleRate / 2d;
            var total = BandPower(1_000, Math.Min(21_000, nyquist - 100));
            if (total <= 1e-12) return false;

            foreach (var candidate in new[] { 14_000d, 16_000d, 18_000d, 20_000d })
            {
                if (candidate + 1_250 >= nyquist) continue;
                var below = BandPower(candidate - 1_250, candidate - 250);
                var above = BandPower(candidate + 500, Math.Min(candidate + 3_500, nyquist - 100));
                var belowShare = below / total;
                var ratio = above / Math.Max(below, 1e-18);
                if (belowShare < .005 || ratio > .0035) continue;
                var candidateConfidence = Math.Clamp(.58 + Math.Log10(1 / Math.Max(ratio, 1e-9)) * .09 + Math.Min(.12, belowShare), .60, .94);
                if (candidateConfidence <= confidence) continue;
                cutoffHz = candidate;
                confidence = candidateConfidence;
            }
            return cutoffHz > 0;
        }

        private void AnalyzeFrame()
        {
            var fft = new Complex[FftSize];
            for (var index = 0; index < FftSize; index++)
            {
                var window = .5 * (1 - Math.Cos(2 * Math.PI * index / (FftSize - 1)));
                fft[index].X = (float)(_frame[index] * window);
            }
            FastFourierTransform.FFT(true, FftExponent, fft);
            for (var bin = 1; bin < _power.Length; bin++)
                _power[bin] += fft[bin].X * fft[bin].X + fft[bin].Y * fft[bin].Y;
            Array.Clear(_frame);
            _frames++;
        }

        private double BandPower(double fromHz, double toHz)
        {
            var from = Math.Clamp((int)Math.Ceiling(fromHz * FftSize / _sampleRate), 1, _power.Length - 1);
            var to = Math.Clamp((int)Math.Floor(toHz * FftSize / _sampleRate), from, _power.Length - 1);
            var sum = 0d;
            for (var bin = from; bin <= to; bin++) sum += _power[bin];
            return sum;
        }
    }
}
