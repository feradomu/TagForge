using System.Collections.Concurrent;

namespace CueForge.Services;

/// <summary>22.B — Aprende regra local após 3 correções idênticas do usuário.</summary>
public sealed class LocalFeedbackLoopService
{
    private readonly ConcurrentDictionary<string,int> _corrections = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string,string> _rules = new(StringComparer.OrdinalIgnoreCase);

    public void Record(string apiValue, string userValue)
    {
        if (string.IsNullOrWhiteSpace(apiValue) || string.IsNullOrWhiteSpace(userValue) || apiValue.Equals(userValue, StringComparison.OrdinalIgnoreCase)) return;
        var key = $"{apiValue}→{userValue}";
        var count = _corrections.AddOrUpdate(key, 1, (_, c) => c + 1);
        if (count >= 3) _rules[apiValue] = userValue;
    }

    public bool TryApply(string apiValue, out string corrected)
    {
        return _rules.TryGetValue(apiValue, out corrected!);
    }
}
