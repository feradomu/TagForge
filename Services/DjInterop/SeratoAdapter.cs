using CueForge.Models;
using System.IO;
using System.Text;

namespace CueForge.Services.DjInterop;

/// <summary>
/// Adapter Serato — leitura do database V2 e Subcrates, escrita de crates.
/// Formato documentado pela comunidade (crate parsing leve, sem reverse ilegal).
/// v1: leitura + UpdateFilePaths (troca de pfil). Escrita completa de cues em v2.
/// </summary>
public sealed class SeratoAdapter : IDjLibraryProvider
{
    public string ProviderId => "serato";
    public string DisplayName => "Serato DJ";
    public LibraryCapabilities Capabilities => new(
        CanRead: true, CanExport: true, CanUpdatePaths: true,
        PreservesCues: false, PreservesGrids: false,
        Notes: "database V2 + Subcrates crate parsing leve; cues/grids em v2");

    public Task<IReadOnlyList<TrackItem>> ReadLibraryAsync(string libraryPath, CancellationToken ct)
    {
        // libraryPath = pasta raiz que contém _Serato_/ ou arquivo database V2
        var tracks = new List<TrackItem>(1024);
        var dbPath = FindDatabaseV2(libraryPath);
        if (dbPath == null) return Task.FromResult<IReadOnlyList<TrackItem>>(tracks);

        try
        {
            // Micro-opt: streaming sem LOH — antes: ReadAllBytes (10-50MB) + GetString(raw) duplica
            // + Skip/Take/Reverse/ToArray por entry (milhares de allocs). Agora: scan em bytes + slice.
            using var fs = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, useAsync: false);
            var length = fs.Length;
            if (length is <= 0 or > 256 * 1024 * 1024) return Task.FromResult<IReadOnlyList<TrackItem>>(tracks);
            var raw = System.Buffers.ArrayPool<byte>.Shared.Rent((int)length);
            try
            {
                var read = 0;
                while (read < length)
                {
                    var r = fs.Read(raw, read, (int)length - read);
                    if (r == 0) break;
                    read += r;
                }
                var span = new ReadOnlySpan<byte>(raw, 0, read);
                var pos = 0;
                var dir = Path.GetDirectoryName(dbPath)!;
                var parent = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar)) ?? dir;
                while (pos + 4 <= read)
                {
                    ct.ThrowIfCancellationRequested();
                    // Procura "pfil" em bytes (evita GetString(50MB) + IndexOf string).
                    var idx = span[pos..].IndexOf("pfil"u8);
                    if (idx < 0) break;
                    pos += idx;
                    var start = pos + 4;
                    if (start + 4 < read)
                    {
                        var len = (span[start] << 24) | (span[start + 1] << 16) | (span[start + 2] << 8) | span[start + 3];
                        if (len > 0 && len < 1024 && start + 4 + len < read)
                        {
                            try
                            {
                                var path = Encoding.UTF8.GetString(span.Slice(start + 4, len)).Trim('\0');
                                if (path.Length > 3 && Path.IsPathRooted(path) && File.Exists(path))
                                {
                                    tracks.Add(new TrackItem { FilePath = path });
                                }
                                else if (path.Length > 3)
                                {
                                    // Tenta resolver relativo à pasta library
                                    var full = Path.GetFullPath(Path.Combine(parent, path));
                                    if (File.Exists(full)) tracks.Add(new TrackItem { FilePath = full });
                                }
                            }
                            catch { }
                        }
                    }
                    pos += 4;
                    if (tracks.Count > 50000) break;
                }
            }
            finally { System.Buffers.ArrayPool<byte>.Shared.Return(raw); }
        }
        catch { }
        return Task.FromResult<IReadOnlyList<TrackItem>>(tracks);
    }

    public Task<ExportResult> ExportPlaylistsAsync(ExportRequest request, CancellationToken ct)
    {
        // Exporta crates .crate (UTF-16BE) em _Serato_/Subcrates/
        try
        {
            var seratoDir = Path.Combine(request.DestinationFolder, "_Serato_", "Subcrates");
            Directory.CreateDirectory(seratoDir);
            foreach (var pl in request.Playlists)
            {
                ct.ThrowIfCancellationRequested();
                var cratePath = Path.Combine(seratoDir, Sanitize(pl.Name) + ".crate");
                using var fs = new FileStream(cratePath, FileMode.Create, FileAccess.Write);
                // Header vrsn
                WriteSeratoField(fs, "vrsn", Encoding.UTF8.GetBytes("1.0/Serato ScratchLive Crate"));
                foreach (var fp in pl.FilePaths)
                {
                    WriteSeratoField(fs, "otrk", Encoding.UTF8.GetBytes(fp));
                    WriteSeratoField(fs, "pfil", Encoding.UTF8.GetBytes(fp));
                }
            }
            return Task.FromResult(new ExportResult(true, request.Tracks.Count, request.Playlists.Count, "Serato crates exportados", []));
        }
        catch (Exception ex) { return Task.FromResult(new ExportResult(false, 0, 0, ex.Message, [])); }
    }

    public Task<int> UpdateFilePathsAsync(IReadOnlyDictionary<string, string> oldToNew, CancellationToken ct)
    {
        if (oldToNew.Count == 0) return Task.FromResult(0);
        var updated = 0;
        // Varre database V2 e Subcrates em %USERPROFILE%/Music/_Serato_ e na pasta destino
        var roots = new[] {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "_Serato_"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Music", "_Serato_")
        };
        // Micro-opt: HashSet evita raízes duplicadas vindas de oldToNew.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots.Concat(oldToNew.Values.Select(Path.GetDirectoryName).Where(d=>d!=null).Select(d=>Path.Combine(d!, "_Serato_"))))
        {
            if (root == null || !seen.Add(root) || !Directory.Exists(root)) continue;
            // Micro-opt: EnumerateFiles lazy (evita GetFiles(AllDirectories) que aloca array gigante).
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories); }
            catch { continue; }
            foreach (var file in files)
            {
                if (!file.EndsWith("database V2", StringComparison.OrdinalIgnoreCase) && !file.EndsWith(".crate", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var txt = File.ReadAllText(file, Encoding.UTF8);
                    var orig = txt;
                    foreach (var kv in oldToNew) txt = txt.Replace(kv.Key, kv.Value, StringComparison.OrdinalIgnoreCase);
                    if (txt != orig) { File.WriteAllText(file, txt, Encoding.UTF8); updated++; }
                }
                catch { }
            }
        }
        return Task.FromResult(updated);
    }

    private static string? FindDatabaseV2(string libraryPath)
    {
        if (File.Exists(libraryPath) && Path.GetFileName(libraryPath).Equals("database V2", StringComparison.OrdinalIgnoreCase)) return libraryPath;
        if (Directory.Exists(libraryPath))
        {
            var cand = Path.Combine(libraryPath, "_Serato_", "database V2");
            if (File.Exists(cand)) return cand;
            // Micro-opt: EnumerateFiles lazy + FirstOrDefault (evita array de todos os arquivos).
            var found = Directory.EnumerateFiles(libraryPath, "database V2", SearchOption.AllDirectories).FirstOrDefault();
            return found;
        }
        return null;
    }
    private static void WriteSeratoField(Stream s, string name, byte[] data)
    {
        var n = Encoding.UTF8.GetBytes(name);
        s.Write(n, 0, n.Length);
        // Micro-opt: big-endian sem Reverse().ToArray() por campo (stackalloc, zero alloc).
        Span<byte> len = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        s.Write(data, 0, data.Length);
    }
    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();
    private static string Sanitize(string name)
    {
        // Micro-opt: single-pass sem Split+Join (evita array intermediário por playlist).
        if (string.IsNullOrEmpty(name)) return "";
        var span = name.AsSpan();
        var rented = System.Buffers.ArrayPool<char>.Shared.Rent(Math.Max(16, span.Length));
        try
        {
            var w = 0;
            foreach (var c in span)
            {
                if (Array.IndexOf(InvalidNameChars, c) >= 0) rented[w++] = '_';
                else rented[w++] = c;
            }
            return new string(rented, 0, w);
        }
        finally { System.Buffers.ArrayPool<char>.Shared.Return(rented); }
    }
}
