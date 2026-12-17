using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using CueForge.Models;

namespace CueForge.Services;

public sealed class BatchFilenameParser
{
    private readonly DjPathContextService _pathContext = new();
    private static readonly Regex LeadingNumber = new(@"^(?:\s*\d{1,4}\s*(?:[.\-_)]+\s*|\s+))+", RegexOptions.Compiled);
    private static readonly Regex Separator = new(@"\s+(?:-|\u2013|\u2014|_)+\s+", RegexOptions.Compiled);
    private static readonly Regex EndGroup = new(@"\s*(?<open>[\[(])(?<content>[^\]\)]+)[\])]\s*$", RegexOptions.Compiled);
    // Micro-opt: regex estáticos p/ hot path por arquivo (evita recompilar Regex.IsMatch/Replace inline).
    private static readonly Regex LeadingDash = new(@"^\s*[-–—]+\s*", RegexOptions.Compiled);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex AgroRemixWord = new("agroremix", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ExclusiveWord = new("exclusiv[ao]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex BootlegWord = new("bootleg", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RemixOrRmxWord = new(@"\b(?:remix|rmx)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex NameReleaseTypeRx = new(@"^(?:Bootleg|Mashup|Edit|Remix|Rework|Flip|VIP|White Label)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RemixWordAnywhere = new(@"\bRemix\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex BootlegCompoundRx = new(@"^Bootleg\s+(?:Remix|Edit|Mix)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex GenericMixPrefixRx = new(@"^(?:clean|dirty|original|extended|club|vocal|dub|instrumental|main|radio|dj|intro|festival|bonus|beats?)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DjPrefixRx = new(@"^\s*DJ\s+[^-]{2,}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex VersionWithModifierRx = new(@"\b(?:remix|rmx|edit|rework|flip|bootleg|mashup|vip)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DjWordRx = new(@"\bDJ\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex KbpsRx = new(@"^\d+\s*kbps$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex BpmRx = new(@"^\d{2,3}\s*bpm$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex McWordRx = new(@"\bmc\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DjWordLowerRx = new(@"\bdj\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AgroRemixOrExclusiveStrip = new("agroremix|exclusiv[ao]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly System.Globalization.TextInfo PtBrTextInfo = CultureInfo.GetCultureInfo("pt-BR").TextInfo;

    // These labels are common release/DJ labels.  The list is deliberately restrictive:
    // genre words by themselves never turn an unknown filename into a remix.
    private static readonly Regex Version = new(@"\b(?<version>Unofficial\s+Remix|Unauthorized\s+Remix|Private\s+Remix|White\s+Label|Clean\s+Radio\s+Edit|Dirty\s+Radio\s+Edit|Radio\s+(?:Edit|Mix|Version)|Ext(?:ended)?(?:\s+(?:Mix|Version|Remix))?|Original(?:\s+(?:Mix|Version))?|Club(?:\s+(?:Vocal|Dub|Edit))?\s+Mix|Vocal\s+Mix|Dub(?:strumental)?\s+Mix|Instrumental(?:\s+(?:Mix|Remix))?|(?:Bonus\s+)?Beats?\s+Mix|Main\s+Mix|Keyapella|A\s*Cap+pella|Acapella|Clean|Dirty|Explicit|DJ\s+(?:Intro|Edit|Tool|Friendly\s+Mix)|(?:Hype|Scratch|Drum)\s+Intro|Intro(?:\s+Edit)?|Outro|Quick\s+Hit|Short\s+Edit|Transition(?:\s+(?:Edit|Tool))?|Party\s+Break|Festival\s+(?:Mix|Edit)|Redrum(?:\s+Intro)?|Live|Ao\s+Vivo|Demo|Promo|Unreleased|Remaster(?:ed)?|Remix|Rmx|Edit|Bootleg|Mashup|Rework|Flip|VIP)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Genres = new(@"\b(?<genre>Funk\s+Rave|Funk\s+Melody|Funk\s+Mandel[aã]o|Tamborz[aã]o|Mega\s+Funk|Afro\s+House|Afrobeat[s]?|Latin\s+House|Tech\s+House|Deep\s+House|Progressive\s+House|Bass\s+House|Future\s+House|Slap\s*House|Brazilian\s+Funk|Jersey\s+Club|Jersey|Phonk|Trap|Drill|Dubstep|Hardstyle|Psy\s*Trance|House|Techno|Trance|Drum\s*(?:&|and|n)\s*Bass|Drum\s+and\s+Bass|Jungle|Dancehall|Reggaeton|Moombahton|Guaracha|Funk|Pagode|Arrocha|Sertanejo|Piseiro|Forr[oó]|Brega|Rave)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Feat = new(@"\s+(?:feat(?:uring)?\.?|ft\.?)\s+(?<value>.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Vs = new(@"^(?<left>.+?)\s+(?:vs\.?|versus)\s+(?<right>.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Status = new(@"\b(?<status>Unreleased|Promo|Private|White\s+Label|Pre[ -]?Release|Free\s+Download|Free)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex StandaloneYear = new(@"^(?<year>19\d{2}|20\d{2})$", RegexOptions.Compiled);
    private static readonly Regex FourPartMashup = new(@"^(?<artist1>.+?)\s+-\s+(?<title1>.+?)\s+(?:vs\.?|versus)\s+(?<artist2>.+?)\s+-\s+(?<title2>.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private const string CreatorCapableVersion = @"(?:unofficial\s+remix|unauthorized\s+remix|private\s+remix|bootleg\s+(?:remix|edit|mix)|mashup\s+bootleg|white\s+label|clean\s+radio\s+edit|dirty\s+radio\s+edit|radio\s+(?:edit|mix|version)|ext(?:ended)?(?:\s+(?:mix|version|remix))?|original(?:\s+(?:mix|version))?|club(?:\s+(?:vocal|dub|edit))?\s+mix|vocal\s+mix|dub(?:strumental)?\s+mix|instrumental(?:\s+(?:mix|remix))?|main\s+mix|dj\s+(?:intro|edit|tool|friendly\s+mix)|intro(?:\s+edit)?|transition(?:\s+(?:edit|tool))?|festival\s+(?:mix|edit)|redrum(?:\s+intro)?|remix|rmx|bootleg|mashup|edit|rework|flip|vip)";
    private static readonly Regex VersionByCreator = new($@"^(?<version>{CreatorCapableVersion})\s+(?:by|por)\s+(?<remixer>.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex VersionBeforeCreator = new($@"^(?<version>{CreatorCapableVersion})\s+(?<remixer>.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public IReadOnlyDictionary<string, ParsedMetadata> Parse(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        // Folder scans and Rekordbox XML imports may reference the same physical
        // track more than once. Parse it once and reuse the result for every row.
        // Micro-opt: capacity inicial evita rehash em pastas grandes.
        var capacity = paths is ICollection<string> c ? c.Count : 1024;
        var parsed = new Dictionary<string, ParsedMetadata>(capacity, StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || parsed.ContainsKey(path)) continue;
            parsed[path] = ParsePath(path);
        }

        return parsed;
    }

    public ParsedMetadata ParsePath(string path) => ParseOne(Path.GetFileNameWithoutExtension(path), _pathContext.Analyze(path));

    private static ParsedMetadata ParseOne(string raw, DjPathContext pathContext)
    {
        var original = Normalize(raw);
        var working = LeadingNumber.Replace(original, "");
        working = LeadingDash.Replace(working, "");
        working = MusicalKeyService.RemoveAnnotations(working, out var detectedKey);
        var groups = new List<(string Content, bool Bracket)>(4);
        while (EndGroup.Match(working) is { Success: true } group)
        {
            groups.Insert(0, (Normalize(group.Groups["content"].Value), group.Groups["open"].Value == "["));
            working = working[..group.Index].Trim();
        }
        // Rótulos como [E-MUSICBR big Pack Tech House] vêm da origem do
        // download; "Tech House" dentro deles não deve contaminar o título.
        groups.RemoveAll(group => DjFilenameNoise.IsSourceAnnotation(group.Content));

        // Alguns pools brasileiros usam “(estilo) [produtor]”, por exemplo
        // “(Tamborzão) [G-Meos]”. Nesse padrão o bloco quadrado não é fonte:
        // ele identifica quem fez a versão, e o estilo qualifica o Remix.
        var inferredStyleRemixer = "";
        var inferredStyleVersion = "";
        for (var index = 0; index + 1 < groups.Count; index++)
        {
            var style = groups[index];
            var creator = groups[index + 1];
            var genreMatch = Genres.Match(style.Content);
            var pureGenre = !style.Bracket && genreMatch.Success &&
                            Genres.Replace(style.Content, "").Trim(' ', '+', '-', '_').Length == 0;
            if (!pureGenre) continue;
            inferredStyleVersion = $"{Display(genreMatch.Groups["genre"].Value)} Remix";
            if (creator.Bracket && IsLikelyVersionCreator(creator.Content))
                inferredStyleRemixer = NormalizeArtist(creator.Content);
            break;
        }
        if (string.IsNullOrWhiteSpace(inferredStyleVersion))
        {
            var loneStyle = groups.FirstOrDefault(group => !group.Bracket &&
                Genres.IsMatch(group.Content) && Genres.Replace(group.Content, "").Trim(' ', '+', '-', '_').Length == 0);
            if (!string.IsNullOrWhiteSpace(loneStyle.Content))
            {
                var genre = Genres.Match(loneStyle.Content).Groups["genre"].Value;
                inferredStyleVersion = $"{Display(genre)} Remix";
            }
        }

        var mashup = FourPartMashup.Match(working);
        var parts = Separator.Split(working, 2).Select(value => value.Trim()).Where(value => value.Length > 0).ToArray();
        var titleThenVersion = !mashup.Success && parts.Length == 2 && IsVersionWithRemixer(parts[1]);
        var artist = mashup.Success ? NormalizeArtist(mashup.Groups["artist1"].Value) : parts.Length == 2 && !titleThenVersion ? NormalizeArtist(parts[0]) : "";
        var title = mashup.Success ? Normalize(mashup.Groups["title1"].Value) : parts.Length == 2 ? parts[titleThenVersion ? 0 : 1] : working;
        if (titleThenVersion) groups.Insert(0, (parts[1], false));
        var mashupTitle = mashup.Success ? Normalize(mashup.Groups["title2"].Value) : "";
        var trailingDashVersion = TryExtractTrailingDashVersion(ref title, groups);
        var featuring = "";
        var vs = mashup.Success ? NormalizeArtist(mashup.Groups["artist2"].Value) : "";
        if (Feat.Match(artist) is { Success: true } feat)
        {
            featuring = feat.Groups["value"].Value.Trim();
            artist = artist[..feat.Index].Trim();
        }
        if (Feat.Match(title) is { Success: true } titleFeat)
        {
            featuring = titleFeat.Groups["value"].Value.Trim();
            title = title[..titleFeat.Index].Trim();
        }
        if (Vs.Match(artist) is { Success: true } versus)
        {
            artist = NormalizeArtist(versus.Groups["left"].Value);
            vs = NormalizeArtist(versus.Groups["right"].Value);
        }
        if (!mashup.Success && Vs.Match(title) is { Success: true } titleVersus)
        {
            title = Normalize(titleVersus.Groups["left"].Value);
            mashupTitle = Normalize(titleVersus.Groups["right"].Value);
        }

        var remixer = inferredStyleRemixer;
        var versions = new List<string>();
        var genres = new List<string>();
        var comments = new List<string>();
        var statuses = new List<string>();
        var detectedYear = 0;
        var bootleg = false;
        var exclusive = false;
        if (!string.IsNullOrWhiteSpace(inferredStyleVersion)) AddUnique(versions, inferredStyleVersion);

        foreach (var (content, bracket) in groups)
        {
            var text = content;
            if (MusicalKeyService.TryReadStandalone(text, out var groupedKey))
            {
                if (string.IsNullOrWhiteSpace(detectedKey)) detectedKey = groupedKey;
                continue;
            }
            if (text.Contains("agroremix", StringComparison.OrdinalIgnoreCase))
            {
                remixer = "Agro";
                AddUnique(versions, "Remix");
                text = AgroRemixWord.Replace(text, "");
            }
            if (ExclusiveWord.IsMatch(text))
            {
                exclusive = true;
                text = ExclusiveWord.Replace(text, "");
            }
            if (BootlegWord.IsMatch(text)) bootleg = true;
            foreach (Match match in Status.Matches(text)) AddUnique(statuses, Display(match.Groups["status"].Value));
            if (StandaloneYear.Match(text) is { Success: true } yearMatch &&
                int.TryParse(yearMatch.Groups["year"].Value, out var year) && year <= DateTime.UtcNow.Year + 1)
            {
                detectedYear = year;
                continue;
            }

            var versionBy = VersionByCreator.Match(text);
            if (versionBy.Success)
            {
                remixer = NormalizeArtist(versionBy.Groups["remixer"].Value.Trim());
                AddUnique(versions, Display(versionBy.Groups["version"].Value));
                text = text.Remove(versionBy.Index, versionBy.Length).Trim();
            }
            else
            {
                // Record pools also use "Remix DJ Name" in addition to the more
                // usual "DJ Name Remix" and "Remix by DJ Name" forms.
                var versionFirst = VersionBeforeCreator.Match(text);
                if (versionFirst.Success)
                {
                    var candidate = versionFirst.Groups["remixer"].Value.Trim();
                    if (candidate.Length > 1 && !Version.IsMatch(candidate) &&
                        !Genres.IsMatch(candidate) && !StandaloneYear.IsMatch(candidate))
                    {
                        remixer = NormalizeArtist(candidate);
                        AddUnique(versions, Display(versionFirst.Groups["version"].Value));
                        text = "";
                    }
                }
            }

            foreach (Match match in Genres.Matches(text)) AddUnique(genres, Display(match.Groups["genre"].Value));
            var genreQualifiedRemix = Genres.Match(text) is { Success: true } styleGenre &&
                                      RemixOrRmxWord.IsMatch(text)
                ? $"{Display(styleGenre.Groups["genre"].Value)} Remix"
                : "";
            if (!string.IsNullOrWhiteSpace(genreQualifiedRemix)) AddUnique(versions, genreQualifiedRemix);
            foreach (Match match in Version.Matches(text))
            {
                var label = Display(match.Groups["version"].Value);
                if (!string.IsNullOrWhiteSpace(genreQualifiedRemix) && label.Equals("Remix", StringComparison.OrdinalIgnoreCase)) continue;
                AddUnique(versions, label);
            }

            var firstVersion = Version.Match(text);
            if (firstVersion.Success && string.IsNullOrWhiteSpace(remixer))
            {
                var candidate = Genres.Replace(text[..firstVersion.Index], "").Trim(' ', '+', '-', '_');
                if (candidate.Length > 1 && !IsGenericMixPrefix(candidate) && !Genres.IsMatch(candidate)) remixer = NormalizeArtist(candidate);
            }

            var recognized = Genres.Replace(Version.Replace(AgroRemixOrExclusiveStrip.Replace(text, ""), ""), "").Trim(' ', '+', '-', '_');
            if (bracket && recognized.Length > 0 &&
                !recognized.Equals(inferredStyleRemixer, StringComparison.OrdinalIgnoreCase)) AddUnique(comments, recognized);
        }

        if (bootleg)
        {
            // Open format: "Bootleg Remix" / "Bootleg Edit" / "Free Bootleg" → canônico é só Bootleg
            versions.RemoveAll(v => v.Equals("Remix", StringComparison.OrdinalIgnoreCase) && versions.Any(x => x.Equals("Bootleg", StringComparison.OrdinalIgnoreCase)));
            versions.RemoveAll(v => BootlegCompoundRx.IsMatch(v));
            AddUnique(versions, "Bootleg");
        }

        // Padrão comum de DJ pool: "DJ Fulano - Música (House Remix)".
        // O primeiro bloco é o autor da versão, não o artista original. Ao
        // deixá-lo fora de ARTIST a busca consulta a música-base e pode trazer
        // o artista oficial; o nome do DJ continua protegido no título final.
        var leadingDjIsRemixer = IsLikelyLeadingDjRemixer(artist, groups, versions);
        if (leadingDjIsRemixer)
        {
            remixer = artist;
            artist = "";
        }
        var isMashup = mashup.Success || !string.IsNullOrWhiteSpace(mashupTitle) || versions.Contains("Mashup", StringComparer.OrdinalIgnoreCase);
        if (isMashup) AddUnique(versions, "Mashup");
        if (exclusive) AddUnique(comments, "Exclusiva");
        // Deduplica: se tem Mashup + Bootleg, mantém ambos mas evita "Mashup Bootleg" redundante
        if (versions.Contains("Mashup", StringComparer.OrdinalIgnoreCase) && versions.Contains("Bootleg", StringComparer.OrdinalIgnoreCase))
            versions.RemoveAll(v => v.Equals("Mashup Bootleg", StringComparison.OrdinalIgnoreCase) || v.Equals("Bootleg Mashup", StringComparison.OrdinalIgnoreCase));

        var nameReleaseType = versions.FirstOrDefault(value => NameReleaseTypeRx.IsMatch(value)) ?? "";
        if (nameReleaseType.Length == 0 && versions.Any(value => RemixWordAnywhere.IsMatch(value)))
            nameReleaseType = "Remix";
        var releaseType = nameReleaseType.Length > 0 ? nameReleaseType : pathContext.ReleaseType;
        var releaseStatus = statuses.FirstOrDefault() ?? pathContext.Status;
        var genreFromPath = genres.Count == 0 ? pathContext.Genre : "";
        if (genreFromPath.Length > 0) AddUnique(genres, genreFromPath);
        if (detectedYear == 0) detectedYear = pathContext.Year;
        var contextAgreement = nameReleaseType.Length > 0 && pathContext.ReleaseType.Equals(nameReleaseType, StringComparison.OrdinalIgnoreCase);
        var contextConfidence = pathContext.Confidence <= 0 ? 0 : Math.Min(.96, pathContext.Confidence + (contextAgreement ? .25 : 0));

        var titleSuffix = groups
            .Where(group => ShouldKeepInTitle(group.Content, group.Bracket))
            .Select(group => leadingDjIsRemixer && Version.IsMatch(group.Content) &&
                             !group.Content.Contains(remixer, StringComparison.OrdinalIgnoreCase)
                ? $"({remixer} {group.Content})"
                : $"({group.Content})").ToList();
        if (!string.IsNullOrWhiteSpace(inferredStyleVersion))
            titleSuffix.Add(string.IsNullOrWhiteSpace(inferredStyleRemixer)
                ? $"({inferredStyleVersion})"
                : $"({inferredStyleRemixer} {inferredStyleVersion})");
        // Open format mashup: preserve "Title vs Title2" e "Artist vs Artist2" no título final
        var mashupTitleSuffix = "";
        if (isMashup && !string.IsNullOrWhiteSpace(mashupTitle))
        {
            // Se título já contém vs, não duplica; senão, adiciona " vs. MashupTitle"
            if (!title.Contains(" vs", StringComparison.OrdinalIgnoreCase) && !title.Contains(" vs.", StringComparison.OrdinalIgnoreCase))
                mashupTitleSuffix = $" vs. {mashupTitle}";
        }
        // O próprio resultado do parser já precisa estar pronto para a ficha.
        // Assim, arquivos de pools com "(Remix)" repetido não contaminam as tags
        // nem dependem da etapa posterior de renomeação para serem reparados.
        var baseTitleForVersion = title + mashupTitleSuffix;
        var titleWithVersion = FileNamingService.NormalizeTitleAnnotations(
            string.Join(" ", new[] { baseTitleForVersion }.Concat(titleSuffix)).Trim());

        // Open format: para mashup, artista deve incluir vs para não perder segunda identidade
        var finalArtist = artist;
        if (isMashup && !string.IsNullOrWhiteSpace(vs) && !finalArtist.Contains(" vs", StringComparison.OrdinalIgnoreCase))
            finalArtist = $"{finalArtist} vs. {vs}";

        return new ParsedMetadata
        {
            Artist = CreditDeduplication.Names(finalArtist),
            Title = titleWithVersion,
            LookupTitle = title,
            Featuring = featuring,
            VsArtist = vs,
            MashupTitle = mashupTitle,
            Remixer = CreditDeduplication.Names(remixer),
            Version = string.Join(" · ", versions),
            ReleaseType = releaseType,
            ReleaseStatus = releaseStatus,
            Year = detectedYear,
            ContextEvidence = pathContext.Evidence,
            ContextConfidence = contextConfidence,
            Key = detectedKey,
            GenreTag = string.Join(" + ", genres),
            Comment = string.Join(" · ", comments),
            IsBootleg = bootleg,
            IsMashup = isMashup,
            IsExclusive = exclusive,
            Confidence = parts.Length == 2 ? (trailingDashVersion || titleThenVersion || leadingDjIsRemixer ? .95 : .91) : .55,
            Pattern = trailingDashVersion
                ? "artista - título - remixer/versão"
                : leadingDjIsRemixer ? "DJ/remixer - título (artista original a localizar)"
                : titleThenVersion ? "título - versão/remixer (artista a localizar)"
                : original != working ? "prefixo/versão interpretados" : parts.Length == 2 ? "artista - título" : "título para revisar"
        };
    }

    /// <summary>
    /// Interpreta somente um bloco final que contenha uma versão DJ conhecida.
    /// Assim, "Artista - Música - DJ Fulano Remix" é normalizado, enquanto
    /// finais ambíguos como "- 2026", "- Funk" ou "- Parte 2" permanecem no título.
    /// </summary>
    private static bool TryExtractTrailingDashVersion(ref string title, List<(string Content, bool Bracket)> groups)
    {
        var titleParts = Separator.Split(title)
            .Select(value => value.Trim())
            .Where(value => value.Length > 0)
            .ToArray();
        if (titleParts.Length < 2) return false;

        var suffix = titleParts[^1];
        var version = Version.Match(suffix);
        if (!version.Success || version.Index + version.Length != suffix.Length) return false;

        var possibleRemixer = suffix[..version.Index].Trim(' ', '+', '-', '_');
        if (possibleRemixer.Length > 0 &&
            (possibleRemixer.Length < 2 || IsGenericMixPrefix(possibleRemixer) || Genres.IsMatch(possibleRemixer)))
            return false;

        title = string.Join(" - ", titleParts[..^1]);
        groups.Insert(0, (suffix, false));
        return true;
    }

    // O título recebe somente a versão/remix que faz parte da identificação musical.
    // Gênero, tom, notas e qualquer comentário permanecem nos seus próprios campos.
    private static bool ShouldKeepInTitle(string content, bool bracket) =>
        Version.IsMatch(content) || content.Contains("agroremix", StringComparison.OrdinalIgnoreCase);

    private static bool IsGenericMixPrefix(string value) => GenericMixPrefixRx.IsMatch(value);
    private static bool IsLikelyLeadingDjRemixer(string artist, IEnumerable<(string Content, bool Bracket)> groups, IEnumerable<string> versions)
    {
        if (!DjPrefixRx.IsMatch(artist ?? "")) return false;
        // "DJ Khaled - Música (Remix)" permanece artista principal: Remix genérico
        // não prova autoria da versão. O modo especial é reservado a algo como
        // "DJ X - Música (House Remix)", onde o estilo declarado indica um edit de DJ.
        var hasStyleQualifiedRemix = groups.Any(group =>
            Genres.IsMatch(group.Content) && VersionWithModifierRx.IsMatch(group.Content) &&
            !DjWordRx.IsMatch(group.Content));
        return hasStyleQualifiedRemix && versions.Any(version =>
            VersionWithModifierRx.IsMatch(version));
    }
    private static bool IsLikelyVersionCreator(string value) =>
        value.Trim().Length is >= 2 and <= 80 &&
        !Version.IsMatch(value) && !Genres.IsMatch(value) && !Status.IsMatch(value) &&
        !StandaloneYear.IsMatch(value) && !value.Contains("www.", StringComparison.OrdinalIgnoreCase) &&
        !value.Contains("http", StringComparison.OrdinalIgnoreCase) &&
        !KbpsRx.IsMatch(value) &&
        !BpmRx.IsMatch(value);
    private static bool IsVersionWithRemixer(string value)
    {
        var match = VersionByCreator.Match(value);
        if (!match.Success) match = VersionBeforeCreator.Match(value);
        return match.Success && match.Groups["remixer"].Value.Trim().Length > 1;
    }
    private static void AddUnique(List<string> values, string value)
    {
        if (!string.IsNullOrWhiteSpace(value) && !values.Contains(value, StringComparer.OrdinalIgnoreCase)) values.Add(value);
    }

    private static string Normalize(string value) => Whitespace.Replace(value.Replace('\u2013', '-').Replace('\u2014', '-').Replace('_', ' '), " ").Trim();
    private static string NormalizeArtist(string value) => DjWordLowerRx.Replace(McWordRx.Replace(value.Trim(), "MC"), "DJ");
    private static string Display(string value)
    {
        var normalized = Whitespace.Replace(value.Trim(), " ");
        if (normalized.Equals("rmx", StringComparison.OrdinalIgnoreCase)) return "Remix";
        if (normalized.Equals("ext", StringComparison.OrdinalIgnoreCase) || normalized.Equals("extended mix", StringComparison.OrdinalIgnoreCase)) return "Extended";
        if (normalized.Equals("intro edit", StringComparison.OrdinalIgnoreCase)) return "Intro";
        // Micro-opt: TextInfo cacheado (GetCultureInfo tem lookup+lock) + ToLowerInvariant 1x.
        normalized = PtBrTextInfo.ToTitleCase(normalized.ToLowerInvariant());
        return normalized.Replace("Dj ", "DJ ", StringComparison.Ordinal).Replace("Vip", "VIP", StringComparison.Ordinal).Replace("A Cappella", "A Cappella", StringComparison.Ordinal);
    }
}
