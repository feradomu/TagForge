using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CueForge.Services;

public sealed record DjPathContext(
    string ReleaseType,
    string Status,
    string Genre,
    int Year,
    double Confidence,
    string Evidence)
{
    public bool HasEvidence => Confidence > 0;
}

/// <summary>
/// Extrai somente sinais explícitos dos nomes das pastas. O caminho nunca é
/// alterado e nenhum sinal contextual é tratado como metadado confirmado.
/// </summary>
public sealed class DjPathContextService
{
    private static readonly (Regex Pattern, string Value, double Weight)[] ReleaseTypes =
    [
        (Word("bootlegs?"), "Bootleg", .70),
        (Word("mashups?"), "Mashup", .70),
        (Word("edits?"), "Edit", .62),
        (Word("remixes?|rmx"), "Remix", .58),
        (Word("reworks?"), "Rework", .58),
        (Word("flips?"), "Flip", .58),
        (Word("vips?"), "VIP", .58),
        (Word(@"white\s*labels?"), "White Label", .66)
    ];

    private static readonly (Regex Pattern, string Value, double Weight)[] Statuses =
    [
        (Word(@"unreleased|nao\s*lancad[ao]s?"), "Unreleased", .68),
        (Word(@"promos?|record\s*pools?"), "Promo", .60),
        (Word("private|exclusiv[ao]s?"), "Private", .58),
        (Word("pre[ -]?releases?"), "Pre-release", .58)
    ];

    private static readonly (Regex Pattern, string Value, double Weight)[] Genres =
    [
        (Word(@"afro\s*house"), "Afro House", .52),
        (Word(@"tech\s*house"), "Tech House", .52),
        (Word(@"deep\s*house"), "Deep House", .52),
        (Word(@"progressive\s*house"), "Progressive House", .52),
        (Word(@"mega\s*funk"), "Mega Funk", .52),
        (Word(@"funk\s*rave"), "Funk Rave", .52),
        (Word("funk"), "Funk", .46),
        (Word("house"), "House", .46),
        (Word("techno"), "Techno", .46),
        (Word("trance"), "Trance", .46),
        (Word("reggaeton"), "Reggaeton", .46),
        (Word("guaracha"), "Guaracha", .46)
    ];

    private static readonly Regex Year = new(@"(?<!\d)(?<year>19\d{2}|20\d{2})(?!\d)", RegexOptions.Compiled);

    public DjPathContext Analyze(string filePath)
    {
        var folder = Path.GetDirectoryName(filePath);
        if (string.IsNullOrWhiteSpace(folder)) return Empty;

        var segments = folder.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Where(segment => !string.IsNullOrWhiteSpace(segment))
            .TakeLast(8)
            .Select(Normalize)
            .Where(segment => segment.Length > 0)
            .ToArray();
        if (segments.Length == 0) return Empty;

        var text = string.Join(" / ", segments);
        var release = Best(ReleaseTypes, text);
        var status = Best(Statuses, text);
        var genre = Best(Genres, text);
        var yearMatch = Year.Matches(text).LastOrDefault();
        var year = yearMatch is not null && int.TryParse(yearMatch.Groups["year"].Value, out var parsedYear) && parsedYear <= DateTime.UtcNow.Year + 1
            ? parsedYear
            : 0;

        var evidence = new List<string>();
        if (release.Value.Length > 0) evidence.Add($"pasta indica {release.Value}");
        if (status.Value.Length > 0) evidence.Add($"pasta indica {status.Value}");
        if (genre.Value.Length > 0) evidence.Add($"pasta sugere gênero {genre.Value}");
        if (year > 0) evidence.Add($"pasta contém o ano {year}");
        var confidence = new[] { release.Weight, status.Weight, genre.Weight, year > 0 ? .42 : 0 }.Max();

        return new DjPathContext(release.Value, status.Value, genre.Value, year, confidence, string.Join(" · ", evidence));
    }

    private static (string Value, double Weight) Best(
        IEnumerable<(Regex Pattern, string Value, double Weight)> entries,
        string text) => entries.FirstOrDefault(entry => entry.Pattern.IsMatch(text)) is var match && match.Pattern is not null
            ? (match.Value, match.Weight)
            : ("", 0);

    private static Regex Word(string pattern) => new($@"(?<![\p{{L}}\p{{N}}])(?:{pattern})(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string Normalize(string value)
    {
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var result = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                result.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        return Regex.Replace(result.ToString(), @"\s+", " ").Trim();
    }

    private static DjPathContext Empty { get; } = new("", "", "", 0, 0, "");
}
