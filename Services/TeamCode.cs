using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pebbles.Services;

/// <summary>
/// The team code locks everything before it goes to GitHub: chats, titles, names and the project's name. The code itself never goes there; people give it to each other.
/// So somebody who gets into a GitHub account sees only locked files, and cannot slip in chats either.
/// </summary>
public sealed class TeamCode
{
    private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no I, O, 0 and 1: easy to mix up
    private static readonly byte[] Salt = Encoding.UTF8.GetBytes("pebbles team codes 1");
    private readonly byte[] _lock, _name, _nonce; public string Text { get; }
    private TeamCode(string text) { Text = text; var s = Encoding.ASCII.GetBytes(text.Replace("-", "")); byte[] K(string use) => HKDF.DeriveKey(HashAlgorithmName.SHA256, s, 32, Encoding.UTF8.GetBytes("pebbles-team-1"), Encoding.UTF8.GetBytes(use)); _lock = K("lock"); _name = K("name"); _nonce = K("nonce"); }

    /// <summary>140 random bits and a check letter pair for typing mistakes.</summary>
    public static TeamCode New() => new(Group(string.Concat(Enumerable.Range(0, 28).Select(_ => Letters[RandomNumberGenerator.GetInt32(32)]))));
    private static string Group(string s) { s += Sum(s); return string.Join("-", Enumerable.Range(0, 5).Select(i => s.Substring(i * 6, 6))); }
    private static string Sum(string s) { var h = SHA256.HashData(Encoding.ASCII.GetBytes("pebbles" + s)); return $"{Letters[h[0] % 32]}{Letters[h[1] % 32]}"; }
    /// <summary>Finds a code in what was typed or in a whole pasted message.</summary>
    public static TeamCode? Read(string s)
    {
        foreach (Match m in Regex.Matches(s.ToUpperInvariant(), @"(?<![A-Z0-9])[A-Z0-9]{6}(?:[\s-]*[A-Z0-9]{6}){4}(?![A-Z0-9])")) { var c = Regex.Replace(m.Value, @"[\s-]", ""); if (c.All(Letters.Contains) && Sum(c[..28]) == c[28..]) return new(Group(c[..28])); }
        return null;
    }

    // ---- kept on this PC, encrypted for this Windows user ----
    private static string PathOf => AppPaths.File("team-codes.dat");
    private static Dictionary<string, string> All() { if (!File.Exists(PathOf)) return new(); try { return JsonSerializer.Deserialize<Dictionary<string, string>>(ProtectedData.Unprotect(File.ReadAllBytes(PathOf), Salt, DataProtectionScope.CurrentUser))!; } catch (CryptographicException e) { throw new InvalidOperationException("The saved team code could not be opened on this PC. Ask your teammate for the code again.", e); } }
    private static string Key(string url) => TeamSync.CleanUrl(url).ToLowerInvariant();
    public static TeamCode? For(string url) => url.Trim() != "" && All().TryGetValue(Key(url), out var t) ? Read(t) : null;
    public static void Save(string url, TeamCode c) => AppPaths.Locked("team-code", 5000, () => { Dictionary<string, string> d; try { d = All(); } catch (InvalidOperationException) { d = new(); } d[Key(url)] = c.Text; AppPaths.SafeWrite(PathOf, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(d), Salt, DataProtectionScope.CurrentUser), false); });

    // ---- locking ----
    /// <summary>The same thing always gets the same file name, and the name says nothing.</summary>
    public string Name(string kind, string s) => Convert.ToHexString(HMACSHA256.HashData(_name, Encoding.UTF8.GetBytes(kind + "\n" + s)), 0, 12).ToLowerInvariant();
    /// <summary>A secret of its own for another use. It does not tell the code.</summary>
    public string Secret(string use) => Convert.ToHexString(HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.ASCII.GetBytes(Text.Replace("-", "")), 32, Encoding.UTF8.GetBytes("pebbles-live-1"), Encoding.UTF8.GetBytes(use))).ToLowerInvariant();
    /// <summary>Lets a program check that it has the right code without telling the code.</summary>
    public string Check => Name("check", "team");
    /// <param name="place">Where the file belongs. A file moved elsewhere no longer opens.</param>
    public byte[] Shut(string place, byte[] data)
    {
        using var ms = new MemoryStream(); using (var z = new BrotliStream(ms, CompressionLevel.Fastest, true)) z.Write(data); var plain = ms.ToArray(); var at = Encoding.UTF8.GetBytes(place);
        // made from the content itself: an unchanged chat stays the same file, so Git does not send it again
        using var h = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, _nonce); h.AppendData(BitConverter.GetBytes(at.Length)); h.AppendData(at); h.AppendData(plain); var n = h.GetHashAndReset()[..12];
        var o = new byte[28 + plain.Length]; n.CopyTo(o, 0); using var g = new AesGcm(_lock, 16); g.Encrypt(n, plain, o.AsSpan(28), o.AsSpan(12, 16), at); return o;
    }
    public byte[]? Open(string place, byte[] b)
    {
        if (b.Length < 28) return null; var p = new byte[b.Length - 28];
        try { using var g = new AesGcm(_lock, 16); g.Decrypt(b.AsSpan(0, 12), b.AsSpan(28), b.AsSpan(12, 16), p, Encoding.UTF8.GetBytes(place)); } catch (CryptographicException) { return null; }
        using var z = new BrotliStream(new MemoryStream(p), CompressionMode.Decompress); using var o = new MemoryStream(); var buf = new byte[81920]; int n; while ((n = z.Read(buf)) > 0) { o.Write(buf, 0, n); if (o.Length > 200_000_000) return null; } return o.ToArray();
    }
}
