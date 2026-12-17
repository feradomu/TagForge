using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using CueForge.Models;
using CueForge.Services;

namespace CueForge;

public partial class EnrichmentWindow : Window
{
    public sealed class Worker : INotifyPropertyChanged
    {
        public string Name { get; init; } = "";
        public bool Enabled { get; init; }
        private string _status = "Pronto", _progress = "", _color = "#B0B0B0";
        public string Status { get => _status; set { _status = value; Changed(nameof(Status)); } }
        public string Progress { get => _progress; set { _progress = value; Changed(nameof(Progress)); } }
        public string Color { get => _color; set { _color = value; Changed(nameof(Color)); } }
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
    }
    public sealed record Result(string File, string Source, string Artist, string Title, string Detail)
    {
        public TrackItem? Track { get; init; }
        public MetadataCandidate? Candidate { get; init; }
    }
    public ObservableCollection<FieldDecision> Decisions { get; } = [];
    private readonly EnrichmentProposalService _proposals = new();
    private readonly EnrichmentCheckpointService _checkpoints = new();
    private readonly NvidiaNimTagReviewService _nim = new();
    private readonly UnofficialMusicSearchService _publicSearch = new();
    private readonly string _nimKey, _model;
    private bool _refreshAll;
    private readonly Dictionary<string, TrackItem> _targets;
    private readonly CancellationTokenSource _lifetime = new();
    public ObservableCollection<Worker> Workers { get; } = [];
    public ObservableCollection<Result> Results { get; } = [];
    private readonly List<(string File, string Artist, string Title)> _tracks;
    private readonly string _contact, _discogsToken;
    private CancellationTokenSource? _cancel;
    private TaskCompletionSource<bool>? _resume;
    private bool _running;

