using System.Diagnostics;
using System.Globalization;

namespace Pebbles.Services;

/// <summary>For tests: how often the chat a noted fact came from is among the notes Ask would read for it.</summary>
public static class Recall
{
    public static string Run(Brain b, int count, int from)
    {
        var all = new List<(string Chat, string Text)>(); using (var c = b.Open()) using (var q = Brain.Cmd(c, "SELECT f.chat,f.text FROM facts f JOIN chats c ON c.id=f.chat WHERE f.s='technical' AND f.b IS NULL AND length(f.text)>40 AND c.n BETWEEN 2 AND 600 AND c.member='' ORDER BY f.id")) using (var r = q.ExecuteReader()) while (r.Read()) all.Add((r.GetString(0), r.GetString(1)));
        var tries = (Environment.GetEnvironmentVariable("PEBBLES_TRIES") ?? "").Split(';').Select(t => t == "" ? Ask.Near.V : t.Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray()).ToList(); int step = Math.Max(1, all.Count / count), n = 0; var hit = new int[tries.Count]; var top = new int[tries.Count]; var gain = new double[tries.Count]; var ask = new Ask(b); var ms = new List<long>(); ask.Find("warm up the search", new());
        for (int i = 0; i < count && i * step + from < all.Count; i++, n++) for (int t = 0; t < tries.Count; t++)
        {
            var (chat, text) = all[i * step + from]; Ask.Near.V = tries[t]; var w = Stopwatch.StartNew(); var f = ask.Find(text, new()); ms.Add(w.ElapsedMilliseconds); int at = f.Sources.OrderBy(x => x.Rank).Select(x => x.Chat.Id).Distinct().ToList().IndexOf(chat); if (at >= 0) { hit[t]++; gain[t] += 1.0 / (at + 1); } if (at is >= 0 and < 3) top[t]++;
            if (t == tries.Count - 1 && i % 5 == 4) { Console.WriteLine($"{n + 1}: " + string.Join("  ", tries.Select((_, k) => $"{hit[k]}/{top[k]}/{gain[k]:0.0}"))); Console.Out.Flush(); }
        }
        ms.Sort(); return string.Join("\n", tries.Select((t, i) => $"{string.Join(",", t.Select(x => x.ToString(CultureInfo.InvariantCulture)))}: found {hit[i] * 100 / n}%, first three {top[i] * 100 / n}%, rank {gain[i] / n:0.00}")) + $"\n{n} questions, middle {ms[ms.Count / 2]} ms, slow {ms[ms.Count * 9 / 10]} ms";
    }
}
