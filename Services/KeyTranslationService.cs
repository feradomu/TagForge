using System.IO;
namespace CueForge.Services;

/// <summary>
/// Motor de tradução de tonalidade — converte entre Camelot/Open Key/Musical sem reanalisar áudio.
/// Só altera tag visual (TrackItem.Key), nunca BeatTimes/Grid.
/// </summary>
public enum KeyFormat { Camelot, OpenKey, Musical }

public interface IKeyTranslator
{
    KeyFormat Source { get; }
    KeyFormat Target { get; }
    string? Translate(string rawKey);
}

public static class KeyTranslationService
{
    // Tabelas completas: Camelot ↔ Open Key ↔ Musical (sharp/flat)
    private static readonly Dictionary<string, (string Camelot, string OpenKey, string Musical)> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["8B"] = ("8B","8d","C"), ["3B"] = ("3B","3d","C#"), ["10B"] = ("10B","10d","D"), ["5B"] = ("5B","5d","D#"),
        ["12B"] = ("12B","12d","E"), ["7B"] = ("7B","7d","F"), ["2B"] = ("2B","2d","F#"), ["9B"] = ("9B","9d","G"),
        ["4B"] = ("4B","4d","G#"), ["11B"] = ("11B","11d","A"), ["6B"] = ("6B","6d","A#"), ["1B"] = ("1B","1d","B"),
        ["5A"] = ("5A","5m","Cm"), ["12A"] = ("12A","12m","C#m"), ["7A"] = ("7A","7m","Dm"), ["2A"] = ("2A","2m","D#m"),
        ["9A"] = ("9A","9m","Em"), ["4A"] = ("4A","4m","Fm"), ["11A"] = ("11A","11m","F#m"), ["6A"] = ("6A","6m","Gm"),
        ["1A"] = ("1A","1m","G#m"), ["8A"] = ("8A","8m","Am"), ["3A"] = ("3A","3m","A#m"), ["10A"] = ("10A","10m","Bm"),
        // Variações musicais com sustenido/bemol
        ["C"] = ("8B","8d","C"), ["C#"] = ("3B","3d","C#"), ["Db"] = ("3B","3d","C#"), ["D"] = ("10B","10d","D"), ["Eb"] = ("5B","5d","D#"), ["D#"] = ("5B","5d","D#"),
        ["E"] = ("12B","12d","E"), ["F"] = ("7B","7d","F"), ["F#"] = ("2B","2d","F#"), ["Gb"] = ("2B","2d","F#"), ["G"] = ("9B","9d","G"), ["Ab"] = ("4B","4d","G#"), ["G#"] = ("4B","4d","G#"),
        ["A"] = ("11B","11d","A"), ["Bb"] = ("6B","6d","A#"), ["A#"] = ("6B","6d","A#"), ["B"] = ("1B","1d","B"),
        ["Cm"] = ("5A","5m","Cm"), ["C#m"] = ("12A","12m","C#m"), ["Dm"] = ("7A","7m","Dm"), ["Ebm"] = ("2A","2m","D#m"), ["D#m"] = ("2A","2m","D#m"),
        ["Em"] = ("9A","9m","Em"), ["Fm"] = ("4A","4m","Fm"), ["F#m"] = ("11A","11m","F#m"), ["Gm"] = ("6A","6m","Gm"), ["Abm"] = ("1A","1m","G#m"), ["G#m"] = ("1A","1m","G#m"), ["Am"] = ("8A","8m","Am"), ["Bbm"] = ("3A","3m","A#m"), ["A#m"] = ("3A","3m","A#m"), ["Bm"] = ("10A","10m","Bm"),
    };

    public static string? Translate(string rawKey, KeyFormat target)
    {
        if (string.IsNullOrWhiteSpace(rawKey)) return null;
        // Extrai primeiro token Camelot/OpenKey/Musical (ex: "8A · Am" → "8A")
        var token = rawKey.Split(new[]{' ', '·', '/'}, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? rawKey;
        token = token.Trim();
        if (!Map.TryGetValue(token, out var entry)) return null;
        return target switch { KeyFormat.Camelot => entry.Camelot, KeyFormat.OpenKey => entry.OpenKey, KeyFormat.Musical => entry.Musical, _ => null };
    }

    public static string? DetectAndTranslate(string rawKey, KeyFormat target) => Translate(rawKey, target);

    // Batch para lote
    public static IReadOnlyDictionary<string, string?> TranslateBatch(IEnumerable<string> keys, KeyFormat target)
        => keys.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(k=>k, k=>Translate(k, target), StringComparer.OrdinalIgnoreCase);
}

// Translators específicos (Factory Strategy)
public sealed class CamelotTranslator : IKeyTranslator
{
    public KeyFormat Source => KeyFormat.Camelot; public KeyFormat Target => KeyFormat.Camelot;
    public string? Translate(string rawKey) => KeyTranslationService.Translate(rawKey, KeyFormat.Camelot);
}
public sealed class OpenKeyTranslator : IKeyTranslator
{
    public KeyFormat Source => KeyFormat.Camelot; public KeyFormat Target => KeyFormat.OpenKey;
    public string? Translate(string rawKey) => KeyTranslationService.Translate(rawKey, KeyFormat.OpenKey);
}
public sealed class MusicalTranslator : IKeyTranslator
{
    public KeyFormat Source => KeyFormat.Camelot; public KeyFormat Target => KeyFormat.Musical;
    public string? Translate(string rawKey) => KeyTranslationService.Translate(rawKey, KeyFormat.Musical);
}

