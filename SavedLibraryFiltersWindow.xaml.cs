using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CueForge.Models;
using CueForge.Services;
using WpfMessageBox = System.Windows.MessageBox;

namespace CueForge;

public partial class SavedLibraryFiltersWindow : Window
{
    private readonly LibraryFilterCriteria _current;
    private readonly Action<IReadOnlyList<SavedLibraryFilter>> _save;
    private List<SavedLibraryFilter> _filters;

    public SavedLibraryFilter? FilterToLoad { get; private set; }

    public SavedLibraryFiltersWindow(LibraryFilterCriteria current, IEnumerable<SavedLibraryFilter> saved,
        Action<IReadOnlyList<SavedLibraryFilter>> save)
    {
        _current = current;
        _save = save;
        _filters = saved.Where(filter => filter?.Criteria is not null && !string.IsNullOrWhiteSpace(filter.Name))
            .OrderBy(filter => filter.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        InitializeComponent();
        SaveFilterButton.IsEnabled = LibraryFilterService.HasAnyCriteria(current);
        if (!SaveFilterButton.IsEnabled)
            DialogFeedback.Text = "Aplique uma busca ou um filtro para salvá-lo.";
        RefreshFilters();
    }

    private void RefreshFilters(SavedLibraryFilter? selected = null)
    {
        SavedFiltersList.ItemsSource = _filters;
        SavedFiltersList.SelectedItem = selected;
        SavedFiltersEmpty.Visibility = _filters.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SavedFiltersList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var hasSelection = SavedFiltersList.SelectedItem is SavedLibraryFilter;
        LoadFilterButton.IsEnabled = hasSelection;
        DeleteFilterButton.IsEnabled = hasSelection;
    }

    private void SaveFilter_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            DialogFeedback.Text = "Dê um nome ao filtro para encontrá-lo depois.";
            NameBox.Focus();
            return;
        }

        var previous = _filters.FirstOrDefault(filter => filter.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase));
        if (previous is not null && WpfMessageBox.Show(this, $"Atualizar os critérios de «{previous.Name}»?",
                "Atualizar filtro salvo", MessageBoxButton.OKCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel) != MessageBoxResult.OK) return;

        var created = new SavedLibraryFilter(name, _current);
        var next = _filters.Where(filter => filter != previous).Append(created)
            .OrderBy(filter => filter.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!TrySave(next)) return;
        RefreshFilters(created);
        NameBox.Clear();
        DialogFeedback.Text = $"«{name}» salvo.";
    }

    private void DeleteFilter_Click(object sender, RoutedEventArgs e)
    {
        if (SavedFiltersList.SelectedItem is not SavedLibraryFilter selected) return;
        if (WpfMessageBox.Show(this, $"Excluir o filtro salvo «{selected.Name}»?",
                "Excluir filtro salvo", MessageBoxButton.OKCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        if (!TrySave(_filters.Where(filter => filter != selected).ToList())) return;
        RefreshFilters();
        DialogFeedback.Text = $"Filtro «{selected.Name}» excluído.";
    }

    private bool TrySave(List<SavedLibraryFilter> updated)
    {
        try
        {
            _save(updated);
            _filters = updated;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DialogFeedback.Text = $"Falha ao salvar filtros. {ex.Message}";
            return false;
        }
    }

    private void SavedFiltersList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: SavedLibraryFilter })
            LoadFilter_Click(sender, e);
    }

    private void LoadFilter_Click(object sender, RoutedEventArgs e)
    {
        if (SavedFiltersList.SelectedItem is not SavedLibraryFilter selected) return;
        FilterToLoad = selected;
        DialogResult = true;
    }
}
