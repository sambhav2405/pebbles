using System.IO;

namespace Pebbles.Services;

/// <summary>Tells at once when an AI app writes to a chat, so it is saved within seconds. Only listens to the folders; it uses no processor time while nothing happens.</summary>
public sealed class Live : IDisposable
{
    private readonly List<FileSystemWatcher> _w = new(); private readonly Timer _t; private readonly Action _changed; private readonly object _l = new(); private DateTime _first = DateTime.MaxValue, _last = DateTime.MinValue; private bool _running, _again;
    /// <param name="added">Chat folders the person added.</param>
    /// <param name="changed">Runs on a background thread, never twice at the same time.</param>
    public Live(Action changed, IEnumerable<ChatPlaces.Place>? added = null)
    {
        _changed = changed; _t = new Timer(_ => Fire());
        try { var s = new FileSystemWatcher(AppPaths.Data, "browser.stamp") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName }; s.Changed += (_, _) => Soon(); s.Created += (_, _) => Soon(); s.EnableRaisingEvents = true; _w.Add(s); } catch (Exception e) when (e is IOException or ArgumentException) { Log.Write(e); }
        foreach (var (dir, filters) in new[] { (@".claude\projects", "*.jsonl|*.md"), (@".codex\sessions", "*.jsonl"), (@".gemini\antigravity\brain", "transcript*.jsonl|*.md"), (@".gemini\antigravity-ide\brain", "transcript*.jsonl|*.md"), (@".gemini\antigravity\conversations", "*.db*"), (@".gemini\antigravity-ide\conversations", "*.db*") }.Concat((added ?? Array.Empty<ChatPlaces.Place>()).Select(p => (p.Dir, p.Kind switch { "claude" => "*.jsonl|*.md", "codex" => "*.jsonl", _ => "transcript*.jsonl|*.md|*.db*" }))))
        {
            var d = Path.Combine(AppPaths.Home, AppPaths.P(dir)); if (!Directory.Exists(d)) continue;
            try
            {
                var w = new FileSystemWatcher(d) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size, InternalBufferSize = 32768 }; foreach (var f in filters.Split('|')) w.Filters.Add(f);
                w.Changed += (_, _) => Soon(); w.Created += (_, _) => Soon(); w.Renamed += (_, _) => Soon(); w.Error += (_, _) => Soon(); w.EnableRaisingEvents = true; _w.Add(w);
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { Log.Write(e); } // the regular check still finds new chats
        }
    }
    /// <summary>Waits for a short pause in the writing, but never longer than a few seconds in all.</summary>
    private void Soon()
    {
        lock (_l)
        {
            var now = DateTime.Now; if (_first == DateTime.MaxValue) _first = now; int gap = ProjectScanner.IsOnBattery() ? 45000 : 15000;
            double wait = now - _first > TimeSpan.FromSeconds(15) ? 0 : 3000; wait = Math.Max(wait, gap - (now - _last).TotalMilliseconds); _t.Change((int)Math.Clamp(wait, 0, gap), Timeout.Infinite);
        }
    }
    private void Fire()
    {
        lock (_l) { if (_running) { _again = true; return; } _running = true; _first = DateTime.MaxValue; _last = DateTime.Now; }
        try { _changed(); } catch (Exception e) { Log.Write(e); }
        lock (_l) { _running = false; if (!_again) return; _again = false; } Soon();
    }
    public void Dispose() { foreach (var w in _w) w.Dispose(); _t.Dispose(); }
}
