using System.Text.RegularExpressions;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Organização local e determinística. Usa embeddings CLAP quando disponíveis,
/// mas continua funcional com BPM, tom, energia, gênero, mood e versão.
/// O índice por SimHash evita comparação quadrática em bibliotecas grandes.
/// </summary>
public sealed partial class LibraryIntelligenceService
{
    private const int ProjectionDimensions = 16;
    private const int MetadataDimensions = 13;
    private const int MaximumTrainingItems = 10_000;
    // Micro-opt: tokens 1x por faixa (antes: Regex.Split+ToLower+HashSet por par = O(N²) com 100M allocs p/ 10k).
    // Cache local por Analyze() — TrackItem é referência estável durante a chamada.
    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex TokenSplitRx();
    private static readonly Regex CleanWordRx = new(@"(?<![\p{L}\p{N}])clean(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DirtyWordRx = new(@"(?<![\p{L}\p{N}])(?:dirty|explicit)(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public LibraryOrganizationResult Analyze(
        IReadOnlyList<TrackItem> tracks,
        IReadOnlyDictionary<TrackItem, float[]> embeddings,
        int? requestedClusters = null)
    {
        if (tracks.Count == 0) return new([], 0, 0);
        // Micro-opt: pré-computa tokens 1x (Genre+Mood) — Score/BuildVector/SmartCrates reutilizam.
        var tokenCache = new Dictionary<TrackItem, HashSet<string>>(tracks.Count);
        foreach (var t in tracks) tokenCache[t] = Tokens($"{t.Genre} {t.Mood}");
        var vectors = new Dictionary<TrackItem, double[]>(tracks.Count);
        foreach (var t in tracks) vectors[t] = BuildVector(t, embeddings.GetValueOrDefault(t), tokenCache[t]);
        var clusterCount = tracks.Count == 1 ? 1 : Math.Clamp(requestedClusters ?? (int)Math.Round(Math.Sqrt(tracks.Count / 25d)), 2, Math.Min(16, tracks.Count));
        var assignments = Cluster(tracks, vectors, clusterCount);
        var clusterSizes = assignments.Values.GroupBy(value => value).ToDictionary(group => group.Key, group => group.Count());
        var index = BuildSimilarityIndex(tracks, embeddings);
        var results = new List<TrackOrganizationResult>(tracks.Count);

        foreach (var track in tracks)
        {
            var recommendations = CandidateTracks(track, tracks, embeddings, index)
                .Where(candidate => !ReferenceEquals(candidate, track) &&
                    (track.DuplicateGroupId == 0 || candidate.DuplicateGroupId != track.DuplicateGroupId))
                .Select(candidate => Score(track, candidate, embeddings, tokenCache))
                .Where(value => value.Score >= .45)
                .OrderByDescending(value => value.Score)
                .ThenBy(value => value.Track.FileName, StringComparer.OrdinalIgnoreCase)
                .Take(5).ToArray();
            var crates = SmartCrates(track, tokenCache.GetValueOrDefault(track));
            var clusterId = assignments[track] + 1;
            track.IntelligenceClusterId = clusterId;
            track.IntelligenceClusterSummary = $"Grupo sonoro {clusterId} · {clusterSizes[clusterId - 1]:N0} faixa(s)";
            track.SmartCratesSummary = crates.Count == 0 ? "Sem crate automática confiável" : string.Join(" · ", crates);
            track.SimilarTracksSummary = recommendations.Length == 0
                ? "Nenhuma similar confiável encontrada"
                : string.Join(" · ", recommendations.Take(3).Select(item => $"{DisplayName(item.Track)} {item.Score:P0}"));
            results.Add(new(track, clusterId, crates, recommendations));
        }
        return new(results, clusterCount, embeddings.Count(pair => pair.Value.Length > 0));
    }

    private static Dictionary<ushort, List<TrackItem>> BuildSimilarityIndex(
        IEnumerable<TrackItem> tracks,
        IReadOnlyDictionary<TrackItem, float[]> embeddings)
    {
        var result = new Dictionary<ushort, List<TrackItem>>();
        foreach (var track in tracks)
        {
            if (!embeddings.TryGetValue(track, out var embedding) || embedding.Length == 0) continue;
            var hash = SimHash(embedding);
            if (!result.TryGetValue(hash, out var bucket)) result[hash] = bucket = [];
            bucket.Add(track);
        }
        return result;
    }

    private static IEnumerable<TrackItem> CandidateTracks(
        TrackItem anchor,
        IReadOnlyList<TrackItem> all,
        IReadOnlyDictionary<TrackItem, float[]> embeddings,
        IReadOnlyDictionary<ushort, List<TrackItem>> index)
    {
        if (all.Count <= 2_000 || !embeddings.TryGetValue(anchor, out var embedding) || embedding.Length == 0) return all;
        var hash = SimHash(embedding);
        var candidates = new HashSet<TrackItem>();
        Add(hash);
        for (var bit = 0; bit < 16; bit++) Add((ushort)(hash ^ (1 << bit)));
        for (var left = 0; left < 16 && candidates.Count < 600; left++)
            for (var right = left + 1; right < 16 && candidates.Count < 600; right++)
                Add((ushort)(hash ^ (1 << left) ^ (1 << right)));
        return candidates;

        void Add(ushort key)
        {
            if (!index.TryGetValue(key, out var bucket)) return;
            foreach (var track in bucket) candidates.Add(track);
        }
    }

    private static SimilarTrackRecommendation Score(
        TrackItem left,
        TrackItem right,
        IReadOnlyDictionary<TrackItem, float[]> embeddings,
        IReadOnlyDictionary<TrackItem, HashSet<string>>? tokenCache = null)
    {
        double weighted = 0, weight = 0;
        var reasons = new List<string>();
        if (embeddings.TryGetValue(left, out var le) && embeddings.TryGetValue(right, out var re) && le.Length == re.Length && le.Length > 0)
        {
            var audio = Math.Clamp((ClapEmbeddingService.CosineSimilarity(le, re) + 1) / 2, 0, 1);
            weighted += audio * .58; weight += .58;
            if (audio >= .80) reasons.Add("timbre/ambiente próximos");
        }
        if (left.Bpm > 0 && right.Bpm > 0)
        {
            var difference = TempoDifference(left.Bpm, right.Bpm);
            var tempo = Math.Exp(-difference / 7d);
            weighted += tempo * .16; weight += .16;
            if (difference <= 3) reasons.Add("BPM compatível");
        }
        if (left.Energy > 0 && right.Energy > 0)
        {
            var energy = Math.Clamp(1 - Math.Abs(left.Energy - right.Energy), 0, 1);
            weighted += energy * .11; weight += .11;
            if (energy >= .85) reasons.Add("energia próxima");
        }
        var key = KeyCompatibility(left.Key, right.Key);
        if (key >= 0)
        {
            weighted += key * .10; weight += .10;
            if (key >= .85) reasons.Add("tom harmônico");
        }
        var text = tokenCache is not null && tokenCache.TryGetValue(left, out var lt) && tokenCache.TryGetValue(right, out var rt)
            ? TokenSimilarity(lt, rt)
            : TokenSimilarity($"{left.Genre} {left.Mood}", $"{right.Genre} {right.Mood}");
        if (text >= 0)
        {
            weighted += text * .05; weight += .05;
            if (text >= .5) reasons.Add("gênero/mood relacionados");
        }
        var score = weight <= 0 ? 0 : weighted / weight;
        return new(right, score, reasons.Count == 0 ? "proximidade global" : string.Join(", ", reasons));
    }

    private static Dictionary<TrackItem, int> Cluster(
        IReadOnlyList<TrackItem> tracks,
        IReadOnlyDictionary<TrackItem, double[]> vectors,
        int count)
    {
        if (count == 1) return tracks.ToDictionary(track => track, _ => 0);
        var step = Math.Max(1, tracks.Count / MaximumTrainingItems);
        var sample = tracks.Where((_, index) => index % step == 0).Take(MaximumTrainingItems).ToArray();
        var centroids = new List<double[]> { vectors[sample[0]].ToArray() };
        while (centroids.Count < count)
        {
            var next = sample.OrderByDescending(track => centroids.Min(center => SquaredDistance(vectors[track], center)))
                .ThenBy(track => track.FilePath, StringComparer.OrdinalIgnoreCase).First();
            centroids.Add(vectors[next].ToArray());
        }
        for (var iteration = 0; iteration < 8; iteration++)
        {
            var sums = Enumerable.Range(0, count).Select(_ => new double[ProjectionDimensions + MetadataDimensions]).ToArray();
            var sizes = new int[count];
            foreach (var track in sample)
            {
                var cluster = Nearest(vectors[track], centroids);
                sizes[cluster]++;
                for (var d = 0; d < sums[cluster].Length; d++) sums[cluster][d] += vectors[track][d];
            }
            for (var cluster = 0; cluster < count; cluster++)
                if (sizes[cluster] > 0)
                    for (var d = 0; d < sums[cluster].Length; d++) centroids[cluster][d] = sums[cluster][d] / sizes[cluster];
        }
        return tracks.ToDictionary(track => track, track => Nearest(vectors[track], centroids));
    }

    private static double[] BuildVector(TrackItem track, float[]? embedding, HashSet<string>? cachedTokens = null)
    {
        var vector = new double[ProjectionDimensions + MetadataDimensions];
        if (embedding is { Length: > 0 })
            for (var dimension = 0; dimension < ProjectionDimensions; dimension++)
                for (var index = dimension; index < embedding.Length; index += ProjectionDimensions)
                    vector[dimension] += embedding[index] * (((index * 31 + dimension * 17) & 1) == 0 ? 1 : -1);
        vector[16] = track.Bpm > 0 ? Math.Clamp(track.Bpm / 200, 0, 1) : .5;
        vector[17] = track.Energy > 0 ? track.Energy : .5;
        var camelot = ParseCamelot(track.Key);
        vector[18] = camelot is null ? 0 : Math.Sin(camelot.Value.Number / 12d * 2 * Math.PI);
        vector[19] = camelot is null ? 0 : Math.Cos(camelot.Value.Number / 12d * 2 * Math.PI);
        vector[20] = camelot?.Mode == 'B' ? 1 : 0;
        for (var index = 0; index < 8; index++) vector[21 + index] = HashedTokenFeature(cachedTokens ?? Tokens($"{track.Genre} {track.Mood}"), index);
        return vector;
    }

    private static IReadOnlyList<string> SmartCrates(TrackItem track, HashSet<string>? _ = null)
    {
        var result = new List<string>(6);
        var energy = track.EnergyLevel;
        if (energy is >= 1 and <= 4) result.Add("Warm-up");
        else if (energy is >= 8) result.Add("Peak-time");
        else if (energy > 0) result.Add("Construção");
        if (track.Bpm is >= 118 and <= 126 && energy is >= 4 and <= 8) result.Add("Groove 118–126");
        if (!string.IsNullOrWhiteSpace(track.Key)) result.Add($"Harmônico {track.KeyCode}");
        var labels = $"{track.CustomTags} {track.Comment} {track.VersionClassification}";
        // Micro-opt: regex pré-compilados (antes: Regex.IsMatch com padrão interpolado por faixa).
        if (CleanWordRx.IsMatch(labels)) result.Add("Clean set");
        if (DirtyWordRx.IsMatch(labels)) result.Add("Explicit set");
        if (labels.Contains("Extended", StringComparison.OrdinalIgnoreCase) || labels.Contains("Intro", StringComparison.OrdinalIgnoreCase)) result.Add("DJ-friendly");
        if (!string.IsNullOrWhiteSpace(track.Genre)) result.Add(track.Genre.Trim());
        return result.Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray();
    }

    private static ushort SimHash(IReadOnlyList<float> embedding)
    {
        ushort hash = 0;
        for (var bit = 0; bit < 16; bit++)
        {
            double projection = 0;
            for (var index = 0; index < embedding.Count; index++)
                projection += embedding[index] * (((index * 73 + bit * 151 + 19) & 2) == 0 ? 1 : -1);
            if (projection >= 0) hash |= (ushort)(1 << bit);
        }
        return hash;
    }

    private static int Nearest(double[] vector, IReadOnlyList<double[]> centers)
    {
        var best = 0;
        var distance = double.MaxValue;
        for (var index = 0; index < centers.Count; index++)
        {
            var current = SquaredDistance(vector, centers[index]);
            if (current < distance) { distance = current; best = index; }
        }
        return best;
    }

    private static double SquaredDistance(IReadOnlyList<double> left, IReadOnlyList<double> right)
    {
        var sum = 0d;
        for (var index = 0; index < left.Count; index++) { var delta = left[index] - right[index]; sum += delta * delta; }
        return sum;
    }

    private static double TempoDifference(double left, double right)
    {
        // Micro-opt: sem new[] + Min() LINQ por par (hot path O(N²)).
        var d = Math.Abs(left - right);
        var d2 = Math.Abs(left * 2 - right);
        if (d2 < d) d = d2;
        var d3 = Math.Abs(left - right * 2);
        if (d3 < d) d = d3;
        return d;
    }

    private static double KeyCompatibility(string left, string right)
    {
        var a = ParseCamelot(left); var b = ParseCamelot(right);
        if (a is null || b is null) return -1;
        var distance = Math.Min(Math.Abs(a.Value.Number - b.Value.Number), 12 - Math.Abs(a.Value.Number - b.Value.Number));
        if (distance == 0 && a.Value.Mode == b.Value.Mode) return 1;
        if (distance == 1 && a.Value.Mode == b.Value.Mode) return .9;
        if (distance == 0 && a.Value.Mode != b.Value.Mode) return .88;
        return Math.Max(0, 1 - distance / 6d) * .55;
    }

    private static (int Number, char Mode)? ParseCamelot(string value)
    {
        var match = CamelotRegex().Match(value ?? "");
        return match.Success && int.TryParse(match.Groups[1].Value, out var number)
            ? (number, char.ToUpperInvariant(match.Groups[2].Value[0])) : null;
    }

    private static double TokenSimilarity(string left, string right)
    {
        var a = Tokens(left); var b = Tokens(right);
        return TokenSimilarity(a, b);
    }

    private static double TokenSimilarity(HashSet<string> a, HashSet<string> b)
    {
        // Micro-opt: Jaccard manual sem Intersect/Union LINQ (2 enumeradores + comparers por par).
        if (a.Count == 0 || b.Count == 0) return -1;
        var (small, large) = a.Count <= b.Count ? (a, b) : (b, a);
        var inter = 0;
        foreach (var token in small) if (large.Contains(token)) inter++;
        var union = a.Count + b.Count - inter;
        return union == 0 ? -1 : inter / (double)union;
    }

    private static HashSet<string> Tokens(string value)
    {
        // Micro-opt: split pré-compilado (Source Generator) sem ToLowerInvariant intermediário extra.
        if (string.IsNullOrWhiteSpace(value)) return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in TokenSplitRx().Split(value.ToLowerInvariant()))
            if (token.Length > 1) set.Add(token);
        return set;
    }

    private static double HashedTokenFeature(HashSet<string> tokens, int bucket)
    {
        if (tokens.Count == 0) return 0;
        var hits = 0;
        foreach (var token in tokens) if (StableHash(token) % 8 == bucket) hits++;
        return hits / (double)tokens.Count;
    }

    private static uint StableHash(string value)
    {
        var hash = 2166136261u;
        foreach (var character in value.ToUpperInvariant()) { hash ^= character; hash *= 16777619u; }
        return hash;
    }

    private static string DisplayName(TrackItem track) => string.IsNullOrWhiteSpace(track.Artist) ? track.Title : $"{track.Artist} – {track.Title}";

    [GeneratedRegex(@"\b(1[0-2]|[1-9])\s*([AB])\b", RegexOptions.IgnoreCase)]
    private static partial Regex CamelotRegex();
}
