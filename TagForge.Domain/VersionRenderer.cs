using System.Text;

namespace TagForge.Domain;

/// <summary>
/// Renderizador idempotente de nomes — Parte 5 PLANO-MESTRE.
/// Ordem canônica dos modificadores:
/// 1 Remixer/criador, 2 Mix principal, 3 Formato, 4 Conteúdo, 5 Estado editorial.
/// </summary>
public static class VersionRenderer
{
    // Micro-opt: HashSet O(1) — antes Contains(array) O(n) por modificador, 3 passadas Where + Contains cruzado O(n²).
    private static readonly HashSet<string> FormatModifiers = new(StringComparer.OrdinalIgnoreCase)
        { "Extended", "Radio", "Intro", "Outro", "Transition", "Club" };
    private static readonly HashSet<string> ContentModifiers = new(StringComparer.OrdinalIgnoreCase)
        { "Clean", "Dirty", "Explicit", "Instrumental", "Acapella" };
    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

    public static string RenderFileName(VersionIdentity id, string extension)
    {
        // Micro-opt: join manual sem Where+Select LINQ (2 enumeradores por render).
        string? artist = null;
        foreach (var s in id.PrimaryArtists)
        {
            if (string.IsNullOrWhiteSpace(s)) continue;
            artist = artist is null ? s : artist + " & " + s;
        }
        if (string.IsNullOrWhiteSpace(artist)) artist = id.RawArtist.Trim();
        if (string.IsNullOrWhiteSpace(artist)) artist = "Artista Desconhecido";

        var title = id.BaseTitle.Trim();
        if (string.IsNullOrWhiteSpace(title)) title = Path.GetFileNameWithoutExtension(id.RawFilename).Trim();
        if (string.IsNullOrWhiteSpace(title)) title = "Faixa Sem Título";

        var versionPart = BuildVersionPart(id);
        if (!string.IsNullOrWhiteSpace(versionPart)) title = $"{title} {versionPart}";

        if (id.MashupComponents.Length > 0)
        {
            var mashup = string.Join(" vs. ", id.MashupComponents.Select(c => string.Join(" - ", c)));
            if (!title.Contains("vs.", StringComparison.OrdinalIgnoreCase))
                title = $"{title} vs. {mashup}";
        }

        var ext = extension.StartsWith('.') ? extension : "." + extension.TrimStart('.');
        var raw = $"{Sanitize(artist)} - {Sanitize(title)}{ext}";
        return RemoveDuplicateSeparators(raw);
    }

    public static string BuildVersionPart(VersionIdentity id)
    {
        var parts = new List<string>();
        if (id.Remixers.Length > 0) parts.Add(string.Join(" & ", id.Remixers));
        if (!string.IsNullOrWhiteSpace(id.MixName)) parts.Add(id.MixName);
        else if (id.VersionType != VersionType.Unknown) parts.Add(id.VersionType.ToString());

        var ordered = new List<string>(id.VersionModifiers.Length);
        var fmt = new List<string>();
        var cnt = new List<string>();
        var other = new List<string>();
        // Micro-opt: partição single-pass (antes: 3x Where + Contains cruzado fmt/cnt por elemento = O(n²)).
        foreach (var m in id.VersionModifiers)
        {
            if (FormatModifiers.Contains(m)) fmt.Add(m);
            else if (ContentModifiers.Contains(m)) cnt.Add(m);
            else other.Add(m);
        }
        ordered.AddRange(fmt); ordered.AddRange(cnt); ordered.AddRange(other);
        // editorial status fora do parêntese — vai para colchete
        var editorial = new List<string>();
        if (id.ReleaseStatus is ReleaseStatus.Promo or ReleaseStatus.Unreleased or ReleaseStatus.WhiteLabel)
            editorial.Add(id.ReleaseStatus.ToString());

        var main = parts.Count > 0 ? string.Join(" ", parts.Concat(ordered).Where(s => !string.IsNullOrWhiteSpace(s))) : string.Join(" ", ordered);
        if (string.IsNullOrWhiteSpace(main)) return editorial.Count > 0 ? $"[{string.Join(" ", editorial)}]" : "";
        var suffix = editorial.Count > 0 ? $" [{string.Join(" ", editorial)}]" : "";
        return $"({main}){suffix}";
    }

    /// <summary>Idempotente: renderizar 2x produz o mesmo nome.</summary>
    public static bool IsIdempotent(VersionIdentity id, string ext) =>
        RenderFileName(id, ext) == RenderFileName(id, ext);

    private static string Sanitize(string s)
    {
        // Micro-opt: single-pass sem Split+Join (GetInvalidFileNameChars() alocava array por chamada).
        if (string.IsNullOrEmpty(s)) return "";
        var span = s.AsSpan();
        var rented = System.Buffers.ArrayPool<char>.Shared.Rent(Math.Max(16, span.Length));
        try
        {
            var w = 0;
            var lastWasSpace = true;
            foreach (var c in span)
            {
                if (Array.IndexOf(InvalidNameChars, c) >= 0) continue;
                if (char.IsWhiteSpace(c)) { if (!lastWasSpace) rented[w++] = ' '; lastWasSpace = true; }
                else { rented[w++] = c; lastWasSpace = false; }
            }
            var start = 0;
            while (start < w && rented[start] == ' ') start++;
            while (w > start && rented[w - 1] == ' ') w--;
            return new string(rented, start, w - start);
        }
        finally { System.Buffers.ArrayPool<char>.Shared.Return(rented); }
    }
    private static string RemoveDuplicateSeparators(string s)
    {
        // Micro-opt: single-pass (antes: while Contains("  ") → Replace, quadrático em títulos longos).
        // Semântica preservada: colapsa espaços, remove "[]"/"()", Trim — sem segundo colapso.
        if (string.IsNullOrEmpty(s)) return "";
        var span = s.AsSpan();
        var rented = System.Buffers.ArrayPool<char>.Shared.Rent(Math.Max(16, span.Length));
        try
        {
            var w = 0;
            var lastWasSpace = false;
            foreach (var c in span)
            {
                if (c == ' ')
                {
                    if (lastWasSpace) continue;
                    rented[w++] = c; lastWasSpace = true;
                }
                else { rented[w++] = c; lastWasSpace = false; }
            }
            return new string(rented, 0, w).Replace("[]", "").Replace("()", "").Trim();
        }
        finally { System.Buffers.ArrayPool<char>.Shared.Return(rented); }
    }
}
