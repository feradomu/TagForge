using System.Text.RegularExpressions;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Mantém informações harmônicas no campo próprio, removendo-as somente quando
/// aparecem como anotações técnicas inequívocas em artista, título ou arquivo.
/// </summary>
public static class MusicalKeyService
{
    private const string KeyToken = @"(?:(?:1[0-2]|[1-9])\s*[AB]|(?:1[0-2]|[1-9])\s*[dDmM]|[A-G](?:#|♯|b|♭)(?:m|maj|min|major|minor)?|[A-G](?:m|maj|min|major|minor))";
    private static readonly Regex Group = new($@"[\[(]\s*(?:(?:key|tom)\s*[:=\-]?\s*)?(?<key>{KeyToken})\s*[\])]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Labeled = new($@"\b(?:key|tom)\s*[:=]\s*(?<key>{KeyToken})\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Leading = new($@"^\s*(?<key>{KeyToken})\s*(?:[-–—|·]+)\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Trailing = new($@"\s*(?:[-–—|·]+)\s*(?<key>{KeyToken})\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string RemoveAnnotations(string? value) => RemoveAnnotations(value, out _);

    public static string RemoveAnnotations(string? value, out string detectedKey)
    {
        detectedKey = "";
        if (string.IsNullOrWhiteSpace(value)) return "";

        var detected = "";
        string Remove(Match match)
        {
            if (string.IsNullOrWhiteSpace(detected)) detected = Normalize(match.Groups["key"].Value);
            return " ";
        }

        var clean = Group.Replace(value, Remove);
        clean = Labeled.Replace(clean, Remove);
        clean = Leading.Replace(clean, Remove);
        clean = Trailing.Replace(clean, Remove);
        clean = Regex.Replace(clean, @"\s+", " ").Trim().Trim('-', '–', '—', '|', '·', ' ');
        detectedKey = detected;
        return clean;
    }

    public static bool TryReadStandalone(string? value, out string key)
    {
        key = "";
        if (string.IsNullOrWhiteSpace(value)) return false;
        var match = Regex.Match(value.Trim(), $@"^(?:(?:key|tom)\s*[:=\-]?\s*)?(?<key>{KeyToken})$", RegexOptions.IgnoreCase);
        if (!match.Success) return false;
        key = Normalize(match.Groups["key"].Value);
        return true;
    }

    public static void SeparateTrackFields(TrackItem track)
    {
        track.Artist = RemoveAnnotations(track.Artist, out var artistKey);
        track.AlbumArtist = RemoveAnnotations(track.AlbumArtist, out var albumArtistKey);
        track.Title = RemoveAnnotations(track.Title, out var titleKey);
        track.Comment = RemoveAnnotations(track.Comment, out var commentKey);
        track.CustomTags = RemoveAnnotations(track.CustomTags, out var customTagKey);
        if (string.IsNullOrWhiteSpace(track.Key))
            track.Key = new[] { titleKey, artistKey, albumArtistKey, commentKey, customTagKey }
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";
    }

    private static string Normalize(string value)
    {
        var clean = Regex.Replace(value, @"\s+", "").Replace('♯', '#').Replace('♭', 'b');
        if (Regex.IsMatch(clean, @"^(?:1[0-2]|[1-9])[AB]$", RegexOptions.IgnoreCase)) return clean.ToUpperInvariant();
        if (Regex.IsMatch(clean, @"^(?:1[0-2]|[1-9])[dm]$", RegexOptions.IgnoreCase))
            return clean[..^1] + char.ToLowerInvariant(clean[^1]);
        clean = Regex.Replace(clean, "minor|min$", "m", RegexOptions.IgnoreCase);
        clean = Regex.Replace(clean, "major|maj$", "", RegexOptions.IgnoreCase);
        return char.ToUpperInvariant(clean[0]) + clean[1..];
    }
}
