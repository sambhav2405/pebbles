using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Pebbles.Services;

/// <summary>
/// Zero-dependency native PDF 1.4 writer with Unicode/Hindi support via Edge/WebView2 printing when available,
/// falling back to standard Type1 Helvetica/Courier for pure ASCII headless environments.
/// </summary>
public sealed class PdfWriter
{
    public enum Style { H1, H2, H3, Body, Bullet, Meta, Mono }

    private sealed record Block(Style Style, string Text);
    private readonly List<Block> _blocks = new();

    private const double PageW = 612.0; // US Letter
    private const double PageH = 792.0;
    private const double MarginX = 46.0;
    private const double MarginTop = 48.0;
    private const double MarginBottom = 46.0;

    public void AddH1(string text) => _blocks.Add(new(Style.H1, text ?? ""));
    public void AddH2(string text) => _blocks.Add(new(Style.H2, text ?? ""));
    public void AddH3(string text) => _blocks.Add(new(Style.H3, text ?? ""));
    public void AddMeta(string text) => _blocks.Add(new(Style.Meta, text ?? ""));
    public void AddBody(string text) => _blocks.Add(new(Style.Body, text ?? ""));
    public void AddBullet(string text) => _blocks.Add(new(Style.Bullet, text ?? ""));
    public void AddMono(string text) => _blocks.Add(new(Style.Mono, text ?? ""));

    private bool NeedsUnicode() => _blocks.Any(b => b.Text.Any(ch => ch > 126 && ch is not ('•' or '–' or '—' or '→' or '“' or '”' or '’' or '‘')));

    private static string? FindEdge()
    {
        foreach (var p in !OperatingSystem.IsWindows() ? new[] { "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge", "/usr/bin/google-chrome", "/usr/bin/microsoft-edge", "/usr/bin/chromium", "/usr/bin/chromium-browser" } : new[]
        {
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Edge\Application\msedge.exe")
        }) if (File.Exists(p)) return p;
        return null;
    }

    public int GetPageCount() => Paginate().Count;

