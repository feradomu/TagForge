using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml;
using System.Xml.Linq;
using System.IO;
using CueForge.Models;

namespace CueForge.Services;

public sealed class RekordboxImportService
{
    public IReadOnlyList<RekordboxImportTrack> Read(string xmlPath)
    {
        var tracks = new List<RekordboxImportTrack>();
        using var stream = new FileStream(xmlPath, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.SequentialScan);
        using var reader = XmlReader.Create(stream, ReaderSettings(async: false));
        var collectionDepth = -1;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "COLLECTION" && reader.Depth == collectionDepth)
            {
                collectionDepth = -1;
                continue;
            }
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "COLLECTION")
            {
                collectionDepth = reader.Depth;
                continue;
            }
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "TRACK" ||
                collectionDepth < 0 || reader.Depth != collectionDepth + 1) continue;
            try
            {
                using var subtree = reader.ReadSubtree();
                subtree.MoveToContent();
                tracks.Add(ReadTrack(XElement.Load(subtree, LoadOptions.None)));
            }
            catch (Exception ex) when (ex is XmlException or FormatException or InvalidOperationException)
            {
                System.Diagnostics.Debug.WriteLine($"IMPORT-01: faixa malformada ignorada: {ex.Message}");
            }
        }
        return tracks;
    }

    public async IAsyncEnumerable<RekordboxImportTrack> ReadAsync(
        string xmlPath,
        IProgress<RekordboxReadProgress>? progress = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            xmlPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            128 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var reader = XmlReader.Create(stream, ReaderSettings(async: true));
        int? total = null;
        var read = 0;
        var collectionDepth = -1;
        while (await reader.ReadAsync())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "COLLECTION" && reader.Depth == collectionDepth)
            {
                collectionDepth = -1;
                continue;
            }
            if (reader.NodeType != XmlNodeType.Element) continue;
            if (reader.LocalName == "COLLECTION")
            {
                collectionDepth = reader.Depth;
                if (int.TryParse(reader.GetAttribute("Entries"), out var entries)) total = Math.Max(0, entries);
                progress?.Report(new RekordboxReadProgress(read, total, null));
                continue;
            }
            if (reader.LocalName != "TRACK" || collectionDepth < 0 || reader.Depth != collectionDepth + 1) continue;

            RekordboxImportTrack track;
            try
            {
                using var subtree = reader.ReadSubtree();
                await subtree.MoveToContentAsync();
                var node = await XElement.LoadAsync(subtree, LoadOptions.None, cancellationToken);
                track = ReadTrack(node);
            }
            catch (Exception ex) when (ex is XmlException or FormatException or InvalidOperationException)
            {
                System.Diagnostics.Debug.WriteLine($"IMPORT-01: faixa malformada ignorada: {ex.Message}");
                continue;
            }
            read++;
            progress?.Report(new RekordboxReadProgress(read, total, Path.GetFileName(track.FilePath)));
            yield return track;
        }
    }

    private static XmlReaderSettings ReaderSettings(bool async) => new()
    {
        Async = async,
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        IgnoreWhitespace = true,
        MaxCharactersFromEntities = 1024
    };

    private static RekordboxImportTrack ReadTrack(XElement node)
    {
        var location = DecodeLocation((string?)node.Attribute("Location") ?? "");
        var tempo = node.Elements().FirstOrDefault(element => element.Name.LocalName == "TEMPO");
        var bpm = Number(tempo?.Attribute("Bpm")) ?? Number(node.Attribute("AverageBpm")) ?? 0;
        var offset = Number(tempo?.Attribute("Inizio")) ?? 0;
        var cues = node.Elements().Where(element => element.Name.LocalName == "POSITION_MARK").Select(mark => new CuePoint
        {
            Name = (string?)mark.Attribute("Name") ?? "Cue",
            Type = ((string?)mark.Attribute("Num")) is { } number && int.TryParse(number, out var slot) && slot >= 0 ? "Hot Cue" : "Memory Cue",
            PositionSeconds = Number(mark.Attribute("Start")) ?? 0,
            HotCueSlot = ((string?)mark.Attribute("Num")) is { } slotText && int.TryParse(slotText, out var parsed) ? parsed : -1,
            ColorHex = Color(mark),
            Confidence = 100
        }).ToList();

        return new RekordboxImportTrack(
            location,
            (string?)node.Attribute("Name") ?? Path.GetFileNameWithoutExtension(location),
            (string?)node.Attribute("Artist") ?? "",
            (string?)node.Attribute("Album") ?? "",
            (string?)node.Attribute("Genre") ?? "",
            (string?)node.Attribute("Tonality") ?? "",
            Integer(node.Attribute("Rating")) is int rating ? (int)Math.Round(rating / 51d) : 0,
            bpm, offset, cues);
    }

    public static string DecodeLocation(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        try
        {
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                // O Rekordbox usa file://localhost/C:/...; .NET interpreta localhost como UNC.
                if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                    return Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')).Replace('/', Path.DirectorySeparatorChar);
                return uri.LocalPath;
            }
            return Uri.UnescapeDataString(value).Replace('/', Path.DirectorySeparatorChar);
        }
        catch (UriFormatException)
        {
            return value.Replace('/', Path.DirectorySeparatorChar);
        }
    }

    private static double? Number(XAttribute? attribute) => double.TryParse(attribute?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;
    private static int? Integer(XAttribute? attribute) => int.TryParse(attribute?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
    private static string Color(XElement mark)
    {
        var red = Integer(mark.Attribute("Red")) ?? 169;
        var green = Integer(mark.Attribute("Green")) ?? 249;
        var blue = Integer(mark.Attribute("Blue")) ?? 54;
        return $"#{Math.Clamp(red, 0, 255):X2}{Math.Clamp(green, 0, 255):X2}{Math.Clamp(blue, 0, 255):X2}";
    }
}

public sealed record RekordboxImportTrack(string FilePath, string Title, string Artist, string Album, string Genre,
    string Key, int Rating, double Bpm, double BeatGridOffset, IReadOnlyList<CuePoint> Cues);

public sealed record RekordboxReadProgress(int Read, int? Total, string? CurrentFile);
