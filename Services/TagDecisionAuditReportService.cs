using System.Globalization;
using System.IO;
using System.Text;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>
/// Exporta um relatório auditável (CSV) das decisões de tags propostas para um lote,
/// conforme o plano de organização de grandes bibliotecas: arquivo, artista/título
/// atuais e propostos, score de confiança, fonte e ação. Nunca altera arquivos.
/// </summary>
public sealed class TagDecisionAuditReportService
{
    public async Task<TagDecisionAuditReportResult> ExportCsvAsync(
        string path,
        IEnumerable<TrackItem> tracks,
        CancellationToken token = default)
    {
        var snapshot = tracks.ToArray();
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        var rows = 0;
        var tracksWithDecisions = 0;
        var blocked = 0;
        var safe = 0;

        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrWhiteSpace(folder)) Directory.CreateDirectory(folder);

            await using var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(true));
            await writer.WriteLineAsync("Arquivo;Caminho;Artista atual;Artista proposto;Título atual;Título proposto;Álbum atual;Álbum proposto;Gênero atual;Gênero proposto;Score;Fonte;Ação;Permissão;Conflito;Campos");

            foreach (var track in snapshot.OrderBy(value => value.FilePath, StringComparer.OrdinalIgnoreCase))
            {
                token.ThrowIfCancellationRequested();
                var decisions = track.FieldDecisions.ToArray();
                if (decisions.Length > 0) tracksWithDecisions++;

                var artistDecision = decisions.FirstOrDefault(value => value.Field == MetadataField.Artist);
                var titleDecision = decisions.FirstOrDefault(value => value.Field == MetadataField.Title);
                var albumDecision = decisions.FirstOrDefault(value => value.Field == MetadataField.Album);
                var genreDecision = decisions.FirstOrDefault(value => value.Field == MetadataField.Genre);

                var score = decisions.Length > 0 ? decisions.Max(value => value.Confidence) : 0d;
                var sources = decisions.SelectMany(value => value.Evidence)
                    .Select(value => value.Source)
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                var sourceText = sources.Length > 0 ? string.Join(" + ", sources) : "";
                var permissionLabel = decisions.Length > 0
                    ? decisions.Select(value => value.PermissionLabel).Distinct().Aggregate((a, b) => a + " / " + b)
                    : "Sem sugestão";
                var hasConflict = decisions.Any(value => value.HasConflict);
                if (hasConflict) blocked++;
                if (decisions.Any(value => value.Permission == DecisionPermission.SafeForBatch)) safe++;

                var action = decisions.Length == 0
                    ? "Preservar"
                    : hasConflict
                        ? "Revisar (conflito)"
                        : decisions.All(value => value.Permission == DecisionPermission.Blocked)
                            ? "Bloqueado"
                            : decisions.Any(value => value.Permission == DecisionPermission.SafeForBatch)
                                ? "Aplicar lote"
                                : decisions.Any(value => value.Permission == DecisionPermission.ApplyIndividual)
                                    ? "Aplicar individual"
                                    : "Revisar";

                var fields = string.Join(",", decisions.Select(value => value.FieldLabel));

                var row = new[]
                {
                    track.FileName,
                    track.FilePath,
                    track.Artist,
                    artistDecision?.ProposedValue ?? "",
                    track.Title,
                    titleDecision?.ProposedValue ?? "",
                    track.Album,
                    albumDecision?.ProposedValue ?? "",
                    track.Genre,
                    genreDecision?.ProposedValue ?? "",
                    score.ToString("0.00", CultureInfo.InvariantCulture),
                    sourceText,
                    action,
                    permissionLabel,
                    hasConflict ? "Sim" : "Não",
                    fields
                };
                await writer.WriteLineAsync(string.Join(';', row.Select(Escape)));
                rows++;
            }

            await writer.FlushAsync(token);
            await writer.DisposeAsync();
            await stream.DisposeAsync();
            File.Move(temporary, path, true);
            return new TagDecisionAuditReportResult(path, snapshot.Length, rows, tracksWithDecisions, safe, blocked);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
        }
    }

    private static string Escape(string? value)
    {
        var text = value ?? "";
        var trimmed = text.TrimStart();
        if (trimmed.Length > 0 && trimmed[0] is '=' or '+' or '-' or '@') text = "'" + text;
        return $"\"{text.Replace("\"", "\"\"")}\"";
    }
}

public sealed record TagDecisionAuditReportResult(
    string Path,
    int Tracks,
    int Rows,
    int TracksWithDecisions,
    int TracksSafeForBatch,
    int TracksWithConflict);