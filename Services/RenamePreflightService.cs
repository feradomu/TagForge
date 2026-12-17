using System.IO;
using CueForge.Models;

namespace CueForge.Services;

public sealed class RenamePlanService
{
    public RenamePlan Create(IEnumerable<TrackItem> tracks, bool includeBpm,
        Func<TrackItem, string>? suggestedName = null)
    {
        var items = tracks.Distinct().Select(track =>
        {
            try
            {
                var source = Path.GetFullPath(track.FilePath);
                var folder = Path.GetDirectoryName(source) ?? "";
                var destination = Path.GetFullPath(Path.Combine(folder,
                    suggestedName?.Invoke(track) ?? FileNamingService.BuildFileName(track, includeBpm)));
                if (!File.Exists(source))
                    return new RenamePlanItem(track, source, destination, RenamePlanState.MissingSource, "O arquivo de origem não existe mais");
                if (!IsValidDestination(destination, out var reason))
                    return new RenamePlanItem(track, source, destination, RenamePlanState.InvalidDestination, reason);
                return new RenamePlanItem(track, source, destination, RenamePlanState.Ready, "Pronta para renomear");
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
            {
                return new RenamePlanItem(track, track.FilePath, track.FilePath, RenamePlanState.InvalidDestination,
                    $"Caminho inválido: {ex.Message}");
            }
        }).ToList();

        var duplicateDestinations = items
            .GroupBy(item => item.DestinationPath, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Select(item => item.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Para open format, informa remixer/bootleg/mashup no bloqueio para facilitar crate
        var parser = new BatchFilenameParser();
        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];
            if (item.IsBlocked) continue;
            if (string.Equals(item.SourcePath, item.DestinationPath, StringComparison.Ordinal))
                items[index] = item with { State = RenamePlanState.Unchanged, Reason = "Nome já está correto" };
            else if (duplicateDestinations.Contains(item.DestinationPath))
            {
                var parsed = parser.ParsePath(item.SourcePath);
                var sig = DjVersionTitleGuard.IdentitySignature(item.Track, parsed);
                var detail = string.IsNullOrWhiteSpace(sig) ? "" : $" · identidade: {sig}";
                var group = items.Where(x => x.DestinationPath.Equals(item.DestinationPath, StringComparison.OrdinalIgnoreCase)).ToList();
                var isOpenFormatCollision = group.Any(x => !string.IsNullOrWhiteSpace(parser.ParsePath(x.SourcePath).Remixer)) ||
                                            group.Any(x => parser.ParsePath(x.SourcePath).IsBootleg || parser.ParsePath(x.SourcePath).IsMashup);
                var hint = isOpenFormatCollision
                    ? " — bootlegs/mashups com mesma base mas remixers diferentes devem ter remixer distinto no nome. Verifique (DJ X Bootleg) vs (DJ Y Bootleg)."
                    : "";
                items[index] = item with { State = RenamePlanState.BatchCollision, Reason = $"Duas ou mais faixas geram o mesmo nome{detail}{hint}" };
            }
            else if (File.Exists(item.DestinationPath) &&
                     !string.Equals(item.SourcePath, item.DestinationPath, StringComparison.OrdinalIgnoreCase))
            {
                var parsed = parser.ParsePath(item.SourcePath);
                var isBootleg = parsed.IsBootleg || parsed.IsMashup;
                var hint = isBootleg ? " — verifique se bootleg/mashup local não foi confundido com original." : "";
                items[index] = item with { State = RenamePlanState.DiskCollision, Reason = $"Já existe um arquivo com esse nome{hint}" };
            }
        }

        return new RenamePlan(Guid.NewGuid(), DateTime.UtcNow, items);
    }

    private static bool IsValidDestination(string destination, out string reason)
    {
        var fileName = Path.GetFileName(destination);
        var stem = Path.GetFileNameWithoutExtension(fileName).TrimEnd(' ', '.');
        if (string.IsNullOrWhiteSpace(stem))
        {
            reason = "O nome final ficaria vazio";
            return false;
        }
        var reservedStem = stem.Split('.')[0];
        if (ReservedWindowsNames.Contains(reservedStem))
        {
            reason = $"‘{reservedStem}’ é um nome reservado do Windows";
            return false;
        }
        if (fileName.EndsWith(' ') || fileName.EndsWith('.'))
        {
            reason = "O nome final termina com espaço ou ponto";
            return false;
        }
        if (destination.Length >= 32_760)
        {
            reason = "O caminho final excede o limite seguro do Windows";
            return false;
        }
        reason = "";
        return true;
    }

    private static readonly HashSet<string> ReservedWindowsNames =
        new(["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
             "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"], StringComparer.OrdinalIgnoreCase);
}

public enum RenamePlanState { Ready, Unchanged, DiskCollision, BatchCollision, MissingSource, InvalidDestination }

public sealed record RenamePlanItem(TrackItem Track, string SourcePath, string DestinationPath,
    RenamePlanState State, string Reason)
{
    public bool IsBlocked => State is not RenamePlanState.Ready and not RenamePlanState.Unchanged;
}

public sealed record RenamePlan(Guid Id, DateTime CreatedUtc, IReadOnlyList<RenamePlanItem> Items)
{
    public int ReadyCount => Items.Count(item => item.State == RenamePlanState.Ready);
    public int UnchangedCount => Items.Count(item => item.State == RenamePlanState.Unchanged);
    public int DiskCollisionCount => Items.Count(item => item.State == RenamePlanState.DiskCollision);
    public int BatchCollisionCount => Items.Count(item => item.State == RenamePlanState.BatchCollision);
    public int InvalidCount => Items.Count(item => item.State is RenamePlanState.MissingSource or RenamePlanState.InvalidDestination);
    public int BlockedCount => Items.Count(item => item.IsBlocked);

    public string Summary => $"{ReadyCount:N0} mudança(s) · {UnchangedCount:N0} já correta(s) · " +
        $"{BlockedCount:N0} bloqueio(s) ({DiskCollisionCount:N0} no disco, {BatchCollisionCount:N0} no lote, {InvalidCount:N0} inválido(s))";
}
