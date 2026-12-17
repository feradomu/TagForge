using TagForge.Domain;
using TagForge.Identity;
using DomainEvidence = TagForge.Domain.Evidence;
using DomainEvidenceFamily = TagForge.Domain.EvidenceFamily;

namespace CueForge.Services;

/// <summary>Converte hipóteses textuais em evidência comum ao motor de identidade.</summary>
public sealed class IdentityEvidenceBuilder
{
    public IReadOnlyList<DomainEvidence> BuildFromFilename(string fileName, string artistTag = "", string titleTag = "")
    {
        var result = new List<DomainEvidence>();
        foreach (var hypothesis in VersionIdentityParser.Parse(fileName, artistTag, titleTag))
        {
            var identity = hypothesis.Identity;
            Add(result, "Artist", identity.PrimaryArtists.FirstOrDefault() ?? "", hypothesis, "artista principal");
            Add(result, "Title", identity.BaseTitle, hypothesis, "título-base");
            Add(result, "Remixer", identity.Remixers.FirstOrDefault() ?? "", hypothesis, "remixer");
            Add(result, "VersionType", identity.VersionType == VersionType.Unknown ? "" : identity.VersionType.ToString(), hypothesis, "tipo de versão");
        }
        return result;
    }

    private static void Add(List<DomainEvidence> target, string field, string value, ParsedHypothesis hypothesis, string label)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        target.Add(new DomainEvidence(field, value.Trim(), "Nome do arquivo", DomainEvidenceFamily.TextParsing,
            DateTime.UtcNow, hypothesis.Confidence, hypothesis.Confidence, $"{label}: {hypothesis.Pattern}",
            "", "VersionIdentityParser", "1.0"));
    }
}
