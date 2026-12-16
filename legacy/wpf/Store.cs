using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace Dayline
{
    // DAYLINE_HOME redirects every path and the startup entry, so tests never touch the real ones.
    static class Paths
    {
        static readonly string Home = Environment.GetEnvironmentVariable("DAYLINE_HOME");

        public static bool IsTest { get { return !string.IsNullOrEmpty(Home); } }

        static string Under(Environment.SpecialFolder folder, string testName, params string[] parts)
        {
            string root = IsTest ? Path.Combine(Home, testName) : Environment.GetFolderPath(folder);
            return Path.Combine(new[] { root }.Concat(parts).ToArray());
        }

        public static string Data { get { return Under(Environment.SpecialFolder.ApplicationData, "roaming", "Dayline"); } }
        public static string Cache { get { return Under(Environment.SpecialFolder.LocalApplicationData, "local", "Dayline", "cache"); } }
        public static string Install { get { return Under(Environment.SpecialFolder.LocalApplicationData, "local", "Programs", "Dayline"); } }
    }

    // Calendar links grant read access and the cache holds event details, so both are
    // encrypted to this Windows account with DPAPI.
    static class Vault
    {
        public static byte[] Protect(byte[] plain) { return ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser); }
        public static byte[] Unprotect(byte[] sealedBytes) { return ProtectedData.Unprotect(sealedBytes, null, DataProtectionScope.CurrentUser); }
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
        public Dictionary<string, Point> WidgetPlaces = new Dictionary<string, Point>();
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
                                    if (xy.Length == 2) s.WidgetPlaces[line.Substring(6, eq - 6)] = new Point(Number(xy[0], 0), Number(xy[1], 0));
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

    // Starting with Windows needs a path that outlives wherever this copy was run from,
    // so the exe installs itself next to the user's other per-user programs.
    static class Autostart
    {
        const string ValueName = "Dayline";

        static string KeyPath
        {
            get { return Paths.IsTest ? @"Software\Dayline-Test\Run" : @"Software\Microsoft\Windows\CurrentVersion\Run"; }
        }

        public static bool IsEnabled
        {
            get
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(KeyPath))
                    return key != null && key.GetValue(ValueName) != null;
            }
        }

        public static void Enable()
        {
            string exe = Assembly.GetEntryAssembly().Location;
            string target = Path.Combine(Paths.Install, "Dayline.exe");
            if (!string.Equals(Path.GetFullPath(exe), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(Paths.Install);
                try { File.Copy(exe, target, true); }
                catch (IOException) { if (!File.Exists(target)) throw; }    // an installed copy is running; keep it
            }
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath))
                key.SetValue(ValueName, "\"" + target + "\" --background");
        }

        public static void Disable()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(KeyPath, true))
                if (key != null) key.DeleteValue(ValueName, false);
        }
    }
}
