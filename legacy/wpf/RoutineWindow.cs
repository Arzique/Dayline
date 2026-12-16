using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Dayline
{
    // A small always-on-top card that walks through a routine one step at a time,
    // with the time left on the step and when you'll be done if you keep this pace.
    sealed class RoutineWindow : Window
    {
        static RoutineWindow open;

        readonly Routine routine;
        int step;
        DateTime stepStarted = DateTime.Now;
        TimeSpan pausedLeft;
        bool paused;
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly TextBlock count, title, left, finish, next;
        readonly Button go, pause;
        readonly Border bar = new Border { Height = 4, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2) };
        public Action<Routine> Finished;

        public static void Run(Routine r, Action<Routine> finished)
        {
            if (open != null) open.Close();
            open = new RoutineWindow(r) { Finished = finished };
            open.Show();
        }

        RoutineWindow(Routine r)
        {
            routine = r;
            Title = r.Name;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Width = 340;
            SizeToContent = SizeToContent.Height;

            var stack = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            Button close = Ui.Btn("", "IconButton", Close);
            close.ToolTip = "Stop the routine";
            AutomationProperties.SetName(close, "Stop routine");
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            count = Ui.T("", 12, "Text3");
            count.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(count);
            stack.Children.Add(head);

            title = Ui.Wrapped(Ui.T("", 20, "Text", FontWeights.Medium));
            title.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            stack.Children.Add(title);
            left = Ui.T("", 30, "Accent", FontWeights.Medium);
            left.Margin = new Thickness(0, 2, 0, 4);
            stack.Children.Add(left);
            var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Child = bar, Margin = new Thickness(0, 0, 0, 8) };
            track.SetResourceReference(Border.BackgroundProperty, "Hover");
            bar.SetResourceReference(Border.BackgroundProperty, "Accent");
            stack.Children.Add(track);
            finish = Ui.T("", 12.5, "Text2");
            stack.Children.Add(finish);
            next = Ui.Wrapped(Ui.T("", 12.5, "Text3"));
            next.Margin = new Thickness(0, 2, 0, 10);
            stack.Children.Add(next);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            go = Ui.Btn("Next step", "PrimaryButton", Advance);
            AutomationProperties.SetName(go, "Next step");
            pause = Ui.Btn("Pause", "SecondaryButton", TogglePause);
            pause.Margin = new Thickness(8, 0, 0, 0);
            AutomationProperties.SetName(pause, "Pause routine");
            buttons.Children.Add(go);
            buttons.Children.Add(pause);
            stack.Children.Add(buttons);

            var card = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(18, 12, 12, 14), Margin = new Thickness(14), Child = stack };
            card.SetResourceReference(Border.BackgroundProperty, "Panel");
            card.SetResourceReference(Border.BorderBrushProperty, "Line");
            card.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.25 };
            card.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            Content = card;

            Loaded += (s, e) =>
            {
                Rect work = SystemParameters.WorkArea;
                Left = work.Right - ActualWidth - 8;
                Top = work.Bottom - ActualHeight - 8;
            };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };
            tick.Tick += (s, e) => Show_();
            Closed += (s, e) => { tick.Stop(); if (open == this) open = null; };
            tick.Start();
            Show_();
        }

        TimeSpan Left_()
        {
            if (paused) return pausedLeft;
            return TimeSpan.FromMinutes(routine.Steps[step].Item2) - (DateTime.Now - stepStarted);
        }

        void Advance()
        {
            if (step + 1 >= routine.Steps.Count)
            {
                Program.Trace("routine done: " + routine.Name);
                if (Finished != null) Finished(routine);
                Close();
                return;
            }
            step++;
            stepStarted = DateTime.Now;
            paused = false;
            Show_();
        }

        void TogglePause()
        {
            if (paused) { stepStarted = DateTime.Now - (TimeSpan.FromMinutes(routine.Steps[step].Item2) - pausedLeft); paused = false; }
            else { pausedLeft = Left_(); paused = true; }
            Show_();
        }

        void Show_()
        {
            var s = routine.Steps[step];
            TimeSpan l = Left_();
            bool over = l < TimeSpan.Zero;
            TimeSpan a = over ? l.Negate() : l;
            count.Text = routine.Name + " · step " + (step + 1) + " of " + routine.Steps.Count;
            title.Text = s.Item1;
            left.Text = (over ? "+" : "") + ((int)a.TotalMinutes).ToString(CultureInfo.InvariantCulture) + ":" + a.Seconds.ToString("00", CultureInfo.InvariantCulture);
            left.SetResourceReference(TextBlock.ForegroundProperty, over ? "Warn" : paused ? "Text3" : "Accent");
            double frac = Math.Max(0, Math.Min(1, 1 - l.TotalSeconds / (s.Item2 * 60.0)));
            bar.Width = 306 * frac;
            DateTime done = routine.FinishAt(DateTime.Now, step, over ? TimeSpan.Zero : l);
            finish.Text = paused ? "Paused" : (over ? "Running over. " : "") + "Done by " + Fmt.Time(done);
            next.Text = step + 1 < routine.Steps.Count ? "Next: " + routine.Steps[step + 1].Item1 + ", " + routine.Steps[step + 1].Item2 + " min" : "Last step";
            go.Content = step + 1 < routine.Steps.Count ? "Next step" : "Finish";
            pause.Content = paused ? "Resume" : "Pause";
        }
    }
}
