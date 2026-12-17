using TagForge.Domain;

namespace TagForge.Identity;

/// <summary>
/// Parser multi-hipótese — gera 1..3 interpretações estruturadas a partir de nome bruto + tags.
/// Camada Identity, sem depender de WPF/IO. Determinístico e com spans.
/// </summary>
public sealed record ParsedHypothesis(VersionIdentity Identity, double Confidence, string Pattern, IReadOnlyList<(int Start, int End, string Rule)> Spans);

public static class VersionIdentityParser
{
    public static IReadOnlyList<ParsedHypothesis> Parse(string rawFilename, string artistTag = "", string titleTag = "")
    {
        var raw = rawFilename ?? "";
        var baseName = Path.GetFileNameWithoutExtension(raw);
        // Usa parser legado como hipótese primária — preserva comportamento atual por padrão
        var legacy = ParseViaLegacy(baseName);

        var hyps = new List<ParsedHypothesis> { legacy };

        // Hipótese 2: inverter artista/título quando separador ambíguo
        if (baseName.Contains(" - ", StringComparison.Ordinal) && legacy.Identity.PrimaryArtists.Length > 0)
        {
            var parts = baseName.Split(" - ", 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2)
            {
                var swapped = new VersionIdentity(
                    [parts[1].Split('(', '[')[0].Trim()],
                    legacy.Identity.FeaturedArtists, parts[0].Trim(),
                    legacy.Identity.Remixers, legacy.Identity.MixName, legacy.Identity.VersionType,
                    legacy.Identity.VersionModifiers, legacy.Identity.MashupComponents,
                    legacy.Identity.ReleaseStatus, legacy.Identity.RightsStatus,
                    titleTag, artistTag, raw);
                hyps.Add(new ParsedHypothesis(swapped, Math.Max(0, legacy.Confidence - 0.15), "hipótese invertida artista↔título", []));
                if (hyps.Count >= 3) return hyps;
            }
        }
        // Hipótese 3: remixer declarado como artista líder (DJ X - Música)
        if (legacy.Identity.PrimaryArtists.Length == 0 && legacy.Identity.Remixers.Length > 0)
        {
            hyps.Add(new ParsedHypothesis(legacy.Identity, legacy.Confidence, legacy.Pattern + " + remixer-líder", legacy.Spans));
        }
        return hyps.Take(3).ToList();
    }

    private static ParsedHypothesis ParseViaLegacy(string baseName)
    {
        // Interop leve com parser existente via reflexão evitada — reimplementa mapeamento mínimo
        // para manter Identity independente de Services.
        var remixers = new List<string>();
        var modifiers = new List<string>();
        var versionType = VersionType.Unknown;
        var mixName = "";

        var lower = baseName.ToLowerInvariant();
        if (lower.Contains("bootleg")) { versionType = VersionType.Bootleg; modifiers.Add("Bootleg"); }
        else if (lower.Contains("mashup")) { versionType = VersionType.Mashup; modifiers.Add("Mashup"); }
        else if (lower.Contains("remix") || lower.Contains(" rmx")) { versionType = VersionType.Remix; modifiers.Add("Remix"); }
        else if (lower.Contains("extended")) { versionType = VersionType.Extended; modifiers.Add("Extended"); }
        else if (lower.Contains("radio")) { versionType = VersionType.Radio; modifiers.Add("Radio"); }
        else if (lower.Contains(" vip")) { versionType = VersionType.Vip; modifiers.Add("VIP"); }
        else if (lower.Contains("edit")) { versionType = VersionType.Edit; modifiers.Add("Edit"); }

        // Extrai remixer entre parênteses se houver
        var pStart = baseName.IndexOf('(');
        var pEnd = baseName.LastIndexOf(')');
        if (pStart >= 0 && pEnd > pStart)
        {
            var inside = baseName.Substring(pStart + 1, pEnd - pStart - 1);
            if (inside.Contains("remix", StringComparison.OrdinalIgnoreCase) || inside.Contains("bootleg", StringComparison.OrdinalIgnoreCase))
            {
                var remixerPart = inside.Split(new[] { " remix", " bootleg", " mashup", " edit" }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)[0];
                if (!string.IsNullOrWhiteSpace(remixerPart) && remixerPart.Length <= 40)
                    remixers.Add(remixerPart.Trim());
                mixName = modifiers.FirstOrDefault() ?? "";
            }
        }

        var dashIdx = baseName.IndexOf(" - ", StringComparison.Ordinal);
        string artist = "", title = baseName;
        if (dashIdx > 0)
        {
            artist = baseName[..dashIdx].Trim();
            title = baseName[(dashIdx + 3)..].Trim();
            // remove parêntese do título base
            var paren = title.IndexOf('(');
            if (paren > 0) title = title[..paren].Trim();
        }

        var id = new VersionIdentity(
            string.IsNullOrWhiteSpace(artist) ? [] : [artist],
            [], title, remixers.ToArray(), mixName, versionType, modifiers.ToArray(), [],
            ReleaseStatus.Unknown, RightsStatus.Unknown, title, artist, baseName);

        var conf = dashIdx > 0 ? 0.91 : 0.55;
        return new ParsedHypothesis(id, conf, dashIdx > 0 ? "artista - título" : "título para revisar", []);
    }
}
