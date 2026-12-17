using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using System.Windows.Threading;
using CueForge.Models;
using CueForge.Services;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using WpfMessageBox = System.Windows.MessageBox;
using WpfSaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace CueForge;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    // A versão 3 descarta larguras antigas incompatíveis e restaura as colunas
    // padrão da biblioteca após a reorganização visual.
    private const int LibraryGridLayoutVersion = 4;
    private readonly TagService _tagService = new();
    private readonly MusicBrainzService _musicBrainz = new();
    private readonly FingerprintService _fingerprint = new();
    private readonly CatalogService _catalog = new();
    private readonly AudDRecognitionService _audd = new();
    private readonly SmartTagService _smartTag;
    private readonly NvidiaNimTagReviewService _nimReview = new();
    private readonly SecureApiKeyStore _secureApiKeys = new();
    private readonly LoudnessService _loudness = new();
    private readonly AudioQualityService _audioQuality = new();
    private readonly AudioMasteringRecommendationService _masteringRecommendations = new();
    private readonly AudioQualityReportExportService _qualityReportExport = new();
    private readonly DuplicateAuditReportService _duplicateAuditReport = new();
    private readonly DuplicateQuarantineService _duplicateQuarantine = new();
    private readonly LibraryIntelligenceService _libraryIntelligence = new();
    private readonly AudioConversionService _audioConversion = new();
    private readonly SettingsService _settingsService = new(UiPreviewMode is null ? null :
        Path.Combine(Path.GetTempPath(), "TagForge-ui-preview", Environment.ProcessId.ToString(), "settings.json"));
    private readonly DuplicateService _duplicateService;
    private readonly DjAnalysisCacheService _djCache = new();
    private readonly LibrarySessionService _librarySession = new();
    private readonly LibraryImportService _libraryImport;
    private readonly DjExportService _djExport = new();
    private readonly RekordboxImportService _rekordboxImport = new();
    private readonly RekordboxProtectionService _rekordboxProtection = new();
    private readonly RekordboxDuplicateRelinkService _rekordboxDuplicateRelink = new();
    private readonly RekordboxXmlValidationService _rekordboxXmlValidation = new();
    private readonly VirtualDjExportService _virtualDjExport = new();
    private readonly BatchFilenameParser _filenameParser = new();
    private readonly DjVersionIntelligenceService _versionIntelligence = new();
    private readonly TrackFamilyService _trackFamilies = new();
    private readonly BaseTagForgeService _baseTagForge = new();
    private readonly EntityLexiconService _entityLexicon = new();
    private readonly FieldDecisionEngine _fieldDecisions = new();
    private readonly OperationJournalService _operationJournal = new();
    private readonly RenameJournalService _renameJournal = new();
    private readonly RenamePlanService _renamePlans = new();
    private readonly RenameExecutionService _renameExecution;
    private readonly TagHistoryService _tagHistory = new();
    private readonly WaveformService _waveforms = new();
    private readonly CorrectionLogService _corrections = new();
    private readonly LocalFeedbackLoopService _feedbackLoop = new();
    private readonly MediaPlayer _player = new();
    private readonly Dictionary<string, TagSnapshot> _lastWrite = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _operationCancellation;
    private FileSystemWatcher? _watcher;
    private TrackItem? _currentTrack;
    private string _currentFolder = "Nenhuma pasta adicionada";
    private string _statusMessage = "Adicione uma pasta para começar.";
    private double _progressValue;
    private bool _isBusy;
    private string? _playingPath;
    private bool _playerPaused;
    private List<DuplicateGroup> _duplicateGroups = [];
    private int _protectedTrackCount;
    private string _duplicateAnalysisDetails = "Selecione uma pasta para iniciar a verificação.";
    private int _sessionRestoredCount;
    private int _sessionRereadCount;
    private readonly HashSet<string> _rekordboxProtectedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _virtualDjProtectedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _rekordboxPlaylistCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _virtualDjPlaylistCounts = new(StringComparer.OrdinalIgnoreCase);
    private string _rekordboxXmlPath = "";
    private CuePoint? _selectedCue;
    private bool _showCompatibleOnly;
    private double _mixBpmTolerance = 6;
    private bool _snapCuesToGrid = true;
    private string _nvidiaNimApiKey = "";
    private CuePoint? _timelineDraggingCue;
    private BeatGridDragTarget? _timelineDraggingBeat;
    private BeatGridDragTarget? _lastSelectedBeat;
    private CancellationTokenSource? _waveformCancellation;
    private CancellationTokenSource? _artworkCancellation;
    private WaveformData _timelineWaveform = WaveformData.Empty;
    private double _timelineZoom = 1;
    private double _timelineViewStart;
    private System.Windows.Shapes.Line? _playheadLine;
    private readonly DispatcherTimer _playheadTimer = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly DispatcherTimer _searchDebounce = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private readonly DispatcherTimer _gridLayoutSaveDebounce = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private bool _restoringGridLayout;

    public BulkObservableCollection<TrackItem> Tracks { get; } = [];
    public ICollectionView TracksView { get; }
    public AppSettings Settings { get; }
    public TrackItem? CurrentTrack
    {
        get => _currentTrack;
        private set
        {
            var previous = _currentTrack;
            if (!Set(ref _currentTrack, value)) return;
            if (previous is not null)
            {
                previous.PropertyChanged -= CurrentTrack_PropertyChanged;
                if (string.IsNullOrWhiteSpace(previous.PendingArtworkPath)) previous.Artwork = null;
            }
            if (value is not null)
            {
                value.PropertyChanged += CurrentTrack_PropertyChanged;
                UpdateNamePreview(value);
            }
            if (ShowCompatibleOnly) TracksView?.Refresh();
            OnPropertyChanged(nameof(SelectedTrackSummary));
            OnPropertyChanged(nameof(CurrentDuplicateGroupTracks));
            OnPropertyChanged(nameof(CurrentDuplicateGroupSummary));
            _ = LoadArtworkAsync(value);
        }
    }
    public CuePoint? SelectedCue { get => _selectedCue; private set => Set(ref _selectedCue, value); }
    public bool ShowCompatibleOnly { get => _showCompatibleOnly; set { if (Set(ref _showCompatibleOnly, value)) TracksView?.Refresh(); } }
    public double MixBpmTolerance { get => _mixBpmTolerance; set { if (Set(ref _mixBpmTolerance, Math.Clamp(value, 1, 20))) TracksView?.Refresh(); } }
    public bool SnapCuesToGrid { get => _snapCuesToGrid; set => Set(ref _snapCuesToGrid, value); }
    public double TimelineZoom
    {
        get => _timelineZoom;
        set
        {
            var next = Math.Clamp(value, 1, 16);
            if (!Set(ref _timelineZoom, next)) return;
            ClampTimelineView();
            OnPropertyChanged(nameof(TimelineViewText));
            RenderTimeline();
        }
    }
    public string TimelineViewText => TimelineZoom <= 1.01 ? "Faixa inteira" : $"Zoom {TimelineZoom:0.#}×";
    public string SelectedTrackSummary => CurrentTrack is null
        ? "Selecione uma faixa para ver o centro de controle."
        : $"{CurrentTrack.Artist} — {CurrentTrack.Title}";
    public string CurrentFolder
    {
        get => _currentFolder;
        private set
        {
            if (Set(ref _currentFolder, value)) OnPropertyChanged(nameof(DuplicateFolderSummary));
        }
    }
    public string DuplicateFolderSummary => Directory.Exists(CurrentFolder)
        ? $"Pasta selecionada: {CurrentFolder}"
        : "Pasta selecionada: nenhuma";
    public string DuplicateAnalysisDetails { get => _duplicateAnalysisDetails; private set => Set(ref _duplicateAnalysisDetails, value); }
    public string StatusMessage { get => _statusMessage; private set => Set(ref _statusMessage, value); }
    public double ProgressValue { get => _progressValue; private set => Set(ref _progressValue, value); }
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }
    public string LibrarySummary => $"{Tracks.Count:N0} faixa{(Tracks.Count == 1 ? "" : "s")}";
    public string LibraryMemorySummary => Tracks.Count == 0
        ? "Memória da pasta: será criada no primeiro carregamento."
        : _sessionRestoredCount > 0
            ? $"Memória da pasta: {_sessionRestoredCount:N0} reaproveitada(s) · {_sessionRereadCount:N0} nova(s) ou alterada(s) relida(s)."
            : $"Memória da pasta: {_sessionRereadCount:N0} faixa(s) registrada(s) para a próxima abertura.";
    private IReadOnlyList<TrackItem> _reviewCache = [];
    private bool _reviewDirty = true;
    public IReadOnlyList<TrackItem> ReviewTracks
    {
        get
        {
            if (_reviewDirty)
            {
                _reviewCache = Tracks.Where(NeedsReview).ToArray();
                _reviewDirty = false;
            }
            return _reviewCache;
        }
    }
    private void InvalidateReviewCache() => _reviewDirty = true;
    public string ReviewQueueSummary => ReviewTracks.Count == 0
        ? "Nenhuma revisão pendente"
        : $"{ReviewTracks.Count:N0} para revisar";
    public string FilteredLibrarySummary { get; private set; } = "";
    public string DuplicatesSummary => _duplicateGroups.Count == 0
        ? (_protectedTrackCount > 0 ? $"Nenhuma duplicada · {_protectedTrackCount:N0} protegida(s)" : "Duplicadas ainda não analisadas")
        : $"{_duplicateGroups.Count:N0} grupo(s) · {_duplicateGroups.Sum(g => g.Tracks.Count - 1):N0} cópia(s) · {_protectedTrackCount:N0} protegida(s)";
    public string RecoverableSpaceText => _duplicateGroups.Count == 0 ? "Execute a análise para calcular o espaço recuperável." : $"Espaço recuperável estimado: {FormatSize(_duplicateGroups.Sum(g => g.RecoverableBytes))}";

    public IReadOnlyList<TrackItem> CurrentDuplicateGroupTracks => CurrentTrack is null || CurrentTrack.DuplicateGroupId == 0
        ? []
        : _duplicateGroups.FirstOrDefault(group => group.Id == CurrentTrack.DuplicateGroupId)?.Tracks ?? [];
    public string CurrentDuplicateGroupSummary
    {
        get
        {
            var group = CurrentTrack is null ? null : _duplicateGroups.FirstOrDefault(value => value.Id == CurrentTrack.DuplicateGroupId);
            if (group is null) return "Selecione uma duplicata na biblioteca.";
            var protectedCount = group.Tracks.Count(track => track.IsCleanupProtected);
            var removalCount = group.Tracks.Count(track => track.IsMarkedForDeletion && !track.IsRecommendedKeeper && !track.IsCleanupProtected);
            return $"Grupo {group.Id} · {group.Tracks.Count} cópias · {group.SafetyLabel} · {protectedCount} protegida(s) · {removalCount} para quarentena\n{group.DecisionGuidance}";
        }
    }

    public MainWindow()
    {
        _duplicateService = new DuplicateService(_fingerprint.FpcalcPath);
        _smartTag = new SmartTagService(_musicBrainz, _fingerprint, _catalog, _audd);
        _libraryImport = new LibraryImportService(_tagService, _librarySession);
        _renameExecution = new RenameExecutionService(_tagService, _tagHistory, _baseTagForge, _operationJournal, _renameJournal);
        Settings = _settingsService.Load();
        Settings.ArtistSeparator = Settings.ArtistSeparator == ";" ? ";" : "&";
        NormalizeLoudnessSettings();
        if (UiPreviewMode is null) LoadAndMigrateProtectedApiSecrets();
        _tagService.ArtistSeparator = Settings.ArtistSeparator;
        TracksView = new ListCollectionView(Tracks) { Filter = FilterTrack };
        DuplicateTracksView = new ListCollectionView(Tracks)
        {
            Filter = item => item is TrackItem track && _visibleDuplicateGroupIds.Contains(track.DuplicateGroupId)
        };
        DuplicateTracksView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(TrackItem.DuplicateGroupId)));
        VolumeTracksView = new ListCollectionView(Tracks) { Filter = FilterVolumeTrack };
        Tracks.CollectionChanged += (_, _) => InvalidateReviewCache();
        InitializeComponent();
        DataContext = this;
        InitializeLibraryFilters();
        RestoreTracksGridLayout();
        _gridLayoutSaveDebounce.Tick += (_, _) =>
        {
            _gridLayoutSaveDebounce.Stop();
            SaveTracksGridLayout();
        };
        _playheadTimer.Tick += (_, _) => UpdatePlayhead();
        _playheadTimer.Start();
        if (UiPreviewMode is null) LoadProviderCredentials();
        ApplyTheme(Settings.Theme);
        _musicBrainz.SetContact(Settings.MusicBrainzContact);
        Closing += OnClosing;
        if (UiPreviewMode is null) Loaded += InitializeApplicationOnLoaded;
#if DEBUG
        else Dispatcher.BeginInvoke(() => LoadReviewPreview(UiPreviewMode == "1"));
#endif
    }

    private static string? UiPreviewMode { get; } =
#if DEBUG
        Environment.GetEnvironmentVariable("TAGFORGE_UI_PREVIEW") is "1" or "library"
            ? Environment.GetEnvironmentVariable("TAGFORGE_UI_PREVIEW") : null;
#else
        null;