    public byte[] RenderToBytes()
    {
        var pages = Paginate();
        var objs = new List<string>();

        // 1: Catalog, 2: Pages, 3: Helvetica, 4: Helvetica-Bold, 5: Courier
        objs.Add("<< /Type /Catalog /Pages 2 0 R >>");
        var pageRefs = new List<string>();
        int nextObj = 6;
        var pageObjs = new List<(int PageId, int ContentId, string Stream)>();

        for (int i = 0; i < pages.Count; i++)
        {
            int pid = nextObj++;
            int cid = nextObj++;
            pageRefs.Add($"{pid} 0 R");
            var stream = BuildPageStream(pages[i], i + 1, pages.Count);
            pageObjs.Add((pid, cid, stream));
        }

        objs.Add($"<< /Type /Pages /Kids [{string.Join(" ", pageRefs)}] /Count {pages.Count} >>");
        objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>");
        objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>");

        foreach (var (pid, cid, stream) in pageObjs)
        {
            objs.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageW} {PageH}] /Resources << /Font << /F1 3 0 R /F2 4 0 R /F3 5 0 R >> >> /Contents {cid} 0 R >>");
            objs.Add($"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}\nendstream");
        }

        using var ms = new MemoryStream();
        void W(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b, 0, b.Length); }
        W("%PDF-1.4\n");
        var offsets = new List<long> { 0 };
        for (int i = 0; i < objs.Count; i++)
        {
            offsets.Add(ms.Position);
            W($"{i + 1} 0 obj\n{objs[i]}\nendobj\n");
        }
        long xrefPos = ms.Position;
        W($"xref\n0 {objs.Count + 1}\n0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++)
            W($"{offsets[i]:D10} 00000 n \n");
        W($"trailer\n<< /Size {objs.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
        return ms.ToArray();
    }

    public void Save(string path)
    {
        SaveAndCountPages(path);
    }

    public int SaveAndCountPages(string path)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        if (NeedsUnicode() && FindEdge() is { } edge && TrySaveViaEdge(edge, full, out int edgePages))
            return edgePages;
        var bytes = RenderToBytes();
        File.WriteAllBytes(full, bytes);
        return Paginate().Count;
    }

    public static int FromMarkdown(string markdown, string path)
    {
        var pdf = new PdfWriter();
        foreach (var raw in markdown.Split('\n'))
        {
            var t = raw.TrimEnd();
            if (t.StartsWith("# ")) pdf.AddH1(t[2..]);
            else if (t.StartsWith("## ")) pdf.AddH2(t[3..]);
            else if (t.StartsWith("### ")) pdf.AddH3(t[4..]);
            else if (t.StartsWith("- ") || t.StartsWith("* ")) pdf.AddBullet(t[2..]);
            else if (t != "") pdf.AddBody(t);
        }
        return pdf.SaveAndCountPages(path);
    }

    private bool TrySaveViaEdge(string edgeExe, string outPdf, out int pages)
    {
        pages = 0;
        var tmpHtml = Path.Combine(Path.GetTempPath(), $"pebbles_pdf_{Guid.NewGuid():N}.html");
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><style>");
            sb.AppendLine("@page { size: letter; margin: 0.55in; }");
            sb.AppendLine("body { font-family: 'Segoe UI', 'Nirmala UI', 'Mangal', sans-serif; color: #162421; line-height: 1.42; font-size: 10.5pt; }");
            sb.AppendLine("h1 { font-size: 18pt; margin: 0 0 4pt 0; border-bottom: 1px solid #cbd5d1; padding-bottom: 4pt; }");
            sb.AppendLine("h2 { font-size: 12pt; margin: 11pt 0 4pt 0; border-bottom: 1px solid #dce5e2; padding-bottom: 2pt; color: #0f4c42; }");
            sb.AppendLine("h3 { font-size: 10.5pt; margin: 7pt 0 2pt 0; }");
            sb.AppendLine(".meta { font-size: 9pt; color: #4a5e59; margin: 0 0 3pt 0; }");
            sb.AppendLine("p { margin: 2pt 0 5pt 0; }");
            sb.AppendLine("ul { margin: 2pt 0 6pt 16pt; padding: 0; } li { margin-bottom: 2pt; }");
            sb.AppendLine("pre { font-family: Consolas, monospace; font-size: 8.5pt; background: #f4f7f6; padding: 6pt; border-radius: 4pt; }");
            sb.AppendLine("</style></head><body>");
            bool inList = false;
            foreach (var b in _blocks)
            {
                if (b.Style != Style.Bullet && inList) { sb.AppendLine("</ul>"); inList = false; }
                var enc = WebUtility.HtmlEncode(b.Text);
                switch (b.Style)
                {
                    case Style.H1: sb.AppendLine($"<h1>{enc}</h1>"); break;
                    case Style.H2: sb.AppendLine($"<h2>{enc}</h2>"); break;
                    case Style.H3: sb.AppendLine($"<h3>{enc}</h3>"); break;
                    case Style.Meta: sb.AppendLine($"<div class=\"meta\">{enc}</div>"); break;
                    case Style.Bullet:
                        if (!inList) { sb.AppendLine("<ul>"); inList = true; }
                        sb.AppendLine($"<li>{enc}</li>");
                        break;
                    case Style.Mono: sb.AppendLine($"<pre>{enc}</pre>"); break;
                    default: sb.AppendLine($"<p>{enc}</p>"); break;
                }
            }
            if (inList) sb.AppendLine("</ul>");
            sb.AppendLine("</body></html>");
            File.WriteAllText(tmpHtml, sb.ToString(), new UTF8Encoding(false));

            var psi = new ProcessStartInfo(edgeExe)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            psi.ArgumentList.Add("--headless");
            psi.ArgumentList.Add("--disable-gpu");
            psi.ArgumentList.Add("--no-pdf-header-footer");
            psi.ArgumentList.Add($"--print-to-pdf={outPdf}");
            psi.ArgumentList.Add(new Uri(tmpHtml).AbsoluteUri);
            using var p = Process.Start(psi)!;
            if (!p.WaitForExit(20000)) { try { p.Kill(true); } catch { } return false; }
            if (!File.Exists(outPdf) || new FileInfo(outPdf).Length < 500) return false;
            var pdfText = Encoding.ASCII.GetString(File.ReadAllBytes(outPdf));
            pages = Math.Max(1, Regex.Matches(pdfText, @"/Type\s*/Page(?!s)\b").Count);
            return true;
        }
        catch { return false; }
        finally { try { if (File.Exists(tmpHtml)) File.Delete(tmpHtml); } catch { } }
    }

    private sealed record LineOp(string Font, double Size, double X, double Y, string Text, bool RuleBelow = false);

    private List<List<LineOp>> Paginate()
    {
        var pages = new List<List<LineOp>> { new() };
        double y = PageH - MarginTop;

        void NewPage()
        {
            pages.Add(new());
            y = PageH - MarginTop;
        }

        foreach (var b in _blocks)
        {
            var (font, size, lead, spaceBefore, indent, prefix, rule) = b.Style switch
            {
                Style.H1 => ("F2", 17.0, 21.0, 4.0, 0.0, "", true),
                Style.H2 => ("F2", 12.0, 16.0, 10.0, 0.0, "", true),
                Style.H3 => ("F2", 10.5, 14.0, 6.0, 0.0, "", false),
                Style.Meta => ("F1", 9.0, 12.0, 2.0, 0.0, "", false),
                Style.Bullet => ("F1", 9.5, 13.0, 1.5, 12.0, "- ", false),
                Style.Mono => ("F3", 8.5, 11.5, 1.5, 6.0, "", false),
                _ => ("F1", 9.5, 13.0, 3.0, 0.0, "", false)
            };

            if (y < PageH - MarginTop - 10) y -= spaceBefore;
            double maxW = PageW - 2 * MarginX - indent;
            double avgCharW = size * (font == "F3" ? 0.60 : 0.49);
            int maxChars = Math.Max(20, (int)(maxW / avgCharW));
            var wrapped = Wrap(prefix + b.Text, maxChars);

            if (y - wrapped.Count * lead < MarginBottom && pages[^1].Count > 0)
                NewPage();

            for (int i = 0; i < wrapped.Count; i++)
            {
                if (y - lead < MarginBottom) NewPage();
                bool drawRule = rule && i == wrapped.Count - 1;
                pages[^1].Add(new LineOp(font, size, MarginX + indent, y, wrapped[i], drawRule));
                y -= lead;
                if (drawRule) y -= 4.0;
            }
        }
        return pages;
    }

    private static string BuildPageStream(List<LineOp> ops, int pageNum, int totalPages)
    {
        var sb = new StringBuilder();
        foreach (var op in ops)
        {
            sb.Append($"BT /{op.Font} {op.Size:0.#} Tf {op.X:0.#} {op.Y:0.#} Td ({EscapePdf(CleanAscii(op.Text))}) Tj ET\n");
            if (op.RuleBelow)
                sb.Append($"0.6 w 0.75 0.78 0.82 RG {MarginX:0.#} {op.Y - 4:0.#} m {PageW - MarginX:0.#} {op.Y - 4:0.#} l S 0 0 0 RG\n");
        }
        if (totalPages > 1)
            sb.Append($"BT /F1 8 Tf {PageW - MarginX - 55:0.#} 24 Td (Page {pageNum} of {totalPages}) Tj ET\n");
        return sb.ToString();
    }

    private static List<string> Wrap(string text, int maxChars)
    {
        var lines = new List<string>();
        foreach (var para in text.Split('\n'))
        {
            var words = para.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) { lines.Add(""); continue; }
            var cur = new StringBuilder();
            foreach (var w in words)
            {
                if (cur.Length > 0 && cur.Length + 1 + w.Length > maxChars)
                {
                    lines.Add(cur.ToString());
                    cur.Clear();
                }
                if (cur.Length > 0) cur.Append(' ');
                cur.Append(w);
            }
            if (cur.Length > 0) lines.Add(cur.ToString());
        }
        return lines;
    }

    private static string EscapePdf(string s) => s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

    private static string CleanAscii(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (ch == '\r') continue;
            if (ch == '\n' || (ch >= 32 && ch <= 126)) sb.Append(ch);
            else if (ch is '•' or '–' or '—') sb.Append('-');
            else if (ch is '→') sb.Append("->");
            else if (ch is '“' or '”') sb.Append('"');
            else if (ch is '’' or '‘') sb.Append('\'');
            else sb.Append(' ');
        }
        return sb.ToString();
    }
}
