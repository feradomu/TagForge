using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;

namespace CueForge.Models;

public sealed class TrackItem : INotifyPropertyChanged
{
    private bool _isChecked = true;
    private string _artist = "";
    private string _title = "";
    private string _album = "";
    private string _albumArtist = "";
    private string _genre = "";
    private string _comment = "";
    private string _isrc = "";
    private string _musicBrainzRecordingId = "";
    private string _musicBrainzReleaseId = "";
    private string _key = "";
    private int _year;
    private int _trackNumber;
    private double _bpm;
    private double _energy;
    private string _status = "Pronto";
    private double _confidence;
    private MetadataCandidate? _suggestion;
    private BitmapImage? _artwork;
    private int _duplicateGroupId;
    private string _duplicateKind = "";
    private double _duplicateConfidence;
    private bool _isRecommendedKeeper;
    private bool _isCleanupProtected;
    private int _djPlaylistReferenceCount;
    private bool _isMarkedForDeletion;
    private string _duplicateConfidenceLabel = "";
    private string _duplicateReason = "";
    private string _duplicateSafetyLabel = "";
    private string _duplicateDecisionGuidance = "";
    private double _duplicateQualityScore;
    private int _rating;
    private string _grouping = "";
    private string _label = "";
    private string _mood = "";
    private string _customTags = "";
    private string _newFileNamePreview = "";
    private string _analysisSource = "Ainda não analisada";
    private double _beatGridOffset;
    private double _loopStartSeconds = -1;
    private double _loopEndSeconds = -1;
    private GridDecision _gridDecision = GridDecision.Review;
    private double _gridJuryConfidence;
    private double _structureConfidence;
    private string _structureSummary = "StructEngine ainda não analisado";
    private double? _loudnessLufs;
    private double? _replayGainDb;
    private double? _truePeakDb;
    private bool _replayGainApplied;
    private string _versionClassification = "Sem análise de versão DJ";
    private double _versionConfidence;
    private string _versionEvidence = "";
    private string _familyId = "";
    private string _familyRole = "";
    private string _familyEvidence = "";
    private TextResolution? _textResolution;
    private string _audioQualityState = "Não analisado";
    private string _audioQualitySummary = "Qualidade ainda não analisada";
    private int _intelligenceClusterId;
    private string _intelligenceClusterSummary = "Organização sonora ainda não analisada";
    private string _smartCratesSummary = "Smart crates ainda não calculadas";
    private string _similarTracksSummary = "Faixas similares ainda não calculadas";

    public TrackItem() => CuePoints.CollectionChanged += (_, _) =>
    {
        OnPropertyChanged(nameof(CueSummary));
        OnPropertyChanged(nameof(DuplicateQualitySummary));
    };

    public required string FilePath { get; init; }
    public string FileName => Path.GetFileName(FilePath);
    public string Folder => Path.GetDirectoryName(FilePath) ?? "";
    public string Format { get; set; } = "";
    public TimeSpan Duration { get; set; }
    public int Bitrate { get; set; }
    public long FileSize { get; set; }
    public DateTime LastModified { get; set; }
    public TagSnapshot Original { get; set; } = new();