#endif

    private void LoadProviderCredentials()
    {
        AcoustIdKeyBox.Password = Settings.AcoustIdApiKey;
        OrganizeAcoustIdKeyBox.Password = Settings.AcoustIdApiKey;
        try { Settings.DiscogsToken = _secureApiKeys.LoadDiscogsToken(); }
        catch (Exception ex) { Debug.WriteLine($"Não foi possível ler o token Discogs protegido: {ex.Message}"); }
        DiscogsTokenBox.Password = Settings.DiscogsToken;
        try { Settings.AudDApiToken = _secureApiKeys.LoadAudDKey(); }
        catch (Exception ex) { Debug.WriteLine($"Não foi possível ler a chave AudD protegida: {ex.Message}"); }
        AudDApiTokenBox.Password = Settings.AudDApiToken;
        try { _nvidiaNimApiKey = _secureApiKeys.LoadNvidiaNimKey(); }
        catch (Exception ex) { Debug.WriteLine($"Não foi possível ler a chave NVIDIA NIM protegida: {ex.Message}"); }
        NvidiaNimKeyBox.Password = _nvidiaNimApiKey;
        try { _secureApiKeys.DeleteLegacyOpenAiKey(); }
        catch (Exception ex) { Debug.WriteLine($"Não foi possível remover a credencial antiga da OpenAI: {ex.Message}"); }
    }

    private void LoadAndMigrateProtectedApiSecrets()
    {
        var legacyAcoustId = Settings.AcoustIdApiKey;
        try
        {
            var acoustId = _secureApiKeys.LoadAcoustIdKey();
            if (string.IsNullOrWhiteSpace(acoustId) && !string.IsNullOrWhiteSpace(legacyAcoustId))
            {
                _secureApiKeys.SaveAcoustIdKey(legacyAcoustId);
                acoustId = _secureApiKeys.LoadAcoustIdKey();
                if (!string.Equals(acoustId, legacyAcoustId.Trim(), StringComparison.Ordinal))
                    throw new InvalidOperationException("O Windows não confirmou a migração da chave AcoustID.");
            }

            Settings.AcoustIdApiKey = acoustId;
            _secureApiKeys.DeleteLegacySoundCloudToken();
            if (!string.IsNullOrWhiteSpace(legacyAcoustId))
                _settingsService.Save(Settings);
        }
        catch (Exception ex)
        {
            Settings.AcoustIdApiKey = legacyAcoustId;
            System.Diagnostics.Debug.WriteLine($"Credenciais legadas mantidas apenas em memória porque a migração falhou: {ex.Message}");
        }
    }

    private void RestoreTracksGridLayout()
    {
        _restoringGridLayout = true;
        try
        {
            var columns = TracksGrid.Columns.Where(column => column != SelectColumn)
                .ToDictionary(column => column.SortMemberPath, StringComparer.OrdinalIgnoreCase);
            var savedColumns = Settings.LibraryGridColumns ?? [];
            var layoutIsCompatible = Settings.LibraryGridLayoutVersion == LibraryGridLayoutVersion &&
                                     savedColumns.Count == columns.Count &&
                                     savedColumns.All(saved => columns.ContainsKey(saved.Key) && double.IsFinite(saved.Width) && saved.Width >= 20 && saved.Width <= 2400) &&
                                     savedColumns.Select(saved => saved.DisplayIndex).Order().SequenceEqual(Enumerable.Range(1, columns.Count));
            if (!layoutIsCompatible)
            {
                Settings.LibraryGridColumns = [];
                Settings.LibraryGridLayoutVersion = LibraryGridLayoutVersion;
                Settings.LibraryViewMode = "Essential";
                SelectColumn.DisplayIndex = 0;
                return;
            }
            foreach (var saved in savedColumns)
            {
                if (!columns.TryGetValue(saved.Key, out var column)) continue;
                if (double.IsFinite(saved.Width) && saved.Width >= column.MinWidth)
                    column.Width = new DataGridLength(saved.Width, DataGridLengthUnitType.Pixel);
                column.Visibility = saved.IsVisible == false ? Visibility.Collapsed : Visibility.Visible;
            }
            foreach (var saved in savedColumns.OrderBy(value => value.DisplayIndex))
            {
                if (!columns.TryGetValue(saved.Key, out var column)) continue;
                column.DisplayIndex = Math.Clamp(saved.DisplayIndex, 1, TracksGrid.Columns.Count - 1);
            }
            SelectColumn.DisplayIndex = 0;
            if (Settings.LibraryViewMode is not "Essential" and not "Dj" and not "Custom")
                Settings.LibraryViewMode = "Essential";
            ApplyLibraryViewMode(save: false);
        }
        finally { _restoringGridLayout = false; }
    }

    private void ResetTracksGridColumns_Click(object sender, RoutedEventArgs e)
    {
        _restoringGridLayout = true;
        try
        {
            Settings.LibraryGridColumns = [];
            Settings.LibraryGridLayoutVersion = LibraryGridLayoutVersion;
            var order = new[] { "FileName", "Artist", "Title", "Album", "Year", "Genre", "TrackNumber", "Bitrate", "Duration", "Rating", "NewFileNamePreview", "Bpm", "Key", "EnergyLevel", "CueSummary", "Suggestion.ChoiceLabel", "VersionAssessmentSummary", "FamilySummary", "Status" };
            for (var index = 0; index < order.Length; index++)
                TracksGrid.Columns.First(column => column.SortMemberPath == order[index]).DisplayIndex = index + 1;
            SelectColumn.DisplayIndex = 0;
            var widths = new Dictionary<string, DataGridLength>(StringComparer.OrdinalIgnoreCase)
            {
                ["FileName"] = new(1.45, DataGridLengthUnitType.Star), ["NewFileNamePreview"] = new(1.45, DataGridLengthUnitType.Star),
                ["Artist"] = new(1.1, DataGridLengthUnitType.Star), ["Title"] = new(1.35, DataGridLengthUnitType.Star),
                ["Album"] = new(1.1, DataGridLengthUnitType.Star), ["Year"] = new(62), ["Genre"] = new(1, DataGridLengthUnitType.Star),
                ["TrackNumber"] = new(62), ["Bitrate"] = new(72), ["Bpm"] = new(68), ["Key"] = new(70), ["EnergyLevel"] = new(96), ["CueSummary"] = new(70),
                ["Duration"] = new(82), ["Rating"] = new(44), ["Suggestion.ChoiceLabel"] = new(1.25, DataGridLengthUnitType.Star),
                ["VersionAssessmentSummary"] = new(1, DataGridLengthUnitType.Star), ["FamilySummary"] = new(.9, DataGridLengthUnitType.Star),
                ["Status"] = new(1, DataGridLengthUnitType.Star)
            };
            foreach (var column in TracksGrid.Columns.Where(column => column != SelectColumn)) column.Width = widths[column.SortMemberPath];
            Settings.LibraryViewMode = "Essential";
            LibraryViewMode.SelectedValue = "Essential";
            ApplyLibraryViewMode(save: false);
            _settingsService.Save(Settings);
            StatusMessage = "Ordem e larguras da biblioteca foram restauradas.";
        }
        finally { _restoringGridLayout = false; }
    }

    private void LibraryViewMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TracksGrid is null || _restoringGridLayout) return;
        ApplyLibraryViewMode();
    }

    private void ApplyLibraryViewMode(bool save = true)
    {
        if (TracksGrid is null || Settings.LibraryViewMode == "Custom") return;

        var essential = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "FileName", "Artist", "Title", "Album", "Year", "Genre", "TrackNumber", "Bitrate", "Duration", "Rating"
        };
        var detailed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "FileName", "NewFileNamePreview", "Artist", "Title", "Bpm", "Key", "EnergyLevel", "CueSummary", "Duration", "Rating",
            "Suggestion.ChoiceLabel", "VersionAssessmentSummary", "FamilySummary", "Status"
        };
        var visible = Settings.LibraryViewMode == "Dj" ? detailed : essential;
        foreach (var column in TracksGrid.Columns.Where(column => column != SelectColumn))
            column.Visibility = visible.Contains(column.SortMemberPath) ? Visibility.Visible : Visibility.Collapsed;

        if (save) SaveTracksGridLayout();
    }

    private void ConfigureLibraryColumns_Click(object sender, RoutedEventArgs e)
    {
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = sender as UIElement, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var column in TracksGrid.Columns.Where(column => column != SelectColumn))
        {
            var captured = column;
            var label = captured.Header?.ToString()?.Replace("·", " ") ?? captured.SortMemberPath;
            var item = new System.Windows.Controls.MenuItem { Header = label, IsCheckable = true, IsChecked = captured.Visibility == Visibility.Visible };
            item.Click += (_, _) =>
            {
                captured.Visibility = item.IsChecked ? Visibility.Visible : Visibility.Collapsed;
                Settings.LibraryViewMode = "Custom";
                LibraryViewMode.SelectedValue = "Custom";
                SaveTracksGridLayout();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void TracksGrid_ColumnReordered(object sender, DataGridColumnEventArgs e)
    {
        SelectColumn.DisplayIndex = 0;
        ScheduleGridLayoutSave();
    }

    private void TracksGrid_ColumnHeaderDragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e) => ScheduleGridLayoutSave();

    private void ScheduleGridLayoutSave()
    {
        if (_restoringGridLayout) return;
        _gridLayoutSaveDebounce.Stop();
        _gridLayoutSaveDebounce.Start();
    }

    private void SaveTracksGridLayout()
    {
        if (_restoringGridLayout || TracksGrid is null) return;
        Settings.LibraryGridColumns = TracksGrid.Columns
            .Where(column => column != SelectColumn && !string.IsNullOrWhiteSpace(column.SortMemberPath))
            .Select(column => new GridColumnLayout
            {
                Key = column.SortMemberPath,
                Width = Math.Max(column.MinWidth, column.ActualWidth),
                DisplayIndex = column.DisplayIndex,
                IsVisible = column.Visibility == Visibility.Visible
            }).ToList();
        Settings.LibraryGridLayoutVersion = LibraryGridLayoutVersion;
        try { _settingsService.Save(Settings); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Layout da grade não salvo: {ex.Message}"); }
    }

    private async void InitializeApplicationOnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= InitializeApplicationOnLoaded;
        if (Environment.GetEnvironmentVariable("TAGFORGE_SKIP_STARTUP_RECOVERY") != "1")
            await OfferInterruptedOperationRecoveryAsync();
        if (Environment.GetEnvironmentVariable("TAGFORGE_SKIP_LIBRARY_RESUME") != "1" &&
            Directory.Exists(Settings.LastFolder))
        {
            CurrentFolder = Settings.LastFolder;
            await LoadFolderAsync(Settings.LastFolder);
        }
    }

    private async Task OfferInterruptedOperationRecoveryAsync()
    {
        try
        {
            var interrupted = (await _operationJournal.ListAsync())
                .FirstOrDefault(operation => operation.State is JournalOperationState.Prepared or JournalOperationState.Running or JournalOperationState.RollingBack);
            if (interrupted is null) return;
            var answer = WpfMessageBox.Show(
                $"O TagForge encontrou uma operação que não chegou ao fim:\n\n{interrupted.Description}\n" +
                $"Iniciada em {interrupted.StartedUtc.ToLocalTime():g}.\n\nDeseja restaurar os arquivos registrados antes de continuar?",
                "Recuperar operação interrompida", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
            {
                StatusMessage = "Existe uma operação interrompida no histórico; nenhuma recuperação foi executada.";
                return;
            }
            if (!BeginOperation("Recuperando operação interrompida…")) return;
            try
            {
                var result = await _operationJournal.RollbackTagsAsync(interrupted.Id, _tagService, _operationCancellation!.Token);
                StatusMessage = $"Recuperação concluída: {result.Message}";
                Info($"Recuperação da operação interrompida concluída.\n\n{result.Message}");
            }
            finally { EndOperation(); }
        }
        catch (OperationCanceledException) { StatusMessage = "Recuperação cancelada."; }
        catch (Exception ex) { ShowError("Não foi possível recuperar a operação interrompida.", ex); }
    }

#if DEBUG
    private void LoadReviewPreview(bool showReview)
    {
        var remix = new TrackItem
        {
            FilePath = @"C:\Preview\Danada Me Ligando - Remix DJ Fulano.mp3",
            Artist = "Bill do Piseiro", Title = "Danada Me Ligando (DJ Fulano Remix)", Genre = "Piseiro",
            Status = "Versão independente · revisar", VersionClassification = "Provável remix/bootleg independente",
            VersionConfidence = 91, VersionEvidence = "A música-base foi reconhecida; o remixer veio do nome local e foi preservado.",
            CustomTags = "DJ Fulano · Remix", Bpm = 126, Key = "8A", EnergyLevel = 7, Format = "mp3",
            HasEmbeddedArtwork = true, DjPlaylistReferenceCount = 1, IsCleanupProtected = true
        };
        var first = new MetadataCandidate
        {
            Artist = "Bill do Piseiro", Title = "Danada Me Ligando (DJ Fulano Remix)", Genre = "Piseiro", Year = 2023,
            Confidence = 96, Source = "AcoustID + MusicBrainz + Deezer", EvidenceLevel = "PROVÁVEL",
            FingerprintConfidence = 94, MatchReason = "música-base, duração e três fontes concordam"
        };
        var second = new MetadataCandidate
        {
            Artist = "Bill do Piseiro", Title = "Danada Me Ligando", Genre = "Piseiro", Year = 2023,
            Confidence = 89, Source = "Apple + Deezer", EvidenceLevel = "REVISAR",
            MatchReason = "resultado comercial sem o remixer indicado no arquivo"
        };
        SetSuggestions(remix, [first, second]);
        remix.Original = remix.Snapshot();

        var safe = new TrackItem
        {
            FilePath = @"C:\Preview\Ágata - Órbita.flac", Artist = "Ágata", Title = "Órbita",
            Status = "Campos seguros aplicados — aguardando gravação", Genre = "Deep House",
            Bpm = 120, Key = "8A", EnergyLevel = 4, Format = "flac", HasEmbeddedArtwork = false,
            LoudnessLufs = -17.5, ReplayGainApplied = true, IsRecommendedKeeper = true, DuplicateGroupId = 1
        };
        var ambiguous = new TrackItem
        {
            FilePath = @"C:\Preview\Mashup desconhecido.mp3", Artist = "", Title = "Mashup desconhecido",
            Status = "Nome ambíguo · revisar sugestão", VersionClassification = "Mashup detectado · revisão obrigatória",
            VersionConfidence = 74, VersionEvidence = "Dois possíveis artistas aparecem no mesmo nome.",
            Format = "mp3", HasEmbeddedArtwork = false, AudioQualityState = "Atenção"
        };
        var copy = new TrackItem
        {
            FilePath = @"C:\Preview\Ágata - Órbita (cópia).wav", Artist = "Ágata", Title = "Órbita",
            Status = "Cópia excedente", Genre = "Deep House", Format = "wav", Bpm = 120, Key = "8A",
            EnergyLevel = 4, DuplicateGroupId = 1, IsMarkedForDeletion = true
        };
        _duplicateGroups = [new DuplicateGroup { Id = 1, ConfidenceLabel = "Exata", Tracks = [safe, copy] }];
        CurrentFolder = @"C:\Preview";
        Tracks.AddRange([remix, safe, ambiguous, copy]);
        CurrentTrack = remix;
        TracksGrid.SelectedItem = remix;
        OnPropertyChanged(nameof(LibrarySummary));
        RefreshReviewQueue();
        RefreshDuplicateFilter();
        RefreshVolumeFilter();
        StatusMessage = "Biblioteca de exemplo para conferência.";
        if (showReview) ShowIntelligenceReview();
    }
#endif

    private async void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Escolha a pasta que contém suas músicas",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            InitialDirectory = Directory.Exists(Settings.LastFolder) ? Settings.LastFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)
        };
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        if (!VolumeWorkspace.IsVisible && WorkspaceTabs is not null) WorkspaceTabs.SelectedIndex = 0;
        ClearLibraryFilters();
        await LoadFolderAsync(dialog.SelectedPath);
    }

    private async void ChooseFolderAndFindDuplicates_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Escolha a pasta que será verificada agora",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            InitialDirectory = Directory.Exists(Settings.LastFolder) ? Settings.LastFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)
        };
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        await LoadFolderAsync(dialog.SelectedPath);
        if (Tracks.Count >= 2 && string.Equals(CurrentFolder, dialog.SelectedPath, StringComparison.OrdinalIgnoreCase))
            await FindDuplicatesAsync();
    }

    private async Task LoadFolderAsync(string folder)
    {
        if (!BeginOperation("Lendo a biblioteca…")) return;
        var cancellationToken = _operationCancellation!.Token;
        try
        {
            if (Tracks.Count > 0 && Directory.Exists(CurrentFolder))
                await _librarySession.SaveAsync(CurrentFolder, Tracks, cancellationToken);
            if (_watcher is not null && !string.Equals(CurrentFolder, folder, StringComparison.OrdinalIgnoreCase))
            {
                _watcher.Dispose();
                _watcher = null;
                WatchButton.Content = "◉  Monitorar pasta: não";
            }
            CurrentFolder = folder;
            Settings.LastFolder = folder;
            _settingsService.Save(Settings);
            var importProgress = new Progress<LibraryImportProgress>(value =>
            {
                if (value.Phase == LibraryImportPhase.Discovering)
                {
                    StatusMessage = $"Localizando músicas… {value.Processed:N0} encontrada(s)";
                    ProgressValue = 0;
                }
                else
                {
                    StatusMessage = $"Lendo {value.Processed:N0} de {value.Total:N0}…";
                    ProgressValue = value.Percentage;
                }
            });
            var imported = await _libraryImport.ImportAsync(folder, Settings.IncludeSubfolders, importProgress, cancellationToken);
            var trackCount = imported.Tracks.Count;

            DuplicateAnalysisDetails = trackCount == 0
                ? "Nenhum arquivo de áudio compatível encontrado."
                : $"{trackCount:N0} música(s) encontrada(s). A análise ainda não remove nem move arquivos." +
                  (imported.SkippedDirectories > 0
                      ? $" {imported.SkippedDirectories:N0} subpasta(s) sem acesso foram ignoradas sem interromper o restante."
                      : "");

            Tracks.Clear();
            CurrentTrack = null;
            _duplicateGroups = [];
            _protectedTrackCount = 0;
            OnPropertyChanged(nameof(DuplicatesSummary)); OnPropertyChanged(nameof(RecoverableSpaceText));
            var prepared = new List<TrackItem>(trackCount);
            foreach (var item in imported.Tracks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _djCache.LoadInto(item);
                // Uma pasta recém-aberta deve estar pronta para o passo Organizar.
                // Sessões antigas podiam guardar todas as faixas desmarcadas por engano.
                item.IsChecked = true;
                var fullPath = Path.GetFullPath(item.FilePath);
                item.DjPlaylistReferenceCount = _rekordboxPlaylistCounts.GetValueOrDefault(fullPath) +
                                                _virtualDjPlaylistCounts.GetValueOrDefault(fullPath);
                item.IsCleanupProtected = IsIgnoredPath(item.FilePath) || item.IsDjPlaylistReferenced;
                if (item.IsDjPlaylistReferenced)
                {
                    item.Status = $"Usada em {item.DjPlaylistReferenceCount:N0} playlist(s) · protegida";
                }
                UpdateNamePreview(item);
                prepared.Add(item);
            }
            Tracks.AddRange(prepared);
            CurrentTrack = prepared.FirstOrDefault();
            _sessionRestoredCount = imported.Reused;
            _sessionRereadCount = imported.Reread;
            _protectedTrackCount = Tracks.Count(track => track.IsCleanupProtected);
            OnPropertyChanged(nameof(LibraryMemorySummary));
            OnPropertyChanged(nameof(LibrarySummary));
            StatusMessage = trackCount == 0
                ? "Nenhum arquivo de áudio compatível foi encontrado."
                : imported.Reused > 0
                    ? $"{trackCount:N0} faixas carregadas · {imported.Reused:N0} restauradas da sessão · {imported.Reread:N0} novas ou alteradas relidas."
                    : $"{trackCount:N0} faixas carregadas e memorizadas. Agora use Organização rápida.";
            DuplicateAnalysisDetails += imported.Reused > 0
                ? $" {imported.Reused:N0} ficha(s) foram reaproveitadas; somente {imported.Reread:N0} arquivo(s) precisaram ser relidos."
                : " Esta pasta agora possui memória incremental para as próximas aberturas.";
            // A coleção é preenchida de forma assíncrona. Forçar a atualização
            // aqui evita uma grade vazia mesmo quando as faixas já foram lidas.
            TracksView.Refresh();
            OnPropertyChanged(nameof(FilteredLibrarySummary));
            TracksGrid.SelectedIndex = trackCount > 0 ? 0 : -1;
        }
        catch (OperationCanceledException) { StatusMessage = "Leitura cancelada."; }
        catch (Exception ex) { ShowError("Não foi possível abrir esta biblioteca.", ex); }
        finally { EndOperation(); }
    }

    private async void AnalyzeLoudness_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedVolumeTracks();
        if (targets.Count == 0) { Info("Selecione pelo menos uma faixa para medir o volume."); return; }
        if (!_loudness.IsAvailable) { Info("O motor ReplayGain não foi encontrado na pasta Tools\\Rsgain."); return; }
        if (!BeginOperation("Medindo loudness e true peak sem alterar os arquivos…")) return;
        var cancellationToken = _operationCancellation!.Token;
        var completed = 0;
        var failed = 0;
        try
        {
            foreach (var track in targets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                track.Status = "Medindo volume · arquivo intacto…";
                try
                {
                    var result = await _loudness.AnalyzeAsync(track.FilePath, CurrentLoudnessOptions, cancellationToken);
                    ApplyLoudnessResult(track, result, replayGainApplied: track.ReplayGainApplied);
                    track.Status = result.FromCache ? "Volume medido · cache" : "Volume medido · somente análise";
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception ex) { track.Status = $"Volume indisponível: {Friendly(ex)}"; failed++; }
                completed++;
                ProgressValue = completed * 100d / targets.Count;
                StatusMessage = $"Medindo volume {completed:N0} de {targets.Count:N0}…";
            }
            StatusMessage = $"Volume medido em {completed - failed:N0} faixa(s); {failed:N0} falha(s). Nenhum arquivo foi alterado.";
        }
        catch (OperationCanceledException) { StatusMessage = "Medição de volume cancelada."; }
        finally { EndOperation(); }
    }

    private async void AnalyzeQuality_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedVolumeTracks();
        if (targets.Count == 0) { Info("Selecione pelo menos uma faixa para analisar a qualidade."); return; }
        if (!BeginOperation("Analisando integridade e qualidade do áudio…")) return;
        var cancellationToken = _operationCancellation!.Token;
        var failed = 0;
        try
        {
            for (var index = 0; index < targets.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var track = targets[index];
                track.Status = "Analisando qualidade · áudio intacto…";
                var report = await _audioQuality.AnalyzeAsync(track.FilePath, cancellationToken);
                var recommendation = _masteringRecommendations.Recommend(report, SelectedMasteringPreset(),
                    Settings.LoudnessPreset == "Personalizado" ? Settings.LoudnessTargetLufs : null);
                track.AudioQualityState = report.StateLabel;
                var reasons = recommendation.Reasons.Count == 0 ? "" : $" Motivos: {string.Join(" ", recommendation.Reasons)}";
                track.AudioQualitySummary = $"{report.Summary} {recommendation.Summary}{reasons}";
                track.AnalysisSource = $"Qualidade: {report.StateLabel} · {report.Summary} · {recommendation.Summary}{reasons}";
                if (!report.DecodeCompleted) failed++;
                track.Status = report.StateLabel;
                ProgressValue = (index + 1d) / targets.Count * 100;
                StatusMessage = $"Qualidade {index + 1:N0} de {targets.Count:N0}…";
            }
            StatusMessage = $"Qualidade analisada em {targets.Count - failed:N0} faixa(s); {failed:N0} falha(s). Nenhum arquivo foi alterado.";
            TracksView.Refresh();
        }
        catch (OperationCanceledException) { StatusMessage = "Análise de qualidade cancelada."; }
        catch (Exception ex) { ShowError("Não foi possível analisar a qualidade do áudio.", ex); }
        finally { EndOperation(); }
    }

    private AudioMasteringPreset SelectedMasteringPreset() => Settings.LoudnessPreset switch
    {
        "Streaming" => AudioMasteringPreset.StreamingReference,
        "Broadcast" => AudioMasteringPreset.PreserveDynamics,
        _ => AudioMasteringPreset.DjClub
    };

    private async void ExportQualityReport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "tagforge-audio-quality.csv" };
        if (dialog.ShowDialog() != true) return;
        try { await _qualityReportExport.ExportCsvAsync(dialog.FileName, Tracks); StatusMessage = "Relatório de qualidade exportado."; }
        catch (Exception ex) { ShowError("Não foi possível exportar o relatório.", ex); }
    }

    private async void ApplyQualityCorrectionCopy_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedTracks().Where(track => File.Exists(track.FilePath)).ToList();
        if (targets.Count != 1) { Info("Selecione exatamente uma faixa para corrigir em cópia."); return; }
        var track = targets[0];
        var report = await _audioQuality.AnalyzeAsync(track.FilePath);
        var recommendation = _masteringRecommendations.Recommend(report, SelectedMasteringPreset(),
            Settings.LoudnessPreset == "Personalizado" ? Settings.LoudnessTargetLufs : null);
        var details = $"{report.Summary}\n\n{recommendation.Summary}";
        if (recommendation.RequiresReview || !recommendation.ShouldProcess)
        { Info(details + "\n\nA correção automática não foi autorizada para esta faixa."); return; }
        if (System.Windows.MessageBox.Show(details + "\n\nCriar uma nova cópia WAV?", "Confirmar correção", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        using var dialog = new System.Windows.Forms.FolderBrowserDialog { Description = "Escolha a pasta para a cópia corrigida" };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        var destination = Path.Combine(dialog.SelectedPath, Path.GetFileNameWithoutExtension(track.FilePath) + " (TagForge corrigida).wav");
        var result = await _audioConversion.ConvertAsync(track.FilePath, destination,
            new AudioConversionOptions(".wav", recommendation.RecommendedGainDb, CopyTags: true));
        StatusMessage = result.Success ? $"Cópia corrigida criada: {destination}" : result.Message;
    }

    private async void ConvertWav_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedTracks().Where(track => File.Exists(track.FilePath)).ToList();
        if (targets.Count == 0) { Info("Selecione pelo menos uma faixa para converter."); return; }
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Escolha uma pasta de destino para as cópias WAV",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };
        if (dialog.ShowDialog() != Forms.DialogResult.OK || string.IsNullOrWhiteSpace(dialog.SelectedPath)) return;
        if (WpfMessageBox.Show($"Criar {targets.Count:N0} cópia(s) WAV em:\n{dialog.SelectedPath}\n\nOs arquivos originais não serão alterados.",
            "Converter cópias para WAV", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        if (!BeginOperation("Convertendo cópias WAV verificadas…")) return;
        var cancellationToken = _operationCancellation!.Token;
        var converted = 0;
        var failed = 0;
        try
        {
            for (var index = 0; index < targets.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var track = targets[index];
                var stem = Path.GetFileNameWithoutExtension(track.FilePath);
                var destination = Path.Combine(dialog.SelectedPath, stem + ".wav");
                if (string.Equals(Path.GetFullPath(track.FilePath), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
                    destination = Path.Combine(dialog.SelectedPath, stem + " (cópia).wav");
                track.Status = "Convertendo WAV · origem intacta…";
                var result = await _audioConversion.ConvertAsync(track.FilePath, destination,
                    new AudioConversionOptions(), cancellationToken);
                if (result.Success) { converted++; track.Status = "WAV criado · verificado"; }
                else { failed++; track.Status = result.Message; }
                ProgressValue = (index + 1d) / targets.Count * 100;
                StatusMessage = $"Convertendo {index + 1:N0} de {targets.Count:N0}…";
            }
            StatusMessage = $"Conversão concluída: {converted:N0} criada(s), {failed:N0} falha(s). Originais preservados.";
            TracksView.Refresh();
        }
        catch (OperationCanceledException) { StatusMessage = "Conversão cancelada; arquivos já concluídos continuam válidos."; }
        catch (Exception ex) { ShowError("Não foi possível concluir a conversão.", ex); }
        finally { EndOperation(); }
    }

    private async void ApplyReplayGain_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedVolumeTracks();
        if (targets.Count == 0) { Info("Selecione as faixas que receberão ReplayGain."); return; }
        var answer = WpfMessageBox.Show(
            $"Aplicar ReplayGain 2.0 em {targets.Count:N0} faixa(s)?\n\nSomente metadados de volume serão gravados. O áudio não será reencodado. Valores ReplayGain que já existirem serão preservados. A ação poderá ser desfeita pelo TagForge.",
            "Aplicar volume reversível", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK || !BeginOperation("Aplicando ReplayGain reversível…")) return;
        var cancellationToken = _operationCancellation!.Token;

        var applied = 0;
        var preserved = 0;
        var failed = 0;
        try
        {
            for (var index = 0; index < targets.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var track = targets[index];
                track.Status = "Aplicando ReplayGain · áudio intacto…";
                try
                {
                    var result = await _loudness.ApplyReversibleAsync(track.FilePath, CurrentLoudnessOptions, cancellationToken);
                    if (result.Analysis is not null) ApplyLoudnessResult(track, result.Analysis, result.Applied || result.ExistingTags || track.ReplayGainApplied);
                    if (result.Applied) applied++;
                    else preserved++;
                    track.Status = result.Message;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception ex) { track.Status = $"ReplayGain não aplicado: {Friendly(ex)}"; failed++; }
                ProgressValue = (index + 1d) / targets.Count * 100;
                StatusMessage = $"ReplayGain {index + 1:N0} de {targets.Count:N0}…";
            }
            StatusMessage = $"ReplayGain aplicado em {applied:N0}; {preserved:N0} preservada(s); {failed:N0} falha(s). Áudio sem reencodificação.";
        }
        catch (OperationCanceledException) { StatusMessage = "Aplicação de ReplayGain cancelada; itens concluídos continuam reversíveis."; }
        finally { EndOperation(); }
    }

    private async void UndoReplayGain_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedVolumeTracks();
        if (targets.Count == 0) { Info("Selecione as faixas cujo ReplayGain deseja desfazer."); return; }
        if (WpfMessageBox.Show(
            $"Desfazer apenas o ReplayGain criado pelo TagForge em até {targets.Count:N0} faixa(s)?",
            "Desfazer volume", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK ||
            !BeginOperation("Desfazendo ReplayGain…")) return;
        var cancellationToken = _operationCancellation!.Token;

        var undone = 0;
        try
        {
            for (var index = 0; index < targets.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var track = targets[index];
                try
                {
                    if (await _loudness.UndoAsync(track.FilePath, cancellationToken))
                    {
                        track.ReplayGainApplied = false;
                        track.Status = "ReplayGain do TagForge removido · áudio intacto";
                        undone++;
                    }
                    else track.Status = "Sem ReplayGain reversível criado pelo TagForge";
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception ex) { track.Status = $"Não foi possível desfazer: {Friendly(ex)}"; }
                ProgressValue = (index + 1d) / targets.Count * 100;
            }
            StatusMessage = $"ReplayGain desfeito em {undone:N0} faixa(s). Nenhum áudio foi reencodado.";
        }
        catch (OperationCanceledException) { StatusMessage = "Desfazer ReplayGain cancelado."; }
        finally { EndOperation(); }
    }

    private static void ApplyLoudnessResult(TrackItem track, LoudnessResult result, bool replayGainApplied)
    {
        track.LoudnessLufs = result.LoudnessLufs;
        track.ReplayGainDb = result.GainDb;
        track.TruePeakDb = result.PeakDb;
        track.ReplayGainApplied = replayGainApplied;
    }

    private static void ApplyVersionAssessment(TrackItem track, DjVersionAssessment assessment)
    {
        if (assessment.Confidence <= 0) return;
        track.VersionClassification = assessment.Classification;
        track.VersionConfidence = assessment.Confidence;
        track.VersionEvidence = assessment.Evidence;
        if (!string.IsNullOrWhiteSpace(assessment.CanonicalTags))
            track.CustomTags = DjVersionTitleGuard.MergeCanonicalTags(track.CustomTags, assessment.CanonicalTags);
    }

    private static string BuildContextualTitle(ParsedMetadata item)
    {
        var title = string.IsNullOrWhiteSpace(item.MashupTitle) ? item.Title : $"{item.Title} vs. {item.MashupTitle}";
        return string.IsNullOrWhiteSpace(item.Featuring) ? title : $"{title} (feat. {item.Featuring})";
    }

    private async void OrganizeAutomatically_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedTracks();
        if (Tracks.Count == 0) { Info("Primeiro adicione a pasta com suas músicas."); return; }
        if (targets.Count == 0) { Info("Selecione pelo menos uma faixa para organizar."); return; }

        // Limpeza determinística antes das consultas: melhora a busca e nunca
        // inventa artista, título, versão ou qualquer outro dado musical.
        foreach (var track in targets)
        {
            track.Artist = CreditDeduplication.Names(TagTextCleaner.Clean(track.Artist));
            track.Title = FileNamingService.NormalizeTitleAnnotations(TagTextCleaner.Clean(track.Title));
            track.Album = TagTextCleaner.Clean(track.Album);
            track.AlbumArtist = TagTextCleaner.Clean(track.AlbumArtist);
            track.Genre = TagTextCleaner.Clean(track.Genre);
            track.Comment = TagTextCleaner.Clean(track.Comment);
            track.CustomTags = TagTextCleaner.Clean(track.CustomTags);
        }

        if (!await InterpretNamesAsync(openReview: false)) return;

        RefreshNamePreviews();
        TracksView.Refresh();
        RefreshReviewQueue();
        var reviewTargets = targets.Where(NeedsReview).ToArray();
        StatusMessage = reviewTargets.Length == 0
            ? $"Organização rápida concluída em {targets.Count:N0} faixa(s), sem pendências de revisão. Você já pode gravar."
            : $"Organização rápida concluída em {targets.Count:N0} faixa(s); {reviewTargets.Length:N0} exceção(ões) realmente precisam de decisão.";
    }

    private async void CompleteAnalysis_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedTracks();
        if (Tracks.Count == 0) { Info("Primeiro adicione a pasta com suas músicas."); return; }
        if (targets.Count == 0) { Info("Marque as faixas que deseja analisar por completo."); return; }

        // A interpretação local é rápida e também funciona como proteção: antes
        // dos catálogos, registra exatamente qual remix/bootleg foi declarado.
        if (!await InterpretNamesAsync(openReview: false)) return;
        if (!await IdentifyTracksAsync(openReview: false)) return;
        StatusMessage = $"Análise completa concluída em {targets.Count:N0} faixa(s). Nome, áudio e fontes se complementaram; versões DJ ficaram protegidas para revisão.";
    }

    private async void Identify_Click(object sender, RoutedEventArgs e) => await IdentifyTracksAsync(openReview: true);

    private async Task<bool> IdentifyTracksAsync(bool openReview, bool deepOnlineResearch = false)
    {
        var targets = CheckedTracks();
        if (targets.Count == 0) { Info("Selecione pelo menos uma faixa para identificar."); return false; }
        if (!BeginOperation("Cruzando áudio e catálogos…")) return false;
        var cancellationToken = _operationCancellation!.Token;
        var completed = 0;
        try
        {
            _musicBrainz.SetContact(Settings.MusicBrainzContact);
            foreach (var track in targets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                track.Status = "Identificando…";
                try
                {
                    var parsedVersion = _filenameParser.ParsePath(track.FilePath);
                    var identity = SearchIdentity(track);
                    var exactLocal = await _baseTagForge.FindAsync(track.FilePath, cancellationToken);
                    List<MetadataCandidate> candidates;
                    if (exactLocal is not null)
                    {
                        // A confirmação do mesmo arquivo é a evidência mais forte e
                        // evita repetir fingerprint, catálogos e chamadas de IA.
                        candidates = [exactLocal];
                    }
                    else
                    {
                        candidates = (await _smartTag.IdentifyAsync(track, identity.Artist, identity.LookupTitle, Settings, cancellationToken, deepOnlineResearch)).ToList();
                        track.AnalysisSource = _smartTag.LastSearchSummary;
                        var learnedLocal = await _baseTagForge.FindLearnedIdentityAsync(parsedVersion, cancellationToken);
                        if (learnedLocal is not null) candidates.Insert(0, learnedLocal);
                    }
                    var needsManualComparison = AiArbitrationPolicy.RequiresConsensus(candidates);
                    var versionAssessment = _versionIntelligence.Assess(parsedVersion, candidates);
                    var originalArtistMissingFromFile = string.IsNullOrWhiteSpace(parsedVersion.Artist) &&
                                                        Regex.IsMatch(parsedVersion.Remixer, @"^DJ\s+", RegexOptions.IgnoreCase);
                    if (identity.KeepDjVersion)
                    {
                        foreach (var item in candidates)
                        {
                            if (item.IsLocallyConfirmed) continue;
                            DjVersionTitleGuard.PreserveExistingMetadata(track, parsedVersion, item);
                            item.Title = identity.DisplayTitle;
                            item.MatchReason = string.IsNullOrWhiteSpace(item.MatchReason)
                                ? "música-base reconhecida · versão não oficial preservada para revisão"
                                : $"{item.MatchReason} · versão não oficial preservada para revisão";
                        }
                    }
                    ApplyVersionAssessment(track, versionAssessment);
                    SetSuggestions(track, candidates);
                    var candidate = track.Suggestion;
                    if (candidate is not null)
                    {
                        var evidenceDecision = IdentityEvidencePolicy.Evaluate(track, parsedVersion, candidate);
                        if (!evidenceDecision.CanAutoApply)
                        {
                            candidate.IsSafeForBatch = false;
                            candidate.EvidenceLevel = evidenceDecision.Kind == IdentityDecisionKind.Blocked
                                ? "IDENTIDADE PROTEGIDA"
                                : originalArtistMissingFromFile ? "ARTISTA ORIGINAL A CONFIRMAR" : "IDENTIDADE A REVISAR";
                            candidate.MatchReason = string.IsNullOrWhiteSpace(candidate.MatchReason)
                                ? evidenceDecision.Reason
                                : $"{candidate.MatchReason} · {evidenceDecision.Reason}";
                        }
                        track.AnalysisSource = $"{track.AnalysisSource} · Portão de evidências: {evidenceDecision.Reason}";
                    }
                    if (candidate is null) track.Status = "Não identificada — revise as fontes consultadas";
                    else if (Settings.AutoApplyHighConfidence && MetadataAutomationPolicy.MeetsAutomaticThreshold(candidate, Settings.AutoApplyThreshold) &&
                             !needsManualComparison &&
                             (candidate.IsLocallyConfirmed ||
                              !versionAssessment.Classification.Contains("não confirmada", StringComparison.OrdinalIgnoreCase) &&
                              !versionAssessment.Classification.Contains("independente", StringComparison.OrdinalIgnoreCase) &&
                              !versionAssessment.Classification.Contains("contextual", StringComparison.OrdinalIgnoreCase) &&
                              !versionAssessment.Classification.Contains("revisão obrigatória", StringComparison.OrdinalIgnoreCase)))
                        track.ApplySuggestion(safeOnly: true);
                    else if (needsManualComparison) track.Status = "Fontes divergentes · revisar a versão manualmente";
                    else track.Status = $"{candidates.Count:N0} alternativa(s) · melhor {candidate.Confidence:0}%";
                    if (candidate is not null)
                        track.AnalysisSource = $"{track.AnalysisSource} · Melhor resultado: {candidate.Source} ({candidate.Confidence:0}%).";
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception ex) { track.Status = $"Falha na busca: {Friendly(ex)}"; }
                completed++;
                ProgressValue = completed * 100d / targets.Count;
                StatusMessage = $"Identificando {completed:N0} de {targets.Count:N0}…";
            }
            TracksView.Refresh();
            RefreshNamePreviews();
            RefreshReviewQueue();
            var safelyPrepared = targets.Count(track => track.Status.StartsWith("Campos seguros aplicados", StringComparison.OrdinalIgnoreCase));
            var needsReview = targets.Count(track => track.HasSuggestion && !track.Status.StartsWith("Campos seguros aplicados", StringComparison.OrdinalIgnoreCase));
            var notFound = targets.Count(track => !track.HasSuggestion);
            StatusMessage = $"Auto Tag concluído: {safelyPrepared:N0} faixa(s) preparada(s) com evidência forte; {needsReview:N0} para revisão" +
                (notFound > 0 ? $"; {notFound:N0} não identificada(s)" : "") + ". Nada foi gravado ainda.";
            // Só interrompe o fluxo do DJ para abrir a revisão quando realmente há
            // alternativas ambíguas. Lotes inteiramente verificados seguem direto
            // para a confirmação única de gravação.
            if (openReview && needsReview > 0) ShowIntelligenceReview();
            return true;
        }
        catch (OperationCanceledException) { StatusMessage = "Identificação cancelada."; return false; }
        finally { EndOperation(); }
    }

    private async void IdentifyByName_Click(object sender, RoutedEventArgs e) => await InterpretNamesAsync(openReview: true);

    private async Task<bool> InterpretNamesAsync(bool openReview)
    {
        var targets = CheckedTracks();
        if (targets.Count == 0) { Info("Selecione as faixas cujos nomes deseja interpretar."); return false; }
        if (!BeginOperation("Interpretando nomes dos arquivos…")) return false;
        var suggested = 0;
        var ignored = 0;
        var cancellationToken = _operationCancellation!.Token;
        try
        {
            var parsed = _filenameParser.Parse(targets.Select(track => track.FilePath));
            for (var index = 0; index < targets.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var track = targets[index];
                try
                {
                    if (!File.Exists(track.FilePath))
                    {
                        track.Status = "Arquivo não encontrado · ignorado";
                        ignored++;
                        continue;
                    }

                    var known = await _baseTagForge.FindAsync(track.FilePath, cancellationToken);
                    if (known is not null)
                    {
                        if (parsed.TryGetValue(track.FilePath, out var knownParsed))
                        {
                            ApplyVersionAssessment(track, _versionIntelligence.Assess(knownParsed, [known]));
                        }
                        SetSuggestions(track, [known]);
                        track.ApplySuggestion(safeOnly: true);
                        track.Status = "Campos seguros aplicados pela BaseTagForge — aguardando gravação";
                        suggested++;
                        continue;
                    }
                    if (!parsed.TryGetValue(track.FilePath, out var item)) continue;
                    if (FilenameTagReconciliationService.IsInvertedOrCollapsed(track, item))
                    {
                        FilenameTagReconciliationService.Repair(track, item);
                        var repairedAssessment = _versionIntelligence.Assess(item);
                        ApplyVersionAssessment(track, repairedAssessment);
                        track.Status = "Tags invertidas corrigidas pelo nome do arquivo — revise e grave";
                        suggested++;
                        continue;
                    }
                    var artistResolution = await _entityLexicon.ResolveAsync(item.Artist, LexiconEntityRole.Artist, cancellationToken);
                    var remixerResolution = await _entityLexicon.ResolveAsync(item.Remixer, LexiconEntityRole.Remixer, cancellationToken);
                    track.TextResolution = artistResolution.RequiresReview ? artistResolution
                        : remixerResolution.RequiresReview ? remixerResolution : null;
                    var learned = await _baseTagForge.FindLearnedIdentityAsync(item, cancellationToken);
                    if (learned is not null)
                    {
                        SetSuggestions(track, [learned]);
                        track.ApplySuggestion(safeOnly: true);
                        var learnedAssessment = _versionIntelligence.Assess(item, [learned]);
                        ApplyVersionAssessment(track, learnedAssessment);
                        track.Status = "Campos seguros aplicados da memória local — aguardando gravação";
                        suggested++;
                        continue;
                    }
                    if (!string.IsNullOrWhiteSpace(item.Key)) track.Key = item.Key;
                    var versionAssessment = _versionIntelligence.Assess(item);
                    var candidate = new MetadataCandidate
                    {
                        Artist = string.IsNullOrWhiteSpace(item.VsArtist)
                            ? (artistResolution.IsResolved ? artistResolution.Canonical : item.Artist)
                            : $"{item.Artist} vs. {item.VsArtist}",
                        Title = BuildContextualTitle(item),
                        Genre = string.IsNullOrWhiteSpace(item.GenreTag) ? track.Genre : item.GenreTag,
                        Year = item.Year,
                        TrackNumber = item.TrackNumber,
                        Confidence = Math.Max(item.Confidence, item.ContextConfidence) * 100,
                        Source = item.ContextConfidence > 0 ? "Nome + contexto da pasta" : "Nome do arquivo",
                        EvidenceLevel = item.ContextConfidence >= .80 ? "CONTEXTUAL FORTE · REVISAR" : "PADRÃO LOCAL · REVISAR",
                        IsSafeForBatch = false,
                        MatchReason = $"Padrão: {item.Pattern}" + (string.IsNullOrWhiteSpace(item.Comment) ? "" : $" · {item.Comment}") +
                                      (string.IsNullOrWhiteSpace(item.ContextEvidence) ? "" : $" · {item.ContextEvidence}") +
                                      (versionAssessment.Confidence > 0 ? $" · {versionAssessment.Summary}" : "") +
                                      (track.TextResolution is null ? "" : $" · Sugestão textual pendente: {track.TextResolution.Input} → {track.TextResolution.Canonical}")
                    };
                    DjVersionTitleGuard.PreserveExistingMetadata(track, item, candidate);
                    ApplyVersionAssessment(track, versionAssessment);
                    SetSuggestions(track, [candidate]);
                    if (item.Confidence >= .85)
                    {
                        track.TrackNumber = 0;
                        track.ApplySuggestion();
                        if (!string.IsNullOrWhiteSpace(item.Comment)) track.Comment = item.Comment;
                        var remixInfo = versionAssessment.CanonicalTags;
                        if (!string.IsNullOrWhiteSpace(remixInfo))
                            track.CustomTags = DjVersionTitleGuard.MergeCanonicalTags(track.CustomTags, remixInfo);
                        track.Status = "Nome interpretado · revise e grave";
                    }
                    else track.Status = "Nome ambíguo · revisar sugestão";
                    suggested++;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (FileNotFoundException) { track.Status = "Arquivo não encontrado · ignorado"; ignored++; }
                catch (DirectoryNotFoundException) { track.Status = "Pasta não encontrada · ignorado"; ignored++; }
                catch (UnauthorizedAccessException) { track.Status = "Sem permissão para ler · ignorado"; ignored++; }
                catch (IOException ex) { track.Status = $"Falha de leitura · {Friendly(ex)}"; ignored++; }
                catch (Exception ex) { track.Status = $"Falha ao interpretar · {Friendly(ex)}"; ignored++; }
                finally
                {
                    ProgressValue = (index + 1d) / targets.Count * 100;
                    StatusMessage = $"Interpretando {index + 1:N0} de {targets.Count:N0}…";
                }
            }
            var familyCount = _trackFamilies.AssignFamilies(targets
                .Where(track => parsed.ContainsKey(track.FilePath))
                .Select(track => (track, parsed[track.FilePath])));
            TracksView.Refresh();
            RefreshNamePreviews();
            RefreshReviewQueue();
            StatusMessage = $"{suggested:N0} nome(s) interpretados · {familyCount:N0} família(s) contextual(is)" + (ignored > 0 ? $" · {ignored:N0} arquivo(s) ignorado(s)" : "") + ". Confirme antes de gravar tags.";
            if (openReview && targets.Any(NeedsReview)) ShowIntelligenceReview();
            return true;
        }
        catch (OperationCanceledException) { StatusMessage = "Interpretação de nomes cancelada."; return false; }
        catch (Exception ex)
        {
            ShowError("Não foi possível interpretar os nomes.", ex);
            return false;
        }
        finally { EndOperation(); }
    }

    private async void AnalyzeClap_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedTracks();
        if (targets.Count == 0) { Info("Selecione as faixas que deseja comparar pelo som."); return; }
        if (!BeginOperation("Preparando CLAP compacto · o primeiro uso pode baixar cerca de 35 MB…")) return;
        var cancellationToken = _operationCancellation!.Token;
        var embeddings = new Dictionary<TrackItem, float[]>();
        var failed = 0;
        try
        {
            var parsedForFamilies = targets.Select(track => (track, _filenameParser.ParsePath(track.FilePath))).ToList();
            _trackFamilies.AssignFamilies(parsedForFamilies);
            await using var clap = new ClapEmbeddingService();
            for (var index = 0; index < targets.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var track = targets[index];
                track.Status = "CLAP · entendendo o som…";
                try
                {
                    var result = await clap.EmbedAsync(track.FilePath, cancellationToken);
                    embeddings[track] = result.Embedding;
                    track.Status = result.FromCache ? "CLAP · cache local" : "CLAP · análise concluída";
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    failed++;
                    track.Status = $"CLAP indisponível · {Friendly(ex)}";
                }
                ProgressValue = (index + 1d) / targets.Count * 100;
                StatusMessage = $"CLAP {index + 1:N0} de {targets.Count:N0} · {failed:N0} falha(s)…";
            }

            var organization = _libraryIntelligence.Analyze(targets, embeddings);
            var comparedFamilies = 0;
            foreach (var family in targets.Where(track => !string.IsNullOrWhiteSpace(track.FamilyId) && embeddings.ContainsKey(track))
                         .GroupBy(track => track.FamilyId).Where(group => group.Count() > 1))
            {
                var anchor = family.FirstOrDefault(track => track.FamilyRole.Contains("Original", StringComparison.OrdinalIgnoreCase)) ?? family.First();
                foreach (var track in family)
                {
                    if (ReferenceEquals(track, anchor)) continue;
                    var similarity = ClapEmbeddingService.CosineSimilarity(embeddings[anchor], embeddings[track]);
                    track.FamilyEvidence = similarity >= .82
                        ? $"CLAP reforça a família pelo som · similaridade {similarity:P0}. Não é prova de duplicidade."
                        : similarity >= .62
                            ? $"CLAP encontrou relação moderada · similaridade {similarity:P0}. Preserve e revise a versão."
                            : $"Nome sugere a mesma família, mas o CLAP encontrou pouca relação ({similarity:P0}). Revisão obrigatória.";
                }
                anchor.FamilyEvidence = $"Referência contextual comparada com {family.Count() - 1:N0} versão(ões) pelo CLAP.";
                comparedFamilies++;
            }
            TracksView.Refresh();
            await RememberLibraryAsync();
            StatusMessage = $"Organização sonora concluída: {embeddings.Count:N0} faixa(s) com CLAP · {organization.ClusterCount:N0} grupo(s) · {comparedFamilies:N0} família(s) comparada(s) · {failed:N0} falha(s). Nenhum arquivo foi alterado.";
        }
        catch (OperationCanceledException) { StatusMessage = "Análise CLAP cancelada. Embeddings já concluídos permanecem no cache local."; }
        catch (Exception ex) { ShowError("Não foi possível concluir a análise CLAP.", ex); }
        finally { EndOperation(); }
    }

    private async void RenameFiles_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedTracks().Where(track => File.Exists(track.FilePath)).ToList();
        if (targets.Count == 0) { Info("Selecione as faixas que deseja renomear."); return; }
        try { await RenameTracksAsync(targets, correctFromFileName: false); }
        catch (Exception ex) { ShowError("Não foi possível preparar a renomeação.", ex); }
    }

    private async void FixAndRename_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedTracks().Where(track => File.Exists(track.FilePath)).ToList();
        if (targets.Count == 0) { Info("Selecione as faixas que deseja corrigir e renomear."); return; }
        try { await RenameTracksAsync(targets, correctFromFileName: true); }
        catch (Exception ex) { ShowError("Não foi possível preparar a correção e renomeação.", ex); }
    }

    private async void RenameWithNIM_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedTracks().Where(track => File.Exists(track.FilePath)).ToList();
        if (targets.Count == 0) { Info("Selecione as faixas que deseja renomear."); return; }
        if (string.IsNullOrWhiteSpace(_nvidiaNimApiKey))
        {
            ApiSettingsDrawer.Visibility = Visibility.Visible;
            ApiSettingsButton.Content = "⚙  Fechar configurações";
            NvidiaNimKeyBox.Focus();
            Info("Cole sua chave NVIDIA NIM e clique em Testar e salvar NIM.");
            return;
        }

        var proposed = new Dictionary<TrackItem, string>();
        var abstained = 0;
        if (!BeginOperation("NVIDIA NIM revisando nomes…")) return;
        try
        {
            var token = _operationCancellation!.Token;
            for (var index = 0; index < targets.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var track = targets[index];
                var candidates = track.Suggestions.Where(candidate =>
                    !candidate.HasVersionConflict && !string.IsNullOrWhiteSpace(candidate.Artist) &&
                    !string.IsNullOrWhiteSpace(candidate.Title) &&
                    ((candidate.Source.Contains("YouTube", StringComparison.OrdinalIgnoreCase) || candidate.Source.Contains("SoundCloud", StringComparison.OrdinalIgnoreCase)) ||
                    candidate.Confidence >= 75 && (candidate.ExactIsrcMatch || candidate.FingerprintConfidence >= .80 ||
                     candidate.IndependentSourceCount >= 2 || candidate.IsLocallyConfirmed))).OrderByDescending(candidate =>
                         candidate.Source.Contains("YouTube", StringComparison.OrdinalIgnoreCase) ||
                         candidate.Source.Contains("SoundCloud", StringComparison.OrdinalIgnoreCase)).Take(16).ToArray();
                if (candidates.Length == 0) { abstained++; continue; }
                var parsed = _filenameParser.ParsePath(track.FilePath);
                try
                {
                    var choice = await _nimReview.SelectCandidateAsync(track, parsed, candidates, _nvidiaNimApiKey, Settings.NvidiaNimModel, token);
                    if (choice is null) { abstained++; continue; }
                    var candidate = candidates[choice.Value];
                    var title = DjVersionTitleGuard.PreserveCorrectedBase(track, parsed, candidate.Title);
                    var proposedTrack = new TrackItem
                    {
                        FilePath = track.FilePath, Artist = candidate.Artist, Title = title,
                        CustomTags = track.CustomTags, Bpm = track.Bpm
                    };
                    var name = FileNamingService.BuildFileName(proposedTrack, Settings.IncludeBpmInFileName);
                    if (!string.IsNullOrWhiteSpace(parsed.Remixer) &&
                        !name.Contains(parsed.Remixer, StringComparison.OrdinalIgnoreCase))
                    { abstained++; continue; }
                    proposed[track] = name;
                    track.NewFileNamePreview = name;
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex) { track.Status = $"NIM indisponível: {Friendly(ex)}"; abstained++; }
                ProgressValue = (index + 1) * 100d / targets.Count;
            }
        }
        catch (OperationCanceledException) { StatusMessage = "Revisão de nomes cancelada; nenhum arquivo foi alterado."; return; }
        finally { EndOperation(); }

        if (proposed.Count == 0)
        {
            Info("O NIM não encontrou nomes com evidência suficiente nas sugestões atuais. Execute Auto Tag online e confira os candidatos antes de tentar novamente.");
            return;
        }
        var plan = _renamePlans.Create(proposed.Keys, Settings.IncludeBpmInFileName, track => proposed[track]);
        if (plan.ReadyCount == 0)
        {
            Info($"Nenhum nome proposto pode ser aplicado.\n\n{plan.Summary}");
            RefreshNamePreviews();
            return;
        }
        var preview = string.Join("\n\n", plan.Items.Take(8).Select(item =>
            $"{Path.GetFileName(item.SourcePath)}\n→ {Path.GetFileName(item.DestinationPath)}\n{item.Reason}"));
        var playlistRisk = plan.Items.Count(item => item.State == RenamePlanState.Ready && item.Track.IsDjPlaylistReferenced);
        if (WpfMessageBox.Show(
            $"NVIDIA NIM propôs {proposed.Count} nome(s); {abstained} faixa(s) ficaram sem proposta.\n\n{plan.Summary}\n\n{preview}" +
            (playlistRisk > 0 && string.IsNullOrWhiteSpace(_rekordboxXmlPath)
                ? $"\n\nATENÇÃO: {playlistRisk} faixa(s) constam em playlists DJ e não há XML Rekordbox carregado para relink automático."
                : "") +
            "\n\nConfirmar apenas a renomeação dos itens prontos? As tags e o áudio não serão modificados.",
            "Conferir nomes sugeridos", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        { RefreshNamePreviews(); return; }

        if (!BeginOperation("Renomeando arquivos aprovados…")) return;
        RenameExecutionResult? execution = null;
        try
        {
            execution = await _renameExecution.ExecuteNamesOnlyAsync(plan,
                (_, previous, destination) => RemapPlaylistProtection(previous, destination),
                new Progress<RenameExecutionProgress>(value => ProgressValue = value.Percentage),
                _operationCancellation!.Token);
        }
        catch (OperationCanceledException) { StatusMessage = "Renomeação interrompida; itens concluídos estão no histórico."; }
        catch (Exception ex) { ShowError("Falha na renomeação com NIM.", ex); }
        finally { EndOperation(); }
        if (execution is { Renamed: > 0 } && !string.IsNullOrWhiteSpace(_rekordboxXmlPath) && File.Exists(_rekordboxXmlPath))
        {
            try { TryExportAutomaticRekordboxXml(execution.Mappings); }
            catch (Exception ex) { ShowError("Arquivos renomeados, mas o XML Rekordbox automático falhou.", ex); }
        }
        if (Directory.Exists(CurrentFolder)) await LoadFolderAsync(CurrentFolder);
        if (execution is not null)
            StatusMessage = $"NIM: {execution.Renamed} renomeado(s), {execution.Skipped} ignorado(s), {execution.Failed} falha(s); tags preservadas.";
    }

// Restored from the last compiled build; nullable flow metadata was lost during decompilation.
#pragma warning disable CS8600, CS8602, CS8604
private async Task RenameTracksAsync(List<TrackItem> targets, bool correctFromFileName)
	{
		Dictionary<TrackItem, TagSnapshot> dictionary = targets.Distinct().ToDictionary((TrackItem track) => track, (TrackItem track) => track.Snapshot());
		if (correctFromFileName)
		{
			IReadOnlyDictionary<string, ParsedMetadata> readOnlyDictionary = _filenameParser.Parse(targets.Select((TrackItem track) => track.FilePath));
			foreach (TrackItem target in targets)
			{
				NormalizePoolMetadata(target);
				if (readOnlyDictionary.TryGetValue(target.FilePath, out var value) && !(value.Confidence < 0.85))
				{
					target.TrackNumber = 0;
					string text = CreditDeduplication.Names(value.Artist);
					if (!string.IsNullOrWhiteSpace(text))
					{
						target.Artist = text;
					}
					target.Title = DjVersionTitleGuard.Preserve(target, value);
					if (!string.IsNullOrWhiteSpace(value.Key))
					{
						target.Key = value.Key;
					}
					if (!string.IsNullOrWhiteSpace(value.GenreTag))
					{
						target.Genre = value.GenreTag;
					}
					if (!string.IsNullOrWhiteSpace(value.Comment))
					{
						target.Comment = value.Comment;
					}
					DjVersionAssessment djVersionAssessment = _versionIntelligence.Assess(value);
					ApplyVersionAssessment(target, djVersionAssessment);
					string canonicalTags = djVersionAssessment.CanonicalTags;
					if (!string.IsNullOrWhiteSpace(canonicalTags))
					{
						target.CustomTags = DjVersionTitleGuard.MergeCanonicalTags(target.CustomTags, canonicalTags);
					}
				}
			}
		}
		if (correctFromFileName)
        {
            foreach (var target in targets)
            {
                NormalizePoolMetadata(target);
                MusicalKeyService.SeparateTrackFields(target);
                target.Title = FileNamingService.BuildTitle(target);
            }
        }
		RenamePlan renamePlan = _renamePlans.Create(targets, Settings.IncludeBpmInFileName);
		if (!correctFromFileName && renamePlan.ReadyCount == 0)
		{
			Info("Nenhum arquivo pronto para renomear.\n\n" + renamePlan.Summary);
			return;
		}
		if (renamePlan.ReadyCount == 0 && renamePlan.UnchangedCount == 0)
		{
			foreach (KeyValuePair<TrackItem, TagSnapshot> item in dictionary)
			{
				item.Key.Restore(item.Value);
			}
			RefreshNamePreviews();
			Info("A renomeação não pode começar.\n\n" + renamePlan.Summary + "\n\nResolva as colisões indicadas antes de tentar novamente.");
			return;
		}
		IEnumerable<string> values = from item in renamePlan.Items.Take(5)
			select $"{System.IO.Path.GetFileName(item.SourcePath)}\n→ {System.IO.Path.GetFileName(item.DestinationPath)}\n   {item.Reason}";
        var action = correctFromFileName ? "Corrigir tags e renomear" : "Só renomear arquivos";
        var explanation = correctFromFileName
            ? "Os dados internos e os nomes dos arquivos serão alterados."
            : "Só o nome dos arquivos muda. As tags serão preservadas.";
        var preview = string.Join("\n\n", values);
        if (WpfMessageBox.Show(this, $"{explanation}\n\n{renamePlan.Summary}" + MarkedOutsideFilterNotice(targets)
            + $"\n\n{preview}" + (targets.Count > 5 ? $"\n\nMais {targets.Count - 5} arquivo(s)." : "")
            + (renamePlan.BlockedCount > 0 ? "\nOs arquivos bloqueados serão ignorados." : "")
            + "\n\nDeseja continuar?", action, MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
		{
			foreach (KeyValuePair<TrackItem, TagSnapshot> item2 in dictionary)
			{
				item2.Key.Restore(item2.Value);
			}
			RefreshNamePreviews();
			StatusMessage = "Renomeação cancelada; nenhuma sugestão foi mantida nem gravada.";
			return;
		}
		List<RenamePlanItem> list = renamePlan.Items.Where((RenamePlanItem i) => i.State == RenamePlanState.Ready && i.Track.IsDjPlaylistReferenced).ToList();
		if (list.Count > 0 && string.IsNullOrWhiteSpace(_rekordboxXmlPath) && System.Windows.MessageBox.Show($"HIGH_RISK_WARNING: {list.Count:N0} arquivo(s) em uso em playlists Rekordbox/Serato sem XML carregado.\n\nRenomear deixará Missing Files no software do DJ.\n\nCarregue o XML em \"Ler Rekordbox\" para correção automática, ou confirme para prosseguir sem correção.", "Ecossistema DJ — risco alto", MessageBoxButton.OKCancel, MessageBoxImage.Exclamation) != MessageBoxResult.OK)
		{
			foreach (KeyValuePair<TrackItem, TagSnapshot> item3 in dictionary)
			{
				item3.Key.Restore(item3.Value);
			}
			RefreshNamePreviews();
			StatusMessage = "Renomeação bloqueada: carregue o XML do Rekordbox para atualização órfã.";
			return;
		}
		if (!BeginOperation(correctFromFileName ? "Corrigindo tags e renomeando arquivos…" : "Renomeando arquivos…"))
		{
			foreach (KeyValuePair<TrackItem, TagSnapshot> item4 in dictionary)
			{
				item4.Key.Restore(item4.Value);
			}
			RefreshNamePreviews();
			return;
		}
		CancellationToken token = _operationCancellation.Token;
		RenameExecutionResult execution = null;
		try
		{
			Progress<RenameExecutionProgress> progress = new Progress<RenameExecutionProgress>(delegate(RenameExecutionProgress renameExecutionProgress)
			{
				ProgressValue = renameExecutionProgress.Percentage;
				StatusMessage = $"Renomeando {renameExecutionProgress.Processed:N0} de {renameExecutionProgress.Total:N0}…";
			});
			void OnRenamed(TrackItem _, string previous, string destination) => RemapPlaylistProtection(previous, destination);
            execution = correctFromFileName
                ? await _renameExecution.ExecuteAsync(renamePlan, dictionary, OnRenamed, progress, token)
                : await _renameExecution.ExecuteNamesOnlyAsync(renamePlan, OnRenamed, progress, token);
			StatusMessage = $"{execution.Renamed:N0} renomeado(s), {execution.Skipped:N0} ignorado(s), {execution.Failed:N0} falha(s). Recarregando a biblioteca…";
		}
		catch (OperationCanceledException)
		{
			StatusMessage = "Renomeação cancelada. Itens já concluídos foram preservados no histórico.";
		}
		finally
		{
			EndOperation();
		}
		if (Directory.Exists(CurrentFolder))
		{
			await LoadFolderAsync(CurrentFolder);
		}
		if ((object)execution == null || execution.Renamed <= 0 || string.IsNullOrWhiteSpace(_rekordboxXmlPath) || !File.Exists(_rekordboxXmlPath))
		{
			return;
		}
		try
		{
			(string, int, int)? tuple = TryExportAutomaticRekordboxXml(execution.Mappings);
			if (tuple.HasValue)
			{
				StatusMessage = $"{execution.Renamed:N0} renomeado(s) · XML Rekordbox automático protegido com {tuple.Value.Item3:N0} referência(s) de playlist e {tuple.Value.Item2:N0} caminho(s) corrigido(s): {tuple.Value.Item1}";
				Info($"Renomeação concluída e XML do Rekordbox corrigido automaticamente.\n\nCaminhos atualizados: {tuple.Value.Item2:N0}\nReferências de playlists preservadas: {tuple.Value.Item3:N0}\n\nArquivo criado:\n{tuple.Value.Item1}\n\nImporte esta cópia no Rekordbox. O XML original não foi alterado.");
			}
		}
		catch (Exception ex2)
		{
			ShowError("Os arquivos foram renomeados, mas o XML automático não passou pela proteção. Use ‘XML da pasta’ para tentar novamente antes de abrir o Rekordbox.", ex2);
		}
	}

	private (string Path, int Relinked, int PlaylistReferences)? TryExportAutomaticRekordboxXml(IReadOnlyDictionary<string, string>? currentBatchMappings = null)
	{
		if (string.IsNullOrWhiteSpace(_rekordboxXmlPath) || !File.Exists(_rekordboxXmlPath))
		{
			return null;
		}
		string fullPath = System.IO.Path.GetFullPath(_rekordboxXmlPath);
		string text = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(fullPath), System.IO.Path.GetFileNameWithoutExtension(fullPath) + " - corrigido automaticamente pelo TagForge.xml");
		if (string.Equals(fullPath, System.IO.Path.GetFullPath(text), StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidOperationException("O XML automático não pode substituir o XML original.");
		}
		Dictionary<string, string> dictionary = new Dictionary<string, string>(_renameJournal.GetActiveMappings(), StringComparer.OrdinalIgnoreCase);
		if (currentBatchMappings != null)
		{
			foreach (KeyValuePair<string, string> currentBatchMapping in currentBatchMappings)
			{
				currentBatchMapping.Deconstruct(out var key, out var value);
				string key2 = key;
				string value2 = value;
				dictionary[key2] = value2;
			}
		}
		XDocument xDocument = XDocument.Load(fullPath, LoadOptions.None);
		int num = 0;
		foreach (XElement item in xDocument.Descendants("COLLECTION").SelectMany((XElement collection) => collection.Elements("TRACK")))
		{
			string text2 = RekordboxImportService.DecodeLocation(((string?)item.Attribute("Location")) ?? "");
			if (string.IsNullOrWhiteSpace(text2))
			{
				continue;
			}
			try
			{
				if (dictionary.ContainsKey(System.IO.Path.GetFullPath(text2)))
				{
					num++;
				}
			}
			catch (Exception ex) when (((ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) ? 1 : 0) != 0)
			{
			}
		}
		RekordboxRelinkResult rekordboxRelinkResult = _rekordboxDuplicateRelink.ExportRelinkedXml(fullPath, text, _duplicateGroups, Tracks.ToList(), dictionary);
		if (rekordboxRelinkResult.RenamedPathsUpdated != num)
		{
			throw new InvalidDataException($"O XML deveria corrigir {num:N0} caminho(s) renomeado(s), mas confirmou {rekordboxRelinkResult.RenamedPathsUpdated:N0}.");
		}
		RekordboxPreservationReport rekordboxPreservationReport = _rekordboxXmlValidation.ValidatePreservation(fullPath, text);
		if (!rekordboxPreservationReport.IsSafe)
		{
			throw new InvalidDataException("A validação detectou alteração nos TrackIDs ou na estrutura das playlists. O XML automático não deve ser importado.");
		}
		if (!_rekordboxXmlValidation.Validate(text).IsValid)
		{
			throw new InvalidDataException("O XML automático não passou na validação estrutural do Rekordbox.");
		}
		return (text, rekordboxRelinkResult.RenamedPathsUpdated, rekordboxPreservationReport.PlaylistReferenceCount);
	}

	private static void NormalizePoolMetadata(TrackItem track)
	{
		string text = DjFilenameNoise.ExtractSourceAnnotation(System.IO.Path.GetFileNameWithoutExtension(track.FilePath));
		if (string.IsNullOrWhiteSpace(track.Album) && !string.IsNullOrWhiteSpace(text))
		{
			track.Album = text;
		}
		track.Artist = DjFilenameNoise.RemoveSourceAnnotations(track.Artist);
		track.Title = DjFilenameNoise.RemoveSourceAnnotations(track.Title);
		track.Comment = DjFilenameNoise.RemoveSourceFromComment(track.Comment);
	}

	private void QuickTag_Click(object sender, RoutedEventArgs e)
	{
		if (CurrentTrack == null)
		{
			Info("Selecione uma faixa antes de adicionar uma versão.");
		}
		else if (sender is System.Windows.Controls.Button { Tag: string tag } && !string.IsNullOrWhiteSpace(tag))
		{
			List<string> list = CurrentTrack.CustomTags.Split('·', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
			if (!list.Contains<string>(tag, StringComparer.OrdinalIgnoreCase))
			{
				list.Add(tag);
			}
			CurrentTrack.CustomTags = string.Join(" · ", list);
			CurrentTrack.Title = FileNamingService.BuildTitle(CurrentTrack);
			CurrentTrack.Status = "Versão ‘" + tag + "’ adicionada ao título — aguarda gravação";
		}
	}

	private async void ImproveTagsWithAi_Click(object sender, RoutedEventArgs e)
	{
		if (CurrentTrack == null)
		{
			Info("Selecione uma faixa para revisar.");
			return;
		}
		if (string.IsNullOrWhiteSpace(_nvidiaNimApiKey))
		{
			Info("Configure a chave NVIDIA NIM nas APIs para revisar com IA.");
			return;
		}
		TrackItem track = CurrentTrack;
		List<MetadataCandidate> candidates = track.Suggestions.ToList();
		if (candidates.Count == 0)
		{
			Info("Use Auto Tag para reunir candidatos antes da revisão com NIM.");
		}
		else
		{
			if (!BeginOperation("NVIDIA NIM revisando evidências…"))
			{
				return;
			}
			try
			{
				int? num = await _nimReview.SelectCandidateAsync(track, _filenameParser.ParsePath(track.FilePath), candidates, _nvidiaNimApiKey, Settings.NvidiaNimModel, _operationCancellation.Token);
				if (!num.HasValue)
				{
					track.Status = "NIM: evidência insuficiente; revisão manual necessária";
					Info(track.Status);
					return;
				}
				track.Suggestion = candidates[num.Value];
				track.SetFieldDecisions(_fieldDecisions.Evaluate(track, track.Suggestion));
				track.Status = "NIM sugeriu " + track.Suggestion.Source + "; confira os campos antes de aplicar";
				RefreshReviewQueue();
				ShowIntelligenceReview();
			}
			catch (OperationCanceledException)
			{
				StatusMessage = "Revisão NIM cancelada.";
			}
			catch (Exception ex2)
			{
				ShowError("Falha na revisão com NIM.", ex2);
			}
			finally
			{
				EndOperation();
			}
		}
	}

	private void ApplyDjFieldsToSelected_Click(object sender, RoutedEventArgs e)
	{
		if (CurrentTrack == null)
		{
			Info("Selecione uma faixa de referência para copiar os atributos DJ.");
			return;
		}
		List<TrackItem> list = (from track in CheckedTracks()
			where track != CurrentTrack
			select track).ToList();
		if (list.Count == 0)
		{
			Info("Marque outras faixas para receber os atributos DJ.");
		}
		else
		{
			if (System.Windows.MessageBox.Show($"Copiar para {list.Count:N0} faixa(s): Gênero, Agrupamento, Versão/Remixer, Tom, Energia e Rating?\n\nArtista, Título, Álbum, BPM e Comentário não serão copiados.", "Aplicar atributos DJ", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
			{
				return;
			}
			foreach (TrackItem item in list)
			{
				if (!string.IsNullOrWhiteSpace(CurrentTrack.Genre))
				{
					item.Genre = CurrentTrack.Genre;
				}
				if (!string.IsNullOrWhiteSpace(CurrentTrack.Grouping))
				{
					item.Grouping = CurrentTrack.Grouping;
				}
				if (!string.IsNullOrWhiteSpace(CurrentTrack.CustomTags))
				{
					item.CustomTags = CurrentTrack.CustomTags;
					item.Title = FileNamingService.BuildTitle(item);
				}
				if (!string.IsNullOrWhiteSpace(CurrentTrack.Key))
				{
					item.Key = CurrentTrack.Key;
				}
				if (CurrentTrack.EnergyLevel > 0)
				{
					item.EnergyLevel = CurrentTrack.EnergyLevel;
				}
				if (CurrentTrack.Rating > 0)
				{
					item.Rating = CurrentTrack.Rating;
				}
				item.Status = "Atributos DJ copiados — aguardando gravação";
			}
			TracksView.Refresh();
			StatusMessage = $"Atributos DJ copiados para {list.Count:N0} faixa(s). Clique em Só gravar tags para confirmar.";
		}
	}

	private void BulkReplace_Click(object sender, RoutedEventArgs e)
	{
		string find = ToolbarBulkFindTextBox.Text;
		if (string.IsNullOrWhiteSpace(find))
		{
			Info("Informe o texto que deseja localizar.");
			return;
		}
		string replacement = ToolbarBulkReplaceTextBox.Text;
		ApplyBulkTextChange((string value) => value.Replace(find, replacement ?? "", StringComparison.OrdinalIgnoreCase), "Substituir ‘" + find + "’");
	}

	private void BulkClearField_Click(object sender, RoutedEventArgs e)
	{
		ApplyBulkTextChange((string _) => "", "Apagar o campo selecionado");
	}

	private void BulkCleanJunk_Click(object sender, RoutedEventArgs e)
	{
		if (!Settings.CleanPromotionalJunkEnabled)
		{
			Info("Ative primeiro a regra 'Remover propaganda/contatos' para executar esta limpeza.");
			return;
		}
		TagCleanupOptions options = new TagCleanupOptions(Settings.CleanWebsites, Settings.CleanEmail, Settings.CleanPhones, Settings.CleanSocial, Settings.CleanDownloads, Settings.CleanPoolAnnotations);
		ApplyBulkTextChange((string value) => TagTextCleaner.Clean(value, options), "Limpar categorias selecionadas", cleanExtendedMetadata: true);
	}

	private void BulkArtwork_Click(object sender, RoutedEventArgs e)
	{
		List<TrackItem> list = CheckedTracks();
		if (list.Count == 0)
		{
			Info("Marque as faixas que receberão a mesma capa.");
			return;
		}
		Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
		{
			Title = "Escolha a capa para as faixas marcadas",
			Filter = "Imagens de capa|*.jpg;*.jpeg;*.png;*.webp;*.bmp|Todos os arquivos|*.*",
			Multiselect = false
		};
		if (openFileDialog.ShowDialog(this) != true) return;
		var artwork = LoadArtworkPreview(openFileDialog.FileName);
		if (artwork is null)
		{
			Info("Não foi possível abrir a imagem. Escolha uma capa JPG ou PNG válida.");
			return;
		}
		if (WpfMessageBox.Show(this, $"Preparar esta capa para {list.Count:N0} faixa(s) marcada(s)?"
			+ MarkedOutsideFilterNotice(list) + "\n\nConfira a capa na prévia antes de usar Gravar.",
			"Capa em lote", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
			return;
		foreach (TrackItem item in list)
		{
			item.PendingArtworkPath = openFileDialog.FileName;
			item.Artwork = artwork;
			item.Status = "Capa em lote escolhida — aguardando gravação";
		}
		TracksView.Refresh();
		StatusMessage = $"Capa preparada para {list.Count:N0} faixa(s). Revise e clique em Gravar para incorporar nos arquivos.";
	}

	private static BitmapImage? LoadArtworkPreview(string path)
	{
		try
		{
			BitmapImage bitmapImage = new BitmapImage();
			bitmapImage.BeginInit();
			bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
			bitmapImage.DecodePixelWidth = 512;
			bitmapImage.UriSource = new Uri(path, UriKind.Absolute);
			bitmapImage.EndInit();
			((Freezable)bitmapImage).Freeze();
			return bitmapImage;
		}
		catch
		{
			return null;
		}
	}

	private void ApplyBulkTextChange(Func<string, string> transform, string action, bool cleanExtendedMetadata = false)
	{
		var targets = CheckedTracks();
		if (targets.Count == 0)
		{
			Info("Marque as faixas que deseja editar em lote.");
			return;
		}
		FlushLibrarySearch();
		var fields = BulkFields((ToolbarBulkTagFieldBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "All").ToArray();
		var changes = new List<(TrackItem Track, string Field, string Before, string After)>();
		var affected = new HashSet<TrackItem>();
		foreach (var track in targets)
		{
			if (cleanExtendedMetadata) affected.Add(track);
			foreach (var field in fields)
			{
				var before = ReadBulkText(track, field);
				var after = transform(before);
				if (string.Equals(before, after, StringComparison.Ordinal)) continue;
				changes.Add((track, field, before, after));
				affected.Add(track);
			}
		}
		if (affected.Count == 0)
		{
			Info("Nenhuma das faixas marcadas possui texto compatível com essa ação.");
			return;
		}

		var rows = changes.Select(change => new BulkTagPreviewRow(change.Track.FilePath, BulkFieldLabel(change.Field),
			change.Before, change.After)).ToArray();
		var hiddenCount = affected.Count(track => !FilterTrack(track));
		var preview = new BulkTagPreviewWindow(action, affected.Count, targets.Count, hiddenCount, cleanExtendedMetadata, rows)
		{
			Owner = this
		};
#if DEBUG
		if (UiPreviewMode is not null) preview.ShowInTaskbar = true;
#endif
		if (preview.ShowDialog() != true) return;

		var currentTracks = Tracks.ToHashSet();
		if (!affected.IsSubsetOf(currentTracks) ||
			changes.Any(change => !string.Equals(ReadBulkText(change.Track, change.Field), change.Before, StringComparison.Ordinal)))
		{
			Info("A biblioteca mudou durante a conferência. Abra a prévia novamente.");
			return;
		}
		foreach (var change in changes)
			WriteBulkText(change.Track, change.Field, change.After);
		foreach (var track in affected)
		{
			if (cleanExtendedMetadata) track.RemovePromotionalMetadata = true;
			UpdateNamePreview(track);
			track.Status = "Edição em lote preparada • aguarda gravação";
		}
		TracksView.Refresh();
		RefreshReviewQueue();
		StatusMessage = $"Edição em lote preparada para {affected.Count:N0} faixa(s). Clique em Gravar para confirmar.";
	}

	private static string BulkFieldLabel(string field) => field switch
	{
		"Artist" => "Artista",
		"Title" => "Título",
		"Album" => "Álbum",
		"AlbumArtist" => "Artista do álbum",
		"Genre" => "Gênero",
		"Comment" => "Comentário",
		"Grouping" => "Agrupamento",
		"CustomTags" => "Versão/remixer",
		_ => field
	};

	private static IEnumerable<string> BulkFields(string selected)
	{
		if (!(selected == "All"))
		{
			return new[] { selected };
		}
		return new[] { "Artist", "Title", "Album", "AlbumArtist", "Genre", "Comment", "Grouping", "CustomTags", "Label", "Mood" };
	}

	private static string ReadBulkText(TrackItem track, string field)
	{
		return field switch
		{
			"Artist" => track.Artist, 
			"Title" => track.Title, 
			"Album" => track.Album, 
			"AlbumArtist" => track.AlbumArtist, 
			"Genre" => track.Genre, 
			"Comment" => track.Comment, 
			"Grouping" => track.Grouping, 
			"CustomTags" => track.CustomTags, 
			"Label" => track.Label, 
			"Mood" => track.Mood, 
			_ => "", 
		};
	}

	private static void WriteBulkText(TrackItem track, string field, string value)
	{
		if (field == null)
		{
			return;
		}
		switch (field.Length)
		{
		case 5:
			switch (field[0])
			{
			case 'T':
				if (field == "Title")
				{
					track.Title = value;
				}
				break;
			case 'A':
				if (field == "Album")
				{
					track.Album = value;
				}
				break;
			case 'G':
				if (field == "Genre")
				{
					track.Genre = value;
				}
				break;
			case 'L':
				if (field == "Label")
				{
					track.Label = value;
				}
				break;
			}
			break;
		case 6:
			if (field == "Artist")
			{
				track.Artist = value;
			}
			break;
		case 11:
			if (field == "AlbumArtist")
			{
				track.AlbumArtist = value;
			}
			break;
		case 7:
			if (field == "Comment")
			{
				track.Comment = value;
			}
			break;
		case 8:
			if (field == "Grouping")
			{
				track.Grouping = value;
			}
			break;
		case 10:
			if (field == "CustomTags")
			{
				track.CustomTags = value;
			}
			break;
		case 4:
			if (field == "Mood")
			{
				track.Mood = value;
			}
			break;
		case 9:
			break;
		}
	}

	private async void SaveTags_Click(object sender, RoutedEventArgs e)
	{
		List<TrackItem> targets = CheckedTracks();
		if (targets.Count == 0)
		{
			Info("Selecione pelo menos uma faixa para gravar.");
		}
		else
		{
			if (WpfMessageBox.Show(this, $"Gravar somente as tags de {targets.Count:N0} faixa(s)?"
				+ MarkedOutsideFilterNotice(targets) + "\n\nOs nomes dos arquivos e as pastas serão preservados.",
				"Confirmar gravação", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK
				|| !BeginOperation("Gravando tags com segurança…"))
			{
				return;
			}
			CancellationToken cancellationToken = _operationCancellation.Token;
			_lastWrite.Clear();
			int saved = 0;
			try
			{
				string journalId = await _operationJournal.BeginAsync("WriteTags", $"Gravação de tags em {targets.Count:N0} faixa(s)", cancellationToken);
				foreach (TrackItem track in targets)
				{
					cancellationToken.ThrowIfCancellationRequested();
					TagSnapshot before = track.Original;
					track.Status = "Gravando…";
					string journalItemId = null;
					bool journalApplied = false;
					try
					{
						TagSnapshot beforeSnapshot = _tagService.Read(track.FilePath, includeArtwork: false).Snapshot();
						journalItemId = await _operationJournal.PrepareItemAsync(journalId, track, beforeSnapshot, cancellationToken);
						MusicalKeyService.SeparateTrackFields(track);
						track.Artist = _tagService.FormatArtistText(CreditDeduplication.Names(track.Artist));
						track.AlbumArtist = _tagService.FormatArtistText(track.AlbumArtist);
						track.Title = FileNamingService.BuildTitle(track);
						await _tagHistory.RecordAsync(track, cancellationToken);
						await _tagService.WriteSafelyAsync(track, createSafetyCopy: false, cancellationToken);
						await _operationJournal.MarkAppliedAsync(journalId, journalItemId, track, cancellationToken);
						journalApplied = true;
						await _baseTagForge.SaveConfirmedAsync(track, cancellationToken);
						if (!string.IsNullOrWhiteSpace(track.Genre) && !string.Equals(before.Genre, track.Genre, StringComparison.OrdinalIgnoreCase))
						{
							_feedbackLoop.Record(before.Genre, track.Genre);
						}
						await LearnConfirmedSuggestionAsync(track, cancellationToken);
						await _entityLexicon.ConfirmEntityAsync(track.Artist, LexiconEntityRole.Artist, null, cancellationToken);
						_lastWrite[track.FilePath] = before;
						track.Original = track.Snapshot();
						await _djCache.SaveAsync(track, cancellationToken);
						await _operationJournal.MarkVerifiedAsync(journalId, journalItemId, cancellationToken);
						track.Status = "Tags gravadas";
						saved++;
					}
					catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
					{
						throw;
					}
					catch (Exception ex2)
					{
						if (journalItemId != null && !journalApplied)
						{
							await _operationJournal.MarkFailedAsync(journalId, journalItemId, ex2, CancellationToken.None);
						}
						track.Status = "Erro ao gravar: " + Friendly(ex2);
					}
					ProgressValue = (double)(saved + targets.Count((TrackItem t) => t.Status.StartsWith("Erro"))) * 100.0 / (double)targets.Count;
				}
				await _operationJournal.CompleteAsync(journalId, cancellationToken);
				StatusMessage = $"{saved:N0} faixa(s) atualizadas em operação reversível. Nenhum arquivo foi movido ou renomeado.";
			}
			catch (OperationCanceledException)
			{
				StatusMessage = "Gravação cancelada.";
			}
			finally
			{
				EndOperation();
			}
		}
	}

	private void ApplySuggestion_Click(object sender, RoutedEventArgs e)
	{
		if (CurrentTrack?.Suggestion == null)
		{
			Info("Esta faixa ainda não tem uma sugestão.");
		}
		else if (CurrentTrack.Suggestion.IsSafeForBatch || System.Windows.MessageBox.Show($"Esta sugestão está classificada como {CurrentTrack.Suggestion.EvidenceLevel}.\n\n{CurrentTrack.Suggestion.MatchReason}\n\nAplicar somente na tela para revisão manual?", "Sugestão exige revisão", MessageBoxButton.OKCancel, MessageBoxImage.Exclamation) == MessageBoxResult.OK)
		{
			CurrentTrack.ApplySuggestion();
			UpdateNamePreview(CurrentTrack);
			RefreshReviewQueue();
			StatusMessage = "Sugestão aplicada somente na tela. Use Só gravar tags na Biblioteca para confirmar.";
		}
	}

	private async Task LearnConfirmedSuggestionAsync(TrackItem track, CancellationToken cancellationToken)
	{
		MetadataCandidate suggestion = track.Suggestion;
		if (suggestion != null && !string.IsNullOrWhiteSpace(track.Artist) && !(EntityLexiconService.Normalize(track.Artist) != EntityLexiconService.Normalize(suggestion.Artist)))
		{
			string text = track.Original.Artist?.Trim() ?? "";
			if (text.Length != 0 && !(EntityLexiconService.Normalize(text) == EntityLexiconService.Normalize(track.Artist)))
			{
				await _entityLexicon.ConfirmEntityAsync(track.Artist, LexiconEntityRole.Artist, text, cancellationToken);
			}
		}
	}

	private void SuggestionSelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if (CurrentTrack != null)
		{
			CurrentTrack.SetFieldDecisions(_fieldDecisions.Evaluate(CurrentTrack, CurrentTrack.Suggestion));
		}
	}

	private void RejectSuggestion_Click(object sender, RoutedEventArgs e)
	{
		TrackItem currentTrack = CurrentTrack;
		MetadataCandidate metadataCandidate = currentTrack?.Suggestion;
		if (currentTrack == null || metadataCandidate == null)
		{
			Info("Escolha uma alternativa para descartar.");
			return;
		}
		currentTrack.Suggestions.Remove(metadataCandidate);
		currentTrack.Suggestion = currentTrack.Suggestions.FirstOrDefault();
		currentTrack.SetFieldDecisions(_fieldDecisions.Evaluate(currentTrack, currentTrack.Suggestion));
		currentTrack.Status = ((currentTrack.Suggestion == null) ? "Todas as alternativas descartadas · edite manualmente" : "Alternativa descartada · escolha outra");
		RefreshReviewQueue();
		StatusMessage = "Alternativa removida somente desta revisão; nenhuma tag foi gravada.";
	}

	private void RestoreOriginalReview_Click(object sender, RoutedEventArgs e)
	{
		if (CurrentTrack == null)
		{
			Info("Selecione uma faixa para restaurar.");
			return;
		}
		CurrentTrack.Restore(CurrentTrack.Original);
		UpdateNamePreview(CurrentTrack);
		CurrentTrack.Status = "Dados originais restaurados na tela";
		RefreshReviewQueue();
		StatusMessage = "Dados originais restaurados. Nenhuma tag foi gravada.";
	}

	private async void SaveManualReviewCorrection_Click(object sender, RoutedEventArgs e)
	{
		TrackItem currentTrack = CurrentTrack;
		if (currentTrack == null)
		{
			Info("Selecione uma faixa para salvar a correção.");
			return;
		}
		if (string.IsNullOrWhiteSpace(currentTrack.Artist) || string.IsNullOrWhiteSpace(currentTrack.Title))
		{
			Info("Preencha Artista original e Título antes de marcar a faixa como corrigida.");
			return;
		}
		currentTrack.Artist = currentTrack.Artist.Trim();
		currentTrack.Title = currentTrack.Title.Trim();
		currentTrack.Album = currentTrack.Album.Trim();
		currentTrack.Genre = currentTrack.Genre.Trim();
		currentTrack.CustomTags = currentTrack.CustomTags.Trim();
		currentTrack.IsChecked = true;
		currentTrack.SetSuggestions(Array.Empty<MetadataCandidate>());
		currentTrack.SetFieldDecisions(Array.Empty<FieldDecision>());
		currentTrack.TextResolution = null;
		currentTrack.Confidence = 100.0;
		currentTrack.Status = "Corrigida manualmente — aguardando gravação";
		UpdateNamePreview(currentTrack);
		TracksView.Refresh();
		RefreshReviewQueue();
		IReadOnlyList<TrackItem> reviewTracks = FilteredReviewTracks;
		if (reviewTracks.Count > 0)
		{
			CurrentTrack = reviewTracks[0];
			ReviewQueueGrid.SelectedItem = CurrentTrack;
			ReviewQueueGrid.ScrollIntoView(CurrentTrack);
			StatusMessage = $"Correção preparada. Restam {reviewTracks.Count:N0} faixa(s) neste filtro.";
		}
		else
		{
			ReviewQueueGrid.SelectedItem = null;
			StatusMessage = ReviewTracks.Count > 0
				? "Correção preparada. Mude o filtro para ver as outras pendências."
				: "Revisão concluída. Use Gravar na Biblioteca para escrever as alterações.";
		}
		await RememberLibraryAsync();
	}

	private void SetSuggestions(TrackItem track, IEnumerable<MetadataCandidate> candidates)
	{
		track.SetSuggestions(candidates);
		track.SetFieldDecisions(_fieldDecisions.Evaluate(track, track.Suggestion));
	}

	private static void PromoteCandidate(List<MetadataCandidate> candidates, int? selectedIndex)
	{
		if (selectedIndex.HasValue)
		{
			int valueOrDefault = selectedIndex.GetValueOrDefault();
			if (valueOrDefault > 0 && valueOrDefault < candidates.Count)
			{
				MetadataCandidate item = candidates[valueOrDefault];
				candidates.RemoveAt(valueOrDefault);
				candidates.Insert(0, item);
			}
		}
	}

	private void ApplyTextResolution_Click(object sender, RoutedEventArgs e)
	{
		ApplyTextResolution(remember: false);
	}

	private async void RememberTextResolution_Click(object sender, RoutedEventArgs e)
	{
		TextResolution textResolution = CurrentTrack?.TextResolution;
		if ((object)textResolution == null)
		{
			Info("Esta faixa não possui sugestão textual pendente.");
			return;
		}
		ApplyTextResolution(remember: false);
		try
		{
			await _entityLexicon.ConfirmEntityAsync(textResolution.Canonical, textResolution.Role, textResolution.Input);
			CurrentTrack.TextResolution = null;
			StatusMessage = "Correção aplicada na tela e lembrada como alias local.";
		}
		catch (Exception ex)
		{
			ShowError("A correção foi aplicada, mas não pôde ser lembrada no léxico.", ex);
		}
	}

	private async void RejectTextResolution_Click(object sender, RoutedEventArgs e)
	{
		TextResolution textResolution = CurrentTrack?.TextResolution;
		if ((object)textResolution == null)
		{
			Info("Esta faixa não possui sugestão textual pendente.");
			return;
		}
		try
		{
			await _entityLexicon.RejectAsync(textResolution.Input, textResolution.EntityId, textResolution.Role);
			CurrentTrack.TextResolution = null;
			StatusMessage = "Associação rejeitada. O par específico não será sugerido novamente.";
		}
		catch (Exception ex)
		{
			ShowError("Não foi possível registrar a rejeição.", ex);
		}
	}

	private void IgnoreTextResolution_Click(object sender, RoutedEventArgs e)
	{
		if (CurrentTrack != null)
		{
			CurrentTrack.TextResolution = null;
		}
		StatusMessage = "Sugestão textual ignorada sem criar aprendizado.";
	}

	private void ApplyTextResolution(bool remember)
	{
		TrackItem currentTrack = CurrentTrack;
		TextResolution textResolution = currentTrack?.TextResolution;
		if (currentTrack == null || (object)textResolution == null)
		{
			Info("Esta faixa não possui sugestão textual pendente.");
			return;
		}
		if (textResolution.Role == LexiconEntityRole.Artist)
		{
			currentTrack.Artist = textResolution.Canonical;
		}
		else
		{
			List<string> list = currentTrack.CustomTags.Split('·', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
			bool flag = false;
			for (int i = 0; i < list.Count; i++)
			{
				if (EntityLexiconService.Normalize(list[i]) == EntityLexiconService.Normalize(textResolution.Input))
				{
					list[i] = textResolution.Canonical;
					flag = true;
				}
			}
			if (!flag)
			{
				list.Insert(0, textResolution.Canonical);
			}
			currentTrack.CustomTags = string.Join(" · ", list.Distinct<string>(StringComparer.OrdinalIgnoreCase));
		}
		currentTrack.TextResolution = null;
		UpdateNamePreview(currentTrack);
		StatusMessage = "Correção textual aplicada somente na tela; nada foi gravado ou aprendido.";
	}

	private void OpenSuggestionSource_Click(object sender, RoutedEventArgs e)
	{
		string text = CurrentTrack?.Suggestion?.SourceUrl;
		Uri result = default(Uri);
		bool flag = string.IsNullOrWhiteSpace(text) || !Uri.TryCreate(text, UriKind.Absolute, out result);
		if (!flag)
		{
			string scheme = result.Scheme;
			bool flag2 = ((scheme == "http" || scheme == "https") ? true : false);
			flag = !flag2;
		}
		if (flag)
		{
			Info("Esta sugestão não possui uma página pública de origem.");
			return;
		}
		try
		{
			Process.Start(new ProcessStartInfo(result.AbsoluteUri)
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			ShowError("Não foi possível abrir a fonte desta sugestão.", ex);
		}
	}

	private void SearchCurrentTrackOnWeb_Click(object sender, RoutedEventArgs e)
	{
		TrackItem currentTrack = CurrentTrack;
		if (currentTrack == null)
		{
			Info("Selecione uma faixa antes de pesquisar.");
			return;
		}
		string text = ((!string.IsNullOrWhiteSpace(currentTrack.Artist)) ? currentTrack.Artist : (currentTrack.Suggestion?.Artist ?? ""));
		string text2 = ((!string.IsNullOrWhiteSpace(currentTrack.Title)) ? currentTrack.Title : (currentTrack.Suggestion?.Title ?? ""));
		string text3 = string.Join(" ", new string[4] { text, text2, currentTrack.CustomTags, "official release" }.Where((string value) => !string.IsNullOrWhiteSpace(value)));
		if (string.IsNullOrWhiteSpace(text3))
		{
			Info("Não há artista ou título suficiente para montar a busca.");
		}
		else if (System.Windows.MessageBox.Show("Abrir a busca na web para esta faixa?\n\nO TagForge enviará ao navegador somente artista, título e versão. Resultados externos não serão importados nem aplicados automaticamente.", "Pesquisa web manual", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
		{
			try
			{
				Process.Start(new ProcessStartInfo("https://www.google.com/search?q=" + Uri.EscapeDataString(text3))
				{
					UseShellExecute = true
				});
				StatusMessage = "Pesquisa aberta no navegador. Compare a fonte e faça a correção manualmente se necessário.";
			}
			catch (Exception ex)
			{
				ShowError("Não foi possível abrir a pesquisa na web.", ex);
			}
		}
	}

	private void ApplySuggestionsToSelected_Click(object sender, RoutedEventArgs e)
	{
		var scope = ReviewFilterBox.SelectedIndex > 0 ? FilteredReviewTracks : Tracks;
		var list = scope.Where(track => track.IsChecked && track.Suggestion is not null).ToList();
		if (list.Count == 0)
		{
			Info("Nenhuma faixa selecionada possui sugestão disponível.");
			return;
		}
		double threshold = Math.Clamp(Settings.AutoApplyThreshold, 70.0, 100.0);
		List<TrackItem> list2 = list.Where((TrackItem track) => MetadataAutomationPolicy.MeetsAutomaticThreshold(track.Suggestion, threshold) && (track.Suggestion.IsLocallyConfirmed || (!track.VersionClassification.Contains("não confirmada", StringComparison.OrdinalIgnoreCase) && !track.VersionClassification.Contains("independente", StringComparison.OrdinalIgnoreCase) && !track.VersionClassification.Contains("ambígua", StringComparison.OrdinalIgnoreCase) && !track.VersionClassification.Contains("contextual", StringComparison.OrdinalIgnoreCase) && !track.VersionClassification.Contains("revisão obrigatória", StringComparison.OrdinalIgnoreCase)))).ToList();
		int value = list.Count - list2.Count;
		if (list2.Count == 0)
		{
			Info($"As {value:N0} sugestão(ões) selecionada(s) precisam de revisão manual. Nenhuma foi aplicada em lote.");
		}
		else
		{
			if (System.Windows.MessageBox.Show($"Aplicar {list2.Count:N0} sugestão(ões) segura(s), com confiança mínima de {threshold:0}%?\n\n{value:N0} item(ns) ambíguo(s) ou versão(ões) independente(s) permanecerão para revisão manual. As alterações ficarão somente na tela até você clicar em Só gravar tags.", "Aplicar sugestões", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
			{
				return;
			}
			foreach (TrackItem item in list2)
			{
				item.ApplySuggestion(safeOnly: true);
				UpdateNamePreview(item);
			}
			TracksView.Refresh();
			RefreshReviewQueue();
			StatusMessage = $"{list2.Count:N0} sugestão(ões) segura(s) aplicada(s); {value:N0} mantida(s) para revisão. Nada foi gravado nos arquivos.";
		}
	}

	private void AcoustIdKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
	{
		if (sender is PasswordBox passwordBox)
		{
			Settings.AcoustIdApiKey = passwordBox.Password;
		}
	}

	private void DiscogsTokenBox_PasswordChanged(object sender, RoutedEventArgs e)
	{
		if (sender is PasswordBox passwordBox)
		{
			Settings.DiscogsToken = passwordBox.Password;
		}
	}

	private void AudDApiTokenBox_PasswordChanged(object sender, RoutedEventArgs e)
	{
		if (sender is PasswordBox passwordBox)
		{
			Settings.AudDApiToken = passwordBox.Password;
		}
	}

	private void NvidiaNimKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
	{
		if (sender is PasswordBox passwordBox)
		{
			_nvidiaNimApiKey = passwordBox.Password;
		}
	}

	private async void TestNvidiaNim_Click(object sender, RoutedEventArgs e)
	{
		if (string.IsNullOrWhiteSpace(_nvidiaNimApiKey))
		{
			Info("Cole sua chave NVIDIA NIM antes de testar.");
		}
		else
		{
			if (!BeginOperation("Testando NVIDIA NIM…"))
			{
				return;
			}
			try
			{
				await _nimReview.TestConnectionAsync(_nvidiaNimApiKey, Settings.NvidiaNimModel, _operationCancellation.Token);
				_secureApiKeys.SaveNvidiaNimKey(_nvidiaNimApiKey);
				StatusMessage = "NVIDIA NIM disponível para revisar candidatos e nomes.";
				Info("Chave confirmada e salva no Windows. A Central de Enriquecimento agora pode comparar os resultados do YouTube, SoundCloud e catálogos com NIM.");
			}
			catch (OperationCanceledException)
			{
				StatusMessage = "Teste do NVIDIA NIM cancelado.";
			}
			catch (Exception ex2)
			{
				ShowError("Não foi possível conectar ao NVIDIA NIM.", ex2);
			}
			finally
			{
				EndOperation();
			}
		}
	}

	private void OpenNvidiaNimKeys_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			Process.Start(new ProcessStartInfo("https://build.nvidia.com/")
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			ShowError("Não foi possível abrir o NVIDIA NIM.", ex);
		}
	}

	private void RemoveNvidiaNimKey_Click(object sender, RoutedEventArgs e)
	{
		try
		{
			_secureApiKeys.DeleteNvidiaNimKey();
			_nvidiaNimApiKey = "";
			NvidiaNimKeyBox.Password = "";
			StatusMessage = "Chave NVIDIA NIM removida.";
		}
		catch (Exception ex)
		{
			ShowError("Não foi possível remover a chave NVIDIA NIM.", ex);
		}
	}

	
#pragma warning restore CS8600, CS8602, CS8604

    private void OpenAudDDashboard_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://dashboard.audd.io/") { UseShellExecute = true });
            StatusMessage = "Painel do AudD aberto no navegador.";
        }
        catch (Exception ex) { ShowError("Não foi possível abrir o painel do AudD.", ex); }
    }


    private void SelectVisible_Click(object sender, RoutedEventArgs e)
    {
        FlushLibrarySearch();
        var view = VolumeWorkspace.IsVisible ? VolumeTracksView : TracksView;
        var visible = view.Cast<TrackItem>().ToHashSet();
        if (visible.Count == 0) { StatusMessage = "Nenhuma música visível para selecionar."; return; }
        // O comando define o lote exatamente como o DJ está vendo: itens ocultos
        // por filtros não podem continuar marcados silenciosamente.
        foreach (var track in Tracks) track.IsChecked = visible.Contains(track);
        StatusMessage = $"Lote definido: somente as {visible.Count:N0} música(s) visível(is). Proteção contra exclusão continua ativa.";
        RefreshSelectionCounts();
    }

    private void ClearSelection_Click(object sender, RoutedEventArgs e)
    {
        foreach (var track in Tracks) track.IsChecked = false;
        StatusMessage = "Seleção limpa. Nenhuma música será processada até você marcar um lote.";
        RefreshSelectionCounts();
    }

    private void SelectGridHeader_Click(object sender, RoutedEventArgs e)
    {
        FlushLibrarySearch();
        var select = sender is System.Windows.Controls.CheckBox { IsChecked: true };
        var visible = TracksView.Cast<TrackItem>().ToList();
        foreach (var track in visible) track.IsChecked = select;
        StatusMessage = select
            ? $"Todas as {visible.Count:N0} músicas visíveis foram selecionadas."
            : $"As {visible.Count:N0} músicas visíveis foram desmarcadas.";
        RefreshSelectionCounts();
    }

    private void ProtectRekordboxXml_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Escolha o XML do Rekordbox como referência leve de playlists",
            Filter = "Rekordbox XML|*.xml"
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            _rekordboxXmlPath = dialog.FileName;
            _rekordboxProtectedPaths.Clear();
            _rekordboxPlaylistCounts.Clear();
            foreach (var track in Tracks)
            {
                var fullPath = Path.GetFullPath(track.FilePath);
                track.DjPlaylistReferenceCount = _virtualDjPlaylistCounts.GetValueOrDefault(fullPath);
                track.IsCleanupProtected = IsIgnoredPath(track.FilePath) || IsVirtualDjProtected(track.FilePath);
            }
            var usage = _rekordboxProtection.ReadUsage(dialog.FileName);
            foreach (var (path, count) in usage.PlaylistReferenceCounts) { _rekordboxProtectedPaths.Add(path); _rekordboxPlaylistCounts[path] = count; }
            ApplyRenameMappingsToProtection(_rekordboxPlaylistCounts, _rekordboxProtectedPaths);
            var matches = Tracks.Count(track => IsRekordboxProtected(track.FilePath));
            foreach (var track in Tracks.Where(track => IsRekordboxProtected(track.FilePath)))
            {
                var fullPath = Path.GetFullPath(track.FilePath);
                track.DjPlaylistReferenceCount += _rekordboxPlaylistCounts.GetValueOrDefault(fullPath);
                track.IsCleanupProtected = true;
                track.Status = $"Rekordbox · usada em {track.DjPlaylistReferenceCount:N0} playlist(s) · protegida";
            }
            foreach (var group in _duplicateGroups)
            {
                var keeper = DuplicateService.ChooseRecommendedKeeper(group.Tracks);
                foreach (var track in group.Tracks) track.IsRecommendedKeeper = ReferenceEquals(track, keeper);
            }
            _protectedTrackCount = Tracks.Count(track => IsIgnoredPath(track.FilePath) || IsRekordboxProtected(track.FilePath));
            OnPropertyChanged(nameof(DuplicatesSummary));
            StatusMessage = $"XML Rekordbox lido: {usage.CollectionPaths.Count:N0} faixa(s) na coleção e {matches:N0} usada(s) em playlists ficaram protegidas. Duplicatas fora de playlists podem ser descartadas após revisão.";
        }
        catch (Exception ex) { ShowError("Não foi possível ler o XML do Rekordbox.", ex); }
    }

    private async void FindDuplicates_Click(object sender, RoutedEventArgs e) => await FindDuplicatesAsync();

    private void ProtectVirtualDjLists_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Escolha a pasta My Lists do VirtualDJ 2024+",
            UseDescriptionForTitle = true
        };
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        try
        {
            var usage = _virtualDjExport.ReadListUsage(dialog.SelectedPath);
            _virtualDjProtectedPaths.Clear();
            _virtualDjPlaylistCounts.Clear();
            foreach (var (path, count) in usage) { _virtualDjProtectedPaths.Add(path); _virtualDjPlaylistCounts[path] = count; }
            ApplyRenameMappingsToProtection(_virtualDjPlaylistCounts, _virtualDjProtectedPaths);
            var matches = 0;
            foreach (var track in Tracks)
            {
                var fullPath = Path.GetFullPath(track.FilePath);
                track.DjPlaylistReferenceCount = _rekordboxPlaylistCounts.GetValueOrDefault(fullPath);
                track.IsCleanupProtected = IsIgnoredPath(track.FilePath) || IsRekordboxProtected(track.FilePath);
                if (!IsVirtualDjProtected(track.FilePath)) continue;
                var references = _virtualDjPlaylistCounts.GetValueOrDefault(fullPath);
                track.DjPlaylistReferenceCount += references;
                track.IsCleanupProtected = true;
                track.Status = $"VirtualDJ · usada em {references:N0} lista(s) · protegida";
                matches++;
            }
            foreach (var group in _duplicateGroups)
            {
                var keeper = DuplicateService.ChooseRecommendedKeeper(group.Tracks);
                foreach (var track in group.Tracks) track.IsRecommendedKeeper = ReferenceEquals(track, keeper);
            }
            _protectedTrackCount = Tracks.Count(track => IsIgnoredPath(track.FilePath) || IsAnyDjPlaylistProtected(track.FilePath));
            OnPropertyChanged(nameof(DuplicatesSummary));
            StatusMessage = $"VirtualDJ: {matches:N0} faixa(s) realmente usadas nas listas foram protegidas e ganharam prioridade entre duplicatas.";
        }
        catch (Exception ex) { ShowError("Não foi possível ler as listas do VirtualDJ.", ex); }
    }

    private void RemapPlaylistProtection(string previousPath, string newPath)
    {
        MoveProtectionEntry(_rekordboxPlaylistCounts, _rekordboxProtectedPaths, previousPath, newPath);
        MoveProtectionEntry(_virtualDjPlaylistCounts, _virtualDjProtectedPaths, previousPath, newPath);
    }

    private static void MoveProtectionEntry(
        Dictionary<string, int> counts,
        HashSet<string> protectedPaths,
        string previousPath,
        string newPath)
    {
        var oldFullPath = Path.GetFullPath(previousPath);
        if (!counts.TryGetValue(oldFullPath, out var references) && !protectedPaths.Contains(oldFullPath)) return;
        var newFullPath = Path.GetFullPath(newPath);
        counts[newFullPath] = Math.Max(counts.GetValueOrDefault(newFullPath), references);
        protectedPaths.Add(newFullPath);
    }

    private void ApplyRenameMappingsToProtection(Dictionary<string, int> counts, HashSet<string> protectedPaths)
    {
        foreach (var (previousPath, newPath) in _renameJournal.GetActiveMappings())
            MoveProtectionEntry(counts, protectedPaths, previousPath, newPath);
    }

    private async Task FindDuplicatesAsync()
    {
        if (Tracks.Count < 2) { Info("Adicione uma biblioteca com pelo menos duas faixas."); return; }
        if (!BeginOperation("Preparando a análise de duplicatas…")) return;
        var cancellationToken = _operationCancellation!.Token;
        try
        {
            DuplicateFilterBox.SelectedIndex = 0;
            _duplicateGroups = [];
            RefreshDuplicateFilter();
            OnPropertyChanged(nameof(DuplicatesSummary));
            OnPropertyChanged(nameof(RecoverableSpaceText));
            var progress = new Progress<DuplicateProgress>(value =>
            {
                ProgressValue = value.Total <= 0 ? 0 : value.Completed * 100d / value.Total;
                var currentFile = string.IsNullOrWhiteSpace(value.CurrentFile) ? "" : $" · {value.CurrentFile}";
                var failures = value.Failed == 0 ? "" : $" · {value.Failed:N0} falha(s)";
                StatusMessage = $"{value.Message} {value.Completed:N0} de {value.Total:N0}{currentFile}{failures}";
                DuplicateAnalysisDetails = StatusMessage;
            });
            foreach (var track in Tracks)
            {
                track.DuplicateGroupId = 0; track.DuplicateKind = ""; track.DuplicateConfidence = 0;
                track.DuplicateConfidenceLabel = ""; track.DuplicateReason = ""; track.DuplicateSafetyLabel = ""; track.DuplicateDecisionGuidance = ""; track.IsRecommendedKeeper = false;
            }
            var protectedTracks = Tracks.Where(t => IsIgnoredPath(t.FilePath) || IsAnyDjPlaylistProtected(t.FilePath)).ToHashSet();
            foreach (var track in Tracks) track.IsCleanupProtected = protectedTracks.Contains(track);
            foreach (var track in protectedTracks)
            {
                track.Status = IsAnyDjPlaylistProtected(track.FilePath) ? "Playlist DJ · protegida" : "Pasta ignorada · protegida";
            }
            _protectedTrackCount = protectedTracks.Count;
            var analysisPool = Tracks.Where(track => !IsIgnoredPath(track.FilePath)).ToList();
            var unreadable = analysisPool.Where(track =>
                track.FileSize <= 0 ||
                track.Status.StartsWith("Erro de leitura", StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(track.FilePath)).ToList();
            var analyzable = analysisPool.Except(unreadable).ToList();
            if (analyzable.Count < 2)
            {
                DuplicateAnalysisDetails = protectedTracks.Count > 0
                    ? "Todas ou quase todas as músicas estão em pastas protegidas. Remova a proteção da pasta que deseja analisar."
                    : "São necessárias pelo menos duas músicas compatíveis para comparar.";
                Info(DuplicateAnalysisDetails);
                return;
            }

            _duplicateService.EnableAudioAuthenticityAnalysis = DuplicateAuthenticityCheckBox.IsChecked == true;
            var result = await _duplicateService.AnalyzeAsync(analyzable, progress, cancellationToken, partial =>
            {
                Dispatcher.Invoke(() => PublishExactDuplicateGroups(partial));
            });
            _duplicateGroups = result.Groups;
            OnPropertyChanged(nameof(DuplicatesSummary)); OnPropertyChanged(nameof(RecoverableSpaceText));
            OnPropertyChanged(nameof(CurrentDuplicateGroupTracks)); OnPropertyChanged(nameof(CurrentDuplicateGroupSummary));
            TracksView.Refresh();
            RefreshDuplicateFilter();
            StatusMessage = _duplicateGroups.Count == 0
                ? "Nenhuma duplicata confiável foi encontrada."
                : $"{_duplicateGroups.Count:N0} grupo(s) encontrados. {_duplicateGroups.Sum(g => g.Tracks.Count - 1):N0} cópia(s) podem ir para quarentena.";
            var fingerprintSummary = result.FingerprintToolAvailable
                ? $"{result.FingerprintsGenerated:N0} nova(s), {result.FingerprintsFromCache:N0} em cache e {result.FingerprintFailures:N0} falha(s)"
                : "fpcalc não encontrado; somente cópias idênticas e metadados puderam ser comparados";
            var unreadableSummary = unreadable.Count == 0 ? "" : $" · {unreadable.Count:N0} arquivo(s) inválido(s) ou ilegível(is) ignorado(s)";
            var webMode = DuplicateWebHelpEnabled
                ? "Ajuda da web: ativada (somente como apoio após a análise local)."
                : "Ajuda da web: desativada; análise somente offline.";
            DuplicateAnalysisDetails = $"{result.TrackCount:N0} músicas válidas{unreadableSummary} · {result.AcousticCandidateCount:N0} pares candidatos após o índice inteligente · fingerprints: {fingerprintSummary}. {webMode} {StatusMessage}";
            if (!string.IsNullOrWhiteSpace(result.CacheWarning)) DuplicateAnalysisDetails += $" Aviso: {result.CacheWarning}";
        }
        catch (OperationCanceledException) { StatusMessage = "Análise de duplicatas cancelada."; DuplicateAnalysisDetails = StatusMessage; }
        catch (Exception ex) { DuplicateAnalysisDetails = $"A análise falhou: {Friendly(ex)}"; ShowError("Não foi possível concluir a análise de duplicatas.", ex); }
        finally { EndOperation(); }
    }

    private void DuplicateWebHelpCheckBox_Click(object sender, RoutedEventArgs e)
    {
        DuplicateWebHelpEnabled = DuplicateWebHelpCheckBox.IsChecked == true;
        StatusMessage = DuplicateWebHelpEnabled
            ? "Ajuda da web ativada para esta sessão; a análise local continua sendo executada primeiro."
            : "Ajuda da web desativada; duplicatas serão analisadas somente offline.";
        DuplicateAnalysisDetails = StatusMessage;
    }

    public bool DuplicateWebHelpEnabled { get; set; }

    private void DuplicateWebHelpCheckBoxOverview_Click(object sender, RoutedEventArgs e)
    {
        DuplicateWebHelpEnabled = DuplicateWebHelpCheckBoxOverview.IsChecked == true;
        if (DuplicateWebHelpCheckBox is not null) DuplicateWebHelpCheckBox.IsChecked = DuplicateWebHelpEnabled;
        DuplicateAnalysisDetails = DuplicateWebHelpEnabled
            ? "Ajuda da web ativada para esta sessão; a análise local continua primeiro."
            : "Ajuda da web desativada; análise somente offline.";
        StatusMessage = DuplicateAnalysisDetails;
    }

    private void PublishExactDuplicateGroups(DuplicateAnalysisResult partial)
    {
        _duplicateGroups = partial.Groups;
        OnPropertyChanged(nameof(DuplicatesSummary));
        OnPropertyChanged(nameof(RecoverableSpaceText));
        OnPropertyChanged(nameof(CurrentDuplicateGroupTracks));
        OnPropertyChanged(nameof(CurrentDuplicateGroupSummary));
        TracksView.Refresh();
        RefreshDuplicateFilter();
        if (_duplicateGroups.Count == 0)
        {
            DuplicateAnalysisDetails = "Nenhuma cópia byte a byte foi encontrada; verificando relações acústicas candidatas…";
            return;
        }
        var copies = _duplicateGroups.Sum(group => group.Tracks.Count - 1);
        DuplicateAnalysisDetails = $"{_duplicateGroups.Count:N0} grupo(s) de cópias exatas · {copies:N0} excedente(s) já encontrado(s). A busca por transcodificações continua em segundo plano; use Cancelar para parar após esta etapa segura.";
        StatusMessage = DuplicateAnalysisDetails;
    }

    private void DuplicateGroupGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.DataGrid { SelectedItem: TrackItem selected }) return;
        CurrentTrack = selected;
        if (TracksView.Contains(selected))
        {
            TracksGrid.SelectedItem = selected;
            if (TracksGrid.IsVisible) TracksGrid.ScrollIntoView(selected);
        }
    }

    private void MarkSafeDuplicatesInGroup_Click(object sender, RoutedEventArgs e)
    {
        var group = CurrentTrack is null ? null : _duplicateGroups.FirstOrDefault(value => value.Id == CurrentTrack.DuplicateGroupId);
        if (group is null) { Info("Selecione uma faixa pertencente a um grupo de duplicatas."); return; }
        if (!group.CanAutoSelect) { Info($"Este grupo não aceita seleção automática.\n\n{group.DecisionGuidance}"); return; }
        foreach (var track in group.Tracks)
            track.IsMarkedForDeletion = !track.IsRecommendedKeeper && !track.IsCleanupProtected;
        OnPropertyChanged(nameof(CurrentDuplicateGroupSummary));
        TracksView.Refresh();
        StatusMessage = $"Grupo {group.Id}: excedentes seguros marcados. Nada foi removido.";
    }

    private void ClearDuplicateGroupDecision_Click(object sender, RoutedEventArgs e)
    {
        var group = CurrentTrack is null ? null : _duplicateGroups.FirstOrDefault(value => value.Id == CurrentTrack.DuplicateGroupId);
        if (group is null) { Info("Selecione uma faixa pertencente a um grupo de duplicatas."); return; }
        foreach (var track in group.Tracks) track.IsMarkedForDeletion = false;
        OnPropertyChanged(nameof(CurrentDuplicateGroupSummary));
        TracksView.Refresh();
        RefreshDuplicateFilter();
        StatusMessage = $"Grupo {group.Id}: nenhuma cópia está marcada para remoção.";
    }

    private void MarkBestDuplicateGroup_Click(object sender, RoutedEventArgs e)
    {
        var group = DuplicateGroupFromButton(sender);
        if (group is null) return;
        CurrentTrack = group.Keeper;
        foreach (var track in group.Tracks)
            track.IsMarkedForDeletion = !track.IsRecommendedKeeper && !track.IsCleanupProtected && group.CanAutoSelect;
        OnPropertyChanged(nameof(CurrentDuplicateGroupSummary));
        TracksView.Refresh();
        StatusMessage = $"Grupo {group.Id}: melhor cópia mantida e excedentes seguros marcados.";
    }

    private void ChooseBestAllDuplicates_Click(object sender, RoutedEventArgs e)
    {
        var groups = DuplicateWorkspace.IsVisible
            ? _duplicateGroups.Where(group => _visibleDuplicateGroupIds.Contains(group.Id)).ToList()
            : _duplicateGroups;
        if (groups.Count == 0)
        {
            Info("Nenhum grupo neste filtro. Altere a visualização ou analise uma pasta.");
            return;
        }

        var safeGroups = groups.Count(group => group.CanAutoSelect);
        var reviewGroups = groups.Count - safeGroups;
        var protectedCopies = groups.Sum(group => group.Tracks.Count(track => track.IsCleanupProtected));
        var candidates = groups.Where(group => group.CanAutoSelect)
            .Sum(group => group.Tracks.Count(track => !track.IsCleanupProtected && !track.IsRecommendedKeeper));
        var question =
            $"Preparar as melhores cópias nos {groups.Count:N0} grupos à vista?\n\n" +
            $"• {safeGroups:N0} grupo(s) com evidência Alta/Exata\n" +
            $"• {reviewGroups:N0} grupo(s) em revisão, mantidos intactos\n" +
            $"• até {Math.Max(0, candidates):N0} cópia(s) excedente(s) para revisar\n" +
            $"• {protectedCopies:N0} cópia(s) protegida(s) permanecerão intactas\n\n" +
            "Nenhum arquivo será movido agora. Na etapa seguinte, você verá a lista marcada e confirmará a quarentena recuperável.";
        if (WpfMessageBox.Show(question, "Selecionar melhores cópias em massa", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

        // Mesmo quando o DJ agiliza a seleção em massa, grupos ambíguos não entram
        // na quarentena. Isso evita tratar bootlegs, edits e transcodificações como sobra.
        var decision = DuplicateDecisionService.ApplyRecommendedToAll(groups);
        CurrentTrack = decision.FirstKeeper;
        TracksView.Refresh();
        RefreshDuplicateFilter();
        OnPropertyChanged(nameof(RecoverableSpaceText));
        OnPropertyChanged(nameof(CurrentDuplicateGroupTracks));
        OnPropertyChanged(nameof(CurrentDuplicateGroupSummary));
        DuplicateAnalysisDetails = $"{decision.MarkedCopies:N0} excedente(s) nos grupos à vista marcado(s) para conferência. {decision.ReviewGroups:N0} grupo(s) requer(em) revisão.";
        StatusMessage = DuplicateAnalysisDetails;
    }

    private async void MergeDuplicateGroupTags_Click(object sender, RoutedEventArgs e)
    {
        var group = DuplicateGroupFromButton(sender);
        if (group is null) return;
        if (!group.CanAutoSelect)
        {
            Info("Este grupo contém identidade DJ ou evidência ambígua. A mesclagem automática foi bloqueada; revise os campos individualmente.");
            return;
        }
        var keeper = group.Keeper;
        if (WpfMessageBox.Show(
            $"Completar somente o que está faltando em “{keeper.FileName}” usando as outras {group.Tracks.Count - 1} cópia(s)?\n\nTags, Hot Cues, Memory Cues e grade já existentes não serão substituídos.",
            "Completar melhor cópia", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try
        {
            await _tagHistory.RecordAsync(keeper, CancellationToken.None);
            foreach (var source in group.Tracks.Where(track => !ReferenceEquals(track, keeper)))
                DuplicateMetadataMergeService.FillMissing(keeper, source);
            await _tagService.WriteSafelyAsync(keeper, false, CancellationToken.None);
            await _baseTagForge.SaveConfirmedAsync(keeper);
            keeper.Original = keeper.Snapshot();
            keeper.Status = $"Tags e dados DJ completados · grupo {group.Id}";
            CurrentTrack = keeper;
            TracksView.Refresh();
            StatusMessage = $"Grupo {group.Id}: tags e dados DJ ausentes foram completados com histórico reversível.";
        }
        catch (Exception ex) { ShowError("Não foi possível mesclar as tags deste grupo.", ex); }
    }

    private DuplicateGroup? DuplicateGroupFromButton(object sender)
    {
        if (sender is not System.Windows.Controls.Button button || button.Tag is null || !int.TryParse(button.Tag.ToString(), out var id)) return null;
        return _duplicateGroups.FirstOrDefault(group => group.Id == id);
    }

    private void KeepDuplicateRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button { DataContext: TrackItem track }) return;
        CurrentTrack = track;
        KeepThisCopy_Click(sender, e);
    }

    private void OpenDuplicateLocation_Click(object sender, RoutedEventArgs e)
    {
        var track = (sender as System.Windows.Controls.Button)?.DataContext as TrackItem ?? CurrentTrack;
        if (track is null) return;
        if (!File.Exists(track.FilePath)) { Info("Este arquivo não existe mais no local informado."); return; }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{track.FilePath}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { ShowError("Não foi possível abrir a pasta do arquivo.", ex); }
    }

    private void DuplicateDeleteMark_Click(object sender, RoutedEventArgs e)
    {
        OnPropertyChanged(nameof(CurrentDuplicateGroupSummary));
        OnPropertyChanged(nameof(RecoverableSpaceText));
        if (DuplicateFilterBox.SelectedIndex == 6) RefreshDuplicateFilter();
    }

    private void KeepThisCopy_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null || CurrentTrack.DuplicateGroupId == 0) { Info("Selecione uma faixa pertencente a um grupo de duplicatas."); return; }
        var group = _duplicateGroups.FirstOrDefault(g => g.Id == CurrentTrack.DuplicateGroupId);
        if (group is null) return;
        foreach (var track in group.Tracks)
        {
            track.IsRecommendedKeeper = ReferenceEquals(track, CurrentTrack);
            track.IsMarkedForDeletion = !track.IsRecommendedKeeper && !track.IsCleanupProtected && group.CanAutoSelect;
            track.Status = track.IsRecommendedKeeper ? $"Duplicata · manter · grupo {group.Id}" : $"Cópia excedente · grupo {group.Id}";
        }
        StatusMessage = $"“{CurrentTrack.FileName}” será mantida no grupo {group.Id}.";
        TracksView.Refresh();
        RefreshDuplicateFilter();
        OnPropertyChanged(nameof(RecoverableSpaceText));
        OnPropertyChanged(nameof(CurrentDuplicateGroupSummary));
    }

    private void ExportRekordboxRelinkedXml_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_rekordboxXmlPath) || !File.Exists(_rekordboxXmlPath))
        {
            Info("Primeiro use ‘Proteger coleção Rekordbox XML’ para selecionar o XML que será atualizado.");
            return;
        }
        var eligible = _duplicateGroups.Where(group => group.CanAutoSelect)
            .Sum(group => group.Tracks.Count(track => track.IsMarkedForDeletion && !track.IsCleanupProtected));
        var dialog = new WpfSaveFileDialog
        {
            Title = "Salvar XML Rekordbox com nomes, tags e caminhos corrigidos",
            Filter = "Rekordbox XML|*.xml",
            FileName = $"{Path.GetFileNameWithoutExtension(_rekordboxXmlPath)} - corrigido pelo TagForge.xml",
            InitialDirectory = Path.GetDirectoryName(_rekordboxXmlPath)
        };
        if (dialog.ShowDialog() != true) return;
        if (string.Equals(Path.GetFullPath(dialog.FileName), Path.GetFullPath(_rekordboxXmlPath), StringComparison.OrdinalIgnoreCase))
        {
            Info("Escolha outro nome: o XML original sempre é preservado.");
            return;
        }

        var answer = WpfMessageBox.Show(
            $"Será criado um NOVO XML. Somente {eligible:N0} cópia(s) que você marcou explicitamente para remoção poderão ser religadas à melhor cópia. Também haverá tentativa segura de recuperar músicas ausentes nesta biblioteca.\n\n" +
            "Detectar uma duplicata, sozinho, não autoriza alterar caminhos. Casos ambíguos ficam intactos. O XML original, IDs, playlists, beatgrids e cues serão preservados; caminhos e metadados confirmados serão atualizados na cópia.",
            "Confirmar XML Rekordbox corrigido", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK) return;

        try
        {
            var renameMappings = _renameJournal.GetActiveMappings();
            var result = _rekordboxDuplicateRelink.ExportRelinkedXml(_rekordboxXmlPath, dialog.FileName, _duplicateGroups,
                Tracks.ToList(), renameMappings, Directory.Exists(CurrentFolder) ? CurrentFolder : null);
            StatusMessage = $"XML protegido criado: {result.MetadataUpdated:N0} tag(s) atualizada(s), {result.RenamedPathsUpdated:N0} renomeação(ões) ligada(s) e {result.MissingRecovered:N0} música(s) ausente(s) recuperada(s); playlists, cues e grades foram preservados.";
        }
        catch (Exception ex) { ShowError("Não foi possível criar o XML Rekordbox corrigido.", ex); }
    }

    private void ExportVirtualDjCorrections_Click(object sender, RoutedEventArgs e)
    {
        if (Tracks.Count == 0) { Info("Adicione ou importe a biblioteca corrigida antes de preparar o VirtualDJ."); return; }
        var open = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Escolha uma CÓPIA do database.xml do VirtualDJ",
            Filter = "VirtualDJ database.xml|database.xml|Arquivos XML|*.xml"
        };
        if (open.ShowDialog() != true) return;
        var save = new WpfSaveFileDialog
        {
            Title = "Salvar cópia corrigida para o VirtualDJ",
            Filter = "VirtualDJ XML|*.xml",
            FileName = "database - corrigido pelo TagForge.xml",
            InitialDirectory = Path.GetDirectoryName(open.FileName)
        };
        if (save.ShowDialog() != true) return;
        if (string.Equals(Path.GetFullPath(open.FileName), Path.GetFullPath(save.FileName), StringComparison.OrdinalIgnoreCase))
        {
            Info("Escolha outro nome. O database.xml original do VirtualDJ nunca será sobrescrito.");
            return;
        }
        if (WpfMessageBox.Show(
                "Feche o VirtualDJ antes de usar a cópia gerada. O TagForge atualizará somente caminhos e tags conhecidas; POIs, análise, histórico e play count serão preservados e conferidos. O original não será alterado.",
                "Preparar cópia VirtualDJ", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        try
        {
            var mappings = _renameJournal.GetActiveMappings();
            var database = _virtualDjExport.ExportDatabase(open.FileName, save.FileName, Tracks.ToList(), mappings);
            var listSummary = "";
            if (WpfMessageBox.Show("Deseja preparar também as listas do VirtualDJ 2024+ (pasta My Lists)?",
                    "Listas VirtualDJ", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                using var source = new Forms.FolderBrowserDialog { Description = "Escolha a pasta My Lists original", UseDescriptionForTitle = true };
                if (source.ShowDialog() == Forms.DialogResult.OK)
                {
                    using var destination = new Forms.FolderBrowserDialog { Description = "Escolha uma pasta de destino para as listas corrigidas", UseDescriptionForTitle = true, ShowNewFolderButton = true };
                    if (destination.ShowDialog() == Forms.DialogResult.OK)
                    {
                        if (string.Equals(Path.GetFullPath(source.SelectedPath), Path.GetFullPath(destination.SelectedPath), StringComparison.OrdinalIgnoreCase))
                            Info("As listas originais foram preservadas. Escolha outra pasta de destino na próxima exportação.");
                        else
                        {
                            var lists = _virtualDjExport.ExportLists(source.SelectedPath, destination.SelectedPath, Tracks.ToList(), mappings);
                            listSummary = $" · {lists.ListsExported:N0} lista(s) preparada(s)";
                        }
                    }
                }
            }
            StatusMessage = $"VirtualDJ preparado: {database.TagsUpdated:N0} música(s) com tags atualizadas e {database.PathsUpdated:N0} caminho(s) corrigido(s){listSummary}. Original preservado.";
            Info(StatusMessage + "\n\nAntes de substituir qualquer arquivo do VirtualDJ, mantenha o backup e deixe o programa fechado.");
        }
        catch (Exception ex) { ShowError("Não foi possível preparar a cópia do VirtualDJ.", ex); }
    }

    private async void RemoveSelectedDuplicates_Click(object sender, RoutedEventArgs e)
    {
        if (IsBusy)
        {
            Info("A análise detalhada ainda está em andamento. As cópias exatas já estão visíveis; clique em Cancelar para parar a busca acústica e revisar/remover com segurança.");
            return;
        }
        var selected = Tracks.Where(t => t.IsDuplicate && t.IsMarkedForDeletion && !t.IsRecommendedKeeper &&
            (!DuplicateWorkspace.IsVisible || _visibleDuplicateGroupIds.Contains(t.DuplicateGroupId))).ToList();
        var protectedSelected = selected.Count(t => t.IsCleanupProtected || IsIgnoredPath(t.FilePath) ||
                                                     IsRekordboxProtected(t.FilePath) || IsVirtualDjProtected(t.FilePath));
        var targets = selected.Where(t => !t.IsCleanupProtected && !IsIgnoredPath(t.FilePath) &&
                                          !IsRekordboxProtected(t.FilePath) && !IsVirtualDjProtected(t.FilePath)).ToList();
        if (targets.Count == 0)
        {
            Info(protectedSelected > 0
                ? "As cópias marcadas estão protegidas pelo Rekordbox ou por uma pasta ignorada e não podem ser removidas."
                : "Marque pelo menos uma cópia excedente em um grupo à vista.");
            return;
        }
        var reviewCount = targets.Count(t => _duplicateGroups.FirstOrDefault(g => g.Id == t.DuplicateGroupId)?.CanAutoSelect != true);
        var preview = string.Join("\n", targets.Take(6).Select(track => $"• Grupo {track.DuplicateGroupId}: {track.FileName}"));
        var question = $"Mover {targets.Count:N0} cópia(s) para a quarentena recuperável?\n\n{preview}"
            + (targets.Count > 6 ? $"\n• e mais {targets.Count - 6:N0} arquivo(s)" : "")
            + (protectedSelected > 0 ? $"\n\n{protectedSelected:N0} protegida(s) serão ignoradas." : "")
            + (reviewCount > 0 ? $"\n\nAtenção: {reviewCount:N0} item(ns) está(ão) marcado(s) como Revisar." : "")
            + "\n\nOs arquivos não serão apagados: irão para uma pasta de quarentena acompanhados de um manifesto restaurável.";
        if (WpfMessageBox.Show(question, "Confirmar quarentena", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;

        DuplicateQuarantineResult quarantine;
        try { quarantine = await _duplicateQuarantine.QuarantineAsync(CurrentFolder, _duplicateGroups, targets); }
        catch (Exception ex) { ShowError("Não foi possível concluir a quarentena de duplicatas.", ex); return; }
        var successfulPaths = quarantine.QuarantinedOriginalPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = targets.Where(track => successfulPaths.Contains(Path.GetFullPath(track.FilePath))).ToList();
        foreach (var track in removed) Tracks.Remove(track);
        foreach (var group in _duplicateGroups.ToList())
        {
            group.Tracks.RemoveAll(t => removed.Contains(t));
            if (group.Tracks.Count < 2)
            {
                foreach (var track in group.Tracks) ClearDuplicateState(track);
                _duplicateGroups.Remove(group);
            }
        }
        CurrentTrack = Tracks.FirstOrDefault(); TracksGrid.SelectedItem = CurrentTrack;
        OnPropertyChanged(nameof(LibrarySummary)); OnPropertyChanged(nameof(DuplicatesSummary)); OnPropertyChanged(nameof(RecoverableSpaceText));
        TracksView.Refresh();
        RefreshDuplicateFilter();
        StatusMessage = $"{removed.Count:N0} música(s) movida(s) para quarentena · {quarantine.Blocked:N0} bloqueada(s) · {quarantine.Failed:N0} falha(s). Manifesto: {quarantine.ManifestPath}";
    }

    private async void RestoreLastDuplicateQuarantine_Click(object sender, RoutedEventArgs e)
    {
        if (!Directory.Exists(CurrentFolder)) { Info("Selecione primeiro a pasta da biblioteca."); return; }
        var manifest = _duplicateQuarantine.FindLatestManifest(CurrentFolder);
        if (manifest is null) { Info("Nenhuma quarentena do TagForge foi encontrada para esta biblioteca."); return; }
        if (WpfMessageBox.Show(
            "Restaurar a quarentena mais recente?\n\nArquivos existentes nunca serão sobrescritos. Conflitos permanecerão guardados na quarentena.",
            "Restaurar quarentena", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try
        {
            var result = await _duplicateQuarantine.RestoreAsync(manifest);
            StatusMessage = $"Quarentena restaurada: {result.Restored:N0} arquivo(s) · {result.Conflicts:N0} conflito(s) preservado(s) · {result.Missing:N0} ausente(s). Analise novamente a pasta para atualizar a tela.";
        }
        catch (Exception ex) { ShowError("Não foi possível restaurar a quarentena.", ex); }
    }

    private async void ExportDuplicateAudit_Click(object sender, RoutedEventArgs e)
    {
        if (_duplicateGroups.Count == 0)
        {
            Info("Analise a biblioteca antes de exportar a auditoria de duplicatas.");
            return;
        }

        var dialog = new WpfSaveFileDialog
        {
            Title = "Exportar auditoria de duplicatas",
            Filter = "Relatório CSV|*.csv",
            FileName = $"tagforge-auditoria-duplicatas-{DateTime.Now:yyyy-MM-dd_HH-mm}.csv",
            InitialDirectory = Directory.Exists(CurrentFolder) ? CurrentFolder : null
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var result = await _duplicateAuditReport.ExportCsvAsync(dialog.FileName, _duplicateGroups);
            StatusMessage = $"Auditoria exportada: {result.Groups:N0} grupo(s), {result.Tracks:N0} arquivo(s), {result.ReviewGroups:N0} grupo(s) protegido(s) para revisão.";
        }
        catch (Exception ex) { ShowError("Não foi possível exportar a auditoria de duplicatas.", ex); }
    }

    private void PrepareDj_Click(object sender, RoutedEventArgs e)
    {
        InspectorTabs.SelectedItem = PrepareTab;
        StatusMessage = Tracks.Count == 0
            ? "Comece adicionando sua pasta de músicas."
            : "Selecione as faixas e siga as três etapas do preparo para DJ.";
    }

    private void ReviewCues_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null) { Info("Selecione uma faixa para revisar os cues."); return; }
        InspectorTabs.SelectedItem = CuesTab;
    }

    private void EditTags_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null) { Info("Selecione uma faixa para editar as tags."); return; }
        AdvancedTagEditorOverlay.Visibility = Visibility.Visible;
        StatusMessage = "Editor avançado aberto. As alterações ficam em prévia até você confirmar Gravar no fluxo principal.";
    }

    private void TracksGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement source || source.DataContext is not TrackItem track) return;
        CurrentTrack = track;
        TracksGrid.SelectedItem = track;
        AdvancedTagEditorOverlay.Visibility = Visibility.Visible;
        StatusMessage = "Editor avançado aberto por duplo clique. As alterações ficam em prévia até você confirmar Gravar.";
    }

    private void CloseAdvancedTagEditor_Click(object sender, RoutedEventArgs e)
    {
        AdvancedTagEditorOverlay.Visibility = Visibility.Collapsed;
        TracksView.Refresh();
        RefreshReviewQueue();
        StatusMessage = "Edição mantida na prévia. Revise e use Gravar quando estiver pronto.";
    }

    private void PreviousEditorTrack_Click(object sender, RoutedEventArgs e) => MoveEditorTrack(-1);

    private void NextEditorTrack_Click(object sender, RoutedEventArgs e) => MoveEditorTrack(1);

    private void MoveEditorTrack(int direction)
    {
        if (CurrentTrack is null || Tracks.Count == 0) return;
        var index = Tracks.IndexOf(CurrentTrack);
        if (index < 0) return;
        var next = Math.Clamp(index + direction, 0, Tracks.Count - 1);
        if (next == index) { Info(direction < 0 ? "Esta já é a primeira faixa." : "Esta já é a última faixa."); return; }
        CurrentTrack = Tracks[next];
        TracksGrid.SelectedItem = CurrentTrack;
        TracksGrid.ScrollIntoView(CurrentTrack);
        StatusMessage = "Navegação do ID Tag Editor: alteração continua apenas na prévia até Gravar.";
    }

    private async void ExportDj_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedTracks();
        if (targets.Count == 0) { Info("Selecione as faixas que deseja exportar."); return; }
        var dialog = new WpfSaveFileDialog
        {
            Title = "Exportar faixas preparadas",
            Filter = "Rekordbox XML|*.xml|CueForge DJ universal|*.cueforge-dj.json",
            FileName = "CueForge - Faixas preparadas.xml",
            AddExtension = true
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            if (dialog.FilterIndex == 1)
                _djExport.ExportRekordboxXml(dialog.FileName, targets);
            else
                await _djExport.ExportUniversalJsonAsync(dialog.FileName, targets);
            StatusMessage = $"{targets.Count:N0} faixa(s) exportada(s) com BPM, tom, energia e cues.";
        }
        catch (Exception ex) { ShowError("Não foi possível exportar as faixas preparadas.", ex); }
    }

    private async void ImportRekordbox_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Importar coleção do Rekordbox", Filter = "Rekordbox XML|*.xml" };
        if (dialog.ShowDialog() != true) return;
        if (!BeginOperation("Lendo coleção do Rekordbox…")) return;
        var cancellationToken = _operationCancellation!.Token;
        try
        {
            var replaceExisting = WpfMessageBox.Show(
                "Para faixas já existentes, deseja substituir BPM, grade e cues pelos dados do Rekordbox?\n\nSim: substitui os dados DJ.\nNão: mantém seus dados e importa apenas faixas novas.",
                "Importar Rekordbox", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            var tracksByPath = Tracks
                .Where(track => !string.IsNullOrWhiteSpace(track.FilePath))
                .GroupBy(track => SafeFullPath(track.FilePath), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            var readProgress = new Progress<RekordboxReadProgress>(value =>
            {
                ProgressValue = value.Total is > 0 ? value.Read * 100d / value.Total.Value : 0;
                var total = value.Total is > 0 ? $" de {value.Total.Value:N0}" : "";
                var current = string.IsNullOrWhiteSpace(value.CurrentFile) ? "" : $" · {value.CurrentFile}";
                StatusMessage = $"Lendo XML do Rekordbox: {value.Read:N0}{total}{current}";
            });
            var added = 0;
            var merged = 0;
            var unavailable = 0;
            var unchanged = 0;
            var cacheFailures = 0;
            var unreadable = 0;
            var unreadableExamples = new List<string>(5);
            var importedCount = 0;
            var pendingAdds = new List<TrackItem>(100);
            await foreach (var source in _rekordboxImport.ReadAsync(dialog.FileName, readProgress, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                importedCount++;
                var sourcePath = SafeFullPath(source.FilePath);
                tracksByPath.TryGetValue(sourcePath, out var existing);
                if (existing is not null)
                {
                    if (replaceExisting)
                    {
                        ApplyRekordboxData(existing, source);
                        if (await TrySaveImportedDjDataAsync(existing, cancellationToken)) merged++;
                        else cacheFailures++;
                    }
                    else unchanged++;
                }
                else if (File.Exists(sourcePath))
                {
                    try
                    {
                        var track = await Task.Run(() => _tagService.Read(sourcePath, includeArtwork: false), cancellationToken);
                        ApplyRekordboxData(track, source);
                        if (!await TrySaveImportedDjDataAsync(track, cancellationToken)) cacheFailures++;
                        pendingAdds.Add(track);
                        tracksByPath[sourcePath] = track;
                        added++;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        unreadable++;
                        if (unreadableExamples.Count < 5)
                            unreadableExamples.Add($"{Path.GetFileName(sourcePath)} — {Friendly(ex)}");
                        System.Diagnostics.Debug.WriteLine($"Faixa Rekordbox ignorada: {sourcePath} — {ex.Message}");
                    }
                }
                else unavailable++;

                if (pendingAdds.Count >= 100)
                {
                    Tracks.AddRange(pendingAdds);
                    pendingAdds.Clear();
                    await Dispatcher.Yield(DispatcherPriority.Background);
                }
            }
            Tracks.AddRange(pendingAdds);
            ProgressValue = 100;
            OnPropertyChanged(nameof(LibrarySummary));
            TracksView.Refresh();
            if (CurrentTrack is null) CurrentTrack = Tracks.FirstOrDefault();
            StatusMessage = $"Rekordbox importado: {importedCount:N0} lida(s), {added:N0} nova(s), {merged:N0} mesclada(s), {unchanged:N0} mantida(s), {unavailable:N0} caminho(s) indisponível(is), {unreadable:N0} arquivo(s) ilegível(is), {cacheFailures:N0} falha(s) de cache.";
            if (unreadableExamples.Count > 0)
            {
                WpfMessageBox.Show(
                    $"A importação foi concluída, mas {unreadable:N0} arquivo(s) de áudio inválido(s) ou corrompido(s) foram ignorados.\n\n" +
                    string.Join("\n", unreadableExamples) +
                    (unreadable > unreadableExamples.Count ? $"\n… e mais {unreadable - unreadableExamples.Count:N0}." : ""),
                    "TagForge · Importação concluída com avisos",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        catch (OperationCanceledException) { StatusMessage = "Importação do Rekordbox cancelada."; }
        catch (Exception ex) { ShowError("Não foi possível importar o XML do Rekordbox.", ex); }
        finally { EndOperation(); }
    }

    private async Task<bool> TrySaveImportedDjDataAsync(TrackItem track, CancellationToken cancellationToken)
    {
        try
        {
            await _djCache.SaveAsync(track, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            track.Status = $"Dados Rekordbox aplicados; cache não salvo: {Friendly(ex)}";
            return false;
        }
    }

    private static string SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            System.Diagnostics.Debug.WriteLine($"Caminho Rekordbox inválido: {ex.Message}");
            return path;
        }
    }

    private static void ApplyRekordboxData(TrackItem track, RekordboxImportTrack source)
    {
        if (!string.IsNullOrWhiteSpace(source.Title)) track.Title = source.Title;
        if (!string.IsNullOrWhiteSpace(source.Artist)) track.Artist = source.Artist;
        if (!string.IsNullOrWhiteSpace(source.Album)) track.Album = source.Album;
        if (!string.IsNullOrWhiteSpace(source.Genre)) track.Genre = source.Genre;
        if (!string.IsNullOrWhiteSpace(source.Key)) track.Key = source.Key;
        if (source.Rating > 0) track.Rating = source.Rating;
        if (source.Bpm > 0) track.Bpm = source.Bpm;
        track.BeatGridOffset = Math.Max(0, source.BeatGridOffset);
        var grid = BeatGridEditorService.Build(track.Bpm, track.BeatGridOffset, track.Duration.TotalSeconds);
        track.BeatTimes = grid.Beats;
        track.DownbeatTimes = grid.Downbeats;
        track.CuePoints.Clear();
        foreach (var cue in source.Cues) track.CuePoints.Add(cue.Clone());
        track.AnalysisSource = "Importado do Rekordbox XML";
        track.Status = $"Rekordbox importado · {track.CuePoints.Count} cues";
    }

    private void CueGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => SelectedCue = CueGrid.SelectedItem as CuePoint;

    private void AddCue_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null) { Info("Selecione uma faixa antes de adicionar um cue."); return; }
        var position = string.Equals(_playingPath, CurrentTrack.FilePath, StringComparison.OrdinalIgnoreCase)
            ? _player.Position.TotalSeconds
            : (CurrentTrack.CuePoints.LastOrDefault()?.PositionSeconds ?? -1) + 1;
        var cue = new CuePoint
        {
            Name = $"Cue {CurrentTrack.CuePoints.Count + 1}",
            Type = "Manual",
            PositionSeconds = AlignToGrid(position, CurrentTrack.DownbeatTimes.Count > 0 ? CurrentTrack.DownbeatTimes : CurrentTrack.BeatTimes),
            ColorHex = "#A9F936",
            HotCueSlot = Enumerable.Range(0, 8).FirstOrDefault(slot => CurrentTrack.CuePoints.All(existing => existing.HotCueSlot != slot), -1)
        };
        CurrentTrack.CuePoints.Add(cue);
        CueGrid.SelectedItem = cue;
        SelectedCue = cue;
        RenderTimeline();
        StatusMessage = "Cue adicionado. Você pode alterar o nome e o tempo na tabela.";
    }

    private void HotCue_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null || sender is not System.Windows.Controls.Button { Tag: string text } || !int.TryParse(text, out var index))
        {
            Info("Selecione uma faixa antes de usar os Hot Cues.");
            return;
        }
        var assigned = CurrentTrack.CuePoints.FirstOrDefault(cue => cue.HotCueSlot == index);
        if (assigned is not null)
        {
            SelectedCue = assigned;
            CueGrid.SelectedItem = SelectedCue;
            _player.Open(new Uri(CurrentTrack.FilePath));
            _player.Position = TimeSpan.FromSeconds(SelectedCue.PositionSeconds);
            _player.Play();
            _playingPath = CurrentTrack.FilePath;
            _playerPaused = false;
            RenderTimeline();
            StatusMessage = $"Hot Cue {(char)('A' + index)}: {SelectedCue.Name}.";
            return;
        }
        if (index >= 8)
        {
            Info("Este pad não está disponível.");
            return;
        }
        var position = string.Equals(_playingPath, CurrentTrack.FilePath, StringComparison.OrdinalIgnoreCase)
            ? _player.Position.TotalSeconds
            : 0;
        var grid = CurrentTrack.DownbeatTimes.Count > 0 ? CurrentTrack.DownbeatTimes : CurrentTrack.BeatTimes;
        if (SnapCuesToGrid) position = AlignToGrid(position, grid);
        var cue = new CuePoint
        {
            Name = $"Hot Cue {(char)('A' + index)}",
            Type = "Hot Cue",
            PositionSeconds = position,
            ColorHex = "#A9F936",
            HotCueSlot = index
        };
        CurrentTrack.CuePoints.Add(cue);
        SelectedCue = cue;
        CueGrid.SelectedItem = cue;
        RenderTimeline();
        StatusMessage = $"Hot Cue {(char)('A' + index)} criado. Ajuste-o na timeline se necessário.";
    }

    private void AlignCue_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null || SelectedCue is null) { Info("Selecione um cue para alinhar."); return; }
        var grid = CurrentTrack.DownbeatTimes.Count > 0 ? CurrentTrack.DownbeatTimes : CurrentTrack.BeatTimes;
        if (grid.Count == 0) { Info("Analise a faixa primeiro para criar a grade de batidas."); return; }
        SelectedCue.PositionSeconds = AlignToGrid(SelectedCue.PositionSeconds, grid);
        RenderTimeline();
        StatusMessage = "Cue alinhado à batida mais próxima.";
    }

    private void PlaySelectedCue_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null || SelectedCue is null) { Info("Selecione um cue para ouvir."); return; }
        _player.Open(new Uri(CurrentTrack.FilePath));
        _player.Position = TimeSpan.FromSeconds(SelectedCue.PositionSeconds);
        _player.Play();
        _playingPath = CurrentTrack.FilePath;
        _playerPaused = false;
        StatusMessage = $"Reproduzindo a partir de {SelectedCue.Name}.";
    }

    private void RemoveCue_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null || SelectedCue is null) { Info("Selecione um cue para remover."); return; }
        CurrentTrack.CuePoints.Remove(SelectedCue);
        SelectedCue = CurrentTrack.CuePoints.FirstOrDefault();
        CueGrid.SelectedItem = SelectedCue;
        RenderTimeline();
        StatusMessage = "Cue removido da preparação.";
    }

    private async void SaveCues_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null) return;
        var ordered = CurrentTrack.CuePoints.OrderBy(cue => cue.PositionSeconds).ToList();
        CurrentTrack.CuePoints.Clear();
        foreach (var cue in ordered) CurrentTrack.CuePoints.Add(cue);
        try
        {
            await _djCache.SaveAsync(CurrentTrack);
            await _corrections.RecordAsync(CurrentTrack, "Cues salvos manualmente");
            RenderTimeline();
            StatusMessage = "Cues salvos no projeto. Agora você pode exportar para o software de DJ.";
        }
        catch (Exception ex) { ShowError("Não foi possível salvar os cues.", ex); }
    }

    private static double AlignToGrid(double position, IReadOnlyList<double> grid)
    {
        if (grid.Count == 0) return Math.Max(0, position);
        var nearest = grid[0];
        var distance = Math.Abs(position - nearest);
        foreach (var point in grid)
        {
            var nextDistance = Math.Abs(position - point);
            if (nextDistance >= distance) continue;
            nearest = point;
            distance = nextDistance;
        }
        return nearest;
    }

    private void TimelineCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => RenderTimeline();

    private void TimelineCanvas_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (CurrentTrack is null) return;
        var duration = CurrentTrack.Duration.TotalSeconds;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
        {
            _timelineViewStart += (e.Delta < 0 ? 1 : -1) * VisibleDuration() * .15;
        }
        else
        {
            var ratio = Math.Clamp(e.GetPosition(TimelineCanvas).X / Math.Max(1, TimelineCanvas.ActualWidth), 0, 1);
            var anchor = _timelineViewStart + ratio * VisibleDuration();
            _timelineZoom = Math.Clamp(_timelineZoom * (e.Delta > 0 ? 1.35 : 1 / 1.35), 1, 16);
            _timelineViewStart = anchor - ratio * duration / _timelineZoom;
            OnPropertyChanged(nameof(TimelineZoom));
            OnPropertyChanged(nameof(TimelineViewText));
        }
        ClampTimelineView();
        RenderTimeline();
        e.Handled = true;
    }

    private void TimelineCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (CurrentTrack is null || CurrentTrack.Duration.TotalSeconds <= 0) return;
        TimelineCanvas.Focus();
        var beat = FindBeatMarker(e.OriginalSource as DependencyObject);
        if (beat is not null)
        {
            if (e.ClickCount == 2)
            {
                CurrentTrack.BeatGridOffset = beat.PositionSeconds;
                RebuildBeatGrid(CurrentTrack);
                _ = SaveTimelineStateAsync("Beat selecionado definido como primeiro beat.");
                e.Handled = true;
                return;
            }
            _timelineDraggingBeat = beat;
            _lastSelectedBeat = beat;
            TimelineCanvas.CaptureMouse();
            e.Handled = true;
            return;
        }
        var cue = FindCueFromSource(e.OriginalSource as DependencyObject);
        if (cue is not null)
        {
            _timelineDraggingCue = cue;
            SelectedCue = cue;
            CueGrid.SelectedItem = cue;
            TimelineCanvas.CaptureMouse();
            e.Handled = true;
            return;
        }
        if (e.ClickCount != 2)
        {
            var previewPosition = PositionFromTimeline(e.GetPosition(TimelineCanvas).X);
            _player.Open(new Uri(CurrentTrack.FilePath));
            _player.Position = TimeSpan.FromSeconds(previewPosition);
            _player.Play();
            _playingPath = CurrentTrack.FilePath;
            _playerPaused = false;
            UpdatePlayhead();
            StatusMessage = $"Prévia iniciada em {TimeSpan.FromSeconds(previewPosition).ToString(@"m\:ss")}.";
            return;
        }

        var position = PositionFromTimeline(e.GetPosition(TimelineCanvas).X);
        var newCue = new CuePoint
        {
            Name = $"Cue {CurrentTrack.CuePoints.Count + 1}",
            Type = "Manual",
            PositionSeconds = AlignToGrid(position, CurrentTrack.DownbeatTimes.Count > 0 ? CurrentTrack.DownbeatTimes : CurrentTrack.BeatTimes),
            ColorHex = "#A9F936"
        };
        CurrentTrack.CuePoints.Add(newCue);
        SelectedCue = newCue;
        CueGrid.SelectedItem = newCue;
        RenderTimeline();
        StatusMessage = "Cue criado na timeline. Arraste para ajustar a posição.";
    }

    private void TimelineCanvas_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (CurrentTrack is null || e.LeftButton != MouseButtonState.Pressed) return;
        if (_timelineDraggingBeat is not null)
        {
            var beatPosition = PositionFromTimeline(e.GetPosition(TimelineCanvas).X);
            if (_timelineDraggingBeat.IsFirstBeat)
                CurrentTrack.BeatGridOffset = beatPosition;
            else
            {
                var relativeIndex = (int)Math.Round(((_timelineDraggingBeat.PositionSeconds - CurrentTrack.BeatGridOffset) * CurrentTrack.Bpm) / 60d);
                if (relativeIndex == 0) CurrentTrack.BeatGridOffset = beatPosition;
                else CurrentTrack.Bpm = BeatGridEditorService.BpmFromDraggedBeat(CurrentTrack.BeatGridOffset, relativeIndex, beatPosition, CurrentTrack.Bpm);
            }
            RebuildBeatGrid(CurrentTrack);
            return;
        }
        if (_timelineDraggingCue is null) return;
        var position = PositionFromTimeline(e.GetPosition(TimelineCanvas).X);
        if (SnapCuesToGrid != ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift))
        {
            var grid = CurrentTrack.DownbeatTimes.Count > 0 ? CurrentTrack.DownbeatTimes : CurrentTrack.BeatTimes;
            position = AlignToGrid(position, grid);
        }
        _timelineDraggingCue.PositionSeconds = position;
        RenderTimeline();
    }

    private async void TimelineCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (CurrentTrack is null) return;
        if (_timelineDraggingBeat is not null)
        {
            _timelineDraggingBeat = null;
            TimelineCanvas.ReleaseMouseCapture();
            await SaveTimelineStateAsync("Beatgrid ajustada diretamente na timeline.");
            return;
        }
        if (_timelineDraggingCue is null) return;
        _timelineDraggingCue = null;
        TimelineCanvas.ReleaseMouseCapture();
        try
        {
            await _djCache.SaveAsync(CurrentTrack);
            await _corrections.RecordAsync(CurrentTrack, "Cue reposicionado na timeline");
            StatusMessage = "Cue reposicionado na timeline e salvo.";
        }
        catch (Exception ex) { ShowError("Não foi possível salvar a alteração do cue.", ex); }
    }

    private double PositionFromTimeline(double x)
    {
        if (CurrentTrack is null || TimelineCanvas.ActualWidth <= 0) return 0;
        return Math.Clamp(_timelineViewStart + Math.Clamp(x / TimelineCanvas.ActualWidth, 0, 1) * VisibleDuration(), 0, CurrentTrack.Duration.TotalSeconds);
    }

    private double PositionToTimeline(double seconds) => (seconds - _timelineViewStart) / Math.Max(.001, VisibleDuration()) * TimelineCanvas.ActualWidth;
    private double VisibleDuration() => CurrentTrack is null ? 1 : Math.Max(.001, CurrentTrack.Duration.TotalSeconds / _timelineZoom);

    private void ClampTimelineView()
    {
        if (CurrentTrack is null) { _timelineViewStart = 0; return; }
        _timelineViewStart = Math.Clamp(_timelineViewStart, 0, Math.Max(0, CurrentTrack.Duration.TotalSeconds - VisibleDuration()));
    }

    private double EditingPosition() => CurrentTrack is not null && string.Equals(_playingPath, CurrentTrack.FilePath, StringComparison.OrdinalIgnoreCase)
        ? Math.Clamp(_player.Position.TotalSeconds, 0, CurrentTrack.Duration.TotalSeconds)
        : SelectedCue?.PositionSeconds ?? _timelineViewStart;

    private void PlayPauseTimeline_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null) { Info("Selecione uma faixa para reproduzir."); return; }
        if (string.Equals(_playingPath, CurrentTrack.FilePath, StringComparison.OrdinalIgnoreCase) && !_playerPaused)
        {
            _player.Pause();
            _playerPaused = true;
            StatusMessage = "Prévia pausada.";
            return;
        }
        if (string.Equals(_playingPath, CurrentTrack.FilePath, StringComparison.OrdinalIgnoreCase) && _playerPaused)
        {
            _player.Play();
            _playerPaused = false;
            StatusMessage = "Prévia retomada.";
            return;
        }
        _player.Open(new Uri(CurrentTrack.FilePath));
        _player.Position = TimeSpan.FromSeconds(SelectedCue?.PositionSeconds ?? _timelineViewStart);
        _player.Play();
        _playingPath = CurrentTrack.FilePath;
        _playerPaused = false;
        StatusMessage = "Reproduzindo na timeline.";
    }

    private async void LoopIn_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null) return;
        CurrentTrack.LoopStartSeconds = EditingPosition();
        if (CurrentTrack.LoopEndSeconds <= CurrentTrack.LoopStartSeconds) CurrentTrack.LoopEndSeconds = -1;
        await SaveTimelineStateAsync("Entrada do loop definida.");
    }

    private async void LoopOut_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null) return;
        var position = EditingPosition();
        if (CurrentTrack.LoopStartSeconds < 0 || position <= CurrentTrack.LoopStartSeconds)
        {
            Info("Defina primeiro a entrada do loop e avance a reprodução.");
            return;
        }
        CurrentTrack.LoopEndSeconds = position;
        await SaveTimelineStateAsync("Loop salvo e destacado na waveform.");
    }

    private async void ClearLoop_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null) return;
        CurrentTrack.LoopStartSeconds = -1;
        CurrentTrack.LoopEndSeconds = -1;
        await SaveTimelineStateAsync("Loop removido.");
    }

    private async void GridSetFirst_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null || CurrentTrack.Bpm <= 0) { Info("Analise o BPM antes de editar a beatgrid."); return; }
        CurrentTrack.BeatGridOffset = EditingPosition();
        RebuildBeatGrid(CurrentTrack);
        await SaveTimelineStateAsync("Primeiro beat reposicionado.");
    }

    private async void GridNudge_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null || sender is not System.Windows.Controls.Button { Tag: string value } || !double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var delta)) return;
        CurrentTrack.BeatGridOffset = Math.Max(0, CurrentTrack.BeatGridOffset + delta);
        RebuildBeatGrid(CurrentTrack);
        await SaveTimelineStateAsync($"Beatgrid deslocada {(delta < 0 ? "para trás" : "para frente")}.");
    }

    private async void BpmNudge_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null || sender is not System.Windows.Controls.Button { Tag: string value } || !double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var delta)) return;
        CurrentTrack.Bpm = Math.Max(1, CurrentTrack.Bpm + delta);
        RebuildBeatGrid(CurrentTrack);
        await SaveTimelineStateAsync($"BPM ajustado para {CurrentTrack.Bpm:0.00}.");
    }

    private void RebuildBeatGrid(TrackItem track)
    {
        var grid = BeatGridEditorService.Build(track.Bpm, track.BeatGridOffset, track.Duration.TotalSeconds);
        track.BeatTimes = grid.Beats;
        track.DownbeatTimes = grid.Downbeats;
        RenderTimeline();
    }

    private void FitTimeline_Click(object sender, RoutedEventArgs e) { TimelineZoom = 1; _timelineViewStart = 0; RenderTimeline(); }

    private async Task SaveTimelineStateAsync(string message)
    {
        if (CurrentTrack is null) return;
        RenderTimeline();
        try
        {
            await _djCache.SaveAsync(CurrentTrack);
            await _corrections.RecordAsync(CurrentTrack, message);
            StatusMessage = message;
        }
        catch (Exception ex) { ShowError("Não foi possível salvar a edição da timeline.", ex); }
    }

    private CuePoint? FindCueFromSource(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is FrameworkElement { Tag: CuePoint cue }) return cue;
            source = VisualTreeHelper.GetParent(source);
        }
        return null;
    }

    private static BeatGridDragTarget? FindBeatMarker(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is FrameworkElement { Tag: BeatGridDragTarget marker }) return marker;
            source = VisualTreeHelper.GetParent(source);
        }
        return null;
    }

    private async void TimelineCanvas_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (CurrentTrack is null || _lastSelectedBeat is null || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
        if (e.Key is not (Key.Left or Key.Right)) return;
        if (_lastSelectedBeat.IsFirstBeat)
            CurrentTrack.BeatGridOffset = Math.Max(0, CurrentTrack.BeatGridOffset + (e.Key == Key.Left ? -.001 : .001));
        else
            CurrentTrack.Bpm = Math.Max(30, CurrentTrack.Bpm + (e.Key == Key.Left ? -.01 : .01));
        RebuildBeatGrid(CurrentTrack);
        await SaveTimelineStateAsync("Ajuste fino de beatgrid aplicado.");
        e.Handled = true;
    }

    private async Task LoadWaveformAsync(TrackItem? track)
    {
        CancelAndDispose(ref _waveformCancellation);
        _timelineWaveform = WaveformData.Empty;
        if (track is null || !File.Exists(track.FilePath)) { RenderTimeline(); return; }

        var cancellation = _waveformCancellation = new CancellationTokenSource();
        try
        {
            var waveform = await _waveforms.ReadAsync(track.FilePath, 640, cancellation.Token);
            if (cancellation.IsCancellationRequested || !ReferenceEquals(track, CurrentTrack)) return;
            _timelineWaveform = waveform;
            RenderTimeline();
        }
        catch (OperationCanceledException) { }
        catch
        {
            if (ReferenceEquals(track, CurrentTrack)) RenderTimeline();
        }
    }

    private async Task LoadArtworkAsync(TrackItem? track)
    {
        CancelAndDispose(ref _artworkCancellation);
        if (track is null || track.Artwork is not null || !File.Exists(track.FilePath)) return;

        var cancellation = _artworkCancellation = new CancellationTokenSource();
        var cancellationToken = cancellation.Token;
        try
        {
            var artwork = await Task.Run(() => _tagService.ReadArtwork(track.FilePath), cancellationToken);
            if (!cancellationToken.IsCancellationRequested && ReferenceEquals(track, CurrentTrack)) track.Artwork = artwork;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Não foi possível carregar a capa: {ex.Message}");
        }
    }

    private void RenderTimeline()
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.InvokeAsync(RenderTimeline, DispatcherPriority.Render);
            return;
        }
        if (TimelineCanvas is null) return;
        TimelineCanvas.Children.Clear();
        var track = CurrentTrack;
        var width = TimelineCanvas.ActualWidth;
        var height = TimelineCanvas.ActualHeight;
        if (track is null || track.Duration.TotalSeconds <= 0 || width < 20 || height < 20)
        {
            AddTimelineText("Selecione uma faixa analisada para visualizar e editar os cues.", 12, height / 2 - 8, 11, System.Windows.Media.Brushes.Gray);
            return;
        }

        var duration = track.Duration.TotalSeconds;
        ClampTimelineView();
        var viewEnd = _timelineViewStart + VisibleDuration();

        if (_timelineWaveform.SegmentEnergy.Count > 0)
        {
            for (var segment = 0; segment < _timelineWaveform.SegmentEnergy.Count; segment++)
            {
                var startTime = duration * segment / _timelineWaveform.SegmentEnergy.Count;
                var endTime = duration * (segment + 1) / _timelineWaveform.SegmentEnergy.Count;
                if (endTime < _timelineViewStart || startTime > viewEnd) continue;
                var left = Math.Max(0, PositionToTimeline(startTime));
                var right = Math.Min(width, PositionToTimeline(endTime));
                var energy = _timelineWaveform.SegmentEnergy[segment];
                var lane = new Border { Width = Math.Max(1, right - left), Height = height - 24, Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb((byte)(12 + energy * 20), 169, 249, 54)) };
                Canvas.SetLeft(lane, left); Canvas.SetTop(lane, 0); TimelineCanvas.Children.Add(lane);
            }
        }

        if (_timelineWaveform.Points.Count > 0)
        {
            var middle = height * .56;
            var availableHeight = height * .64;
            for (var index = 0; index < _timelineWaveform.Points.Count; index++)
            {
                var time = index / (double)Math.Max(1, _timelineWaveform.Points.Count - 1) * duration;
                if (time < _timelineViewStart || time > viewEnd) continue;
                var point = _timelineWaveform.Points[index];
                var x = PositionToTimeline(time);
                var amplitude = point.Amplitude * availableHeight;
                var red = (byte)Math.Clamp(42 + point.Low * 213, 0, 255);
                var green = (byte)Math.Clamp(45 + point.Mid * 210, 0, 255);
                var blue = (byte)Math.Clamp(55 + point.High * 200, 0, 255);
                TimelineCanvas.Children.Add(new System.Windows.Shapes.Line
                {
                    X1 = x, X2 = x, Y1 = middle - amplitude / 2, Y2 = middle + amplitude / 2,
                    Stroke = new SolidColorBrush(System.Windows.Media.Color.FromRgb(red, green, blue)), Opacity = .82, StrokeThickness = _timelineZoom > 4 ? 1.5 : 1
                });
            }
        }
        TimelineCanvas.Children.Add(new System.Windows.Shapes.Line { X1 = 0, X2 = width, Y1 = height * .68, Y2 = height * .68, Stroke = System.Windows.Media.Brushes.Gray, Opacity = .45, StrokeThickness = 1 });
        AddTimelineText(TimeSpan.FromSeconds(_timelineViewStart).ToString(@"m\:ss"), 8, height - 18, 10, System.Windows.Media.Brushes.Gray);
        AddTimelineText(TimeSpan.FromSeconds(viewEnd).ToString(@"m\:ss"), Math.Max(8, width - 48), height - 18, 10, System.Windows.Media.Brushes.Gray);

        if (track.HasLoop && track.LoopEndSeconds >= _timelineViewStart && track.LoopStartSeconds <= viewEnd)
        {
            var left = Math.Max(0, PositionToTimeline(track.LoopStartSeconds));
            var right = Math.Min(width, PositionToTimeline(track.LoopEndSeconds));
            var loop = new Border { Width = Math.Max(2, right - left), Height = height - 24, BorderBrush = TryBrush("#F5B83D"), BorderThickness = new Thickness(2), Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(28, 245, 184, 61)), ToolTip = track.LoopSummary };
            Canvas.SetLeft(loop, left); Canvas.SetTop(loop, 0); TimelineCanvas.Children.Add(loop);
        }

        var anchorIndex = track.BeatTimes.Count == 0 ? -1 : track.BeatTimes
            .Select((time, index) => (time, index))
            .OrderBy(item => Math.Abs(item.time - track.BeatGridOffset)).First().index;
        for (var index = 0; index < track.BeatTimes.Count; index++)
        {
            var beat = track.BeatTimes[index];
            if (beat < _timelineViewStart || beat > viewEnd) continue;
            var isDownbeat = track.DownbeatTimes.Any(point => Math.Abs(point - beat) < .004);
            var marker = new BeatGridDragTarget(beat, index == anchorIndex);
            var x = PositionToTimeline(beat);
            TimelineCanvas.Children.Add(new System.Windows.Shapes.Line
            {
                Tag = marker, X1 = x, X2 = x, Y1 = 18, Y2 = height - 24,
                Stroke = isDownbeat ? TryBrush("#F5C451") : System.Windows.Media.Brushes.Gray,
                Opacity = isDownbeat ? .72 : .25, StrokeThickness = isDownbeat ? 2 : 1,
                ToolTip = marker.IsFirstBeat ? "Primeiro beat — arraste para ajustar offset" : "Arraste para recalcular BPM"
            });
            if (!marker.IsFirstBeat) continue;
            var flag = new Border
            {
                Tag = marker, Width = 10, Height = 16, Background = TryBrush("#FF5A5F"), CornerRadius = new CornerRadius(2),
                ToolTip = "Primeiro beat — arraste ou dê duplo clique em outro beat para redefinir"
            };
            Canvas.SetLeft(flag, x - 5); Canvas.SetTop(flag, 1); TimelineCanvas.Children.Add(flag);
        }

        foreach (var pair in track.CuePoints.OrderBy(cue => cue.PositionSeconds).Select((cue, index) => (cue, index)))
        {
            var cue = pair.cue;
            if (cue.PositionSeconds < _timelineViewStart || cue.PositionSeconds > viewEnd) continue;
            var x = Math.Clamp(PositionToTimeline(cue.PositionSeconds), 3, width - 3);
            var brush = TryBrush(cue.ColorHex);
            var marker = new Border
            {
                Tag = cue,
                Width = 5,
                Height = height - 26,
                Background = brush,
                Opacity = ReferenceEquals(cue, SelectedCue) ? 1 : .82,
                ToolTip = $"{cue.Name} · {cue.PositionText} · confiança {cue.ConfidenceText}\nArraste para mover"
            };
            Canvas.SetLeft(marker, x - 5);
            Canvas.SetTop(marker, 16);
            TimelineCanvas.Children.Add(marker);
            var pad = new Border
            {
                Tag = cue,
                Width = 18,
                Height = 16,
                CornerRadius = new CornerRadius(3),
                Background = brush,
                Child = new TextBlock
                {
                    Text = cue.HotCueSlot is >= 0 and < 16 ? ((char)('A' + cue.HotCueSlot)).ToString() : "+",
                    Foreground = System.Windows.Media.Brushes.Black,
                    FontSize = 10,
                    FontWeight = FontWeights.Black,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    VerticalAlignment = System.Windows.VerticalAlignment.Center
                },
                ToolTip = marker.ToolTip
            };
            Canvas.SetLeft(pad, Math.Clamp(x - 8, 0, width - 18));
            Canvas.SetTop(pad, 0);
            TimelineCanvas.Children.Add(pad);
        }

        _playheadLine = new System.Windows.Shapes.Line { Y1 = 0, Y2 = height - 24, Stroke = System.Windows.Media.Brushes.White, StrokeThickness = 1.5, Opacity = .95, IsHitTestVisible = false };
        TimelineCanvas.Children.Add(_playheadLine);
        UpdatePlayhead();
    }

    private void UpdatePlayhead()
    {
        if (_playheadLine is null || CurrentTrack is null || !string.Equals(_playingPath, CurrentTrack.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            if (_playheadLine is not null) _playheadLine.Visibility = Visibility.Collapsed;
            return;
        }
        var position = _player.Position.TotalSeconds;
        if (position < _timelineViewStart || position > _timelineViewStart + VisibleDuration()) { _playheadLine.Visibility = Visibility.Collapsed; return; }
        var x = PositionToTimeline(position);
        _playheadLine.X1 = x; _playheadLine.X2 = x; _playheadLine.Visibility = Visibility.Visible;
    }

    private void AddTimelineText(string text, double left, double top, double size, System.Windows.Media.Brush brush)
    {
        var label = new TextBlock { Text = text, FontSize = size, Foreground = brush };
        Canvas.SetLeft(label, left);
        Canvas.SetTop(label, top);
        TimelineCanvas.Children.Add(label);
    }

    private static System.Windows.Media.Brush TryBrush(string color)
    {
        try { return new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color)); }
        catch { return System.Windows.Media.Brushes.LimeGreen; }
    }

    private void ExportPlaylist_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedTracks();
        if (targets.Count == 0) { Info("Selecione as faixas que entrarão na playlist."); return; }
        var dialog = new WpfSaveFileDialog { Title = "Exportar playlist", Filter = "Playlist M3U8|*.m3u8", FileName = "CueForge Playlist.m3u8" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            using var writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(true));
            writer.WriteLine("#EXTM3U");
            foreach (var track in targets)
            {
                writer.WriteLine($"#EXTINF:{(int)track.Duration.TotalSeconds},{track.Artist} - {track.Title}");
                writer.WriteLine(track.FilePath);
            }
            StatusMessage = $"Playlist exportada com {targets.Count:N0} faixas.";
        }
        catch (Exception ex) { ShowError("Não foi possível exportar a playlist.", ex); }
    }

    private async void UndoWrite_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedTracks();
        if (targets.Count == 0) { Info("Selecione as faixas cujas tags deseja restaurar."); return; }
        if (WpfMessageBox.Show($"Restaurar as tags anteriores de {targets.Count:N0} faixa(s)?", "Restaurar tags",
            MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        if (!BeginOperation("Restaurando tags anteriores…")) return;
        var cancellationToken = _operationCancellation!.Token;
        var restored = 0;
        try
        {
            for (var index = 0; index < targets.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var track = targets[index];
                try
                {
                    var previousIdentity = track.Snapshot();
                    var restoredFromHistory = await _tagHistory.RestoreLatestAsync(track, _tagService, cancellationToken);
                    if (!restoredFromHistory && File.Exists(track.FilePath + ".cueforge.bak")) _tagService.RestoreSafetyCopy(track);
                    else if (!restoredFromHistory) { track.Status = "Sem histórico para restaurar"; continue; }
                    var reread = _tagService.Read(track.FilePath, includeArtwork: false);
                    track.Restore(reread.Snapshot());
                    track.HasEmbeddedArtwork = reread.HasEmbeddedArtwork;
                    track.Original = reread.Original;
                    await _baseTagForge.ForgetConfirmationAsync(track, previousIdentity, cancellationToken);
                    await _djCache.SaveAsync(track, cancellationToken);
                    track.Status = "Tags anteriores restauradas";
                    restored++;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception ex) { track.Status = $"Erro ao restaurar: {Friendly(ex)}"; }
                finally { ProgressValue = (index + 1d) / targets.Count * 100; }
            }
            StatusMessage = $"Tags anteriores restauradas em {restored:N0} faixa(s).";
        }
        catch (OperationCanceledException) { StatusMessage = $"Restauração cancelada após {restored:N0} faixa(s)."; }
        finally { EndOperation(); }
    }

    private async void UndoLastOperation_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var operations = await _operationJournal.ListAsync();
            var latest = operations.FirstOrDefault(value => value.Type is "WriteTags" or "RenameFiles" &&
                value.State is JournalOperationState.Completed or JournalOperationState.PartiallyCompleted);
            if (latest is null) { Info("Nenhum lote transacional de tags está disponível para desfazer."); return; }
            if (WpfMessageBox.Show(
                $"Desfazer o lote abaixo?\n\n{latest.Description}\n{latest.StartedUtc.ToLocalTime():dd/MM/yyyy HH:mm}\n\nArquivos alterados depois do lote serão preservados e marcados como conflito.",
                "Desfazer último lote", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            if (!BeginOperation("Verificando e desfazendo o último lote…")) return;
            var reloadFolder = false;
            string rollbackMessage;
            try
            {
                var result = await _operationJournal.RollbackTagsAsync(latest.Id, _tagService, _operationCancellation!.Token);
                rollbackMessage = result.Message;
                if (latest.Type == "RenameFiles" && Directory.Exists(CurrentFolder)) reloadFolder = true;
                else
                {
                    var affected = latest.Items.Select(item => item.FilePathAfter).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var track in Tracks.Where(track => affected.Contains(track.FilePath) && File.Exists(track.FilePath)))
                    {
                        var reread = _tagService.Read(track.FilePath, includeArtwork: false);
                        track.Restore(reread.Snapshot()); track.Original = reread.Snapshot();
                    }
                }
                TracksView.Refresh(); RefreshNamePreviews();
                StatusMessage = $"Rollback concluído: {result.Message}";
            }
            finally { EndOperation(); }
            if (reloadFolder)
            {
                await LoadFolderAsync(CurrentFolder);
                StatusMessage = $"Rollback concluído: {rollbackMessage}";
            }
        }
        catch (OperationCanceledException) { StatusMessage = "Rollback cancelado; o journal preservou o estado alcançado."; EndOperation(); }
        catch (Exception ex) { EndOperation(); ShowError("Não foi possível desfazer o último lote.", ex); }
    }

    private async void UndoRename_Click(object sender, RoutedEventArgs e)
    {
        var targets = CheckedTracks();
        if (targets.Count == 0) { Info("Selecione as faixas cujos nomes deseja restaurar."); return; }
        if (WpfMessageBox.Show($"Restaurar o nome anterior de {targets.Count:N0} faixa(s), quando houver histórico?",
            "Desfazer renomeação", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        if (!BeginOperation("Restaurando nomes anteriores…")) return;
        var cancellationToken = _operationCancellation!.Token;
        var restored = 0;
        try
        {
            for (var index = 0; index < targets.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await _renameJournal.UndoLatestAsync(targets[index].FilePath, cancellationToken);
                targets[index].Status = result.Message;
                if (result.Success) restored++;
                ProgressValue = (index + 1d) / targets.Count * 100;
            }
            StatusMessage = $"Nome anterior restaurado em {restored:N0} faixa(s).";
        }
        catch (OperationCanceledException) { StatusMessage = $"Restauração de nomes cancelada após {restored:N0} faixa(s)."; }
        catch (Exception ex) { ShowError("Não foi possível concluir a restauração dos nomes.", ex); }
        finally { EndOperation(); }
        if (restored > 0 && Directory.Exists(CurrentFolder)) await LoadFolderAsync(CurrentFolder);
    }

    private void ToggleWatch_Click(object sender, RoutedEventArgs e)
    {
        if (_watcher is not null)
        {
            _watcher.Dispose(); _watcher = null;
            WatchButton.Content = "◉  Monitorar pasta: não";
            StatusMessage = "Monitoramento desativado.";
            return;
        }
        if (!Directory.Exists(CurrentFolder)) { Info("Adicione uma pasta antes de ativar o monitoramento."); return; }
        try
        {
            _watcher = new FileSystemWatcher(CurrentFolder) { IncludeSubdirectories = Settings.IncludeSubfolders };
            _watcher.Created += Watcher_Created;
            _watcher.Renamed += Watcher_Renamed;
            _watcher.Deleted += Watcher_Deleted;
            _watcher.Error += Watcher_Error;
            _watcher.EnableRaisingEvents = true;
            WatchButton.Content = "◉  Monitorar pasta: sim";
            StatusMessage = "Monitoramento ativo. Novas músicas serão adicionadas para revisão, sem gravação automática.";
        }
        catch (Exception ex)
        {
            _watcher?.Dispose();
            _watcher = null;
            ShowError("Não foi possível monitorar esta pasta.", ex);
        }
    }

    private void Watcher_Error(object sender, ErrorEventArgs e) => Dispatcher.InvokeAsync(() =>
    {
        StatusMessage = $"Monitoramento interrompido: {Friendly(e.GetException())}. Ative novamente para continuar.";
        _watcher?.Dispose();
        _watcher = null;
        WatchButton.Content = "◉  Monitorar pasta: não";
    });

    private async void Watcher_Created(object sender, FileSystemEventArgs e) => await AddWatchedFileAsync(e.FullPath);
    private async void Watcher_Renamed(object sender, RenamedEventArgs e)
    {
        await Dispatcher.InvokeAsync(() => RemoveTrackFromLibrary(e.OldFullPath));
        await AddWatchedFileAsync(e.FullPath);
        await RememberLibraryAsync();
    }
    private void Watcher_Deleted(object sender, FileSystemEventArgs e) => Dispatcher.InvokeAsync(() =>
    {
        if (RemoveTrackFromLibrary(e.FullPath))
        {
            StatusMessage = $"Arquivo removido da pasta: {Path.GetFileName(e.FullPath)}. A memória foi atualizada.";
            _ = RememberLibraryAsync();
        }
    });
    private async Task AddWatchedFileAsync(string path)
    {
        if (IsTagForgeQuarantinePath(path)) return;
        if (!TagService.SupportedExtensions.Contains(Path.GetExtension(path))) return;
        await Task.Delay(900);
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                var item = _tagService.Read(path, includeArtwork: false);
                _djCache.LoadInto(item);
                await Dispatcher.InvokeAsync(() =>
                {
                    if (Tracks.All(t => !string.Equals(t.FilePath, path, StringComparison.OrdinalIgnoreCase)))
                    {
                        item.Status = "Nova — aguardando revisão";
                        Tracks.Add(item);
                        _sessionRereadCount++;
                        OnPropertyChanged(nameof(LibrarySummary));
                        OnPropertyChanged(nameof(LibraryMemorySummary));
                    }
                });
                await RememberLibraryAsync();
                return;
            }
            catch { await Task.Delay(700); }
        }
    }

    private static bool IsTagForgeQuarantinePath(string path) => path
        .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
        .Any(segment => segment.Equals("TagForge Quarentena", StringComparison.OrdinalIgnoreCase));

    private bool RemoveTrackFromLibrary(string path)
    {
        var track = Tracks.FirstOrDefault(item => string.Equals(item.FilePath, path, StringComparison.OrdinalIgnoreCase));
        if (track is null) return false;
        if (ReferenceEquals(CurrentTrack, track)) CurrentTrack = null;
        Tracks.Remove(track);
        OnPropertyChanged(nameof(LibrarySummary));
        OnPropertyChanged(nameof(LibraryMemorySummary));
        OnPropertyChanged(nameof(FilteredLibrarySummary));
        return true;
    }

    private void PlayPreview_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentTrack is null) return;
        try
        {
            if (string.Equals(_playingPath, CurrentTrack.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                _player.Stop(); _player.Close(); _playingPath = null; StatusMessage = "Prévia interrompida."; return;
            }
            if (!File.Exists(CurrentTrack.FilePath)) throw new FileNotFoundException("A faixa não existe mais neste local.", CurrentTrack.FilePath);
            _player.Open(new Uri(CurrentTrack.FilePath)); _player.Play(); _playingPath = CurrentTrack.FilePath; _playerPaused = false;
            StatusMessage = $"Reproduzindo {CurrentTrack.Artist} — {CurrentTrack.Title}";
        }
        catch (Exception ex) { ShowError("Não foi possível reproduzir esta faixa.", ex); }
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        Settings.ArtistSeparator = Settings.ArtistSeparator == ";" ? ";" : "&";
        NormalizeLoudnessSettings();
        _tagService.ArtistSeparator = Settings.ArtistSeparator;
        foreach (var track in Tracks)
        {
            track.Artist = _tagService.FormatArtistText(CreditDeduplication.Names(track.Artist));
            track.AlbumArtist = _tagService.FormatArtistText(track.AlbumArtist);
        }
        _settingsService.Save(Settings);
        _musicBrainz.SetContact(Settings.MusicBrainzContact);
        RefreshNamePreviews();
        TracksView.Refresh();
        StatusMessage = "Ajustes salvos.";
    }

    private void SaveLoudnessSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            NormalizeLoudnessSettings();
            _settingsService.Save(Settings);
            StatusMessage = $"Configuração de volume salva · {Settings.LoudnessSettingsSummary}.";
        }
        catch (Exception ex)
        {
            ShowError("Não foi possível salvar a configuração de volume.", ex);
        }
    }

    private void SaveAiSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _secureApiKeys.SaveAudDKey(Settings.AudDApiToken);
            _secureApiKeys.SaveDiscogsToken(Settings.DiscogsToken);
            _secureApiKeys.SaveAcoustIdKey(Settings.AcoustIdApiKey);
            _settingsService.Save(Settings);
            _musicBrainz.SetContact(Settings.MusicBrainzContact);
            StatusMessage = "Ajustes das APIs e credenciais protegidas foram salvos.";
        }
        catch (Exception ex) { ShowError("Não foi possível salvar as fontes de identificação.", ex); }
    }
    private LoudnessOptions CurrentLoudnessOptions => new(
        Settings.LoudnessTargetLufs, Settings.LoudnessMaximumPeakDb,
        Settings.LoudnessUseTruePeak, Settings.LoudnessProtectFromClipping);

    private void LoudnessPreset_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox { SelectedItem: System.Windows.Controls.ComboBoxItem { Tag: string preset } }) return;
        Settings.LoudnessPreset = preset;
        switch (preset)
        {
            case "DJ Seguro":
                Settings.LoudnessTargetLufs = -18;
                Settings.LoudnessMaximumPeakDb = -1;
                Settings.LoudnessUseTruePeak = true;
                Settings.LoudnessProtectFromClipping = true;
                break;
            case "Streaming":
                Settings.LoudnessTargetLufs = -14;
                Settings.LoudnessMaximumPeakDb = -1;
                Settings.LoudnessUseTruePeak = true;
                Settings.LoudnessProtectFromClipping = true;
                break;
            case "Broadcast":
                Settings.LoudnessTargetLufs = -23;
                Settings.LoudnessMaximumPeakDb = -2;
                Settings.LoudnessUseTruePeak = true;
                Settings.LoudnessProtectFromClipping = true;
                break;
        }
    }

    private void NormalizeLoudnessSettings()
    {
        if (Settings.LoudnessPreset is not ("DJ Seguro" or "Streaming" or "Broadcast" or "Personalizado"))
            Settings.LoudnessPreset = "DJ Seguro";
        Settings.LoudnessTargetLufs = Math.Clamp(Settings.LoudnessTargetLufs, -30, -5);
        Settings.LoudnessMaximumPeakDb = Math.Clamp(Settings.LoudnessMaximumPeakDb, -9, 0);
    }

    private void ChooseIgnoredFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Escolha uma pasta que o limpador nunca poderá remover",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
            InitialDirectory = Directory.Exists(CurrentFolder) ? CurrentFolder : Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)
        };
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        var entries = ParseIgnoredFolders().ToList();
        if (!entries.Contains(dialog.SelectedPath, StringComparer.OrdinalIgnoreCase)) entries.Add(dialog.SelectedPath);
        Settings.IgnoreFolders = string.Join(Environment.NewLine, entries);
        try
        {
            _settingsService.Save(Settings);
            OnPropertyChanged(nameof(Settings));
            StatusMessage = $"Pasta protegida adicionada: {dialog.SelectedPath}";
        }
        catch (Exception ex) { ShowError("Não foi possível salvar a pasta protegida.", ex); }
    }

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        Settings.Theme = Settings.Theme.Equals("Claro", StringComparison.OrdinalIgnoreCase) ? "Escuro" : "Claro";
        ApplyTheme(Settings.Theme);
        try
        {
            _settingsService.Save(Settings);
            StatusMessage = $"Tema {Settings.Theme.ToLowerInvariant()} ativado.";
        }
        catch (Exception ex) { ShowError("O tema foi aplicado, mas não foi possível salvar a preferência.", ex); }
    }

    private void OpenDuplicatesWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (WorkspaceTabs is not null) WorkspaceTabs.SelectedIndex = 1;
    }

    private void ShowOrganizeWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (OrganizeWorkspace is null || IntelligenceWorkspace is null || DuplicateWorkspace is null || VolumeWorkspace is null) return;
        if (WorkspaceTabs is not null) WorkspaceTabs.SelectedIndex = 0;
        OrganizeWorkspace.Visibility = Visibility.Visible;
        IntelligenceWorkspace.Visibility = Visibility.Collapsed;
        DuplicateWorkspace.Visibility = Visibility.Collapsed;
        VolumeWorkspace.Visibility = Visibility.Collapsed;
        TracksView?.Refresh();
        OnPropertyChanged(nameof(FilteredLibrarySummary));
        StatusMessage = "Biblioteca: importe, analise localmente e revise apenas as dúvidas antes de gravar.";
    }

    private void OpenVolumeWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (OrganizeWorkspace is null || IntelligenceWorkspace is null || DuplicateWorkspace is null || VolumeWorkspace is null) return;
        if (WorkspaceTabs is not null) WorkspaceTabs.SelectedIndex = 2;
        OrganizeWorkspace.Visibility = Visibility.Collapsed;
        IntelligenceWorkspace.Visibility = Visibility.Collapsed;
        DuplicateWorkspace.Visibility = Visibility.Collapsed;
        VolumeWorkspace.Visibility = Visibility.Visible;
        TracksView?.Refresh();
        OnPropertyChanged(nameof(FilteredLibrarySummary));
        StatusMessage = "Volume: analise primeiro e aplique somente após conferir os resultados.";
    }

    private async void OpenEnrichment_Click(object sender, RoutedEventArgs e)
    {
        if (IsBusy) { Info("Aguarde a operação atual antes de enriquecer a biblioteca."); return; }
        var tracks = CheckedTracks();
        if (tracks.Count == 0) { Info("Marque as faixas que deseja enriquecer."); return; }
        new EnrichmentWindow(tracks, Settings) { Owner = this }.ShowDialog();
        RefreshNamePreviews();
        RefreshReviewQueue();
        TracksView.Refresh();
        await RememberLibraryAsync();
    }

    private void ToggleApiSettings_Click(object sender, RoutedEventArgs e)
    {
        var open = ApiSettingsDrawer.Visibility != Visibility.Visible;
        ApiSettingsDrawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        ApiSettingsButton.Content = open ? "⚙  Fechar configurações" : "⚙  Configurações";
        StatusMessage = open
            ? "APIs e ajustes abertos na lateral. O trabalho com as músicas permanece no centro."
            : "APIs e ajustes fechados.";
    }

    private void OpenIntelligenceReview_Click(object sender, RoutedEventArgs e)
    {
        if (Tracks.Count == 0) { Info("Adicione uma pasta antes de abrir a revisão."); return; }
        ShowIntelligenceReview();
    }

    private void ShowIntelligenceReview()
    {
        RefreshReviewQueue();
        OrganizeWorkspace.Visibility = Visibility.Collapsed;
        IntelligenceWorkspace.Visibility = Visibility.Visible;
        DuplicateWorkspace.Visibility = Visibility.Collapsed;
        VolumeWorkspace.Visibility = Visibility.Collapsed;
        RefreshFilteredReview();
        var review = FilteredReviewTracks;
        CurrentTrack = ReviewQueueGrid.SelectedItem as TrackItem;
        StatusMessage = review.Count == 0
            ? "Nenhuma pendência neste filtro."
            : "Revisão: a melhor alternativa já está selecionada; altere somente quando necessário.";
    }

    private static bool NeedsReview(TrackItem track) => LibraryFilterService.NeedsReview(track);

    private void RefreshReviewQueue()
    {
        InvalidateReviewCache();
        OnPropertyChanged(nameof(ReviewTracks));
        OnPropertyChanged(nameof(ReviewQueueSummary));
        if (IntelligenceWorkspace.IsVisible) RefreshFilteredReview();
    }

    private void CloseIntelligenceReview_Click(object sender, RoutedEventArgs e)
    {
        IntelligenceWorkspace.Visibility = Visibility.Collapsed;
        OrganizeWorkspace.Visibility = Visibility.Visible;
        TrackEditorExpander.IsExpanded = false;
        StatusMessage = "Alterações permanecem somente na tela. Clique em Editar se quiser conferir detalhes e em Gravar para confirmar.";
    }

    private void WorkspaceTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, WorkspaceTabs) || OrganizeWorkspace is null ||
            IntelligenceWorkspace is null || DuplicateWorkspace is null || VolumeWorkspace is null) return;
        var selectedWorkspace = WorkspaceTabs.SelectedIndex;
        var showDuplicates = selectedWorkspace == 1;
        var showVolume = selectedWorkspace == 2;
        OrganizeWorkspace.Visibility = selectedWorkspace == 0 ? Visibility.Visible : Visibility.Collapsed;
        IntelligenceWorkspace.Visibility = Visibility.Collapsed;
        DuplicateWorkspace.Visibility = showDuplicates ? Visibility.Visible : Visibility.Collapsed;
        VolumeWorkspace.Visibility = showVolume ? Visibility.Visible : Visibility.Collapsed;

        if (showDuplicates) RefreshDuplicateFilter();
        else if (showVolume) RefreshVolumeFilter();
        else UpdateLibraryCounts();
        StatusMessage = showDuplicates
            ? "Central de duplicatas: analise, confira cada grupo e só então confirme a remoção."
            : showVolume
                ? "Volume: selecione as faixas, analise e aplique somente após conferir os resultados."
                : "Organizar com IA: interprete, identifique, revise e só então grave ou renomeie.";
    }

    private void ApplyTheme(string theme)
    {
        var light = theme.Equals("Claro", StringComparison.OrdinalIgnoreCase);
        var colors = light
            ? new Dictionary<string, string>
            {
                ["PageBrush"]="#F4F6F9", ["SidebarBrush"]="#FFFFFF", ["PanelBrush"]="#FFFFFF", ["PanelAltBrush"]="#E9EDF3",
                ["CardBrush"]="#F0F3F7", ["InputBrush"]="#FFFFFF", ["HeaderBrush"]="#E5EAF0", ["GridRowBrush"]="#FFFFFF",
                ["GridAltBrush"]="#F4F6F9", ["GridLineBrush"]="#D5DCE5", ["SelectedRowBrush"]="#DDF2B7", ["ButtonBrush"]="#E5EAF0", ["ButtonHoverBrush"]="#D5DCE5",
                ["OverlayBrush"]="#E61B1F25", ["BorderBrush"]="#BCC5D0", ["AccentBrush"]="#8FD62B", ["AccentHoverBrush"]="#A5E052", ["AccentTextBrush"]="#3F6C00",
                ["AccentDarkBrush"]="#E5F5C9", ["AccentSurfaceBrush"]="#EDF8DD", ["ElevatedBorderBrush"]="#AEB9C6", ["ProgressTrackBrush"]="#D8DEE7", ["TextBrush"]="#15181E", ["MutedBrush"]="#566171", ["TextOnAccentBrush"]="#10140A",
                ["WarningBrush"]="#85530B", ["WarningSurfaceBrush"]="#FFF3D8", ["FocusRingBrush"]="#3F6C00"
            }
            : new Dictionary<string, string>
            {
                ["PageBrush"]="#000000", ["SidebarBrush"]="#0A0A0A", ["PanelBrush"]="#141414", ["PanelAltBrush"]="#1A1A1A",
                ["CardBrush"]="#1E1E1E", ["InputBrush"]="#0F0F0F", ["HeaderBrush"]="#1A1A1A", ["GridRowBrush"]="#0A0A0A",
                ["GridAltBrush"]="#141414", ["GridLineBrush"]="#2A2A2A", ["SelectedRowBrush"]="#1A2E1A", ["ButtonBrush"]="#1E1E1E", ["ButtonHoverBrush"]="#2A2A2A",
                ["OverlayBrush"]="#E6000000", ["BorderBrush"]="#2A2A2A", ["AccentBrush"]="#9BCB5B", ["AccentHoverBrush"]="#AFD779", ["AccentTextBrush"]="#BCE684",
                ["AccentDarkBrush"]="#1A2E1A", ["AccentSurfaceBrush"]="#15210F", ["ElevatedBorderBrush"]="#343434", ["ProgressTrackBrush"]="#1A1A1A", ["TextBrush"]="#FFFFFF", ["MutedBrush"]="#B0B0B0", ["TextOnAccentBrush"]="#000000",
                ["WarningBrush"]="#E8B44A", ["WarningSurfaceBrush"]="#2E2410", ["FocusRingBrush"]="#9BCB5B"
            };
        foreach (var pair in colors)
        {
            var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(pair.Value);
            System.Windows.Application.Current.Resources[pair.Key] = new SolidColorBrush(color);
        }
        BrandWord.Source = new System.Windows.Media.Imaging.BitmapImage(new Uri(
            light ? "pack://application:,,,/Assets/TagForgeWordLight.png" : "pack://application:,,,/Assets/TagForgeWordDark.png"));
        ThemeButton.Content = light ? "☾  Tema: claro" : "☼  Tema: escuro";
    }

    private void CurrentTrack_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is TrackItem track && e.PropertyName is nameof(TrackItem.Artist) or nameof(TrackItem.Title) or nameof(TrackItem.Comment) or nameof(TrackItem.CustomTags) or nameof(TrackItem.Bpm))
            UpdateNamePreview(track);
    }

    private void UpdateNamePreview(TrackItem track) => track.NewFileNamePreview = FileNamingService.BuildFileName(track, Settings.IncludeBpmInFileName);
    private void RefreshNamePreviews()
    {
        foreach (var track in Tracks) UpdateNamePreview(track);
    }

    private void TracksGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is System.Windows.Controls.DataGrid { IsVisible: true } grid)
            CurrentTrack = grid.SelectedItem as TrackItem;
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) => TryCancel(_operationCancellation);

    private static bool AreCamelotCompatible(string first, string second)
    {
        if (!TryCamelot(first, out var firstNumber, out var firstSide) || !TryCamelot(second, out var secondNumber, out var secondSide)) return false;
        if (firstNumber == secondNumber) return true;
        if (firstSide != secondSide) return false;
        var difference = Math.Abs(firstNumber - secondNumber);
        return difference == 1 || difference == 11;
    }

    private static bool TryCamelot(string value, out int number, out char side)
    {
        number = 0; side = '\0';
        var match = Regex.Match(value ?? "", @"\b(1[0-2]|[1-9])([AB])\b", RegexOptions.IgnoreCase);
        if (!match.Success) return false;
        number = int.Parse(match.Groups[1].Value);
        side = char.ToUpperInvariant(match.Groups[2].Value[0]);
        return true;
    }

    private SearchIdentityInfo SearchIdentity(TrackItem track)
    {
        var artist = track.Artist.Trim();
        var title = MusicalKeyService.RemoveAnnotations(track.Title);
        var fileName = Path.GetFileNameWithoutExtension(track.FilePath);
        var parsed = _filenameParser.ParsePath(track.FilePath);
        if (string.IsNullOrWhiteSpace(parsed.Artist) && !string.IsNullOrWhiteSpace(parsed.Remixer) &&
            EntityLexiconService.Normalize(artist) == EntityLexiconService.Normalize(parsed.Remixer))
            artist = "";
        var keepDjVersion = DjVersionTitleGuard.HasDeclaredVersion(track, parsed);
        if (!string.IsNullOrWhiteSpace(title) && !title.Equals(fileName, StringComparison.OrdinalIgnoreCase))
        {
            var lookupTitle = (parsed.Confidence >= .85 || keepDjVersion) && !string.IsNullOrWhiteSpace(parsed.LookupTitle)
                ? parsed.LookupTitle
                : Regex.Replace(title, @"\s*[\(\[][^\)\]]*\b(?:remix|rmx|bootleg|edit|rework|flip|vip|mashup|extended|club\s+mix|intro|redrum)\b[^\)\]]*[\)\]]\s*$", "", RegexOptions.IgnoreCase).Trim();
            var displayTitle = keepDjVersion
                ? DjVersionTitleGuard.Preserve(track, parsed)
                : FileNamingService.BuildTitle(track);
            return new SearchIdentityInfo(artist, lookupTitle, displayTitle, keepDjVersion);
        }

        if ((parsed.Confidence >= .85 || keepDjVersion) && !string.IsNullOrWhiteSpace(parsed.LookupTitle))
        {
            var parsedArtist = string.IsNullOrWhiteSpace(parsed.VsArtist) ? parsed.Artist : $"{parsed.Artist} vs. {parsed.VsArtist}";
            return new SearchIdentityInfo(
                string.IsNullOrWhiteSpace(artist) ? parsedArtist : artist,
                parsed.LookupTitle,
                keepDjVersion ? DjVersionTitleGuard.Preserve(track, parsed) : parsed.Title,
                keepDjVersion || !string.Equals(parsed.LookupTitle, parsed.Title, StringComparison.OrdinalIgnoreCase));
        }

        var clean = Regex.Replace(fileName, @"^(?:\s*\d{1,4}\s*(?:[.\-_)]+\s*|\s+))+", "");
        clean = Regex.Replace(clean, @"\[[^\]]*\]|\([^)]*\)", " ");
        clean = Regex.Replace(clean, @"[_]+|\s+", " ").Trim();
        var parts = clean.Split(" - ", 2, StringSplitOptions.TrimEntries);
        if (parts.Length == 2)
            return new SearchIdentityInfo(string.IsNullOrWhiteSpace(artist) ? parts[0] : artist, parts[1], parts[1], false);
        return new SearchIdentityInfo(artist, clean, clean, false);
    }

    private sealed record SearchIdentityInfo(string Artist, string LookupTitle, string DisplayTitle, bool KeepDjVersion);

    private List<TrackItem> CheckedTracks() => Tracks.Where(t => t.IsChecked).ToList();
    private bool BeginOperation(string message)
    {
        if (_operationCancellation is not null) { Info("Aguarde a operação atual ou clique em Cancelar."); return false; }
        _operationCancellation = new CancellationTokenSource();
        IsBusy = true;
        SetOperationControlsEnabled(false);
        CancelButton.IsEnabled = true; ProgressValue = 0; StatusMessage = message;
        return true;
    }
    private void EndOperation()
    {
        Interlocked.Exchange(ref _operationCancellation, null)?.Dispose();
        IsBusy = false;
        SetOperationControlsEnabled(true);
        CancelButton.IsEnabled = false;
        TracksView.Refresh();
        if (DuplicateWorkspace.IsVisible) RefreshDuplicateFilter();
        if (VolumeWorkspace.IsVisible) RefreshVolumeFilter();
        RefreshReviewQueue();
        _ = RememberLibraryAsync();
    }

    private void SetOperationControlsEnabled(bool enabled)
    {
        // Evita que arquivos, filtros ou decisões mudem enquanto um motor ainda
        // está lendo a mesma coleção. Os botões Cancelar ficam fora destes painéis.
        if (WorkspaceTabs is not null) WorkspaceTabs.IsEnabled = enabled;
        if (OrganizeActionPanel is not null) OrganizeActionPanel.IsEnabled = enabled;
        if (LibraryFilterPanel is not null) LibraryFilterPanel.IsEnabled = enabled;
        if (ReviewFilterBox is not null) ReviewFilterBox.IsEnabled = enabled;
        if (DuplicateFilterBox is not null) DuplicateFilterBox.IsEnabled = enabled;
        if (VolumeFilterBar is not null) VolumeFilterBar.IsEnabled = enabled;
        if (BatchEditPanel is not null) BatchEditPanel.IsEnabled = enabled;
        if (IntelligenceActionPanel is not null) IntelligenceActionPanel.IsEnabled = enabled;
        if (DuplicateActionPanel is not null) DuplicateActionPanel.IsEnabled = enabled;
        if (DuplicateDecisionPanel is not null) DuplicateDecisionPanel.IsEnabled = enabled;
        if (VolumeActionPanel is not null) VolumeActionPanel.IsEnabled = enabled;
        if (TracksGrid is not null) TracksGrid.IsEnabled = enabled;
        if (DuplicateWorkspaceGrid is not null) DuplicateWorkspaceGrid.IsEnabled = enabled;
        if (VolumeTracksGrid is not null) VolumeTracksGrid.IsEnabled = enabled;
    }
    private async Task RememberLibraryAsync(CancellationToken token = default)
    {
        if (!Directory.Exists(CurrentFolder)) return;
        try
        {
            var snapshot = Dispatcher.CheckAccess()
                ? Tracks.ToArray()
                : await Dispatcher.InvokeAsync(() => Tracks.ToArray(), System.Windows.Threading.DispatcherPriority.Background, token);
            await _librarySession.SaveAsync(CurrentFolder, snapshot, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Sessão da biblioteca não salva: {ex.Message}"); }
    }
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        CancelAndDispose(ref _operationCancellation);
        CancelAndDispose(ref _waveformCancellation);
        CancelAndDispose(ref _artworkCancellation);
        try { _settingsService.Save(Settings); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Ajustes não salvos ao fechar: {ex.Message}"); }
        try { RememberLibraryAsync().GetAwaiter().GetResult(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Sessão não salva ao fechar: {ex.Message}"); }
        _watcher?.Dispose();
        _player.Close();
        _searchDebounce.Stop();
        _musicBrainz.Dispose();
        _catalog.Dispose();
        _audd.Dispose();
        _fingerprint.Dispose();
    }
    private static void TryCancel(CancellationTokenSource? cancellation)
    {
        if (cancellation is null) return;
        try { cancellation.Cancel(); }
        catch (ObjectDisposedException) { }
    }
    private static void CancelAndDispose(ref CancellationTokenSource? source)
    {
        var cancellation = Interlocked.Exchange(ref source, null);
        if (cancellation is null) return;
        TryCancel(cancellation);
        cancellation.Dispose();
    }
    private async Task WaitForSafeMemoryAsync(CancellationToken cancellationToken)
    {
        const int maximumAttempts = 30;
        for (var attempt = 0; attempt < maximumAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var memory = GC.GetGCMemoryInfo();
            if (memory.HighMemoryLoadThresholdBytes <= 0 || memory.MemoryLoadBytes < memory.HighMemoryLoadThresholdBytes * 0.82) return;
            StatusMessage = "Memória do Windows alta · aguardando liberação antes da próxima faixa…";
            if (attempt % 5 == 0) GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: false);
            await Task.Delay(1000, cancellationToken);
        }
        throw new InvalidOperationException("Memória insuficiente para continuar com segurança. Feche outros programas e tente novamente.");
    }
    private bool IsIgnoredPath(string filePath)
    {
        var fullFile = Path.GetFullPath(filePath);
        var segments = (Path.GetDirectoryName(fullFile) ?? "").Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        foreach (var entry in ParseIgnoredFolders())
        {
            if (Path.IsPathRooted(entry))
            {
                var fullFolder = Path.GetFullPath(entry).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (fullFile.StartsWith(fullFolder, StringComparison.OrdinalIgnoreCase)) return true;
            }
            else if (segments.Contains(entry.Trim(), StringComparer.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
    private bool IsRekordboxProtected(string filePath)
    {
        try { return _rekordboxProtectedPaths.Contains(Path.GetFullPath(filePath)); }
        catch { return false; }
    }

    private bool IsVirtualDjProtected(string filePath)
    {
        try { return _virtualDjProtectedPaths.Contains(Path.GetFullPath(filePath)); }
        catch { return false; }
    }

    private bool IsAnyDjPlaylistProtected(string filePath) => IsRekordboxProtected(filePath) || IsVirtualDjProtected(filePath);
    private IEnumerable<string> ParseIgnoredFolders() => (Settings.IgnoreFolders ?? "")
        .Split(['\r', '\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase);
    private static void ClearDuplicateState(TrackItem track)
    {
        track.DuplicateGroupId = 0; track.DuplicateKind = ""; track.DuplicateConfidence = 0;
        track.DuplicateConfidenceLabel = ""; track.DuplicateReason = ""; track.DuplicateSafetyLabel = ""; track.DuplicateDecisionGuidance = ""; track.IsRecommendedKeeper = false;
        track.IsMarkedForDeletion = false; track.DuplicateQualityScore = 0; track.Status = "Pronto";
    }
    private static string Csv(object? value)
    {
        var text = value?.ToString() ?? "";
        return $"\"{text.Replace("\"", "\"\"")}\"";
    }
    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1_073_741_824 => $"{bytes / 1_073_741_824d:0.00} GB",
        >= 1_048_576 => $"{bytes / 1_048_576d:0.0} MB",
        _ => $"{bytes / 1024d:0} KB"
    };
    private static string Friendly(Exception ex) => ex is UnauthorizedAccessException ? "sem permissão para acessar o arquivo" : ex.Message.Split('\n')[0];
    private void ShowError(string message, Exception ex) { StatusMessage = message; WpfMessageBox.Show($"{message}\n\n{Friendly(ex)}", "TagForge", MessageBoxButton.OK, MessageBoxImage.Error); }
    private static void Info(string message) => WpfMessageBox.Show(message, "TagForge", MessageBoxButton.OK, MessageBoxImage.Information);

    private sealed record BeatGridDragTarget(double PositionSeconds, bool IsFirstBeat);

    public event PropertyChangedEventHandler? PropertyChanged;
    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value; OnPropertyChanged(name); return true;
    }
    private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
