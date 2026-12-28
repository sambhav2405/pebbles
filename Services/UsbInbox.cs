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
        info.ArgumentList.Add("-d");
        foreach(var arg in args) info.ArgumentList.Add(arg);
        using var p=Process.Start(info)!;
        var output=p.StandardOutput.ReadToEndAsync();
        var error=p.StandardError.ReadToEndAsync();
        if(!p.WaitForExit(12000)){p.Kill(true);throw new TimeoutException();}
        if(p.ExitCode!=0)throw new IOException("USB unavailable");
        return output.Result.Trim();
    }
    private static string UsbSerial(string adb)
    {
        if(!Path.IsPathFullyQualified(adb) || !File.Exists(adb) || !Path.GetFileName(adb).Equals("adb.exe",StringComparison.OrdinalIgnoreCase))throw new IOException();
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
                using var rsa = Receiver(true);
                File.WriteAllBytes(receiverFile, rsa.ExportSubjectPublicKeyInfo());
                if (UsbSerial(adb) != serial) throw new IOException("USB device changed.");
                Run(adb, "push", receiverFile, Folder + "/pending_receiver.der");
                AppPaths.SafeWrite(Config, JsonSerializer.SerializeToUtf8Bytes(new[] { adb, AppPaths.Hash(serial, 32), Convert.ToHexString(SHA256.HashData(key)) }), false);
            }
            finally { File.Delete(receiverFile); File.Delete(phoneKeyFile); }
        })) throw new IOException("A pairing is already in progress.");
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
            var id=AppPaths.Hash("Phone/"+source+"/"+text,24);
            var key="usb/"+id;
            using var db=brain.Open();
            using var tx=db.BeginTransaction();
            int X(string sql,params (string,object?)[] args)
            {
                using var q=Brain.Cmd(db,sql,args);q.Transaction=tx;return q.ExecuteNonQuery();
            }
            if(X("INSERT OR IGNORE INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n) VALUES($i,$s,$i,$l,'Phone',1,'',$t,$t,1)",
                ("$i",id),("$s","Phone "+source),("$l",Sections.LockedTitle),("$t",Brain.D(date)))==0)return false;
            X("INSERT INTO msgs(chat,role,ts,text,k) VALUES($i,'user',$t,$l,$k)",("$i",id),("$t",Brain.D(date)),("$l",Sections.Locked),("$k",key));
            X("INSERT INTO sec SELECT id,chat,'personal','user' FROM msgs WHERE k=$k",("$k",key));
            X("INSERT INTO sealed VALUES($k,$i,$b),('title/'||$i,$i,$a)",("$k",key),("$i",id),("$b",Sections.Shut(text)),("$a",Sections.Shut(source+" · "+date.ToString("yyyy-MM-dd HH:mm"))));
            tx.Commit();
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
        packet[^1] ^= 1;
        try { Accept(brain,packet); throw new InvalidDataException("Invalid tag accepted"); }
        catch (CryptographicException) { }
        packet[^1] ^= 1;
        if (!Accept(brain,packet) || Accept(brain,packet)) throw new InvalidDataException("Import or deduplication failed");
        var id = AppPaths.Hash("Phone/Gemini/"+text,24);
        if (brain.For(Access.Start).Get(id)!=null || brain.For(Sections.All).Messages(id).Single().Text!=text)
            throw new InvalidDataException("Permission boundary");
        using var db=brain.Open();
        if (Brain.One(db,"SELECT text FROM msgs WHERE chat=$c",("$c",id)) as string != Sections.Locked)
            throw new InvalidDataException("Unexpected plaintext");
        if (File.ReadAllText(AppPaths.File("import-counts.log")).Contains(text)) throw new InvalidDataException("Audit text");
    }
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
            return $"USB · {count} new · {errors} unreadable";
        }catch(Exception){return "Waiting for paired USB phone";}
        finally {gate.ReleaseMutex();}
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
                return "Phone viewer key changed. Pair Android again.";
            using var phoneRsa = RSA.Create();
            phoneRsa.ImportSubjectPublicKeyInfo(phoneKey, out _);

            // Strictly non-Personal, scrubbed recent chats & project briefs only
            var safeBrain = brain.For(new[] { Sections.Technical, Sections.Professional, Sections.Study });
            var chats = safeBrain.List("c.member='' AND c.source NOT IN ('GitHub','LinkedIn')", 40);
            var outChats = new List<object>();
            foreach (var ch in chats)
            {
                if (ch.Title == Sections.LockedTitle || ch.Title == Brain.HiddenTitle) continue;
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
                outChats.Add(new
                {
                    id = ch.Id,
                    title = Brain.First(Scrubber.ForShare(ch.Title), 90),
                    project = ch.Project,
                    source = ch.Source,
                    when = ch.When,
                    count = ch.Count,
                    msgs
                });
            }

            var payload = JsonSerializer.SerializeToUtf8Bytes(new { generated = DateTime.Now.ToString("d MMM, HH:mm"), chats = outChats });
            var aesKey = RandomNumberGenerator.GetBytes(32);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var cipher = new byte[payload.Length];
            var tag = new byte[16];
            try
            {
                using var aes = new AesGcm(aesKey, 16);
                aes.Encrypt(nonce, payload, cipher, tag);
                var wrapped = phoneRsa.Encrypt(aesKey, RSAEncryptionPadding.OaepSHA256);
                using (var fs = File.Create(tmpPkg))
                {
                    fs.Write(BitConverter.GetBytes((ushort)wrapped.Length));
                    fs.Write(wrapped);
                    fs.Write(nonce);
                    fs.Write(cipher);
                    fs.Write(tag);
                }
                Run(adb, "push", tmpPkg, Folder + "/laptop_chats.pbc");
                Audit("Phone View Push", outChats.Count);
                return $"Pushed {outChats.Count} encrypted chats to phone";
            }
            finally { CryptographicOperations.ZeroMemory(aesKey); }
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
