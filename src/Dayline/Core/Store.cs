using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Dayline
{
    // DAYLINE_HOME redirects every path and the startup entry, so tests never touch the real ones.
    static class Paths
    {
        static readonly string Home = Environment.GetEnvironmentVariable("DAYLINE_HOME");

        public static bool IsTest { get { return !string.IsNullOrEmpty(Home); } }
        public static bool IsMac { get { return OperatingSystem.IsMacOS(); } }

        static string MacSupport { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support"); } }

        // Windows keeps the same folders the earlier Dayline.exe used, so settings and to-dos carry over.
        public static string Data
        {
            get
            {
                if (IsTest) return Path.Combine(Home, "roaming", "Dayline");
                if (IsMac) return Path.Combine(MacSupport, "Dayline");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Dayline");
            }
        }

        public static string Cache
        {
            get
            {
                if (IsTest) return Path.Combine(Home, "local", "Dayline", "cache");
                if (IsMac) return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Caches", "Dayline");
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dayline-cache");   // the installer owns %LOCALAPPDATA%\Dayline
            }
        }
    }

    // Calendar links grant read access and the cache holds event details, so both are encrypted.
    // Windows: DPAPI, tied to this Windows account (the same as earlier versions).
    // Mac: AES-GCM with a key kept in the login Keychain. Elsewhere and in tests: a key file only this user can read.
    static class Vault
    {
        static byte[] key;
        static readonly object gate = new object();
        static readonly byte[] Magic = { (byte)'D', (byte)'L', (byte)'V', 1 };

        public static byte[] Protect(byte[] plain)
        {
            if (OperatingSystem.IsWindows() && !Paths.IsTest) return ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
            byte[] nonce = RandomNumberGenerator.GetBytes(12), tag = new byte[16], cipher = new byte[plain.Length];
            using (var aes = new AesGcm(Key(), 16)) aes.Encrypt(nonce, plain, cipher, tag);
            return Magic.Concat(nonce).Concat(tag).Concat(cipher).ToArray();
        }

        public static byte[] Unprotect(byte[] sealedBytes)
        {
            if (OperatingSystem.IsWindows() && !Paths.IsTest) return ProtectedData.Unprotect(sealedBytes, null, DataProtectionScope.CurrentUser);
            if (sealedBytes.Length < 32 || !sealedBytes.Take(4).SequenceEqual(Magic)) throw new CryptographicException("Not a Dayline vault file.");
            byte[] nonce = sealedBytes.Skip(4).Take(12).ToArray(), tag = sealedBytes.Skip(16).Take(16).ToArray(), cipher = sealedBytes.Skip(32).ToArray();
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(Key(), 16)) aes.Decrypt(nonce, cipher, tag, plain);
            return plain;
        }

        static byte[] Key()
        {
            lock (gate)
            {
                if (key != null) return key;
                if (Paths.IsMac && !Paths.IsTest) key = KeychainKey();
                return key ?? (key = FileKey());
            }
        }

        static byte[] KeychainKey()
        {
            try
            {
                string hex = Run("security", "find-generic-password", "-s", "Dayline", "-a", "vault", "-w");
                if (hex != null && hex.Trim().Length == 64) return Convert.FromHexString(hex.Trim());
                byte[] fresh = RandomNumberGenerator.GetBytes(32);
                if (Run("security", "add-generic-password", "-U", "-s", "Dayline", "-a", "vault", "-w", Convert.ToHexString(fresh)) != null) return fresh;
            }
            catch (Exception) { }
            return null;
        }

        static string Run(string file, params string[] args)
        {
            var info = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string a in args) info.ArgumentList.Add(a);
            using (Process p = Process.Start(info))
            {
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(10000);
                return p.ExitCode == 0 ? output : null;
            }
        }

        static byte[] FileKey()
        {
            string file = Path.Combine(Paths.Data, ".vault-key");
            if (File.Exists(file)) { byte[] k = File.ReadAllBytes(file); if (k.Length == 32) return k; }
            Directory.CreateDirectory(Paths.Data);
            byte[] fresh = RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(file, fresh);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return fresh;
        }
    }

    // A place on screen, in device-independent pixels.
    public struct Spot
    {
        public double X, Y;
        public Spot(double x, double y) { X = x; Y = y; }
    }

    sealed class Settings
    {
        public List<string> Urls = new List<string>();
        public bool OnTop;
        public bool Compact;
        public double Opacity = 0.94;
        public int ReminderMinutes = 10;
        public double Left = double.NaN;
        public double Top = double.NaN;
        public string CanvasSite = "";      // https://school.instructure.com
        public string CanvasToken = "";     // personal access token, kept encrypted
        public string LyceumFolder = "";    // "" finds it automatically, "off" turns Lyceum off
        public int TravelMinutes = 8;       // walking time used for "leave by"
        public string Skin = "Lyceum";      // Classic, Notebook, Departures, Dial, Lyceum
        public string Mode = "system";      // system, light, dark
        public string DueFilter = "all";    // all, school, life: which deadlines the widget lists
        public string Layout = "sidebar";   // sidebar, desk, launcher: how the app window is laid out
        public bool Welcomed;               // the first-run steps are done (or were never needed)
        public List<string> Widgets = new List<string> { "calendar" };     // widgets open on the desktop
        public Dictionary<string, Spot> WidgetPlaces = new Dictionary<string, Spot>();
        public Dictionary<string, string> Options = new Dictionary<string, string>();     // newer settings, saved as "opt.name=value"

        public string Opt(string key, string fallback) { string v; return Options.TryGetValue(key, out v) ? v : fallback; }
        public bool Flag(string key, bool fallback) { string v; return Options.TryGetValue(key, out v) ? v == "true" : fallback; }
        public void SetOpt(string key, string value) { Options[key] = value; }
        public void SetFlag(string key, bool value) { Options[key] = value ? "true" : "false"; }

        // Each widget's layer: "top" (above other windows), "normal", or "desktop" (under everything, survives Win+D).
        public string LayerFor(string widget) { return Opt("layer." + widget, OnTop ? "top" : "desktop"); }

        static string SettingsFile { get { return Path.Combine(Paths.Data, "settings.txt"); } }
        static string LinksFile { get { return Path.Combine(Paths.Data, "calendars.dat"); } }
        static string CanvasFile { get { return Path.Combine(Paths.Data, "canvas.dat"); } }
        static string GoogleFile { get { return Path.Combine(Paths.Data, "google.dat"); } }

        // Google Tasks: your own OAuth client (Desktop app) and the refresh token from signing in. Kept encrypted.
        public string GoogleClientId = "", GoogleSecret = "", GoogleRefresh = "";
        public bool HasGoogle { get { return GoogleClientId.Length > 0 && GoogleRefresh.Length > 0; } }

        public bool HasCanvas { get { return CanvasSite.Length > 0 && CanvasToken.Length > 0; } }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (File.Exists(SettingsFile))
                {
                    foreach (string line in File.ReadAllLines(SettingsFile))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string v = line.Substring(eq + 1);
                        switch (line.Substring(0, eq))
                        {
                            case "onTop": s.OnTop = v == "true"; break;
                            case "compact": s.Compact = v == "true"; break;
                            case "opacity": s.Opacity = Number(v, s.Opacity); break;
                            case "reminders": s.ReminderMinutes = (int)Number(v, s.ReminderMinutes); break;
                            case "left": s.Left = Number(v, double.NaN); break;
                            case "top": s.Top = Number(v, double.NaN); break;
                            case "lyceum": s.LyceumFolder = v; break;
                            case "travel": s.TravelMinutes = (int)Number(v, s.TravelMinutes); break;
                            case "skin": s.Skin = v; break;
                            case "mode": s.Mode = v; break;
                            case "duefilter": s.DueFilter = v; break;
                            case "layout": s.Layout = v; break;
                            case "welcomed": s.Welcomed = v == "true"; break;
                            case "widgets": s.Widgets = v.Split(',').Where(w => w.Length > 0).ToList(); break;
                            default:
                                if (line.StartsWith("opt.", StringComparison.Ordinal)) s.Options[line.Substring(4, eq - 4)] = v;
                                else if (line.StartsWith("place.", StringComparison.Ordinal))
                                {
                                    string[] xy = v.Split(',');
                                    if (xy.Length == 2) s.WidgetPlaces[line.Substring(6, eq - 6)] = new Spot(Number(xy[0], 0), Number(xy[1], 0));
                                }
                                break;
                        }
                    }
                }
                if (File.Exists(LinksFile))
                {
                    string text = Encoding.UTF8.GetString(Vault.Unprotect(File.ReadAllBytes(LinksFile)));
                    s.Urls = text.Split('\n').Where(u => u.Length > 0).ToList();
                }
                if (File.Exists(GoogleFile))
                {
                    string[] g = Encoding.UTF8.GetString(Vault.Unprotect(File.ReadAllBytes(GoogleFile))).Split('\n');
                    if (g.Length >= 3) { s.GoogleClientId = g[0]; s.GoogleSecret = g[1]; s.GoogleRefresh = g[2]; }
                }
                if (File.Exists(CanvasFile))
                {
                    string[] c = Encoding.UTF8.GetString(Vault.Unprotect(File.ReadAllBytes(CanvasFile))).Split('\n');
                    if (c.Length >= 2) { s.CanvasSite = c[0]; s.CanvasToken = c[1]; }
                }
            }
            catch (IOException) { }
            catch (CryptographicException) { }  // e.g. copied from another account: reconnect instead of crashing
            if (s.Urls.Count > 0 || s.HasCanvas) s.Welcomed = true;     // set up before the first-run steps existed
            return s;
        }

        public void Save()
        {
            Directory.CreateDirectory(Paths.Data);
            File.WriteAllLines(SettingsFile, new[]
            {
                "onTop=" + (OnTop ? "true" : "false"),
                "compact=" + (Compact ? "true" : "false"),
                "opacity=" + Opacity.ToString(CultureInfo.InvariantCulture),
                "reminders=" + ReminderMinutes.ToString(CultureInfo.InvariantCulture),
                "left=" + Left.ToString(CultureInfo.InvariantCulture),
                "top=" + Top.ToString(CultureInfo.InvariantCulture),
                "lyceum=" + LyceumFolder,
                "travel=" + TravelMinutes.ToString(CultureInfo.InvariantCulture),
                "skin=" + Skin,
                "mode=" + Mode,
                "duefilter=" + DueFilter,
                "layout=" + Layout,
                "welcomed=" + (Welcomed ? "true" : "false"),
                "widgets=" + string.Join(",", Widgets)
            }.Concat(WidgetPlaces.Select(kv => "place." + kv.Key + "=" + kv.Value.X.ToString(CultureInfo.InvariantCulture) + "," + kv.Value.Y.ToString(CultureInfo.InvariantCulture)))
             .Concat(Options.Select(kv => "opt." + kv.Key + "=" + kv.Value.Replace("\n", " "))));
            File.WriteAllBytes(LinksFile, Vault.Protect(Encoding.UTF8.GetBytes(string.Join("\n", Urls))));
            if (HasCanvas) File.WriteAllBytes(CanvasFile, Vault.Protect(Encoding.UTF8.GetBytes(CanvasSite + "\n" + CanvasToken)));
            else if (File.Exists(CanvasFile)) File.Delete(CanvasFile);
            if (GoogleClientId.Length > 0) File.WriteAllBytes(GoogleFile, Vault.Protect(Encoding.UTF8.GetBytes(GoogleClientId + "\n" + GoogleSecret + "\n" + GoogleRefresh)));
            else if (File.Exists(GoogleFile)) File.Delete(GoogleFile);
        }

        static double Number(string v, double fallback)
        {
            double n;
            return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out n) ? n : fallback;
        }
    }

    static class ChecklistFile
    {
        static string FilePath { get { return Path.Combine(Paths.Data, "checklist.dat"); } }

        public static Checklist Load(DateTime today)
        {
            try
            {
                if (File.Exists(FilePath))
                    return Checklist.Parse(Encoding.UTF8.GetString(Vault.Unprotect(File.ReadAllBytes(FilePath))), today);
            }
            catch (IOException) { }
            catch (CryptographicException) { }
            return new Checklist();
        }

        public static void Save(Checklist checklist)
        {
            Directory.CreateDirectory(Paths.Data);
            File.WriteAllBytes(FilePath, Vault.Protect(Encoding.UTF8.GetBytes(checklist.Serialize())));
        }
    }

    static class TaskFile
    {
        static string FilePath { get { return Path.Combine(Paths.Data, "tasks.dat"); } }

        public static TaskList Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return TaskList.Parse(Encoding.UTF8.GetString(Vault.Unprotect(File.ReadAllBytes(FilePath))));
            }
            catch (IOException) { }
            catch (CryptographicException) { }
            return new TaskList();
        }

        public static void Save(TaskList tasks)
        {
            Directory.CreateDirectory(Paths.Data);
            File.WriteAllBytes(FilePath, Vault.Protect(Encoding.UTF8.GetBytes(tasks.Serialize())));
        }
    }

    // The last good copy of each feed, so the widget has something to show offline and at startup.
    static class FeedCache
    {
        static string PathFor(string source)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(source));
                return Path.Combine(Paths.Cache, BitConverter.ToString(hash, 0, 16).Replace("-", "") + ".dat");
            }
        }

        public static void Write(string source, byte[] data)
        {
            Directory.CreateDirectory(Paths.Cache);
            File.WriteAllBytes(PathFor(source), Vault.Protect(data));
        }

        public static bool TryRead(string source, out byte[] data, out DateTime written)
        {
            data = null;
            written = DateTime.MinValue;
            string path = PathFor(source);
            try
            {
                if (!File.Exists(path)) return false;
                data = Vault.Unprotect(File.ReadAllBytes(path));
                written = File.GetLastWriteTime(path);
                return true;
            }
            catch (IOException) { return false; }
            catch (CryptographicException) { return false; }
        }

        // Removes copies of calendars that are no longer connected.
        public static void Prune(IEnumerable<string> keep)
        {
            if (!Directory.Exists(Paths.Cache)) return;
            var kept = new HashSet<string>(keep.Select(PathFor), StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.GetFiles(Paths.Cache, "*.dat"))
            {
                if (kept.Contains(file)) continue;
                try { File.Delete(file); }
                catch (IOException) { }
            }
        }
    }

    // Starting at sign-in. Windows: the Run key in the registry. Mac: a LaunchAgent in ~/Library/LaunchAgents.
    // The installer keeps the app in one place across updates, so the entry points at the running copy.
    static class Autostart
    {
        const string ValueName = "Dayline";
        const string MacLabel = "app.dayline.Dayline";

        static string Exe { get { return Environment.ProcessPath; } }

        static string KeyPath
        {
            get { return Paths.IsTest ? @"Software\Dayline-Test\Run" : @"Software\Microsoft\Windows\CurrentVersion\Run"; }
        }

        static string MacAgent
        {
            get
            {
                string root = Paths.IsTest ? Path.Combine(Paths.Data, "LaunchAgents") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents");
                return Path.Combine(root, MacLabel + ".plist");
            }
        }

        // On a Mac, the app bundle (Dayline.app), so macOS opens it as an app.
        static string MacBundle
        {
            get
            {
                string exe = Exe ?? "";
                int at = exe.IndexOf(".app/", StringComparison.Ordinal);
                return at > 0 ? exe.Substring(0, at + 4) : exe;
            }
        }

        public static bool IsEnabled
        {
            get
            {
                if (OperatingSystem.IsWindows())
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(KeyPath))
                        return key != null && key.GetValue(ValueName) != null;
                return File.Exists(MacAgent);
            }
        }

        public static void Enable()
        {
            if (OperatingSystem.IsWindows())
            {
                // Velopack installs a stable launcher one folder up from the versioned app folder.
                string exe = Exe;
                string stable = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(exe) ?? "") ?? "", "Dayline.exe");
                if (File.Exists(stable)) exe = stable;
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath))
                    key.SetValue(ValueName, "\"" + exe + "\" --background");
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(MacAgent));
            string bundle = System.Security.SecurityElement.Escape(MacBundle);
            File.WriteAllText(MacAgent,
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n" +
                "<plist version=\"1.0\"><dict>\n" +
                "<key>Label</key><string>" + MacLabel + "</string>\n" +
                "<key>ProgramArguments</key><array><string>/usr/bin/open</string><string>-a</string><string>" + bundle + "</string><string>--args</string><string>--background</string></array>\n" +
                "<key>RunAtLoad</key><true/>\n" +
                "</dict></plist>\n");
        }

        public static void Disable()
        {
            if (OperatingSystem.IsWindows())
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(KeyPath, true))
                    if (key != null) key.DeleteValue(ValueName, false);
                return;
            }
            if (File.Exists(MacAgent)) File.Delete(MacAgent);
        }
    }
}

namespace Dayline
{
    // error.log for crashes, and trace.log (tests only) for things tests can't otherwise observe.
    static class AppLog
    {
        public static void Error(Exception ex) { Append("error.log", ex.ToString()); }

        public static void Trace(string line) { if (Paths.IsTest) Append("trace.log", line); }

        static void Append(string file, string line)
        {
            try
            {
                Directory.CreateDirectory(Paths.Data);
                File.AppendAllText(Path.Combine(Paths.Data, file), DateTime.Now.ToString("s", CultureInfo.InvariantCulture) + " " + line + Environment.NewLine);
            }
            catch (IOException) { }
        }
    }
}
