using System;
using System.Reflection;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace Dayline
{
    // In-app updates from the GitHub releases, like Lyceum: Settings > About > Check for updates, then Update now
    // downloads the new version, swaps it in and restarts Dayline. Settings and tasks live outside the app folder,
    // so they carry over.
    static class Updates
    {
        public const string Repo = "https://github.com/Arzique/Dayline";
        static UpdateManager manager;
        static UpdateInfo pending;

        static UpdateManager Manager()
        {
            if (manager == null) manager = new UpdateManager(new GithubSource(Repo, null, false));
            return manager;
        }

        // False when running from a build folder rather than an installed copy: there's nothing to update then.
        public static bool Installed
        {
            get { try { return Manager().IsInstalled; } catch (Exception) { return false; } }
        }

        public static string Version
        {
            get
            {
                try { if (Installed && Manager().CurrentVersion != null) return Manager().CurrentVersion.ToString(); }
                catch (Exception) { }
                Version v = Assembly.GetExecutingAssembly().GetName().Version;
                return v == null ? "dev" : v.Major + "." + v.Minor + "." + v.Build;
            }
        }

        // The newer version's number, or null when this one is the latest.
        public static async Task<string> Check()
        {
            if (!Installed) return null;
            pending = await Manager().CheckForUpdatesAsync();
            return pending == null ? null : pending.TargetFullRelease.Version.ToString();
        }

        public static async Task Download(Action<int> progress)
        {
            if (pending == null) return;
            await Manager().DownloadUpdatesAsync(pending, progress);
        }

        public static void ApplyAndRestart()
        {
            if (pending == null) return;
            Manager().ApplyUpdatesAndRestart(pending.TargetFullRelease);
        }
    }
}
