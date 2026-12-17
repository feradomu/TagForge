using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>Memória privada e auditável de artistas/remixers confirmados pelo DJ.</summary>
public sealed class EntityLexiconService
{
    private const int SchemaVersion = 1;
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };
    private readonly ConcurrentDictionary<string, TextResolution> _resolutionCache = new(StringComparer.Ordinal);
    private EntityLexiconDocument? _document;
    private long _revision;

    public EntityLexiconService(string? folder = null)
    {
        folder = string.IsNullOrWhiteSpace(folder)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "BaseTagForge")
            : Path.GetFullPath(folder);
        _path = Path.Combine(folder, "lexicon.json");
    }

    public string FilePath => _path;

    public async Task<TextResolution> ResolveAsync(string input, LexiconEntityRole role, CancellationToken token = default)
    {
        var normalized = Normalize(input);
        if (normalized.Length == 0) return None(input, role, "Campo vazio; nenhuma resolução textual executada.");
        var cacheKey = $"{_revision}|{role}|{normalized}";
        if (_resolutionCache.TryGetValue(cacheKey, out var cached)) return cached;

        await _gate.WaitAsync(token);
        try
        {
            var document = await LoadCoreAsync(token);
            var result = ResolveCore(document, input.Trim(), normalized, role);
            _resolutionCache[cacheKey] = result;
            return result;
        }
        finally { _gate.Release(); }
    }

    public async Task ConfirmEntityAsync(string canonical, LexiconEntityRole role, string? observedAlias = null, CancellationToken token = default)
    {
        var normalizedCanonical = Normalize(canonical);
        if (normalizedCanonical.Length == 0) return;
        await _gate.WaitAsync(token);
        try
        {
            var document = await LoadCoreAsync(token);
            var entity = document.Entities.FirstOrDefault(value => value.NormalizedCanonical == normalizedCanonical) ??
                document.Entities.FirstOrDefault(value => value.Aliases.Any(alias => alias.Normalized == normalizedCanonical));
            if (entity is null)
            {
                entity = new LexiconEntity
                {
                    Id = $"ENT-{Guid.NewGuid():N}"[..16].ToUpperInvariant(),
                    Canonical = canonical.Trim(), NormalizedCanonical = normalizedCanonical
                };
                document.Entities.Add(entity);
            }
            entity.Roles.Add(role);
            entity.ConfirmedCount++;
            entity.LastConfirmedUtc = DateTime.UtcNow;

            var aliasValue = observedAlias?.Trim() ?? "";
            var normalizedAlias = Normalize(aliasValue);
            if (normalizedAlias.Length > 0 && normalizedAlias != entity.NormalizedCanonical)
            {
                var alias = entity.Aliases.FirstOrDefault(value => value.Normalized == normalizedAlias);
                if (alias is null)
                {
                    alias = new LexiconAlias { Value = aliasValue, Normalized = normalizedAlias };
                    entity.Aliases.Add(alias);
                }
                alias.ConfirmedCount++;
                alias.LastConfirmedUtc = DateTime.UtcNow;
                document.Rejections.RemoveAll(value => value.Role == role && value.NormalizedInput == normalizedAlias && value.RejectedCanonicalId == entity.Id);
            }
            await SaveCoreAsync(document, token);
        }
        finally { _gate.Release(); }
    }

    public async Task RejectAsync(string input, string entityId, LexiconEntityRole role, CancellationToken token = default)
    {
        var normalized = Normalize(input);
        if (normalized.Length == 0 || string.IsNullOrWhiteSpace(entityId)) return;
        await _gate.WaitAsync(token);
        try
        {
            var document = await LoadCoreAsync(token);
            if (!document.Entities.Any(value => value.Id == entityId)) return;
            if (!document.Rejections.Any(value => value.Role == role && value.NormalizedInput == normalized && value.RejectedCanonicalId == entityId))
                document.Rejections.Add(new LexiconRejection { Role = role, Input = input.Trim(), NormalizedInput = normalized, RejectedCanonicalId = entityId, RejectedUtc = DateTime.UtcNow });
            await SaveCoreAsync(document, token);
        }
        finally { _gate.Release(); }
    }

    public async Task RemoveRejectionAsync(string input, string entityId, LexiconEntityRole role, CancellationToken token = default)
    {
        await _gate.WaitAsync(token);
        try
        {
            var document = await LoadCoreAsync(token);
            if (document.Rejections.RemoveAll(value => value.Role == role && value.NormalizedInput == Normalize(input) && value.RejectedCanonicalId == entityId) > 0)
                await SaveCoreAsync(document, token);
        }
        finally { _gate.Release(); }
    }

    private static TextResolution ResolveCore(EntityLexiconDocument document, string input, string normalized, LexiconEntityRole role)
    {
        var entities = document.Entities.Where(entity => entity.Roles.Contains(role)).ToArray();
        var literal = entities.FirstOrDefault(entity => entity.Canonical.Equals(input, StringComparison.Ordinal));
        if (literal is not null) return Result(TextResolutionKind.ExactCanonical, role, input, literal, 100, 0, "Nome canônico confirmado anteriormente pelo DJ.");
        var literalAlias = entities.FirstOrDefault(entity => entity.Aliases.Any(alias => alias.Value.Equals(input, StringComparison.Ordinal)));
        if (literalAlias is not null) return Result(TextResolutionKind.ExactAlias, role, input, literalAlias, 100, 0, "Alias literal confirmado anteriormente pelo DJ.");
        var normalizedMatch = entities.Where(entity => entity.NormalizedCanonical == normalized || entity.Aliases.Any(alias => alias.Normalized == normalized)).ToArray();
        if (normalizedMatch.Length == 1) return Result(TextResolutionKind.Normalized, role, input, normalizedMatch[0], 100, 0, "Correspondência exata após normalizar caixa, acentos e espaços.");
        if (normalizedMatch.Length > 1) return None(input, role, "Mais de uma entidade possui a mesma forma normalizada; revisão obrigatória.", TextResolutionKind.Ambiguous);

        var meaningful = MeaningfulCore(normalized);
        if (meaningful.Length < 4) return None(input, role, "Nome curto protegido: fuzzy bloqueado; exige alias exato.");
        var tokenCount = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        var candidates = entities
            .Where(entity => !document.Rejections.Any(rejection => rejection.Role == role && rejection.NormalizedInput == normalized && rejection.RejectedCanonicalId == entity.Id))
            .Where(entity => Math.Abs(MeaningfulCore(entity.NormalizedCanonical).Length - meaningful.Length) <= Math.Max(3, meaningful.Length / 3))
            .Where(entity => FirstUsefulCharacter(entity.NormalizedCanonical) == FirstUsefulCharacter(normalized))
            .Select(entity => (Entity: entity, Score: Similarity(normalized, entity), Tokens: entity.NormalizedCanonical.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length))
            .Where(candidate => Math.Abs(candidate.Tokens - tokenCount) <= 1)
            .OrderByDescending(candidate => candidate.Score).ThenByDescending(candidate => candidate.Entity.ConfirmedCount).Take(2).ToArray();
        if (candidates.Length == 0) return None(input, role, "Nenhuma entidade local comparável foi encontrada.");
        var best = candidates[0];
        var runnerUp = candidates.Length > 1 ? candidates[1].Score : 0;
        var minimum = meaningful.Length <= 5 ? 94 : meaningful.Length <= 9 ? 91 : 88;
        var margin = best.Score - runnerUp;
        if (best.Score < minimum) return None(input, role, $"Melhor aproximação ficou abaixo do limite seguro ({best.Score:0.0}% < {minimum}%).");
        if (runnerUp > 0 && margin < 15) return Result(TextResolutionKind.Ambiguous, role, input, best.Entity, best.Score, runnerUp, $"Empate técnico: margem de {margin:0.0} pontos; revisão obrigatória.");
        return Result(TextResolutionKind.FuzzySuggestion, role, input, best.Entity, best.Score, runnerUp,
            $"Sugestão textual; {best.Entity.ConfirmedCount} confirmação(ões) da entidade. Nunca é aplicada automaticamente.");
    }

    private static double Similarity(string input, LexiconEntity entity)
    {
        var values = new[] { entity.NormalizedCanonical }.Concat(entity.Aliases.Select(alias => alias.Normalized));
        return values.Max(candidate =>
        {
            var edit = LevenshteinSimilarity(input, candidate);
            var token = TokenSimilarity(input, candidate);
            // Tokens only reinforce a match. A misspelled multi-word name such as
            // "Tigo Mix" must not be penalized merely because one whole token changed.
            return input.Contains(' ') || candidate.Contains(' ') ? Math.Max(edit, edit * .80 + token * .20) : edit;
        });
    }

    internal static double LevenshteinSimilarity(string left, string right)
    {
        if (left == right) return 100;
        if (left.Length == 0 || right.Length == 0) return 0;
        var previous = Enumerable.Range(0, right.Length + 1).ToArray();
        var current = new int[right.Length + 1];
        for (var i = 1; i <= left.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= right.Length; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (left[i - 1] == right[j - 1] ? 0 : 1));
            (previous, current) = (current, previous);
        }
        // Ratio over the combined length behaves conservatively for very short
        // names (which are blocked separately) while tolerating one insertion in
        // a meaningful multi-token name.
        return Math.Max(0, 100d * (1d - previous[right.Length] / (double)(left.Length + right.Length)));
    }

    private static double TokenSimilarity(string left, string right)
    {
        var a = left.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var b = right.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        return a.Count == 0 || b.Count == 0 ? 0 : 100d * 2 * a.Intersect(b).Count() / (a.Count + b.Count);
    }

    public static string Normalize(string value)
    {
        var decomposed = (value ?? "").Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        return Regex.Replace(builder.ToString(), @"\s+", " ").Trim();
    }

    private static string MeaningfulCore(string value) => Regex.Replace(value, @"^(?:dj|mc)\s+", "", RegexOptions.IgnoreCase).Replace(" ", "");
    private static char FirstUsefulCharacter(string value) => MeaningfulCore(value).FirstOrDefault();
    private static TextResolution Result(TextResolutionKind kind, LexiconEntityRole role, string input, LexiconEntity entity, double score, double runnerUp, string evidence) =>
        new(kind, role, input, entity.Canonical, entity.Id, score, runnerUp, entity.ConfirmedCount, evidence);
    private static TextResolution None(string input, LexiconEntityRole role, string evidence, TextResolutionKind kind = TextResolutionKind.None) =>
        new(kind, role, input, "", "", 0, 0, 0, evidence);

    private async Task<EntityLexiconDocument> LoadCoreAsync(CancellationToken token)
    {
        if (_document is not null) return _document;
        try
        {
            _document = File.Exists(_path)
                ? JsonSerializer.Deserialize<EntityLexiconDocument>(await File.ReadAllTextAsync(_path, token), _json) ?? new()
                : new();
            if (_document.SchemaVersion != SchemaVersion) throw new InvalidDataException($"Versão de léxico não suportada: {_document.SchemaVersion}.");
            foreach (var entity in _document.Entities)
            {
                entity.NormalizedCanonical = Normalize(entity.Canonical);
                foreach (var alias in entity.Aliases) alias.Normalized = Normalize(alias.Value);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            System.Diagnostics.Debug.WriteLine($"Léxico local ignorado: {ex.Message}");
            _document = new();
        }
        return _document;
    }

    private async Task SaveCoreAsync(EntityLexiconDocument document, CancellationToken token)
    {
        document.SchemaVersion = SchemaVersion;
        document.UpdatedUtc = DateTime.UtcNow;
        var folder = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(folder);
        var temporary = _path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(document, _json), Encoding.UTF8, token);
            if (File.Exists(_path))
            {
                var backup = _path + ".bak";
                File.Copy(_path, backup, true);
            }
            File.Move(temporary, _path, true);
            Interlocked.Increment(ref _revision);
            _resolutionCache.Clear();
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        }
    }
}
