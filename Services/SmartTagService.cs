using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Concurrent;
using CueForge.Models;

namespace CueForge.Services;

public sealed class SmartTagService
{
    private readonly MusicBrainzService _musicBrainz;
    private readonly FingerprintService _fingerprint;
    private readonly CatalogService _catalog;
    private readonly AudDRecognitionService _audd;
    private readonly CatalogQueryCache _persistentCache;
    private readonly ConcurrentDictionary<string, CatalogCacheEntry> _catalogCache = new(StringComparer.Ordinal);
    private static readonly TimeSpan CatalogCacheLifetime = TimeSpan.FromHours(8);

    /// <summary>Resumo da última pesquisa, pronto para aparecer na ficha da faixa.</summary>
    public string LastSearchSummary { get; private set; } = "Nenhuma consulta externa executada.";

    public SmartTagService(MusicBrainzService musicBrainz, FingerprintService fingerprint, CatalogService catalog, AudDRecognitionService audd, CatalogQueryCache? persistentCache = null)
    {
        _musicBrainz = musicBrainz;
        _fingerprint = fingerprint;
        _catalog = catalog;
        _audd = audd;
        _persistentCache = persistentCache ?? new CatalogQueryCache();
    }

    public async Task<IReadOnlyList<MetadataCandidate>> IdentifyAsync(
        TrackItem track, string artist, string title, AppSettings settings, CancellationToken cancellationToken,
        bool deepResearch = false)
    {
        // 10.B Mojibake — corrige antes de catálogos
        artist = EncodingResolverService.TryFix(artist);
        title = EncodingResolverService.TryFix(title);
        LastSearchSummary = "Iniciando consultas…";
        if (string.IsNullOrWhiteSpace(title) &&
            (!settings.UseAudDRecognition || string.IsNullOrWhiteSpace(settings.AudDApiToken)))
        {
            LastSearchSummary = "Busca externa não executada: não há título utilizável nem AudD configurado.";
            return [];
        }

        var catalogTask = string.IsNullOrWhiteSpace(title)
            ? Task.FromResult<IReadOnlyList<MetadataCandidate>>([])
            : GetCatalogCandidatesAsync(track, artist, title, settings, cancellationToken);
        var fingerprintTask = TryFingerprintAsync(track.FilePath, settings.AcoustIdApiKey, cancellationToken);

        await Task.WhenAll(catalogTask, fingerprintTask);
        var candidates = (await catalogTask).Select(CloneCandidate).ToList();
        if (deepResearch && !string.IsNullOrWhiteSpace(title) &&
            (string.IsNullOrWhiteSpace(artist) || artist.StartsWith("DJ ", StringComparison.OrdinalIgnoreCase)))
        {
            // Pesquisa ampliada: quando o arquivo traz um DJ/remixer no lugar do
            // artista original, uma consulta somente pelo título-base encontra a
            // gravação oficial mesmo que o primeiro catálogo tenha falhado.
            var titleOnly = await GetCatalogCandidatesAsync(track, "", title, settings, cancellationToken);
            foreach (var candidate in titleOnly)
                if (!candidates.Any(existing => SameCandidate(existing, candidate))) candidates.Add(CloneCandidate(candidate));
            LastSearchSummary = $"{LastSearchSummary} · Pesquisa profunda pelo título-base: {titleOnly.Count} resultado(s).";
        }

        var fingerprintMatch = await fingerprintTask;
        var fingerprintDetail = string.IsNullOrWhiteSpace(settings.AcoustIdApiKey)
            ? "AcoustID: chave não configurada"
            : !_fingerprint.IsAvailable
                ? "AcoustID: motor local ausente"
                : fingerprintMatch is null
                    ? "AcoustID: sem correspondência"
                    : $"AcoustID: áudio confirmado ({fingerprintMatch.Confidence:0}%)";
        if (fingerprintMatch is not null)
        {
            try
            {
                var acousticCandidate = await _musicBrainz.LookupRecordingAsync(
                    fingerprintMatch.RecordingId, fingerprintMatch.Confidence, cancellationToken);
                if (acousticCandidate is not null) candidates.Add(acousticCandidate);
            }
            catch (OperationCanceledException) { throw; }
            catch { }
        }

        // Evita gastar consulta comercial quando a identificação gratuita já é forte.
        var auddDetail = settings.OnlineEcoMode
            ? "AudD: modo econômico"
            : !settings.UseAudDRecognition
            ? "AudD: desativado"
            : string.IsNullOrWhiteSpace(settings.AudDApiToken)
                ? "AudD: token não configurado"
                : "AudD: dispensado (AcoustID confiável)";
        if (!settings.OnlineEcoMode && settings.UseAudDRecognition && !string.IsNullOrWhiteSpace(settings.AudDApiToken) &&
            (fingerprintMatch is null || fingerprintMatch.Confidence < 80))
        {
            try
            {
                var auddCandidate = await _audd.IdentifyAsync(track.FilePath, settings.AudDApiToken, cancellationToken);
                if (auddCandidate is not null)
                {
                    candidates.Add(auddCandidate);
                    auddDetail = "AudD: áudio reconhecido";
                }
                else auddDetail = "AudD: sem correspondência";
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex) { auddDetail = $"AudD: indisponível ({ShortError(ex)})"; }
        }

        LastSearchSummary = $"{LastSearchSummary} · {fingerprintDetail} · {auddDetail}";

        foreach (var candidate in candidates)
            ScoreCandidate(candidate, track, artist, title, fingerprintMatch);

        var merged = MergeConsensus(candidates);
        ApplyCandidateGaps(merged);
        foreach (var candidate in merged) FinalizeEvidence(candidate);
        return merged
            .Where(candidate => candidate.Confidence >= 35)
            .OrderByDescending(candidate => candidate.IsSafeForBatch)
            .ThenByDescending(candidate => candidate.Confidence)
            .ThenBy(candidate => Math.Abs(candidate.DurationSeconds - track.Duration.TotalSeconds))
            .Take(10)
            .ToArray();
    }

