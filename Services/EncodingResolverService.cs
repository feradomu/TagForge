using System.Buffers;
using System.Text;

namespace CueForge.Services;

/// <summary>10.B — Detecta e corrige Mojibake (Ã©→é, Ã£o→ão) antes de catálogos.</summary>
public static class EncodingResolverService
{
    // Micro-opt: cache de Encoding (GetEncoding tem lookup+lock) + SearchValues (SIMD) p/ acentos.
    private static readonly Encoding Latin1 = Encoding.Latin1;
    private static readonly SearchValues<char> Accents = SearchValues.Create("áéíóúãõâêôçÁÉÍÓÚÃÕÂÊÔÇ");

    public static bool IsMojibake(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        // Heurística simples: presença de Ã/Ð + contagem de ? + bytes inválidos UTF-8 re-interpretados
        // Micro-opt: passada única com early-exit (evita Count() O(n) + 2x Contains).
        var questionMarks = 0;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == 'Ã' || c == 'Ð') return true;
            if (c == '?')
            {
                if (++questionMarks > 2 && value.Length > 5) return true;
            }
        }
        return false;
    }

    public static string TryFix(string value)
    {
        if (!IsMojibake(value)) return value;
        try
        {
            // Tenta re-interpretar como bytes ISO-8859-1 → UTF-8
            var bytes = Latin1.GetBytes(value);
            var fixedText = Encoding.UTF8.GetString(bytes);
            // Se fix contém menos Ã e mais acentos, aceita
            if (fixedText.AsSpan().IndexOf('Ã') < 0 && fixedText.AsSpan().IndexOfAny(Accents) >= 0) return fixedText;
        }
        catch { }
        return value;
    }

    public static double MojibakeScore(string value) => IsMojibake(value) ? 0.8 : 0.0;
}
