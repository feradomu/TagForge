using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using CueForge.Models;
using CueForge.Services.Duplicate;

namespace CueForge.Services;

public sealed class DuplicateService
{
    private const int FingerprintSeconds = 120;
    private const int MaxFingerprintWordsInMemory = 512;
    private static readonly TimeSpan FingerprintTimeout = TimeSpan.FromSeconds(90);
    private static readonly int FingerprintParallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);
    private static readonly BatchFilenameParser FilenameParser = new();
    private readonly string _fpcalcPath;
    private readonly string _cachePath;
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = false };
    public bool EnableAudioAuthenticityAnalysis { get; set; }

    public DuplicateService(string fpcalcPath)
    {
        _fpcalcPath = fpcalcPath;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge");
        Directory.CreateDirectory(folder);
        _cachePath = Path.Combine(folder, "fingerprints.json");
    }

    public bool IsFingerprintAvailable => File.Exists(_fpcalcPath);

    public async Task<List<DuplicateGroup>> FindAsync(IReadOnlyList<TrackItem> tracks, IProgress<DuplicateProgress>? progress, CancellationToken token) =>
        (await AnalyzeAsync(tracks, progress, token)).Groups;

    /// <summary>
    /// Analisa em duas etapas. Cópias byte a byte são publicadas logo após o hash;
    /// fingerprints de relações acústicas continuam em seguida, sem esconder o resultado rápido.
    /// </summary>
    public async Task<DuplicateAnalysisResult> AnalyzeAsync(
        IReadOnlyList<TrackItem> tracks,
        IProgress<DuplicateProgress>? progress,
        CancellationToken token,
        Action<DuplicateAnalysisResult>? exactGroupsReady = null)
    {
        foreach (var track in tracks)
        {
            track.DuplicateGroupId = 0; track.DuplicateKind = ""; track.DuplicateConfidence = 0; track.IsRecommendedKeeper = false;
            track.IsMarkedForDeletion = false;
            track.DuplicateQualityScore = 0;
            track.DuplicateConfidenceLabel = ""; track.DuplicateReason = "";
            track.DuplicateSafetyLabel = ""; track.DuplicateDecisionGuidance = "";
            if (track.Status.StartsWith("Duplicata", StringComparison.OrdinalIgnoreCase) || track.Status.StartsWith("Cópia", StringComparison.OrdinalIgnoreCase)) track.Status = "Pronto";
        }

        var groups = new List<DuplicateGroup>();
        var assigned = new HashSet<TrackItem>();
        // Micro-opt: agrupamento single-pass (antes: Where+GroupBy+Where(Count 2x)+Sum(Count 3ª vez) = 4 enumerações).
        var sizeBuckets = new Dictionary<long, List<TrackItem>>();
        foreach (var t in tracks)
        {
            if (t.FileSize <= 0) continue;
            if (!sizeBuckets.TryGetValue(t.FileSize, out var bucket)) sizeBuckets[t.FileSize] = bucket = new List<TrackItem>(4);
            bucket.Add(t);
        }
        var sameSize = new List<List<TrackItem>>(sizeBuckets.Count);
        var hashTotal = 0;
        foreach (var bucket in sizeBuckets.Values)
        {
            if (bucket.Count < 2) continue;
            sameSize.Add(bucket);
            hashTotal += bucket.Count;
        }
        var hashDone = 0;
        foreach (var sizeGroup in sameSize)
        {
            var hashed = new List<(TrackItem track, string hash)>(sizeGroup.Count);
            foreach (var track in sizeGroup)
            {
                token.ThrowIfCancellationRequested();
                try { hashed.Add((track, await HashFileAsync(track.FilePath, token))); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    track.Status = $"Hash indisponível: {FriendlyFingerprintError(ex)}";
                }
                progress?.Report(new DuplicateProgress(++hashDone, Math.Max(1, hashTotal), "Comparando cópias idênticas…"));
            }
            // Micro-opt: dict single-pass (antes: GroupBy+Where(Count)+Select = 3 enumerações).
            var hashBuckets = new Dictionary<string, List<TrackItem>>(hashed.Count, StringComparer.Ordinal);
            foreach (var (track, hash) in hashed)
            {
                if (!hashBuckets.TryGetValue(hash, out var bucket)) hashBuckets[hash] = bucket = new List<TrackItem>(2);
                bucket.Add(track);
            }
            foreach (var members in hashBuckets.Values)
            {
                if (members.Count < 2) continue;
                // Micro-opt: loop manual sem Skip+Any (enumerador por grupo).
                var conflictingVersionLabels = false;
                for (var mi = 1; mi < members.Count; mi++)
                {
                    if (HasDistinctDjVersion(members[0], members[mi])) { conflictingVersionLabels = true; break; }
                }
                AddGroup(groups, members,
                    conflictingVersionLabels ? "Áudio idêntico · versões declaradas diferentes" : "Cópia idêntica",
                    100,
                    conflictingVersionLabels ? "Revisar" : "Exata",
                    conflictingVersionLabels
                        ? "Os bytes são iguais, mas os nomes/tags declaram versões DJ diferentes. A remoção automática foi bloqueada para preservar a identidade local."
                        : "Conteúdo idêntico. Mantida a cópia de melhor qualidade; em empate, a modificada mais recentemente.");
                foreach (var member in members) assigned.Add(member);
            }
        }

        // Entrega a parte determinística antes de gastar CPU com fingerprints.
        ApplyGroupState(groups);
        exactGroupsReady?.Invoke(new DuplicateAnalysisResult(
            groups.ToList(), tracks.Count, 0, 0, 0, 0, IsFingerprintAvailable));

        await DetectDecodedAudioDuplicatesAsync(tracks, groups, assigned, progress, token);

        var remaining = tracks.Where(t => !assigned.Contains(t) && t.Duration.TotalSeconds >= 10).ToList();
        // Micro-opt: Sort in-place Ordinal (antes: OrderBy CurrentCulture + ToList = colação lenta + cópia).
        remaining.Sort(static (a, b) => TimeSpan.Compare(a.Duration, b.Duration));
        var candidates = SelectFingerprintCandidates(remaining);
        if (EnableAudioAuthenticityAnalysis)
        {
            var authenticity = new AudioAuthenticityService();
            foreach (var track in candidates)
            {
                token.ThrowIfCancellationRequested();
                var report = authenticity.Analyze(track);
                track.AudioAuthenticityAdjustment = report.ScoreAdjustment;
                track.AudioAuthenticityReason = report.Reason;
            }
        }

        // Motor acústico atual: SoundFingerprinting offline, autocontido e sem
        // processo externo. O bloco legado abaixo permanece apenas como código
        // de compatibilidade durante a migração e não é mais alcançado.
        return await AnalyzeWithOfflineEngineAsync(tracks, groups, remaining, candidates, progress, token);

#pragma warning disable CS0162

        var fingerprints = new Dictionary<TrackItem, uint[]>();
        var fingerprintsGenerated = 0;
        var fingerprintsFromCache = 0;
        var fingerprintFailures = 0;
        string? cacheWarning = null;
        if (IsFingerprintAvailable)
        {
            var cache = LoadCache(out cacheWarning);
            // Micro-opt: Sort in-place Ordinal (colação CurrentCulture ~3x mais lenta).
            var orderedCandidates = candidates.ToList();
            orderedCandidates.Sort(static (a, b) => string.Compare(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase));
            var pending = new List<TrackItem>();
            foreach (var track in orderedCandidates)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var info = new FileInfo(track.FilePath);
                    if (cache.TryGetValue(track.FilePath, out var cached) &&
                        cached.Length == info.Length &&
                        cached.LastWriteTicks == info.LastWriteTimeUtc.Ticks &&
                        cached.Fingerprint.Length > 0)
                    {
                        var compact = CompactFingerprint(cached.Fingerprint);
                        fingerprints[track] = compact;
                        if (!ReferenceEquals(compact, cached.Fingerprint))
                            cache[track.FilePath] = new FingerprintCacheEntry(cached.Length, cached.LastWriteTicks, compact);
                        fingerprintsFromCache++;
                    }
                    else pending.Add(track);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    fingerprintFailures++;
                    track.Status = $"Fingerprint indisponível: {FriendlyFingerprintError(ex)}";
                }
            }

            var generated = new ConcurrentDictionary<TrackItem, uint[]>();
            var failures = new ConcurrentDictionary<TrackItem, string>();
            var completed = fingerprintsFromCache + fingerprintFailures;
            if (orderedCandidates.Count > 0)
                progress?.Report(new DuplicateProgress(completed, orderedCandidates.Count, "Preparando impressões acústicas…", Failed: fingerprintFailures));

            await Parallel.ForEachAsync(pending, new ParallelOptions
            {
                CancellationToken = token,
                MaxDegreeOfParallelism = FingerprintParallelism
            }, async (track, cancellationToken) =>
            {
                progress?.Report(new DuplicateProgress(
                    Volatile.Read(ref completed),
                    orderedCandidates.Count,
                    "Analisando áudio…",
                    track.FileName,
                    Volatile.Read(ref fingerprintFailures)));
                try
                {
                    var fingerprint = CompactFingerprint(await FingerprintAsync(track.FilePath, cancellationToken));
                    if (fingerprint.Length == 0) failures[track] = "o fpcalc não retornou uma impressão";
                    else generated[track] = fingerprint;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    failures[track] = FriendlyFingerprintError(ex);
                }
                finally
                {
                    if (failures.ContainsKey(track)) Interlocked.Increment(ref fingerprintFailures);
                    var finished = Interlocked.Increment(ref completed);
                    progress?.Report(new DuplicateProgress(
                        finished,
                        orderedCandidates.Count,
                        "Impressões acústicas…",
                        track.FileName,
                        Volatile.Read(ref fingerprintFailures)));
                }
            });

            foreach (var pair in generated)
            {
                fingerprints[pair.Key] = pair.Value;
                var info = new FileInfo(pair.Key.FilePath);
                cache[pair.Key.FilePath] = new FingerprintCacheEntry(info.Length, info.LastWriteTimeUtc.Ticks, pair.Value);
            }
            foreach (var pair in failures) pair.Key.Status = $"Fingerprint indisponível: {pair.Value}";
            fingerprintsGenerated = generated.Count;
            generated.Clear();
            var saveWarning = SaveCache(cache);
            if (!string.IsNullOrWhiteSpace(saveWarning))
                cacheWarning = string.IsNullOrWhiteSpace(cacheWarning) ? saveWarning : $"{cacheWarning} {saveWarning}";
        }

        // FALLBACK 100% offline: LocalFP (SoundFingerprinting/landmark inspirado, sem IA, sem fpcalc)
        // Preenche fingerprints faltantes quando fpcalc está ausente ou falhou parcialmente.
        // Isso garante Fase 5 funcional mesmo sem Tools/fpcalc.exe e acelera sem processo externo.
        var missingCandidates = candidates.Where(c => !fingerprints.ContainsKey(c)).ToList();
        if (missingCandidates.Count > 0)
        {
            var localService = new LocalFingerprintService();
            var localCompleted = fingerprints.Count;
            var localTotal = candidates.Count;
            if (missingCandidates.Count > 0)
                progress?.Report(new DuplicateProgress(localCompleted, localTotal, "LocalFP (offline) gerando impressões…"));

            var localGenerated = new ConcurrentDictionary<TrackItem, uint[]>();
            var localFailures = new ConcurrentDictionary<TrackItem, string>();
            var localDone = localCompleted;

            await Parallel.ForEachAsync(missingCandidates, new ParallelOptions
            {
                CancellationToken = token,
                MaxDegreeOfParallelism = FingerprintParallelism
            }, async (track, ct) =>
            {
                progress?.Report(new DuplicateProgress(Volatile.Read(ref localDone), localTotal, "LocalFP analisando áudio…", track.FileName));
                try
                {
                    var fp = await localService.CreateFingerprintAsync(track.FilePath, ct);
                    if (fp == null || fp.Length == 0)
                        localFailures[track] = "LocalFP não retornou impressão";
                    else
                        localGenerated[track] = CompactFingerprint(fp);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) { localFailures[track] = FriendlyFingerprintError(ex); }
                finally
                {
                    var finished = Interlocked.Increment(ref localDone);
                    progress?.Report(new DuplicateProgress(finished, localTotal, "LocalFP impressões…", track.FileName));
                }
            });

            foreach (var pair in localGenerated) fingerprints[pair.Key] = pair.Value;
            foreach (var pair in localFailures)
            {
                // Só sobrescreve status se ainda não tinha erro do Chromaprint
                if (!pair.Key.Status.StartsWith("Fingerprint", StringComparison.OrdinalIgnoreCase))
                    pair.Key.Status = $"Fingerprint indisponível: {pair.Value} (LocalFP tentou)";
            }
            fingerprintsGenerated += localGenerated.Count;
            fingerprintFailures += localFailures.Count;
            if (localGenerated.Count > 0 && string.IsNullOrWhiteSpace(cacheWarning))
                cacheWarning = null; // LocalFP não usa cache persistente (RAM), mas poderia ser adicionado
            // Se ainda assim não temos nada, informa explicitamente que ambos motores foram tentados
            if (fingerprints.Count == 0 && missingCandidates.Count > 0 && !IsFingerprintAvailable)
                cacheWarning = (cacheWarning == null ? "" : cacheWarning + " ") + "Chromaprint ausente; LocalFP offline usado como fallback.";
        }

        var parent = Enumerable.Range(0, remaining.Count).ToArray();
        var pairScores = new Dictionary<(int, int), DuplicatePairScore>();
        var candidatePairs = BuildCandidatePairs(remaining, fingerprints, token);
        var compared = 0;
        foreach (var pair in candidatePairs)
        {
            token.ThrowIfCancellationRequested();
            var i = pair.Left;
            var j = pair.Right;
            var metadata = MetadataSimilarity(remaining[i], remaining[j]);
            var acoustic = fingerprints.TryGetValue(remaining[i], out var left) && fingerprints.TryGetValue(remaining[j], out var right)
                ? FingerprintSimilarity(left, right) : 0;
            var distinctVersion = HasDistinctDjVersion(remaining[i], remaining[j]);
            var match = (acoustic >= 0.83 && !distinctVersion) ||
                        (acoustic >= 0.74 && metadata >= 0.65 && !distinctVersion) ||
                        (metadata >= 0.96 && !distinctVersion && Math.Abs(remaining[i].Duration.TotalSeconds - remaining[j].Duration.TotalSeconds) <= 2);
            if (match)
            {
                Union(parent, i, j);
                pairScores[(i, j)] = new DuplicatePairScore(acoustic, metadata);
            }
            compared++;
            if ((compared & 4095) == 0)
                progress?.Report(new DuplicateProgress(compared, candidatePairs.Count, "IA híbrida comparando candidatas…"));
        }

        var acousticGroups = Enumerable.Range(0, remaining.Count).GroupBy(i => Find(parent, i)).Where(g => g.Count() > 1);
        foreach (var indexGroup in acousticGroups)
        {
            var indices = indexGroup.ToList();
            var members = indices.Select(i => remaining[i]).ToList();
            var indexSet = indices.ToHashSet();
            var scores = pairScores.Where(p => indexSet.Contains(p.Key.Item1) && indexSet.Contains(p.Key.Item2)).Select(p => p.Value).ToList();
            var confidence = scores.Count > 0 ? scores.Average(s => Math.Max(s.Acoustic, s.Metadata)) * 100 : 85;
            // Union-Find é transitivo: A≈B e B≈C não prova A≈C. Só chamamos o
            // grupo de Alta quando cada par do grupo foi comparado e aprovado.
            var expectedPairCount = members.Count * (members.Count - 1) / 2;
            var strong = scores.Count == expectedPairCount && scores.All(s => s.Acoustic >= 0.83);
            var kind = strong ? "Mesma gravação · fingerprint" : "Possível duplicata · revisão da IA";
            var label = strong ? "Alta" : "Revisar";
            var reason = strong
                ? "Fingerprint acústico equivalente, duração compatível e seleção da melhor cópia por formato, qualidade e tags."
                : "A combinação de áudio, duração e metadados encontrou semelhança, mas não prova que seja a mesma gravação. A IA bloqueou a remoção automática.";
            AddGroup(groups, members, kind, Math.Clamp(confidence, 70, 99), label, reason);
        }

        ApplyGroupState(groups);
        return new DuplicateAnalysisResult(
            groups,
            tracks.Count,
            candidatePairs.Count,
            fingerprintsGenerated,
            fingerprintsFromCache,
            fingerprintFailures,
            IsFingerprintAvailable,
            cacheWarning);
