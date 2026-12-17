using System.Buffers;
using System.IO;
using System.Text.RegularExpressions;
using CueForge.Models;

namespace CueForge.Services;

public static class FileNamingService
{
    private static readonly Regex VersionLabel = new(@"\b(Unofficial\s+Remix|Unauthorized\s+Remix|Private\s+Remix|Bootleg\s+(?:Remix|Edit|Mix)|Mashup\s+Bootleg|White\s+Label|Clean\s+Radio\s+Edit|Dirty\s+Radio\s+Edit|Radio\s+(?:Edit|Mix|Version)|Ext(?:ended)?(?:\s+(?:Mix|Version|Remix))?|Original(?:\s+(?:Mix|Version))?|Club(?:\s+(?:Vocal|Dub|Edit))?\s+Mix|Vocal\s+Mix|Dub(?:strumental)?\s+Mix|Instrumental(?:\s+(?:Mix|Remix))?|(?:Bonus\s+)?Beats?\s+Mix|Main\s+Mix|Keyapella|A\s*Cap+pella|Acapella|DJ\s+(?:Intro|Edit|Tool|Friendly\s+Mix)|(?:Hype|Scratch|Drum)\s+Intro|Intro(?:\s+Edit)?|Outro|Quick\s+Hit|Short\s+Edit|Transition(?:\s+(?:Edit|Tool))?|Party\s+Break|Festival\s+(?:Mix|Edit)|Redrum(?:\s+Intro)?|Live|Ao\s+Vivo|Demo|Promo|Unreleased|Remaster(?:ed)?|Remix|Rmx|Edit|Bootleg|Mashup|Rework|Flip|VIP)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // Micro-opt: regex estáticos — evita recompilar a cada BuildTitle/Normalize (hot path por faixa).
    private static readonly Regex BpmMarker = new(@"\b\d{2,3}(?:[.,]\d+)?\s*BPM\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ContentFlagRx = new(@"\b(clean|explicit|dirty)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ContentFlagStripRx = new(@"(?:^|\s*[·,;]\s*)\b(?:clean|explicit|dirty)\b(?=\s*[·,;]|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex BootlegNormalizeRx = new(@"\(\s*([^)]*?)\bBootleg\s+(?:Remix|Edit|Mix)\b([^)]*?)\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MashupBootlegNormalizeRx = new(@"\(\s*([^)]*?)\bMashup\s+Bootleg\b([^)]*?)\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ParenGroupRx = new(@"\((?<content>[^()]*)\)", RegexOptions.Compiled);
    private static readonly Regex ParenOrBracketRx = new(@"\((?<content>[^()]*)\)|\[(?<content>[^\[\]]*)\]", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRx = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex MultiSpaceRx = new(@"\s{2,}", RegexOptions.Compiled);
    private static readonly char[] VersionSplitChars = ['·', ',', ';'];
    // Micro-opt: lookup O(1) sem Regex (evita GetInvalidFileNameChars()+Escape por arquivo).
    // Inclui controles 0-31 + inválidos do Path.
    private static readonly bool[] InvalidFileNameLookup = BuildInvalidLookup();
    private static bool[] BuildInvalidLookup()
    {
        var lookup = new bool[65536];
        foreach (var c in Path.GetInvalidFileNameChars()) lookup[c] = true;
        for (var c = 0; c < 32; c++) lookup[c] = true;
        return lookup;
    }
    private static bool IsInvalidFileNameChar(char c) => c < InvalidFileNameLookup.Length && InvalidFileNameLookup[c];

    public static string BuildFileName(TrackItem track, bool includeBpm = false)
    {
        var extension = Path.GetExtension(track.FilePath);
        var title = BuildTitle(track);
        var artist = NormalizeText(DjFilenameNoise.RemoveSourceAnnotations(MusicalKeyService.RemoveAnnotations(track.Artist)));
        var baseName = Join(CreditDeduplication.Names(artist), title);
        if (includeBpm && track.Bpm > 0 && !BpmMarker.IsMatch(baseName)) baseName += $" [{track.Bpm:0.#} BPM]";
        var safeName = SanitizeFileName(baseName);
        if (string.IsNullOrWhiteSpace(safeName)) safeName = SanitizeFileName(Path.GetFileNameWithoutExtension(track.FilePath));
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "Faixa";
        const int maximumStemLength = 180;
        if (safeName.Length > maximumStemLength) safeName = safeName[..maximumStemLength].TrimEnd(' ', '.');
        return safeName + extension;
    }

    /// <summary>Versões de DJ pertencem ao título; comentário continua separado.</summary>
    public static string BuildTitle(TrackItem track)
    {
        // Também limpa títulos gravados por versões antigas do parser, para que
        // uma renomeação posterior repare arquivos já contaminados pelo pool.
        var title = NormalizeTitleAnnotations(track.Title);
        var contentFlag = ContentFlagRx.Match(track.CustomTags ?? "").Value;
        var versionSource = ContentFlagStripRx.Replace(track.CustomTags ?? "", "")
            .Trim(' ', '·', ',', ';');
        var version = BuildVersion(versionSource);
        if (!string.IsNullOrWhiteSpace(version) && !ContainsEquivalentVersion(title, versionSource))
            title = $"{title} ({version})";
        title = NormalizeTitleAnnotations(title);
        if (!string.IsNullOrWhiteSpace(contentFlag))
        {
            var displayFlag = contentFlag.Equals("clean", StringComparison.OrdinalIgnoreCase) ? "Clean" : "Explicit";
            if (!title.Contains($"[{displayFlag}]", StringComparison.OrdinalIgnoreCase)) title += $" [{displayFlag}]";
        }
        return title;
    }

    /// <summary>
    /// Limpa anotações técnicas e reduz versões repetidas sem retirar a identidade
    /// musical. Ex.: "Cavalinho (Remix) (Remix)" vira "Cavalinho (Remix)".
    /// </summary>
    public static string NormalizeTitleAnnotations(string title)
    {
        var normalized = NormalizeText(DjFilenameNoise.RemoveSourceAnnotations(MusicalKeyService.RemoveAnnotations(title)));
        // Open format: single bootleg with redundância "Bootleg Remix/Edit/Mix" -> canoniza para Bootleg
        normalized = BootlegNormalizeRx.Replace(normalized, m =>
        {
            var inner = m.Groups[1].Value + "Bootleg" + m.Groups[2].Value;
            inner = MultiSpaceRx.Replace(inner, " ").Trim();
            return $"({inner})";
        });
        normalized = MashupBootlegNormalizeRx.Replace(normalized, m =>
        {
            var inner = m.Groups[1].Value + "Mashup" + m.Groups[2].Value;
            inner = MultiSpaceRx.Replace(inner, " ").Trim();
            return $"({inner})";
        });
        normalized = CreditDeduplication.Title(normalized);
        return CreditDeduplication.Title(ConsolidateVersionGroups(RemoveExactDuplicateGroups(normalized)));
    }

    private static string ConsolidateVersionGroups(string title)
    {
        var groups = ParenGroupRx.Matches(title)
            .Cast<Match>()
            .Where(match => VersionLabel.IsMatch(match.Groups["content"].Value))
            .ToArray();
        if (groups.Length < 2) return title;

        var descriptors = groups
            .Select(match => NormalizeText(VersionLabel.Replace(match.Groups["content"].Value, "").Trim(' ', '-', '·', ',', ';')))
            .Where(value => value.Length > 0)
            .GroupBy(CreditDeduplication.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
        // Different creators may have overlapping names. Keep each version attached to its credit.
        if (descriptors.Count > 1) return title;

        var versions = groups
            .SelectMany(match => VersionLabel.Matches(match.Groups["content"].Value).Cast<Match>())
            .GroupBy(match => CanonicalVersionToken(match.Value), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First().Value)
            .ToArray();
        var combined = NormalizeText(string.Join(" ", descriptors.Concat(versions)));
        if (combined.Length == 0) return title;

        for (var index = groups.Length - 1; index >= 0; index--)
            title = title.Remove(groups[index].Index, groups[index].Length);
        return $"{NormalizeText(title)} ({combined})";
    }

    private static string RemoveExactDuplicateGroups(string title)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return NormalizeText(ParenOrBracketRx.Replace(title, match =>
        {
            var identity = CreditDeduplication.Key(match.Groups["content"].Value);
            if (identity.Length == 0 || seen.Add(identity)) return match.Value;
            return "";
        }));
    }

    private static bool ContainsEquivalentVersion(string title, string versionSource)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(versionSource)) return false;
        var expected = VersionLabel.Matches(versionSource)
            .Select(match => CanonicalVersionToken(match.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (expected.Count == 0) return false;

        var present = ParenGroupRx.Matches(title)
            .Cast<Match>()
            .SelectMany(group => VersionLabel.Matches(group.Groups["content"].Value).Cast<Match>())
            .Select(match => CanonicalVersionToken(match.Value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return expected.IsSubsetOf(present);
    }

    private static string CanonicalVersionToken(string value)
    {
        var normalized = WhitespaceRx.Replace(value.Trim().ToLowerInvariant(), " ");
        return normalized switch
        {
            "rmx" => "remix",
            "extended mix" or "extended version" or "ext" => "extended",
            "intro edit" => "intro",
            "a cappella" => "acapella",
            "bootleg remix" or "bootleg edit" or "bootleg mix" or "mashup bootleg" => "bootleg",
            "vip" => "vip",
            _ => normalized
        };
    }

    private static string BuildVersion(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !VersionLabel.IsMatch(value)) return "";
        // Open format: Bootleg domina sobre Remix/ VIP sobre Edit — evita "Bootleg Remix" redundante
        var rawLabels = value.Split(VersionSplitChars, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(MusicalKeyService.RemoveAnnotations)
            .Where(label => !string.IsNullOrWhiteSpace(label))
            .GroupBy(label => EntityLexiconService.Normalize(label.Trim(' ', '(', ')', '[', ']')),
                StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToArray();
        // Canoniza Bootleg Remix/Edit → Bootleg para open format
        var labels = rawLabels.Select(l =>
        {
            var n = EntityLexiconService.Normalize(l);
            return n == "bootleg remix" || n == "bootleg edit" || n == "bootleg mix" || n == "mashup bootleg" ? "Bootleg" : l;
        }).GroupBy(EntityLexiconService.Normalize, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToArray();

        if (labels.Any(l => l.Equals("Bootleg", StringComparison.OrdinalIgnoreCase)))
        {
            // Mantém Bootleg + remixer se houver, remove Remix genérico redundante
            var withoutRemix = labels.Where(l => !l.Equals("Remix", StringComparison.OrdinalIgnoreCase) || labels.Length == 1).ToArray();
            if (withoutRemix.Any(l => l.Equals("Bootleg", StringComparison.OrdinalIgnoreCase))) labels = withoutRemix;
        }
        var hasClub = labels.Any(label => label.Equals("club", StringComparison.OrdinalIgnoreCase) || label.Contains("club mix", StringComparison.OrdinalIgnoreCase));
        var hasVocal = labels.Any(label => label.Equals("vocal", StringComparison.OrdinalIgnoreCase) || label.Contains("vocal mix", StringComparison.OrdinalIgnoreCase));
        if (!hasClub && !hasVocal) return string.Join(" ", labels);

        var mix = (hasClub ? "Club " : "") + (hasVocal ? "Vocal " : "") + "Mix";
        var remaining = labels.Where(label =>
            !label.Equals("club", StringComparison.OrdinalIgnoreCase) &&
            !label.Equals("vocal", StringComparison.OrdinalIgnoreCase) &&
            !label.Contains("club mix", StringComparison.OrdinalIgnoreCase) &&
            !label.Contains("vocal mix", StringComparison.OrdinalIgnoreCase));
        return string.Join(" ", remaining.Append(mix));
    }

    private static string Join(string artist, string title) => string.IsNullOrWhiteSpace(artist) ? title : string.IsNullOrWhiteSpace(title) ? artist : $"{artist} - {title}";
    private static string NormalizeText(string value) => string.IsNullOrEmpty(value) ? "" : WhitespaceRx.Replace(value, " ").Trim();
    private static string SanitizeFileName(string value)
    {
        // Micro-opt: single-pass sem Regex. Evita GetInvalidFileNameChars()+Escape+2x Regex por arquivo.
        // Comportamento preservado: remove inválidos, colapsa whitespace em 1 espaço, Trim() + Trim('.').
        if (string.IsNullOrEmpty(value)) return "";
        var span = value.AsSpan();
        var rented = System.Buffers.ArrayPool<char>.Shared.Rent(Math.Max(16, span.Length));
        try
        {
            var w = 0;
            var lastWasSpace = true; // trim leading whitespace (Trim())
            foreach (var c in span)
            {
                if (IsInvalidFileNameChar(c)) continue;
                if (char.IsWhiteSpace(c)) { if (!lastWasSpace) rented[w++] = ' '; lastWasSpace = true; }
                else { rented[w++] = c; lastWasSpace = false; }
            }
            // Trim() trailing whitespace + Trim('.') ambas as pontas (original fazia Trim().Trim('.')).
            var start = 0;
            while (start < w && (rented[start] == ' ' || rented[start] == '.')) start++;
            while (w > start && (rented[w - 1] == ' ' || rented[w - 1] == '.')) w--;
            return new string(rented, start, w - start);
        }
        finally { System.Buffers.ArrayPool<char>.Shared.Return(rented); }
    }
}
