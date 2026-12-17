using System.Globalization;
using System.IO;
using System.Text;
using CueForge.Models;

namespace CueForge.Services;

public sealed class AudioQualityReportExportService
{
    public async Task ExportCsvAsync(string path, IEnumerable<TrackItem> tracks, CancellationToken token = default)
    {
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
            await using var writer = new StreamWriter(stream, new UTF8Encoding(true));
            await writer.WriteLineAsync("Prioridade;Ação;Arquivo;Estado;Resumo;Formato;Duração;Loudness;Pico;Fonte");
            foreach (var track in tracks.OrderByDescending(Priority))
            {
                token.ThrowIfCancellationRequested();
                var priority = Priority(track);
                var action = priority >= 3 ? "Revisar antes de processar" : priority == 2 ? "Avaliar normalização" : "Nenhuma ação urgente";
                var fields = new[] { priority.ToString(CultureInfo.InvariantCulture), action, track.FilePath, track.AudioQualityState, track.AudioQualitySummary,
                    track.Format, track.Duration.ToString(), track.LoudnessLufs?.ToString("0.00", CultureInfo.InvariantCulture) ?? "",
                    track.TruePeakDb?.ToString("0.00", CultureInfo.InvariantCulture) ?? "", "", track.AnalysisSource };
                await writer.WriteLineAsync(string.Join(';', fields.Select(Escape)));
            }
            await writer.FlushAsync(token);
            File.Move(temporary, path, true);
        }
        finally { try { if (File.Exists(temporary)) File.Delete(temporary); } catch { } }
    }

    private static string Escape(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
    private static int Priority(TrackItem track) => track.AudioQualityState switch
    {
        "Problema confirmado" => 4,
        "Atenção" => 3,
        "Não foi possível avaliar" => 2,
        _ => 0
    };
}
