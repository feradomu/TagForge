using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace CueForge.Models;

public enum MetadataField { Artist, Title, Album, AlbumArtist, Genre, Comment, CustomTags, Year, TrackNumber, Isrc, RecordingId, ReleaseId }
public enum DecisionRisk { Low, Medium, High, Critical }
public enum DecisionPermission { Abstain, Review, ApplyIndividual, SafeForBatch, Blocked }
public enum EvidenceFamily { LocalMemory, Text, Context, AcousticIdentity, Catalog, NeuralAudio }

public sealed record DecisionEvidence(EvidenceFamily Family, string Source, double Measurement, string Explanation);

public sealed class FieldDecision : INotifyPropertyChanged
{
    private bool _isSelected;
    public required MetadataField Field { get; init; }
    public string CurrentValue { get; init; } = "";
    public string ProposedValue { get; init; } = "";
    public double Confidence { get; init; }
    public DecisionRisk Risk { get; init; }
    public DecisionPermission Permission { get; init; }
    public bool HasConflict { get; init; }
    public string Reason { get; init; } = "";
    public IReadOnlyList<DecisionEvidence> Evidence { get; init; } = [];
    public bool IsSelected { get => _isSelected; set { if (_isSelected == value) return; _isSelected = value; OnPropertyChanged(); } }
    public string FieldLabel => Field switch
    {
        MetadataField.Artist => "Artista", MetadataField.Title => "Título", MetadataField.Album => "Álbum",
        MetadataField.AlbumArtist => "Artista do álbum", MetadataField.Genre => "Gênero", MetadataField.Year => "Ano",
        MetadataField.Comment => "Comentário", MetadataField.CustomTags => "Remixer e versão",
        MetadataField.TrackNumber => "Faixa", MetadataField.Isrc => "ISRC", MetadataField.RecordingId => "Recording ID",
        MetadataField.ReleaseId => "Release ID", _ => Field.ToString()
    };
    public string PermissionLabel => Permission switch
    {
        DecisionPermission.SafeForBatch => "Seguro para lote", DecisionPermission.ApplyIndividual => "Aplicação individual",
        DecisionPermission.Review => "Revisar", DecisionPermission.Blocked => "Bloqueado", _ => "Sem sugestão"
    };
    public bool CanSelect => Permission is not DecisionPermission.Blocked and not DecisionPermission.Abstain;
    public string Summary => $"{CurrentValue.DefaultIfBlank("(vazio)")} → {ProposedValue.DefaultIfBlank("(vazio)")}";
    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

internal static class DecisionTextExtensions
{
    public static string DefaultIfBlank(this string value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;
}
