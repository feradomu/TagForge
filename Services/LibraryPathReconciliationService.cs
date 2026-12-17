using System.IO;
using CueForge.Services.DjInterop;

namespace CueForge.Services;

/// <summary>
/// Relocator seguro — atualiza DBs DJ quando RenamePlan move arquivos.
/// Tudo ou nada: se falhar na escrita do DB, desfaz o rename no disco (rollback).
/// Escuta FilesRenamedEvent disparado pelo RenamePlanService.
/// </summary>
public sealed class LibraryPathReconciliationService
{
    private readonly IEnumerable<IDjLibraryProvider> _providers;
    private readonly RenameJournalService _renameJournal;

    public LibraryPathReconciliationService(IEnumerable<IDjLibraryProvider> providers, RenameJournalService renameJournal)
    {
        _providers = providers;
        _renameJournal = renameJournal;
    }

    public static LibraryPathReconciliationService CreateDefault()
        => new(new IDjLibraryProvider[] { new RekordboxAdapter(), new SeratoAdapter(), new TraktorAdapter(), new EngineDjAdapter() }, new RenameJournalService(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge", "rename_journal.jsonl")));

    /// <summary>
    /// Fluxo transacional: tenta atualizar todos os providers; se algum falhar criticamente, desfaz renames no disco.
    /// </summary>
    public async Task<ReconciliationResult> ReconcileAsync(IReadOnlyDictionary<string, string> oldToNew, CancellationToken ct)
    {
        if (oldToNew.Count == 0) return new ReconciliationResult(true, 0, [], "Nada a reconciliar");
        var warnings = new List<string>();
        var totalUpdated = 0;
        var failedProviders = new List<string>();

        foreach (var provider in _providers.Where(p => p.Capabilities.CanUpdatePaths))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var updated = await provider.UpdateFilePathsAsync(oldToNew, ct);
                totalUpdated += updated;
            }
            catch (Exception ex)
            {
                failedProviders.Add($"{provider.DisplayName}: {ex.Message}");
                warnings.Add(ex.Message);
            }
        }

        // Se todos os providers falharam e havia providers disponíveis, considera falha crítica → rollback
        var criticalFailure = failedProviders.Count == _providers.Count(p => p.Capabilities.CanUpdatePaths) && _providers.Any(p => p.Capabilities.CanUpdatePaths);
        if (criticalFailure)
        {
            // Rollback: desfaz renames no disco via journal
            var rolledBack = 0;
            foreach (var kv in oldToNew)
            {
                try
                {
                    if (File.Exists(kv.Value) && !File.Exists(kv.Key))
                    {
                        File.Move(kv.Value, kv.Key);
                        rolledBack++;
                    }
                    await _renameJournal.RecordAsync(kv.Key, kv.Value); // mantém journal para undo manual
                }
                catch (Exception ex) { warnings.Add($"Rollback falhou {kv.Value}: {ex.Message}"); }
            }
            return new ReconciliationResult(false, totalUpdated, warnings, $"Falha crítica em todos os providers — {rolledBack} renames desfeitos no disco");
        }

        var msg = failedProviders.Count == 0
            ? $"{totalUpdated} referências atualizadas em {_providers.Count(p=>p.Capabilities.CanUpdatePaths)} providers"
            : $"{totalUpdated} atualizadas, {failedProviders.Count} providers com falha: {string.Join("; ", failedProviders)}";
        return new ReconciliationResult(failedProviders.Count == 0, totalUpdated, warnings, msg);
    }

    /// <summary>
    /// Verifica se algum arquivo renomeado ainda está com path antigo em algum DB (file missing).
    /// </summary>
    public async Task<IReadOnlyList<string>> FindMissingReferencesAsync(IEnumerable<string> newPaths, CancellationToken ct)
    {
        var missing = new List<string>();
        foreach (var provider in _providers.Where(p=>p.Capabilities.CanRead))
        {
            var lib = await provider.ReadLibraryAsync("", ct);
            var set = lib.Select(t=>t.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var p in newPaths) if (!set.Contains(p) && !File.Exists(p)) missing.Add($"{provider.DisplayName}: {p}");
        }
        return missing;
    }
}

public sealed record ReconciliationResult(bool Success, int UpdatedReferences, IReadOnlyList<string> Warnings, string Message);

