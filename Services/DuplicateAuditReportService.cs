using System.Globalization;
using System.IO;
using System.Text;
using CueForge.Models;

namespace CueForge.Services;

public sealed class DuplicateAuditReportService
{
    public async Task<DuplicateAuditReportResult> ExportCsvAsync(
        string path,
        IEnumerable<DuplicateGroup> groups,
        CancellationToken token = default)
    {
        var snapshot = groups.OrderBy(group => group.Id).ToArray();
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        var rows = 0;

        try
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrWhiteSpace(folder)) Directory.CreateDirectory(folder);

            await using var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(true));
            await writer.WriteLineAsync("Grupo;Segurança;Automação;Confiança;Percentual;Tipo;Decisão;Protegida;Referências DJ;Score da cópia;Estado do áudio;Diagnóstico do áudio;Formato;Bitrate kbps;Tamanho bytes;Artista;Título;Arquivo;Caminho;Motivo;Orientação");

            foreach (var group in snapshot)
            {
                foreach (var track in group.Tracks
                             .OrderByDescending(track => track.IsRecommendedKeeper)
                             .ThenByDescending(track => track.DuplicateQualityScore))
                {
                    token.ThrowIfCancellationRequested();
                    var fields = new[]
                    {
                        group.Id.ToString(CultureInfo.InvariantCulture),
                        group.SafetyLabel,
                        group.CanAutoSelect ? "Permitida com confirmação" : "Bloqueada",
                        group.ConfidenceLabel,
                        group.Confidence.ToString("0.00", CultureInfo.InvariantCulture),
                        group.Kind,
                        Decision(track),
                        track.IsCleanupProtected ? "Sim" : "Não",
                        track.DjPlaylistReferenceCount.ToString(CultureInfo.InvariantCulture),
                        track.DuplicateQualityScore.ToString("0", CultureInfo.InvariantCulture),
                        track.AudioQualityState,
                        track.AudioQualitySummary,
                        track.Format,
                        track.Bitrate.ToString(CultureInfo.InvariantCulture),
                        track.FileSize.ToString(CultureInfo.InvariantCulture),
                        track.Artist,
                        track.Title,
                        track.FileName,
                        track.FilePath,
                        group.Reason,
                        group.DecisionGuidance
                    };
                    await writer.WriteLineAsync(string.Join(';', fields.Select(Escape)));
                    rows++;
                }
            }

            await writer.FlushAsync(token);
            await writer.DisposeAsync();
            await stream.DisposeAsync();
            File.Move(temporary, path, true);
            return new DuplicateAuditReportResult(path, snapshot.Length, rows,
                snapshot.Count(group => group.CanAutoSelect),
                snapshot.Count(group => !group.CanAutoSelect),
                snapshot.Sum(group => group.RecoverableBytes));
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
        }
    }

    private static string Decision(TrackItem track) => track.IsCleanupProtected
        ? "PROTEGIDA"
        : track.IsRecommendedKeeper
            ? "MANTER"
            : track.IsMarkedForDeletion
                ? "QUARENTENA"
                : "REVISAR";

    private static string Escape(string? value)
    {
        var text = value ?? "";
        // Evita que nomes/tags vindos de downloads sejam executados como fórmula
        // quando o relatório for aberto no Excel ou em outro editor de planilhas.
        var trimmed = text.TrimStart();
        if (trimmed.Length > 0 && trimmed[0] is '=' or '+' or '-' or '@') text = "'" + text;
        return $"\"{text.Replace("\"", "\"\"")}\"";
    }
}

public sealed record DuplicateAuditReportResult(
    string Path,
    int Groups,
    int Tracks,
    int AutomaticGroups,
    int ReviewGroups,
    long SafelyRecoverableBytes);
