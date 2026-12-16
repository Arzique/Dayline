using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Dayline
{
    // The desktop widgets besides the calendar. Each can be opened from the app's Widgets page.
    static class WidgetKinds
    {
        public const string Calendar = "calendar", Due = "due", Countdown = "countdown", Focus = "focus";

        public static readonly string[] All = { Calendar, Due, Countdown, Focus };

        public static string Name(string id)
        {
            switch (id)
            {
                case Calendar: return "Calendar";
                case Due: return "Due this week";
                case Countdown: return "Countdown";
                case Focus: return "Focus timer";
            }
            return id;
        }

        public static string Blurb(string id)
        {
            switch (id)
            {
                case Calendar: return "Today's classes and events, what's next, free time and what to bring. Collapses to just what's on now.";
                case Due: return "Assignments, exams and tasks due in the next 7 days. Tick them off right on the desktop.";
                case Countdown: return "Days until your next exam or big deadline.";
                case Focus: return "A 25-minute focus timer with a ring that fills, tied to whatever is on now.";
            }
            return "";
        }
    }

    // A themed card with a soft shadow, the same chrome the calendar widget uses.
    class MiniCard : Grid
    {
        public const double Width0 = 280;
        protected readonly StackPanel Body = new StackPanel { Margin = new Thickness(16, 12, 12, 14) };
        readonly Border card = new Border { BorderThickness = new Thickness(1) };
        readonly Border shadow;
        public Action Closed;

        public MiniCard(string title)
        {
            Width = Width0 + 2 * WidgetView.ShadowPad;
            this.SetResourceReference(TextElement.FontFamilyProperty, "BodyFont");
            shadow = new Border
            {
                Margin = new Thickness(WidgetView.ShadowPad),
                Background = Brushes.Black,
                IsHitTestVisible = false,
                Effect = new DropShadowDirectionEffect { BlurRadius = 18, ShadowDepth = 2, Direction = 270, Opacity = 0.32 }
            };
            Children.Add(shadow);
            card.Margin = new Thickness(WidgetView.ShadowPad);
            card.SetResourceReference(Border.BackgroundProperty, "Panel");
            card.SetResourceReference(Border.BorderBrushProperty, "Line");
            Children.Add(card);
            SizeChanged += (s, e) => Clip();

            var head = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            TextBlock t = Ui.T(title, 13, "Text3", FontWeight.Medium);
            t.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            head.Children.Add(t);
            Button close = Ui.Btn("", "IconButton", () => { if (Closed != null) Closed(); });
            close.Width = close.Height = 22;
            close.FontSize = 9;
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.Margin = new Thickness(0, -4, -6, 0);
            ToolTip.SetTip(close, "Close this widget");
            AutomationProperties.SetName(close, "Close " + title);
            head.Children.Add(close);
            Body.Children.Add(head);
            card.Child = Body;
            Restyle();
        }

        public void Restyle()
        {
            double r = ThemeKit.Current.Radius;
            card.CornerRadius = new CornerRadius(r);
            shadow.CornerRadius = new CornerRadius(r);
            Clip();
        }

        void Clip()
        {
            if (Bounds.Width <= 0) return;
            double pad = WidgetView.ShadowPad, r = ThemeKit.Current.Radius;
            // The clip is in the shadow's own coordinates, which start inside the padding.
            var outer = new RectangleGeometry(new Rect(-pad, -pad, Bounds.Width, Bounds.Height));
            var inner = new RectangleGeometry(new Rect(0, 0, Bounds.Width - 2 * pad, Bounds.Height - 2 * pad), r, r);
            ((Control)Children[0]).Clip = new CombinedGeometry(GeometryCombineMode.Exclude, outer, inner);
        }

        // Everything after the heading row.
        protected void Clear()
        {
            while (Body.Children.Count > 1) Body.Children.RemoveAt(1);
        }
    }

    sealed class DueWidget : MiniCard
    {
        public Action<DueItem, bool> Toggled;
        public Action<DueItem> Opened;          // Canvas items open their page, Lyceum items open Lyceum

        public DueWidget() : base("Due this week") { }

        public void Show(List<DueItem> due, DateTime now)
        {
            Restyle();
            Clear();
            if (due.Count == 0)
            {
                Body.Children.Add(Ui.T("Nothing due this week.", 13, "Text2"));
                return;
            }
            foreach (DueItem item in due.Take(7))
            {
                var text = new StackPanel();
                text.Children.Add(Ui.Wrapped(Ui.T(item.Title, 13, "Text"), 2, 17));
                string when = DueList.When(item, now);
                string sub = (item.Course.Length > 0 ? item.Course + ", " : "") + when;
                text.Children.Add(Ui.T(sub, 11.5, item.IsOverdue(now) || (item.Due.HasValue && item.Due.Value.Date == now.Date) ? "Warn" : "Text3"));
                var check = new CheckBox { Content = text, Margin = new Thickness(0, 3, 0, 3) };
                AutomationProperties.SetName(check, item.Title);
                DueItem it = item;
                check.Checked += (s, e) => Dispatcher.UIThread.Post((() => { if (Toggled != null) Toggled(it, true); }));
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                row.Children.Add(check);
                if (Opened != null && (item.Url != null || item.Source == "Lyceum"))
                {
                    var open = new Button { Content = Icons.Make(Icons.OpenOut, 12, "Text3"), Classes = { "IconButton" }, Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 2, -4, 0) };
                    ToolTip.SetTip(open, "Open in " + (item.Url != null ? item.Source : "Lyceum"));
                    AutomationProperties.SetName(open, "Open " + item.Title);
                    open.Click += (s, e) => Opened(it);
                    Grid.SetColumn(open, 1);
                    row.Children.Add(open);
                }
                Body.Children.Add(row);
            }
            if (due.Count > 7) Body.Children.Add(Ui.T("+" + (due.Count - 7) + " more", 12, "Text3"));
        }
    }

    sealed class CountdownWidget : MiniCard
    {
        public CountdownWidget() : base("Countdown") { }

        // Exams first, then the next dated deadline.
        public void Show(List<DueItem> due, DateTime now)
        {
            Restyle();
            Clear();
            DueItem target = due.Where(d => d.Due.HasValue && d.Due.Value >= now.Date && (d.Kind == "exam" || d.Kind == "quiz")).OrderBy(d => d.Due).FirstOrDefault()
                ?? due.Where(d => d.Due.HasValue && d.Due.Value >= now && d.Kind != "review").OrderBy(d => d.Due).FirstOrDefault();
            if (target == null)
            {
                Body.Children.Add(Ui.T("No exams or deadlines coming up.", 13, "Text2"));
                return;
            }
            int days = (int)(target.Due.Value.Date - now.Date).TotalDays;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock big = Ui.T(days == 0 ? Fmt.Span(target.Due.Value - now) : days.ToString(CultureInfo.CurrentCulture), days == 0 ? 30 : 48, "Accent", FontWeight.Medium);
            big.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            row.Children.Add(big);
            if (days > 0)
            {
                TextBlock unit = Ui.T(days == 1 ? " day" : " days", 16, "Text2");
                unit.VerticalAlignment = VerticalAlignment.Bottom;
                unit.Margin = new Thickness(4, 0, 0, 10);
                row.Children.Add(unit);
            }
            Body.Children.Add(row);
            Body.Children.Add(Ui.Wrapped(Ui.T("until " + target.Title, 14, "Text", FontWeight.Medium)));
            string sub = (target.Course.Length > 0 ? target.Course + ", " : "") + target.Due.Value.ToString("dddd, MMM d", CultureInfo.CurrentCulture);
            Body.Children.Add(Ui.T(sub, 12, "Text3"));
        }
    }

    // One focus timer for the whole app: the desktop widget and the Study page both drive it.
    sealed class FocusClock
    {
        // Round and break lengths, from Settings (or the - and + buttons before a round starts).
        public static TimeSpan Work = TimeSpan.FromMinutes(25), Rest = TimeSpan.FromMinutes(5);
        public static readonly int[] Lengths = { 10, 15, 20, 25, 30, 45, 50, 60, 90 };
        public Action<int> LengthChanged;       // minutes, so the controller can save it

        public void SetLengths(int workMinutes, int restMinutes)
        {
            Work = TimeSpan.FromMinutes(Math.Max(1, Math.Min(180, workMinutes)));
            Rest = TimeSpan.FromMinutes(Math.Max(1, Math.Min(60, restMinutes)));
            if (!Running) remaining = Resting ? Rest : Work;
            Fire();
        }

        // One step longer or shorter, before a round starts.
        public void Nudge(int direction)
        {
            if (Running || Resting) return;
            int now = (int)Work.TotalMinutes;
            int next = direction > 0 ? Lengths.FirstOrDefault(m => m > now) : Lengths.LastOrDefault(m => m < now);
            if (next == 0) return;
            SetLengths(next, (int)Rest.TotalMinutes);
            if (LengthChanged != null) LengthChanged(next);
        }
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        DateTime? endsAt;
        public DateTime? EndsAt { get { return endsAt; } }
        TimeSpan remaining = Work;
        public bool Resting { get; private set; }
        public string Label = "";            // what the session is for, if you picked something
        public string Context = "";          // the class or deadline at hand, used when no label is set
        public int Rounds;                   // work sessions finished today
        DateTime roundsDay = DateTime.Today;
        public event Action Changed;
        public Action<string> Finished;
        public Action<int, string> RoundDone;    // minutes of focus and what it was for, when a work round ends
        static readonly string[] BreakIdeas =
        {
            "Stand up and stretch your back and shoulders.", "Get a glass of water.", "Look at something 20 feet away for 20 seconds.",
            "Walk to the end of the hall and back.", "Roll your neck and wrists.", "Step outside for a minute of fresh air."
        };

        public FocusClock()
        {
            tick.Tick += (s, e) =>
            {
                // Nobody at the keyboard for 5 minutes during work: pause and ask on return.
                if (endsAt.HasValue && !Resting && PauseWhenIdle && IdleTime() > TimeSpan.FromMinutes(5))
                {
                    remaining = endsAt.Value - DateTime.Now + IdleTime();
                    if (remaining > Work) remaining = Work;
                    endsAt = null;
                    tick.Stop();
                    Program.Trace("focus paused for idle");
                    if (Finished != null) Finished("Paused: no keyboard or mouse for 5 minutes. Press start when you're back.");
                    Fire();
                    return;
                }
                if (endsAt.HasValue && DateTime.Now >= endsAt.Value)
                {
                    if (!Resting) { if (roundsDay != DateTime.Today) { roundsDay = DateTime.Today; Rounds = 0; } Rounds++; }
                    string done = Resting ? "Break's over. Ready for another round?" : "Nice work. Take a " + (int)Rest.TotalMinutes + "-minute break: " + BreakIdeas[DateTime.Now.Minute % BreakIdeas.Length].ToLowerInvariant();
                    if (!Resting && RoundDone != null) RoundDone((int)Work.TotalMinutes, Showing);
                    Resting = !Resting;
                    endsAt = null;
                    remaining = Resting ? Rest : Work;
                    tick.Stop();
                    if (Finished != null) Finished(done);
                }
                Fire();
            };
        }

        public static bool PauseWhenIdle = true;

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct LastInput { public uint Size; public uint Time; }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
        [System.Runtime.InteropServices.DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
        static extern double CGEventSourceSecondsSinceLastEventType(int source, uint eventType);

        // How long since the last key press or mouse move, on Windows or a Mac.
        static TimeSpan IdleTime()
        {
            try
            {
                if (OperatingSystem.IsMacOS()) return TimeSpan.FromSeconds(CGEventSourceSecondsSinceLastEventType(1, uint.MaxValue));
                if (!OperatingSystem.IsWindows()) return TimeSpan.Zero;
                var li = new LastInput { Size = 8 };
                if (!GetLastInputInfo(ref li)) return TimeSpan.Zero;
                return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - li.Time));
            }
            catch (Exception) { return TimeSpan.Zero; }
        }

        public bool Running { get { return endsAt.HasValue; } }
        public TimeSpan Total { get { return Resting ? Rest : Work; } }
        public TimeSpan Left { get { TimeSpan l = endsAt.HasValue ? endsAt.Value - DateTime.Now : remaining; return l < TimeSpan.Zero ? TimeSpan.Zero : l; } }
        public bool Fresh { get { return !Running && Left >= Total; } }
        public string Showing { get { return Resting ? "Break" : Label.Length > 0 ? Label : Context.Length > 0 ? "Focus on " + Context : "Focus"; } }

        public void Toggle()
        {
            if (endsAt.HasValue) { remaining = endsAt.Value - DateTime.Now; endsAt = null; tick.Stop(); }
            else { endsAt = DateTime.Now + remaining; tick.Start(); }
            Fire();
        }

        public void Start(string label)
        {
            Label = label ?? "";
            Resting = false;
            remaining = Work;
            endsAt = DateTime.Now + remaining;
            tick.Start();
            Fire();
        }

        public void Reset()
        {
            endsAt = null;
            tick.Stop();
            Resting = false;
            remaining = Work;
            Label = "";
            Fire();
        }

        void Fire() { if (Changed != null) Changed(); }
    }

    sealed class FocusWidget : MiniCard
    {
        readonly FocusClock clock;

        public FocusWidget(FocusClock shared) : base("Focus timer")
        {
            clock = shared;
            Action redraw = Draw;
            clock.Changed += redraw;
            Unloaded += (s, e) => clock.Changed -= redraw;
            Loaded += (s, e) => { clock.Changed -= redraw; clock.Changed += redraw; };
            Draw();
        }

        public void SetContext(string now)
        {
            if (clock.Context == (now ?? "")) return;
            clock.Context = now ?? "";
            Draw();
        }

        void Draw()
        {
            Restyle();
            Clear();
            double done = 1 - clock.Left.TotalSeconds / clock.Total.TotalSeconds;
            var ring = FocusRing.Make(120, 9, done, clock.Resting);
            ring.Margin = new Thickness(0, 4, 0, 8);
            TextBlock time = Ui.T(FocusRing.Clock(clock.Left), 24, "Text", FontWeight.Medium);
            time.HorizontalAlignment = HorizontalAlignment.Center;
            time.VerticalAlignment = VerticalAlignment.Center;
            time.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
            ring.Children.Add(time);
            Body.Children.Add(ring);

            TextBlock label = Ui.T(clock.Showing, 12.5, "Text2");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            Body.Children.Add(label);
            if (clock.Fresh && !clock.Resting) { Control pick = FocusRing.LengthPicker(clock, 12); pick.Margin = new Thickness(0, 6, 0, 0); Body.Children.Add(pick); }

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
            Button go = Ui.Btn(clock.Running ? "Pause" : (clock.Fresh ? "Start" : "Resume"), "PrimaryButton", clock.Toggle);
            buttons.Children.Add(go);
            Button reset = Ui.Btn("Reset", "SecondaryButton", clock.Reset);
            reset.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(reset);
            Body.Children.Add(buttons);
        }
    }

    static class FocusRing
    {
        // "−  25 min  +" before a round starts: pick the round length right where you start it.
        public static Control LengthPicker(FocusClock clock, double size = 13)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 6 };
            Button less = Ui.Btn("−", "IconButton", () => clock.Nudge(-1));
            Button more = Ui.Btn("+", "IconButton", () => clock.Nudge(1));
            less.FontSize = more.FontSize = size + 3;
            AutomationProperties.SetName(less, "Shorter rounds");
            AutomationProperties.SetName(more, "Longer rounds");
            ToolTip.SetTip(less, "Shorter rounds");
            ToolTip.SetTip(more, "Longer rounds");
            TextBlock len = Ui.T((int)FocusClock.Work.TotalMinutes + " min", size, "Text2");
            len.VerticalAlignment = VerticalAlignment.Center;
            len.MinWidth = 52;
            len.TextAlignment = TextAlignment.Center;
            Typography.SetNumeralAlignment(len, FontNumeralAlignment.Tabular);
            row.Children.Add(less);
            row.Children.Add(len);
            row.Children.Add(more);
            return row;
        }

        public static string Clock(TimeSpan left)
        {
            return ((int)left.TotalMinutes).ToString("00", CultureInfo.InvariantCulture) + ":" + left.Seconds.ToString("00", CultureInfo.InvariantCulture);
        }

        // A track and an arc that fills clockwise from the top.
        public static Grid Make(double size, double stroke, double done, bool resting)
        {
            var ring = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center };
            var track = new Ellipse { StrokeThickness = stroke };
            track.SetResourceReference(Shape.StrokeProperty, "Hover");
            ring.Children.Add(track);
            if (done > 0.002)
            {
                double c = size / 2, r = size / 2 - stroke / 2, a1 = Math.Min(done, 0.9999) * 2 * Math.PI;
                var fig = new PathFigure { StartPoint = new Point(c, c - r) };
                fig.Segments.Add(new ArcSegment { Point = new Point(c + r * Math.Sin(a1), c - r * Math.Cos(a1)), Size = new Size(r, r), IsLargeArc = a1 > Math.PI, SweepDirection = SweepDirection.Clockwise });
                var arc = new Path { Data = new PathGeometry { Figures = new PathFigures { fig } }, StrokeThickness = stroke, StrokeLineCap = PenLineCap.Round };
                arc.SetResourceReference(Shape.StrokeProperty, resting ? "Text3" : "Accent");
                ring.Children.Add(arc);
            }
            return ring;
        }
    }
}
