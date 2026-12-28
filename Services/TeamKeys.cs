using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Pebbles.Services;

/// <summary>
/// So that a team code is typed once per friend and never again. Everybody has a key pair; the public half travels inside the locked files of a team, so only people who already have a code can hand theirs over.
/// For the next project the code is locked for that friend's key and put in the repository. GitHub, or someone in a GitHub account, cannot open it.
/// </summary>
public static class TeamKeys
{
    private class Book { public string Own { get; set; } = ""; public Dictionary<string, List<string>> Friends { get; set; } = new(); }
    private static readonly byte[] Salt = Encoding.UTF8.GetBytes("pebbles team keys 1");
    private static string PathOf => AppPaths.File("team-keys.dat");
    private static Book Load() { if (!File.Exists(PathOf)) return new(); try { return JsonSerializer.Deserialize<Book>(ProtectedData.Unprotect(File.ReadAllBytes(PathOf), Salt, DataProtectionScope.CurrentUser)) ?? new(); } catch (Exception e) when (e is CryptographicException or JsonException) { return new(); } }
    private static T With<T>(Func<Book, (T, bool)> f)
    {
        T r = default!; AppPaths.Locked("team-keys", 5000, () => { var b = Load(); (r, var save) = f(b); if (save) AppPaths.SafeWrite(PathOf, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(b), Salt, DataProtectionScope.CurrentUser), false); }); return r;
    }
    private static ECDiffieHellman Own() { var k = With(b => { if (b.Own != "") return (b.Own, false); using var n = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256); b.Own = Convert.ToBase64String(n.ExportPkcs8PrivateKey()); return (b.Own, true); }); var e = ECDiffieHellman.Create(); e.ImportPkcs8PrivateKey(Convert.FromBase64String(k), out _); return e; }
    public static string Public() { using var e = Own(); return Convert.ToBase64String(e.ExportSubjectPublicKeyInfo()); }

    /// <summary>Remembers a friend's key. It came out of a file locked with the team code, so it is theirs.</summary>
    public static void Learn(string login, string key)
    {
        if (login == "" || key.Length is < 60 or > 400 || login.Equals(Accounts.Login(), StringComparison.OrdinalIgnoreCase)) return; login = login.ToLowerInvariant(); if (Load().Friends.TryGetValue(login, out var l) && l.Contains(key)) return;
        try { using var t = ECDiffieHellman.Create(); t.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _); } catch (Exception e) when (e is CryptographicException or FormatException) { return; }
        With(b => { if (!b.Friends.TryGetValue(login, out var x)) b.Friends[login] = x = new(); if (x.Contains(key) || x.Count >= 5) return (0, false); x.Add(key); return (0, true); });
    }
    public static bool Knows(string login) => Load().Friends.ContainsKey(login.ToLowerInvariant());

    /// <summary>One friend's locked copy of the code: file name and content. Both ends work out the same secret from their own key and the other's.</summary>
    private static (string Name, byte[] Lock) Pair(ECDiffieHellman own, string friend, string url)
    {
        using var f = ECDiffieHellman.Create(); f.ImportSubjectPublicKeyInfo(Convert.FromBase64String(friend), out _); var s = own.DeriveKeyFromHash(f.PublicKey, HashAlgorithmName.SHA256);
        var o = HKDF.DeriveKey(HashAlgorithmName.SHA256, s, 48, Encoding.UTF8.GetBytes("pebbles-friend-1"), Encoding.UTF8.GetBytes(Teams.Key(TeamSync.CleanUrl(url)))); return (Convert.ToHexString(o, 32, 12).ToLowerInvariant() + ".bin", o[..32]);
    }
    /// <summary>Puts the code in the repository for the invited friends whose key is known. True when a file is new.</summary>
    public static void Give(string dir, string url, TeamCode code, IEnumerable<string> logins)
    {
        var known = Load().Friends; var to = logins.Select(l => l.ToLowerInvariant()).Distinct().SelectMany(l => known.TryGetValue(l, out var k) ? k : new()).ToList(); if (to.Count == 0) return; using var own = Own(); Directory.CreateDirectory(dir);
        foreach (var k in to)
        {
            var (name, key) = Pair(own, k, url); var p = Path.Combine(dir, name); if (File.Exists(p) && Open(File.ReadAllBytes(p), key) == code.Text) continue;
            var t = Encoding.ASCII.GetBytes(code.Text); var b = new byte[28 + t.Length]; RandomNumberGenerator.Fill(b.AsSpan(0, 12)); using var g = new AesGcm(key, 16); g.Encrypt(b.AsSpan(0, 12), t, b.AsSpan(28), b.AsSpan(12, 16)); File.WriteAllBytes(p, b);
        }
    }
    private static string Open(byte[] b, byte[] key) { if (b.Length is < 28 or > 200) return ""; var p = new byte[b.Length - 28]; try { using var g = new AesGcm(key, 16); g.Decrypt(b.AsSpan(0, 12), b.AsSpan(28), b.AsSpan(12, 16), p); return Encoding.ASCII.GetString(p); } catch (CryptographicException) { return ""; } }
    /// <summary>A code that a known friend left for this user, if it fits the lock.</summary>
    public static TeamCode? Take(string dir, string url, string check)
    {
        if (!Directory.Exists(dir)) return null; using var own = Own();
        foreach (var k in Load().Friends.Values.SelectMany(x => x)) { var (name, key) = Pair(own, k, url); var p = Path.Combine(dir, name); if (File.Exists(p) && TeamCode.Read(Open(File.ReadAllBytes(p), key)) is { } c && c.Check == check) return c; }
        return null;
    }
}
