using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using CueForge.Models;

namespace CueForge.Services;

public sealed partial class TagService
{
    // Micro-opt: regex estáticos (evita recompilar por Read() — hot path no import de milhares de faixas).
    private static readonly Regex AmpersandRx = new(@"\s+&\s+", RegexOptions.Compiled);
    private static readonly Regex StripMarkerRx = new(@"\s*\[CueForge[^\]]*\]\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MarkerKeyRx = new(@"\[CueForge[^\]]*\bKEY=([^;\]]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MarkerEnergyRx = new(@"\[CueForge[^\]]*\bENERGY=([^;\]]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MarkerRatingRx = new(@"\[CueForge[^\]]*\bRATING=([^;\]]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MarkerGroupingRx = new(@"\[CueForge[^\]]*\bGROUPING=([^;\]]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MarkerLabelRx = new(@"\[CueForge[^\]]*\bLABEL=([^;\]]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MarkerMoodRx = new(@"\[CueForge[^\]]*\bMOOD=([^;\]]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MarkerTagsRx = new(@"\[CueForge[^\]]*\bTAGS=([^;\]]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    public string ArtistSeparator { get; set; } = "&";

    public static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".m4a", ".aac", ".ogg", ".opus", ".wav", ".wma", ".aif", ".aiff", ".ape"
    };

    public TrackItem Read(string path, bool includeArtwork = true)
    {
        using var file = TagLib.File.Create(path);
        var tag = file.Tag;
        var info = new FileInfo(path);
        var item = new TrackItem
        {
            FilePath = path,
            Artist = JoinArtists(tag.Performers),
            Title = tag.Title ?? Path.GetFileNameWithoutExtension(path),
            Album = tag.Album ?? "",
            AlbumArtist = JoinArtists(tag.AlbumArtists),
            Genre = string.Join("; ", tag.Genres ?? []),
            Comment = StripCueForgeMarker(tag.Comment ?? ""),
            Isrc = tag.ISRC ?? "",
            MusicBrainzRecordingId = tag.MusicBrainzTrackId ?? "",
            MusicBrainzReleaseId = tag.MusicBrainzReleaseId ?? "",
            Year = (int)tag.Year,
            TrackNumber = (int)tag.Track,
            Bpm = tag.BeatsPerMinute,
            Key = !string.IsNullOrWhiteSpace(tag.InitialKey) ? tag.InitialKey : ReadMarker(tag.Comment, "KEY"),
            Energy = double.TryParse(ReadMarker(tag.Comment, "ENERGY"), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var energy) ? energy : 0,
            Rating = int.TryParse(ReadMarker(tag.Comment, "RATING"), out var rating) ? Math.Clamp(rating, 0, 5) : 0,
            Grouping = tag.Grouping ?? ReadMarker(tag.Comment, "GROUPING"),
            Label = tag.Publisher ?? ReadMarker(tag.Comment, "LABEL"),
            Mood = ReadMarker(tag.Comment, "MOOD"),
            CustomTags = ReadMarker(tag.Comment, "TAGS"),
            Duration = file.Properties.Duration,
            Bitrate = file.Properties.AudioBitrate,
            Format = Path.GetExtension(path).TrimStart('.'),
            FileSize = info.Length,
            LastModified = info.LastWriteTime,
            HasEmbeddedArtwork = tag.Pictures.Length > 0,
            Status = "Pronto"
        };
        item.Original = item.Snapshot();
        if (includeArtwork) item.Artwork = ReadArtwork(tag);
        return item;
    }

    public BitmapImage? ReadArtwork(string path)
    {
        using var file = TagLib.File.Create(path);
        return ReadArtwork(file.Tag);
    }

    internal bool? TryReadEmbeddedArtwork(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
            return file.Tag.Pictures.Length > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            TagLib.CorruptFileException or TagLib.UnsupportedFormatException)
        {
            return null;
        }
    }

    public async Task WriteSafelyAsync(TrackItem item, bool createSafetyCopy, CancellationToken cancellationToken)
    {
        var hasEmbeddedArtwork = await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var source = item.FilePath;
            var directory = Path.GetDirectoryName(source) ?? throw new InvalidOperationException("Pasta inválida.");
            var extension = Path.GetExtension(source);
            var temp = Path.Combine(directory, $".{Path.GetFileNameWithoutExtension(source)}.cueforge-{Guid.NewGuid():N}{extension}");
            var backup = source + ".cueforge.bak";

            try
            {
                File.Copy(source, temp, true);
                using (var file = TagLib.File.Create(temp))
                {
                    var tag = file.Tag;
                    var artist = MusicalKeyService.RemoveAnnotations(item.Artist, out var artistKey);
                    var albumArtist = MusicalKeyService.RemoveAnnotations(item.AlbumArtist, out var albumArtistKey);
                    var title = MusicalKeyService.RemoveAnnotations(item.Title, out var titleKey);
                    var comment = MusicalKeyService.RemoveAnnotations(item.Comment, out var commentKey);
                    var customTags = MusicalKeyService.RemoveAnnotations(item.CustomTags, out var customTagKey);
                    var dedicatedKey = new[] { item.Key, titleKey, artistKey, albumArtistKey, commentKey, customTagKey }
                        .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";

                    tag.Performers = WriteArtists(artist);
                    tag.Title = title;
                    tag.Album = item.Album.Trim();
                    tag.AlbumArtists = WriteArtists(albumArtist);
                    tag.Genres = SplitGenres(item.Genre);
                    tag.Year = (uint)Math.Max(0, item.Year);
                    tag.Track = (uint)Math.Max(0, item.TrackNumber);
                    tag.BeatsPerMinute = (uint)Math.Max(0, Math.Round(item.Bpm));
                    tag.InitialKey = dedicatedKey.Trim();
                    tag.Grouping = item.Grouping.Trim();
                    tag.Publisher = item.Label.Trim();
                    tag.Comment = BuildComment(item, comment, customTags);
                    tag.ISRC = item.Isrc.Trim();
                    tag.MusicBrainzTrackId = item.MusicBrainzRecordingId.Trim();
                    tag.MusicBrainzReleaseId = item.MusicBrainzReleaseId.Trim();
                    if (!string.IsNullOrWhiteSpace(item.PendingArtworkPath))
                    {
                        if (!File.Exists(item.PendingArtworkPath))
                            throw new FileNotFoundException("A imagem de capa escolhida não foi encontrada.", item.PendingArtworkPath);
                        tag.Pictures = [new TagLib.Picture(item.PendingArtworkPath)];
                    }
                    if (item.RemovePromotionalMetadata)
                        CleanPromotionalId3Metadata(file);
                    file.Save();
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (File.Exists(backup)) File.Delete(backup);
                File.Replace(temp, source, backup, true);
                if (!createSafetyCopy && File.Exists(backup)) File.Delete(backup);
                // MELHORAR #9/10 Preview==Commit — read-back valida escrita sem nova decisão silenciosa
                cancellationToken.ThrowIfCancellationRequested();
                var verify = Read(source, includeArtwork: false);
                if (!string.Equals(NormalizeForCompare(verify.Title), NormalizeForCompare(item.Title), StringComparison.Ordinal) ||
                    !string.Equals(NormalizeForCompare(verify.Artist), NormalizeForCompare(item.Artist), StringComparison.Ordinal))
                    throw new InvalidDataException($"Validação pós-escrita falhou: '{source}' não persistiu Title/Artist do preview.");
                return verify.HasEmbeddedArtwork;
            }
            catch
            {
                if (File.Exists(temp)) File.Delete(temp);
                throw;
            }
        }, cancellationToken);
        item.HasEmbeddedArtwork = hasEmbeddedArtwork;
        item.RemovePromotionalMetadata = false;
        item.PendingArtworkPath = "";
    }

    public void RestoreSafetyCopy(TrackItem item)
    {
        var backup = item.FilePath + ".cueforge.bak";
        if (!File.Exists(backup)) throw new FileNotFoundException("A cópia de segurança não foi encontrada.");
        File.Copy(backup, item.FilePath, true);
        File.Delete(backup);
    }

    private static string NormalizeForCompare(string value) => (value ?? "").Trim();

    public string FormatArtistText(string value) => FormatArtistList(ParseArtistText(value));

    private string JoinArtists(IEnumerable<string>? values)
    {
        var artists = (values ?? []).Select(value => value.Trim()).Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
        return artists.Length == 1 ? FormatArtistText(artists[0]) : FormatArtistList(artists);
    }

    private string[] WriteArtists(string value)
    {
        var normalized = FormatArtistText(value);
        return string.IsNullOrWhiteSpace(normalized) ? [] : [normalized];
    }

    private static string[] ParseArtistText(string value)
    {
        var clean = value.Trim();
        if (string.IsNullOrWhiteSpace(clean)) return [];
        if (clean.Contains(';'))
            return clean.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var ampersands = AmpersandRx.Matches(clean).Count;
        if (ampersands > 1 || ampersands == 1 && !clean.Contains(','))
            return AmpersandRx.Split(clean)
                .Where(artist => !string.IsNullOrWhiteSpace(artist)).Select(artist => artist.Trim()).ToArray();
        return [clean];
    }

    private string FormatArtistList(IEnumerable<string> values)
    {
        var artists = values.Select(value => value.Trim()).Where(value => !string.IsNullOrWhiteSpace(value))
            .DistinctBy(CreditDeduplication.Key, StringComparer.OrdinalIgnoreCase).ToArray();
        if (artists.Length == 0) return "";
        if (EffectiveArtistSeparator == ";") return string.Join("; ", artists);
        if (artists.Length == 1) return artists[0];
        if (artists.Length == 2) return $"{artists[0]} & {artists[1]}";
        return $"{string.Join(", ", artists[..^1])} & {artists[^1]}";
    }

    private string EffectiveArtistSeparator => ArtistSeparator == ";" ? ";" : "&";

    private static string[] SplitGenres(string value) => value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static BitmapImage? ReadArtwork(TagLib.Tag tag)
    {
        try
        {
            var picture = tag.Pictures?.FirstOrDefault();
            if (picture?.Data?.Data is not { Length: > 0 } bytes) return null;
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 512;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch { return null; }
    }

    private static string BuildComment(TrackItem item, string comment, string customTags)
    {
        var clean = StripCueForgeMarker(comment).Trim();
        var marker = $"[CueForge ENERGY={item.Energy.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)}; " +
                     $"RATING={item.Rating}; GROUPING={MarkerValue(item.Grouping)}; LABEL={MarkerValue(item.Label)}; " +
                     $"MOOD={MarkerValue(item.Mood)}; TAGS={MarkerValue(customTags)}]";
        return string.IsNullOrWhiteSpace(clean) ? marker : $"{clean}\n{marker}";
    }

    private static string MarkerValue(string? value) => (value ?? "").Replace(';', ',').Replace(']', ')').Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static string ReadMarker(string? comment, string field)
    {
        if (string.IsNullOrWhiteSpace(comment)) return "";
        // Micro-opt: regex por campo pré-compilado (evita interpolar+compilar por chamada, 5x por Read()).
        var rx = field switch
        {
            "KEY" => MarkerKeyRx,
            "ENERGY" => MarkerEnergyRx,
            "RATING" => MarkerRatingRx,
            "GROUPING" => MarkerGroupingRx,
            "LABEL" => MarkerLabelRx,
            "MOOD" => MarkerMoodRx,
            "TAGS" => MarkerTagsRx,
            _ => null
        };
        if (rx is not null)
        {
            var m = rx.Match(comment);
            return m.Success ? m.Groups[1].Value.Trim() : "";
        }
        var fallback = new Regex($@"\[CueForge[^\]]*\b{field}=([^;\]]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        var match = fallback.Match(comment);
        return match.Success ? match.Groups[1].Value.Trim() : "";
    }

    private static string StripCueForgeMarker(string comment) =>
        StripMarkerRx.Replace(comment, "").Trim();

    private static void CleanPromotionalId3Metadata(TagLib.File file)
    {
        if (file.GetTag(TagLib.TagTypes.Id3v2, false) is not TagLib.Id3v2.Tag id3) return;

        // Links ID3 são campos puramente promocionais para a finalidade desta limpeza.
        foreach (var frame in id3.GetFrames<TagLib.Id3v2.UrlLinkFrame>().ToArray())
            id3.RemoveFrame(frame);

        foreach (var frame in id3.GetFrames<TagLib.Id3v2.CommentsFrame>().ToArray())
        {
            if (!TagTextCleaner.ContainsPromotionalJunk(frame.Text)) continue;
            var cleaned = TagTextCleaner.Clean(frame.Text);
            if (string.IsNullOrWhiteSpace(cleaned)) id3.RemoveFrame(frame);
            else frame.Text = cleaned;
        }

        foreach (var frame in id3.GetFrames<TagLib.Id3v2.UserTextInformationFrame>().ToArray())
            CleanTextFrame(id3, frame);

        foreach (var frame in id3.GetFrames<TagLib.Id3v2.TextInformationFrame>()
                     .Where(frame => frame is not TagLib.Id3v2.UserTextInformationFrame).ToArray())
            CleanTextFrame(id3, frame);

        if (TagTextCleaner.ContainsPromotionalJunk(id3.Lyrics))
            id3.Lyrics = TagTextCleaner.Clean(id3.Lyrics);
    }

    private static void CleanTextFrame(TagLib.Id3v2.Tag tag, TagLib.Id3v2.TextInformationFrame frame)
    {
        var values = frame.Text ?? [];
        if (!values.Any(TagTextCleaner.ContainsPromotionalJunk)) return;
        var cleaned = values.Select(TagTextCleaner.Clean).Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
        if (cleaned.Length == 0) tag.RemoveFrame(frame);
        else frame.Text = cleaned;
    }
}
