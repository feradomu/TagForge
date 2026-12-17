using CueForge.Models;
using TagForge.Domain;
using DomainEvidence = TagForge.Domain.Evidence;
using DomainEvidenceFamily = TagForge.Domain.EvidenceFamily;

namespace CueForge.Services;

public sealed class IdentityEvidenceAggregator
{
    private readonly IdentityEvidenceBuilder _filename = new();

    public IReadOnlyList<DomainEvidence> Build(TrackItem track)
    {
        var evidence = _filename.BuildFromFilename(track.FilePath, track.Artist, track.Title).ToList();
        Add(evidence, "Artist", track.Artist, .72, "Tag incorporada");
        Add(evidence, "Title", track.Title, .72, "Tag incorporada");
        Add(evidence, "Remixer", ReadCustom(track, "remixer"), .68, "Tag incorporada");
        Add(evidence, "VersionType", ReadCustom(track, "version"), .68, "Tag incorporada");
        return evidence;
    }

    private static string ReadCustom(TrackItem track, string key) => track.CustomTags
        .Split([';', '|', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .FirstOrDefault(x => x.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))?
        .Split('=', 2)[1].Trim() ?? "";

    private static void Add(List<DomainEvidence> target, string field, string value, double confidence, string source)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        target.Add(new DomainEvidence(field, value.Trim(), source, DomainEvidenceFamily.LocalMemory,
            DateTime.UtcNow, confidence, confidence, "valor presente no arquivo", "", "TagForge", "1.0"));
    }
}
