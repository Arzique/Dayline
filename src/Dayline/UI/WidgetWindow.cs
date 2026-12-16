using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Dayline
{
    // A borderless window for a desktop widget. On Windows it can live on the desktop layer: under other apps,
    // out of the taskbar and Alt+Tab, and owned by the shell so Show Desktop leaves it visible.
    // On a Mac it sits just above the desktop icons on every Space, or above everything when "top" is chosen.
    sealed class WidgetWindow : Window
    {
        const int GWL_EXSTYLE = -20, GWLP_HWNDPARENT = -8;
        const int WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_APPWINDOW = 0x40000;
        const uint WM_WINDOWPOSCHANGING = 0x46, WM_HOTKEY = 0x312;
        const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
        const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000, VK_D = 0x44;
        const int HotkeyId = 1, VK_MENU = 0x12;
        const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;
        static readonly IntPtr HWND_BOTTOM = new IntPtr(1), HWND_TOPMOST = new IntPtr(-1);
        static readonly TimeSpan PeekWithoutFocus = TimeSpan.FromSeconds(6);

        [StructLayout(LayoutKind.Sequential)]
        struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string className, string windowName);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

        // Every open widget, so they can snap to each other and share the desktop rules.
        public static readonly List<WidgetWindow> All = new List<WidgetWindow>();
        public static bool ClickThrough, SnapOn = true, HideForFullscreen = true, HideFromCapture;
        public string Layer = "desktop";        // top, normal or desktop
        bool passThrough, hiddenForFullscreen;

        public Action Moved;
        public bool KeepOnTop;      // the user's setting
        public bool HoldFront;      // while settings are open
        public bool HotkeyRegistered { get; private set; }

        readonly DispatcherTimer peekWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        DateTime peekStarted;
        bool peeking, menuOpen, dragging;
        IntPtr hwnd;
        readonly bool wantsHotkey;

        public WidgetWindow(Control view, bool hotkey = true)
        {
            wantsHotkey = hotkey;
            Title = "Dayline widget";
            SystemDecorations = SystemDecorations.None;
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
            Background = Brushes.Transparent;
            CanResize = false;
            ShowInTaskbar = false;
            ShowActivated = false;
            SizeToContent = SizeToContent.Height;
            Width = view.Width;
            Content = view;

            // Drag from anywhere that isn't a button or field.
            PointerPressed += (s, e) =>
            {
                if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Handled) return;
                dragging = true;
                BeginMoveDrag(e);
            };
            PointerReleased += (s, e) => EndDrag();
            PointerCaptureLost += (s, e) => EndDrag();
            SizeChanged += (s, e) => FitOnScreen();
            Opened += (s, e) => { if (!All.Contains(this)) All.Add(this); Initialize(); DesktopRules.Start(); };
            Deactivated += (s, e) => { if (peeking && !menuOpen) EndPeek(); };
            peekWatch.Tick += (s, e) =>
            {
                if (!IsActive && !IsPointerOver && !menuOpen && DateTime.Now - peekStarted > PeekWithoutFocus) EndPeek();
            };
        }

        public double Left { get { return Position.X / Scale; } set { Position = new PixelPoint((int)Math.Round(value * Scale), Position.Y); } }
        public double Top { get { return Position.Y / Scale; } set { Position = new PixelPoint(Position.X, (int)Math.Round(value * Scale)); } }
        double Scale { get { double s = RenderScaling; return s > 0 ? s : 1; } }

        void EndDrag()
        {
            if (!dragging) return;
            dragging = false;
            if (SnapOn) Snap();
            FitOnScreen();
            if (Moved != null) Moved();
        }

        public void MenuOpened() { menuOpen = true; }
        public void MenuClosed() { menuOpen = false; if (peeking && !IsActive) EndPeek(); }

        void Initialize()
        {
            if (OperatingSystem.IsWindows())
            {
                IPlatformHandle handle = TryGetPlatformHandle();
                hwnd = handle != null ? handle.Handle : IntPtr.Zero;
                if (hwnd == IntPtr.Zero) return;
                long style = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
                SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr((style | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW));
                Win32Properties.AddWndProcHookCallback(this, WndProc);
                if (wantsHotkey) HotkeyRegistered = RegisterHotKey(hwnd, HotkeyId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_D);
            }
            ApplyCapture();
            ApplyLayer();
            FitOnScreen();
        }

        protected override void OnClosed(EventArgs e)
        {
            All.Remove(this);
            peekWatch.Stop();
            if (HotkeyRegistered && OperatingSystem.IsWindows()) UnregisterHotKey(hwnd, HotkeyId);
            base.OnClosed(e);
        }

        IntPtr WndProc(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_WINDOWPOSCHANGING && !Topmost && Layer == "desktop")
            {
                var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                pos.hwndInsertAfter = HWND_BOTTOM;
                pos.flags &= ~SWP_NOZORDER;
                Marshal.StructureToPtr(pos, lParam, false);
            }
            else if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
            {
                if (peeking) EndPeek(); else Peek();
                handled = true;
            }
            return IntPtr.Zero;
        }

        public void ApplyLayer()
        {
            if (KeepOnTop) Layer = "top";
            bool front = Layer == "top" || HoldFront || peeking;
            if (OperatingSystem.IsMacOS()) { Topmost = front; MacWindow.SetDesktopLevel(this, !front && Layer == "desktop"); return; }
            if (!OperatingSystem.IsWindows() || hwnd == IntPtr.Zero) { Topmost = front; return; }
            if (front)
            {
                SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, IntPtr.Zero);
                Topmost = true;
                AssertTopmost();
                return;
            }
            Topmost = false;
            if (Layer == "normal") { SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, IntPtr.Zero); return; }
            IntPtr shell = FindWindow("Progman", null);
            if (shell != IntPtr.Zero) SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, shell);
            SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        void AssertTopmost()
        {
            if (hwnd == IntPtr.Zero) return;
            if ((GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOPMOST) == 0)
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        // Called regularly: Explorer gets a new shell window when it restarts, and on-top should stay on top.
        public void RefreshLayer()
        {
            if (!OperatingSystem.IsWindows() || hwnd == IntPtr.Zero) return;
            if (Topmost) { AssertTopmost(); return; }
            if (Layer != "desktop") return;
            IntPtr shell = FindWindow("Progman", null);
            if (shell != IntPtr.Zero && GetWindowLongPtr(hwnd, GWLP_HWNDPARENT) != shell) ApplyLayer();
        }

        public static void ExcludeFromCapture(Window w, bool on)
        {
            if (OperatingSystem.IsWindows())
            {
                IPlatformHandle h = w.TryGetPlatformHandle();
                if (h != null && h.Handle != IntPtr.Zero) SetWindowDisplayAffinity(h.Handle, on ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
            }
            else if (OperatingSystem.IsMacOS()) MacWindow.SetSharing(w, !on);
        }

        // Screen sharing, recording and screenshots see through the widget when this is on.
        public void ApplyCapture() { ExcludeFromCapture(this, HideFromCapture); }

        // Click-through (Windows): the mouse goes to whatever is under the widget unless Alt is held.
        public void UpdatePassThrough()
        {
            if (!OperatingSystem.IsWindows() || hwnd == IntPtr.Zero) return;
            bool want = ClickThrough && !peeking && !menuOpen && (GetAsyncKeyState(VK_MENU) & 0x8000) == 0 && !dragging;
            if (want == passThrough) return;
            passThrough = want;
            long style = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            style = want ? style | WS_EX_TRANSPARENT | WS_EX_LAYERED : style & ~WS_EX_TRANSPARENT;
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(style));
            Opacity = want ? 0.85 : 1;
        }

        // Steps aside while a full-screen game or video covers this widget's screen.
        public void SetFullscreenHidden(bool hide)
        {
            if (hide == hiddenForFullscreen) return;
            hiddenForFullscreen = hide;
            if (hide) Hide(); else { Show(); ApplyLayer(); }
        }

        public PixelRect ScreenBounds()
        {
            Screen s = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            return s != null ? s.Bounds : new PixelRect();
        }

        // After a drag: edges within 16 px of the work area or of another widget line up with it.
        void Snap()
        {
            const double reach = 16;
            double pad = WidgetView.ShadowPad;
            Rect work = Desktop.WorkArea(this);
            double w = Bounds.Width, h = Bounds.Height;
            double l = Left + pad, t = Top + pad, r = Left + w - pad, btm = Top + h - pad;
            var xs = new List<double> { work.X + 8, work.Right - 8 };
            var ys = new List<double> { work.Y + 8, work.Bottom - 8 };
            foreach (WidgetWindow o in All.Where(o => o != this && o.IsVisible))
            {
                double ol = o.Left + pad, ot = o.Top + pad, or = o.Left + o.Bounds.Width - pad, ob = o.Top + o.Bounds.Height - pad;
                xs.AddRange(new[] { ol, or, ol - 8, or + 8 });
                ys.AddRange(new[] { ot, ob, ot - 8, ob + 8 });
            }
            double dx = Nearest(xs, l, r, reach), dy = Nearest(ys, t, btm, reach);
            if (dx != 0) Left += dx;
            if (dy != 0) Top += dy;
        }

        static double Nearest(List<double> targets, double near, double far, double reach)
        {
            double best = 0, bestGap = reach + 1;
            foreach (double x in targets)
            {
                if (Math.Abs(x - near) < bestGap) { bestGap = Math.Abs(x - near); best = x - near; }
                if (Math.Abs(x - far) < bestGap) { bestGap = Math.Abs(x - far); best = x - far; }
            }
            return bestGap <= reach ? best : 0;
        }

        // Pops above everything until the user clicks elsewhere.
        public void Peek()
        {
            peeking = true;
            peekStarted = DateTime.Now;
            if (!IsVisible) Show();
            ApplyLayer();
            Activate();
            peekWatch.Start();
        }

        void EndPeek()
        {
            peeking = false;
            peekWatch.Stop();
            ApplyLayer();
        }

        public void PlaceDefault()
        {
            Rect area = Desktop.WorkArea();
            Position = new PixelPoint(0, 0);
            Left = area.Right - Width + WidgetView.ShadowPad - 16;
            Top = area.Top - WidgetView.ShadowPad + 16;
        }

        // Keeps the card reachable after a monitor change and when it grows near the bottom edge.
        public void FitOnScreen()
        {
            if (!IsVisible) return;
            Rect work = Desktop.WorkArea(this);
            double pad = WidgetView.ShadowPad;
            MaxHeight = work.Height * 0.92 + 2 * pad;
            double left = Math.Max(work.X - pad, Math.Min(Left, work.Right - Bounds.Width + pad));
            double top = Math.Max(work.Y - pad, Math.Min(Top, work.Bottom - Bounds.Height + pad));
            if (Math.Abs(left - Left) > 0.5) Left = left;
            if (Math.Abs(top - Top) > 0.5) Top = top;
        }
    }

    // One timer for every widget (Windows): follows the Alt key for click-through and hides widgets
    // on a screen that a full-screen app has taken over.
    static class DesktopRules
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        static DispatcherTimer timer;
        static int ticks;

        public static void Start()
        {
            if (timer != null || !OperatingSystem.IsWindows()) return;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            timer.Tick += (s, e) =>
            {
                foreach (WidgetWindow w in WidgetWindow.All.ToList()) w.UpdatePassThrough();
                if (++ticks % 10 != 0) return;      // full-screen check every 1.5 s is plenty
                PixelRect? full = WidgetWindow.HideForFullscreen ? FullscreenScreen() : null;
                foreach (WidgetWindow w in WidgetWindow.All.ToList())
                    w.SetFullscreenHidden(full.HasValue && w.ScreenBounds() == full.Value);
            };
            timer.Start();
        }

        static PixelRect? FullscreenScreen()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return null;
            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            if (pid == (uint)Environment.ProcessId) return null;
            var cls = new System.Text.StringBuilder(64);
            GetClassName(fg, cls, 64);
            string c = cls.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Windows.UI.Core.CoreWindow") return null;
            RECT r;
            if (!GetWindowRect(fg, out r)) return null;
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(MonitorFromWindow(fg, 2), ref info)) return null;
            RECT m = info.rcMonitor;
            bool covers = r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
            return covers ? new PixelRect(m.Left, m.Top, m.Right - m.Left, m.Bottom - m.Top) : (PixelRect?)null;
        }
    }
}
