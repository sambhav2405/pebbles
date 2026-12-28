using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pebbles.Models;

namespace Pebbles.Services;

public record LanPeer(string Id, string Name, string Project, string Ip, int Port, DateTime Seen, int SyncedChats, string ActiveFiles = "")
{
    public string Line => $"{Name} · {Project} · {Ip}:{Port} · {((DateTime.Now - Seen).TotalSeconds < 15 ? "online" : "seen " + Seen.ToString("HH:mm"))}{(SyncedChats > 0 ? $" · {SyncedChats} chats" : "")}{(ActiveFiles != "" ? $" · Editing: {ActiveFiles}" : "")}";
}

/// <summary>
/// Zero-internet, zero-Git local Wi-Fi/LAN team sync.
/// Uses UDP broadcast discovery (room hash only, never the passphrase) + local TCP server with AES-256-GCM encryption.
/// Never shares Vault keys or Personal-section chats; every message is scrubbed before encryption.
/// </summary>
public sealed class LanSync : IDisposable
{
    public const int DiscoveryPort = 47814;
    private readonly Brain _b;
    private readonly string _selfId = Guid.NewGuid().ToString("n")[..12];
    private readonly ConcurrentDictionary<string, LanPeer> _peers = new();
    private CancellationTokenSource? _cts;
    private TcpListener? _tcp;
    private UdpClient? _udp;
    private byte[] _key = Array.Empty<byte>();
    private string _roomHash = "";
    private string _name = Environment.UserName;
    private string _project = "";
    private int _port;

    public bool Running { get; private set; }
    public int Port => _port;
    public event Action? Changed;

    public LanSync(Brain b) => _b = b;

    public static byte[] DeriveKey(string roomCode)
    {
        if (string.IsNullOrWhiteSpace(roomCode)) throw new ArgumentException("Room code is required.");
        return SHA256.HashData(Encoding.UTF8.GetBytes("pebbles-lan-v1:" + roomCode.Trim()));
    }

