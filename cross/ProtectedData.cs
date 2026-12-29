namespace System.Security.Cryptography;

/// <summary>
/// Windows locks data to the user's account. macOS and Linux have no such call that works everywhere, so here the key is a file
/// that only this user may read (0600). That stops other accounts on the computer, not a program that runs as the same user.
/// </summary>
public enum DataProtectionScope { CurrentUser }
public static class ProtectedData
{
    private static readonly object Gate = new(); private static byte[]? _key;
    private static byte[] Key()
    {
        lock (Gate)
        {
            if (_key != null) return _key; var p = Path.Combine(Pebbles.Services.AppPaths.Data, "user.key"); Directory.CreateDirectory(Pebbles.Services.AppPaths.Data);
            if (!File.Exists(p))
            {
                var o = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write }; if (!OperatingSystem.IsWindows()) o.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                try { using var f = new FileStream(p, o); f.Write(RandomNumberGenerator.GetBytes(32)); } catch (IOException) when (File.Exists(p)) { }
            }
            byte[] k = Array.Empty<byte>(); for (int i = 0; i < 50 && (k = File.ReadAllBytes(p)).Length != 32; i++) Thread.Sleep(20); // another Pebbles may be writing it now
            return _key = k.Length == 32 ? k : throw new CryptographicException("The key file of Pebbles is damaged.");
        }
    }
    public static byte[] Protect(byte[] data, byte[]? salt, DataProtectionScope _)
    {
        var r = new byte[12 + 16 + data.Length]; RandomNumberGenerator.Fill(r.AsSpan(0, 12)); using var a = new AesGcm(Key(), 16);
        a.Encrypt(r.AsSpan(0, 12), data, r.AsSpan(28), r.AsSpan(12, 16), salt); return r;
    }
    public static byte[] Unprotect(byte[] data, byte[]? salt, DataProtectionScope _)
    {
        if (data.Length < 28) throw new CryptographicException("Damaged data."); var r = new byte[data.Length - 28]; using var a = new AesGcm(Key(), 16);
        a.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), r, salt); return r;
    }
}
