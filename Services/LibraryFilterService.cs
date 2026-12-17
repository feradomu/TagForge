using System.Globalization;
using System.Text.RegularExpressions;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Compila filtros da biblioteca fora da UI. A sintaxe de busca herdada aceita
/// texto literal, texto entre aspas e comparações bpm/energy; qualificadores
/// desconhecidos continuam sendo texto literal para não ocultar faixas em silêncio.
/// </summary>
public static class LibraryFilterService
{
    private static readonly Regex QueryTokens = new("(?:[^\\s\\\"]+:\\\"[^\\\"]*\\\"|\\\"[^\\\"]*\\\"|\\S+)", RegexOptions.Compiled);
    private static readonly Regex NumericToken = new(@"^(?<field>bpm|energy):?(?<op>>=|<=|>|<|=)?(?<value>\d+(?:[.,]\d+)?)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DjVersionToken = new(@"\b(remix|rmx|bootleg|edit|rework|flip|vip|mashup|extended|club\s+mix|intro|redrum)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static Func<TrackItem, bool> Compile(LibraryFilterCriteria? criteria)
    {
        if (criteria is null || !HasAnyCriteria(criteria)) return static _ => true;
        Validate(criteria);

        var search = CompileSearch(criteria.Search);
        var genre = criteria.Genre?.Trim() ?? "";
        var matchesKey = CompileKey(criteria.Key);
        var format = criteria.Format?.Trim().TrimStart('.') ?? "";
        var folder = criteria.Folder?.Trim() ?? "";
        var facets = (criteria.Facets ?? []).Distinct().ToArray();
        var minBpm = criteria.MinimumBpm;
        var maxBpm = criteria.MaximumBpm;
        var minEnergy = criteria.MinimumEnergy;
        var maxEnergy = criteria.MaximumEnergy;

        return track => search(track)
            && Contains(track.Genre, genre)
            && matchesKey(track.Key)
            && MatchesFormat(track.Format, format)
            && (folder.Length == 0 || Contains(track.Folder, folder))
            && MatchesRange(track.Bpm, minBpm, maxBpm)
            && MatchesRange(KnownEnergy(track), minEnergy, maxEnergy)
            && facets.All(facet => MatchesFacet(track, facet));
    }

    public static bool HasAnyCriteria(LibraryFilterCriteria? criteria) => criteria is not null &&
        (!string.IsNullOrWhiteSpace(criteria.Search) || !string.IsNullOrWhiteSpace(criteria.Genre) ||
         !string.IsNullOrWhiteSpace(criteria.Key) || !string.IsNullOrWhiteSpace(criteria.Format) ||
         !string.IsNullOrWhiteSpace(criteria.Folder) || criteria.MinimumBpm.HasValue ||
         criteria.MaximumBpm.HasValue || criteria.MinimumEnergy.HasValue || criteria.MaximumEnergy.HasValue ||
         (criteria.Facets?.Length ?? 0) > 0);

    public static bool MatchesFacet(TrackItem track, LibraryFacet facet) => facet switch
    {
        LibraryFacet.NeedsAttention => NeedsOrganization(track) || NeedsReview(track) || IsAudioProblem(track) ||
            MatchesFacet(track, LibraryFacet.MissingArtwork),
        LibraryFacet.Review => NeedsReview(track),
        LibraryFacet.MissingGenre => string.IsNullOrWhiteSpace(track.Genre),
        LibraryFacet.MissingArtwork => track.HasEmbeddedArtwork == false && string.IsNullOrWhiteSpace(track.PendingArtworkPath),
        LibraryFacet.MissingBpm => !double.IsFinite(track.Bpm) || track.Bpm <= 0,
        LibraryFacet.MissingCues => track.CuePoints.Count == 0,
        LibraryFacet.AudioProblems => IsAudioProblem(track),
        LibraryFacet.AudioNotAnalyzed => IsAudioNotAnalyzed(track),
        LibraryFacet.VolumeNotMeasured => track.LoudnessLufs is null,
        LibraryFacet.DjVersion => IsDjVersion(track),
        LibraryFacet.PlaylistProtected => track.IsDjPlaylistReferenced,
        LibraryFacet.Duplicates => track.IsDuplicate,
        LibraryFacet.VerifiedSuggestion => track.Suggestion?.IsSafeForBatch == true,
        LibraryFacet.AiReview => track.Suggestion is { IsSafeForBatch: false },
        LibraryFacet.CleanupPending => track.RemovePromotionalMetadata,
        LibraryFacet.Ready => !NeedsOrganization(track),
        LibraryFacet.HasErrors => HasError(track),
        _ => false
    };

    // Mantida idêntica à política que existia na MainWindow para a migração gradual.
    public static bool NeedsReview(TrackItem track)
    {
        if (track.HasTextResolution) return true;
        if (track.Status.StartsWith("Campos seguros aplicados", StringComparison.OrdinalIgnoreCase) ||
            track.Status.StartsWith("Revisão automática concluída", StringComparison.OrdinalIgnoreCase) ||
            track.Status.StartsWith("Sugestão por campo aplicada", StringComparison.OrdinalIgnoreCase) ||
            track.Status.StartsWith("Sugestão aplicada", StringComparison.OrdinalIgnoreCase) ||
            track.Status.StartsWith("Tags gravadas", StringComparison.OrdinalIgnoreCase)) return false;
        if (track.HasSuggestion) return true;
        return track.Status.Contains("ambígu", StringComparison.OrdinalIgnoreCase) ||
               track.Status.Contains("revis", StringComparison.OrdinalIgnoreCase) ||
               track.Status.Contains("não identific", StringComparison.OrdinalIgnoreCase);
    }

    private static Func<TrackItem, bool> CompileSearch(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return static _ => true;
        var predicates = QueryTokens.Matches(query).Select(match => CompileToken(match.Value.Trim())).ToArray();
        return track => predicates.All(predicate => predicate(track));
    }

    private static Func<TrackItem, bool> CompileToken(string raw)
    {
        if (raw.Length > 1 && raw[0] == '"' && raw[^1] == '"')
            return CompileLiteral(raw[1..^1]);
        var token = raw;

        if (token.Equals("duplicate:true", StringComparison.OrdinalIgnoreCase)) return track => track.IsDuplicate;
        if (token.Equals("duplicate:false", StringComparison.OrdinalIgnoreCase)) return track => !track.IsDuplicate;
        if (token.Equals("protected:true", StringComparison.OrdinalIgnoreCase)) return track => track.IsCleanupProtected;
        if (token.Equals("protected:false", StringComparison.OrdinalIgnoreCase)) return track => !track.IsCleanupProtected;
        if (token.Equals("cleanup:pending", StringComparison.OrdinalIgnoreCase)) return track => track.RemovePromotionalMetadata;
        if (token.Equals("missing:genre", StringComparison.OrdinalIgnoreCase)) return track => string.IsNullOrWhiteSpace(track.Genre);
        if (token.Equals("missing:bpm", StringComparison.OrdinalIgnoreCase)) return track => MatchesFacet(track, LibraryFacet.MissingBpm);
        if (token.Equals("missing:cues", StringComparison.OrdinalIgnoreCase)) return track => track.CuePoints.Count == 0;
        if (token.Equals("missing:artwork", StringComparison.OrdinalIgnoreCase)) return track => MatchesFacet(track, LibraryFacet.MissingArtwork);
        if (token.Equals("quality:problem", StringComparison.OrdinalIgnoreCase)) return IsAudioProblem;
        if (token.Equals("quality:unknown", StringComparison.OrdinalIgnoreCase)) return IsAudioNotAnalyzed;
        if (token.Equals("ai:verified", StringComparison.OrdinalIgnoreCase)) return track => track.Suggestion?.IsSafeForBatch == true;
        if (token.Equals("ai:review", StringComparison.OrdinalIgnoreCase)) return track => track.Suggestion is { IsSafeForBatch: false };
        if (token.Equals("version:dj", StringComparison.OrdinalIgnoreCase)) return IsDjVersion;
        if (token.Equals("needs:organization", StringComparison.OrdinalIgnoreCase)) return NeedsOrganization;
        if (token.Equals("ready:true", StringComparison.OrdinalIgnoreCase)) return track => !NeedsOrganization(track);
        if (token.Equals("review:true", StringComparison.OrdinalIgnoreCase)) return NeedsReview;
        if (token.Equals("error:true", StringComparison.OrdinalIgnoreCase)) return HasError;

        var numeric = NumericToken.Match(token);
        if (numeric.Success && double.TryParse(numeric.Groups["value"].Value.Replace(',', '.'),
                NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
        {
            var op = numeric.Groups["op"].Value;
            return numeric.Groups["field"].Value.Equals("bpm", StringComparison.OrdinalIgnoreCase)
                ? track => MatchesComparison(track.Bpm, number, op)
                : track => MatchesComparison(KnownEnergy(track), number, op);
        }

        if (TryField(token, "genre", out var genre)) return track => Contains(track.Genre, genre);
        if (TryField(token, "key", out var key))
        {
            var matchesKey = CompileKey(key);
            return track => matchesKey(track.Key);
        }
        if (TryField(token, "format", out var format)) return track => MatchesFormat(track.Format, format.TrimStart('.'));
        if (TryField(token, "folder", out var folder)) return track => Contains(track.Folder, folder);
        if (TryField(token, "artist", out var artist)) return track => Contains(track.Artist, artist);
        if (TryField(token, "title", out var title)) return track => Contains(track.Title, title);
        if (TryField(token, "album", out var album)) return track => Contains(track.Album, album);
        if (TryField(token, "status", out var status)) return track => Contains(track.Status, status);

        // Qualificador desconhecido ou comparação inválida: texto literal, nunca ignore.
        return CompileLiteral(token);
    }

    private static bool TryField(string token, string field, out string value)
    {
        var prefix = field + ":";
        if (!token.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { value = ""; return false; }
        value = token[prefix.Length..].Trim('"').Trim();
        return value.Length > 0;
    }

    private static bool MatchesComparison(double actual, double expected, string op)
    {
        if (actual <= 0 || !double.IsFinite(actual)) return false;
        return op switch
        {
            ">" => actual > expected,
            ">=" => actual >= expected,
            "<" => actual < expected,
            "<=" => actual <= expected,
            _ => Math.Abs(actual - expected) < .05
        };
    }

    private static bool MatchesRange(double actual, double? minimum, double? maximum) =>
        !minimum.HasValue && !maximum.HasValue || actual > 0 && double.IsFinite(actual) &&
        (!minimum.HasValue || actual >= minimum.Value) && (!maximum.HasValue || actual <= maximum.Value);

    private static bool MatchesRange(int actual, int? minimum, int? maximum) =>
        !minimum.HasValue && !maximum.HasValue || actual > 0 &&
        (!minimum.HasValue || actual >= minimum.Value) && (!maximum.HasValue || actual <= maximum.Value);

    private static Func<string, bool> CompileKey(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return static _ => true;
        var expected = input.Trim();
        if (MusicalKeyService.TryReadStandalone(expected, out var normalized)) expected = normalized;
        var canonical = KeyTranslationService.Translate(expected, KeyFormat.Camelot);
        return actual => !string.IsNullOrWhiteSpace(actual) &&
            (string.Equals(actual.Trim(), expected, StringComparison.OrdinalIgnoreCase) ||
             canonical is not null &&
             string.Equals(KeyTranslationService.Translate(actual, KeyFormat.Camelot), canonical, StringComparison.OrdinalIgnoreCase));
    }

    private static int KnownEnergy(TrackItem track) => double.IsFinite(track.Energy) ? track.EnergyLevel : 0;

    private static bool MatchesFormat(string actual, string expected) => expected.Length == 0 ||
        string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);

    private static bool Contains(string? actual, string expected) => string.IsNullOrWhiteSpace(expected) ||
        !string.IsNullOrEmpty(actual) &&
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(actual, expected, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private static Func<TrackItem, bool> CompileLiteral(string term) => track =>
        Contains(track.Title, term) || Contains(track.Artist, term) || Contains(track.FileName, term) ||
        Contains(track.Album, term) || Contains(track.Genre, term) || Contains(track.CustomTags, term) ||
        Contains(track.Comment, term) || Contains(track.Label, term) || Contains(track.Mood, term);

    private static bool NeedsOrganization(TrackItem track) =>
        string.IsNullOrWhiteSpace(track.Artist) || string.IsNullOrWhiteSpace(track.Title) || string.IsNullOrWhiteSpace(track.Genre) ||
        HasError(track) || track.Status.Contains("ambígu", StringComparison.OrdinalIgnoreCase) ||
        track.Suggestion is { IsSafeForBatch: false } ||
        track.VersionClassification.Contains("não confirmada", StringComparison.OrdinalIgnoreCase) ||
        track.VersionClassification.Contains("independente", StringComparison.OrdinalIgnoreCase);

    private static bool IsAudioProblem(TrackItem track) =>
        track.AudioQualityState.Equals("Atenção", StringComparison.OrdinalIgnoreCase) ||
        track.AudioQualityState.Equals("Problema confirmado", StringComparison.OrdinalIgnoreCase) ||
        track.AudioQualityState.Equals(nameof(AudioQualityState.Attention), StringComparison.OrdinalIgnoreCase) ||
        track.AudioQualityState.Equals(nameof(AudioQualityState.ConfirmedProblem), StringComparison.OrdinalIgnoreCase);

    private static bool IsAudioNotAnalyzed(TrackItem track) =>
        string.IsNullOrWhiteSpace(track.AudioQualityState) ||
        track.AudioQualityState.Equals("Não analisado", StringComparison.OrdinalIgnoreCase) ||
        track.AudioQualityState.Equals("Não foi possível avaliar", StringComparison.OrdinalIgnoreCase) ||
        track.AudioQualityState.Equals(nameof(AudioQualityState.UnableToEvaluate), StringComparison.OrdinalIgnoreCase);

    private static bool IsDjVersion(TrackItem track) => track.VersionConfidence > 0 ||
        DjVersionToken.IsMatch($"{track.Title} {track.CustomTags}");

    private static bool HasError(TrackItem track) =>
        track.Status.Contains("erro", StringComparison.OrdinalIgnoreCase) ||
        track.Status.Contains("falha", StringComparison.OrdinalIgnoreCase) ||
        track.Status.Contains("não encontrad", StringComparison.OrdinalIgnoreCase) ||
        track.Status.Contains("sem permissão", StringComparison.OrdinalIgnoreCase) ||
        track.AudioQualityState.Equals(nameof(AudioQualityState.UnableToEvaluate), StringComparison.OrdinalIgnoreCase) ||
        track.AudioQualityState.Equals("Não foi possível avaliar", StringComparison.OrdinalIgnoreCase);

    private static void Validate(LibraryFilterCriteria criteria)
    {
        if (criteria.MinimumBpm is double lower && (!double.IsFinite(lower) || lower <= 0) ||
            criteria.MaximumBpm is double upper && (!double.IsFinite(upper) || upper <= 0))
            throw new ArgumentOutOfRangeException(nameof(criteria), "BPM deve ser maior que zero.");
        if (criteria.MinimumBpm > criteria.MaximumBpm)
            throw new ArgumentException("O BPM mínimo não pode ser maior que o máximo.", nameof(criteria));
        if (criteria.MinimumEnergy is < 1 or > 10 || criteria.MaximumEnergy is < 1 or > 10)
            throw new ArgumentOutOfRangeException(nameof(criteria), "Energia deve estar entre 1 e 10.");
        if (criteria.MinimumEnergy > criteria.MaximumEnergy)
            throw new ArgumentException("A energia mínima não pode ser maior que a máxima.", nameof(criteria));
    }
}
