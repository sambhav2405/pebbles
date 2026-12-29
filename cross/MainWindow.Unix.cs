using System.Diagnostics;
using System.Security.Cryptography;
using Pebbles.Cross;
using Pebbles.Services;

namespace Pebbles.Cross
{
    /// <summary>The key of the vault, made from a password that is stored nowhere. The file is salt, nonce, tag and the encrypted keys.</summary>
    internal sealed class VaultPassword : IDisposable
    {
        private const int Salt = 16, Nonce = 12, Tag = 16, Head = Salt + Nonce + Tag, Max = 50_000_000; internal const int Shortest = 10;
        private readonly byte[] _salt = new byte[Salt], _key; internal static VaultPassword? Now { get; private set; } internal static string File => AppPaths.File("vault.dat"); internal static bool Exists => System.IO.File.Exists(File); internal bool Existed { get; }
        private VaultPassword(string password)
        {
            if (Exists) { using var f = System.IO.File.OpenRead(File); f.ReadExactly(_salt); Existed = true; }
            else { if (password.Length < Shortest) throw new ArgumentException($"Use at least {Shortest} characters."); RandomNumberGenerator.Fill(_salt); }
            _key = Rfc2898DeriveBytes.Pbkdf2(password, _salt, 600_000, HashAlgorithmName.SHA256, 32);
        }
        /// <returns>False when the password is wrong.</returns>
        internal static bool Use(string password)
        {
            var k = new VaultPassword(password);
            if (k.Existed) try { CryptographicOperations.ZeroMemory(k.Open(File)); } catch (CryptographicException) { k.Dispose(); return false; }
            Now?.Dispose(); Now = k; if (!k.Existed) try { new VaultService().Initialize(); } catch { Forget(); throw; }
            return true;
        }
        internal static void Forget() { Now?.Dispose(); Now = null; }
        internal byte[] Open(string path)
        {
            var d = System.IO.File.ReadAllBytes(path); if (d.Length < Head || d.Length > Max) throw new InvalidDataException("The vault file is damaged."); if (!d.AsSpan(0, Salt).SequenceEqual(_salt)) throw new CryptographicException("The vault was made with another password.");
            var o = new byte[d.Length - Head]; using var g = new AesGcm(_key, Tag); g.Decrypt(d.AsSpan(Salt, Nonce), d.AsSpan(Head), d.AsSpan(Salt + Nonce, Tag), o, _salt); return o;
        }
        internal byte[] Seal(byte[] data)
        {
            if (data.Length > Max - Head) throw new InvalidDataException("The vault is full."); var o = new byte[Head + data.Length]; _salt.CopyTo(o, 0); RandomNumberGenerator.Fill(o.AsSpan(Salt, Nonce));
            using var g = new AesGcm(_key, Tag); g.Encrypt(o.AsSpan(Salt, Nonce), data, o.AsSpan(Head), o.AsSpan(Salt + Nonce, Tag), _salt); return o;
        }
        public void Dispose() => CryptographicOperations.ZeroMemory(_key);
    }
}

