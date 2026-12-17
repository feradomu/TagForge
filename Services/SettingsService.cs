using System.IO;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CueForge.Models;

namespace CueForge.Services;

public sealed class SettingsService
{
    private readonly string _path;
    private readonly JsonSerializerOptions _options = new() { WriteIndented = true };

    public SettingsService(string? path = null)
    {
        var folder = path is null
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CueForge")
            : Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(folder);
        _path = path is null ? Path.Combine(folder, "settings.json") : Path.GetFullPath(path);
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_path)) return new AppSettings();
            var json = File.ReadAllText(_path);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, _options) ?? new AppSettings();
            // Estas propriedades eram salvas em texto simples até 2.23.0. São lidas somente
            // para a migração ao Gerenciador de Credenciais e nunca voltam ao JSON.
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty(nameof(AppSettings.AcoustIdApiKey), out var acoustId) && acoustId.ValueKind == JsonValueKind.String)
                settings.AcoustIdApiKey = acoustId.GetString() ?? "";
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            try
            {
                if (File.Exists(_path))
                    File.Copy(_path, _path + $".corrompido-{DateTime.Now:yyyyMMdd-HHmmss}", false);
            }
            catch (Exception backupError) when (backupError is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"Não foi possível preservar os ajustes inválidos: {backupError.Message}");
            }
            Debug.WriteLine($"Ajustes inválidos restaurados para o padrão: {ex.Message}");
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var temp = _path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, _options), new UTF8Encoding(false));
            File.Move(temp, _path, true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Debug.WriteLine(ex.Message); }
        }
    }
}