#pragma warning restore CS0162
    }

    private async Task<DuplicateAnalysisResult> AnalyzeWithOfflineEngineAsync(
        IReadOnlyList<TrackItem> allTracks, List<DuplicateGroup> groups,
        List<TrackItem> remaining, IEnumerable<TrackItem> candidates,
        IProgress<DuplicateProgress>? progress, CancellationToken token)
    {
        var candidateList = candidates.ToList();
        var index = new FingerprintIndexService();
        var engine = new OfflineDuplicateEngine(index, new AudioSegmentLoader());
        // Micro-opt: lookup O(1) p/ callback quente (construído 1x).
        var pathLookup = new Dictionary<string, TrackItem>(allTracks.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var t in allTracks) pathLookup[t.FilePath] = t;
        engine.HasDistinctVersion = (queryId, matchedId) =>
        {
            // Micro-opt: dict 1x (antes: 2x FirstOrDefault O(n) por callback = O(n) por match, milhares de matches).
            // IndexOf evita Split que alocava array + 2 strings por chamada.
            var qi = queryId.IndexOf("#window-", StringComparison.Ordinal);
            var mi = matchedId.IndexOf("#window-", StringComparison.Ordinal);
            var queryPath = qi < 0 ? queryId : queryId.Substring(0, qi);
            var matchedPath = mi < 0 ? matchedId : matchedId.Substring(0, mi);
            if (!pathLookup.TryGetValue(queryPath, out var query)) return false;
            if (!pathLookup.TryGetValue(matchedPath, out var matched)) return false;
            return HasDistinctDjVersion(query, matched) || DjVersionTitleGuard.HasDistinctDeclaredVersion(query, matched);
        };

        var indexed = 0;
        var indexFailures = 0;
        foreach (var track in candidateList)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                await engine.AddToIndexAsync(track.FilePath, track.FilePath, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                indexFailures++;
                track.Status = $"Fingerprint offline indisponível: {FriendlyFingerprintError(ex)}";
                System.Diagnostics.Debug.WriteLine($"Index falhou {track.FilePath}: {ex.Message}");
            }
            progress?.Report(new DuplicateProgress(++indexed, Math.Max(1, candidateList.Count),
                "Fingerprint acústico offline…", track.FileName));
        }

        var parent = Enumerable.Range(0, remaining.Count).ToArray();
        var scores = new Dictionary<(int, int), DuplicateResult>();
        var candidateLookup = remaining.Select((track, index) => (track, index))
            .ToDictionary(pair => pair.track.FilePath, pair => pair.index, StringComparer.OrdinalIgnoreCase);
        var compared = 0;
        foreach (var track in candidateList)
        {
            token.ThrowIfCancellationRequested();
            DuplicateResult result;
            try { result = await engine.CheckDuplicateAsync(track.FilePath, track.FilePath, token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Check falhou {track.FilePath}: {ex.Message}");
                progress?.Report(new DuplicateProgress(++compared, Math.Max(1, candidateList.Count),
                    "Comparando fingerprints acústicos…", track.FileName));
                continue;
            }
            if (result.TrackId is not null && candidateLookup.TryGetValue(result.TrackId, out var other) &&
                candidateLookup.TryGetValue(track.FilePath, out var current) && current != other)
            {
                var left = Math.Min(current, other);
                var right = Math.Max(current, other);
                if (result.IsDuplicate || result.NeedsReview)
                {
                    Union(parent, left, right);
                    if (!scores.TryGetValue((left, right), out var existing) || result.Confidence > existing.Confidence)
                        scores[(left, right)] = result;
                }
            }
            progress?.Report(new DuplicateProgress(++compared, Math.Max(1, candidateList.Count),
                "Comparando fingerprints acústicos…", track.FileName));
        }

        // Micro-opt: agrupamento single-pass sem Range+GroupBy+Where(Count) (Count() re-enumera cada grupo).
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
            foreach (var indexValue in indices) members.Add(remaining[indexValue]);
            // Micro-opt: HashSet p/ pertinência + passada única p/ min/count/any (antes: Where+Contains O(n·m) + Min + Any).
            var indexSet = new HashSet<int>(indices);
            var minConfidence = double.MaxValue;
            var scoreCount = 0;
            var anyReview = false;
            foreach (var pair in scores)
            {
                if (!indexSet.Contains(pair.Key.Item1) || !indexSet.Contains(pair.Key.Item2)) continue;
                scoreCount++;
                var c = pair.Value.Confidence * 100;
                if (c < minConfidence) minConfidence = c;
                if (pair.Value.NeedsReview) anyReview = true;
            }
            var memberPairs = indices.Count * (indices.Count - 1) / 2;
            var confidence = scoreCount == 0 ? 80 : minConfidence;
            var review = anyReview || scoreCount != memberPairs;
            AddGroup(groups, members,
                review ? "Possível duplicata · fingerprint SoundFingerprinting" : "Mesma gravação · fingerprint SoundFingerprinting",
                Math.Clamp(confidence, 70, 99), review ? "Revisar" : "Alta",
                review ? "Fingerprint acústico encontrou semelhança; revisão manual preserva a decisão do DJ."
                       : "Fingerprint acústico offline equivalente, com proteção de versões DJ aplicada.");
        }

        ApplyGroupState(groups);
        return new DuplicateAnalysisResult(groups.ToList(), allTracks.Count, candidateList.Count,
            index.Count, 0, indexFailures, false,
            "SoundFingerprinting offline ativo; fpcalc não foi usado nesta análise.");
    }

    private static async Task DetectDecodedAudioDuplicatesAsync(
        IReadOnlyList<TrackItem> tracks,
        List<DuplicateGroup> groups,
        HashSet<TrackItem> assigned,
        IProgress<DuplicateProgress>? progress,
        CancellationToken token)
    {
        var candidates = SelectDecodedAudioHashCandidates(tracks.Where(track => !assigned.Contains(track))).ToList();
        if (candidates.Count < 2) return;

        var service = new DecodedAudioHashService();
        var hashes = new List<(TrackItem Track, DecodedAudioHash Hash)>(candidates.Count);
        var done = 0;
        // Micro-opt: Sort in-place Ordinal (antes: OrderBy CurrentCulture aloca + colação lenta).
        candidates.Sort(static (a, b) => string.Compare(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase));
        foreach (var track in candidates)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                hashes.Add((track, await service.ComputeAsync(track.FilePath, token)));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NAudio.MmException)
            {
                if (!track.Status.StartsWith("Fingerprint", StringComparison.OrdinalIgnoreCase))
                    track.Status = $"Hash PCM indisponível: {FriendlyFingerprintError(ex)}";
            }
            progress?.Report(new DuplicateProgress(++done, Math.Max(1, candidates.Count),
                "Comparando áudio decodificado…", track.FileName));
        }

        AddDecodedHashGroups(hashes, groups, assigned, normalized: false);
        AddDecodedHashGroups(hashes, groups, assigned, normalized: true);

        ApplyGroupState(groups);
    }

    private static void AddDecodedHashGroups(
        List<(TrackItem Track, DecodedAudioHash Hash)> hashes,
        List<DuplicateGroup> groups,
        HashSet<TrackItem> assigned,
        bool normalized)
    {
        var grouped = normalized
            ? hashes.Where(value => !string.IsNullOrWhiteSpace(value.Hash.NormalizedSha256))
                .GroupBy(value => (Hash: value.Hash.NormalizedSha256, value.Hash.SampleRate, value.Hash.Channels, Samples: value.Hash.AudibleSampleCount))
            : hashes.GroupBy(value => (Hash: value.Hash.Sha256, value.Hash.SampleRate, value.Hash.Channels, Samples: value.Hash.SampleCount));

        foreach (var group in grouped.Where(group => group.Count() > 1))
        {
            var members = group.Select(value => value.Track).Where(track => !assigned.Contains(track)).ToList();
            if (members.Count < 2) continue;

            var conflictingVersionLabels = members.Skip(1).Any(track => HasDistinctDjVersion(members[0], track));
            AddGroup(groups, members,
                DecodedDuplicateKind(conflictingVersionLabels, normalized),
                normalized ? 98 : 100,
                conflictingVersionLabels || normalized ? "Revisar" : "Exata",
                DecodedDuplicateReason(conflictingVersionLabels, normalized));
            foreach (var member in members) assigned.Add(member);
        }
    }

    private static string DecodedDuplicateKind(bool conflictingVersionLabels, bool normalized) =>
        (conflictingVersionLabels, normalized) switch
        {
            (true, true) => "Áudio normalizado igual · versões declaradas diferentes",
            (true, false) => "Áudio PCM idêntico · versões declaradas diferentes",
            (false, true) => "Mesmo áudio lossless · silêncio/ganho ajustado",
            _ => "Mesmo áudio lossless · PCM idêntico"
        };

    private static string DecodedDuplicateReason(bool conflictingVersionLabels, bool normalized) =>
        (conflictingVersionLabels, normalized) switch
        {
            (true, true) => "Após remover silêncio das pontas e normalizar ganho, o áudio coincide; como os nomes/tags declaram versões DJ diferentes, a remoção automática foi bloqueada.",
            (true, false) => "O áudio decodificado é idêntico, mas nomes/tags declaram versões DJ diferentes. A remoção automática foi bloqueada para preservar remix, edit ou bootleg.",
            (false, true) => "O áudio coincide após ignorar silêncio inicial/final e diferença de volume. É uma evidência forte, não igualdade matemática; a melhor cópia pode ser preparada para confirmação.",
            _ => "O áudio decodificado é idêntico mesmo com tags ou contêiner diferentes. Mantida a cópia de maior valor para a biblioteca DJ."
        };

    private static void AddGroup(List<DuplicateGroup> groups, List<TrackItem> members, string kind, double confidence, string confidenceLabel, string reason)
    {
        if (members.Count < 2) return;
        var keeper = ChooseRecommendedKeeper(members);
        foreach (var member in members)
        {
            member.DuplicateQualityScore = QualityScore(member);
            member.IsRecommendedKeeper = ReferenceEquals(member, keeper);
        }
        groups.Add(new DuplicateGroup { Id = groups.Count + 1, Kind = kind, Confidence = confidence, ConfidenceLabel = confidenceLabel, Reason = reason, Tracks = members });
    }

    public static TrackItem ChooseRecommendedKeeper(IEnumerable<TrackItem> tracks) => tracks
        .OrderByDescending(track => track.IsDjPlaylistReferenced)
        .ThenByDescending(track => track.DjPlaylistReferenceCount)
        .ThenByDescending(QualityScore)
        .ThenByDescending(track => track.LastModified)
        .First();

    private static void ApplyGroupState(List<DuplicateGroup> groups)
    {
        for (var i = 0; i < groups.Count; i++)
        {
            var id = i + 1;
            var group = groups[i];
            foreach (var track in group.Tracks)
            {
                track.DuplicateGroupId = id;
                track.DuplicateKind = group.Kind;
                track.DuplicateConfidence = group.Confidence;
                track.DuplicateConfidenceLabel = group.ConfidenceLabel;
                track.DuplicateReason = group.Reason;
                track.DuplicateSafetyLabel = group.SafetyLabel;
                track.DuplicateDecisionGuidance = group.DecisionGuidance;
                // A análise apenas recomenda; a interface exige uma decisão explícita
                // antes de qualquer envio à quarentena.
                track.IsMarkedForDeletion = false;
                track.Status = track.IsRecommendedKeeper ? $"Duplicata · manter · grupo {id}" : $"Cópia excedente · grupo {id}";
            }
            groups[i] = new DuplicateGroup { Id = id, Kind = group.Kind, Confidence = group.Confidence, ConfidenceLabel = group.ConfidenceLabel, Reason = group.Reason, Tracks = group.Tracks };
        }
    }

    /// <summary>
    /// Seleciona candidatos por identidade textual e também por duração muito
    /// próxima. A segunda via é necessária para achar o mesmo áudio com tags e
    /// nomes totalmente diferentes. O fingerprint persistente paga esse custo
    /// apenas uma vez; a comparação posterior continua bloqueada por LSH.
    /// </summary>
    private static HashSet<TrackItem> SelectFingerprintCandidates(IReadOnlyList<TrackItem> tracks)
    {
        var selected = new HashSet<TrackItem>();
        void AddCompatible(IEnumerable<TrackItem> values)
        {
            var ordered = values.OrderBy(track => track.Duration).ToArray();
            for (var i = 0; i < ordered.Length; i++)
            {
                var previous = i > 0 && Math.Abs(ordered[i].Duration.TotalSeconds - ordered[i - 1].Duration.TotalSeconds) <= 8;
                var next = i + 1 < ordered.Length && Math.Abs(ordered[i].Duration.TotalSeconds - ordered[i + 1].Duration.TotalSeconds) <= 8;
                if (previous || next) selected.Add(ordered[i]);
            }
        }

        foreach (var group in tracks
                     .Where(track => Normalize(track.Artist).Length >= 2 && Normalize(track.Title).Length >= 2)
                     .GroupBy(track => Normalize($"{track.Artist}|{track.Title}"))
                     .Where(group => group.Key.Length >= 5 && group.Count() > 1))
            AddCompatible(group);

        // Tags podem estar ausentes; o nome físico idêntico é uma segunda pista
        // determinística e continua muito mais seletiva que duração isolada.
        foreach (var group in tracks
                     .GroupBy(track => Normalize(Path.GetFileNameWithoutExtension(track.FilePath)))
                     .Where(group => group.Key.Length >= 6 && group.Count() > 1))
            AddCompatible(group);

        // Transcodes e arquivos renomeados podem não compartilhar nenhum texto.
        // Um vizinho com duração quase igual é uma pista barata para decidir se
        // vale gerar o fingerprint, sem criar pares todos-contra-todos.
        var byDuration = tracks.Where(track => track.Duration.TotalSeconds >= 10)
            .OrderBy(track => track.Duration)
            .ToArray();
        for (var index = 0; index < byDuration.Length; index++)
        {
            var previous = index > 0 &&
                           Math.Abs(byDuration[index].Duration.TotalSeconds - byDuration[index - 1].Duration.TotalSeconds) <= 2;
            var next = index + 1 < byDuration.Length &&
                       Math.Abs(byDuration[index].Duration.TotalSeconds - byDuration[index + 1].Duration.TotalSeconds) <= 2;
            if (previous || next) selected.Add(byDuration[index]);
        }
        return selected;
    }

    private static HashSet<TrackItem> SelectDecodedAudioHashCandidates(IEnumerable<TrackItem> tracks)
    {
        var selected = new HashSet<TrackItem>();
        var ordered = tracks.Where(IsLosslessAudioCandidate)
            .OrderBy(track => track.Duration)
            .ToArray();
        for (var index = 0; index < ordered.Length; index++)
        {
            var previous = index > 0 &&
                           Math.Abs(ordered[index].Duration.TotalSeconds - ordered[index - 1].Duration.TotalSeconds) <= 12;
            var next = index + 1 < ordered.Length &&
                       Math.Abs(ordered[index].Duration.TotalSeconds - ordered[index + 1].Duration.TotalSeconds) <= 12;
            if (previous || next) selected.Add(ordered[index]);
        }
        return selected;
    }

    private static bool IsLosslessAudioCandidate(TrackItem track) =>
        Path.GetExtension(track.FilePath).ToLowerInvariant() is ".wav" or ".flac" or ".aiff" or ".aif";

    private static double QualityScore(TrackItem track)
    {
        var lossless = Path.GetExtension(track.FilePath).ToLowerInvariant() is ".flac" or ".wav" or ".aiff" or ".aif" ? 2500 : 0;
        var audioHealth = AudioHealthScore(track);
        var metadata = new[]
        {
            track.Artist, track.Title, track.Album, track.AlbumArtist, track.Genre, track.Comment,
            track.Grouping, track.Label, track.Mood, track.CustomTags, track.Isrc, track.Key
        }.Count(v => !string.IsNullOrWhiteSpace(v)) * 120;
        var art = track.Artwork is null ? 0 : 300;
        var hotCues = track.CuePoints.Count(cue => cue.HotCueSlot >= 0) * 650;
        var memoryCues = track.CuePoints.Count(cue => cue.HotCueSlot < 0) * 300;
        var grid = (track.Bpm > 0 ? 250 : 0) +
                   (track.BeatTimes.Count > 0 ? 700 : 0) +
                   (track.GridDecision != GridDecision.Review ? 450 : 0);
        var djValue = track.Rating * 120 + (track.Energy > 0 ? 180 : 0);
        var playlistValue = track.IsDjPlaylistReferenced ? 1_000_000 + Math.Min(100, track.DjPlaylistReferenceCount) * 1_000 : 0;
        return playlistValue + audioHealth + lossless + track.Bitrate * 4 + metadata + art + Math.Min(3600, hotCues + memoryCues) + grid + djValue +
               Math.Min(300, track.FileSize / 1_000_000d) + track.AudioAuthenticityAdjustment;
    }

    private static double AudioHealthScore(TrackItem track)
    {
        var state = (track.AudioQualityState ?? "").Trim();
        var score = state switch
        {
            var value when value.Equals("Saudável", StringComparison.OrdinalIgnoreCase) ||
                           value.Equals(nameof(AudioQualityState.Healthy), StringComparison.OrdinalIgnoreCase) => 1800,
            var value when value.Equals("Atenção", StringComparison.OrdinalIgnoreCase) ||
                           value.Equals(nameof(AudioQualityState.Attention), StringComparison.OrdinalIgnoreCase) => -700,
            var value when value.Equals("Problema confirmado", StringComparison.OrdinalIgnoreCase) ||
                           value.Equals(nameof(AudioQualityState.ConfirmedProblem), StringComparison.OrdinalIgnoreCase) => -2600,
            var value when value.Equals("Não foi possível avaliar", StringComparison.OrdinalIgnoreCase) ||
                           value.Equals(nameof(AudioQualityState.UnableToEvaluate), StringComparison.OrdinalIgnoreCase) => -900,
            _ => 0
        };

        var summary = track.AudioQualitySummary ?? "";
        if (summary.Contains("Clipping", StringComparison.OrdinalIgnoreCase)) score -= 1800;
        if (summary.Contains("canal", StringComparison.OrdinalIgnoreCase)) score -= 1200;
        if (summary.Contains("Silêncio", StringComparison.OrdinalIgnoreCase)) score -= 900;
        if (summary.Contains("DC offset", StringComparison.OrdinalIgnoreCase)) score -= 700;
        if (summary.Contains("Dinâmica muito comprimida", StringComparison.OrdinalIgnoreCase)) score -= 600;
        if (track.TruePeakDb is >= 0) score -= 1400;
        if (track.LoudnessLufs is < -35 or > -4) score -= 500;
        return score;
    }

    private static List<CandidatePair> BuildCandidatePairs(IReadOnlyList<TrackItem> tracks, IReadOnlyDictionary<TrackItem, uint[]> fingerprints, CancellationToken token)
    {
        var pairs = new HashSet<long>();
        var indexes = tracks.Select((track, index) => (track, index)).ToDictionary(value => value.track, value => value.index);

        foreach (var group in tracks.Select((track, index) => (track, index))
                     .GroupBy(value => Normalize($"{value.track.Artist}|{value.track.Title}"))
                     .Where(group => group.Key.Length >= 4 && group.Count() > 1))
            AddDurationCompatiblePairs(group.Select(value => value.index), tracks, pairs, token);

        var acousticBuckets = new Dictionary<(int Band, byte Value, int DurationBucket), List<int>>();
        foreach (var pair in fingerprints)
        {
            token.ThrowIfCancellationRequested();
            var index = indexes[pair.Key];
            var signature = AcousticSignature(pair.Value);
            var durationBucket = (int)Math.Round(pair.Key.Duration.TotalSeconds / 4d);
            for (var band = 0; band < 8; band++)
            {
                var key = (band, (byte)(signature >> (band * 8)), durationBucket);
                if (!acousticBuckets.TryGetValue(key, out var bucket)) acousticBuckets[key] = bucket = [];
                bucket.Add(index);
            }
        }
        foreach (var bucket in acousticBuckets.Values.Where(bucket => bucket.Count > 1))
            AddDurationCompatiblePairs(bucket, tracks, pairs, token);

        return pairs.Select(value => new CandidatePair((int)(value >> 32), (int)value)).ToList();
    }

    private static void AddDurationCompatiblePairs(IEnumerable<int> source, IReadOnlyList<TrackItem> tracks, HashSet<long> pairs, CancellationToken token)
    {
        var ordered = source.Distinct().OrderBy(index => tracks[index].Duration).ToList();
        for (var left = 0; left < ordered.Count; left++)
        {
            token.ThrowIfCancellationRequested();
            for (var right = left + 1; right < ordered.Count; right++)
            {
                var a = ordered[left];
                var b = ordered[right];
                if (tracks[b].Duration.TotalSeconds - tracks[a].Duration.TotalSeconds > 4) break;
                var min = Math.Min(a, b);
                var max = Math.Max(a, b);
                pairs.Add(((long)min << 32) | (uint)max);
            }
        }
    }

    private static ulong AcousticSignature(uint[] fingerprint)
    {
        if (fingerprint.Length == 0) return 0;
        ulong signature = 0;
        for (var half = 0; half < 2; half++)
        {
            var start = half * fingerprint.Length / 2;
            var end = Math.Max(start + 1, (half + 1) * fingerprint.Length / 2);
            for (var bit = 0; bit < 32; bit++)
            {
                var ones = 0;
                for (var index = start; index < end; index++) ones += (int)((fingerprint[index] >> bit) & 1);
                if (ones * 2 >= end - start) signature |= 1UL << (half * 32 + bit);
            }
        }
        return signature;
    }

    private static uint[] CompactFingerprint(uint[] fingerprint)
    {
        if (fingerprint.Length <= MaxFingerprintWordsInMemory) return fingerprint;
        return fingerprint.Take(MaxFingerprintWordsInMemory).ToArray();
    }

    private static bool HasDistinctDjVersion(TrackItem left, TrackItem right)
    {
        static string Marker(TrackItem track)
        {
            var parsed = FilenameParser.ParsePath(track.FilePath);
            return DjVersionTitleGuard.IdentitySignature(track, parsed);
        }
        return !string.Equals(Marker(left), Marker(right), StringComparison.Ordinal);
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 128, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token));
    }

    private async Task<uint[]> FingerprintAsync(string path, CancellationToken token)
    {
        var info = new ProcessStartInfo
        {
            FileName = _fpcalcPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        info.ArgumentList.Add("-json");
        info.ArgumentList.Add("-raw");
        info.ArgumentList.Add("-length");
        info.ArgumentList.Add(FingerprintSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        info.ArgumentList.Add(path);

        using var process = Process.Start(info) ?? throw new IOException("Chromaprint não iniciou.");
        // Continue drenando stdout/stderr enquanto o processo nativo é encerrado;
        // cancelar estas leituras pode deixar o fpcalc bloqueado com buffer cheio.
        var outputTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var errorTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(FingerprintTimeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            TerminateProcess(process);
            try
            {
                await Task.WhenAll(outputTask, errorTask).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
            }
            catch (TimeoutException ex)
            {
                Debug.WriteLine($"Os streams do fpcalc não encerraram no prazo: {ex.Message}");
            }
            token.ThrowIfCancellationRequested();
            throw new TimeoutException($"fpcalc excedeu {FingerprintTimeout.TotalSeconds:0} segundos");
        }

        var streams = await Task.WhenAll(outputTask, errorTask);
        if (process.ExitCode != 0)
        {
            var error = string.IsNullOrWhiteSpace(streams[1]) ? $"fpcalc terminou com código {process.ExitCode}" : streams[1].Trim();
            throw new InvalidDataException(error);
        }
        if (string.IsNullOrWhiteSpace(streams[0])) throw new InvalidDataException("fpcalc não retornou dados");

        try
        {
            using var json = JsonDocument.Parse(streams[0]);
            if (!json.RootElement.TryGetProperty("fingerprint", out var fingerprint) || fingerprint.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("resposta do fpcalc sem fingerprint");
            return fingerprint.EnumerateArray().Select(value => value.GetUInt32()).ToArray();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("resposta inválida do fpcalc", ex);
        }
    }

    private static void TerminateProcess(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Debug.WriteLine($"Não foi possível encerrar fpcalc: {ex.Message}");
        }
    }

    private static string FriendlyFingerprintError(Exception ex) => ex switch
    {
        TimeoutException => ex.Message,
        UnauthorizedAccessException => "acesso negado ao arquivo",
        FileNotFoundException => "arquivo não encontrado",
        InvalidDataException => ex.Message,
        IOException => ex.Message,
        _ => "falha inesperada"
    };

    // Lei 2: hot path sem alocação — Span + sem cópia, Law 1: O(k*window) não O(n²)
    private static double FingerprintSimilarity(ReadOnlySpan<uint> left, ReadOnlySpan<uint> right)
    {
        var best = 0d;
        for (var offset = -10; offset <= 10; offset++)
        {
            var leftStart = Math.Max(0, offset);
            var rightStart = Math.Max(0, -offset);
            var count = Math.Min(left.Length - leftStart, right.Length - rightStart);
            if (count < 20) continue;
            long differentBits = 0;
            for (var i = 0; i < count; i++) differentBits += BitOperations.PopCount(left[leftStart + i] ^ right[rightStart + i]);
            best = Math.Max(best, 1 - differentBits / (count * 32d));
        }
        return best;
    }
    private static double FingerprintSimilarity(uint[] left, uint[] right) => FingerprintSimilarity((ReadOnlySpan<uint>)left, (ReadOnlySpan<uint>)right);

    private static double MetadataSimilarity(TrackItem a, TrackItem b)
    {
        var left = Normalize($"{a.Artist} {a.Title}");
        var right = Normalize($"{b.Artist} {b.Title}");
        if (left.Length == 0 || right.Length == 0) return 0;
        if (left == right) return 1;
        var common = LongestCommonSubsequence(left, right);
        return 2d * common / (left.Length + right.Length);
    }

    // Lei 2: zero LINQ/toArray no hot path — Span + ArrayPool
    private static string Normalize(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var decomposed = value.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        // Rent buffer evita heap por chamada (Knuth: alocação é custo)
        var pool = System.Buffers.ArrayPool<char>.Shared;
        var buffer = pool.Rent(decomposed.Length);
        try
        {
            var len = 0;
            foreach (var c in decomposed)
            {
                if (char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
                if (!char.IsLetterOrDigit(c)) continue;
                buffer[len++] = c;
            }
            return new string(buffer, 0, len);
        }
        finally { pool.Return(buffer); }
    }

    // Lei 1: O(n*m) mas com O(m) memória via pooling — sem O(n²) pairs, Lei 2: sem GC por linha
    private static int LongestCommonSubsequence(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        // Garante que b é o menor para rent menor
        if (b.Length > a.Length) (a, b) = (b, a);
        var pool = System.Buffers.ArrayPool<int>.Shared;
        var prev = pool.Rent(b.Length + 1);
        var cur = pool.Rent(b.Length + 1);
        try
        {
            Array.Clear(prev, 0, b.Length + 1);
            for (var i = 1; i <= a.Length; i++)
            {
                cur[0] = 0;
                var ai = a[i - 1];
                for (var j = 1; j <= b.Length; j++)
                    cur[j] = ai == b[j - 1] ? prev[j - 1] + 1 : Math.Max(prev[j], cur[j - 1]);
                // swap sem alocar
                var tmp = prev; prev = cur; cur = tmp;
            }
            return prev[b.Length];
        }
        finally
        {
            pool.Return(prev);
            pool.Return(cur);
        }
    }

    private Dictionary<string, FingerprintCacheEntry> LoadCache(out string? warning)
    {
        warning = null;
        if (!File.Exists(_cachePath)) return new(StringComparer.OrdinalIgnoreCase);
        try
        {
            var cache = JsonSerializer.Deserialize<Dictionary<string, FingerprintCacheEntry>>(File.ReadAllText(_cachePath))
                ?? new(StringComparer.OrdinalIgnoreCase);
            // Migra em memória caches antigos que guardavam fingerprints longos;
            // a próxima gravação preserva apenas a versão compacta.
            foreach (var key in cache.Keys.ToArray())
            {
                var value = cache[key];
                if (value.Fingerprint.Length > MaxFingerprintWordsInMemory)
                    cache[key] = new FingerprintCacheEntry(value.Length, value.LastWriteTicks, CompactFingerprint(value.Fingerprint));
            }
            return cache;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            warning = $"Cache anterior ignorado: {ex.Message}";
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private string? SaveCache(Dictionary<string, FingerprintCacheEntry> cache)
    {
        var temporaryPath = _cachePath + ".tmp";
        try
        {
            var existing = cache.Where(pair => File.Exists(pair.Key)).TakeLast(20_000)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(existing, _jsonOptions));
            File.Move(temporaryPath, _cachePath, true);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Não foi possível atualizar o cache: {ex.Message}";
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"Não foi possível remover cache temporário: {ex.Message}");
            }
        }
    }
    private static int Find(int[] parent, int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
    private static void Union(int[] parent, int a, int b) { a = Find(parent, a); b = Find(parent, b); if (a != b) parent[b] = a; }
    private readonly record struct CandidatePair(int Left, int Right);
    private readonly record struct DuplicatePairScore(double Acoustic, double Metadata);
    private sealed record FingerprintCacheEntry(long Length, long LastWriteTicks, uint[] Fingerprint);
}
