using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using CueForge.Models;
using CheckBox = System.Windows.Controls.CheckBox;
using TextBox = System.Windows.Controls.TextBox;

namespace CueForge;

public partial class LibraryFiltersWindow : Window
{
    private readonly LibraryFilterCriteria _originalCriteria;
    private readonly Dictionary<LibraryFacet, CheckBox> _facetControls;

    public LibraryFilterCriteria Criteria { get; private set; }

    public LibraryFiltersWindow(LibraryFilterCriteria criteria)
    {
        _originalCriteria = criteria ?? new LibraryFilterCriteria();
        Criteria = _originalCriteria;
        InitializeComponent();

        _facetControls = new Dictionary<LibraryFacet, CheckBox>
        {
            [LibraryFacet.Ready] = ReadyFacet,
            [LibraryFacet.DjVersion] = DjVersionFacet,
            [LibraryFacet.PlaylistProtected] = PlaylistProtectedFacet,
            [LibraryFacet.VerifiedSuggestion] = VerifiedSuggestionFacet,
            [LibraryFacet.Duplicates] = DuplicatesFacet,
            [LibraryFacet.NeedsAttention] = NeedsAttentionFacet,
            [LibraryFacet.Review] = ReviewFacet,
            [LibraryFacet.AiReview] = AiReviewFacet,
            [LibraryFacet.HasErrors] = HasErrorsFacet,
            [LibraryFacet.AudioProblems] = AudioProblemsFacet,
            [LibraryFacet.AudioNotAnalyzed] = AudioNotAnalyzedFacet,
            [LibraryFacet.VolumeNotMeasured] = VolumeNotMeasuredFacet,
            [LibraryFacet.MissingGenre] = MissingGenreFacet,
            [LibraryFacet.MissingArtwork] = MissingArtworkFacet,
            [LibraryFacet.MissingBpm] = MissingBpmFacet,
            [LibraryFacet.MissingCues] = MissingCuesFacet,
            [LibraryFacet.CleanupPending] = CleanupPendingFacet
        };

        Populate(_originalCriteria);
        Loaded += (_, _) => MinimumBpmTextBox.Focus();
    }

    private void Populate(LibraryFilterCriteria criteria)
    {
        MinimumBpmTextBox.Text = FormatNumber(criteria.MinimumBpm);
        MaximumBpmTextBox.Text = FormatNumber(criteria.MaximumBpm);
        MinimumEnergyTextBox.Text = criteria.MinimumEnergy?.ToString(CultureInfo.CurrentCulture) ?? "";
        MaximumEnergyTextBox.Text = criteria.MaximumEnergy?.ToString(CultureInfo.CurrentCulture) ?? "";
        GenreTextBox.Text = criteria.Genre ?? "";
        KeyTextBox.Text = criteria.Key ?? "";
        FormatTextBox.Text = criteria.Format ?? "";
        FolderTextBox.Text = criteria.Folder ?? "";
        var facets = criteria.Facets ?? [];
        foreach (var (facet, control) in _facetControls)
            control.IsChecked = facets.Contains(facet);
        ValidationText.Text = "";
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => Populate(new LibraryFilterCriteria { Search = _originalCriteria.Search });

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Criteria = _originalCriteria;
        DialogResult = false;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (!TryCreateCriteria(out var criteria, out var error))
        {
            ValidationText.Text = error;
            return;
        }

        Criteria = criteria;
        DialogResult = true;
    }

    private bool TryCreateCriteria(out LibraryFilterCriteria criteria, out string error)
    {
        criteria = _originalCriteria;
        error = "";

        if (!TryReadDouble(MinimumBpmTextBox, "O BPM mínimo", out var minimumBpm, out error) ||
            !TryReadDouble(MaximumBpmTextBox, "O BPM máximo", out var maximumBpm, out error) ||
            !TryReadEnergy(MinimumEnergyTextBox, "A energia mínima", out var minimumEnergy, out error) ||
            !TryReadEnergy(MaximumEnergyTextBox, "A energia máxima", out var maximumEnergy, out error))
            return false;

        if (minimumBpm is <= 0 or > 500 || maximumBpm is <= 0 or > 500)
        {
            error = "Use um valor de BPM maior que zero e até 500.";
            return false;
        }
        if (minimumBpm is not null && maximumBpm is not null && minimumBpm > maximumBpm)
        {
            error = "O BPM mínimo não pode ser maior que o máximo.";
            return false;
        }
        if (minimumEnergy is not null && maximumEnergy is not null && minimumEnergy > maximumEnergy)
        {
            error = "A energia mínima não pode ser maior que a máxima.";
            return false;
        }

        criteria = new LibraryFilterCriteria
        {
            Search = _originalCriteria.Search,
            MinimumBpm = minimumBpm,
            MaximumBpm = maximumBpm,
            MinimumEnergy = minimumEnergy,
            MaximumEnergy = maximumEnergy,
            Genre = GenreTextBox.Text.Trim(),
            Key = KeyTextBox.Text.Trim(),
            Format = FormatTextBox.Text.Trim(),
            Folder = FolderTextBox.Text.Trim(),
            Facets = _facetControls.Where(pair => pair.Value.IsChecked == true).Select(pair => pair.Key).ToArray()
        };
        return true;
    }

    private static bool TryReadDouble(TextBox textBox, string label, out double? value, out string error)
    {
        value = null;
        error = "";
        var input = textBox.Text.Trim();
        if (string.IsNullOrEmpty(input)) return true;
        if (!double.TryParse(input, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.CurrentCulture, out var parsed) &&
            !double.TryParse(input.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out parsed))
        {
            error = $"{label} deve ser um número. Vírgula e ponto são aceitos.";
            textBox.Focus();
            return false;
        }
        if (parsed < 0)
        {
            error = $"{label} não pode ser negativo.";
            textBox.Focus();
            return false;
        }
        value = parsed;
        return true;
    }

    private static bool TryReadEnergy(TextBox textBox, string label, out int? value, out string error)
    {
        value = null;
        error = "";
        var input = textBox.Text.Trim();
        if (string.IsNullOrEmpty(input)) return true;
        if (!int.TryParse(input, NumberStyles.Integer, CultureInfo.CurrentCulture, out var parsed) || parsed is < 1 or > 10)
        {
            error = $"{label} deve ser um número inteiro de 1 a 10.";
            textBox.Focus();
            return false;
        }
        value = parsed;
        return true;
    }

    private static string FormatNumber(double? value) => value?.ToString("0.##", CultureInfo.CurrentCulture) ?? "";
}
