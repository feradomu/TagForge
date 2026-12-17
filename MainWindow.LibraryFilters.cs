using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using CueForge.Models;
using CueForge.Services;

namespace CueForge;

public partial class MainWindow
{
    private LibraryFilterCriteria _libraryFilter = new();
    private Func<TrackItem, bool> _matchesLibraryFilter = static _ => true;
    private string? _activeSavedFilter;
    private bool _settingSearchText;
    private HashSet<int> _visibleDuplicateGroupIds = [];
    private IReadOnlyList<TrackItem> _filteredReviewTracks = [];

    public ICollectionView DuplicateTracksView { get; }
    public ICollectionView VolumeTracksView { get; }
    public IReadOnlyList<TrackItem> FilteredReviewTracks => _filteredReviewTracks;
    public string LibraryFilterButtonText => LibraryFilterCount == 0 ? "Filtros" : $"Filtros ({LibraryFilterCount})";
    public bool CanClearLibraryFilters => LibraryFilterService.HasAnyCriteria(_libraryFilter) || ShowCompatibleOnly;
    public bool LibraryHasNoResults => TracksView.IsEmpty;
    public string LibraryEmptyTitle => Tracks.Count == 0 ? "Adicione sua biblioteca" : "Nenhuma faixa corresponde";
    public string LibraryEmptyDetail => Tracks.Count == 0
        ? "Abra uma pasta de músicas ou arraste-a para esta janela."
        : "Ajuste a busca ou limpe os filtros para ver as faixas.";
    public string ActiveSavedFilterText => _activeSavedFilter is null ? "" : $"Filtro salvo  ·  {_activeSavedFilter}";
    public string HiddenLibrarySelection { get; private set; } = "";
    public string DuplicateFilterSummary { get; private set; } = "";
    public string VolumeFilterSummary { get; private set; } = "";
    public string FilteredReviewSummary { get; private set; } = "";

    private int LibraryFilterCount =>
        (_libraryFilter.Facets?.Distinct().Count() ?? 0) +
        (_libraryFilter.MinimumBpm is not null || _libraryFilter.MaximumBpm is not null ? 1 : 0) +
        (_libraryFilter.MinimumEnergy is not null || _libraryFilter.MaximumEnergy is not null ? 1 : 0) +
        new[] { _libraryFilter.Genre, _libraryFilter.Key, _libraryFilter.Format, _libraryFilter.Folder }
            .Count(value => !string.IsNullOrWhiteSpace(value));

