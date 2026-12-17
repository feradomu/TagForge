using System.Collections.ObjectModel;
using System.Windows;

namespace CueForge;

public sealed partial class BulkTagPreviewWindow : Window
{
    public BulkTagPreviewWindow(
        string action,
        int affectedTracks,
        int markedTracks,
        int hiddenAffectedTracks,
        bool cleanExtendedMetadata,
        IReadOnlyList<BulkTagPreviewRow> rows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentNullException.ThrowIfNull(rows);

        Action = action;
        AffectedTracks = Math.Max(0, affectedTracks);
        MarkedTracks = Math.Max(0, markedTracks);
        HiddenAffectedTracks = Math.Max(0, hiddenAffectedTracks);
        CleanExtendedMetadata = cleanExtendedMetadata;
        Rows = new ReadOnlyCollection<BulkTagPreviewRow>(rows.ToArray());

        InitializeComponent();
        DataContext = this;

        HiddenTracksWarning.Visibility = HasHiddenAffectedTracks ? Visibility.Visible : Visibility.Collapsed;
        ExtendedMetadataWarning.Text = CleanExtendedMetadata
            ? "A limpeza também removerá URLs, sites, e-mails e contatos de campos extras ao gravar."
            : "Depois de preparar, use Gravar na biblioteca para escrever as alterações.";
    }

    public string Action { get; }
    public int AffectedTracks { get; }
    public int MarkedTracks { get; }
    public int HiddenAffectedTracks { get; }
    public bool HasHiddenAffectedTracks => HiddenAffectedTracks > 0;
    public bool CleanExtendedMetadata { get; }
    public IReadOnlyList<BulkTagPreviewRow> Rows { get; }

    private void Window_Loaded(object sender, RoutedEventArgs e) => CancelButton.Focus();

    private void Prepare_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}

public sealed record BulkTagPreviewRow(string Track, string Field, string Before, string After)
{
    public string FileName => System.IO.Path.GetFileName(Track);
    public string BeforeText => string.IsNullOrWhiteSpace(Before) ? "(vazio)" : Before;
    public string AfterText => string.IsNullOrWhiteSpace(After) ? "(vazio)" : After;
}
