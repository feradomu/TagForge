using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Cria famílias contextuais por artista e título-base. Esta camada leve não
/// afirma similaridade acústica; ela apenas impede que versões sejam confundidas
/// conceitualmente com cópias descartáveis.
/// </summary>
public sealed class TrackFamilyService
{
    public int AssignFamilies(IEnumerable<(TrackItem Track, ParsedMetadata Parsed)> source)
    {
        var items = source.ToList();
        foreach (var (track, _) in items)
        {
            track.FamilyId = "";
            track.FamilyRole = "";
            track.FamilyEvidence = "";
        }

        var groups = items
            .Select(item => (Item: item, Key: FamilyKey(item.Parsed)))
            .Where(item => item.Key.Length >= 5)
            .GroupBy(item => item.Key, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .ToList();

        foreach (var group in groups)
        {
            var familyId = "FAM-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(group.Key)))[..8];
            foreach (var entry in group)
            {
                var parsed = entry.Item.Parsed;
                var role = parsed.IsMashup ? "Mashup · revisar"
                    : !string.IsNullOrWhiteSpace(parsed.ReleaseType) ? parsed.ReleaseType
                    : !string.IsNullOrWhiteSpace(parsed.Version) ? parsed.Version
                    : "Original/base provável";
                entry.Item.Track.FamilyId = familyId;
                entry.Item.Track.FamilyRole = role;
                entry.Item.Track.FamilyEvidence = "Família contextual formada por artista e título-base. Não é prova acústica de duplicidade.";
            }
        }
        return groups.Count;
    }

    private static string FamilyKey(ParsedMetadata parsed)
    {
        if (parsed.IsMashup) return ""; // Dois títulos exigem confirmação humana antes de integrar uma família.
        return Normalize($"{parsed.Artist}|{parsed.LookupTitle}");
    }

    private static string Normalize(string value)
    {
        var decomposed = value.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        return new string(decomposed
            .Where(character => char.GetUnicodeCategory(character) != System.Globalization.UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(character))
            .ToArray());
    }
}
