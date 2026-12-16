using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Dayline
{
    // Reminders and nudges. Mac: Notification Center. Windows: a small Dayline card above the clock,
    // in the current theme, that fades after a few seconds and opens Dayline when clicked.
    static class Notifier
    {
        public static Action Clicked;
        static Window card;
        static DispatcherTimer hide;

        public static void Show(string title, string text, int ms = 10000)
        {
            AppLog.Trace("notify: " + title);
            if (Program.IsPreview) return;
            if (Desktop.IsMac) { MacNotify(title, text); return; }
            Dispatcher.UIThread.Post(() => ShowCard(title, text, ms));
        }

        static void MacNotify(string title, string text)
        {
            try
            {
                var info = new ProcessStartInfo("osascript") { UseShellExecute = false, CreateNoWindow = true };
                info.ArgumentList.Add("-e");
                info.ArgumentList.Add("display notification " + Quote(text) + " with title " + Quote(title));
                Process.Start(info);
            }
            catch (Exception ex) { AppLog.Trace("notify: " + ex.Message); }
        }

        static string Quote(string s) { return "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

        static void ShowCard(string title, string text, int ms)
        {
            if (card != null) { card.Close(); card = null; }
            var stack = new StackPanel { Spacing = 4 };
            TextBlock t = Ui.T(title, 14, "Text", FontWeight.Medium);
            t.TextWrapping = TextWrapping.Wrap;
            stack.Children.Add(t);
            if (!string.IsNullOrEmpty(text)) stack.Children.Add(Ui.Wrapped(Ui.T(text, 12.5, "Text2"), 6, 17));
            var border = new Border { Padding = new Thickness(16, 14, 16, 14), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = stack, Cursor = Cursors.Hand };
            border.SetResourceReference(Border.BackgroundProperty, "MenuBg");
            border.SetResourceReference(Border.BorderBrushProperty, "Line");
            border.SetResourceReference(TextBlock.FontFamilyProperty, "BodyFont");
            var w = new Window
            {
                SystemDecorations = SystemDecorations.None, ShowInTaskbar = false, Topmost = true, CanResize = false,
                Width = 340, SizeToContent = SizeToContent.Height, Background = Brushes.Transparent,
                TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent }, Content = border, ShowActivated = false
            };
            border.PointerReleased += (s, e) => { w.Close(); if (Clicked != null) Clicked(); };
            card = w;
            w.Opened += (s, e) =>
            {
                Rect area = Desktop.WorkArea(w);
                w.Position = new PixelPoint((int)((area.Right - w.Bounds.Width - 16) * w.RenderScaling), (int)((area.Bottom - w.Bounds.Height - 16) * w.RenderScaling));
            };
            w.Show();
            if (hide != null) hide.Stop();
            hide = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            hide.Tick += (s, e) => { hide.Stop(); if (card == w) { w.Close(); card = null; } };
            hide.Start();
        }
    }
}