    public static string RoomHash(string roomCode) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("pebbles-lan-room:" + roomCode.Trim())))[..12];

    public static byte[] Encrypt(byte[] key, byte[] plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        var outBuf = new byte[12 + 16 + cipher.Length];
        Buffer.BlockCopy(nonce, 0, outBuf, 0, 12);
        Buffer.BlockCopy(tag, 0, outBuf, 12, 16);
        Buffer.BlockCopy(cipher, 0, outBuf, 28, cipher.Length);
        return outBuf;
    }

    public static byte[] Decrypt(byte[] key, byte[] packet)
    {
        if (packet.Length < 28) throw new CryptographicException("Invalid packet.");
        var nonce = packet.AsSpan(0, 12);
        var tag = packet.AsSpan(12, 16);
        var cipher = packet.AsSpan(28);
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }

    public void Start(string name, string project, string roomCode, int listenPort = 0)
    {
        Stop();
        _key = DeriveKey(roomCode);
        _roomHash = RoomHash(roomCode);
        _name = string.IsNullOrWhiteSpace(name) ? Environment.UserName : name.Trim();
        _project = project.Trim();
        _peers.Clear();
        _cts = new CancellationTokenSource();

        _tcp = new TcpListener(IPAddress.Any, listenPort);
        _tcp.Start();
        _port = ((IPEndPoint)_tcp.LocalEndpoint).Port;

        _udp = new UdpClient();
        _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
        _udp.EnableBroadcast = true;

        Running = true;
        var ct = _cts.Token;
        _ = Task.Run(() => AcceptLoop(ct), ct);
        _ = Task.Run(() => DiscoveryListenLoop(ct), ct);
        _ = Task.Run(() => DiscoveryBeaconLoop(ct), ct);
        Changed?.Invoke();
    }

    public void Stop()
    {
        Running = false;
        try { _cts?.Cancel(); } catch { }
        try { _tcp?.Stop(); } catch { }
        try { _udp?.Close(); _udp?.Dispose(); } catch { }
        _cts?.Dispose();
        _cts = null; _tcp = null; _udp = null;
        _peers.Clear();
        Changed?.Invoke();
    }

    public List<LanPeer> Peers() => _peers.Values.OrderByDescending(p => p.Seen).ToList();

    private async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _tcp != null)
        {
            try
            {
                var client = await _tcp.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClient(client), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e) { Log.Write(e); }
        }
    }

    private async Task HandleClient(TcpClient client)
    {
        using (client)
        {
            client.ReceiveTimeout = 5000;
            client.SendTimeout = 5000;
            using var ns = client.GetStream();
            using var sr = new StreamReader(ns, Encoding.ASCII, leaveOpen: true);
            var reqLine = await sr.ReadLineAsync() ?? "";
            while (await sr.ReadLineAsync() is { Length: > 0 }) { }

            if (reqLine.StartsWith("GET /bundle", StringComparison.Ordinal))
            {
                var bundleBytes = BuildGitBundle();
                var encBundle = Encrypt(_key, bundleBytes);
                var bhdr = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Length: {encBundle.Length}\r\nConnection: close\r\n\r\n");
                await ns.WriteAsync(bhdr);
                await ns.WriteAsync(encBundle);
                return;
            }

            if (!reqLine.StartsWith("GET /sync", StringComparison.Ordinal))
            {
                var nf = "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray();
                await ns.WriteAsync(nf);
                return;
            }

            var payload = BuildExportPayload();
            var encrypted = Encrypt(_key, Encoding.UTF8.GetBytes(payload));
            var hdr = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Length: {encrypted.Length}\r\nConnection: close\r\n\r\n");
            await ns.WriteAsync(hdr);
            await ns.WriteAsync(encrypted);
        }
    }

    public record SyncMsg(string Role, string Ts, string Text, string Key);
    public record SyncChat(string Id, string Source, string Title, string Project, string Updated, List<SyncMsg> Msgs);
    public record SyncPayload(string Sender, string Project, List<SyncChat> Chats);

    public string BuildExportPayload()
    {
        var chats = _project == ""
            ? new List<Chat>()
            : _b.List("c.project=$p AND c.member='' AND c.source NOT IN ('GitHub','LinkedIn','Messages')", 40, ("$p", _project));

        var outChats = new List<SyncChat>();
        foreach (var ch in chats)
        {
            if (Sections.Mostly(_b, ch.Id) == Sections.Personal || ch.Title == Sections.LockedTitle) continue;
            var msgs = _b.Messages(ch.Id)
                .Where(m => m.Text != Sections.Locked)
                .Select(m => new SyncMsg(m.Role, Brain.D(m.Ts), Scrubber.Clean(m.Text), m.Key))
                .ToList();
            if (msgs.Count == 0) continue;
            outChats.Add(new SyncChat(ch.Id, ch.Source, Scrubber.Clean(ch.Title), ch.Project, Brain.D(ch.Updated), msgs));
        }
        return JsonSerializer.Serialize(new SyncPayload(_name, _project, outChats));
    }

    public int ImportEncryptedPayload(string sender, byte[] encryptedPacket)
    {
        var plain = Decrypt(_key, encryptedPacket);
        var payload = JsonSerializer.Deserialize<SyncPayload>(Encoding.UTF8.GetString(plain));
        if (payload == null) return 0;

        int imported = 0;
        using var c = _b.Open();
        using var tx = c.BeginTransaction();
        foreach (var sc in payload.Chats)
        {
            var chatId = $"lan:{sender}:{sc.Id}";
            var proj = string.IsNullOrWhiteSpace(sc.Project) ? _project : sc.Project;
            using (var uc = Brain.Cmd(c, "INSERT OR REPLACE INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n,member,summary,pending) VALUES($i,$s,$ses,$t,$p,1,'',$u,$u,$n,$m,'',0)",
                ("$i", chatId), ("$s", sc.Source), ("$ses", sc.Id), ("$t", Scrubber.Clean(sc.Title)), ("$p", proj), ("$u", sc.Updated), ("$n", sc.Msgs.Count), ("$m", payload.Sender)))
            { uc.Transaction = tx; uc.ExecuteNonQuery(); }

            foreach (var m in sc.Msgs)
            {
                using var um = Brain.Cmd(c, "INSERT OR IGNORE INTO msgs(chat,role,ts,text,k) VALUES($c,$r,$ts,$tx,$k)",
                    ("$c", chatId), ("$r", m.Role), ("$ts", m.Ts), ("$tx", Scrubber.Clean(m.Text)), ("$k", $"lan:{sender}:{m.Key}"));
                um.Transaction = tx;
                if (um.ExecuteNonQuery() > 0) imported++;
            }
        }
        tx.Commit();
        return imported;
    }

    public async Task<int> PullPeerAsync(LanPeer peer, CancellationToken ct = default)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(peer.Ip, peer.Port, ct);
        using var ns = client.GetStream();
        var req = Encoding.ASCII.GetBytes($"GET /sync HTTP/1.1\r\nHost: {peer.Ip}\r\nConnection: close\r\n\r\n");
        await ns.WriteAsync(req, ct);

        using var ms = new MemoryStream();
        await ns.CopyToAsync(ms, ct);
        var raw = ms.ToArray();
        int sep = FindHeaderEnd(raw);
        if (sep < 0) return 0;
        var body = raw.AsSpan(sep).ToArray();
        int n = ImportEncryptedPayload(peer.Name, body);
        _peers[peer.Id] = peer with { SyncedChats = peer.SyncedChats + n, Seen = DateTime.Now };
        Changed?.Invoke();
        return n;
    }

    public string ActiveFilesCsv()
    {
        var root = CodeMap.ResolveProject(_b, _project)?.Root;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(Path.Combine(root, ".git"))) return "";
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("git", $"-C \"{root}\" status --porcelain")
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = System.Diagnostics.Process.Start(psi);
            if (p == null) return "";
            var txt = p.StandardOutput.ReadToEnd();
            p.WaitForExit(1500);
            var files = txt.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Length > 3 ? Path.GetFileName(l[3..].Trim().Trim('"')) : "")
                .Where(f => f != "" && !CodeMap.Secret(f))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(4);
            return string.Join(", ", files);
        }
        catch { return ""; }
    }

    public List<string> FileConflicts()
    {
        var mine = ActiveFilesCsv().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var conflicts = new List<string>();
        foreach (var p in Peers())
        {
            if (string.IsNullOrWhiteSpace(p.ActiveFiles)) continue;
            foreach (var f in p.ActiveFiles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (mine.Contains(f)) conflicts.Add($"{f} (with {p.Name})");
        }
        return conflicts.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private byte[] BuildGitBundle()
    {
        var root = CodeMap.ResolveProject(_b, _project)?.Root;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(Path.Combine(root, ".git")))
            return Array.Empty<byte>();
        var tmp = Path.Combine(Path.GetTempPath(), $"pebbles-{Guid.NewGuid():n}.bundle");
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("git", $"-C \"{root}\" bundle create \"{tmp}\" --all")
            { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = System.Diagnostics.Process.Start(psi);
            p?.WaitForExit(15000);
            return File.Exists(tmp) ? File.ReadAllBytes(tmp) : Array.Empty<byte>();
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    public async Task<string> PullCodeBundleAsync(LanPeer peer, CancellationToken ct = default)
    {
        var root = CodeMap.ResolveProject(_b, _project)?.Root;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(Path.Combine(root, ".git")))
            return "No local Git repository found for this project.";
        using var client = new TcpClient();
        await client.ConnectAsync(peer.Ip, peer.Port, ct);
        using var ns = client.GetStream();
        await ns.WriteAsync(Encoding.ASCII.GetBytes($"GET /bundle HTTP/1.1\r\nHost: {peer.Ip}\r\nConnection: close\r\n\r\n"), ct);

        using var ms = new MemoryStream();
        await ns.CopyToAsync(ms, ct);
        var raw = ms.ToArray();
        int sep = FindHeaderEnd(raw);
        if (sep < 0) return $"{peer.Name}: invalid response";
        var plain = Decrypt(_key, raw.AsSpan(sep).ToArray());
        if (plain.Length == 0) return $"{peer.Name}: no git bundle available";

        var safeName = new string(peer.Name.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
        if (safeName == "") safeName = "peer";
        var tmp = Path.Combine(Path.GetTempPath(), $"pebbles-pull-{Guid.NewGuid():n}.bundle");
        try
        {
            await File.WriteAllBytesAsync(tmp, plain, ct);
            var psi = new System.Diagnostics.ProcessStartInfo("git", $"-C \"{root}\" fetch \"{tmp}\" \"refs/heads/*:refs/remotes/lan/{safeName}/*\"")
            { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = System.Diagnostics.Process.Start(psi);
            p?.WaitForExit(15000);
            return p?.ExitCode == 0 ? $"{peer.Name}: synced to remotes/lan/{safeName}/*" : $"{peer.Name}: git fetch failed";
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    private static int FindHeaderEnd(byte[] b)
    {
        for (int i = 0; i <= b.Length - 4; i++)
            if (b[i] == '\r' && b[i + 1] == '\n' && b[i + 2] == '\r' && b[i + 3] == '\n') return i + 4;
        return -1;
    }

    private async Task DiscoveryBeaconLoop(CancellationToken ct)
    {
        var ep = new IPEndPoint(IPAddress.Broadcast, DiscoveryPort);
        while (!ct.IsCancellationRequested && _udp != null)
        {
            try
            {
                var beacon = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { id = _selfId, name = _name, project = _project, port = _port, room = _roomHash, files = ActiveFilesCsv() }));
                await _udp.SendAsync(beacon, beacon.Length, ep);
            }
            catch (Exception e) when (e is not OperationCanceledException) { Log.Write(e); }
            try { await Task.Delay(4000, ct); } catch (OperationCanceledException) { break; }
        }
    }

    private async Task DiscoveryListenLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _udp != null)
        {
            try
            {
                var res = await _udp.ReceiveAsync(ct);
                var doc = JsonDocument.Parse(res.Buffer).RootElement;
                var id = doc.GetProperty("id").GetString() ?? "";
                var room = doc.GetProperty("room").GetString() ?? "";
                if (id == "" || id == _selfId || room != _roomHash) continue;
                var files = doc.TryGetProperty("files", out var fp) ? fp.GetString() ?? "" : "";
                var peer = new LanPeer(
                    id,
                    doc.GetProperty("name").GetString() ?? "Friend",
                    doc.GetProperty("project").GetString() ?? "",
                    res.RemoteEndPoint.Address.ToString(),
                    doc.GetProperty("port").GetInt32(),
                    DateTime.Now,
                    _peers.TryGetValue(id, out var old) ? old.SyncedChats : 0,
                    files
                );
                _peers[id] = peer;
                Changed?.Invoke();
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    public void Dispose() => Stop();
}
