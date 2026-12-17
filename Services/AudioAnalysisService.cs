using CueForge.Models;
using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace CueForge.Services;

public sealed class AudioAnalysisService
{
    private const int SampleRate = 11025;
    private const int MaximumMinutes = 15;
    private readonly StructEngineService _structEngine = new();
    private readonly GridJuryPolicy _juryPolicy = new();
    // Micro-opt DSP: Hann 8192 pré-computada + LUT bin→pitch-class (evita 393k Cos + 72k Log2 por faixa).
    private static readonly float[] Hann8192 = CreateHann(8192);
    private static readonly sbyte[] BinToPitch8192 = CreateBinToPitch(8192, SampleRate);
    private static float[] CreateHann(int size)
    {
        var w = new float[size];
        for (var i = 0; i < size; i++) w[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (size - 1)));
        return w;
    }
    private static sbyte[] CreateBinToPitch(int fftSize, int sampleRate)
    {
        var lut = new sbyte[fftSize / 2];
        for (var bin = 0; bin < lut.Length; bin++)
        {
            var frequency = bin * sampleRate / (double)fftSize;
            if (frequency < 65 || frequency > 2100) { lut[bin] = -1; continue; }
            var midi = (int)Math.Round(69 + 12 * Math.Log2(frequency / 440));
            lut[bin] = (sbyte)(((midi % 12) + 12) % 12);
        }
        return lut;
    }

    public AudioAnalysisService(string? applicationFolder = null) { }

    public async Task<AudioAnalysisResult> AnalyzeAsync(string filePath, CancellationToken cancellationToken)
    {
        var local = await Task.Run(() => AnalyzeLocally(filePath, cancellationToken), cancellationToken);
        var judged = JudgeGrid(null, local);
        var structure = _structEngine.Analyze(local.DurationSeconds, local.EnergyEnvelope, local.OnsetEnvelope, local.FirstAudibleSeconds);
        var verdict = _juryPolicy.Arbitrate(judged.Bpm, local.Bpm, judged.Beats, judged.Downbeats, judged.Confidence, structure);
        var bpm = judged.Bpm;
        var beats = judged.Beats.ToList();
        var downbeats = judged.Downbeats.ToList();
        var requiresReview = verdict.Decision == GridDecision.Review || judged.Beats.Count < 8;
        var cues = DetectSmartCues(local.DurationSeconds, local.FirstAudibleSeconds, local.EnergyEnvelope, downbeats, beats, judged.Confidence, requiresReview);
        var source = requiresReview ? judged.Source + " · REVISÃO OBRIGATÓRIA" : judged.Source;
        var gridConfidence = judged.Confidence;
        gridConfidence = verdict.Confidence;
        source = $"{judged.Source} · {structure.Summary} · {verdict.Reason}" +
            (requiresReview ? " · REVISÃO OBRIGATÓRIA" : verdict.Decision == GridDecision.ConfirmStart ? " · CONFIRMAR INÍCIO" : "");

        return new AudioAnalysisResult(
            Math.Round(bpm, 1), local.Key, Math.Round(local.Energy, 3), local.KeyConfidence,
            source, gridConfidence, beats, downbeats, cues,
            downbeats.FirstOrDefault(beats.FirstOrDefault()), requiresReview, verdict.Decision,
            structure.StructureConfidence, structure.Summary);
    }

    private static LocalAnalysis AnalyzeLocally(string filePath, CancellationToken cancellationToken)
    {
        using var reader = new AudioFileReader(filePath);
        var durationSeconds = reader.TotalTime.TotalSeconds;
        ISampleProvider source = reader;
        if (source.WaveFormat.Channels == 2)
            source = new StereoToMonoSampleProvider(source) { LeftVolume = 0.5f, RightVolume = 0.5f };
        else if (source.WaveFormat.Channels != 1)
            throw new NotSupportedException("A análise local aceita áudio mono ou estéreo.");

        if (source.WaveFormat.SampleRate != SampleRate)
            source = new WdlResamplingSampleProvider(source, SampleRate);

        var maximum = SampleRate * 60 * MaximumMinutes;
        var capacity = (int)Math.Min(maximum, Math.Max(SampleRate * 5, Math.Ceiling(durationSeconds * SampleRate)));
        var data = new float[capacity];
        var sampleCount = 0;
        while (sampleCount < data.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = source.Read(data, sampleCount, Math.Min(8192, data.Length - sampleCount));
            if (read == 0) break;
            sampleCount += read;
        }
        if (sampleCount < SampleRate * 5) throw new InvalidOperationException("Áudio curto demais para análise confiável.");

        if (sampleCount != data.Length) Array.Resize(ref data, sampleCount);
        durationSeconds = Math.Min(durationSeconds, sampleCount / (double)SampleRate);
        // Micro-opt: RMS single-pass sem LINQ (evita closure+enumerador+double cast por sample; 9.9M floats).
        var sumSquares = 0d;
        for (var i = 0; i < sampleCount; i++) sumSquares += (double)data[i] * data[i];
        var rms = Math.Sqrt(sumSquares / Math.Max(1, sampleCount));
        var onset = BuildOnsetEnvelope(data);
        var bpm = EstimateBpm(onset);
        var (key, keyConfidence) = EstimateKey(data, cancellationToken);
        // Micro-opt: média manual sem LINQ Average (enumerador + closure por análise).
        var onsetSum = 0d;
        foreach (var v in onset) onsetSum += v;
        var onsetMean = onset.Length == 0 ? 0 : onsetSum / onset.Length;
        var energy = Math.Clamp(rms * 3.2 + onsetMean * 5.0, 0, 1);
        return new LocalAnalysis(bpm, key, energy, keyConfidence, durationSeconds, BuildEnergyEnvelope(data), onset, FindFirstAudible(data));
    }

    private static double FindFirstAudible(float[] samples)
    {
        const int window = 256;
        var levels = new double[(samples.Length + window - 1) / window];
        for (var frame = 0; frame < levels.Length; frame++)
        {
            var start = frame * window;
            var end = Math.Min(samples.Length, start + window);
            var sum = 0d;
            for (var index = start; index < end; index++) sum += samples[index] * samples[index];
            levels[frame] = Math.Sqrt(sum / Math.Max(1, end - start));
        }
        if (levels.Length == 0) return 0;
        // Micro-opt: sort sobre cópia (preserva ordem temporal de levels) sem LINQ OrderBy.
        var sortedLevels = (double[])levels.Clone();
        Array.Sort(sortedLevels);
        var noise = sortedLevels[(int)((sortedLevels.Length - 1) * .10)];
        var strong = sortedLevels[(int)((sortedLevels.Length - 1) * .95)];
        var threshold = Math.Max(.0012, Math.Max(noise * 3.5, strong * .018));
        for (var frame = 0; frame + 2 < levels.Length; frame++)
        {
            if (levels[frame] < threshold || levels[frame + 1] < threshold || levels[frame + 2] < threshold) continue;
            var seconds = frame * window / (double)SampleRate;
            return seconds <= .45 ? 0 : Math.Round(seconds, 3);
        }
        return 0;
    }

    private static BeatGridResult JudgeGrid(BeatGridResult? original, LocalAnalysis local)
    {
        if (original is null || original.Beats.Count < 8 || original.Bpm <= 0)
        {
            var fallback = BuildFallbackBeats(local.Bpm, local.DurationSeconds, local.EnergyEnvelope);
            var fallbackDownbeats = SelectBestDownbeats(fallback, local.EnergyEnvelope);
            var score = ScoreGrid(local.Bpm, fallback, fallbackDownbeats, local);
            return new BeatGridResult(Math.Round(local.Bpm, 2), fallback, fallbackDownbeats,
                "Grid Jury · análise local", Math.Round(Math.Clamp(score, 35, 78), 1));
        }

        var candidates = new List<GridCandidate>();
        AddCandidate("original", original.Bpm, original.Beats, original.Downbeats);
        for (var phase = 0; phase < 2; phase++)
        {
            var halfBeats = original.Beats.Where((_, index) => index % 2 == phase).ToList();
            if (original.Bpm / 2 >= 55 && halfBeats.Count >= 8)
                AddCandidate("meio tempo", original.Bpm / 2, halfBeats, SelectBestDownbeats(halfBeats, local.EnergyEnvelope));
        }
        if (original.Bpm * 2 <= 200)
        {
            var doubleBeats = new List<double>(original.Beats.Count * 2);
            for (var index = 0; index < original.Beats.Count; index++)
            {
                doubleBeats.Add(original.Beats[index]);
                if (index + 1 < original.Beats.Count) doubleBeats.Add((original.Beats[index] + original.Beats[index + 1]) / 2);
            }
            AddCandidate("tempo duplo", original.Bpm * 2, doubleBeats, SelectBestDownbeats(doubleBeats, local.EnergyEnvelope));
        }

        var best = candidates.OrderByDescending(candidate => candidate.Score).First();
        var baseline = candidates.First(candidate => candidate.Name == "original");
        // Evita trocar uma grade forte por uma alternativa apenas marginalmente melhor.
        if (best.Name != "original" && best.Score < baseline.Score + 5.5) best = baseline;
        var confidence = Math.Clamp(best.Score, 45, 99);
        var decision = best.Name == "original" ? "validada" : $"corrigida: {best.Name}";
        return new BeatGridResult(Math.Round(best.Bpm, 2), best.Beats, best.Downbeats,
            $"{original.Source} + Grid Jury · {decision}", Math.Round(confidence, 1));

        void AddCandidate(string name, double candidateBpm, IReadOnlyList<double> candidateBeats, IReadOnlyList<double> candidateDownbeats)
        {
            var downbeats = candidateDownbeats.Count > 0 ? candidateDownbeats.ToList() : SelectBestDownbeats(candidateBeats, local.EnergyEnvelope);
            candidates.Add(new GridCandidate(name, candidateBpm, candidateBeats.ToList(), downbeats,
                ScoreGrid(candidateBpm, candidateBeats, downbeats, local)));
            // Também testa as quatro fases possíveis do compasso.
            for (var phase = 0; phase < 4; phase++)
            {
                var phased = candidateBeats.Where((_, index) => index % 4 == phase).ToList();
                candidates.Add(new GridCandidate(name, candidateBpm, candidateBeats.ToList(), phased,
                    ScoreGrid(candidateBpm, candidateBeats, phased, local)));
            }
        }
    }

    private static double ScoreGrid(double bpm, IReadOnlyList<double> beats, IReadOnlyList<double> downbeats, LocalAnalysis local)
    {
        if (beats.Count < 4 || bpm <= 0) return 0;
        // Micro-opt: single-pass sem Zip+Skip+Where+ToArray (evita 2 enumeradores + closure por ScoreGrid).
        var intervalSum = 0d; var intervalCount = 0;
        // Primeira passada: coleta intervalos válidos p/ média (usa buffer stack para <512 beats típico).
        Span<double> intervalBuf = stackalloc double[0];
        double[]? intervalRented = null;
        var cap = Math.Min(4096, beats.Count);
        intervalRented = System.Buffers.ArrayPool<double>.Shared.Rent(Math.Max(16, cap));
        intervalBuf = intervalRented;
        for (var i = 1; i < beats.Count && intervalCount < intervalBuf.Length; i++)
        {
            var d = beats[i] - beats[i - 1];
            if (d > .12 && d < 1.5) { intervalBuf[intervalCount++] = d; intervalSum += d; }
        }
        if (intervalCount == 0) { if (intervalRented is not null) System.Buffers.ArrayPool<double>.Shared.Return(intervalRented); return 0; }
        var mean = intervalSum / intervalCount;
        var varSum = 0d;
        for (var i = 0; i < intervalCount; i++) { var d = intervalBuf[i] - mean; varSum += d * d; }
        if (intervalRented is not null) System.Buffers.ArrayPool<double>.Shared.Return(intervalRented);
        var variation = Math.Sqrt(varSum / intervalCount) / Math.Max(.001, mean);
        var continuity = Math.Clamp(1 - variation * 5, 0, 1);

        var onset = local.OnsetEnvelope;
        // Micro-opt: percentile via cópia+Array.Sort sem LINQ (ScoreGrid é chamado dezenas de vezes por análise).
        double onsetReference = 1;
        if (onset.Length > 0)
        {
            var copy = (double[])onset.Clone();
            Array.Sort(copy);
            onsetReference = Math.Max(1e-9, copy[(int)((copy.Length - 1) * .92)]);
        }
        var envelopeRate = SampleRate / 256d;
        // Micro-opt: média direta sem List<double> aligned.
        var alignSum = 0d; var alignCount = 0;
        foreach (var beat in beats)
        {
            var center = (int)Math.Round(beat * envelopeRate);
            if (center < 0 || center >= onset.Length) continue;
            var peak = 0d;
            for (var index = Math.Max(0, center - 3); index <= Math.Min(onset.Length - 1, center + 3); index++) peak = Math.Max(peak, onset[index]);
            alignSum += Math.Clamp(peak / onsetReference, 0, 1);
            alignCount++;
        }
        var onsetAlignment = alignCount == 0 ? 0 : alignSum / alignCount;

        var tempoAgreement = local.Bpm <= 0 ? .5 : Math.Exp(-Math.Abs(Math.Log2(bpm / local.Bpm)) * 4.5);
        double barAlignment = 0;
        if (downbeats.Count > 0)
        {
            var barSum = 0d;
            foreach (var time in downbeats) barSum += StructuralBoundaryScore(local.EnergyEnvelope, time);
            barAlignment = barSum / downbeats.Count;
        }
        return continuity * 25 + onsetAlignment * 48 + tempoAgreement * 17 + barAlignment * 10;
    }

    private static List<double> SelectBestDownbeats(IReadOnlyList<double> beats, IReadOnlyList<double> energy)
    {
        if (beats.Count == 0) return [];
        // Micro-opt: 4 fases em loop manual sem Range+Where+OrderBy (evita 4 listas + ordenação).
        List<double>? best = null; var bestScore = double.MinValue;
        for (var phase = 0; phase < 4; phase++)
        {
            var sum = 0d; var count = 0;
            for (var i = phase; i < beats.Count; i += 4) { sum += StructuralBoundaryScore(energy, beats[i]); count++; }
            var score = count == 0 ? 0 : sum / count;
            if (score > bestScore)
            {
                bestScore = score;
                best = new List<double>((beats.Count + 3) / 4);
                for (var i = phase; i < beats.Count; i += 4) best.Add(beats[i]);
            }
        }
        return best ?? [];
    }

    private static double StructuralBoundaryScore(IReadOnlyList<double> energy, double time)
    {
        if (energy.Count == 0) return 0;
        var index = Math.Clamp((int)Math.Round(time), 0, energy.Count - 1);
        var before = Average(energy, Math.Max(0, index - 4), index);
        var after = Average(energy, index, Math.Min(energy.Count, index + 5));
        return Math.Clamp(Math.Abs(after - before) * 1.7 + Math.Max(after - before, 0) * .8, 0, 1);
    }

    private static double[] BuildEnergyEnvelope(float[] samples)
    {
        const int windowSeconds = 1;
        var window = SampleRate * windowSeconds;
        var result = new double[(samples.Length + window - 1) / window];
        for (var frame = 0; frame < result.Length; frame++)
        {
            var start = frame * window;
            var end = Math.Min(samples.Length, start + window);
            var sum = 0d;
            for (var i = start; i < end; i++) sum += samples[i] * samples[i];
            result[frame] = Math.Sqrt(sum / Math.Max(1, end - start));
        }

        var ordered = (double[])result.Clone();
        Array.Sort(ordered);
        var reference = ordered.Length == 0 ? 1 : ordered[Math.Clamp((int)(ordered.Length * 0.95), 0, ordered.Length - 1)];
        if (reference <= 0) reference = 1;
        for (var i = 0; i < result.Length; i++) result[i] = Math.Clamp(result[i] / reference, 0, 1.5);
        return Smooth(result, 2);
    }

    private static List<double> BuildFallbackBeats(double bpm, double duration, IReadOnlyList<double> energy)
    {
        if (bpm <= 0) return [];
        // Micro-opt: Max manual sem LINQ + capacity (evita enumerador).
        var max = 0d;
        foreach (var v in energy) if (v > max) max = v;
        var threshold = energy.Count == 0 ? 0 : Math.Max(0.04, max * 0.08);
        var start = 0d;
        for (var i = 0; i < energy.Count; i++)
        {
            if (energy[i] >= threshold) { start = i; break; }
        }
        var step = 60 / bpm;
        // Micro-opt: capacity evita realocações (duration/step beats esperados).
        var beats = new List<double>(Math.Clamp((int)((duration - start) / step) + 1, 0, 4096));
        for (var time = start; time <= duration; time += step) beats.Add(Math.Round(time, 4));
        return beats;
    }

    private static List<CuePoint> DetectSmartCues(
        double duration, double firstAudible, IReadOnlyList<double> energy, IReadOnlyList<double> downbeats, IReadOnlyList<double> beats,
        double gridConfidence, bool requiresReview)
    {
        if (duration <= 0) return [];
        var values = energy.Count == 0 ? new[] { 0d } : energy.ToArray();
        var maximum = Math.Max(0.001, values.Max());
        var audibleThreshold = Math.Max(0.045, maximum * 0.09);
        var startIndex = Array.FindIndex(values, value => value >= audibleThreshold);
        if (startIndex < 0) startIndex = 0;
        var endIndex = Array.FindLastIndex(values, value => value >= audibleThreshold);
        var end = endIndex < 0 ? duration : Math.Min(duration, endIndex + 1d);

        var intro = FindTransition(values, duration, 0.04, 0.25, positive: true);
        var drop1 = FindTransition(values, duration, 0.18, 0.58, positive: true);
        var drop2 = FindTransition(values, duration, 0.48, 0.82, positive: true);
        var outro = FindTransition(values, duration, 0.73, 0.94, positive: false);
        var impact = (position: Math.Max(drop1.position, intro.position + 4), strength: drop1.strength);
        var grid = downbeats.Count > 0 ? downbeats : beats;
        var mixEntry = AlignForward(Math.Max(firstAudible, Math.Min(intro.position, impact.position - 8)), grid);
        var build = PreviousPhrase(impact.position, downbeats, beats, 4, Math.Max(firstAudible, mixEntry));
        var lastImpact = impact.position;
        var hasSecondImpact = duration >= 75 && drop2.position >= impact.position + 12 && drop2.strength >= Math.Max(.025, impact.strength * .42);
        if (hasSecondImpact) lastImpact = drop2.position;
        var exit = Align(Math.Max(lastImpact + 8, Math.Min(end, outro.position)), grid);

        var gridFactor = Math.Clamp(gridConfidence / 100, .45, .99);
        var candidates = new List<CuePoint>();
        Add(CreateCue("A · Início real", "Início", firstAudible, "#55D6BE", firstAudible <= .45 ? 96 : 88, [], []), 0, mandatory: true);

        var entryConfidence = CueConfidence(StructuralBoundaryScore(values, mixEntry), gridFactor, 70);
        if (mixEntry >= firstAudible + 1.5 && mixEntry <= impact.position - 4)
            Add(CreateCue("B · Entrada de mix", "Entrada", mixEntry, "#50A7FF", entryConfidence, downbeats, beats), 1, mandatory: false);

        Add(CreateCue("C · Preparação", "Build", build, "#F5C451", CueConfidence(FindStrength(values, build), gridFactor, 70), downbeats, beats), 2, mandatory: true);
        Add(CreateCue("D · Impacto", "Drop", impact.position, "#FF6B6B", CueConfidence(impact.strength, gridFactor, 76), downbeats, beats), 3, mandatory: true);
        if (hasSecondImpact)
            Add(CreateCue("E · Segundo impacto", "Drop", drop2.position, "#FF8A4C", CueConfidence(drop2.strength, gridFactor, 72), downbeats, beats), 4, mandatory: false);
        Add(CreateCue("F · Saída", "Saída", exit, "#B78CFF", CueConfidence(StructuralBoundaryScore(values, exit), gridFactor, 68), downbeats, beats), 5, mandatory: true);

        foreach (var cue in candidates)
        {
            cue.PositionSeconds = Math.Clamp(cue.PositionSeconds, 0, duration);
            if (requiresReview || cue.Confidence < 62) cue.Name += " · Revisar";
        }
        return candidates;

        void Add(CuePoint cue, int slot, bool mandatory)
        {
            cue.HotCueSlot = slot;
            if (mandatory || cue.Confidence >= 64) candidates.Add(cue);
        }
    }

    private static double AlignForward(double position, IReadOnlyList<double> grid)
    {
        if (grid.Count == 0) return Math.Round(Math.Max(0, position), 3);
        foreach (var point in grid) if (point >= position - .08) return Math.Round(point, 3);
        return Math.Round(grid[^1], 3);
    }

    private static double CueConfidence(double structuralScore, double gridFactor, double baseline) =>
        Math.Round(Math.Clamp(baseline * .55 + structuralScore * 32 + gridFactor * 28, 45, 97), 1);

    private static CuePoint CreateCue(string name, string type, double position, string color, double confidence,
        IReadOnlyList<double> preferredGrid, IReadOnlyList<double> fallbackGrid) => new()
    {
        Name = name,
        Type = type,
        PositionSeconds = Align(position, preferredGrid.Count > 0 ? preferredGrid : fallbackGrid),
        ColorHex = color,
        Confidence = confidence
    };

    private static (double position, double strength) FindTransition(double[] values, double duration, double from, double to, bool positive)
    {
        var first = Math.Clamp((int)(duration * from), 4, Math.Max(4, values.Length - 1));
        var last = Math.Clamp((int)(duration * to), first, Math.Max(first, values.Length - 1));
        var bestPosition = first;
        var bestScore = double.MinValue;
        for (var index = first; index <= last && index < values.Length; index++)
        {
            var before = Average(values, Math.Max(0, index - 4), index);
            var after = Average(values, index, Math.Min(values.Length, index + 5));
            var delta = positive ? after - before : before - after;
            if (delta > bestScore) { bestScore = delta; bestPosition = index; }
        }
        return (bestPosition, Math.Max(0, bestScore));
    }

    private static (double position, double strength) FindQuietPoint(double[] values, double duration, double from, double to)
    {
        var first = Math.Clamp((int)(duration * from), 0, Math.Max(0, values.Length - 1));
        var last = Math.Clamp((int)(duration * to), first, Math.Max(first, values.Length - 1));
        var position = first;
        var quietest = double.MaxValue;
        for (var index = first; index <= last && index < values.Length; index++)
        {
            var average = Average(values, Math.Max(0, index - 3), Math.Min(values.Length, index + 4));
            if (average < quietest) { quietest = average; position = index; }
        }
        return (position, Math.Clamp(1 - quietest, 0, 1));
    }

    private static double PreviousPhrase(double target, IReadOnlyList<double> downbeats, IReadOnlyList<double> beats, int bars, double minimum)
    {
        var grid = downbeats.Count > 0 ? downbeats : beats;
        if (grid.Count == 0) return Math.Max(minimum, target - 16);
        var index = 0;
        for (var i = 0; i < grid.Count; i++) if (grid[i] <= target) index = i;
        var stepBack = downbeats.Count > 0 ? bars : bars * 4;
        return Math.Max(minimum, grid[Math.Max(0, index - stepBack)]);
    }

    private static double Align(double position, IReadOnlyList<double> grid)
    {
        if (grid.Count == 0) return Math.Round(Math.Max(0, position), 3);
        var best = grid[0];
        var distance = Math.Abs(best - position);
        foreach (var point in grid)
        {
            var candidate = Math.Abs(point - position);
            if (candidate >= distance) continue;
            best = point;
            distance = candidate;
        }
        return Math.Round(best, 3);
    }

    private static double StrengthConfidence(double strength) => Math.Round(Math.Clamp(58 + strength * 55, 55, 96), 1);
    private static double FindStrength(double[] values, double position)
    {
        var index = Math.Clamp((int)position, 0, Math.Max(0, values.Length - 1));
        return Math.Max(0, Average(values, index, Math.Min(values.Length, index + 5)) - Average(values, Math.Max(0, index - 4), index));
    }
    private static double Average(IReadOnlyList<double> values, int start, int end)
    {
        if (end <= start) return start < values.Count ? values[start] : 0;
        var sum = 0d;
        for (var i = start; i < end; i++) sum += values[i];
        return sum / (end - start);
    }
    private static double[] Smooth(double[] values, int radius)
    {
        var result = new double[values.Length];
        for (var i = 0; i < values.Length; i++)
            result[i] = Average(values, Math.Max(0, i - radius), Math.Min(values.Length, i + radius + 1));
        return result;
    }

    private static double[] BuildOnsetEnvelope(float[] samples)
    {
        const int frame = 1024;
        const int hop = 256;
        // Micro-opt: capacity evita realocações + média/array manuais sem LINQ.
        var capacity = Math.Max(0, (samples.Length - frame + hop - 1) / hop);
        var values = new List<double>(capacity);
        var previous = 0d;
        for (var start = 0; start + frame < samples.Length; start += hop)
        {
            var energy = 0d;
            for (var i = 0; i < frame; i++) energy += samples[start + i] * samples[start + i];
            energy = Math.Sqrt(energy / frame);
            values.Add(Math.Max(0, energy - previous));
            previous = energy;
        }
        if (values.Count == 0) return [];
        var sum = 0d;
        foreach (var v in values) sum += v;
        var mean = sum / values.Count;
        var threshold = mean * 0.5;
        var result = new double[values.Count];
        for (var i = 0; i < values.Count; i++) result[i] = Math.Max(0, values[i] - threshold);
        return result;
    }

    private static double EstimateBpm(double[] onset)
    {
        if (onset.Length < 50) return 0;
        var envelopeRate = SampleRate / 256d;
        // Micro-opt coarse-to-fine: passo 1.0 (~110 iters) + refino ±2.0 passo 0.25 nos top-5 (~85 iters).
        // Antes: 440 iters × N (~16.7M FMA). Depois: ~195 iters (~2.3x menos CPU).
        // Margem conservadora: picos têm largura ≥1.9 BPM em toda a faixa (1 sample de lag),
        // então o passo 1.0 amostra cada pico ≥2x e 5 sementes ±2.0 cobrem picos vizinhos competitivos.
        var coarseScores = new (double bpm, double score)[128];
        var ci = 0;
        var bestCoarse = 0d; var bestCoarseScore = double.MinValue;
        for (var bpm = 70d; bpm <= 180 && ci < coarseScores.Length; bpm += 1.0)
        {
            var s = BpmScore(onset, envelopeRate, bpm);
            coarseScores[ci++] = (bpm, s);
            if (s > bestCoarseScore) { bestCoarseScore = s; bestCoarse = bpm; }
        }
        // Top-5 coarse como sementes do refino (evita perder pico entre bins de 1 BPM).
        var seeds = new double[5] { bestCoarse, bestCoarse, bestCoarse, bestCoarse, bestCoarse };
        var s0 = double.MinValue; var s1 = double.MinValue; var s2 = double.MinValue;
        var s3 = double.MinValue; var s4 = double.MinValue;
        for (var k = 0; k < ci; k++)
        {
            var (bpm, score) = coarseScores[k];
            if (score > s0) { s4 = s3; seeds[4] = seeds[3]; s3 = s2; seeds[3] = seeds[2]; s2 = s1; seeds[2] = seeds[1]; s1 = s0; seeds[1] = seeds[0]; s0 = score; seeds[0] = bpm; }
            else if (score > s1) { s4 = s3; seeds[4] = seeds[3]; s3 = s2; seeds[3] = seeds[2]; s2 = s1; seeds[2] = seeds[1]; s1 = score; seeds[1] = bpm; }
            else if (score > s2) { s4 = s3; seeds[4] = seeds[3]; s3 = s2; seeds[3] = seeds[2]; s2 = score; seeds[2] = bpm; }
            else if (score > s3) { s4 = s3; seeds[4] = seeds[3]; s3 = score; seeds[3] = bpm; }
            else if (score > s4) { s4 = score; seeds[4] = bpm; }
        }
        var bestBpm = seeds[0];
        var bestScore = double.MinValue;
        foreach (var seed in seeds)
        {
            for (var bpm = Math.Max(70, seed - 2.0); bpm <= Math.Min(180, seed + 2.0); bpm += 0.25)
            {
                var s = BpmScore(onset, envelopeRate, bpm);
                if (s > bestScore) { bestScore = s; bestBpm = bpm; }
            }
        }
        return bestBpm;
    }

    private static double BpmScore(double[] onset, double envelopeRate, double bpm)
    {
        var exactLag = 60 * envelopeRate / bpm;
        var lag = (int)Math.Floor(exactLag);
        var fraction = exactLag - lag;
        if (lag < 1 || lag + 1 >= onset.Length) return double.MinValue;
        var inv = 1 - fraction;
        var score = 0d;
        for (var i = lag + 1; i < onset.Length; i++)
        {
            var delayed = onset[i - lag] * inv + onset[i - lag - 1] * fraction;
            score += onset[i] * delayed;
        }
        return score;
    }

    private static (string key, double confidence) EstimateKey(float[] samples, CancellationToken token)
    {
        const int fftSize = 8192;
        const int frames = 48;
        var chroma = new double[12];
        var available = Math.Max(1, samples.Length - fftSize);
        // Micro-opt: ArrayPool evita 48× new Complex[8192] (~6MB churn); Hann+LUT estáticos evitam Cos/Log2.
        var pool = System.Buffers.ArrayPool<Complex>.Shared;
        var fft = pool.Rent(fftSize);
        try
        {
            for (var frameIndex = 0; frameIndex < frames; frameIndex++)
            {
                token.ThrowIfCancellationRequested();
                var start = (int)((long)available * frameIndex / Math.Max(1, frames - 1));
                for (var i = 0; i < fftSize; i++)
                {
                    fft[i].X = samples[start + i] * Hann8192[i];
                    fft[i].Y = 0;
                }
                FastFourierTransform.FFT(true, 13, fft);
                for (var bin = 1; bin < fftSize / 2; bin++)
                {
                    var pitchClass = BinToPitch8192[bin];
                    if (pitchClass < 0) continue;
                    chroma[pitchClass] += Math.Sqrt(fft[bin].X * fft[bin].X + fft[bin].Y * fft[bin].Y);
                }
            }
        }
        finally { pool.Return(fft); }

        var major = new[] { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 };
        var minor = new[] { 6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17 };
        var names = new[] { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        var camelotMajor = new[] { "8B", "3B", "10B", "5B", "12B", "7B", "2B", "9B", "4B", "11B", "6B", "1B" };
        var camelotMinor = new[] { "5A", "12A", "7A", "2A", "9A", "4A", "11A", "6A", "1A", "8A", "3A", "10A" };
        // Micro-opt: sem List+OrderBy (24 scores) — tracking top-2 direto.
        var bestScore = double.MinValue; var secondScore = double.MinValue;
        var bestTonic = 0; var bestIsMinor = false;
        for (var tonic = 0; tonic < 12; tonic++)
        {
            var sMaj = Correlation(chroma, major, tonic);
            if (sMaj > bestScore) { secondScore = bestScore; bestScore = sMaj; bestTonic = tonic; bestIsMinor = false; }
            else if (sMaj > secondScore) secondScore = sMaj;
            var sMin = Correlation(chroma, minor, tonic);
            if (sMin > bestScore) { secondScore = bestScore; bestScore = sMin; bestTonic = tonic; bestIsMinor = true; }
            else if (sMin > secondScore) secondScore = sMin;
        }
        var confidence = Math.Clamp((bestScore - secondScore + 0.08) * 350, 0, 100);
        var musical = names[bestTonic] + (bestIsMinor ? "m" : "");
        var camelot = bestIsMinor ? camelotMinor[bestTonic] : camelotMajor[bestTonic];
        return ($"{camelot} · {musical}", confidence);
    }

    private static double Correlation(double[] chroma, double[] profile, int tonic)
    {
        // Micro-opt: médias manuais sem LINQ Average (2×12 enumerações evitadas ×24 chamadas).
        var xs = 0d; for (var i = 0; i < 12; i++) xs += chroma[i];
        var ys = 0d; for (var i = 0; i < 12; i++) ys += profile[i];
        var xMean = xs / 12; var yMean = ys / 12;
        var numerator = 0d; var xSquare = 0d; var ySquare = 0d;
        for (var i = 0; i < 12; i++)
        {
            var x = chroma[(i + tonic) % 12] - xMean;
            var y = profile[i] - yMean;
            numerator += x * y; xSquare += x * x; ySquare += y * y;
        }
        return numerator / Math.Sqrt(Math.Max(1e-12, xSquare * ySquare));
    }

    private sealed record LocalAnalysis(double Bpm, string Key, double Energy, double KeyConfidence,
        double DurationSeconds, double[] EnergyEnvelope, double[] OnsetEnvelope, double FirstAudibleSeconds);
    private sealed record BeatGridResult(double Bpm, IReadOnlyList<double> Beats, IReadOnlyList<double> Downbeats,
        string Source, double Confidence);
    private sealed record GridCandidate(string Name, double Bpm, List<double> Beats, List<double> Downbeats, double Score);
}

public sealed record AudioAnalysisResult(
    double Bpm,
    string Key,
    double Energy,
    double KeyConfidence,
    string AnalysisSource,
    double BeatGridConfidence,
    IReadOnlyList<double> Beats,
    IReadOnlyList<double> Downbeats,
    IReadOnlyList<CuePoint> Cues,
    double BeatGridOffset,
    bool RequiresReview,
    GridDecision GridDecision,
    double StructureConfidence,
    string StructureSummary);
