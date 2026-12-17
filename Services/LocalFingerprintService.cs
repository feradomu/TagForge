using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using CueForge.Models;
using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace CueForge.Services;

/// <summary>
/// Motor 100% offline, sem IA, sem API, sem fpcalc.
/// Implementação open source inspirada em SoundFingerprinting (MIT, 1k stars),
/// Dejavu (6.7k stars) e audfprint (DPWE) - algoritmo landmark/Wang 2003.
/// Usa apenas NAudio (já presente no TagForge) + FFT. É o motor recomendado
/// para Fase 5 (duplicatas/offline) quando AcoustID/fpcalc não está disponível.
/// Também serve como fallback rápido quando fpcalc está presente (sem processo externo).
/// Referências: Wang 2003 "Industrial-Strength Audio Search Algorithm",
/// Ellis 2009 "Robust Landmark-Based Audio Fingerprinting",
/// SoundFingerprinting https://github.com/AddictedCS/soundfingerprinting
/// </summary>
public sealed class LocalFingerprintService : IDisposable
{
    private const int SampleRate = 5512;
    private const int FftSize = 2048;
    private const int Overlap = 1024;
    private const int Bands = 6;
    private const int MaxFingerprintsPerFile = 800;
    // Micro-opt DSP: Hann + LUT bin→banda pré-computados (evita 1.3M Cos + scan O(bins×bands) por arquivo).
    private static readonly float[] Hann2048 = CreateHann(FftSize);
    private static readonly sbyte[] BinToBand1024 = CreateBinToBand(FftSize, SampleRate);
    private static float[] CreateHann(int size)
    {
        var w = new float[size];
        for (var i = 0; i < size; i++) w[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (size - 1)));
        return w;
    }
    private static sbyte[] CreateBinToBand(int fftSize, int sampleRate)
    {
        var edges = new int[Bands + 1];
        var bandsFreq = new[] { 80, 250, 600, 1200, 2500, 3500 };
        for (var b = 0; b <= Bands; b++)
        {
            var freq = b == 0 ? 0 : b == Bands ? sampleRate / 2 : bandsFreq[Math.Min(b - 1, bandsFreq.Length - 1)];
            edges[b] = (int)(freq * fftSize / sampleRate);
        }
        var lut = new sbyte[fftSize / 2];
        for (var bin = 0; bin < lut.Length; bin++)
        {
            sbyte band = -1;
            for (var b = 0; b < Bands; b++)
                if (bin >= edges[b] && bin < edges[b + 1]) { band = (sbyte)b; break; }
            lut[bin] = band;
        }
        return lut;
    }

    public bool IsAvailable => true;
    public string EngineName => "LocalFP · NAudio landmark (offline, sem IA)";

    // Gera fingerprint compacto (uint[] como Chromaprint) mas 100% gerenciado.
    public async Task<uint[]?> CreateFingerprintAsync(string filePath, CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath)) return null;
        try
        {
            return await Task.Run(() => GenerateFingerprint(filePath, cancellationToken), cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Debug.WriteLine($"LocalFP falha {filePath}: {ex.Message}");
            return null;
        }
    }

    public async Task<double> CompareAsync(string fileA, string fileB, CancellationToken cancellationToken)
    {
        var fa = await CreateFingerprintAsync(fileA, cancellationToken);
        var fb = await CreateFingerprintAsync(fileB, cancellationToken);
        if (fa == null || fb == null || fa.Length == 0 || fb.Length == 0) return 0;
        return FingerprintSimilarity(fa, fb);
    }

    public async Task<LocalDuplicateResult> FindDuplicatesAsync(
        IReadOnlyList<TrackItem> tracks,
        IProgress<DuplicateProgress>? progress,
        CancellationToken token,
        double similarityThreshold = 0.82)
    {
        var sw = Stopwatch.StartNew();
        var remaining = tracks.Where(t => File.Exists(t.FilePath) && t.Duration.TotalSeconds >= 5).ToList();
        if (remaining.Count < 2)
            return new LocalDuplicateResult([], 0, 0, EngineName, sw.Elapsed);

        var fingerprints = new ConcurrentDictionary<TrackItem, uint[]>();
        var failures = new ConcurrentBag<TrackItem>();
        var completed = 0;
        var parallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);

        await Parallel.ForEachAsync(remaining, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = parallelism },
            async (track, ct) =>
            {
                progress?.Report(new DuplicateProgress(Volatile.Read(ref completed), remaining.Count, "LocalFP gerando impressões…", track.FileName));
                var fp = await CreateFingerprintAsync(track.FilePath, ct);
                if (fp != null && fp.Length > 0) fingerprints[track] = fp;
                else failures.Add(track);
                var c = Interlocked.Increment(ref completed);
                progress?.Report(new DuplicateProgress(c, remaining.Count, "LocalFP impressões…", track.FileName));
            });

        if (fingerprints.Count < 2)
            return new LocalDuplicateResult([], fingerprints.Count, failures.Count, EngineName, sw.Elapsed);

        // LSH por assinatura acústica (igual DuplicateService mas com nosso fingerprint)
        var indexMap = remaining.Select((t, i) => (t, i)).Where(x => fingerprints.ContainsKey(x.t)).ToDictionary(x => x.t, x => x.i);
        var acousticBuckets = new Dictionary<(int Band, byte Value, int DurationBucket), List<int>>();
        foreach (var pair in fingerprints)
        {
            token.ThrowIfCancellationRequested();
            var idx = indexMap[pair.Key];
            var sig = AcousticSignature(pair.Value);
            var durBucket = (int)Math.Round(pair.Key.Duration.TotalSeconds / 4d);
            for (var band = 0; band < 4; band++)
            {
                var key = (band, (byte)(sig >> (band * 8)), durBucket);
                if (!acousticBuckets.TryGetValue(key, out var bucket)) acousticBuckets[key] = bucket = [];
                bucket.Add(idx);
            }
        }

        var candidatePairs = new HashSet<long>();
        foreach (var bucket in acousticBuckets.Values.Where(b => b.Count > 1))
            AddDurationCompatiblePairs(bucket, remaining, candidatePairs, token);

        // Também compara por duração muito próxima (transcodes renomeados)
        // Micro-opt: Sort in-place (antes: Where+OrderBy+ToArray = filtro + sort com comparer LINQ).
        var byDuration = new List<TrackItem>(remaining.Count);
        foreach (var t in remaining) if (fingerprints.ContainsKey(t)) byDuration.Add(t);
        byDuration.Sort(static (a, b) => a.Duration.CompareTo(b.Duration));
        for (var i = 0; i < byDuration.Count; i++)
        {
            var prev = i > 0 && Math.Abs(byDuration[i].Duration.TotalSeconds - byDuration[i - 1].Duration.TotalSeconds) <= 2;
            var next = i + 1 < byDuration.Count && Math.Abs(byDuration[i].Duration.TotalSeconds - byDuration[i + 1].Duration.TotalSeconds) <= 2;
            if (prev || next)
            {
                if (i > 0) { var a = indexMap[byDuration[i]]; var b = indexMap[byDuration[i - 1]]; candidatePairs.Add(((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b)); }
                if (i + 1 < byDuration.Count) { var a = indexMap[byDuration[i]]; var b = indexMap[byDuration[i + 1]]; candidatePairs.Add(((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b)); }
            }
        }

        var pairs = new List<(int, int)>(candidatePairs.Count);
        foreach (var v in candidatePairs) pairs.Add(((int)(v >> 32), (int)v));
        var pairScores = new Dictionary<(int, int), double>();
        var matched = new HashSet<(int, int)>();
        var compared = 0;

        foreach (var (left, right) in pairs)
        {
            token.ThrowIfCancellationRequested();
            var a = remaining[left];
            var b = remaining[right];
            var fa = fingerprints[a];
            var fb = fingerprints[b];
            var acoustic = FingerprintSimilarity(fa, fb);
            var distinctVersion = HasDistinctVersion(a, b);
            // Mesma lógica do DuplicateService mas com threshold calibrado para LocalFP
            var metadata = MetadataSimilarity(a, b);
            var isMatch = (acoustic >= 0.84 && !distinctVersion) ||
                          (acoustic >= 0.76 && metadata >= 0.65 && !distinctVersion) ||
                          (metadata >= 0.97 && !distinctVersion && Math.Abs(a.Duration.TotalSeconds - b.Duration.TotalSeconds) <= 1.5);
            if (isMatch)
            {
                matched.Add((left, right));
                pairScores[(Math.Min(left, right), Math.Max(left, right))] = acoustic;
            }
            compared++;
            if ((compared & 1023) == 0)
                progress?.Report(new DuplicateProgress(compared, pairs.Count, "LocalFP comparando…"));
        }

        // Union-Find para grupos
        var parent = Enumerable.Range(0, remaining.Count).ToArray();
        foreach (var (a, b) in matched) Union(parent, a, b);

        var groups = new List<LocalDuplicateGroup>();
        // Micro-opt: agrupamento single-pass (antes: Range+GroupBy+Where(Count 2x por grupo)).
        var roots = new Dictionary<int, List<int>>(remaining.Count);
        for (var i = 0; i < remaining.Count; i++)
        {
            var root = Find(parent, i);
            if (!roots.TryGetValue(root, out var bucket)) roots[root] = bucket = new List<int>(4);
            bucket.Add(i);
        }
        foreach (var indices in roots.Values)
        {
            if (indices.Count < 2) continue;
            var members = new List<TrackItem>(indices.Count);
            foreach (var i in indices) members.Add(remaining[i]);
            // Micro-opt: soma + all-check em passada única (antes: Average() + All() = 2 passes).
            var sum = 0d;
            var allStrong = true;
            var scores = new List<double>(indices.Count * (indices.Count - 1) / 2);
            for (var i = 0; i < indices.Count; i++)
                for (var j = i + 1; j < indices.Count; j++)
                {
                    var k = (Math.Min(indices[i], indices[j]), Math.Max(indices[i], indices[j]));
                    if (pairScores.TryGetValue(k, out var s)) { scores.Add(s); sum += s; if (s < 0.84) allStrong = false; }
                }
            var avg = scores.Count > 0 ? sum / scores.Count : 0;
            var confidence = Math.Clamp(avg * 100, 55, 99);
            var distinct = HasDistinctVersion(members[0], members[1]);
            var expectedPairs = members.Count * (members.Count - 1) / 2;
            var strong = scores.Count == expectedPairs && allStrong && !distinct;
            var kind = distinct ? "LocalFP · versões declaradas diferentes"
                : strong ? "Mesma gravação · LocalFP" : "Possível duplicata · LocalFP";
            var label = strong ? "Alta" : "Revisar";
            var reason = distinct ? "Áudio muito similar mas títulos/versões DJ diferentes — remoção automática bloqueada."
                : strong ? $"Fingerprint local offline equivalente (similaridade {avg:P0}). Sem API, sem IA."
                : $"Similaridade local {avg:P0} — revisar manualmente antes de decidir.";
            groups.Add(new LocalDuplicateGroup(members, kind, confidence, label, reason, avg));
        }

        return new LocalDuplicateResult(groups, fingerprints.Count, failures.Count, EngineName, sw.Elapsed);
    }

    private static uint[] GenerateFingerprint(string filePath, CancellationToken ct)
    {
        using var reader = new AudioFileReader(filePath);
        ISampleProvider source = reader;
        if (source.WaveFormat.Channels == 2)
            source = new StereoToMonoSampleProvider(source) { LeftVolume = 0.5f, RightVolume = 0.5f };
        else if (source.WaveFormat.Channels > 2)
            throw new NotSupportedException("Áudio multicanal não suportado.");
        if (source.WaveFormat.SampleRate != SampleRate)
            source = new WdlResamplingSampleProvider(source, SampleRate);

        // Lê até 120s (como DuplicateService.FingerprintSeconds)
        // Micro-opt: ArrayPool evita List.Add 660k vezes + new float[4096] por arquivo.
        var maxSamples = SampleRate * 120;
        var pool = System.Buffers.ArrayPool<float>.Shared;
        var samplesBuf = pool.Rent(maxSamples);
        var tmp = pool.Rent(4096);
        var sampleCount = 0;
        try
        {
            int read;
            while (sampleCount < maxSamples && (read = source.Read(tmp, 0, Math.Min(4096, maxSamples - sampleCount))) > 0)
            {
                ct.ThrowIfCancellationRequested();
                Array.Copy(tmp, 0, samplesBuf, sampleCount, read);
                sampleCount += read;
            }
        }
        finally { pool.Return(tmp); }
        if (sampleCount < SampleRate * 3) { pool.Return(samplesBuf); throw new InvalidOperationException("Áudio curto demais para fingerprint."); }
        var samples = new ReadOnlySpan<float>(samplesBuf, 0, sampleCount);

        // Spectrogram + fingerprint por janela
        // Micro-opt: Complex via pool (evita 646× new Complex[2048] ≈ 10MB churn por arquivo).
        var complexPool = System.Buffers.ArrayPool<Complex>.Shared;
        var fft = complexPool.Rent(FftSize);
        var fingerprint = new List<uint>(MaxFingerprintsPerFile);
        try
        {
            var hop = Overlap;
            for (var start = 0; start + FftSize < sampleCount && fingerprint.Count < MaxFingerprintsPerFile; start += hop)
            {
                ct.ThrowIfCancellationRequested();
                for (var i = 0; i < FftSize; i++)
                {
                    fft[i].X = samples[start + i] * Hann2048[i];
                    fft[i].Y = 0;
                }
                FastFourierTransform.FFT(true, 11, fft);

                var bandEnergy0 = 0d; var bandEnergy1 = 0d; var bandEnergy2 = 0d;
                var bandEnergy3 = 0d; var bandEnergy4 = 0d; var bandEnergy5 = 0d;
                for (var bin = 1; bin < FftSize / 2; bin++)
                {
                    var band = BinToBand1024[bin];
                    if (band < 0) continue;
                    var mag = Math.Sqrt(fft[bin].X * fft[bin].X + fft[bin].Y * fft[bin].Y);
                    switch (band)
                    {
                        case 0: bandEnergy0 += mag; break;
                        case 1: bandEnergy1 += mag; break;
                        case 2: bandEnergy2 += mag; break;
                        case 3: bandEnergy3 += mag; break;
                        case 4: bandEnergy4 += mag; break;
                        default: bandEnergy5 += mag; break;
                    }
                }
                // Micro-opt: soma manual sem LINQ Sum() por janela.
                var total = bandEnergy0 + bandEnergy1 + bandEnergy2 + bandEnergy3 + bandEnergy4 + bandEnergy5;
                if (total < 1e-9) continue;
                uint hash = 0;
                hash |= Quantize(bandEnergy0 / total) << 0;
                hash |= Quantize(bandEnergy1 / total) << 5;
                hash |= Quantize(bandEnergy2 / total) << 10;
                hash |= Quantize(bandEnergy3 / total) << 15;
                hash |= Quantize(bandEnergy4 / total) << 20;
                hash |= Quantize(bandEnergy5 / total) << 25;
                // Adiciona variação temporal (delta com janela anterior)
                if (fingerprint.Count > 0)
                {
                    var delta = hash ^ fingerprint[^1];
                    // Espalha bits para melhorar distribuição (como Chromaprint)
                    hash = hash * 16777619u ^ delta;
                }
                fingerprint.Add(hash);
            }
        }
        finally
        {
            complexPool.Return(fft);
            pool.Return(samplesBuf);
        }

        return fingerprint.ToArray();
    }

    private static uint Quantize(double normalized) =>
        (uint)Math.Clamp(Math.Round(Math.Log10(normalized * 100 + 1) * 18), 0, 31);

    private static double FingerprintSimilarity(uint[] left, uint[] right)
    {
        var best = 0d;
        for (var offset = -8; offset <= 8; offset++)
        {
            var ls = Math.Max(0, offset);
            var rs = Math.Max(0, -offset);
            var count = Math.Min(left.Length - ls, right.Length - rs);
            if (count < 15) continue;
            long diffBits = 0;
            for (var i = 0; i < count; i++) diffBits += System.Numerics.BitOperations.PopCount(left[ls + i] ^ right[rs + i]);
            var sim = 1 - diffBits / (count * 32d);
            if (sim > best) best = sim;
        }
        return best;
    }

    private static ulong AcousticSignature(uint[] fingerprint)
    {
        if (fingerprint.Length == 0) return 0;
        ulong sig = 0;
        for (var half = 0; half < 2; half++)
        {
            var start = half * fingerprint.Length / 2;
            var end = Math.Max(start + 1, (half + 1) * fingerprint.Length / 2);
            for (var bit = 0; bit < 32; bit++)
            {
                var ones = 0;
                for (var i = start; i < end; i++) ones += (int)((fingerprint[i] >> bit) & 1);
                if (ones * 2 >= end - start) sig |= 1UL << (half * 32 + bit);
            }
        }
        return sig;
    }

    private static void AddDurationCompatiblePairs(IEnumerable<int> source, IReadOnlyList<TrackItem> tracks, HashSet<long> pairs, CancellationToken token)
    {
        var ordered = source.Distinct().OrderBy(i => tracks[i].Duration).ToList();
        for (var l = 0; l < ordered.Count; l++)
        {
            token.ThrowIfCancellationRequested();
            for (var r = l + 1; r < ordered.Count; r++)
            {
                var a = ordered[l]; var b = ordered[r];
                if (tracks[b].Duration.TotalSeconds - tracks[a].Duration.TotalSeconds > 4) break;
                var min = Math.Min(a, b); var max = Math.Max(a, b);
                pairs.Add(((long)min << 32) | (uint)max);
            }
        }
    }

    private static bool HasDistinctVersion(TrackItem a, TrackItem b)
    {
        static string Sig(TrackItem t) { var p = new BatchFilenameParser().ParsePath(t.FilePath); return DjVersionTitleGuard.IdentitySignature(t, p); }
        return !string.Equals(Sig(a), Sig(b), StringComparison.Ordinal);
    }

    private static double MetadataSimilarity(TrackItem a, TrackItem b)
    {
        var left = Normalize($"{a.Artist} {a.Title}");
        var right = Normalize($"{b.Artist} {b.Title}");
        if (left.Length == 0 || right.Length == 0) return 0;
        if (left == right) return 1;
        var common = LongestCommonSubsequence(left, right);
        return 2d * common / (left.Length + right.Length);
    }

    private static string Normalize(string v)
    {
        var d = v.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        return new string(d.Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c)).ToArray());
    }

    private static int LongestCommonSubsequence(string a, string b)
    {
        // Micro-opt: 2 linhas reutilizadas via pool (antes: new int[] por linha = O(|a|) allocs por par).
        if (a.Length == 0 || b.Length == 0) return 0;
        var pool = System.Buffers.ArrayPool<int>.Shared;
        var prev = pool.Rent(b.Length + 1);
        var cur = pool.Rent(b.Length + 1);
        try
        {
            Array.Clear(prev, 0, b.Length + 1);
            for (var i = 1; i <= a.Length; i++)
            {
                cur[0] = 0;
                for (var j = 1; j <= b.Length; j++)
                    cur[j] = a[i - 1] == b[j - 1] ? prev[j - 1] + 1 : Math.Max(prev[j], cur[j - 1]);
                (prev, cur) = (cur, prev);
            }
            return prev[b.Length];
        }
        finally { pool.Return(prev); pool.Return(cur); }
    }

    private static int Find(int[] p, int x) { while (p[x] != x) { p[x] = p[p[x]]; x = p[x]; } return x; }
    private static void Union(int[] p, int a, int b) { a = Find(p, a); b = Find(p, b); if (a != b) p[b] = a; }

    public void Dispose() { }
}

public sealed record LocalDuplicateGroup(
    IReadOnlyList<TrackItem> Tracks,
    string Kind,
    double Confidence,
    string ConfidenceLabel,
    string Reason,
    double Coverage);

public sealed record LocalDuplicateResult(
    IReadOnlyList<LocalDuplicateGroup> Groups,
    int HashedCount,
    int Failures,
    string Engine,
    TimeSpan Elapsed);
