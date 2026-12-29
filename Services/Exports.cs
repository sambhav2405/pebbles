using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>What happens to a downloaded export after its chats were read: keep a small copy with only the chats, or move the file to the Recycle Bin.</summary>
public partial class Importer
{
    public record ExportFile(string Path, string Source, int Chats, long Size, long Keep)
    {
        public string Name => System.IO.Path.GetFileName(Path); public bool CanSlim => Size - Keep > Math.Max(Size / 5, 200_000);
        public string Line => $"{Mb(Size)}, {Chats:N0} {Source} chats are in Pebbles" + (CanSlim ? $". Only {Mb(Keep)} of it is chats." : ".");
        public static string Mb(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : b >= 1 << 20 ? $"{b / (double)(1 << 20):0} MB" : $"{Math.Max(1, b >> 10)} KB";
    }
    private const string ExportTable = "CREATE TABLE IF NOT EXISTS exports(path TEXT PRIMARY KEY, source TEXT, chats INTEGER, size INTEGER, mtime INTEGER, keep INTEGER)";

    private static List<ZipArchiveEntry> ChatParts(ZipArchive z, Kind k) => z.Entries.Where(e => k == Kind.Chats ? IsChats(e.Name) : k == Kind.WhatsAppMeta ? IsWhatsAppMetaName(e.Name) : k == Kind.Gemini ? IsGemini(e) : k == Kind.GeminiHtml && IsGeminiPage(e)).ToList();

    /// <summary>A single file taken out of an export. Google's page for other products looks the same, so only questions marked Gemini Apps count.</summary>
    private static Kind LookFile(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".txt" && IsWhatsAppMetaName(Path.GetFileName(path))) return Kind.WhatsAppMeta;
        if (ext is not (".json" or ".html" or ".htm")) return Kind.None;
        if (ext == ".json" && IsChats(Path.GetFileName(path))) return Kind.Chats;
        using var r = new StreamReader(path, Encoding.UTF8); var b = new char[1 << 18]; int n = r.ReadBlock(b, 0, b.Length); var head = new string(b, 0, n);
        if (ext != ".json") return head.Contains("outer-cell") && head.Contains("mdl-typography--title") ? Kind.GeminiHtml : Kind.None;
        return head.Contains("\"mapping\"") || head.Contains("\"chat_messages\"") ? Kind.Chats : head.Contains("\"titleUrl\"") || head.Contains("\"safeHtmlItem\"") || head.Contains("\"Gemini Apps\"") ? Kind.Gemini : Kind.None;
    }

    private void NoteExport(string path, string source, int chats, long keep)
    {
        using var c = _b.Open(); Brain.Exec(c, ExportTable); var i = new FileInfo(path);
        Brain.Exec(c, "INSERT OR REPLACE INTO exports VALUES($p,$s,$c,$z,$m,$k)", ("$p", i.FullName), ("$s", source), ("$c", chats), ("$z", i.Length), ("$m", i.LastWriteTimeUtc.Ticks), ("$k", keep));
    }
    /// <summary>Exports that were read, are still on the disk and did not change since.</summary>
    public List<ExportFile> ExportFiles()
    {
        var l = new List<ExportFile>(); using var c = _b.Open(); Brain.Exec(c, ExportTable); using var q = Brain.Cmd(c, "SELECT path,source,chats,size,mtime,keep FROM exports ORDER BY size DESC"); using var r = q.ExecuteReader();
        while (r.Read()) { var i = new FileInfo(r.GetString(0)); if (i.Exists && i.Length == r.GetInt64(3) && i.LastWriteTimeUtc.Ticks == r.GetInt64(4)) l.Add(new(i.FullName, r.GetString(1), r.GetInt32(2), i.Length, r.GetInt64(5))); }
        return l;
    }
    private ExportFile Known(string path) => ExportFiles().FirstOrDefault(f => f.Path.Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidOperationException("Pebbles has not read this file, or it changed since. Open it again first.");

    /// <summary>Writes a small .zip with only the chats beside the export and checks it. The export itself stays as it is.</summary>
    public string Slim(string path)
    {
        var f = Known(path); if (!f.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("This file already holds only chats.");
        var stem = Path.Combine(Path.GetDirectoryName(f.Path)!, Path.GetFileNameWithoutExtension(f.Path) + " (chats only"); var to = stem + ").zip"; for (int i = 2; File.Exists(to); i++) to = $"{stem} {i}).zip";
        var part = to + ".part";
        try
        {
            using var z = ZipFile.OpenRead(f.Path); var l = ChatParts(z, Look(z)); if (l.Count == 0) throw new InvalidDataException("No chats were found in this file.");
            using (var o = ZipFile.Open(part, ZipArchiveMode.Create)) foreach (var e in l) { var n = o.CreateEntry(e.FullName, CompressionLevel.Optimal); n.LastWriteTime = e.LastWriteTime; using var a = e.Open(); using var b = n.Open(); a.CopyTo(b); }
            using (var o = ZipFile.OpenRead(part)) if (o.Entries.Count != l.Count || l.Where((e, i) => o.Entries[i].FullName != e.FullName || o.Entries[i].Length != e.Length || o.Entries[i].Crc32 != e.Crc32).Any()) throw new IOException("The small copy is not complete. Nothing was removed.");
            File.Move(part, to);
        }
        finally { try { File.Delete(part); } catch (IOException) { } }
        using (var c = _b.Open()) Remember(c, to); NoteExport(to, f.Source, f.Chats, new FileInfo(to).Length); return to;
    }

    /// <summary>Moves an export that was read to the Recycle Bin. Windows asks first when a file is too large for the bin.</summary>
    public void Bin(string path)
    {
        var f = Known(path);
        if (AppPaths.IsTest) { var d = Directory.CreateDirectory(Path.Combine(AppPaths.Data, "bin")).FullName; File.Move(f.Path, Path.Combine(d, f.Name), true); }
        else if (OperatingSystem.IsMacOS()) { var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".Trash"); var to = Path.Combine(d, f.Name); for (int i = 2; File.Exists(to); i++) to = Path.Combine(d, $"{Path.GetFileNameWithoutExtension(f.Name)} {i}{Path.GetExtension(f.Name)}"); File.Move(f.Path, to); }
        else if (!OperatingSystem.IsWindows()) { var i = new System.Diagnostics.ProcessStartInfo("gio") { UseShellExecute = false, ArgumentList = { "trash", "--", f.Path } }; try { using var p = System.Diagnostics.Process.Start(i)!; p.WaitForExit(20000); } catch (System.ComponentModel.Win32Exception) { } if (File.Exists(f.Path)) throw new IOException("This system has no Trash that Pebbles can use. Remove the file in your file manager."); }
        else Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f.Path, Microsoft.VisualBasic.FileIO.UIOption.AllDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        if (File.Exists(f.Path)) return; using var c = _b.Open(); Brain.Exec(c, "DELETE FROM exports WHERE path=$p", ("$p", f.Path));
    }
}
