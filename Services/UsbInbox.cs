using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pebbles.Services;

internal static class UsbInbox
{
    const string Folder="/sdcard/Android/data/app.pebbles.usbinbox/files";
    static string Key => AppPaths.File("usb-receiver.dpapi");
    static string Config => AppPaths.File("usb-pair.json");
    static string Paused => AppPaths.File("usb.paused");
    internal static bool IsPaused => File.Exists(Paused);
    internal static bool Paired => File.Exists(Config) && File.Exists(Key);
    internal static void Pause(bool paused)
    {
        if (paused) File.WriteAllText(Paused,"off");
        else File.Delete(Paused);
    }
    internal static void Audit(string channel,int count)
    {
        try
        {
            if (!Regex.IsMatch(channel, "^[A-Za-z0-9 ._-]{1,40}$")) channel="Import";
            var path=AppPaths.File("import-counts.log");
            if(File.Exists(path) && new FileInfo(path).Length>250000) File.Delete(path);
            File.AppendAllText(path,$"{DateTime.UtcNow:O}\t{channel}\t{count}\n");
        }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
    }
    private static RSA Receiver(bool create=false)
    {
        var rsa=RSA.Create(3072);
        if (!File.Exists(Key) && create)
        {
            var encoded=ProtectedData.Protect(rsa.ExportPkcs8PrivateKey(),null,DataProtectionScope.CurrentUser);
            using var f=File.Open(Key,FileMode.CreateNew,FileAccess.Write);
            f.Write(encoded);
        }
        else rsa.ImportPkcs8PrivateKey(ProtectedData.Unprotect(File.ReadAllBytes(Key),null,DataProtectionScope.CurrentUser),out _);
        return rsa;
    }
    static string Run(string adb, params string[] args)
    {
        var info=new ProcessStartInfo(adb){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var key in new[]{"ANDROID_SERIAL","ADB_SERVER_SOCKET","ANDROID_ADB_SERVER_ADDRESS","ANDROID_ADB_SERVER_PORT"})info.Environment.Remove(key);
        info.ArgumentList.Add(AppPaths.IsTest && Environment.GetEnvironmentVariable("PEBBLES_TEST_EMULATOR") == "1" ? "-e" : "-d");
        foreach(var arg in args) info.ArgumentList.Add(arg);
        using var p=Process.Start(info)!;
        var output=p.StandardOutput.ReadToEndAsync();
        var error=p.StandardError.ReadToEndAsync();
        if(!p.WaitForExit(12000)){p.Kill(true);throw new TimeoutException();}
        if(p.ExitCode!=0)throw new IOException("USB unavailable");
        return output.Result.Trim();
    }
    public static string AdbName => OperatingSystem.IsWindows() ? "adb.exe" : "adb";
    /// <summary>Where Android Studio and the usual packages put adb.</summary>
    public static string Adb()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var all = OperatingSystem.IsWindows() ? new[] { Path.Combine(local, "Android", "Sdk", "platform-tools", AdbName) }
            : new[] { Path.Combine(home, "Library", "Android", "sdk", "platform-tools", AdbName), Path.Combine(home, "Android", "Sdk", "platform-tools", AdbName), "/opt/homebrew/bin/adb", "/usr/local/bin/adb", "/usr/bin/adb" };
        return all.FirstOrDefault(File.Exists) ?? all[0];
    }
    private static string UsbSerial(string adb)
    {
        if(!Path.IsPathFullyQualified(adb) || !File.Exists(adb) || !Path.GetFileName(adb).Equals(AdbName,StringComparison.OrdinalIgnoreCase))throw new IOException();
        string serial=Run(adb,"get-serialno");
        if(string.IsNullOrWhiteSpace(serial)||serial=="unknown"||serial.Contains(':'))throw new IOException("Connect the phone by USB cable with wireless debugging off.");
        return serial;
    }
    internal static void Pair(string adb, string destination)
    {
        string serial = UsbSerial(adb);
        using var rsa = Receiver(true);
        File.WriteAllBytes(destination, rsa.ExportSubjectPublicKeyInfo());
        AppPaths.SafeWrite(Config, JsonSerializer.SerializeToUtf8Bytes(new[] { adb, AppPaths.Hash(serial, 32) }), false);
    }

    /// <summary>Eight digits of this PC's key. The phone shows the same ones before it pairs.</summary>
    internal static string Code(byte[] key)
    {
        var n = System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(key)) & long.MaxValue;
        var s = (n % 100_000_000).ToString("D8", System.Globalization.CultureInfo.InvariantCulture);
        return s[..4] + " " + s[4..];
    }
    internal static string Code() { using var rsa = Receiver(); return Code(rsa.ExportSubjectPublicKeyInfo()); }

    internal static void PairPhone(string adb)
    {
        if (!AppPaths.Locked("phone-pair", 100, () =>
        {
            var serial = UsbSerial(adb);
            var receiverFile = AppPaths.File(Guid.NewGuid().ToString("N") + ".der");
            var phoneKeyFile = AppPaths.File(Guid.NewGuid().ToString("N") + ".der");
            try
            {
                Run(adb, "pull", Folder + "/phone_pub.der", phoneKeyFile);
                if (new FileInfo(phoneKeyFile).Length is < 220 or > 1024) throw new InvalidDataException("Invalid phone key.");
                byte[] key = File.ReadAllBytes(phoneKeyFile);
                using var phone = RSA.Create();
                phone.ImportSubjectPublicKeyInfo(key, out var read);
                if (read != key.Length || phone.KeySize < 2048) throw new InvalidDataException("Invalid phone key.");
                var profile = "sha256";
                try
                {
                    if (Run(adb, "shell", "cat", Folder + "/phone_crypto.txt") == "sha1") profile = "sha1";
                }
                catch (IOException) { }
                using var rsa = Receiver(true);
                File.WriteAllBytes(receiverFile, rsa.ExportSubjectPublicKeyInfo());
                if (UsbSerial(adb) != serial) throw new IOException("USB device changed.");
                Run(adb, "push", receiverFile, Folder + "/pending_receiver.der");
                AppPaths.SafeWrite(Config, JsonSerializer.SerializeToUtf8Bytes(new[] { adb, AppPaths.Hash(serial, 32), Convert.ToHexString(SHA256.HashData(key)), profile }), false);
            }
            finally { File.Delete(receiverFile); File.Delete(phoneKeyFile); }
        })) throw new IOException("A pairing is already in progress.");
    }

    internal record Receipt(string Id, string Provider, string Date, bool Pinned)
    {
        public string Label => $"{Provider} · {Date}";
        public string PinLabel => Pinned ? "Unpin" : "Pin";
    }

    internal static (int Received, int Pinned, int? LastSent, List<Receipt> Recent) Receipts(Brain brain)
    {
        using var db = brain.Open();
        const string received = "c.member='' AND EXISTS(SELECT 1 FROM msgs WHERE chat=c.id AND (k='usb/'||c.id OR k LIKE 'usb/'||c.id||'/%'))";
        int count = Convert.ToInt32(Brain.One(db, $"SELECT COUNT(*) FROM chats c WHERE {received}"));
        int pinned = Convert.ToInt32(Brain.One(db, $"SELECT COUNT(*) FROM chats c WHERE {received} AND EXISTS(SELECT 1 FROM marks WHERE k='usb-pin/'||c.id)"));
        var last = Brain.One(db, "SELECT v FROM marks WHERE k='usb-last-sent'");
        using var q = Brain.Cmd(db, $"SELECT c.id,c.source,c.updated,EXISTS(SELECT 1 FROM marks WHERE k='usb-pin/'||c.id) AS pinned FROM chats c WHERE {received} ORDER BY pinned DESC,c.updated DESC,c.id LIMIT 6");
        using var r = q.ExecuteReader();
        var recent = new List<Receipt>();
        while (r.Read())
        {
            var name = r.GetString(1);
            if (name.StartsWith("Phone ", StringComparison.Ordinal)) name = name[6..];
            var date = DateTime.TryParse(r.GetString(2), out var at) ? at.ToString("d MMM · HH:mm") : "Date unavailable";
            recent.Add(new Receipt(r.GetString(0), name, date, r.GetInt64(3) != 0));
        }
        return (count, pinned, last == null ? null : Convert.ToInt32(last), recent);
    }

    internal static void SetPinned(Brain brain, string id, bool pinned)
    {
        using var db = brain.Open();
        Brain.Exec(db, pinned
            ? "INSERT OR IGNORE INTO marks SELECT 'usb-pin/'||c.id,1 FROM chats c WHERE c.id=$id AND EXISTS(SELECT 1 FROM msgs WHERE chat=c.id AND (k='usb/'||c.id OR k LIKE 'usb/'||c.id||'/%'))"
            : "DELETE FROM marks WHERE k='usb-pin/'||$id", ("$id", id));
    }

    internal static bool Accept(Brain brain,byte[] packet)
    {
        if(packet.Length is <413 or >160000)throw new InvalidDataException();
        using var rsa=Receiver();
        byte[] session=rsa.Decrypt(packet[..384],RSAEncryptionPadding.OaepSHA256);
        byte[] plain=new byte[packet.Length-412];
        try {
            using var aes=new AesGcm(session,16);
            aes.Decrypt(packet.AsSpan(384,12),packet.AsSpan(396,plain.Length),packet.AsSpan(packet.Length-16),plain);
            using var doc=JsonDocument.Parse(plain);
            var root=doc.RootElement;
            var source=root.GetProperty("source").GetString();
            if(source=="PairCheck" && root.GetProperty("text").GetString()=="PairCheck")
            {
                Audit("USB verified",0);
                return false;
            }
            if(source is not ("Claude" or "Gemini" or "ChatGPT" or "Perplexity" or "Antigravity" or "Browser" or "Copilot" or "Grok" or "Meta AI"))source="Other";
            var text=Scrubber.Clean(root.GetProperty("text").GetString()??"").Trim();
            if(text.Length is <1 or >32000)throw new InvalidDataException();
            var date=DateTimeOffset.FromUnixTimeMilliseconds(root.GetProperty("time").GetInt64()).LocalDateTime;
            var roles=root.TryGetProperty("roles",out var ro)&&ro.ValueKind==JsonValueKind.String?ro.GetString():null;
            var share=root.TryGetProperty("kind",out var kind)&&kind.ValueKind==JsonValueKind.String&&kind.GetString()=="share";
            if(!PhoneChats.Accept(brain,source!,text,roles,share,date))return false;
            Audit("Phone "+source,1);
            return true;
        } finally { CryptographicOperations.ZeroMemory(session); CryptographicOperations.ZeroMemory(plain); }
    }
    internal static void Verify(Brain brain)
    {
        if (!AppPaths.IsTest || Paired) throw new InvalidOperationException();
        using var rsa = Receiver(true);
        var secret = RandomNumberGenerator.GetBytes(32);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var text = "saffron-inbox-sample";
        var plain = JsonSerializer.SerializeToUtf8Bytes(new { source="Gemini", text, time=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(secret,16);
        aes.Encrypt(nonce,plain,cipher,tag);
        var packet = rsa.Encrypt(secret,RSAEncryptionPadding.OaepSHA256).Concat(nonce).Concat(cipher).Concat(tag).ToArray();
        using (var otherPc = RSA.Create(3072))
        {
            var foreign = otherPc.Encrypt(secret,RSAEncryptionPadding.OaepSHA256).Concat(packet.Skip(384)).ToArray();
            try { Accept(brain,foreign); throw new InvalidDataException("Chat for another PC accepted"); }
            catch (CryptographicException) { }
        }
        packet[^1] ^= 1;
        try { Accept(brain,packet); throw new InvalidDataException("Invalid tag accepted"); }
        catch (CryptographicException) { }
        packet[^1] ^= 1;
        if (!Accept(brain,packet) || Accept(brain,packet)) throw new InvalidDataException("Import or deduplication failed");
        var id = AppPaths.Hash("Phone/Gemini/"+text,24);
        if (brain.For(Access.Start).Get(id)!=null || brain.For(Sections.All).Messages(id).Single().Text!=text)
            throw new InvalidDataException("Permission boundary");
        var receipts = Receipts(brain);
        if (receipts.Received != 1 || receipts.Pinned != 0 || receipts.Recent.Single().Provider != "Gemini")
            throw new InvalidDataException("USB receipt metadata");
        SetPinned(brain, "unknown-chat", true);
        SetPinned(brain, id, true);
        if (Receipts(brain).Pinned != 1 || !Receipts(brain).Recent[0].Pinned)
            throw new InvalidDataException("USB receipt pin");
        SetPinned(brain, id, false);
        if (Receipts(brain).Pinned != 0) throw new InvalidDataException("USB receipt unpin");
        using var db=brain.Open();
        if (Brain.One(db,"SELECT text FROM msgs WHERE chat=$c",("$c",id)) as string != Sections.Locked)
            throw new InvalidDataException("Unexpected plaintext");
        if (File.ReadAllText(AppPaths.File("import-counts.log")).Contains(text)) throw new InvalidDataException("Audit text");
        ExportSchema(db);
        var day=Day(DateTimeOffset.Now);
        var initial=ExportState(db, "test-peer", day);
        if (initial.Today != 0 || initial.Pending != 0) throw new InvalidDataException("Personal chats counted as exportable");
        Brain.Exec(db, "INSERT INTO chats(id,source,session,title,project,updated,n) VALUES('usbfixture','Gemini','test','Fixture','Test',$d,1); INSERT INTO msgs(chat,role,ts,text,k) VALUES('usbfixture','ai',$d,'Test','usbfixture'); INSERT INTO sec SELECT id,chat,'technical','user' FROM msgs WHERE k='usbfixture'", ("$d","2026-12-28 10:00:00"));
        if (ExportState(db, "test-peer", day).Pending != 1) throw new InvalidDataException("Missing pending chat");
        Brain.Exec(db, "INSERT INTO usb_export VALUES('test-peer','usbfixture','2026-12-28 10:00:00:1',$d)", ("$d",day));
        var sent = ExportState(db, "test-peer", day);
        if (sent.Pending != 0 || sent.Today != 1 || ExportState(db, "other-peer", day).Pending != 1)
            throw new InvalidDataException("Export counters or peer isolation");
        Brain.Exec(db, "UPDATE chats SET n=2 WHERE id='usbfixture'");
        if (ExportState(db, "test-peer", day).Pending != 1 || ExportState(db, "test-peer", "2000-01-01").Today != 0)
            throw new InvalidDataException("Revision or day tracking");
        Brain.Exec(db, "DELETE FROM usb_export WHERE peer='test-peer'; DELETE FROM sec WHERE chat='usbfixture'; DELETE FROM msgs WHERE chat='usbfixture'; DELETE FROM chats WHERE id='usbfixture'");
    }
    private static bool Tidied(Brain brain){ using var c=brain.Open(); return Brain.One(c,"SELECT v FROM marks WHERE k='usb-tidy'")!=null; }
    public static string Poll(Brain brain)
    {
        if(!Paired)return "Not paired";
        if(IsPaused)return "Paused";
        using var gate=new Mutex(false,@"Local\PebblesUsb-"+AppPaths.Hash(AppPaths.Data));
        try { if(!gate.WaitOne(0))return "Busy"; }catch(AbandonedMutexException){}
        try{
            var config=JsonSerializer.Deserialize<string[]>(File.ReadAllText(Config))!;
            var adb=config[0];
            bool PairedDevice(){ var s=Run(adb,"get-serialno"); return !s.Contains(':') && AppPaths.Hash(s,32)==config[1]; }
            if(!PairedDevice())return "Different USB device";
            var names=Run(adb,"shell","ls","-1",Folder).Split('\n',StringSplitOptions.TrimEntries);
            var ledger=AppPaths.File("usb-received.ids");
            if(!Tidied(brain))PhoneChats.Tidy(brain);
            var seen=File.Exists(ledger)?File.ReadAllLines(ledger).ToHashSet():new HashSet<string>();
            int count=0, errors=0;
            foreach(var name in names.Where(n=>Regex.IsMatch(n,@"^[0-9a-f-]{36}\.pbu$")&&!seen.Contains(n)).Take(32))
            {
                if(IsPaused||!PairedDevice())break;
                var file=AppPaths.File(Guid.NewGuid().ToString("N")+".pbu");
                try{
                    var remote=Folder+"/"+name;
                    if(!int.TryParse(Run(adb,"shell","stat","-c","%s",remote),out var size)||size is <413 or >160000)throw new InvalidDataException();
                    Run(adb,"pull",remote,file);
                    if(!PairedDevice()||IsPaused)break;
                    if(Accept(brain,File.ReadAllBytes(file)))count++;
                    File.AppendAllText(ledger,name+"\n");
                    try{Run(adb,"shell","rm","-f",remote);}catch{}
                }catch(Exception){errors++;}
                finally {File.Delete(file);}
            }
            if(File.Exists(ledger)){ var lines=File.ReadAllLines(ledger); if(lines.Length>5000) File.WriteAllLines(ledger,lines.TakeLast(3000)); }
            var queued = Run(adb, "shell", "ls", "-1", Folder).Split('\n', StringSplitOptions.TrimEntries)
                .Count(n => Regex.IsMatch(n, @"^[0-9a-f-]{36}\.pbu$"));
            using (var db = brain.Open())
                Brain.Exec(db, "INSERT OR REPLACE INTO marks VALUES($k,$n)", ("$k","usb-queue/"+(config.ElementAtOrDefault(2) ?? "")), ("$n",queued));
            if (!IsPaused && PairedDevice()) TrySendSummary(brain, config, queued);
            return $"USB · {count} new · {queued} waiting · {errors} unreadable";
        }catch(Exception){return "Waiting for paired USB phone";}
        finally {gate.ReleaseMutex();}
    }

    private const string Exportable = """
        c.pending=0 AND c.member='' AND c.source NOT IN ('GitHub','LinkedIn') AND c.title NOT IN ($locked,$hidden)
        AND EXISTS(SELECT 1 FROM sec WHERE chat=c.id AND s IN ('technical','professional','study'))
        AND NOT EXISTS(SELECT 1 FROM sec WHERE chat=c.id AND s='personal')
        """;
    private static string Peer() => Paired
        ? JsonSerializer.Deserialize<string[]>(File.ReadAllText(Config))?.ElementAtOrDefault(2) ?? "" : "";
    private static void ExportSchema(Microsoft.Data.Sqlite.SqliteConnection db) =>
        Brain.Exec(db, "CREATE TABLE IF NOT EXISTS usb_export(peer TEXT NOT NULL,chat TEXT NOT NULL,revision TEXT NOT NULL,day TEXT NOT NULL,PRIMARY KEY(peer,chat))");
    private static string Day(DateTimeOffset now) => now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    private sealed record TransferState(int Today, int Pending, int? Queued);
    private static int ReceivedToday()
    {
        var audit = AppPaths.File("import-counts.log");
        if (!File.Exists(audit)) return 0;
        try
        {
            return File.ReadLines(audit).Select(line => line.Split('\t'))
                .Count(parts => parts.Length == 3 && parts[1].StartsWith("Phone ", StringComparison.Ordinal)
                    && parts[1] != "Phone View Push" && parts[2] == "1"
                    && DateTimeOffset.TryParse(parts[0], out var time) && time.LocalDateTime.Date == DateTime.Today);
        }
        catch (IOException) { return 0; }
    }
    private static TransferState ExportState(Microsoft.Data.Sqlite.SqliteConnection db, string peer, string day)
    {
        var today = Convert.ToInt32(Brain.One(db, "SELECT count(*) FROM usb_export WHERE peer=$p AND day=$d", ("$p",peer), ("$d",day)));
        var pending = Convert.ToInt32(Brain.One(db, $"""
            SELECT count(*) FROM chats c
            LEFT JOIN usb_export u ON u.peer=$p AND u.chat=c.id AND u.revision=(c.updated||':'||c.n)
            WHERE {Exportable} AND u.chat IS NULL
            """, ("$p",peer), ("$locked",Sections.LockedTitle), ("$hidden",Brain.HiddenTitle)));
        var queued = Brain.One(db, "SELECT v FROM marks WHERE k=$k", ("$k","usb-queue/"+peer));
        return new TransferState(today, pending, queued == null ? null : Convert.ToInt32(queued));
    }
    internal static string TransferSummary(Brain brain)
    {
        var day = Day(DateTimeOffset.Now);
        using var db = brain.Open();
        ExportSchema(db);
        var state = ExportState(db, Peer(), day);
        return $"Today · {state.Today:N0} tracked sends to Android · {ReceivedToday():N0} received from Android · {state.Pending:N0} eligible, unshared or updated" +
            (state.Queued is int queued ? $"\nPhone queue at last USB check · {queued:N0}" : "\nPhone queue · Connect by USB to check");
    }

    private static RSA ReadPhoneKey(string[] config, string tempKey)
    {
        Run(config[0], "pull", Folder + "/phone_pub.der", tempKey);
        if (new FileInfo(tempKey).Length is < 220 or > 1024) throw new InvalidDataException("Phone public key");
        byte[] key = File.ReadAllBytes(tempKey);
        if (config.Length < 3 || Convert.ToHexString(SHA256.HashData(key)) != config[2])
            throw new InvalidDataException("Pair phone again to confirm the viewer key.");
        var rsa = RSA.Create();
        try { rsa.ImportSubjectPublicKeyInfo(key, out _); return rsa; }
        catch { rsa.Dispose(); throw; }
    }

    private static void SealForPhone(RSA phone, string[] config, byte[] payload, string file)
    {
        var aesKey = RandomNumberGenerator.GetBytes(32);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var cipher = new byte[payload.Length];
            var tag = new byte[16];
            using var aes = new AesGcm(aesKey, 16);
            aes.Encrypt(nonce, payload, cipher, tag);
            var padding = config.ElementAtOrDefault(3) == "sha1" ? RSAEncryptionPadding.OaepSHA1 : RSAEncryptionPadding.OaepSHA256;
            var wrapped = phone.Encrypt(aesKey, padding);
            using var stream = File.Create(file);
            stream.Write(BitConverter.GetBytes((ushort)wrapped.Length));
            stream.Write(wrapped);
            stream.Write(nonce);
            stream.Write(cipher);
            stream.Write(tag);
        }
        finally { CryptographicOperations.ZeroMemory(aesKey); }
    }

    private static void TrySendSummary(Brain brain, string[] config, int queued)
    {
        if (config.Length < 4) return;
        string tempKey = AppPaths.File(Guid.NewGuid().ToString("N") + ".der");
        string local = AppPaths.File(Guid.NewGuid().ToString("N") + ".pbc");
        string remote = Folder + "/laptop_summary.pbc";
        try
        {
            var now = DateTimeOffset.Now;
            using var db = brain.Open();
            ExportSchema(db);
            var day = Day(now);
            var state = ExportState(db, config[2], day);
            var received = ReceivedToday();
            var stamp = int.Parse(AppPaths.Hash($"{config[2]}/{day}/{state.Today}/{state.Pending}/{queued}/{received}/{now.Hour}", 7), System.Globalization.NumberStyles.HexNumber);
            if (Convert.ToInt32(Brain.One(db, "SELECT v FROM marks WHERE k='usb-summary-state'") ?? -1) == stamp) return;
            using var phone = ReadPhoneKey(config, tempKey);
            var payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                generated = now.ToString("d MMM, HH:mm"), day, sentToday = state.Today,
                pending = state.Pending, receivedToday = received, queued
            });
            SealForPhone(phone, config, payload, local);
            if (AppPaths.Hash(UsbSerial(config[0]), 32) != config[1] || IsPaused) return;
            Run(config[0], "push", local, remote + ".tmp");
            if (AppPaths.Hash(UsbSerial(config[0]), 32) != config[1] || IsPaused) return;
            Run(config[0], "shell", "mv", remote + ".tmp", remote);
            Brain.Exec(db, "INSERT OR REPLACE INTO marks VALUES('usb-summary-state',$v)", ("$v",stamp));
        }
        catch (Exception error) { Log.Write(error); }
        finally { File.Delete(tempKey); File.Delete(local); }
    }

    public static string PushChatsToPhone(Brain brain)
    {
        if (!Paired) return "Not paired";
        if (IsPaused) return "Paused";
        using var gate = new Mutex(false, @"Local\PebblesUsb-" + AppPaths.Hash(AppPaths.Data));
        try { if (!gate.WaitOne(0)) return "Busy"; } catch (AbandonedMutexException) { }
        var tmpPub = AppPaths.File(Guid.NewGuid().ToString("N") + ".der");
        var tmpPkg = AppPaths.File(Guid.NewGuid().ToString("N") + ".pbc");
        try
        {
            var config = JsonSerializer.Deserialize<string[]>(File.ReadAllText(Config))!;
            var adb = config[0];
            var serial = Run(adb, "get-serialno");
            if (serial.Contains(':') || AppPaths.Hash(serial, 32) != config[1]) return "Different USB device";
            try { Run(adb, "pull", Folder + "/phone_pub.der", tmpPub); }
            catch { return "Open Pebbles on phone once to pair phone viewer key"; }
            if (!File.Exists(tmpPub) || new FileInfo(tmpPub).Length is < 90 or > 4096) return "Phone key missing";

            byte[] phoneKey = File.ReadAllBytes(tmpPub);
            if (config.Length < 3 || Convert.ToHexString(SHA256.HashData(phoneKey)) != config[2])
                return "Phone viewer key changed. Pair phone again.";
            using var phoneRsa = RSA.Create();
            phoneRsa.ImportSubjectPublicKeyInfo(phoneKey, out _);

            // Strictly non-Personal, scrubbed recent chats & project briefs only
            var safeBrain = brain.For(new[] { Sections.Technical, Sections.Professional, Sections.Study });
            var now = DateTimeOffset.Now;
            var day = Day(now);
            var peer = config[2];
            using var db = brain.Open();
            ExportSchema(db);
            var state = ExportState(db, peer, day);
            var send = new List<(string Id, string Revision, bool WasToday, bool WasPending)>();
            using (var query = Brain.Cmd(db, $"""
                SELECT c.id,c.updated||':'||c.n,u.day,u.revision
                FROM chats c LEFT JOIN usb_export u ON u.peer=$p AND u.chat=c.id
                WHERE {Exportable}
                ORDER BY (u.revision IS NULL OR u.revision<>(c.updated||':'||c.n)) DESC,c.updated DESC,c.id LIMIT 40
                """, ("$p",peer), ("$locked",Sections.LockedTitle), ("$hidden",Brain.HiddenTitle)))
            using (var rows = query.ExecuteReader())
                while (rows.Read())
                {
                    string revision = rows.GetString(1);
                    send.Add((rows.GetString(0), revision, !rows.IsDBNull(2) && rows.GetString(2) == day,
                        rows.IsDBNull(3) || rows.GetString(3) != revision));
                }

            var logged = new List<(string Id, string Revision, bool WasToday, bool WasPending)>();
            var outChats = new List<object>();
            foreach (var item in send)
            {
                if (safeBrain.Get(item.Id) is not { } ch || ch.Title == Sections.LockedTitle || ch.Title == Brain.HiddenTitle) continue;
                if (Brain.One(db, "SELECT 1 FROM sec WHERE chat=$i AND s='personal' LIMIT 1", ("$i", item.Id)) != null) continue;
                var msgs = safeBrain.Messages(ch.Id)
                    .Where(m => m.Text != Sections.Locked)
                    .TakeLast(6)
                    .Select(m => new
                    {
                        r = m.Role == "user" ? "You" : m.Role == "note" ? "Note" : "AI",
                        t = Brain.First(Scrubber.ForShare(m.Text), 420)
                    })
                    .ToList();
                if (msgs.Count == 0) continue;
                logged.Add(item);
                outChats.Add(new
                {
                    id = ch.Id,
                    title = Brain.First(Scrubber.ForShare(ch.Title), 90),
                    project = Brain.First(Scrubber.ForShare(ch.Project), 100),
                    source = ch.Source,
                    when = ch.When,
                    count = ch.Count,
                    msgs
                });
            }

            if (outChats.Count == 0) return "No eligible chats to send";
            var payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                generated = now.ToString("d MMM, HH:mm"), createdMs = now.ToUnixTimeMilliseconds(),
                expiresMs = now.AddHours(24).ToUnixTimeMilliseconds(), day,
                sentToday = state.Today + logged.Count(x => !x.WasToday),
                pending = Math.Max(0, state.Pending - logged.Count(x => x.WasPending)), chats = outChats
            });
            SealForPhone(phoneRsa, config, payload, tmpPkg);
            {
                if (UsbSerial(adb) != serial || IsPaused) return "USB device changed or sync paused";
                string remote = Folder + $"/laptop_chats-{now.ToUnixTimeMilliseconds()}-{Guid.NewGuid():N}.pbc";
                var stage = remote + ".tmp";
                try
                {
                    Run(adb, "push", tmpPkg, stage);
                    if (UsbSerial(adb) != serial || IsPaused) return "USB device changed or sync paused";
                    Run(adb, "shell", "mv", stage, remote);
                }
                finally
                {
                    try { if (UsbSerial(adb) == serial) Run(adb, "shell", "rm", "-f", stage); } catch (Exception) { }
                }
                using (var tx = db.BeginTransaction())
                {
                    foreach (var sent in logged)
                    {
                        using var put = Brain.Cmd(db, "INSERT OR REPLACE INTO usb_export VALUES($p,$i,$r,$d)",
                            ("$p",peer), ("$i",sent.Id), ("$r",sent.Revision), ("$d",day));
                        put.Transaction = tx;
                        put.ExecuteNonQuery();
                    }
                    using var count = Brain.Cmd(db, "INSERT OR REPLACE INTO marks VALUES('usb-last-sent',$n)", ("$n",outChats.Count));
                    count.Transaction = tx;
                    count.ExecuteNonQuery();
                    tx.Commit();
                }
                Audit("Phone View Push", outChats.Count);
                return $"Pushed {outChats.Count} encrypted chats to phone";
            }
        }
        catch (Exception) { return "Waiting for paired USB phone"; }
        finally
        {
            try { File.Delete(tmpPub); } catch { }
            try { File.Delete(tmpPkg); } catch { }
            try { gate.ReleaseMutex(); } catch { }
        }
    }
    public static void Watch(Brain b)
    {
        using var gate=new Mutex(true,@"Local\PebblesPhoneWatch-"+AppPaths.Hash(AppPaths.Data),out var first);
        if(!first)return;
        while(Paired)
        {
            try{File.WriteAllText(AppPaths.File("usb-status.txt"),DateTime.Now.ToString("g")+" · "+Poll(b));}catch(IOException){}
            Thread.Sleep(60000);
        }
    }
}
