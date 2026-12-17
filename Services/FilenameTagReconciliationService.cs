using System.Text.RegularExpressions;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Corrige apenas inversões inequívocas entre a tag interna e um nome de arquivo
/// já reconhecido com alta confiança. Não tenta adivinhar artista ou título.
/// </summary>
public static class FilenameTagReconciliationService
{
    public static bool IsInvertedOrCollapsed(TrackItem track, ParsedMetadata parsed)
    {
        if (parsed.Confidence < .85 || string.IsNullOrWhiteSpace(parsed.Artist) || string.IsNullOrWhiteSpace(parsed.LookupTitle))
            return false;

        var expectedArtist = Normalize(parsed.Artist);
        var expectedTitle = Normalize(parsed.LookupTitle);
        var currentArtist = Normalize(track.Artist);
        var currentTitle = Normalize(track.Title);
        if (expectedArtist.Length < 3 || expectedTitle.Length < 3) return false;

        // Caso 1: ARTIST recebeu o título e TITLE recebeu o artista/remix.
        var swapped = currentArtist.Contains(expectedTitle, StringComparison.Ordinal) &&
                      currentTitle.Contains(expectedArtist, StringComparison.Ordinal);

        // Caso 2: todo o conteúdo foi colado em TITLE, frequentemente no formato
        // "Título - Artista - (Remixer Remix)", e ARTIST ficou vazio ou inútil.
        var collapsedIntoTitle = currentTitle.Contains(expectedTitle, StringComparison.Ordinal) &&
                                 currentTitle.Contains(expectedArtist, StringComparison.Ordinal) &&
                                 !currentArtist.Contains(expectedArtist, StringComparison.Ordinal);

        // Caso 3: o título foi para ARTIST e TITLE passou a conter artista + versão.
        var titleLeakedIntoArtist = currentArtist.Contains(expectedTitle, StringComparison.Ordinal) &&
                                     !currentArtist.Contains(expectedArtist, StringComparison.Ordinal) &&
                                     currentTitle.Contains(expectedArtist, StringComparison.Ordinal);
        return swapped || collapsedIntoTitle || titleLeakedIntoArtist;
    }

    public static void Repair(TrackItem track, ParsedMetadata parsed)
    {
        track.Artist = string.IsNullOrWhiteSpace(parsed.VsArtist)
            ? parsed.Artist
            : $"{parsed.Artist} vs. {parsed.VsArtist}";
        track.Title = DjVersionTitleGuard.Preserve(track, parsed);
    }

    private static string Normalize(string value)
    {
        var text = Regex.Replace(value ?? "", @"[\[\(][^\]\)]*[\]\)]", " ");
        text = Regex.Replace(text, @"[^\p{L}\p{Nd}]+", " ");
        return Regex.Replace(text, @"\s+", " ").Trim().ToLowerInvariant();
    }
}
