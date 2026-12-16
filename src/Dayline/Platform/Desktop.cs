using System;
using System.Diagnostics;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;

namespace Dayline
{
    // What the operating system offers, the same way on Windows and Mac.
    static class Desktop
    {
        public static bool IsMac { get { return OperatingSystem.IsMacOS(); } }
        public static bool IsWindows { get { return OperatingSystem.IsWindows(); } }

        // "Ctrl" on Windows, "⌘" on a Mac, for shortcut hints.
        public static string Mod { get { return IsMac ? "⌘" : "Ctrl+"; } }

        // Ctrl on Windows, Command on a Mac.
        public static bool IsShortcut(Avalonia.Input.KeyEventArgs e)
        {
            return e.KeyModifiers == (IsMac ? Avalonia.Input.KeyModifiers.Meta : Avalonia.Input.KeyModifiers.Control);
        }

        public static void Open(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            try
            {
                if (IsMac) { var psi = new ProcessStartInfo("open"); psi.ArgumentList.Add(url); Process.Start(psi); }
                else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex) { AppLog.Trace("open " + url + ": " + ex.Message); }
        }

        // Lyceum's window, wherever it was installed; Lyceum keeps one window, so a running copy just comes forward.
        // With an item's key, Lyceum (1.1.1 and later) opens that subject at it: a course's due flashcards, a test's prep.
        // Without Lyceum installed, its download page.
        public static void OpenLyceum(string key = null)
        {
            string at = Lyceum.OpenArg(key);
            try
            {
                if (IsMac)
                {
                    string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    foreach (string app in new[] { "/Applications/Lyceum.app", System.IO.Path.Combine(home, "Applications", "Lyceum.app") })
                        if (System.IO.Directory.Exists(app)) { var psi = new ProcessStartInfo("open"); psi.ArgumentList.Add(app); if (at != null) { psi.ArgumentList.Add("--args"); psi.ArgumentList.Add("--open"); psi.ArgumentList.Add(at); } Process.Start(psi); return; }
                }
                else if (IsWindows)
                {
                    string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                    foreach (string exe in new[] { System.IO.Path.Combine(local, "Lyceum", "Lyceum.exe"), System.IO.Path.Combine(local, "Programs", "Lyceum", "Lyceum.exe"), System.IO.Path.Combine(programs, "Lyceum", "Lyceum.exe") })
                        if (System.IO.File.Exists(exe)) { var psi = new ProcessStartInfo(exe) { UseShellExecute = false }; if (at != null) { psi.ArgumentList.Add("--open"); psi.ArgumentList.Add(at); } Process.Start(psi); return; }
                }
            }
            catch (Exception ex) { AppLog.Trace("open Lyceum: " + ex.Message); }
            Open("https://github.com/Arzique/Lyceum#readme");
        }

        // The usable part of the main screen (above the taskbar or below the menu bar), in device-independent pixels.
        public static Rect WorkArea(Window near = null)
        {
            Screens screens = near != null ? near.Screens : Probe != null ? Probe.Screens : null;
            Screen screen = screens == null ? null : (near != null ? screens.ScreenFromWindow(near) : null) ?? screens.Primary ?? screens.All.FirstOrDefault();
            if (screen == null) return new Rect(0, 0, 1366, 728);
            PixelRect r = screen.WorkingArea;
            double s = screen.Scaling;
            return new Rect(r.X / s, r.Y / s, r.Width / s, r.Height / s);
        }

        // Any window works for asking about screens; the controller sets the app window here.
        public static Window Probe;
    }
}