    public bool IsChecked { get => _isChecked; set { if (Set(ref _isChecked, value)) OnPropertyChanged(nameof(DuplicateAction)); } }
    public string Artist { get => _artist; set => Set(ref _artist, value); }
    public string Title { get => _title; set => Set(ref _title, value); }
    public string Album { get => _album; set => Set(ref _album, value); }
    public string AlbumArtist { get => _albumArtist; set => Set(ref _albumArtist, value); }
    public string Genre { get => _genre; set => Set(ref _genre, value); }
    public string Comment { get => _comment; set => Set(ref _comment, value); }
    public string Isrc { get => _isrc; set => Set(ref _isrc, value); }
    public string MusicBrainzRecordingId { get => _musicBrainzRecordingId; set => Set(ref _musicBrainzRecordingId, value); }
    public string MusicBrainzReleaseId { get => _musicBrainzReleaseId; set => Set(ref _musicBrainzReleaseId, value); }
    public string Key { get => _key; set { if (Set(ref _key, value)) OnPropertyChanged(nameof(KeyCode)); } }
    public int Year { get => _year; set => Set(ref _year, value); }
    public int TrackNumber { get => _trackNumber; set => Set(ref _trackNumber, value); }
    public double Bpm { get => _bpm; set => Set(ref _bpm, value); }
    public double Energy
    {
        get => _energy;
        set
        {
            if (!Set(ref _energy, value)) return;
            OnPropertyChanged(nameof(EnergyLevel));
            OnPropertyChanged(nameof(EnergyText));
        }
    }
    public int EnergyLevel
    {
        get => Energy <= 0 ? 0 : Math.Clamp((int)Math.Round(Energy * 10, MidpointRounding.AwayFromZero), 1, 10);
        set
        {
            Energy = Math.Clamp(value, 0, 10) / 10d;
            OnPropertyChanged();
        }
    }
    public string Status { get => _status; set => Set(ref _status, value); }
    public double Confidence { get => _confidence; set => Set(ref _confidence, value); }
    public MetadataCandidate? Suggestion { get => _suggestion; set { if (Set(ref _suggestion, value)) OnPropertyChanged(nameof(HasSuggestion)); } }
    public bool HasSuggestion => Suggestion is not null;
    public ObservableCollection<MetadataCandidate> Suggestions { get; } = [];
    public ObservableCollection<FieldDecision> FieldDecisions { get; } = [];
    public bool HasFieldDecisions => FieldDecisions.Count > 0;
    public BitmapImage? Artwork { get => _artwork; set => Set(ref _artwork, value); }
    public bool? HasEmbeddedArtwork { get; set; }
    // Caminho temporário de uma capa escolhida pelo DJ. A imagem só é incorporada
    // ao arquivo no passo explícito "Gravar" e nunca é persistida na sessão.
    public string PendingArtworkPath { get; set; } = "";
    // Marcador transitório: ativado somente pela limpeza explícita em lote.
    // Não é uma tag e nunca é salvo na memória da biblioteca.
    public bool RemovePromotionalMetadata { get; set; }
    public int DuplicateGroupId { get => _duplicateGroupId; set { if (Set(ref _duplicateGroupId, value)) { OnPropertyChanged(nameof(IsDuplicate)); OnPropertyChanged(nameof(DuplicateSummary)); } } }
    public string DuplicateKind { get => _duplicateKind; set { if (Set(ref _duplicateKind, value)) OnPropertyChanged(nameof(DuplicateSummary)); } }
    public double DuplicateConfidence { get => _duplicateConfidence; set { if (Set(ref _duplicateConfidence, value)) OnPropertyChanged(nameof(DuplicateSummary)); } }
    public bool IsRecommendedKeeper { get => _isRecommendedKeeper; set { if (Set(ref _isRecommendedKeeper, value)) { OnPropertyChanged(nameof(DuplicateSummary)); OnPropertyChanged(nameof(DuplicateAction)); OnPropertyChanged(nameof(CanMarkForDeletion)); } } }
    public bool IsCleanupProtected { get => _isCleanupProtected; set { if (Set(ref _isCleanupProtected, value)) { OnPropertyChanged(nameof(DuplicateAction)); OnPropertyChanged(nameof(CanMarkForDeletion)); } } }
    public int DjPlaylistReferenceCount { get => _djPlaylistReferenceCount; set { if (Set(ref _djPlaylistReferenceCount, Math.Max(0, value))) { OnPropertyChanged(nameof(IsDjPlaylistReferenced)); OnPropertyChanged(nameof(DuplicateAction)); OnPropertyChanged(nameof(DuplicateQualitySummary)); } } }
    public bool IsDjPlaylistReferenced => DjPlaylistReferenceCount > 0;
    public bool IsMarkedForDeletion { get => _isMarkedForDeletion; set { if (Set(ref _isMarkedForDeletion, value)) OnPropertyChanged(nameof(DuplicateAction)); } }
    public double DuplicateQualityScore { get => _duplicateQualityScore; set { if (Set(ref _duplicateQualityScore, value)) OnPropertyChanged(nameof(DuplicateQualitySummary)); } }
    public double AudioAuthenticityAdjustment { get; set; }
    public string AudioAuthenticityReason { get; set; } = "Não analisado";
    public string DuplicateConfidenceLabel { get => _duplicateConfidenceLabel; set { if (Set(ref _duplicateConfidenceLabel, value)) OnPropertyChanged(nameof(DuplicateSummary)); } }
    public string DuplicateReason { get => _duplicateReason; set { if (Set(ref _duplicateReason, value)) OnPropertyChanged(nameof(DuplicateSummary)); } }
    public string DuplicateSafetyLabel { get => _duplicateSafetyLabel; set { if (Set(ref _duplicateSafetyLabel, value)) OnPropertyChanged(nameof(DuplicateSummary)); } }
    public string DuplicateDecisionGuidance { get => _duplicateDecisionGuidance; set { if (Set(ref _duplicateDecisionGuidance, value)) OnPropertyChanged(nameof(DuplicateSummary)); } }
    public int Rating { get => _rating; set => Set(ref _rating, Math.Clamp(value, 0, 5)); }
    public string Grouping { get => _grouping; set => Set(ref _grouping, value); }
    public string Label { get => _label; set => Set(ref _label, value); }
    public string Mood { get => _mood; set => Set(ref _mood, value); }
    public string CustomTags { get => _customTags; set => Set(ref _customTags, value); }
    public string NewFileNamePreview { get => _newFileNamePreview; set => Set(ref _newFileNamePreview, value); }
    public string AnalysisSource { get => _analysisSource; set => Set(ref _analysisSource, value); }
    public string AudioQualityState { get => _audioQualityState; set { if (Set(ref _audioQualityState, value)) OnPropertyChanged(nameof(DuplicateQualitySummary)); } }
    public string AudioQualitySummary { get => _audioQualitySummary; set { if (Set(ref _audioQualitySummary, value)) OnPropertyChanged(nameof(DuplicateQualitySummary)); } }
    public int IntelligenceClusterId { get => _intelligenceClusterId; set => Set(ref _intelligenceClusterId, Math.Max(0, value)); }
    public string IntelligenceClusterSummary { get => _intelligenceClusterSummary; set => Set(ref _intelligenceClusterSummary, value); }
    public string SmartCratesSummary { get => _smartCratesSummary; set => Set(ref _smartCratesSummary, value); }
    public string SimilarTracksSummary { get => _similarTracksSummary; set => Set(ref _similarTracksSummary, value); }
    public double BeatGridOffset { get => _beatGridOffset; set => Set(ref _beatGridOffset, Math.Max(0, value)); }
    public double LoopStartSeconds { get => _loopStartSeconds; set { if (Set(ref _loopStartSeconds, value)) OnPropertyChanged(nameof(LoopSummary)); } }
    public double LoopEndSeconds { get => _loopEndSeconds; set { if (Set(ref _loopEndSeconds, value)) OnPropertyChanged(nameof(LoopSummary)); } }
    public GridDecision GridDecision { get => _gridDecision; set => Set(ref _gridDecision, value); }
    public double GridJuryConfidence { get => _gridJuryConfidence; set => Set(ref _gridJuryConfidence, Math.Clamp(value, 0, 100)); }
    public double StructureConfidence { get => _structureConfidence; set => Set(ref _structureConfidence, Math.Clamp(value, 0, 100)); }
    public string StructureSummary { get => _structureSummary; set => Set(ref _structureSummary, value); }
    public double? LoudnessLufs { get => _loudnessLufs; set { if (Set(ref _loudnessLufs, value)) OnPropertyChanged(nameof(LoudnessSummary)); } }
    public double? ReplayGainDb { get => _replayGainDb; set { if (Set(ref _replayGainDb, value)) OnPropertyChanged(nameof(LoudnessSummary)); } }
    public double? TruePeakDb { get => _truePeakDb; set { if (Set(ref _truePeakDb, value)) OnPropertyChanged(nameof(LoudnessSummary)); } }
    public bool ReplayGainApplied { get => _replayGainApplied; set { if (Set(ref _replayGainApplied, value)) OnPropertyChanged(nameof(LoudnessSummary)); } }
    public string VersionClassification { get => _versionClassification; set { if (Set(ref _versionClassification, value)) OnPropertyChanged(nameof(VersionAssessmentSummary)); } }
    public double VersionConfidence { get => _versionConfidence; set { if (Set(ref _versionConfidence, Math.Clamp(value, 0, 100))) OnPropertyChanged(nameof(VersionAssessmentSummary)); } }
    public string VersionEvidence { get => _versionEvidence; set => Set(ref _versionEvidence, value); }
    public string VersionAssessmentSummary => VersionConfidence <= 0 ? VersionClassification : $"{VersionClassification} · {VersionConfidence:0}%";
    public string FamilyId { get => _familyId; set { if (Set(ref _familyId, value)) OnPropertyChanged(nameof(FamilySummary)); } }
    public string FamilyRole { get => _familyRole; set { if (Set(ref _familyRole, value)) OnPropertyChanged(nameof(FamilySummary)); } }
    public string FamilyEvidence { get => _familyEvidence; set => Set(ref _familyEvidence, value); }
    public string FamilySummary => string.IsNullOrWhiteSpace(FamilyId) ? "Família ainda não detectada" : $"{FamilyId} · {FamilyRole}";
    public TextResolution? TextResolution { get => _textResolution; set { if (Set(ref _textResolution, value)) { OnPropertyChanged(nameof(HasTextResolution)); OnPropertyChanged(nameof(TextResolutionSummary)); } } }
    public bool HasTextResolution => TextResolution?.RequiresReview == true;
    public string TextResolutionSummary => TextResolution is null ? "Nenhuma sugestão textual pendente."
        : $"{TextResolution.Role}: {TextResolution.Input} → {TextResolution.Canonical} · similaridade textual {TextResolution.TextSimilarity:0.0}% · margem {TextResolution.Margin:0.0} · {TextResolution.Evidence}";
    public string LoudnessSummary => LoudnessLufs is null
        ? "Volume ainda não analisado"
        : $"{LoudnessLufs:0.00} LUFS · ganho {ReplayGainDb:+0.00;-0.00;0.00} dB · pico {TruePeakDb:0.00} dBTP" +
          (ReplayGainApplied ? " · ReplayGain aplicado" : " · somente análise");
    public bool HasLoop => LoopStartSeconds >= 0 && LoopEndSeconds > LoopStartSeconds;
    public string LoopSummary => HasLoop
        ? $"Loop {TimeSpan.FromSeconds(LoopStartSeconds):m\\:ss\\.fff} – {TimeSpan.FromSeconds(LoopEndSeconds):m\\:ss\\.fff}"
        : "Loop desativado";
    public ObservableCollection<CuePoint> CuePoints { get; } = [];
    public List<double> BeatTimes { get; set; } = [];
    public List<double> DownbeatTimes { get; set; } = [];
    public string CueSummary => CuePoints.Count == 0 ? "Sem cues" : $"{CuePoints.Count} cues";
    // Micro-opt: scan manual sem Split+FirstOrDefault (alocava array + enumerador por célula do grid a 60fps).
    public string KeyCode
    {
        get
        {
            var key = Key;
            if (string.IsNullOrEmpty(key)) return "—";
            var span = key.AsSpan();
            var start = 0;
            while (start < span.Length && (span[start] == ' ' || span[start] == '·')) start++;
            if (start >= span.Length) return "—";
            var end = start;
            while (end < span.Length && span[end] != ' ' && span[end] != '·') end++;
            return span.Slice(start, end - start).ToString();
        }
    }
    public bool IsDuplicate => DuplicateGroupId > 0;
    public string DuplicateSummary => !IsDuplicate ? "Esta faixa não pertence a um grupo de duplicatas."
        : $"Grupo {DuplicateGroupId} · {DuplicateSafetyLabel}\n{DuplicateKind} · {DuplicateConfidence:0}%" +
          (IsRecommendedKeeper ? "\nRecomendada para manter. " : "\nCandidata para conferência. ") + DuplicateReason +
          (string.IsNullOrWhiteSpace(DuplicateDecisionGuidance) ? "" : $"\n{DuplicateDecisionGuidance}");
    public string DuplicateAction => !IsDuplicate ? "—" : IsCleanupProtected ? "PROTEGIDA" : IsRecommendedKeeper ? "MANTER" : IsMarkedForDeletion ? "QUARENTENA"
        : DuplicateSafetyLabel.StartsWith("VERSÃO DJ", StringComparison.OrdinalIgnoreCase) ? "VERSÃO DJ" : "REVISAR";
    public bool CanMarkForDeletion => IsDuplicate && !IsRecommendedKeeper && !IsCleanupProtected;
    public string DuplicateQualitySummary
    {
        get
        {
            var signals = new List<string> { $"Score {DuplicateQualityScore:0}" };
            if (IsDjPlaylistReferenced) signals.Add($"playlist x{DjPlaylistReferenceCount}");
            if (CuePoints.Count > 0) signals.Add($"{CuePoints.Count} cues");
            if (BeatTimes.Count > 0) signals.Add("grid");
            var quality = DuplicateAudioQualitySignal;
            if (quality.Length > 0) signals.Add(quality);
            signals.Add($"{Format.ToUpperInvariant()} {Bitrate} kbps");
            signals.Add(FormatSize(FileSize));
            signals.Add(LastModified.ToString("dd/MM/yyyy"));
            return string.Join(" · ", signals);
        }
    }
    public string DurationText => Duration <= TimeSpan.Zero ? "—" : Duration.ToString(Duration.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
    public string TechnicalText => $"{Format.ToUpperInvariant()}  •  {Bitrate} kbps  •  {FormatSize(FileSize)}";
    public string EnergyText => Energy > 0 ? $"Nível {EnergyLevel}/10" : "—";

    private string DuplicateAudioQualitySignal
    {
        get
        {
            var state = AudioQualityState ?? "";
            if (state.Equals("Saudável", StringComparison.OrdinalIgnoreCase) ||
                state.Equals(nameof(Models.AudioQualityState.Healthy), StringComparison.OrdinalIgnoreCase))
                return "áudio saudável";
            if (state.Equals("Problema confirmado", StringComparison.OrdinalIgnoreCase) ||
                state.Equals(nameof(Models.AudioQualityState.ConfirmedProblem), StringComparison.OrdinalIgnoreCase))
                return ShortAudioIssue("problema de áudio");
            if (state.Equals("Atenção", StringComparison.OrdinalIgnoreCase) ||
                state.Equals(nameof(Models.AudioQualityState.Attention), StringComparison.OrdinalIgnoreCase))
                return ShortAudioIssue("atenção no áudio");
            if (state.Equals("Não foi possível avaliar", StringComparison.OrdinalIgnoreCase) ||
                state.Equals(nameof(Models.AudioQualityState.UnableToEvaluate), StringComparison.OrdinalIgnoreCase))
                return "áudio não avaliado";
            return "";
        }
    }

    private string ShortAudioIssue(string fallback)
    {
        var summary = AudioQualitySummary ?? "";
        if (summary.Contains("Clipping", StringComparison.OrdinalIgnoreCase)) return "clipping";
        if (summary.Contains("canal", StringComparison.OrdinalIgnoreCase)) return "canal ruim";
        if (summary.Contains("Silêncio", StringComparison.OrdinalIgnoreCase)) return "silêncio alto";
        if (summary.Contains("DC offset", StringComparison.OrdinalIgnoreCase)) return "DC offset";
        if (summary.Contains("Dinâmica muito comprimida", StringComparison.OrdinalIgnoreCase)) return "dinâmica baixa";
        return fallback;
    }

    public void ApplySuggestion(bool safeOnly = false)
    {
        if (Suggestion is null) return;
        if (FieldDecisions.Count > 0)
        {
            foreach (var decision in FieldDecisions.Where(value => value.IsSelected &&
                         value.Permission is not DecisionPermission.Blocked and not DecisionPermission.Abstain &&
                         (!safeOnly || value.Permission == DecisionPermission.SafeForBatch)))
                ApplyFieldDecision(decision);
            Confidence = Suggestion.Confidence;
            Status = safeOnly ? "Campos seguros aplicados — aguardando gravação" : "Sugestão por campo aplicada — aguardando gravação";
            return;
        }
        if (!string.IsNullOrWhiteSpace(Suggestion.Artist)) Artist = CueForge.Services.CreditDeduplication.Names(Suggestion.Artist);
        if (!string.IsNullOrWhiteSpace(Suggestion.Title)) Title = CueForge.Services.CreditDeduplication.Title(Suggestion.Title);
        if (!string.IsNullOrWhiteSpace(Suggestion.Album)) Album = Suggestion.Album;
        if (!string.IsNullOrWhiteSpace(Suggestion.AlbumArtist)) AlbumArtist = Suggestion.AlbumArtist;
        if (!string.IsNullOrWhiteSpace(Suggestion.Genre)) Genre = Suggestion.Genre;
        if (!string.IsNullOrWhiteSpace(Suggestion.Comment)) Comment = Suggestion.Comment;
        if (!string.IsNullOrWhiteSpace(Suggestion.CustomTags)) CustomTags = Suggestion.CustomTags;
        if (!string.IsNullOrWhiteSpace(Suggestion.Isrc)) Isrc = Suggestion.Isrc;
        if (!string.IsNullOrWhiteSpace(Suggestion.RecordingId)) MusicBrainzRecordingId = Suggestion.RecordingId;
        if (!string.IsNullOrWhiteSpace(Suggestion.ReleaseId)) MusicBrainzReleaseId = Suggestion.ReleaseId;
        if (Suggestion.Year > 0) Year = Suggestion.Year;
        if (Suggestion.TrackNumber > 0) TrackNumber = Suggestion.TrackNumber;
        Confidence = Suggestion.Confidence;
        Status = safeOnly ? "Campos seguros aplicados — aguardando gravação" : "Sugestão aplicada — aguardando gravação";
    }

    public void SetSuggestions(IEnumerable<MetadataCandidate> candidates)
    {
        Suggestions.Clear();
        foreach (var candidate in candidates) Suggestions.Add(candidate);
        Suggestion = Suggestions.FirstOrDefault();
    }

    public void SetFieldDecisions(IEnumerable<FieldDecision> decisions)
    {
        FieldDecisions.Clear();
        foreach (var decision in decisions) FieldDecisions.Add(decision);
        OnPropertyChanged(nameof(HasFieldDecisions));
    }

    private void ApplyFieldDecision(FieldDecision decision)
    {
        switch (decision.Field)
        {
            case MetadataField.Artist: Artist = decision.ProposedValue; break;
            case MetadataField.Title: Title = decision.ProposedValue; break;
            case MetadataField.Album: Album = decision.ProposedValue; break;
            case MetadataField.AlbumArtist: AlbumArtist = decision.ProposedValue; break;
            case MetadataField.Genre: Genre = decision.ProposedValue; break;
            case MetadataField.Comment: Comment = decision.ProposedValue; break;
            case MetadataField.CustomTags: CustomTags = decision.ProposedValue; break;
            case MetadataField.Year when int.TryParse(decision.ProposedValue, out var year): Year = year; break;
            case MetadataField.TrackNumber when int.TryParse(decision.ProposedValue, out var number): TrackNumber = number; break;
            case MetadataField.Isrc: Isrc = decision.ProposedValue; break;
            case MetadataField.RecordingId: MusicBrainzRecordingId = decision.ProposedValue; break;
            case MetadataField.ReleaseId: MusicBrainzReleaseId = decision.ProposedValue; break;
        }
    }

    public TagSnapshot Snapshot() => new()
    {
        Artist = Artist, Title = Title, Album = Album, AlbumArtist = AlbumArtist,
        Genre = Genre, Comment = Comment, Isrc = Isrc, MusicBrainzRecordingId = MusicBrainzRecordingId,
        MusicBrainzReleaseId = MusicBrainzReleaseId, Year = Year, TrackNumber = TrackNumber,
        Bpm = Bpm, Key = Key, Energy = Energy, Rating = Rating, Grouping = Grouping,
        Label = Label, Mood = Mood, CustomTags = CustomTags
    };

    public void Restore(TagSnapshot value)
    {
        Artist = value.Artist; Title = value.Title; Album = value.Album;
        AlbumArtist = value.AlbumArtist; Genre = value.Genre; Comment = value.Comment;
        Isrc = value.Isrc; MusicBrainzRecordingId = value.MusicBrainzRecordingId; MusicBrainzReleaseId = value.MusicBrainzReleaseId;
        Year = value.Year; TrackNumber = value.TrackNumber; Bpm = value.Bpm;
        Key = value.Key; Energy = value.Energy; Rating = value.Rating; Grouping = value.Grouping;
        Label = value.Label; Mood = value.Mood; CustomTags = value.CustomTags;
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1_073_741_824 => $"{bytes / 1_073_741_824d:0.0} GB",
        >= 1_048_576 => $"{bytes / 1_048_576d:0.0} MB",
        _ => $"{bytes / 1024d:0} KB"
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class TagSnapshot
{
    public string Artist { get; set; } = "";
    public string Title { get; set; } = "";
    public string Album { get; set; } = "";
    public string AlbumArtist { get; set; } = "";
    public string Genre { get; set; } = "";
    public string Comment { get; set; } = "";
    public string Isrc { get; set; } = "";
    public string MusicBrainzRecordingId { get; set; } = "";
    public string MusicBrainzReleaseId { get; set; } = "";
    public int Year { get; set; }
    public int TrackNumber { get; set; }
    public double Bpm { get; set; }
    public string Key { get; set; } = "";
    public double Energy { get; set; }
    public int Rating { get; set; }
    public string Grouping { get; set; } = "";
    public string Label { get; set; } = "";
    public string Mood { get; set; } = "";
    public string CustomTags { get; set; } = "";
}
