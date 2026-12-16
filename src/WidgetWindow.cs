using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Dayline
{
    // A borderless window that lives on the desktop layer: under other apps,
    // out of the taskbar and Alt+Tab, and owned by the shell so Show Desktop leaves it visible.
    sealed class WidgetWindow : Window
    {
        const int GWL_EXSTYLE = -20;
        const int WS_EX_TOOLWINDOW = 0x80;
        const int WM_WINDOWPOSCHANGING = 0x46;
        const int WM_HOTKEY = 0x312;
        const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
        const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000, VK_D = 0x44;
        const int WS_EX_TOPMOST = 0x8;
        const int HotkeyId = 1;
        static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        static readonly TimeSpan PeekWithoutFocus = TimeSpan.FromSeconds(6);
        static readonly TimeSpan PeekGrace = TimeSpan.FromSeconds(1);

        [StructLayout(LayoutKind.Sequential)]
        struct WINDOWPOS
        {
            public IntPtr hwnd, hwndInsertAfter;
            public int x, y, cx, cy;
            public uint flags;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindow(string className, string windowName);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")]
        static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")]
        static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int key);

        const int WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000;
        const uint WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;
        const int VK_MENU = 0x12;

        // Every open widget, so they can snap to each other and share the desktop rules.
        public static readonly List<WidgetWindow> All = new List<WidgetWindow>();
        public static bool ClickThrough, SnapOn = true, HideForFullscreen = true, HideFromCapture;
        public string Layer = "desktop";        // top, normal or desktop
        bool passThrough, hiddenForFullscreen;

        public Action PositionChanged;
        public bool KeepOnTop;      // the user's setting
        public bool HoldFront;      // while settings are open, so the browser doesn't bury them
        public bool HotkeyRegistered { get; private set; }

        readonly DispatcherTimer peekWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        DateTime peekStarted;
        bool peeking, menuOpen;
        IntPtr hwnd;

        readonly bool wantsHotkey;

        public WidgetWindow(FrameworkElement view, bool hotkey = true)
        {
            wantsHotkey = hotkey;
            Title = "Dayline";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            SizeToContent = SizeToContent.Height;
            Width = view.Width;
            Content = view;

            IntPtr shell = FindWindow("Progman", null);
            if (shell != IntPtr.Zero) new WindowInteropHelper(this).Owner = shell;

            MouseLeftButtonDown += (s, e) =>
            {
                if (Mouse.LeftButton != MouseButtonState.Pressed) return;
                DragMove();
                if (SnapOn) Snap();
                FitOnScreen();
                if (PositionChanged != null) PositionChanged();
            };
            SizeChanged += (s, e) => FitOnScreen();
            Loaded += (s, e) => { if (!All.Contains(this)) All.Add(this); DesktopRules.Start(); };
            Deactivated += (s, e) =>
            {
                if (!peeking || menuOpen) return;
                if (DateTime.Now - peekStarted < PeekGrace)
                {
                    // Focus can bounce away just after a hotkey. Ask for it back rather than vanish.
                    Dispatcher.BeginInvoke(new Action(() => { if (peeking) Activate(); }), DispatcherPriority.Background);
                    return;
                }
                EndPeek();
            };

            // With no focus there's no Deactivated to end the peek, so don't let it stay on top forever.
            peekWatch.Tick += (s, e) =>
            {
                if (!IsActive && !IsMouseOver && !menuOpen && DateTime.Now - peekStarted > PeekWithoutFocus) EndPeek();
            };
        }

        // Opening the right-click menu can take focus from the window, which isn't the same as clicking elsewhere.
        public void MenuOpened()
        {
            menuOpen = true;
        }

        public void MenuClosed()
        {
            menuOpen = false;
            if (peeking && !IsActive) EndPeek();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            hwnd = new WindowInteropHelper(this).Handle;
            long style = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(style | WS_EX_TOOLWINDOW));
            HwndSource.FromHwnd(hwnd).AddHook(WndProc);
            ApplyCapture();
            if (wantsHotkey) HotkeyRegistered = RegisterHotKey(hwnd, HotkeyId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_D);
            FitOnScreen();
        }

        protected override void OnClosed(EventArgs e)
        {
            All.Remove(this);
            peekWatch.Stop();
            if (HotkeyRegistered) UnregisterHotKey(hwnd, HotkeyId);
            base.OnClosed(e);
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_WINDOWPOSCHANGING && !Topmost && Layer == "desktop")
            {
                var pos = (WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(WINDOWPOS));
                pos.hwndInsertAfter = HWND_BOTTOM;
                pos.flags &= ~SWP_NOZORDER;
                Marshal.StructureToPtr(pos, lParam, false);
            }
            else if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
            {
                if (peeking) EndPeek();
                else Peek();
                handled = true;
            }
            return IntPtr.Zero;
        }

        // Windows refuses to make a window owned by the shell always-on-top,
        // so the owner has to change along with the layer.
        public void ApplyLayer()
        {
            var helper = new WindowInteropHelper(this);
            if (KeepOnTop) Layer = "top";
            if (Layer == "top" || HoldFront || peeking)
            {
                helper.Owner = IntPtr.Zero;     // WPF's hidden window takes over and keeps it off the taskbar
                Topmost = true;
                AssertTopmost();
                return;
            }
            Topmost = false;
            if (Layer == "normal")
            {
                helper.Owner = IntPtr.Zero;     // an ordinary window: other apps can cover it, Win+D hides it
                return;
            }
            IntPtr shell = FindWindow("Progman", null);
            if (shell != IntPtr.Zero) helper.Owner = shell;
            if (hwnd != IntPtr.Zero)
                SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        // WPF only touches the window when its Topmost property changes, so a window
        // that lost the state some other way has to be told again.
        void AssertTopmost()
        {
            if (hwnd == IntPtr.Zero) return;
            if ((GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOPMOST) == 0)
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        // Called regularly: Explorer gets a new shell window when it restarts, and on-top should stay on top.
        public void RefreshLayer()
        {
            if (Topmost)
            {
                AssertTopmost();
                return;
            }
            if (Layer != "desktop") return;
            var helper = new WindowInteropHelper(this);
            IntPtr shell = FindWindow("Progman", null);
            if (shell != IntPtr.Zero && helper.Owner != shell) ApplyLayer();
        }

        public static void ExcludeFromCapture(Window w, bool on)
        {
            IntPtr h = new WindowInteropHelper(w).Handle;
            if (h != IntPtr.Zero) SetWindowDisplayAffinity(h, on ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
        }

        // Screen sharing, recording and screenshots see through the widget when this is on.
        public void ApplyCapture()
        {
            if (hwnd == IntPtr.Zero) return;
            SetWindowDisplayAffinity(hwnd, HideFromCapture ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
        }

        // Click-through: the mouse goes to whatever is under the widget unless Alt is held (or it's peeking).
        public void UpdatePassThrough()
        {
            if (hwnd == IntPtr.Zero) return;
            bool want = ClickThrough && !peeking && !menuOpen && (GetAsyncKeyState(VK_MENU) & 0x8000) == 0 && Mouse.LeftButton != MouseButtonState.Pressed;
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

        public System.Drawing.Rectangle ScreenBounds()
        {
            return hwnd == IntPtr.Zero ? Forms.Screen.PrimaryScreen.Bounds : Forms.Screen.FromHandle(hwnd).Bounds;
        }

        // After a drag: edges within 16 px of the work area or of another widget line up with it.
        void Snap()
        {
            const double reach = 16;
            double pad = WidgetView.ShadowPad;
            PresentationSource source = PresentationSource.FromVisual(this);
            if (source == null || source.CompositionTarget == null) return;
            Matrix toDip = source.CompositionTarget.TransformFromDevice;
            System.Drawing.Rectangle work = Forms.Screen.FromHandle(hwnd).WorkingArea;
            Point a = toDip.Transform(new Point(work.Left, work.Top)), b = toDip.Transform(new Point(work.Right, work.Bottom));
            // The card sits inside a shadow margin, so snap the card's edges, not the window's.
            double l = Left + pad, t = Top + pad, r = Left + ActualWidth - pad, btm = Top + ActualHeight - pad;
            var xs = new List<double> { a.X + 8, b.X - 8 };
            var ys = new List<double> { a.Y + 8, b.Y - 8 };
            foreach (WidgetWindow o in All.Where(o => o != this && o.IsVisible))
            {
                double ol = o.Left + pad, ot = o.Top + pad, or = o.Left + o.ActualWidth - pad, ob = o.Top + o.ActualHeight - pad;
                xs.AddRange(new[] { ol, or, ol - 8, or + 8 });
                ys.AddRange(new[] { ot, ob, ot - 8, ob + 8 });
            }
            double dx = Nearest(xs, l, r, reach), dy = Nearest(ys, t, btm, reach);
            Left += dx;
            Top += dy;
        }

        // How far to move so one of the two edges lands on a target, or 0 if none is close.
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
            Rect area = SystemParameters.WorkArea;
            Left = area.Right - Width + WidgetView.ShadowPad - 16;
            Top = area.Top - WidgetView.ShadowPad + 16;
        }

        // Keeps the card reachable after a monitor change and when it grows near the bottom edge.
        public void FitOnScreen()
        {
            if (hwnd == IntPtr.Zero) return;
            PresentationSource source = PresentationSource.FromVisual(this);
            if (source == null || source.CompositionTarget == null) return;
            Matrix toDip = source.CompositionTarget.TransformFromDevice;
            System.Drawing.Rectangle work = Forms.Screen.FromHandle(hwnd).WorkingArea;
            Point topLeft = toDip.Transform(new Point(work.Left, work.Top));
            Point bottomRight = toDip.Transform(new Point(work.Right, work.Bottom));

            double pad = WidgetView.ShadowPad;
            MaxHeight = (bottomRight.Y - topLeft.Y) * 0.92 + 2 * pad;
            double left = Math.Max(topLeft.X - pad, Math.Min(Left, bottomRight.X - ActualWidth + pad));
            double top = Math.Max(topLeft.Y - pad, Math.Min(Top, bottomRight.Y - ActualHeight + pad));
            if (Math.Abs(left - Left) > 0.5) Left = left;
            if (Math.Abs(top - Top) > 0.5) Top = top;
        }
    }

    // One timer for every widget: follows the Alt key for click-through and hides widgets
    // on a screen that a full-screen app has taken over.
    static class DesktopRules
    {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        static DispatcherTimer timer;
        static int ticks;

        public static void Start()
        {
            if (timer != null) return;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            timer.Tick += (s, e) =>
            {
                foreach (WidgetWindow w in WidgetWindow.All.ToList()) w.UpdatePassThrough();
                if (++ticks % 10 != 0) return;      // full-screen check every 1.5 s is plenty
                System.Drawing.Rectangle? full = WidgetWindow.HideForFullscreen ? FullscreenScreen() : null;
                foreach (WidgetWindow w in WidgetWindow.All.ToList())
                    w.SetFullscreenHidden(full.HasValue && w.ScreenBounds() == full.Value);
            };
            timer.Start();
        }

        // The bounds of the screen a full-screen window covers, or null.
        static System.Drawing.Rectangle? FullscreenScreen()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return null;
            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            if (pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) return null;
            var cls = new System.Text.StringBuilder(64);
            GetClassName(fg, cls, 64);
            string c = cls.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Windows.UI.Core.CoreWindow") return null;
            RECT r;
            if (!GetWindowRect(fg, out r)) return null;
            System.Drawing.Rectangle screen = Forms.Screen.FromHandle(fg).Bounds;
            bool covers = r.Left <= screen.Left && r.Top <= screen.Top && r.Right >= screen.Right && r.Bottom >= screen.Bottom;
            return covers ? screen : (System.Drawing.Rectangle?)null;
        }
    }
}