    private async Task<IReadOnlyList<MetadataCandidate>> GetCatalogCandidatesAsync(
        TrackItem track, string artist, string title, AppSettings settings, CancellationToken cancellationToken)
    {
        var key = $"{Normalize(artist)}|{Normalize(title)}|{NormalizeCode(track.Isrc)}|{settings.UseDeezerCatalog}|{settings.UseAppleCatalog}|{settings.UseDiscogsCatalog}";
        if (_catalogCache.TryGetValue(key, out var cached) && DateTime.UtcNow - cached.CreatedUtc < CatalogCacheLifetime)
        {
            LastSearchSummary = $"Catálogos: cache em memória ({cached.Candidates.Count} resultado(s), até 8 h).";
            return cached.Candidates.Select(CloneCandidate).ToArray();
        }

        var diskCached = await _persistentCache.FindAsync(key, CatalogCacheLifetime, TimeSpan.FromDays(30), cancellationToken);
        if (diskCached is { IsFresh: true })
        {
            var restored = diskCached.Candidates.Select(CloneCandidate).ToArray();
            _catalogCache[key] = new CatalogCacheEntry(DateTime.UtcNow, restored);
            if (_catalogCache.Count > 500)
            {
                var toRemove = _catalogCache.OrderBy(kvp => kvp.Value.CreatedUtc).Take(_catalogCache.Count - 500).Select(kvp => kvp.Key).ToList();
                foreach (var k in toRemove) _catalogCache.TryRemove(k, out _);
            }
            LastSearchSummary = $"Catálogos: cache local ({restored.Length} resultado(s), até 8 h).";
            return restored;
        }

        var musicBrainzTask = TryListAsync("MusicBrainz", async () =>
        {
            if (!string.IsNullOrWhiteSpace(track.Isrc))
            {
                var exact = await _musicBrainz.LookupIsrcAsync(track.Isrc, cancellationToken);
                if (exact.Count > 0) return exact;
            }
            return await _musicBrainz.SearchCandidatesAsync(artist, title, track.Duration.TotalSeconds, cancellationToken);
        }, cancellationToken);
        var deezerTask = settings.UseDeezerCatalog
            ? TryListAsync("Deezer", async () =>
            {
                if (!string.IsNullOrWhiteSpace(track.Isrc))
                {
                    var exact = await _catalog.LookupDeezerIsrcAsync(track.Isrc, cancellationToken);
                    if (exact.Count > 0) return exact;
                }
                return await _catalog.SearchDeezerAsync(artist, title, cancellationToken);
            }, cancellationToken)
            : Task.FromResult(ProviderSearchResult.Disabled("Deezer"));
        var appleTask = settings.UseAppleCatalog
            ? TryListAsync("Apple Music/iTunes", () => _catalog.SearchAppleAsync(artist, title, cancellationToken), cancellationToken)
            : Task.FromResult(ProviderSearchResult.Disabled("Apple Music/iTunes"));
        var discogsTask = !settings.OnlineEcoMode && settings.UseDiscogsCatalog && !string.IsNullOrWhiteSpace(settings.DiscogsToken)
            ? TryListAsync("Discogs", () => _catalog.SearchDiscogsAsync(artist, title, settings.DiscogsToken, cancellationToken), cancellationToken)
            : Task.FromResult(settings.UseDiscogsCatalog
                ? ProviderSearchResult.NotConfigured("Discogs", "token ausente")
                : ProviderSearchResult.Disabled("Discogs"));
        await Task.WhenAll(musicBrainzTask, deezerTask, appleTask, discogsTask);
        var providerResults = new[] { await musicBrainzTask, await deezerTask, await appleTask, await discogsTask };
        var candidates = new List<MetadataCandidate>();
        foreach (var result in providerResults) candidates.AddRange(result.Candidates);
        LastSearchSummary = "Catálogos: " + string.Join(" · ", providerResults.Select(result => result.Summary));
        if (candidates.Count == 0 && diskCached is not null)
            return diskCached.Candidates.Select(CloneCandidate).ToArray();
        _catalogCache[key] = new CatalogCacheEntry(DateTime.UtcNow, candidates.Select(CloneCandidate).ToArray());
        // Regra 20: cache nunca ilimitado — LRU 500 entradas
        if (_catalogCache.Count > 500)
        {
            var toRemove = _catalogCache.OrderBy(kvp => kvp.Value.CreatedUtc).Take(_catalogCache.Count - 500).Select(kvp => kvp.Key).ToList();
            foreach (var k in toRemove) _catalogCache.TryRemove(k, out _);
        }
        try { await _persistentCache.StoreAsync(key, candidates.Select(CloneCandidate).ToArray(), cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Cache persistente não pôde ser atualizado: {ex.Message}"); }
        return candidates;
    }

    private static async Task<ProviderSearchResult> TryListAsync(
        string providerName,
        Func<Task<IReadOnlyList<MetadataCandidate>>> provider, CancellationToken cancellationToken)
    {
        try
        {
            var candidates = await provider();
            return ProviderSearchResult.Success(providerName, candidates);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex) { return ProviderSearchResult.Failed(providerName, ShortError(ex)); }
    }

    private static string ShortError(Exception ex) => ex switch
    {
        HttpRequestException request when request.StatusCode is not null => $"HTTP {(int)request.StatusCode}",
        TaskCanceledException => "tempo esgotado",
        TimeoutException => "tempo esgotado",
        _ => "falhou"
    };

    private sealed record ProviderSearchResult(string Provider, IReadOnlyList<MetadataCandidate> Candidates, string State)
    {
        public string Summary => State switch
        {
            "ok" => $"{Provider} {Candidates.Count}",
            "desativado" => $"{Provider} desativado",
            "não configurado" => $"{Provider} não configurado",
            _ => $"{Provider} {State}"
        };
        public static ProviderSearchResult Success(string provider, IReadOnlyList<MetadataCandidate> candidates) => new(provider, candidates, "ok");
        public static ProviderSearchResult Disabled(string provider) => new(provider, [], "desativado");
        public static ProviderSearchResult NotConfigured(string provider, string detail) => new(provider, [], "não configurado");
        public static ProviderSearchResult Failed(string provider, string detail) => new(provider, [], $"indisponível ({detail})");
    }

    private async Task<FingerprintMatch?> TryFingerprintAsync(string path, string apiKey, CancellationToken cancellationToken)
    {
        if (!_fingerprint.IsAvailable || string.IsNullOrWhiteSpace(apiKey)) return null;
        try { return await _fingerprint.IdentifyAsync(path, apiKey, cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch { return null; }
    }

    private static void ScoreCandidate(MetadataCandidate candidate, TrackItem track, string artist, string title, FingerprintMatch? fingerprint)
    {
        var titleSimilarity = Similarity(CoreTitle(title), CoreTitle(candidate.Title));
        var artistSimilarity = string.IsNullOrWhiteSpace(artist) ? 0.72 : Similarity(artist, candidate.Artist);
        var durationSimilarity = DurationSimilarity(track.Duration.TotalSeconds, candidate.DurationSeconds);
        var albumSimilarity = string.IsNullOrWhiteSpace(track.Album) || string.IsNullOrWhiteSpace(candidate.Album)
            ? 0.5 : Similarity(track.Album, candidate.Album);
        var versionMismatch = VersionSignature(title) != VersionSignature(candidate.Title)
            && (!string.IsNullOrWhiteSpace(VersionSignature(title)) || !string.IsNullOrWhiteSpace(VersionSignature(candidate.Title)));

        var score = titleSimilarity * 38 + artistSimilarity * 27 + durationSimilarity * 20 + albumSimilarity * 5 + candidate.RemoteScore / 10d;
        if (versionMismatch) score -= durationSimilarity < 0.85 ? 24 : 10;
        if (titleSimilarity < 0.5) score -= 18;
        if (!string.IsNullOrWhiteSpace(track.Album) && !string.IsNullOrWhiteSpace(candidate.Album) && albumSimilarity < 0.4) score -= 8;
        var isrcMatches = !string.IsNullOrWhiteSpace(track.Isrc) && !string.IsNullOrWhiteSpace(candidate.Isrc)
            && NormalizeCode(track.Isrc) == NormalizeCode(candidate.Isrc);
        if (isrcMatches) score = Math.Max(score + 12, 97);
        candidate.ExactIsrcMatch = isrcMatches;
        // MELHORAR #4/18 Negative Evidence + Hard Rejection — duração impossível nunca é mesma gravação
        var durationDiff = Math.Abs(track.Duration.TotalSeconds - candidate.DurationSeconds);
        var hardRejectDuration = candidate.DurationSeconds > 0 && track.Duration.TotalSeconds > 0 && durationDiff > 30 && durationSimilarity == 0;
        candidate.HasVersionConflict = versionMismatch || hardRejectDuration;
        if (hardRejectDuration) score = Math.Min(score, 34);

        var fingerprintMatches = candidate.FingerprintConfidence > 0 ||
            (fingerprint is not null && !string.IsNullOrWhiteSpace(candidate.RecordingId) &&
             candidate.RecordingId.Equals(fingerprint.RecordingId, StringComparison.OrdinalIgnoreCase));
        if (fingerprintMatches)
        {
            candidate.FingerprintConfidence = Math.Max(candidate.FingerprintConfidence, fingerprint?.Confidence ?? 0);
            score = Math.Max(score, 72 + candidate.FingerprintConfidence * 0.28);
        }

        candidate.Confidence = Math.Clamp(score, 0, 100);
        var reasons = new List<string>();
        if (fingerprintMatches) reasons.Add("áudio confirmado por impressão acústica");
        if (isrcMatches) reasons.Add("ISRC exato");
        if (durationSimilarity >= 0.9 && candidate.DurationSeconds > 0) reasons.Add("duração compatível");
        if (titleSimilarity >= 0.9 && artistSimilarity >= 0.85) reasons.Add("artista e título coincidem");
        if (!string.IsNullOrWhiteSpace(candidate.Isrc)) reasons.Add($"ISRC {candidate.Isrc}");
        if (versionMismatch) reasons.Add("atenção: versão possivelmente diferente");
        candidate.MatchReason = string.Join(" · ", reasons);
    }

    private static IReadOnlyList<MetadataCandidate> MergeConsensus(IEnumerable<MetadataCandidate> candidates)
    {
        var merged = new List<MetadataCandidate>();
        foreach (var candidate in candidates.OrderByDescending(value => value.Confidence))
        {
            var existing = merged.FirstOrDefault(value => SameRelease(value, candidate));
            if (existing is null)
            {
                merged.Add(candidate);
                continue;
            }

            var existingSources = existing.Source.Split(" + ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var previousIndependentCount = CountIndependentSources(existingSources);
            var sources = existingSources
                .Concat(candidate.Source.Split(" + ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            existing.Source = string.Join(" + ", sources);
            existing.IndependentSourceCount = CountIndependentSources(sources);
            if (existing.IndependentSourceCount > previousIndependentCount)
            {
                existing.Confidence = Math.Min(100, Math.Max(existing.Confidence, candidate.Confidence) +
                    Math.Min(8, (existing.IndependentSourceCount - 1) * 4));
                existing.MatchReason = AppendReason(existing.MatchReason, $"confirmada por {existing.IndependentSourceCount} fontes independentes");
            }
            FillMissing(existing, candidate);
        }
        return merged;
    }

    private static bool SameRelease(MetadataCandidate left, MetadataCandidate right)
    {
        var sameIsrc = !string.IsNullOrWhiteSpace(left.Isrc) && !string.IsNullOrWhiteSpace(right.Isrc) &&
            NormalizeCode(left.Isrc) == NormalizeCode(right.Isrc);
        var sameRecording = !string.IsNullOrWhiteSpace(left.RecordingId) && !string.IsNullOrWhiteSpace(right.RecordingId) &&
            left.RecordingId.Equals(right.RecordingId, StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(left.Isrc) && !string.IsNullOrWhiteSpace(right.Isrc) &&
            !sameIsrc) return false;
        if (!string.IsNullOrWhiteSpace(left.RecordingId) && !string.IsNullOrWhiteSpace(right.RecordingId) &&
            !sameRecording) return false;
        if (Similarity(left.Artist, right.Artist) < 0.78 || Similarity(CoreTitle(left.Title), CoreTitle(right.Title)) < 0.94) return false;
        if (left.DurationSeconds > 0 && right.DurationSeconds > 0 && Math.Abs(left.DurationSeconds - right.DurationSeconds) > 5) return false;
        // Uma mesma gravação pode aparecer em single, álbum e coletânea. Identificadores
        // exatos têm precedência sobre a divergência do nome do lançamento.
        if (!sameIsrc && !sameRecording && !string.IsNullOrWhiteSpace(left.Album) &&
            !string.IsNullOrWhiteSpace(right.Album) && Similarity(left.Album, right.Album) < 0.72) return false;
        return VersionSignature(left.Title) == VersionSignature(right.Title);
    }

    private static bool SameCandidate(MetadataCandidate left, MetadataCandidate right) =>
        (!string.IsNullOrWhiteSpace(left.RecordingId) && left.RecordingId.Equals(right.RecordingId, StringComparison.OrdinalIgnoreCase)) ||
        (!string.IsNullOrWhiteSpace(left.Isrc) && NormalizeCode(left.Isrc) == NormalizeCode(right.Isrc)) ||
        (Similarity(left.Artist, right.Artist) >= .92 && Similarity(CoreTitle(left.Title), CoreTitle(right.Title)) >= .94);

    private static void FinalizeEvidence(MetadataCandidate candidate)
    {
        candidate.IndependentSourceCount = Math.Max(candidate.IndependentSourceCount,
            CountIndependentSources(candidate.Source.Split(" + ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
        var fingerprintStrong = candidate.FingerprintConfidence >= 80;
        var identifiersStrong = candidate.ExactIsrcMatch || (!string.IsNullOrWhiteSpace(candidate.RecordingId) && fingerprintStrong);
        var clearlyAhead = candidate.RunnerUpGap >= 7 || candidate.ExactIsrcMatch || candidate.FingerprintConfidence >= 80;
        candidate.IsSafeForBatch = !candidate.HasVersionConflict && clearlyAhead && candidate.Confidence >= 90 &&
                                   (identifiersStrong || candidate.IndependentSourceCount >= 2);
        candidate.EvidenceLevel = candidate.IsSafeForBatch
            ? "VERIFICADA"
            : fingerprintStrong || candidate.ExactIsrcMatch || candidate.IndependentSourceCount >= 2
                ? "PROVÁVEL"
                : "REVISAR";
        if (candidate.HasVersionConflict) candidate.EvidenceLevel = "CONFLITO DE VERSÃO";
    }

    private static void ApplyCandidateGaps(IReadOnlyList<MetadataCandidate> candidates)
    {
        var ordered = candidates.OrderByDescending(value => value.Confidence).ToArray();
        for (var index = 0; index < ordered.Length; index++)
        {
            var competing = ordered.Skip(index + 1).FirstOrDefault(other =>
                !SameRelease(ordered[index], other) && !other.HasVersionConflict);
            ordered[index].RunnerUpGap = competing is null ? 100 : Math.Max(0, ordered[index].Confidence - competing.Confidence);
            if (index == 0 && competing is not null && ordered[index].RunnerUpGap < 7)
                ordered[index].MatchReason = AppendReason(ordered[index].MatchReason, "resultado muito próximo da segunda opção; revisão obrigatória");
        }
    }

    private static int CountIndependentSources(IEnumerable<string> sources) => sources
        .Select(source => source.StartsWith("AudD", StringComparison.OrdinalIgnoreCase) ? "AudD" :
                          source.StartsWith("Deezer", StringComparison.OrdinalIgnoreCase) ? "Deezer" :
                          source.StartsWith("Apple", StringComparison.OrdinalIgnoreCase) ? "Apple" :
                          source.StartsWith("Discogs", StringComparison.OrdinalIgnoreCase) ? "Discogs" :
                          source.StartsWith("MusicBrainz", StringComparison.OrdinalIgnoreCase) ? "MusicBrainz" : source)
        .Distinct(StringComparer.OrdinalIgnoreCase).Count();

    private static void FillMissing(MetadataCandidate target, MetadataCandidate source)
    {
        if (string.IsNullOrWhiteSpace(target.Album)) target.Album = source.Album;
        if (string.IsNullOrWhiteSpace(target.AlbumArtist)) target.AlbumArtist = source.AlbumArtist;
        if (string.IsNullOrWhiteSpace(target.Genre)) target.Genre = source.Genre;
        if (string.IsNullOrWhiteSpace(target.Isrc)) target.Isrc = source.Isrc;
        if (string.IsNullOrWhiteSpace(target.RecordingId)) target.RecordingId = source.RecordingId;
        if (string.IsNullOrWhiteSpace(target.ReleaseId)) target.ReleaseId = source.ReleaseId;
        if (target.Year == 0) target.Year = source.Year;
        if (target.TrackNumber == 0) target.TrackNumber = source.TrackNumber;
        if (target.DurationSeconds == 0) target.DurationSeconds = source.DurationSeconds;
        target.FingerprintConfidence = Math.Max(target.FingerprintConfidence, source.FingerprintConfidence);
        target.ExactIsrcMatch |= source.ExactIsrcMatch;
        target.HasVersionConflict |= source.HasVersionConflict;
    }

    private static double DurationSimilarity(double localSeconds, double remoteSeconds)
    {
        if (localSeconds <= 0 || remoteSeconds <= 0) return 0.35;
        var difference = Math.Abs(localSeconds - remoteSeconds);
        return difference switch
        {
            <= 2 => 1,
            <= 5 => 0.92,
            <= 10 => 0.72,
            <= 20 => 0.38,
            _ => 0
        };
    }

    private static double Similarity(string left, string right)
    {
        var a = Normalize(left);
        var b = Normalize(right);
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1;
        if (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal))
            return (double)Math.Min(a.Length, b.Length) / Math.Max(a.Length, b.Length) * 0.2 + 0.78;

        var distance = Levenshtein(a, b);
        var characterScore = 1d - (double)distance / Math.Max(a.Length, b.Length);
        var leftTokens = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var rightTokens = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var union = leftTokens.Union(rightTokens).Count();
        var tokenScore = union == 0 ? 0 : (double)leftTokens.Intersect(rightTokens).Count() / union;
        return Math.Clamp(characterScore * 0.58 + tokenScore * 0.42, 0, 1);
    }

    private static string CoreTitle(string value) => Regex.Replace(value,
        @"\s*[\(\[][\s\S]*?[\)\]]\s*|\s+[-–—]?\s*(feat\.?|ft\.?|featuring)\s+.*$", " ", RegexOptions.IgnoreCase).Trim();

    private static string VersionSignature(string value)
        => DjVersionTitleGuard.VersionLabelSignature(value);

    private static string Normalize(string value)
    {
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        }
        return Regex.Replace(builder.ToString(), @"\s+", " ").Trim();
    }

    private static int Levenshtein(string left, string right)
    {
        var previous = Enumerable.Range(0, right.Length + 1).ToArray();
        var current = new int[right.Length + 1];
        for (var i = 1; i <= left.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= right.Length; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (left[i - 1] == right[j - 1] ? 0 : 1));
            (previous, current) = (current, previous);
        }
        return previous[right.Length];
    }

    private static string AppendReason(string current, string extra) => string.IsNullOrWhiteSpace(current) ? extra : $"{current} · {extra}";
    private static string NormalizeCode(string value) => new(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static MetadataCandidate CloneCandidate(MetadataCandidate value) => new()
    {
        Artist = value.Artist, Title = value.Title, Album = value.Album, AlbumArtist = value.AlbumArtist,
        Genre = value.Genre, Comment = value.Comment, CustomTags = value.CustomTags,
        Year = value.Year, TrackNumber = value.TrackNumber, Confidence = value.Confidence,
        RemoteScore = value.RemoteScore, DurationSeconds = value.DurationSeconds, FingerprintConfidence = value.FingerprintConfidence,
        RecordingId = value.RecordingId, ReleaseId = value.ReleaseId, Isrc = value.Isrc, MatchReason = value.MatchReason,
        Source = value.Source, SourceUrl = value.SourceUrl, IndependentSourceCount = value.IndependentSourceCount,
        ExactIsrcMatch = value.ExactIsrcMatch, HasVersionConflict = value.HasVersionConflict,
        IsLocallyConfirmed = value.IsLocallyConfirmed, IsJuryApproved = value.IsJuryApproved, IsSafeForBatch = value.IsSafeForBatch,
        EvidenceLevel = value.EvidenceLevel, RunnerUpGap = value.RunnerUpGap
    };

    private sealed record CatalogCacheEntry(DateTime CreatedUtc, IReadOnlyList<MetadataCandidate> Candidates);
}