    private void InitializeLibraryFilters()
    {
        _searchDebounce.Tick += (_, _) => FlushLibrarySearch();
        TracksView.CollectionChanged += (_, _) => UpdateLibraryCounts();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.F || Keyboard.Modifiers != ModifierKeys.Control || !OrganizeWorkspace.IsVisible ||
                AdvancedTagEditorOverlay.IsVisible || !SearchBox.IsEnabled) return;
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        };
        UpdateLibraryCounts();
        RefreshDuplicateFilter();
        RefreshVolumeFilter();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_settingSearchText || !IsLoaded) return;
        _searchDebounce.Stop();
        _searchDebounce.Start();
    }

    private void FlushLibrarySearch()
    {
        _searchDebounce.Stop();
        var search = SearchBox.Text.Trim();
        if (!string.Equals(search, _libraryFilter.Search, StringComparison.Ordinal))
            ApplyLibraryFilter(_libraryFilter with { Search = search });
    }

    private void ApplyLibraryFilter(LibraryFilterCriteria criteria, string? savedName = null)
    {
        var predicate = LibraryFilterService.Compile(criteria);
        _searchDebounce.Stop();
        _libraryFilter = criteria;
        _matchesLibraryFilter = predicate;
        _activeSavedFilter = savedName;
        _settingSearchText = true;
        try
        {
            // Preserve o cursor ao remover espaços que o DJ ainda está digitando.
            if (!string.Equals(SearchBox.Text.Trim(), criteria.Search, StringComparison.Ordinal))
                SearchBox.Text = criteria.Search;
            foreach (var chip in LibraryFilterChips.Children.OfType<ToggleButton>())
                chip.IsChecked = chip.Tag is LibraryFacet facet && (criteria.Facets ?? []).Contains(facet);
        }
        finally { _settingSearchText = false; }
        TracksView.Refresh();
        OnPropertyChanged(nameof(LibraryFilterButtonText));
        OnPropertyChanged(nameof(CanClearLibraryFilters));
        OnPropertyChanged(nameof(ActiveSavedFilterText));
    }

    private void OpenLibraryFilters_Click(object sender, RoutedEventArgs e)
    {
        FlushLibrarySearch();
        var dialog = new LibraryFiltersWindow(_libraryFilter) { Owner = this };
        if (dialog.ShowDialog() == true)
            ApplyLibraryFilter(dialog.Criteria);
    }

    private void OpenSavedLibraryFilters_Click(object sender, RoutedEventArgs e)
    {
        FlushLibrarySearch();
        var dialog = new SavedLibraryFiltersWindow(_libraryFilter, Settings.SavedLibraryFilters ?? [], SaveLibraryFilters)
        {
            Owner = this
        };
#if DEBUG
        if (UiPreviewMode is not null) dialog.ShowInTaskbar = true;
#endif
        if (dialog.ShowDialog() != true || dialog.FilterToLoad is not { } saved) return;
        try
        {
            ApplyLibraryFilter(saved.Criteria, saved.Name);
            StatusMessage = $"Filtro «{saved.Name}» carregado.";
        }
        catch (ArgumentException ex)
        {
            Info($"O filtro salvo contém critérios que precisam de ajuste. {Friendly(ex)}");
        }
    }

    private void SaveLibraryFilters(IReadOnlyList<SavedLibraryFilter> filters)
    {
        var previous = Settings.SavedLibraryFilters;
        Settings.SavedLibraryFilters = filters.ToList();
        try { _settingsService.Save(Settings); }
        catch
        {
            Settings.SavedLibraryFilters = previous;
            throw;
        }
        if (_activeSavedFilter is not null &&
            filters.All(filter => !string.Equals(filter.Name, _activeSavedFilter, StringComparison.OrdinalIgnoreCase)))
        {
            _activeSavedFilter = null;
            OnPropertyChanged(nameof(ActiveSavedFilterText));
        }
    }

    private void QuickFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: LibraryFacet facet }) return;
        FlushLibrarySearch();
        var facets = new HashSet<LibraryFacet>(_libraryFilter.Facets ?? []);
        if (facets.Contains(facet)) facets.Remove(facet);
        else facets.Add(facet);
        ApplyLibraryFilter(_libraryFilter with { Facets = facets.Order().ToArray() });
    }

    private void ClearQuickFilters_Click(object sender, RoutedEventArgs e) => ClearLibraryFilters();

    private void ClearLibraryFilters()
    {
        ShowCompatibleOnly = false;
        SearchBox.Clear();
        ApplyLibraryFilter(new LibraryFilterCriteria());
    }

    private bool FilterTrack(object value)
    {
        if (value is not TrackItem track || !_matchesLibraryFilter(track)) return false;
        if (!ShowCompatibleOnly || CurrentTrack is not { } anchor || ReferenceEquals(track, anchor)) return true;
        return Math.Abs(track.Bpm - anchor.Bpm) <= MixBpmTolerance &&
               AreCamelotCompatible(track.KeyCode, anchor.KeyCode);
    }

    private void UpdateLibraryCounts()
    {
        var (visible, marked) = CountRowsAndMarks(TracksView);
        var hidden = Tracks.Count(track => track.IsChecked) - marked;
        FilteredLibrarySummary = $"{visible:N0} de {Tracks.Count:N0} {(Tracks.Count == 1 ? "faixa" : "faixas")}  ·  {MarkedCount(marked)} à vista";
        HiddenLibrarySelection = hidden > 0 ? $"{MarkedCount(hidden)} fora dos filtros" : "";
        OnPropertyChanged(nameof(FilteredLibrarySummary));
        OnPropertyChanged(nameof(HiddenLibrarySelection));
        OnPropertyChanged(nameof(LibraryHasNoResults));
        OnPropertyChanged(nameof(LibraryEmptyTitle));
        OnPropertyChanged(nameof(LibraryEmptyDetail));
    }

    private static string MarkedCount(int count) => $"{count:N0} {(count == 1 ? "marcada" : "marcadas")}";

    private static (int Visible, int Marked) CountRowsAndMarks(ICollectionView view)
    {
        var visible = 0;
        var marked = 0;
        foreach (TrackItem track in view)
        {
            visible++;
            if (track.IsChecked) marked++;
        }
        return (visible, marked);
    }

    private void TrackSelection_Click(object sender, RoutedEventArgs e) => RefreshSelectionCounts();

    private void RefreshSelectionCounts()
    {
        UpdateLibraryCounts();
        if (VolumeWorkspace.IsVisible) UpdateVolumeCounts();
    }

    private List<TrackItem> CheckedVolumeTracks()
    {
        var scope = VolumeWorkspace.IsVisible ? VolumeTracksView.Cast<TrackItem>() : Tracks;
        return scope.Where(track => track.IsChecked && System.IO.File.Exists(track.FilePath)).ToList();
    }

    private string MarkedOutsideFilterNotice(IReadOnlyCollection<TrackItem> targets)
    {
        FlushLibrarySearch();
        var hidden = targets.Count(track => !FilterTrack(track));
        return hidden == 0 ? "" : $"\n\n{hidden:N0} faixa(s) deste lote estão marcadas fora dos filtros da Biblioteca.";
    }

    private void ReviewFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) RefreshFilteredReview();
    }

    private void RefreshFilteredReview()
    {
        var previous = ReviewQueueGrid.SelectedItem as TrackItem;
        var review = ReviewTracks;
        _filteredReviewTracks = (ReviewFilterBox.SelectedIndex switch
        {
            1 => review.Where(track => track.HasSuggestion),
            2 => review.Where(track => !track.HasSuggestion),
            3 => review.Where(track => track.HasTextResolution),
            4 => review.Where(track => LibraryFilterService.MatchesFacet(track, LibraryFacet.DjVersion)),
            _ => review
        }).ToArray();
        FilteredReviewSummary = $"{_filteredReviewTracks.Count:N0} de {review.Count:N0} pendências";
        OnPropertyChanged(nameof(FilteredReviewTracks));
        OnPropertyChanged(nameof(FilteredReviewSummary));
        if (IntelligenceWorkspace.IsVisible)
            ReviewQueueGrid.SelectedItem = previous is not null && _filteredReviewTracks.Contains(previous)
                ? previous : _filteredReviewTracks.FirstOrDefault();
    }

    private void DuplicateFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) RefreshDuplicateFilter();
    }

    private void RefreshDuplicateFilter()
    {
        var scope = DuplicateFilterBox?.SelectedIndex ?? 0;
        _visibleDuplicateGroupIds = _duplicateGroups.Where(group => scope switch
        {
            1 => group.Safety.Level == DuplicateSafetyLevel.ExactEvidence,
            2 => group.Safety.Level == DuplicateSafetyLevel.HighConfidence,
            3 => group.Safety.Level == DuplicateSafetyLevel.ManualReview,
            4 => group.Safety.Level == DuplicateSafetyLevel.DjVersionProtected,
            5 => group.Tracks.Any(track => track.IsCleanupProtected),
            6 => group.Tracks.Any(track => track.IsMarkedForDeletion),
            _ => true
        }).Select(group => group.Id).ToHashSet();
        DuplicateTracksView.Refresh();
        var hiddenMarked = _duplicateGroups.Where(group => !_visibleDuplicateGroupIds.Contains(group.Id))
            .Sum(group => group.Tracks.Count(track => track.IsMarkedForDeletion));
        DuplicateFilterSummary = $"{_visibleDuplicateGroupIds.Count:N0} de {_duplicateGroups.Count:N0} {(_duplicateGroups.Count == 1 ? "grupo" : "grupos")}";
        if (hiddenMarked > 0) DuplicateFilterSummary += $"  ·  {MarkedCount(hiddenMarked)} fora do filtro";
        OnPropertyChanged(nameof(DuplicateFilterSummary));
    }

    private void VolumeFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) RefreshVolumeFilter();
    }

    private bool FilterVolumeTrack(object value) => value is TrackItem track && (VolumeFilterBox?.SelectedIndex switch
    {
        1 => track.LoudnessLufs is null,
        2 => track.LoudnessLufs is not null,
        3 => track.ReplayGainApplied,
        4 => LibraryFilterService.MatchesFacet(track, LibraryFacet.AudioProblems),
        _ => true
    });

    private void RefreshVolumeFilter()
    {
        VolumeTracksView.Refresh();
        UpdateVolumeCounts();
    }

    private void UpdateVolumeCounts()
    {
        var (visible, marked) = CountRowsAndMarks(VolumeTracksView);
        VolumeFilterSummary = $"{visible:N0} de {Tracks.Count:N0} {(Tracks.Count == 1 ? "faixa" : "faixas")}  ·  {MarkedCount(marked)} à vista";
        OnPropertyChanged(nameof(VolumeFilterSummary));
    }
}

public sealed class LibraryNumberDisplay : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int number && number > 0 ? number.ToString(culture) : "—";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        System.Windows.Data.Binding.DoNothing;
}