namespace Pebbles
{
    /// <summary>What macOS and Linux do differently. MainWindow.Windows.cs has the same calls for Windows.</summary>
    public partial class MainWindow
    {
        private async Task<bool> IsOwner(string why, Action<string> say)
        {
            bool make = !VaultPassword.Exists; var info = new TextBlock { Theme = Look1("Sub"), FontSize = 14, Margin = new(0, 0, 0, 12), Text = make ? $"Choose a password for Pebbles, at least {VaultPassword.Shortest} characters. It protects your vault. It is not stored, so nobody can bring it back." : "Your Pebbles password" };
            var one = new PasswordBox { MaxLength = 512 }; var two = new PasswordBox { MaxLength = 512, IsVisible = make, Margin = new(0, 8, 0, 0) }; AutomationProperties.SetName(one, "Password"); AutomationProperties.SetName(two, "Password again"); if (make) { one.Watermark = "Password"; two.Watermark = "Password again"; }
            var ok = new Button { Content = make ? "Save password" : "Unlock", Theme = Look1("Main"), IsDefault = true }; var no = new Button { Content = "Cancel", Theme = Look1("Btn"), IsCancel = true, Margin = new(0, 0, 8, 0) };
            var w = new AppWindow { Title = "Pebbles", Width = 420, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = (IBrush)this.FindResource("Bg")!, Owner = this,
                Content = new StackPanel { Margin = new(26, 22), Children = { new TextBlock { Text = why, Theme = Look1("H2"), TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 6) }, info, one, two, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 18, 0, 0), Children = { no, ok } } } } };
            bool good = false; no.Click += (_, _) => w.Close(); w.Opened += (_, _) => one.Focus();
            ok.Click += async (_, _) =>
            {
                var p = one.Text; if (make && p.Length < VaultPassword.Shortest) { info.Text = $"Use at least {VaultPassword.Shortest} characters."; return; } if (make && p != two.Text) { info.Text = "The two passwords are not the same."; return; } if (p == "") return;
                ok.IsEnabled = false; try { good = await Task.Run(() => VaultPassword.Use(p)); } catch (Exception x) { Log.Write(x); info.Text = x.Message; return; } finally { ok.IsEnabled = true; }
                one.Clear(); two.Clear(); if (good) w.Close(); else { info.Text = "This password is wrong."; one.Focus(); }
            };
            w.ShowDialog(); await Task.Yield(); return good;
        }
        private ControlTheme Look1(string k) => (ControlTheme)this.FindResource(k)!;
        private static void SetSecret(string v) => Paste.SetText(v);
        private static void Start(string exe, params string[] args) { var i = new ProcessStartInfo(exe) { UseShellExecute = false }; foreach (var a in args) i.ArgumentList.Add(a); using var p = Process.Start(i); }
        private static void OpenPath(string dir) => Start(OperatingSystem.IsMacOS() ? "open" : OperatingSystem.IsWindows() ? "explorer.exe" : "xdg-open", dir);
        internal static void ShowFile(string file) { if (OperatingSystem.IsMacOS()) Start("open", "-R", file); else OpenPath(Path.GetDirectoryName(file)!); }
        private static void RunInTerminal(string exe, string args, string dir)
        {
            static string Q(string s) => "'" + s.Replace("'", "'\\''") + "'"; var cmd = $"cd {Q(dir)} && {Q(exe)}{args}";
            if (OperatingSystem.IsMacOS()) { Start("osascript", "-e", "tell application \"Terminal\" to do script \"" + cmd.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"", "-e", "tell application \"Terminal\" to activate"); return; }
            var have = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator); foreach (var (t, a) in new[] { ("x-terminal-emulator", new[] { "-e" }), ("gnome-terminal", new[] { "--" }), ("konsole", new[] { "-e" }), ("xfce4-terminal", new[] { "-x" }), ("xterm", new[] { "-e" }) })
                if (have.Any(d => d != "" && File.Exists(Path.Combine(d, t)))) { Start(t, a.Concat(new[] { "sh", "-c", cmd + "; exec ${SHELL:-sh}" }).ToArray()); return; }
            throw new InvalidOperationException("No terminal was found. Run this in your own: " + cmd);
        }
        private static void GiveBackMemory() { }
        private void WatchUsb() { } // looked at every 45 seconds
        private void AskMic_Click(object? s, RoutedEventArgs e) { }
        private ColumnDefinition ProjectCol => Browse.ColumnDefinitions[0]; private ColumnDefinition ReaderCol => Browse.ColumnDefinitions[2]; private RowDefinition PickLow => PickRows.RowDefinitions[1];
        private static Process? _awake;
        private static void Awake(bool on) { try { if (_awake is { HasExited: false }) _awake.Kill(); _awake?.Dispose(); _awake = on && OperatingSystem.IsMacOS() ? Process.Start(new ProcessStartInfo("caffeinate", $"-i -w {Environment.ProcessId}") { UseShellExecute = false }) : null; } catch (Exception e) { Log.Write(e); } }
        private bool SetKey() => Shortcut.Set(_b.Settings().RefineKey); internal static int KeyHits;
        private void StartKey()
        {
            AskMicBtn.IsVisible = false; // speech to text comes from Windows
            void Read() { KeyHits++; if (!AppPaths.IsTest && _refining == null) _ = RefineNow(true); } Shortcut.Start(Read); File.Delete(Shortcut.Word);
            var look = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; look.Tick += (_, _) => // a second start of Pebbles says here what it was started for
            {
                try { if (!File.Exists(Shortcut.Word)) return; var w = File.ReadAllText(Shortcut.Word); File.Delete(Shortcut.Word); if (w == "read") Read(); else { if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Show(); Activate(); } } catch (IOException) { }
            }; look.Start(); Closed += (_, _) => look.Stop(); if (!SetKey()) Log.Write(new IOException("The shortcut could not be set."));
        }

        /// <summary>For the tests and the guide: every page as a picture, with made-up chats.</summary>
        public async Task Pictures(string dir, Action done)
        {
            async Task Snap(string n, int wait = 700) { await Task.Delay(wait); var b = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height)); b.Render(this); b.Save(Path.Combine(dir, n + ".png")); if (Toast.Opacity > 0 && n != "cross-vault-open") throw new InvalidOperationException($"{n} says: {ToastText.Text}"); }
            try
            {
                for (int i = 0; i < 100 && ChatList.ItemCount == 0; i++) await Task.Delay(200);
                if (Environment.GetEnvironmentVariable("PEBBLES_KEY") == "1") // the test presses the shortcut and starts Pebbles a second time
                {
                    File.WriteAllText(Path.Combine(dir, "key-ready.txt"), SetKey() ? "set" : "not set"); for (int i = 0; i < 100 && !File.Exists(Path.Combine(dir, "key-done.txt")); i++) { File.WriteAllText(Path.Combine(dir, "key-hits.txt"), KeyHits.ToString()); await Task.Delay(200); } return;
                }
                NavHome.IsChecked = true; ChatList.SelectedIndex = 0; await Snap("cross-chats", 1500); NavProjects.IsChecked = true; await Snap("cross-projects", 1200); NavMap.IsChecked = true; await Snap("cross-map", 1500);
                NavAbout.IsChecked = true; await Snap("cross-about", 1200); NavTeam.IsChecked = true; await Snap("cross-team"); NavVault.IsChecked = true; await Snap("cross-vault"); NavGuide.IsChecked = true; await Snap("cross-guide"); NavSettings.IsChecked = true;
                foreach (var (n, t) in new[] { ("apps", TabApps), ("privacy", NavPrivacy), ("browser", TabBrowser), ("local", TabLocal), ("accounts", NavAccounts), ("this", TabThis) }) { t.IsChecked = true; await Snap("cross-settings-" + n, 900); }
                NavAsk.IsChecked = true; await Snap("cross-ask", 1200); await Asking("How do customers sign in now?"); await Snap("cross-answer", 1500);
                // the vault with its password, the way a person does it
                NavVault.IsChecked = true; foreach (var typed in new[] { "made-up password 1", "a wrong password", "made-up password 1" })
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => Unlock_Click(this, new RoutedEventArgs())); Window? d = null; for (int i = 0; i < 50 && (d = OwnedWindows.FirstOrDefault()) == null; i++) await Task.Delay(100); var parts = ((StackPanel)d!.Content!).Children; await Task.Delay(300);
                    if (!File.Exists(Path.Combine(dir, "cross-password.png"))) { var b = new RenderTargetBitmap(new PixelSize((int)d.Bounds.Width, (int)d.Bounds.Height)); b.Render(d); b.Save(Path.Combine(dir, "cross-password.png")); }
                    foreach (var x in parts.OfType<PasswordBox>()) x.Text = typed; var row = ((StackPanel)parts[^1]).Children; row[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(2500); bool right = typed != "a wrong password";
                    if (VaultOpen.IsVisible != right) throw new InvalidOperationException($"The vault is {(right ? "still locked" : "open")} after: {typed}"); if (!right) { row[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(300); continue; }
                    if (VaultList.ItemCount == 0) { VaultLabel.Text = "test key"; VaultValue.Text = "made-up-value-77"; VaultAdd_Click(this, new RoutedEventArgs()); await Task.Delay(500); } if (VaultList.ItemCount != 1) throw new InvalidOperationException("The key is not in the list");
                    await Snap("cross-vault-open"); LockVault(); if (VaultPassword.Now != null) throw new InvalidOperationException("The password was not forgotten");
                }
            }
            catch (Exception x) { File.WriteAllText(Path.Combine(dir, "cross-failed.txt"), x.ToString()); }
            finally { done(); }
        }

        private static string AutoFile => OperatingSystem.IsMacOS() ? Path.Combine(AppPaths.Home, "Library", "LaunchAgents", "io.github.sambhav2405.pebbles.plist") : Path.Combine(AppPaths.Home, ".config", "autostart", "pebbles.desktop");
        private static bool StartsWithWindows() => File.Exists(AutoFile);
        private void AutoStart_Click(object? s, RoutedEventArgs e) => Try(() =>
        {
            if (AutoStart.IsChecked != true) { File.Delete(AutoFile); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(AutoFile)!); var exe = Services.Connect.Exe;
            File.WriteAllText(AutoFile, OperatingSystem.IsMacOS()
                ? $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n<plist version=\"1.0\"><dict><key>Label</key><string>io.github.sambhav2405.pebbles</string><key>ProgramArguments</key><array><string>{System.Security.SecurityElement.Escape(exe)}</string><string>--background</string></array><key>RunAtLoad</key><true/></dict></plist>\n"
                : $"[Desktop Entry]\nType=Application\nName=Pebbles\nExec=\"{exe}\" --background\nX-GNOME-Autostart-enabled=true\n");
        });
    }
}
