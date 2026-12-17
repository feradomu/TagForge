using System.Text;
using System.Text.RegularExpressions;
using CueForge.Models;

namespace CueForge.Services;

public sealed record DjVersionAssessment(
    string Classification,
    double Confidence,
    string Remixer,
    string Version,
    string Evidence,
    string CanonicalTags)
{
    public string Summary => string.IsNullOrWhiteSpace(Classification)
        ? "Sem evidência de versão DJ"
        : $"{Classification} · {Confidence:0}%";
}

/// <summary>
/// Combina evidências locais e de catálogo. A classificação descreve apenas se a
/// versão foi confirmada em uma fonte; nunca faz afirmações jurídicas sobre autorização.
/// </summary>
public sealed class DjVersionIntelligenceService
{
    private static readonly Regex DjVersion = new(
        @"\b(remix|rmx|bootleg|edit|rework|flip|vip|mashup|extended|club\s+mix|intro|redrum|transition|party\s+break)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public DjVersionAssessment Assess(ParsedMetadata parsed, IEnumerable<MetadataCandidate>? catalogCandidates = null)
    {
        var candidates = (catalogCandidates ?? []).ToArray();
        var version = CanonicalVersion(parsed.Version, parsed.IsBootleg, parsed.ReleaseType);
        var remixer = NormalizePerson(parsed.Remixer);
        var localEvidence = !string.IsNullOrWhiteSpace(version) || !string.IsNullOrWhiteSpace(remixer) ||
                            DjVersion.IsMatch(parsed.Title) || parsed.IsExclusive || parsed.ContextConfidence > 0;
        if (!localEvidence)
            return new DjVersionAssessment("", 0, "", "", "Nenhum marcador inequívoco de remix ou versão DJ.", "");

        var commercialConfirmed = candidates.Any(candidate =>
            VersionMatches(candidate.Title, version) &&
            (string.IsNullOrWhiteSpace(remixer) || Normalize(candidate.Title).Contains(Normalize(remixer), StringComparison.Ordinal)));
        var baseTrackRecognized = candidates.Any(candidate => candidate.FingerprintConfidence > 0 ||
            candidate.Source.Contains("MusicBrainz", StringComparison.OrdinalIgnoreCase) ||
            candidate.Source.Contains("Deezer", StringComparison.OrdinalIgnoreCase) ||
            candidate.Source.Contains("Apple", StringComparison.OrdinalIgnoreCase));

        string classification;
        double confidence;
        string evidence;
        var nameAndPathAgree = parsed.ContextConfidence >= .80 && !string.IsNullOrWhiteSpace(parsed.ReleaseType) &&
                               Normalize(parsed.Version).Contains(Normalize(parsed.ReleaseType), StringComparison.Ordinal);
        if (parsed.IsMashup)
        {
            classification = "Mashup detectado · revisão obrigatória";
            confidence = Math.Clamp(Math.Max(parsed.Confidence * 100, parsed.ContextConfidence * 100), 60, 96);
            evidence = "Mashups podem conter dois artistas e dois títulos e nunca são aprovados ou removidos automaticamente.";
            if (!string.IsNullOrWhiteSpace(parsed.ContextEvidence)) evidence += $" Evidência contextual: {parsed.ContextEvidence}.";
        }
        else if (commercialConfirmed)
        {
            classification = "Versão encontrada em catálogo";
            confidence = Math.Clamp(Math.Max(parsed.Confidence * 100, candidates.Max(candidate => candidate.Confidence)), 75, 99);
            evidence = "Nome local e resultado de catálogo concordam sobre a versão/remixer.";
        }
        else if (baseTrackRecognized && (parsed.IsBootleg || !string.IsNullOrWhiteSpace(remixer)))
        {
            classification = "Provável remix/bootleg independente";
            confidence = Math.Clamp(parsed.Confidence * 100, 72, 95);
            evidence = "A música-base foi reconhecida, mas a versão ou o remixer local não apareceu nos resultados consultados.";
        }
        else if (nameAndPathAgree)
        {
            classification = "Contextual forte · versão DJ provável";
            confidence = Math.Clamp(Math.Max(parsed.Confidence * 100, parsed.ContextConfidence * 100), 80, 96);
            evidence = $"Nome do arquivo e pasta concordam sobre {parsed.ReleaseType}. Isso organiza a versão, mas não comprova autoria ou autorização.";
        }
        else if (parsed.ContextConfidence > 0)
        {
            classification = "Contextual fraco · revisar";
            confidence = Math.Clamp(parsed.ContextConfidence * 100, 42, 79);
            evidence = $"Somente o contexto da pasta forneceu evidência: {parsed.ContextEvidence}.";
        }
        else
        {
            classification = "Versão local não confirmada";
            confidence = Math.Clamp(parsed.Confidence * 100 - 8, 55, 88);
            evidence = candidates.Length == 0
                ? "Há marcadores claros no nome, porém nenhum catálogo confirmou a gravação."
                : "Os catálogos não confirmaram esta variação específica; preserve-a para revisão.";
        }

        var canonicalTags = string.Join(" · ", new[] { remixer, version, parsed.ReleaseStatus }
            .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase));
        return new DjVersionAssessment(classification, confidence, remixer, version, evidence, canonicalTags);
    }

    private static bool VersionMatches(string title, string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return DjVersion.IsMatch(title);
        var normalizedTitle = Normalize(title);
        return version.Split('·', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(part => normalizedTitle.Contains(Normalize(part), StringComparison.Ordinal));
    }

    private static string CanonicalVersion(string value, bool bootleg, string releaseType)
    {
        var labels = value.Split('·', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(label => label.ToLowerInvariant() switch
            {
                "rmx" => "Remix", "ext" => "Extended", "extended mix" => "Extended",
                "intro edit" => "Intro", "acapella" or "a cappella" => "Acapella",
                _ => System.Globalization.CultureInfo.GetCultureInfo("pt-BR").TextInfo.ToTitleCase(label.ToLowerInvariant())
            }).ToList();
        if (bootleg && !labels.Contains("Bootleg", StringComparer.OrdinalIgnoreCase)) labels.Add("Bootleg");
        if (!string.IsNullOrWhiteSpace(releaseType) && !labels.Contains(releaseType, StringComparer.OrdinalIgnoreCase)) labels.Add(releaseType);
        return string.Join(" · ", labels.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private static string NormalizePerson(string value) => Regex.Replace(value.Trim(), @"\s+", " ")
        .Replace("Dj ", "DJ ", StringComparison.OrdinalIgnoreCase)
        .Replace("Mc ", "MC ", StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string value)
    {
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(character) != System.Globalization.UnicodeCategory.NonSpacingMark)
                builder.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        return Regex.Replace(builder.ToString(), @"\s+", " ").Trim();
    }
}
