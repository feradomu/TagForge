using CueForge.Models;
using System.IO;
using System.Text.RegularExpressions;

namespace CueForge.Services;

/// <summary>
/// Mantém no título de exibição a identidade DJ declarada no nome do arquivo.
/// Catálogos e IAs podem reconhecer a música-base, mas nunca apagar remix,
/// bootleg, edit, mashup ou o nome do remixer encontrado localmente.
/// </summary>
public static class DjVersionTitleGuard
{
    private static readonly Regex VersionIdentity = new(
        @"\b(?:unofficial\s+remix|unauthorized\s+remix|private\s+remix|bootleg\s+(?:remix|edit|mix)|mashup\s+bootleg|white\s+label|clean\s+radio\s+edit|dirty\s+radio\s+edit|radio\s+(?:edit|mix|version)|ext(?:ended)?(?:\s+(?:mix|version|remix))?|original(?:\s+(?:mix|version))?|club(?:\s+(?:vocal|dub|edit))?\s+mix|vocal\s+mix|dub(?:strumental)?\s+mix|instrumental(?:\s+(?:mix|remix))?|(?:bonus\s+)?beats?\s+mix|main\s+mix|keyapella|a\s*cap+pella|acapella|dj\s+(?:intro|edit|tool|friendly\s+mix)|(?:hype|scratch|drum)\s+intro|intro(?:\s+edit)?|outro|quick\s+hit|short\s+edit|transition(?:\s+(?:edit|tool))?|party\s+break|festival\s+(?:mix|edit)|redrum(?:\s+intro)?|live|ao\s+vivo|demo|remaster(?:ed)?|remix|rmx|edit|bootleg|mashup|rework|flip|vip)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool HasDeclaredVersion(TrackItem track, ParsedMetadata parsed) =>
        !string.IsNullOrWhiteSpace(parsed.Version) ||
        !string.IsNullOrWhiteSpace(parsed.Remixer) ||
        parsed.IsBootleg || parsed.IsMashup ||
        VersionIdentity.IsMatch($"{track.Title} {track.CustomTags} {track.FileName}");

    /// <summary>
    /// Duplicate-safety gate: matching audio cannot collapse two separately
    /// declared DJ versions, remixers, or mashup identities.
    /// </summary>
    public static bool HasDistinctDeclaredVersion(TrackItem left, TrackItem right)
    {
        var leftParsed = ParseTrackVersion(left);
        var rightParsed = ParseTrackVersion(right);
        var leftIdentity = IdentitySignature(left, leftParsed);
        var rightIdentity = IdentitySignature(right, rightParsed);
        return leftIdentity.Length > 0 || rightIdentity.Length > 0
            ? !string.Equals(leftIdentity, rightIdentity, StringComparison.OrdinalIgnoreCase)
            : false;
    }

    private static ParsedMetadata ParseTrackVersion(TrackItem track) =>
        new BatchFilenameParser().ParsePath(string.IsNullOrWhiteSpace(track.Title) ? track.FilePath :
            Path.Combine(Path.GetDirectoryName(track.FilePath) ?? "", $"{track.Artist} - {track.Title}{Path.GetExtension(track.FilePath)}"));

    public static string Preserve(TrackItem track, ParsedMetadata parsed)
    {
        if (!HasDeclaredVersion(track, parsed) || string.IsNullOrWhiteSpace(parsed.Title))
            return FileNamingService.BuildTitle(track);

        var title = string.IsNullOrWhiteSpace(parsed.MashupTitle)
            ? parsed.Title
            : $"{parsed.Title} vs. {parsed.MashupTitle}";
        if (!string.IsNullOrWhiteSpace(parsed.Featuring) &&
            !title.Contains(parsed.Featuring, StringComparison.OrdinalIgnoreCase))
            title += $" (feat. {parsed.Featuring})";
        return title;
    }

    /// <summary>
    /// Usa o título-base corrigido por uma evidência confiável, mas recoloca a
    /// identidade de versão que existe somente na tag local. Para mashups/vs,
    /// cuja estrutura não pode ser reconstruída por um catálogo, mantém a
    /// composição local completa.
    /// </summary>
    public static string PreserveCorrectedBase(TrackItem track, ParsedMetadata parsed, string correctedBaseTitle)
    {
        if (!HasDeclaredVersion(track, parsed)) return correctedBaseTitle;
        if (parsed.IsMashup || !string.IsNullOrWhiteSpace(parsed.MashupTitle) || !string.IsNullOrWhiteSpace(parsed.VsArtist))
            return Preserve(track, parsed);

        var corrected = FileNamingService.NormalizeTitleAnnotations(correctedBaseTitle);
        if (string.IsNullOrWhiteSpace(corrected)) corrected = Preserve(track, parsed);
        var localVersionTitle = Preserve(track, parsed);
        var protectedGroup = Regex.Matches($"{track.Title} {localVersionTitle}", @"[\(\[](?<content>[^\)\]]+)[\)\]]")
            .Cast<Match>()
            .Select(match => match.Groups["content"].Value.Trim())
            .FirstOrDefault(content => VersionIdentity.IsMatch(content));
        if (string.IsNullOrWhiteSpace(protectedGroup) ||
            VersionLabelSignature(corrected).Contains(VersionLabelSignature(protectedGroup), StringComparison.OrdinalIgnoreCase))
            return corrected;
        return FileNamingService.NormalizeTitleAnnotations($"{corrected} ({protectedGroup})");
    }

    /// <summary>
    /// Em uma versão DJ declarada localmente, o catálogo pode corrigir o artista
    /// original e preencher lacunas. Os demais valores já existentes permanecem.
    /// </summary>
    public static void PreserveExistingMetadata(TrackItem track, ParsedMetadata parsed, MetadataCandidate candidate)
    {
        if (!HasDeclaredVersion(track, parsed)) return;

        candidate.Title = PreserveCorrectedBase(track, parsed, candidate.Title);
        if (!string.IsNullOrWhiteSpace(track.Album)) candidate.Album = track.Album;
        if (!string.IsNullOrWhiteSpace(track.AlbumArtist)) candidate.AlbumArtist = track.AlbumArtist;
        if (!string.IsNullOrWhiteSpace(track.Genre)) candidate.Genre = track.Genre;
        if (track.Year > 0) candidate.Year = track.Year;
        if (track.TrackNumber > 0) candidate.TrackNumber = track.TrackNumber;
        if (!string.IsNullOrWhiteSpace(track.Isrc)) candidate.Isrc = track.Isrc;
        if (!string.IsNullOrWhiteSpace(track.MusicBrainzRecordingId)) candidate.RecordingId = track.MusicBrainzRecordingId;
        if (!string.IsNullOrWhiteSpace(track.MusicBrainzReleaseId)) candidate.ReleaseId = track.MusicBrainzReleaseId;
        candidate.HasVersionConflict = false;
        candidate.IsSafeForBatch = false;
        candidate.EvidenceLevel = "VERSÃO LOCAL PROTEGIDA · REVISAR";
        candidate.MatchReason = string.IsNullOrWhiteSpace(candidate.MatchReason)
            ? "artista original complementado · versão/remixer local preservado"
            : $"{candidate.MatchReason} · artista original complementado · versão/remixer local preservado";
    }

    public static string VersionLabelSignature(string value)
    {
        var labels = VersionIdentity.Matches(value ?? "")
            .Select(match => CanonicalLabel(match.Value))
            .Where(label => label.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(label => label, StringComparer.OrdinalIgnoreCase);
        return string.Join('|', labels);
    }

    public static string IdentitySignature(TrackItem track, ParsedMetadata parsed)
    {
        var labels = VersionLabelSignature($"{parsed.Version} {track.Title} {track.CustomTags} {track.FileName}");
        return string.Join("|", new[]
        {
            labels,
            Normalize(parsed.Remixer),
            Normalize(parsed.VsArtist),
            Normalize(parsed.MashupTitle)
        }.Where(value => value.Length > 0));
    }

    public static string MergeCanonicalTags(string existing, string canonical)
    {
        if (string.IsNullOrWhiteSpace(canonical)) return existing ?? "";
        var values = (existing ?? "").Split(['·', ',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        var normalizedExisting = Normalize(string.Join(" ", values));
        foreach (var value in canonical.Split(['·', ',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var normalized = Normalize(value);
            if (normalized.Length == 0 || normalizedExisting.Contains(normalized, StringComparison.Ordinal)) continue;
            if (VersionLabelSignature(value).Length > 0)
                values.RemoveAll(previous =>
                {
                    var normalizedPrevious = Normalize(previous);
                    return normalizedPrevious.Length > 0 && normalizedPrevious != normalized &&
                           normalized.Contains(normalizedPrevious, StringComparison.Ordinal) &&
                           VersionLabelSignature(previous).Length == 0;
                });
            values.Add(value);
            normalizedExisting = Normalize(string.Join(" ", values));
        }
        return string.Join(" · ", values
            .Where(value => Normalize(value).Length > 0)
            .GroupBy(Normalize, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First()));
    }

    private static string CanonicalLabel(string value)
    {
        var normalized = Normalize(value);
        return normalized switch
        {
            "rmx" => "remix",
            "ext" or "extended mix" or "extended version" => "extended",
            "intro edit" => "intro",
            "a cappella" => "acapella",
            "bootleg remix" or "bootleg edit" or "bootleg mix" or "mashup bootleg" => "bootleg",
            "vip" => "vip",
            _ => normalized
        };
    }

    private static string Normalize(string value) => EntityLexiconService.Normalize(value ?? "");
}
