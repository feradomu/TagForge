using System.Text;
using System.Text.RegularExpressions;

namespace CueForge.Services;

/// <summary>Compare complete credits only. A space is never a credit boundary.</summary>
public static class CreditDeduplication
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex Separators = new(@"\s*;\s*|\s+(?:&|x|vs\.?|·|-)\s+|\s*,\s+", Options);
    private static readonly Regex Spaces = new(@"\s+");
    private static readonly Regex Groups = new(@"\((?<body>[^()]*)\)|\[(?<body>[^\[\]]*)\]");
    private static readonly Regex Version = new(
        @"\s+(?:(?:extended|club|radio|funk|funk rave|original|vocal|dub)\s+)?(?:remix|rmx|edit|mix|bootleg|rework|flip|mashup|vip)$", Options);
    private static readonly Regex Feature = new(@"^(?:feat\.?|ft\.?|part\.?)\s+", Options);

    public static string Key(string name) => Spaces.Replace(name.Trim().Normalize(NormalizationForm.FormC), " ");

    public static string Names(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        var parts = Separators.Split(value);
        if (parts.Length < 2 || parts.Any(string.IsNullOrWhiteSpace)) return value;
        var separators = Separators.Matches(value);
        // Commas, dashes and collaboration markers may belong to a band name.
        // Only collapse them when both sides repeat the entire credit.
        foreach (Match separator in separators)
        {
            var left = value[..separator.Index];
            var right = value[(separator.Index + separator.Length)..];
            if (Key(left).Equals(Key(right), StringComparison.OrdinalIgnoreCase)) return Names(left);
        }
        if (separators.Any(s => s.Value.Trim() is not ("&" or ";" or "·"))) return value;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var output = new StringBuilder();
        for (var i = 0; i < parts.Length; i++)
        {
            var name = Key(parts[i]);
            if (!seen.Add(name)) continue;
            if (i > 0) output.Append(separators[i - 1].Value);
            output.Append(parts[i]);
        }
        return output.ToString();
    }

    public static string Title(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return title;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = Groups.Replace(title, m =>
        {
            var body = m.Groups["body"].Value.Trim();
            var suffix = Version.Match(body);
            var prefix = Feature.Match(body);
            if (!suffix.Success && !prefix.Success) return m.Value;
            var end = suffix.Success ? suffix.Index : body.Length;
            if (end <= prefix.Length) return m.Value;
            var credit = prefix.Value + Names(body[prefix.Length..end]) + suffix.Value;
            if (!seen.Add(Key(credit))) return "";
            return credit == body ? m.Value : $"{m.Value[0]}{credit}{m.Value[^1]}";
        });
        return result == title ? title : Spaces.Replace(result, " ").Trim();
    }
}
