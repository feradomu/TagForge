using System.Text.RegularExpressions;

namespace CueForge.Services;

/// <summary>
/// Identifica rótulos de origem/pacote acrescentados por pools e downloads.
/// Eles não representam artista, álbum, versão nem gênero da faixa.
/// </summary>
public static class DjFilenameNoise
{
    private static readonly Regex SourceMarker = new(
        @"\b(?:e[\s-]?musicbr|big\s+pack|record\s*pool|promo\s*pool|djcity|zipdj|bpm\s*supreme|digital\s*dj\s*pool)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Groups = new(@"\s*[\[(](?<content>[^\]\)]*)[\])]\s*", RegexOptions.Compiled);

    public static bool IsSourceAnnotation(string value) => !string.IsNullOrWhiteSpace(value) && SourceMarker.IsMatch(value);

    /// <summary>Remove apenas grupos delimitados que carregam a origem do download.</summary>
    public static string RemoveSourceAnnotations(string value) => Groups.Replace(value ?? "", match =>
        IsSourceAnnotation(match.Groups["content"].Value) ? " " : match.Value).Trim();

    /// <summary>
    /// Remove a origem de pool de um comentário. Comentários mistos preservam a parte que o DJ escreveu;
    /// comentários que são só a origem do download ficam vazios.
    /// </summary>
    public static string RemoveSourceFromComment(string value)
    {
        var cleaned = RemoveSourceAnnotations(value);
        if (IsSourceAnnotation(cleaned) && SourceMarker.Match(cleaned).Index == 0)
            return string.Empty;
        return cleaned;
    }

    /// <summary>Obtém a descrição de origem delimitada no nome, para uso no campo Álbum.</summary>
    public static string ExtractSourceAnnotation(string value)
    {
        foreach (Match match in Groups.Matches(value ?? string.Empty))
        {
            var content = match.Groups["content"].Value.Trim();
            if (IsSourceAnnotation(content)) return content;
        }
        return string.Empty;
    }
}
