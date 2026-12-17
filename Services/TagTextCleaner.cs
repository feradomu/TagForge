using System.Text.RegularExpressions;
using CueForge.Models;

namespace CueForge.Services;

public static class TagTextCleaner
{
    private static readonly Regex Url = new(@"\b(?:https?|hxxps?)\s*:\s*(?://)?\S+|\bwww\s*[.]\s*\S+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Domain = new(@"\b[\w-]+(?:\s*(?:\.|\[dot\]|\(dot\))\s*[\w-]+)+\s*\.(?:com(?:\.br)?|net|org|info|biz|site|club|music|download|blog|br|io|me|co|tv)(?:/\S*)?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Phone = new(@"\b(?:whats(?:app)?|telefone|fone|tel(?:efone)?|contato)\s*[:\-–—]?\s*(?:\+?55\s*)?(?:\(?\d{2}\)?\s*)?9?\d{4,5}[\s\-]?\d{4}\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ContactPrefix = new(@"\b(?:acesse|acesso|visite|site(?:\s+oficial)?|contato|whats(?:app)?|telefone|fone|tel(?:efone)?|instagram|insta|facebook|youtube|tiktok|email|e-?mail|download)\s*[:\-–—]?\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SocialHandle = new(@"(?:\b(?:instagram|insta|facebook|tiktok|youtube)\s*[:\-–—]?\s*)?@[a-z0-9_.-]{3,}\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex EmptyPunctuation = new(@"(?:\s*[|·;,:/\\-]\s*)+", RegexOptions.Compiled);
    private static readonly Regex DownloadMarkers = new(@"\b(?:download\s+(?:here|link|now|at)|download(?:ed)?\s+from|baix(?:e|ar|ado)\s+(?:aqui|agora)|uploaded\s+by|rip(?:ped)?\s+by|leak(?:ed)?\s+from|torrent|magnet\s*:\s*\?|seed(?:er)?s?|tracker|rutracker|piratebay|1337x|rarbg)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TorrentBrackets = new(@"[\[(][^\])]*(?:torrent|magnet|rutracker|piratebay|1337x|rarbg|uploaded\s+by|rip(?:ped)?\s+by)[^\])]*[\])]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // Micro-opt: evita recompilar regex a cada Clean() (hot path por faixa).
    private static readonly Regex TrailingSeparators = new(@"\s*[|·;,:/\\-]+\s*$", RegexOptions.Compiled);
    private static readonly Regex MultiSpace = new(@"\s{2,}", RegexOptions.Compiled);

    public static string Clean(string value)
        => Clean(value, new TagCleanupOptions());

    public static string Clean(string value, TagCleanupOptions options)
    {
        var cleaned = options.RemovePoolAnnotations ? DjFilenameNoise.RemoveSourceAnnotations(value ?? "") : (value ?? "");
        if (options.RemovePhones) cleaned = Phone.Replace(cleaned, " ");
        if (options.RemoveWebsites) { cleaned = Url.Replace(cleaned, " "); cleaned = Domain.Replace(cleaned, " "); }
        if (options.RemoveSocialHandles) cleaned = SocialHandle.Replace(cleaned, " ");
        if (options.RemoveEmail || options.RemovePhones || options.RemoveWebsites) cleaned = ContactPrefix.Replace(cleaned, " ");
        if (options.RemoveDownloadAndTorrentMarkers) { cleaned = TorrentBrackets.Replace(cleaned, " "); cleaned = DownloadMarkers.Replace(cleaned, " "); }
        cleaned = EmptyPunctuation.Replace(cleaned, " ");
        cleaned = TrailingSeparators.Replace(cleaned, "");
        cleaned = MultiSpace.Replace(cleaned, " ");
        return cleaned.Trim(' ', '-', '|', '·', ';', ',');
    }

    public static bool ContainsPromotionalJunk(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        return Url.IsMatch(value) || Domain.IsMatch(value) || Phone.IsMatch(value) ||
               DownloadMarkers.IsMatch(value) || TorrentBrackets.IsMatch(value) ||
               (ContactPrefix.IsMatch(value) && (value.Contains(".", StringComparison.Ordinal) || value.Contains("@", StringComparison.Ordinal)));
    }
}
