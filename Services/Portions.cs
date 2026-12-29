using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>
/// One chat is often about two apps. A chat has one project, so this says for each of its messages which project it is about:
/// from the message where the user names another one, until they name the next.
/// </summary>
internal static class Portions
{
    private const int Far = 20; // so many messages after the name was said, nobody knows any more
    // folder names that are ordinary words, so saying them does not mean the project
    private static readonly HashSet<string> Common = new("test tests testing game games website websites site notes note backend frontend server client mobile android windows design demo data school login search report reports dashboard portfolio project projects learning python website practice study music video videos photos images assets library tools tool scripts script build release docs hello world main sample example template templates assistant agent memory chat chats messages update updates business github claude codex gemini chatgpt antigravity cursor".Split(' '), StringComparer.Ordinal);
    private static readonly Regex Like = new(@"(?:\b(?:like|as in|same as|similar to|than|unlike|copy from|copied from|taken from|compared (?:to|with))\s+(?:in\s+|the\s+|my\s+|our\s+)*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Alike = new(@"^\s*(?:app\s+)?(?:(?:ke?|ki|के|की)\s+)?(?:jais\w*|tarah|जैस|तरह|does\b|has\b|did\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    internal static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{M}\p{N}]+", "");
    internal static bool Same(string a, string b) => Norm(a) == Norm(b);

    /// <summary>The projects whose names can be recognised in a text, longest first.</summary>
    internal static List<(string Name, Regex Rx)> Names(Brain b) => b.Projects().Select(p => p.Name).Concat(ProjectScanner.ListProjects(b).Select(p => p.Name)).Concat(b.LockedProjects).Where(n => n != Brain.Unsorted && n != "GitHub" && !Topics.Is(n)).GroupBy(Norm).Where(g => g.Key.Length > 3 && !Common.Contains(g.Key)).Select(g => g.First())
        .OrderByDescending(n => n.Length).Select(n => (n, new Regex(@"(?<![\p{L}\p{N}])" + string.Join(@"[\s_-]*", Regex.Matches(n, @"[\p{L}\p{M}\p{N}]+").Select(m => Regex.Escape(m.Value))) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))).ToList();
    /// <summary>Which projects a text is about. A project it is only compared with does not count.</summary>
    internal static List<string> In(string text, List<(string Name, Regex Rx)> names)
    {
        if (text.Length > 6000) text = text[..6000]; var l = new List<string>(); var taken = new List<(int A, int B)>();
        foreach (var (n, rx) in names) foreach (Match m in rx.Matches(text))
            {
                if (taken.Any(t => m.Index < t.B && m.Index + m.Length > t.A)) continue; taken.Add((m.Index, m.Index + m.Length)); // "shop admin" is not "shop"
                if (!l.Contains(n) && !Like.IsMatch(text[Math.Max(0, m.Index - 40)..m.Index]) && !Alike.IsMatch(text[(m.Index + m.Length)..])) l.Add(n);
            }
        return l;
    }

    private static readonly ConcurrentDictionary<string, Dictionary<string, string>> Known = new();
    /// <summary>Message key to project, only for messages of a chat that speak about another project than the chat's own.</summary>
    internal static Dictionary<string, string> Of(Brain b, Chat chat, List<(string Name, Regex Rx)> names)
    {
        var id = $"{AppPaths.Data}|{chat.Id}|{chat.Project}|{chat.Count}|{chat.Updated.Ticks}|{b.Parts?.Count ?? -1}|{string.Join(',', names.Select(n => n.Name)).GetHashCode()}"; if (Known.TryGetValue(id, out var have)) return have;
        var home = names.FirstOrDefault(n => Same(n.Name, chat.Project)).Name ?? ""; var o = new Dictionary<string, string>(); string now = home; int since = 0;
        foreach (var m in b.Messages(chat.Id))
        {
            since++;
            if (m.Role == "user" && m.Text != Sections.Locked && !m.Key.StartsWith("files/"))
            {
                var said = Evidence.Recap.IsMatch(m.Text) ? new() : In(m.Text, names);
                if (said.Count == 1) { now = said[0]; since = 0; } else if (said.Count > 1 || Evidence.Recap.IsMatch(m.Text)) now = ""; else if (since > Far && now != home) now = "";
            }
            if (now != home) o[m.Key] = now;
        }
        if (Known.Count > 3000) Known.Clear(); return Known[id] = o;
    }
    /// <summary>Whether a message belongs to a project: its own part of the chat, or a part where several or none are named.</summary>
    internal static bool Fits(string part, string chatProject, string project, bool strict) => part != "" ? Same(part, project) : !strict || Same(chatProject, project);
}
