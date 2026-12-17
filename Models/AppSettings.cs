using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace CueForge.Models;

public sealed class AppSettings : INotifyPropertyChanged
{
    private string _loudnessPreset = "DJ Seguro";
    private int _loudnessTargetLufs = -18;
    private double _loudnessMaximumPeakDb = -1;
    private bool _loudnessUseTruePeak = true;
    private bool _loudnessProtectFromClipping = true;
    [System.Text.Json.Serialization.JsonIgnore]
    public string AcoustIdApiKey { get; set; } = "";
    public bool UseAudDRecognition { get; set; } = true;
    [System.Text.Json.Serialization.JsonIgnore]
    public string AudDApiToken { get; set; } = "";
    public string MusicBrainzContact { get; set; } = "https://github.com/feradomu/TagForge";
    public bool IncludeSubfolders { get; set; } = true;
    public bool CreateSafetyCopy { get; set; } = false;
    // A automação só altera a prévia na tela. Gravar, renomear e remover arquivos
    // continuam sendo ações confirmadas separadamente pelo DJ.
    public bool AutoApplyHighConfidence { get; set; } = true;
    public double AutoApplyThreshold { get; set; } = 95;
    public bool UseDeezerCatalog { get; set; } = true;
    public bool UseAppleCatalog { get; set; } = true;
    public bool UseDiscogsCatalog { get; set; } = true;
    public bool OnlineEcoMode { get; set; } = true;
    public int OnlineMaxCallsPerMinute { get; set; } = 30;
    public int OnlineMaxConcurrent { get; set; } = 2;
    public int OnlineTimeoutSeconds { get; set; } = 5;
    [System.Text.Json.Serialization.JsonIgnore]
    public string DiscogsToken { get; set; } = "";
    public string NvidiaNimModel { get; set; } = "openai/gpt-oss-20b";
    public string ArtistSeparator { get; set; } = "&";
    public bool IncludeBpmInFileName { get; set; }
    public string LoudnessPreset { get => _loudnessPreset; set => Set(ref _loudnessPreset, value); }
    private bool _cleanPromotionalJunkEnabled;
    public bool CleanPromotionalJunkEnabled { get => _cleanPromotionalJunkEnabled; set => Set(ref _cleanPromotionalJunkEnabled, value); }
    private bool _cleanWebsites = true, _cleanEmail = true, _cleanPhones = true, _cleanSocial = true, _cleanDownloads = true, _cleanPoolAnnotations = true;
    public bool CleanWebsites { get => _cleanWebsites; set => Set(ref _cleanWebsites, value); }
    public bool CleanEmail { get => _cleanEmail; set => Set(ref _cleanEmail, value); }
    public bool CleanPhones { get => _cleanPhones; set => Set(ref _cleanPhones, value); }
    public bool CleanSocial { get => _cleanSocial; set => Set(ref _cleanSocial, value); }
    public bool CleanDownloads { get => _cleanDownloads; set => Set(ref _cleanDownloads, value); }
    public bool CleanPoolAnnotations { get => _cleanPoolAnnotations; set => Set(ref _cleanPoolAnnotations, value); }
    public int LoudnessTargetLufs { get => _loudnessTargetLufs; set => Set(ref _loudnessTargetLufs, value); }
    public double LoudnessMaximumPeakDb { get => _loudnessMaximumPeakDb; set => Set(ref _loudnessMaximumPeakDb, value); }
    public bool LoudnessUseTruePeak { get => _loudnessUseTruePeak; set => Set(ref _loudnessUseTruePeak, value); }
    public bool LoudnessProtectFromClipping { get => _loudnessProtectFromClipping; set => Set(ref _loudnessProtectFromClipping, value); }
    public string LoudnessSettingsSummary => $"{LoudnessPreset} · alvo {LoudnessTargetLufs} LUFS · teto {LoudnessMaximumPeakDb:0.0} dBTP · " +
        (LoudnessUseTruePeak ? "true peak" : "sample peak") + " · " +
        (LoudnessProtectFromClipping ? "proteção contra clipping" : "sem proteção contra clipping");
    public string LastFolder { get; set; } = "";
    public string Theme { get; set; } = "Escuro";
    public string IgnoreFolders { get; set; } = "";
    public List<GridColumnLayout> LibraryGridColumns { get; set; } = [];
    public int LibraryGridLayoutVersion { get; set; }
    public string LibraryViewMode { get; set; } = "Essential"; // Essential|Dj|Custom
    public List<SavedLibraryFilter> SavedLibraryFilters { get; set; } = [];
    // V2 — interoperabilidade e saúde
    public string PreferredKeyFormat { get; set; } = "Camelot"; // Camelot|OpenKey|Musical
    public bool SidecarEnabled { get; set; } = false;
    public bool CustomRulesEnabled { get; set; } = true;
    public bool HealthPanelEnabled { get; set; } = true;
    // Offline duplicate engine (Fase 4: constantes nomeadas)
    public bool DuplicateEnablePitchShift { get; set; } = false;
    public float DuplicateHighConfidenceThreshold { get; set; } = 0.95f;
    public float DuplicateMediumConfidenceThreshold { get; set; } = 0.80f;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LoudnessSettingsSummary)));
    }
}

public sealed class GridColumnLayout
{
    public string Key { get; set; } = "";
    public double Width { get; set; }
    public int DisplayIndex { get; set; }
    public bool? IsVisible { get; set; }
}