    public EnrichmentWindow(IEnumerable<TrackItem> tracks, AppSettings settings)
    {
        InitializeComponent();
        _model = settings.NvidiaNimModel;
        _contact = settings.MusicBrainzContact;
        _discogsToken = settings.DiscogsToken;
        try { _nimKey = new SecureApiKeyStore().LoadNvidiaNimKey(); }
        catch { _nimKey = ""; }
        var parser = new BatchFilenameParser();
        _targets = tracks.DistinctBy(t => t.FilePath, StringComparer.OrdinalIgnoreCase).ToDictionary(t => t.FilePath, StringComparer.OrdinalIgnoreCase);
        _tracks = _targets.Values.Select(t => { var p = parser.ParsePath(t.FilePath); var title = string.IsNullOrWhiteSpace(t.Title) ? p.LookupTitle : parser.ParsePath($"{t.Artist} - {t.Title}.mp3").LookupTitle; return (t.FilePath, string.IsNullOrWhiteSpace(t.Artist) ? p.Artist : t.Artist, title); }).ToList();
        Workers.Add(new() { Name = "SoundCloud", Enabled = true });
        Workers.Add(new() { Name = "MusicBrainz", Enabled = true });
        Workers.Add(new() { Name = "Apple / iTunes", Enabled = settings.UseAppleCatalog });
        Workers.Add(new() { Name = "Deezer", Enabled = settings.UseDeezerCatalog });
        Workers.Add(new() { Name = "Discogs", Enabled = settings.UseDiscogsCatalog && !string.IsNullOrWhiteSpace(_discogsToken) });
        Workers.Add(new() { Name = "YouTube", Enabled = true });
        Workers.Add(new() { Name = "NVIDIA NIM", Enabled = !string.IsNullOrWhiteSpace(_nimKey) });
        UseNim.IsEnabled = NIMButton.IsEnabled = !string.IsNullOrWhiteSpace(_nimKey);
        foreach (var worker in Workers.Where(w => !w.Enabled)) worker.Status = "Desativado / configurar conexão";
        DataContext = this;
        ScopeText.Text = $"{_tracks.Count:N0} faixas · prévia antes da gravação";
        Closing += (_, _) => { _lifetime.Cancel(); _cancel?.Cancel(); _resume?.TrySetResult(true); };
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_running) return;
        _running = true;
        _refreshAll = RefreshAll.IsChecked == true;
        RefreshAll.IsEnabled = false;
        StartButton.IsEnabled = false; PauseButton.IsEnabled = StopButton.IsEnabled = true;
        Results.Clear();
        using var cancellation = new CancellationTokenSource();
        _cancel = cancellation;
        try
        {
            var workers = Workers.Where(w => w.Enabled && w.Name != "NVIDIA NIM").ToArray();
            var token = cancellation.Token;
            await Task.WhenAll(workers.Select(w => RunAsync(w, token, _tracks)));
            token.ThrowIfCancellationRequested();
            var research = new MusicResearchService();
            var hits = Results.Where(r => r.Candidate != null).ToLookup(r => r.File);
            var attempts = _tracks.ToDictionary(q => q.File, _ => new HashSet<(string Artist, string Title)>());
            var pending = new HashSet<TrackItem>();
            var summaries = new List<Result>();
            ResearchDecision Evaluate((string File, string Artist, string Title) q) =>
                research.Evaluate(_targets[q.File], q.Artist, q.Title,
                    hits[q.File].Select(r => new ResearchHit(r.Source, r.Candidate!)), attempts[q.File]);

            for (var round = 1; round <= 2; round++)
            {
                var processed = 0;
                var retry = new List<(string File, string Artist, string Title)>();
                foreach (var q in _tracks)
                {
                    token.ThrowIfCancellationRequested();
                    var plan = Evaluate(q);
                    if (plan.Title.Length > 0 && attempts[q.File].Add((plan.Artist, plan.Title)))
                        retry.Add((q.File, plan.Artist, plan.Title));
                    if (++processed % 64 == 0)
                        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                }
                if (retry.Count == 0) break;
                ScopeText.Text = $"Rodada {round} · refinando {retry.Count:N0} faixas…";
                var targeted = retry.Where(q => !string.IsNullOrWhiteSpace(q.Artist) &&
                    !string.Equals(q.Artist, _targets[q.File].Artist, StringComparison.OrdinalIgnoreCase)).ToList();
                await Task.WhenAll(workers.Select(w => RunAsync(w, token,
                    w.Name is "YouTube" or "SoundCloud" ? targeted : retry, true)));
                token.ThrowIfCancellationRequested();
                hits = Results.Where(r => r.Candidate != null).ToLookup(r => r.File);
            }
            foreach (var q in _tracks)
            {
                token.ThrowIfCancellationRequested();
                var track = _targets[q.File];
                var decision = Evaluate(q);
                var choice = decision.Choice;
                var previous = track.Suggestion;
                var found = hits[q.File].Select(r => r.Candidate!).ToArray();
                if (found.Length > 0)
                {
                    var combined = track.Suggestions.Concat(found)
                        .DistinctBy(c => (c.Source, c.SourceUrl, c.Artist, c.Title, c.Isrc, c.DurationSeconds)).ToArray();
                    track.SetSuggestions(combined);
                    track.Suggestion = previous;
                }
                if (choice == null) pending.Add(track);
                else if (previous?.IsLocallyConfirmed != true && !track.HasFieldDecisions)
                {
                    var fields = _proposals.Build(track, choice, true)
                        .Where(d => d.Field is MetadataField.Artist or MetadataField.Title).ToArray();
                    if (fields.Any(d => d.CanSelect))
                    {
                        track.Suggestion = choice;
                        track.SetFieldDecisions(fields);
                    }
                }
                var detail = decision.Detail;
                foreach (var query in attempts[q.File])
                    detail += $" · nova busca por {query.Artist} {query.Title}".TrimEnd();
                track.Status = detail;
                summaries.Add(new(q.File, choice == null ? "Revisar" : "Motor local", choice?.Artist ?? track.Artist,
                    choice?.Title ?? track.Title, detail) { Track = track, Candidate = choice });
            }
            var raw = Results.ToArray();
            Results.Clear();
            foreach (var summary in summaries) Results.Add(summary);
            foreach (var row in raw) Results.Add(row);
            var useNim = UseNim.IsChecked == true && UseNim.IsEnabled;
            if (useNim) await ReviewAllWithNIMAsync(cancellation.Token, pending);
            var resultCount = _tracks.Count - pending.Count;
            var aiStatus = useNim ? Workers.Last().Progress : "análise local";
            ScopeText.Text = $"{_tracks.Count:N0} faixas · {resultCount:N0} resultados · {aiStatus} · prévia antes da gravação";
        }
        catch (OperationCanceledException) { ScopeText.Text = "Pesquisa cancelada."; }
        finally { _running = false; _cancel = null; _resume = null; StartButton.IsEnabled = RefreshAll.IsEnabled = true; PauseButton.IsEnabled = StopButton.IsEnabled = false; PauseButton.Content = "Pausar"; }
    }

    private async Task ReviewAllWithNIMAsync(CancellationToken token, HashSet<TrackItem> pending)
    {
        var nim = Workers.First(worker => worker.Name == "NVIDIA NIM");
        var reviewed = 0;
        var abstained = 0;
        var failed = 0;
        var done = 0;
        var byFile = Results.Where(r => r.Candidate != null).ToLookup(r => r.File);
        foreach (var track in pending)
        {
            token.ThrowIfCancellationRequested();
            var candidates = byFile[track.FilePath]
                .Select(result => result.Candidate!).Distinct().GroupBy(c => c.Source).SelectMany(g => g.Select((item, rank) => (item, rank)))
                .OrderBy(x => x.rank).ThenByDescending(x => x.item.Source.Contains("SoundCloud")).Select(x => x.item).Take(16).ToArray();
            if (candidates.Length == 0 || track.Suggestion?.IsLocallyConfirmed == true || track.HasFieldDecisions) abstained++;
            else
            {
                nim.Status = "Comparando candidatos";
                nim.Color = "#9BCB5B";
                try
                {
                    var parsed = new BatchFilenameParser().ParsePath(track.FilePath);
                    var selected = await _nim.SelectCandidateAsync(track, parsed, candidates, _nimKey, _model, token);
                    if (selected is null) { track.Status = "NIM não confirmou uma versão; revise as fontes manualmente"; abstained++; }
                    else
                    {
                        var candidate = candidates[selected.Value];
                        track.Suggestion = candidate;
                        track.SetFieldDecisions(new FieldDecisionEngine().Evaluate(track, candidate));
                        track.Status = $"NIM comparou as fontes e recomendou {candidate.Source}; confira antes de aplicar";
                        Results.Add(new(track.FilePath, "NVIDIA NIM · recomendação", candidate.Artist, candidate.Title,
                            $"Selecionado entre {candidates.Length} candidatos · fonte: {candidate.Source} · {candidate.MatchReason}")
                            { Track = track, Candidate = candidate });
                        reviewed++;
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (System.Net.Http.HttpRequestException ex)
                {
                    nim.Status = ex.Message;
                    nim.Progress = $"{reviewed} recomendações · revisão online interrompida";
                    nim.Color = "#E8B44A";
                    return;
                }
                catch (Exception ex) { track.Status = $"NIM indisponível: {ex.Message}"; failed++; }
            }
            nim.Progress = $"{++done}/{pending.Count} · {reviewed} recomendações · {abstained} abstenções · {failed} falhas";
        }
        nim.Status = failed == 0 ? "Concluído" : "Concluído com falhas";
        nim.Color = failed == 0 ? "#9BCB5B" : "#E8B44A";
    }

    private async Task RunAsync(Worker worker, CancellationToken token, List<(string File, string Artist, string Title)> batch, bool refining = false)
    {
        if (batch.Count == 0) return;
        using var catalog = new CatalogService();
        using var musicBrainz = new MusicBrainzService();
        musicBrainz.SetContact(_contact);
        int done = 0, errors = 0, reused = 0;
        try
        {
            foreach (var track in batch)
            {
                token.ThrowIfCancellationRequested();
                if (_resume is { } pause) { worker.Status = "Pausado"; worker.Color = "#E8B44A"; await pause.Task.WaitAsync(token); }
                worker.Status = "Consultando"; worker.Color = "#9BCB5B";
                string? key = null;
                EnrichmentCheckpoint? checkpoint = null;
                try
                {
                    var target = _targets[track.File];
                    key = _checkpoints.Key(track.File, worker.Name + (refining ? "-refine" : "-v2"), track.Artist, track.Title + "|" + target.Isrc + "|" + target.Title);
                    var cached = _refreshAll ? null : await _checkpoints.LoadAsync(key, token);
                    if (cached is not null)
                    {
                        AddCheckpoint(track.File, worker, cached);
                        if (!string.IsNullOrEmpty(cached.Error)) errors++;
                        worker.Status = "Reutilizando memória";
                        worker.Progress = $"{++done}/{batch.Count} · {++reused} em cache · {errors} falhas";
                        continue;
                    }
                    IReadOnlyList<MetadataCandidate> candidates = [];
                    if (!refining && !string.IsNullOrWhiteSpace(target.Isrc) && worker.Name is "Deezer" or "MusicBrainz")
                    {
                        try
                        {
                            candidates = worker.Name == "Deezer"
                                ? await catalog.LookupDeezerIsrcAsync(target.Isrc, token)
                                : await musicBrainz.LookupIsrcAsync(target.Isrc, token);
                        }
                        catch (System.Net.Http.HttpRequestException) when (!string.IsNullOrWhiteSpace(track.Title)) { }
                    }
                    if (candidates.Count == 0 && !string.IsNullOrWhiteSpace(track.Title))
                        candidates = worker.Name switch
                    {
                        "MusicBrainz" => await musicBrainz.SearchCandidatesAsync(track.Artist, track.Title, refining ? 0 : target.Duration.TotalSeconds, token),
                        "Apple / iTunes" => await catalog.SearchAppleAsync(track.Artist, track.Title, token),
                        "Deezer" => await catalog.SearchDeezerAsync(track.Artist, track.Title, token),
                        "YouTube" or "SoundCloud" when refining => await _publicSearch.QueryAsync(worker.Name, $"{track.Artist} {track.Title}", token),
                        "YouTube" or "SoundCloud" => await _publicSearch.SearchAsync(worker.Name, _targets[track.File], token),
                        _ => await catalog.SearchDiscogsAsync(track.Artist, track.Title, _discogsToken, token)
                    };
                    checkpoint = new(DateTime.UtcNow, candidates.Take(10).ToList(), "");
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex) { errors++; checkpoint = new(DateTime.UtcNow, [], $"Falha: {ex.GetType().Name} · revisar conexão"); }
                if (checkpoint is not null)
                {
                    AddCheckpoint(track.File, worker, checkpoint);
                    if (key is not null)
                    {
                        try { await _checkpoints.SaveAsync(key, checkpoint, token); }
                        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                        catch (Exception) { ScopeText.Text = "Falha ao guardar consulta. O resultado está disponível nesta sessão."; }
                    }
                }
                worker.Progress = $"{++done}/{batch.Count} · {reused} em cache · {errors} falhas";
                await Task.Delay(TimeSpan.FromSeconds(2), token);
            }
            worker.Status = errors == 0 ? "Concluído" : "Concluído com falhas";
            worker.Color = errors == 0 ? "#9BCB5B" : "#E8B44A";
        }
        catch (OperationCanceledException) { worker.Status = "Cancelado"; worker.Color = "#B0B0B0"; }
    }
    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (_resume is null) { _resume = new(TaskCreationOptions.RunContinuationsAsynchronously); PauseButton.Content = "Retomar"; }
        else { var resume = _resume; _resume = null; resume.TrySetResult(true); PauseButton.Content = "Pausar"; }
    }
    private void Stop_Click(object sender, RoutedEventArgs e) => _cancel?.Cancel();

    private void AddCheckpoint(string path, Worker worker, EnrichmentCheckpoint checkpoint)
    {
        foreach (var candidate in checkpoint.Candidates)
            Results.Add(new(path, worker.Name, candidate.Artist, candidate.Title,
                string.IsNullOrWhiteSpace(candidate.MatchReason) ? candidate.Album : candidate.MatchReason) { Track = _targets[path], Candidate = candidate });
        if (checkpoint.Candidates.Count == 0)
            Results.Add(new(path, worker.Name, "", "", string.IsNullOrEmpty(checkpoint.Error) ? "Sem resultados" : checkpoint.Error) { Track = _targets[path] });
    }

    private void SearchBrowser_Click(object sender, RoutedEventArgs e)
    {
        if (ResultGrid.SelectedItem is not Result { Track: { } track } result)
        { ScopeText.Text = "Selecione uma faixa nos resultados."; return; }
        var parsed = new BatchFilenameParser().ParsePath(track.FilePath);
        var query = Uri.EscapeDataString(string.Join(" ", new[] { track.Artist, track.Title, parsed.LookupTitle, parsed.Remixer, parsed.Version }
            .Where(v => !string.IsNullOrWhiteSpace(v)).Distinct(StringComparer.OrdinalIgnoreCase)));
        var url = (sender as FrameworkElement)?.Tag switch
        {
            "source" => result.Candidate?.SourceUrl,
            "spotify" => "https://open.spotify.com/search/" + query,
            "soundcloud" => "https://soundcloud.com/search/sounds?q=" + query,
            _ => "https://www.google.com/search?q=" + query
        };
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        { ScopeText.Text = "Resultado sem link seguro."; return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception) { ScopeText.Text = "Não foi possível abrir o navegador."; }
    }

    private void Result_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => RefreshProposal();
    private async void NIM_Click(object sender, RoutedEventArgs e)
    {
        if (ResultGrid.SelectedItem is not Result { Track: { } track }) { ScopeText.Text = "Selecione uma faixa nos resultados."; return; }
        var selectedCandidate = (ResultGrid.SelectedItem as Result)?.Candidate;
        var options = Results.Where(result => result.File == track.FilePath && result.Candidate is not null)
            .Select(result => result.Candidate!).Distinct().OrderByDescending(candidate => ReferenceEquals(candidate, selectedCandidate))
            .ThenBy(candidate => candidate.Source.Contains("YouTube", StringComparison.OrdinalIgnoreCase) || candidate.Source.Contains("SoundCloud", StringComparison.OrdinalIgnoreCase))
            .Take(16).ToList();
        if (options.Count == 0) { ScopeText.Text = "Pesquise nos catálogos antes de pedir a revisão NIM."; return; }
        NIMButton.IsEnabled = false;
        try
        {
            ScopeText.Text = "NIM comparando as fontes encontradas…";
            var selected = await _nim.SelectCandidateAsync(track, new BatchFilenameParser().ParsePath(track.FilePath), options, _nimKey, _model, _lifetime.Token);
            if (selected is null) { ScopeText.Text = "NIM se absteve: confira manualmente a identidade e a versão."; return; }
            var result = Results.First(item => item.File == track.FilePath && ReferenceEquals(item.Candidate, options[selected.Value]));
            ResultGrid.SelectedItem = result;
            ResultGrid.ScrollIntoView(result);
            RefreshProposal();
            ScopeText.Text = "NIM selecionou uma fonte existente. Confira os campos abaixo; nenhuma tag foi gravada.";
        }
        catch (OperationCanceledException) { ScopeText.Text = "Revisão NIM cancelada."; }
        catch (Exception ex) { ScopeText.Text = $"NIM indisponível: {ex.Message}"; }
        finally { UseNim.IsEnabled = NIMButton.IsEnabled = !string.IsNullOrWhiteSpace(_nimKey); }
    }
    private void Mode_Changed(object sender, RoutedEventArgs e) => RefreshProposal();
    private void RefreshProposal()
    {
        Decisions.Clear();
        if (ResultGrid?.SelectedItem is not Result { Track: { } track, Candidate: { } candidate }) return;
        var identityOnly = ResultGrid.SelectedItem is Result { Source: "Motor local" };
        foreach (var decision in _proposals.Build(track, candidate, EmptyOnly.IsChecked == true))
            if (!identityOnly || decision.Field is MetadataField.Artist or MetadataField.Title)
                Decisions.Add(decision);
    }
    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (ResultGrid.SelectedItem is not Result { Track: { } track, Candidate: { } candidate }) return;
        try
        {
            var count = _proposals.Apply(track, candidate, Decisions);
            ScopeText.Text = $"{count} campos na prévia · volte à biblioteca e use Só gravar tags";
            RefreshProposal();
        }
        catch (InvalidOperationException ex) { ScopeText.Text = ex.Message; RefreshProposal(); }
    }

    private async void Cover_Click(object sender, RoutedEventArgs e)
    {
        if (ResultGrid.SelectedItem is not Result { Track: { } track, Candidate: { } candidate } || string.IsNullOrWhiteSpace(candidate.ArtworkUrl))
        { ScopeText.Text = "Selecione um resultado Apple/iTunes ou Deezer com capa disponível."; return; }
        if (_proposals.HasProtectedVersion(track))
        { ScopeText.Text = "Versão DJ não confirmada: preserve a capa local e confirme a edição primeiro."; return; }
        CoverButton.IsEnabled = false;
        try
        {
            var downloaded = await new EnrichmentArtworkService().DownloadAsync(candidate.ArtworkUrl, _lifetime.Token);
            _lifetime.Token.ThrowIfCancellationRequested();
            var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new System.Windows.Controls.TextBlock { Text = $"{candidate.Artist} — {candidate.Album}\nFonte: {candidate.Source}\nConfirme se esta capa corresponde à sua edição.", TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new System.Windows.Controls.Image { Source = downloaded.Image, Height = 280, Margin = new Thickness(0, 12, 0, 12) });
            var dialog = new Window { Owner = this, Title = "Conferir capa", Width = 430, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Content = panel };
            var accept = new System.Windows.Controls.Button { Content = "Usar esta capa na prévia" };
            accept.Click += (_, _) => dialog.DialogResult = true;
            panel.Children.Add(accept);
            if (dialog.ShowDialog() == true)
            {
                track.PendingArtworkPath = downloaded.Path; track.Artwork = downloaded.Image;
                track.Status = "Capa revisada — aguardando gravação";
                ScopeText.Text = "Capa na prévia. Use Só gravar tags para incorporar ao arquivo.";
            }
            else System.IO.File.Delete(downloaded.Path);
        }
        catch (OperationCanceledException) { }
        catch (Exception) { ScopeText.Text = "Não foi possível obter uma imagem válida. A capa existente foi preservada."; }
        finally { CoverButton.IsEnabled = true; }
    }
}
