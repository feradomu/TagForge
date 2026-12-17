using System.Security.Cryptography;
using System.Text.Json;
using System.IO;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CueForge.Models;

namespace CueForge.Services;

/// <summary>Base privada de confirmações do TagForge, mantida em Documentos\BaseTagForge.</summary>
public sealed class BaseTagForgeService
{
    private readonly string _folder;
    private readonly string _databasePath;
    private readonly string _learningPath;
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Dictionary<string, StoredTrack>? _entries;
    private Dictionary<string, StoredTrack>? _learnedEntries;

    public BaseTagForgeService(string? folder = null)
    {
        _folder = string.IsNullOrWhiteSpace(folder)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "BaseTagForge")
            : Path.GetFullPath(folder);
        _databasePath = Path.Combine(_folder, "base-local.json");
        _learningPath = Path.Combine(_folder, "aprendizado-identidades.json");
    }
    public string FolderPath => _folder;

    public async Task SaveConfirmedAsync(TrackItem track, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var entries = await LoadCoreAsync(cancellationToken);
            var stored = new StoredTrack
            {
                Artist = track.Artist, Title = track.Title, Album = track.Album, AlbumArtist = track.AlbumArtist, Genre = track.Genre,
                TrackNumber = track.TrackNumber, Comment = track.Comment, CustomTags = track.CustomTags,
                Grouping = track.Grouping, Isrc = track.Isrc, RecordingId = track.MusicBrainzRecordingId,
                ReleaseId = track.MusicBrainzReleaseId, Year = track.Year, ConfirmedUtc = DateTime.UtcNow
            };
            entries[await SignatureAsync(track.FilePath, cancellationToken)] = stored;
            var learned = await LoadLearnedCoreAsync(cancellationToken);
            var confirmedKey = IdentityKey(track.Artist, track.Title, track.CustomTags);
            if (!string.IsNullOrWhiteSpace(confirmedKey)) learned[confirmedKey] = stored;
            var parsed = new BatchFilenameParser().ParsePath(track.FilePath);
            var parsedArtist = string.IsNullOrWhiteSpace(parsed.VsArtist) ? parsed.Artist : $"{parsed.Artist} vs {parsed.VsArtist}";
            var parsedKey = IdentityKey(parsedArtist, parsed.LookupTitle, $"{parsed.Remixer} {parsed.Version}");
            if (!string.IsNullOrWhiteSpace(parsedKey)) learned[parsedKey] = stored;
            Directory.CreateDirectory(_folder);
            await WriteAtomicAsync(_databasePath, entries, cancellationToken);
            await WriteAtomicAsync(_learningPath, learned, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task<MetadataCandidate?> FindAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath)) return null;
        await _gate.WaitAsync(cancellationToken);
        string signature;
        try
        {
            var entries = await LoadCoreAsync(cancellationToken);
            try { signature = await SignatureAsync(filePath, cancellationToken); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            if (!entries.TryGetValue(signature, out var match)) return null;
            return Candidate(match, "VERIFICADA LOCALMENTE", "Confirmação anterior deste mesmo áudio");
        }
        finally { _gate.Release(); }
    }

    public async Task<MetadataCandidate?> FindLearnedIdentityAsync(ParsedMetadata parsed, CancellationToken cancellationToken = default)
    {
        var artist = string.IsNullOrWhiteSpace(parsed.VsArtist) ? parsed.Artist : $"{parsed.Artist} vs {parsed.VsArtist}";
        var key = IdentityKey(artist, parsed.LookupTitle, $"{parsed.Remixer} {parsed.Version}");
        if (string.IsNullOrWhiteSpace(key)) return null;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var learned = await LoadLearnedCoreAsync(cancellationToken);
            return learned.TryGetValue(key, out var match) ? Candidate(match, "APRENDIDA LOCALMENTE", "Correção anterior do DJ para o mesmo artista, título-base, remixer e versão") : null;
        }
        finally { _gate.Release(); }
    }

    public async Task ForgetConfirmationAsync(TrackItem track, TagSnapshot previousIdentity, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var learned = await LoadLearnedCoreAsync(cancellationToken);
            learned.Remove(IdentityKey(previousIdentity.Artist, previousIdentity.Title, previousIdentity.CustomTags));
            var parsed = new BatchFilenameParser().ParsePath(track.FilePath);
            var parsedArtist = string.IsNullOrWhiteSpace(parsed.VsArtist) ? parsed.Artist : $"{parsed.Artist} vs {parsed.VsArtist}";
            learned.Remove(IdentityKey(parsedArtist, parsed.LookupTitle, $"{parsed.Remixer} {parsed.Version}"));
            Directory.CreateDirectory(_folder);
            await WriteAtomicAsync(_learningPath, learned, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    private async Task<Dictionary<string, StoredTrack>> LoadCoreAsync(CancellationToken token)
    {
        if (_entries is not null) return _entries;
        try
        {
            _entries = File.Exists(_databasePath)
                ? JsonSerializer.Deserialize<Dictionary<string, StoredTrack>>(await File.ReadAllTextAsync(_databasePath, token)) ?? []
                : [];
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Debug.WriteLine($"BaseTagForge local ignorada: {ex.Message}");
            _entries = [];
        }
        return _entries;
    }

    private async Task<Dictionary<string, StoredTrack>> LoadLearnedCoreAsync(CancellationToken token)
    {
        if (_learnedEntries is not null) return _learnedEntries;
        try
        {
            _learnedEntries = File.Exists(_learningPath)
                ? JsonSerializer.Deserialize<Dictionary<string, StoredTrack>>(await File.ReadAllTextAsync(_learningPath, token)) ?? []
                : [];
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Debug.WriteLine($"Aprendizado local ignorado: {ex.Message}");
            _learnedEntries = [];
        }
        return _learnedEntries;
    }

    private async Task WriteAtomicAsync<T>(string path, T value, CancellationToken token)
    {
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(value, _json), token);
            File.Move(temporary, path, true);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        }
    }

    private static MetadataCandidate Candidate(StoredTrack match, string evidence, string reason) => new()
    {
        Artist = match.Artist, Title = match.Title, Album = match.Album, AlbumArtist = match.AlbumArtist, Genre = match.Genre,
        Comment = match.Comment, CustomTags = match.CustomTags,
        TrackNumber = match.TrackNumber, Isrc = match.Isrc, RecordingId = match.RecordingId, ReleaseId = match.ReleaseId,
        Year = match.Year, Confidence = 100, Source = "BaseTagForge local", MatchReason = reason,
        EvidenceLevel = evidence, IsSafeForBatch = true, IsLocallyConfirmed = true, IndependentSourceCount = 1
    };

    private static string IdentityKey(string artist, string title, string version)
    {
        var normalizedArtist = Normalize(artist);
        var normalizedTitle = Normalize(Regex.Replace(title ?? "", @"\s*[\(\[][^\)\]]*\b(?:remix|rmx|bootleg|edit|rework|flip|vip|mashup|extended|club\s+mix|intro|redrum)\b[^\)\]]*[\)\]]\s*$", "", RegexOptions.IgnoreCase));
        var normalizedVersion = Normalize(version);
        if (normalizedArtist.Length < 2 || normalizedTitle.Length < 2) return "";
        return $"{normalizedArtist}|{normalizedTitle}|{normalizedVersion}";
    }

    private static string Normalize(string value)
    {
        var decomposed = (value ?? "").Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        return Regex.Replace(builder.ToString(), @"\s+", " ").Trim();
    }

    private static async Task<string> SignatureAsync(string path, CancellationToken token)
    {
        await using var file = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(file, token);
        return Convert.ToHexString(hash);
    }

    private sealed class StoredTrack
    {
        public string Artist { get; set; } = "";
        public string Title { get; set; } = "";
        public string Album { get; set; } = "";
        public string AlbumArtist { get; set; } = "";
        public string Genre { get; set; } = "";
        public int TrackNumber { get; set; }
        public string Comment { get; set; } = "";
        public string CustomTags { get; set; } = "";
        public string Grouping { get; set; } = "";
        public string Isrc { get; set; } = "";
        public string RecordingId { get; set; } = "";
        public string ReleaseId { get; set; } = "";
        public int Year { get; set; }
        public DateTime ConfirmedUtc { get; set; }
    }
}
