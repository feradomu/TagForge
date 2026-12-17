using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CueForge.Models;

namespace CueForge.Services;

public sealed record ResearchHit(string Provider, MetadataCandidate Candidate);
public sealed record ResearchDecision(MetadataCandidate? Choice, string Detail, string Artist, string Title);

public sealed class MusicResearchService
{
    private static string Key(string value)
    {
        var text = value.Normalize(NormalizationForm.FormD).ToLowerInvariant();
        return Regex.Replace(Regex.Replace(text, @"\p{Mn}", ""), @"[^\p{L}\p{N}]+", " ").Trim();
    }

    private static string Code(string value) => Key(value).Replace(" ", "");
    private static bool Public(string name) => name is "SoundCloud" or "YouTube";

    public ResearchDecision Evaluate(TrackItem track, string artist, string title, IEnumerable<ResearchHit> hits,
        IReadOnlySet<(string Artist, string Title)>? attempted = null)
    {
        var file = new BatchFilenameParser().ParsePath(track.FilePath);
        var localTitle = Key(title);
        var fileTitle = Key(file.LookupTitle);
        var localArtist = Key(artist);
        var isrc = Code(track.Isrc);
        var seconds = track.Duration.TotalSeconds;
        var protectedVersion = new EnrichmentProposalService().HasProtectedVersion(track);
        var fullTitle = Key(file.Title);
        var tagTitle = Key(track.Title);
        var inverted = localArtist.Length > 0 && fileTitle == localArtist && Key(file.Artist) == localTitle;
        var rows = hits.Select(h => new
        {
            h.Provider, C = h.Candidate, A = Key(h.Candidate.Artist), T = Key(h.Candidate.Title),
            Id = Code(h.Candidate.Isrc), Catalog = !Public(h.Provider),
            Timed = seconds > 0 && h.Candidate.DurationSeconds > 0 &&
                Math.Abs(seconds - h.Candidate.DurationSeconds) <= 4
        }).Where(x => x.T.Length > 0 && !x.C.HasVersionConflict).ToArray();

        // Uma segunda consulta ao mesmo serviço nunca acrescenta um voto.
        var groups = rows.Where(x => x.Catalog && x.A.Length > 0 && x.Timed &&
                (x.T == localTitle || x.T == fileTitle || x.T == fullTitle || x.T == tagTitle ||
                 (isrc.Length == 12 && x.Id == isrc)))
            .GroupBy(x => (x.A, x.T))
            .Select(g => new
            {
                g.Key, Best = g.OrderByDescending(x => x.Id == isrc && isrc.Length == 12).First().C,
                Sources = g.Select(x => x.Provider).Distinct().ToArray(),
                Ids = g.Select(x => x.Id).Where(id => id.Length > 0).Distinct().ToArray(),
                Posts = rows.Where(x => !x.Catalog && x.A == g.Key.A && x.T == g.Key.T)
                    .Select(x => x.Provider).Distinct().ToArray()
            }).OrderByDescending(g => g.Sources.Length).ToArray();
        var possible = groups.Where(g => (!protectedVersion || (g.Key.T == fullTitle && fullTitle != fileTitle &&
                (tagTitle.Length == 0 || tagTitle == fullTitle || tagTitle == fileTitle) &&
                g.Sources.Length >= 2 && !file.IsMashup && !file.IsBootleg)) && g.Ids.Length <= 1 &&
            (isrc.Length == 0 || g.Ids.Length == 0 || g.Ids.Contains(isrc)) &&
            (g.Sources.Length >= 2 || (isrc.Length == 12 && g.Ids.Contains(isrc)))).ToArray();
        var best = possible.FirstOrDefault();
        if (possible.Length == 1 && best != null &&
            (localArtist.Length == 0 || best.Key.A == localArtist || inverted) &&
            (localTitle.Length == 0 || localTitle == best.Key.T || inverted || protectedVersion) &&
            (fileTitle.Length == 0 || fileTitle == best.Key.T || protectedVersion) &&
            (Key(file.Artist).Length == 0 || Key(file.Artist) == best.Key.A) &&
            (isrc.Length == 12 && best.Ids.Contains(isrc) || groups.Length == 1 || (protectedVersion && groups.Count(g => g.Key.T == fullTitle) == 1)))
        {
            var reason = string.Join(" + ", best.Sources) + " · duração compatível";
            if (isrc.Length == 12 && best.Ids.Contains(isrc)) reason += " · ISRC exato";
            if (best.Posts.Length > 0) reason += " · pistas em " + string.Join(", ", best.Posts);
            if (inverted) reason += " · artista e título invertidos nas tags";
            if (protectedVersion) reason += " · version retrouvée, champs DJ protégés";
            return new(best.Best, reason, "", "");
        }

        var reasonPending = protectedVersion ? "Conferir versão e crédito de DJ"
            : groups.Length > 1 ? "Gravações concorrentes"
            : rows.Length == 0 ? "Sem evidência disponível" : "Identidade ou duração sem confirmação suficiente";
        // Uma pista pública orienta outra pesquisa, mas não confirma o intérprete.
        var hint = rows.Where(x => x.A.Length > 0 && x.A != localArtist &&
                (x.T == localTitle || x.T == fileTitle) && x.A != Key(file.Remixer))
            .OrderByDescending(x => x.Timed).ThenByDescending(x => x.Provider == "SoundCloud")
            .FirstOrDefault();
        var next = new List<(string Artist, string Title)>();
        if (protectedVersion) next.Add((file.Artist, file.Title));
        if (fileTitle.Length > 0 && fileTitle != localTitle) next.Add((file.Artist, file.LookupTitle));
        if (hint != null) next.Add((hint.C.Artist, hint.C.Title));
        if (fileTitle == localArtist && Key(file.Artist) == localTitle) next.Add((title, artist));
        next.Add(("", title));
        next.Add(("", file.LookupTitle));
        foreach (var q in next)
            if (Key(q.Title).Length > 0 && (Key(q.Artist) != localArtist || Key(q.Title) != localTitle)
                && attempted?.Contains(q) != true)
                return new(null, reasonPending, q.Artist, q.Title);
        return new(null, reasonPending, "", "");
    }
}
