using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Pipeline de Regex dinâmico para higiene de promo pools.
/// Regras salvas em AppSettings como JSON; templates nativos para DJcity/BPM Supreme/ZipDJ.
/// </summary>
public sealed class CustomRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "";
    public string Pattern { get; set; } = "";
    public string Replacement { get; set; } = "";
    public string TargetField { get; set; } = "Filename"; // Filename|Title|Artist
    public int Order { get; set; }
    public bool IsEnabled { get; set; } = true;
    public string Description { get; set; } = "";
}

public sealed class CustomRuleEngine
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    // Templates nativos — DJ ativa/desativa em AppSettings
    public static IReadOnlyList<CustomRule> DefaultTemplates() => new List<CustomRule>
    {
        new(){ Name="BPM Supreme — BPM do título → tag BPM", Pattern=@"\b(\d{2,3})\s*BPM\b", Replacement="", TargetField="Filename", Order=10, Description="Move 128BPM para tag BPM, remove do título"},
        new(){ Name="BPM Supreme — Key Camelot do título → tag Key", Pattern=@"\b([0-9]{1,2}[AB])\b(?=\s*\.mp3|\s*\[|\s*\()", Replacement="", TargetField="Filename", Order=11, Description="Move 8A para tag Key"},
        new(){ Name="DJcity — prefixo", Pattern=@"^DJcity\s*-\s*", Replacement="", TargetField="Filename", Order=20},
        new(){ Name="ZipDJ — www prefixo", Pattern=@"^www\.zipDJ\.com\s*-\s*", Replacement="", TargetField="Filename", Order=21},
        new(){ Name="E-MusicBR — Big Pack", Pattern=@"\s*\[E-MUSICBR[^\]]*\]|\s*\[Big Pack[^\]]*\]", Replacement="", TargetField="Filename", Order=22},
        new(){ Name="Numeração de pool", Pattern=@"^\s*\d{1,3}[\.\-_ ]+", Replacement="", TargetField="Filename", Order=30},
        new(){ Name="320kbps/bitrate do título", Pattern=@"\s*\[\s*\d{2,3}kbps\s*\]|\b\d{2,3}kbps\b", Replacement="", TargetField="Filename", Order=31},
        new(){ Name="Clean/Dirty preservado → CustomTags", Pattern=@"\[(Clean|Dirty|Explicit)\]", Replacement=" [$1]", TargetField="Filename", Order=40, Description="Mantém Clean mas normaliza para [Clean]"},
        new(){ Name="Site do título", Pattern=@"\bwww\.[^\s]+\b", Replacement="", TargetField="Title", Order=50},
    };

    private readonly List<CustomRule> _rules;
    public CustomRuleEngine(IEnumerable<CustomRule>? rules = null)
        => _rules = (rules ?? DefaultTemplates()).Where(r=>r.IsEnabled).OrderBy(r=>r.Order).ToList();

    public string Apply(string input, string targetField = "Filename")
    {
        var result = input;
        foreach (var rule in _rules.Where(r=>r.TargetField.Equals(targetField, StringComparison.OrdinalIgnoreCase)))
        {
            try { result = Regex.Replace(result, rule.Pattern, rule.Replacement, RegexOptions.IgnoreCase); }
            catch { }
        }
        return Regex.Replace(result, @"\s{2,}", " ").Trim();
    }

    public (string Artist, string Title, string Genre, string Key, double? Bpm) ApplyWithExtraction(string filename)
    {
        var cleaned = Apply(filename, "Filename");
        // Extrai BPM/Key para tags antes de remover
        double? bpm = null;
        var bpmM = Regex.Match(filename, @"\b(\d{2,3})\s*BPM\b", RegexOptions.IgnoreCase);
        if (bpmM.Success && double.TryParse(bpmM.Groups[1].Value, out var b)) bpm = b;
        string? key = null;
        var keyM = Regex.Match(filename, @"\b([0-9]{1,2}[AB])\b", RegexOptions.IgnoreCase);
        if (keyM.Success) key = keyM.Groups[1].Value.ToUpperInvariant();
        // Delega parsing principal ao BatchFilenameParser
        var parser = new BatchFilenameParser();
        var parsed = parser.ParsePath(cleaned + ".mp3");
        return (parsed.Artist, parsed.Title, parsed.GenreTag, key ?? parsed.Key, bpm);
    }

    public static void SaveToSettings(AppSettings settings, IEnumerable<CustomRule> rules)
    {
        // Serializa em arquivo separado para não poluir settings principal
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "custom_rules.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(rules.ToList(), JsonOpts));
    }
    public static IReadOnlyList<CustomRule> LoadFromSettings()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "custom_rules.json");
        if (!File.Exists(path)) return DefaultTemplates();
        try { return JsonSerializer.Deserialize<List<CustomRule>>(File.ReadAllText(path)) ?? DefaultTemplates(); }
        catch { return DefaultTemplates(); }
    }
}
