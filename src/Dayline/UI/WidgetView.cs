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
    // What the day view shows beyond calendar events: deadlines and free time.
    sealed class DayExtras
    {
        public List<DueItem> Due = new List<DueItem>();
        public List<Gap> Gaps = new List<Gap>();
        public int TravelMinutes = 8;
        public string Problem;      // a Canvas or Lyceum sync problem, already worded
        public string Filter = "all";       // all, school or life
        public List<DueItem> Tonight = new List<DueItem>();     // after 6 PM: due before midnight
        public List<DueItem> Feedback = new List<DueItem>();    // Canvas feedback not opened yet
        public DueItem Highlight;                               // today's one big thing
        public List<Habit> Habits = new List<Habit>();          // habits for this part of the day, not done yet
        public string HeadsUp;                                  // "Physics in 5 min, Room 204"
        public string Weather;                                  // "52°, cloudy. Rain likely around 3 PM."
        public int WeatherCode = -1;                            // WMO code for the icon, -1 when unknown
        public bool WeatherNight;
        public string FitNote;                                  // "1 hr over: ..." when tasks have estimates
        public bool FitOver;
    }

    // The card: today's headline, what to have ready, the rest of the day, and a peek at tomorrow.
    sealed class WidgetView : Grid
    {
        public const double CardWidth = 336;
        public const double ShadowPad = 18;
        const double TimeColumn = 62;

        public Action SyncClicked, SettingsClicked, OpenCalendarClicked;
        public Action<string> JoinClicked;
        public Action<NeedItem, bool> NeedToggled;
        public Action<string> NeedAdded;
        public Action<NeedItem> NeedRemoved;
        public Action<int> DayStepped;      // +1 or -1 to move, 0 to return to today
        public Action<bool> CompactToggled;
        public Action<DueItem, bool> DueToggled;
        public Action<string> TaskAdded;
        public Action<DueItem> TaskRemoved;
        public Action<Gap, GapIdea> GapFilled;
        public Action<string> DueFilterChanged;
        public Action<string> BlockRemoved;
        public Action<string> LyceumOpened;
        public Func<CalEvent, string> EventUrl;             // the event's page in Google Calendar, or null
        DateTime planNow = DateTime.Now;
        public Action<string> LinkOpened;
        public Action<DueItem> FeedbackOpened;
        public Action<Habit, int> HabitLogged;
        public Action HabitsOpened;

        const int MaxCompactEvents = 3;

        readonly Grid shadowHost = new Grid { IsHitTestVisible = false };
        readonly Border marginLine = new Border { Width = 1.5, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left };
        Border shadow;
        double radius = 12;
        readonly Border card = new Border();
        readonly DockPanel dayPanel = new DockPanel();
        readonly Grid compactPanel = new Grid { Margin = new Thickness(16, 10, 8, 12) };
        readonly StackPanel compactBody = new StackPanel();
        readonly TextBlock dayNumber = Ui.T("", 42, "Text", FontWeight.Light);
        readonly TextBlock dayName = Ui.T("", 15, "Text", FontWeight.Medium);
        readonly TextBlock summary = Ui.T("", 12.5, "Text2");
        readonly StackPanel body = new StackPanel { Margin = new Thickness(6, 0, 6, 6) };
        readonly ScrollViewer scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false
        };
        readonly Button aheadButton = new Button();
        readonly TextBlock tomorrow = Ui.T("", 12.5, "Text2");
        readonly TextBlock tomorrowMore = Ui.T("", 12, "Text3");
        readonly TextBlock status = Ui.T("", 11.5, "Text3");
        readonly Button fixButton = new Button();

        readonly HashSet<string> expanded = new HashSet<string>();
        bool earlierOpen;
        bool addOpen, focusAdd;
        string addDraft = "";
        bool addingTask;            // the add field is for a task rather than something to bring
        bool dueOpen = true;
        DayExtras extras = new DayExtras();
        TextBox addField;
        DateTime shownDay;
        bool showingToday = true;
        Action rerender;

        public WidgetView()
        {
            Width = CardWidth + 2 * ShadowPad;
            this.SetResourceReference(TextElement.FontFamilyProperty, "BodyFont");

            // The shadow is clipped to outside the card so a translucent card stays see-through.
            shadow = new Border
            {
                Margin = new Thickness(ShadowPad),
                CornerRadius = new CornerRadius(12),
                Background = Brushes.Black,
                Effect = new DropShadowDirectionEffect { BlurRadius = 18, ShadowDepth = 2, Direction = 270, Opacity = 0.32 }
            };
            shadowHost.Children.Add(shadow);
            Children.Add(shadowHost);

            card.Margin = new Thickness(ShadowPad);
            card.CornerRadius = new CornerRadius(12);
            card.BorderThickness = new Thickness(1);
            card.SetResourceReference(Border.BackgroundProperty, "Panel");
            card.SetResourceReference(Border.BorderBrushProperty, "Frame");
            Children.Add(card);
            marginLine.Margin = new Thickness(ShadowPad + 22, ShadowPad + 1, 0, ShadowPad + 1);
            marginLine.SetResourceReference(Border.BackgroundProperty, "Margin");
            Children.Add(marginLine);
            SizeChanged += (s, e) => ClipShadow(e.NewSize);

            BuildDayPanel();
            BuildCompactPanel();
            card.Child = dayPanel;
        }

        // True while someone is typing, when rebuilding the card would take the field away from them.
        public bool IsEditing { get { return addField != null && addField.IsKeyboardFocusWithin; } }

        void ClipShadow(Size size)
        {
            var outer = new RectangleGeometry(new Rect(size));
            var inner = new RectangleGeometry(new Rect(ShadowPad, ShadowPad, size.Width - 2 * ShadowPad, size.Height - 2 * ShadowPad), radius, radius);
            shadowHost.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, outer, inner);
        }

        void BuildDayPanel()
        {
            var header = new Grid { Margin = new Thickness(16, 12, 10, 10) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            dayNumber.Margin = new Thickness(0, -6, 12, -4);
            dayNumber.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(dayNumber);
            var headings = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            summary.TextTrimming = TextTrimming.CharacterEllipsis;
            dayName.TextTrimming = TextTrimming.CharacterEllipsis;
            headings.Children.Add(dayName);
            headings.Children.Add(summary);
            SetColumn(headings, 1);
            header.Children.Add(headings);
            var arrows = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(4, 0, 0, 0) };
            arrows.Children.Add(IconButton("", "Previous day", () => Step(-1)));
            arrows.Children.Add(IconButton("", "Next day", () => Step(1)));
            arrows.Children.Add(IconButton("", "Compact view", () => SetCompact(true)));
            SetColumn(arrows, 2);
            header.Children.Add(arrows);
            DockPanel.SetDock(header, Dock.Top);
            dayPanel.Children.Add(header);

            var footer = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 8, 8, 6) };
            footer.SetResourceReference(Border.BorderBrushProperty, "Line");
            var footerStack = new StackPanel();
            footer.Child = footerStack;

            var aheadRow = new Grid();
            aheadRow.ColumnDefinitions.Add(new ColumnDefinition());
            aheadRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tomorrow.TextTrimming = TextTrimming.CharacterEllipsis;
            aheadRow.Children.Add(tomorrow);
            tomorrowMore.Margin = new Thickness(8, 0, 0, 0);
            tomorrowMore.VerticalAlignment = VerticalAlignment.Center;
            SetColumn(tomorrowMore, 1);
            aheadRow.Children.Add(tomorrowMore);
            aheadButton.Classes.Add("RowButton");
            aheadButton.Margin = new Thickness(-10, -3, 0, -1);
            aheadButton.Content = aheadRow;
            aheadButton.Click += (s, e) => Step(showingToday ? 1 : 0);
            footerStack.Children.Add(aheadButton);

            var statusRow = new Grid();
            statusRow.ColumnDefinitions.Add(new ColumnDefinition());
            statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            status.VerticalAlignment = VerticalAlignment.Center;
            status.TextTrimming = TextTrimming.CharacterEllipsis;
            var statusLine = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            statusLine.Children.Add(status);
            fixButton.Classes.Add("RowButton");
            fixButton.Content = "Fix";
            fixButton.FontSize = 11.5;
            fixButton.Padding = new Thickness(6, 1, 6, 1);
            fixButton.Margin = new Thickness(4, -2, 0, -2);
            fixButton.SetResourceReference(TemplatedControl.ForegroundProperty, "Warn");
            ToolTip.SetTip(fixButton, "Open the settings to fix it");
            AutomationProperties.SetName(fixButton, "Fix sync in settings");
            fixButton.Click += (s, e) => Fire(SettingsClicked);
            fixButton.IsVisible = false;
            statusLine.Children.Add(fixButton);
            statusRow.Children.Add(statusLine);
            var icons = new StackPanel { Orientation = Orientation.Horizontal };
            icons.Children.Add(IconButton("", "Add a task", OpenTaskField));
            icons.Children.Add(IconButton("", "Open Google Calendar", () => Fire(OpenCalendarClicked)));
            icons.Children.Add(IconButton("", "Sync now", () => Fire(SyncClicked)));
            icons.Children.Add(IconButton("", "Settings", () => Fire(SettingsClicked)));
            SetColumn(icons, 1);
            statusRow.Children.Add(icons);
            footerStack.Children.Add(statusRow);

            DockPanel.SetDock(footer, Dock.Bottom);
            dayPanel.Children.Add(footer);

            scroller.Content = body;
            dayPanel.Children.Add(scroller);
        }

        static void Fire(Action a) { if (a != null) a(); }

        void Step(int delta) { if (DayStepped != null) DayStepped(delta); }

        void SetCompact(bool compact) { if (CompactToggled != null) CompactToggled(compact); }

        static Button IconButton(string glyph, string name, Action click)
        {
            Button b = Ui.Btn(glyph, "IconButton", click);
            ToolTip.SetTip(b, name);
            AutomationProperties.SetName(b, name);
            return b;
        }

        static SkinId Look { get { return ThemeKit.Current.Id; } }

        // Corner shape and the notebook's margin line follow the skin.
        void ApplySkin(bool dayView)
        {
            radius = ThemeKit.Current.Radius;
            card.CornerRadius = new CornerRadius(radius);
            shadow.CornerRadius = new CornerRadius(radius);
            card.BorderThickness = new Thickness(ThemeKit.Current.Frame);
            bool notebook = dayView && Look == SkinId.Notebook;
            marginLine.IsVisible = notebook;
            card.Padding = new Thickness(notebook ? 22 : 0, 0, 0, 0);
            if (Bounds.Width > 0) ClipShadow(new Size(Bounds.Width, Bounds.Height));
        }

        // Settings can be taller than a small screen, so they scroll.
        public void ShowSetup(Control panel)
        {
            ApplySkin(false);
            card.Child = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
                Content = panel
            };
        }

        public void ShowDay(DayPlan plan, List<NeedItem> needs, DayExtras info, string statusText, string statusDetail, bool warn, bool loaded)
        {
            extras = info ?? new DayExtras();
            planNow = plan.Now;
            ApplySkin(true);
            rerender = () => ShowDay(plan, needs, info, statusText, statusDetail, warn, loaded);
            if (card.Child != dayPanel) card.Child = dayPanel;
            if (shownDay != plan.Day)
            {
                shownDay = plan.Day;
                scroller.Offset = new Vector(scroller.Offset.X, 0);
            }
            showingToday = plan.IsToday;

            dayNumber.Text = plan.Day.Day.ToString(CultureInfo.CurrentCulture);
            dayNumber.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            dayName.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            dayNumber.SetResourceReference(TextBlock.ForegroundProperty, plan.IsToday ? "Text" : "Text2");
            dayName.Text = plan.Day.ToString("dddd, MMM", CultureInfo.CurrentCulture);
            summary.Text = loaded ? plan.Summary : (warn ? "Couldn't load your calendar" : "Loading your calendar…");

            body.Children.Clear();
            addField = null;
            if (plan.IsToday && extras.Weather != null)
            {
                TextBlock w = Ui.Wrapped(Ui.T(extras.Weather, 12.5, "Text2"));
                var wrow = new DockPanel { Margin = new Thickness(10, 0, 10, 6) };
                if (extras.WeatherCode >= 0)
                {
                    Control icon = Icons.Make(Icons.ForWeather(extras.WeatherCode, extras.WeatherNight), 15, "Text2");
                    icon.Margin = new Thickness(0, 1, 6, 0);
                    icon.VerticalAlignment = VerticalAlignment.Top;
                    DockPanel.SetDock(icon, Dock.Left);
                    wrow.Children.Add(icon);
                }
                wrow.Children.Add(w);
                AutomationProperties.SetName(wrow, "Weather: " + extras.Weather);
                body.Children.Add(wrow);
            }
            if (plan.IsToday && extras.HeadsUp != null) body.Children.Add(HeadsUpStrip());
            if (plan.IsToday && extras.Tonight.Count > 0) body.Children.Add(TonightBanner(plan.Now));
            if (plan.IsToday && extras.Highlight != null && !extras.Highlight.Done)
            {
                var hl = new StackPanel { Margin = new Thickness(10, 4, 10, 6) };
                hl.Children.Add(Ui.T("Today's highlight", 12, "Text3", FontWeight.Medium));
                hl.Children.Add(DueRow(extras.Highlight, plan.Now));
                body.Children.Add(hl);
            }
            foreach (CalEvent e in plan.AllDay) AddRow(plan, e, "All day", false);
            if (Look == SkinId.Strip) body.Children.Add(DayStrip(plan));
            if (Look == SkinId.Dial && plan.IsToday)
            {
                Control face = DialFace(plan, 210);
                face.HorizontalAlignment = HorizontalAlignment.Center;
                face.Margin = new Thickness(0, 4, 0, 10);
                body.Children.Add(face);
            }
            foreach (CalEvent e in plan.Current) body.Children.Add(Headline(plan, e));
            if (plan.Next != null) body.Children.Add(Headline(plan, plan.Next));
            AddNeeds(needs);
            var gaps = new Queue<Gap>(plan.IsToday ? extras.Gaps : new List<Gap>());
            foreach (CalEvent e in plan.Later)
            {
                while (gaps.Count > 0 && gaps.Peek().End <= e.Start) AddGap(gaps.Dequeue());
                AddRow(plan, e, Fmt.Time(e.Start), false);
            }
            while (gaps.Count > 0) AddGap(gaps.Dequeue());
            if (plan.Earlier.Count > 0) AddEarlier(plan);
            if (plan.IsToday) AddDue(plan.Now);
            if (plan.IsToday && extras.Habits.Count > 0) AddHabits(plan.Now);
            scroller.IsVisible = !(body.Children.Count == 0);

            FillAhead(plan);
            status.Text = statusText;
            ToolTip.SetTip(status, string.IsNullOrEmpty(statusDetail) ? null : statusDetail);
            status.SetResourceReference(TextBlock.ForegroundProperty, warn ? "Warn" : "Text3");
            fixButton.IsVisible = warn;
        }

        void BuildCompactPanel()
        {
            compactPanel.ColumnDefinitions.Add(new ColumnDefinition());
            compactPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            compactPanel.Children.Add(compactBody);
            Button expand = IconButton("", "Full view", () => SetCompact(false));
            expand.VerticalAlignment = VerticalAlignment.Top;
            expand.Margin = new Thickness(4, -5, 0, 0);
            SetColumn(expand, 1);
            compactPanel.Children.Add(expand);
        }

        // The collapsed card: only what's happening now, or what's next if nothing is.
        public void ShowCompact(DayPlan plan, DayExtras info, string statusText, string statusDetail, bool warn, bool loaded)
        {
            extras = info ?? new DayExtras();
            ApplySkin(false);
            rerender = () => ShowCompact(plan, info, statusText, statusDetail, warn, loaded);
            if (card.Child != compactPanel) card.Child = compactPanel;
            addField = null;
            if (addDraft.Trim().Length == 0) addOpen = false;

            compactBody.Children.Clear();
            List<CalEvent> focus = plan.Focus();
            if (!loaded) compactBody.Children.Add(Ui.T(warn ? "Couldn't load your calendar" : "Loading your calendar…", 13.5, "Text2"));
            else if (focus.Count == 0) AddCompactIdle(plan);

            foreach (CalEvent e in focus.Take(MaxCompactEvents))
                compactBody.Children.Add(CompactEvent(e, plan.Now, compactBody.Children.Count > 0));
            if (focus.Count > MaxCompactEvents)
            {
                TextBlock more = Ui.T("+" + (focus.Count - MaxCompactEvents) + " more happening now", 12, "Text3");
                more.Margin = new Thickness(0, 6, 0, 0);
                compactBody.Children.Add(more);
            }

            CalEvent after = plan.Current.Count > 0 ? (plan.Next ?? plan.Later.FirstOrDefault()) : null;
            if (loaded && after != null)
            {
                // The time stays whole; a long title gives way.
                var then = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                string leave = LeaveBy(after, plan.Now, ", leave ");
                TextBlock when = Ui.T(" " + Fmt.Time(after.Start) + leave, 12, leave.Length > 0 ? "Accent" : "Text2");
                DockPanel.SetDock(when, Dock.Right);
                then.Children.Add(when);
                TextBlock name = Ui.T("Then " + after.Title, 12, "Text2");
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                then.Children.Add(name);
                compactBody.Children.Add(then);
            }
            DueItem urgent = extras.Due.FirstOrDefault(d => d.Due.HasValue && d.Due.Value.Date <= plan.Now.Date && d.Kind != "review");
            if (urgent != null)
            {
                TextBlock due = Ui.T(urgent.Title + ", " + DueList.When(urgent, plan.Now), 12, urgent.IsOverdue(plan.Now) ? "Warn" : "Text2");
                due.TextTrimming = TextTrimming.CharacterEllipsis;
                due.Margin = new Thickness(0, 2, 0, 0);
                compactBody.Children.Add(due);
            }
            if (plan.AllDay.Count > 0) compactBody.Children.Add(CompactAllDay(plan));
            if (warn && loaded)
            {
                // Stale information shouldn't look current just because the card is small.
                TextBlock problem = Ui.T(statusText, 11.5, "Warn");
                ToolTip.SetTip(problem, string.IsNullOrEmpty(statusDetail) ? null : statusDetail);
                problem.Margin = new Thickness(0, 6, 0, 0);
                compactBody.Children.Add(problem);
                Button fix = Ui.Btn("Fix in settings", "RowButton", () => Fire(SettingsClicked));
                fix.FontSize = 11.5;
                fix.HorizontalAlignment = HorizontalAlignment.Left;
                fix.Margin = new Thickness(-10, 0, 0, 0);
                fix.SetResourceReference(TemplatedControl.ForegroundProperty, "Warn");
                AutomationProperties.SetName(fix, "Fix sync in settings");
                compactBody.Children.Add(fix);
            }
        }

        Control CompactEvent(CalEvent e, DateTime now, bool spaced)
        {
            var panel = new StackPanel { Margin = new Thickness(0, spaced ? 10 : 0, 0, 0) };
            panel.Children.Add(Countdown(e, now));
            TextBlock title = Ui.Wrapped(Ui.T(e.Title, 15, "Text", FontWeight.Medium), 2, 20);
            title.Margin = new Thickness(0, 1, 0, 1);
            panel.Children.Add(title);
            TextBlock meta = Ui.T(TimeAndPlace(e), 12, "Text2");
            meta.TextTrimming = TextTrimming.CharacterEllipsis;
            panel.Children.Add(meta);
            if (e.MeetUrl != null) panel.Children.Add(JoinButton(e, "SecondaryButton", 6));
            if (e.Start <= now && e.End > e.Start) panel.Children.Add(Progress(e, now));
            return panel;
        }

        void AddCompactIdle(DayPlan plan)
        {
            compactBody.Children.Add(Ui.T(plan.Summary, 13.5, "Text", FontWeight.Medium));
            if (plan.Tomorrow.Count == 0) return;
            TextBlock next = Ui.T("Tomorrow  " + FirstTomorrow(plan), 12, "Text2");
            next.TextTrimming = TextTrimming.CharacterEllipsis;
            next.Margin = new Thickness(0, 2, 0, 0);
            compactBody.Children.Add(next);
        }

        static Control CompactAllDay(DayPlan plan)
        {
            var row = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock text = Ui.T("All day  " + plan.AllDay[0].Title, 12, "Text3");
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            row.Children.Add(text);
            if (plan.AllDay.Count > 1)
            {
                TextBlock more = Ui.T("+" + (plan.AllDay.Count - 1), 12, "Text3");
                more.Margin = new Thickness(8, 0, 0, 0);
                SetColumn(more, 1);
                row.Children.Add(more);
            }
            return row;
        }

        void Toggle(string key)
        {
            if (!expanded.Add(key)) expanded.Remove(key);
            Fire(rerender);
        }

        // The event in progress or coming next, with everything needed to walk in prepared.
        Control Headline(DayPlan plan, CalEvent e)
        {
            DateTime now = plan.Now;
            bool live = e.Start <= now;
            bool board = Look == SkinId.Departures;
            string ink = board ? "OnAccent" : "Text", ink2 = board ? "OnAccent" : "Text2";
            var panel = new StackPanel();
            panel.Children.Add(Countdown(e, now));

            TextBlock title = Ui.Wrapped(Ui.T(e.Title, board ? 19 : 16, ink, board ? FontWeight.Medium : FontWeight.Medium), 3, board ? 24 : 21);
            title.Margin = new Thickness(0, 2, 0, 2);
            title.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            if (Look == SkinId.Notebook && live)
            {
                // A highlighter stroke behind the class that's on now.
                title.SetResourceReference(TextBlock.BackgroundProperty, "Highlight");
                title.HorizontalAlignment = HorizontalAlignment.Left;
                title.Padding = new Thickness(3, 0, 3, 0);
                title.Margin = new Thickness(-3, 2, 0, 2);
            }
            panel.Children.Add(title);

            panel.Children.Add(Ui.Wrapped(Ui.T(TimeAndPlace(e), 12.5, ink2)));
            string leave = live ? "" : LeaveBy(e, now, "Leave by ");
            if (leave.Length > 0) panel.Children.Add(Ui.T(leave, 12.5, board ? "OnAccent" : (e.Start - now).TotalMinutes <= extras.TravelMinutes + 5 ? "Warn" : "Text2", FontWeight.Medium));

            string clash = ConflictOf(plan, e);
            if (clash != null)
            {
                TextBlock warning = Ui.Wrapped(Ui.T(clash, 12, board ? "OnAccent" : "Warn"));
                warning.Margin = new Thickness(0, 2, 0, 0);
                panel.Children.Add(warning);
            }

            if (e.Notes.Length > 0) AddHeadlineNotes(panel, e);

            if (e.MeetUrl != null) panel.Children.Add(JoinButton(e, "PrimaryButton", 8));

            if (live && e.End > e.Start) panel.Children.Add(Progress(e, now));

            var box = new Border { CornerRadius = new CornerRadius(Math.Max(0, radius - 4)), Padding = new Thickness(10, 9, 10, 10), Margin = new Thickness(0, 2, 0, 4) };
            switch (Look)
            {
                case SkinId.Notebook:
                    box.Padding = new Thickness(10, 4, 10, 6);
                    box.Background = Brushes.Transparent;
                    break;
                case SkinId.Departures:
                    box.SetResourceReference(Border.BackgroundProperty, live ? "Accent" : "Surface");
                    if (!live) { ink = "Text"; }
                    box.CornerRadius = new CornerRadius(0);
                    box.Margin = new Thickness(-6, 2, -6, 4);
                    box.Padding = new Thickness(16, 10, 16, 12);
                    break;
                case SkinId.Lyceum:
                    box.SetResourceReference(Border.BackgroundProperty, live ? "Highlight" : "Surface");
                    box.SetResourceReference(Border.BorderBrushProperty, "Accent");
                    box.BorderThickness = new Thickness(live ? 1 : 0);
                    break;
                case SkinId.Cards:
                    // An index card: the red rule along its top edge, title typed large and plain.
                    box.SetResourceReference(Border.BackgroundProperty, "Surface");
                    box.SetResourceReference(Border.BorderBrushProperty, "Margin");
                    box.BorderThickness = new Thickness(0, 2, 0, 0);
                    box.CornerRadius = new CornerRadius(2);
                    title.FontWeight = FontWeight.Normal;
                    title.FontSize = 19;
                    break;
                case SkinId.Chalk:
                    // A chalk box around the class that's on now.
                    box.Background = Brushes.Transparent;
                    box.SetResourceReference(Border.BorderBrushProperty, live ? "Accent" : "Line");
                    box.BorderThickness = new Thickness(live ? 2 : 1);
                    title.FontWeight = FontWeight.Normal;
                    title.FontSize = 19;
                    break;
                default:
                    box.SetResourceReference(Border.BackgroundProperty, "Surface");
                    break;
            }
            if (Look == SkinId.Departures && !live) Recolor(panel);
            if (Look == SkinId.Route && !live && PlaceOf(e).Length > 0)
            {
                // The walk to the next room, as a little route mark.
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(RouteMark());
                panel.Margin = new Thickness(12, 0, 0, 0);
                SetColumn(panel, 1);
                row.Children.Add(panel);
                box.Child = row;
                return box;
            }

            box.Child = panel;
            return box;
        }

        static Control RouteMark()
        {
            var host = new Grid { Width = 40, Height = 40, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) };
            var tile = new Border { CornerRadius = new CornerRadius(8) };
            tile.SetResourceReference(Border.BackgroundProperty, "Hover");
            host.Children.Add(tile);
            var route = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M10,30 H20 V10 H30"), StrokeThickness = 3, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
            route.SetResourceReference(Avalonia.Controls.Shapes.Shape.StrokeProperty, "Accent");
            host.Children.Add(route);
            var start = new Avalonia.Controls.Shapes.Ellipse { Width = 7, Height = 7, StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6.5, 26.5, 0, 0) };
            start.SetResourceReference(Avalonia.Controls.Shapes.Shape.StrokeProperty, "Accent");
            start.SetResourceReference(Avalonia.Controls.Shapes.Shape.FillProperty, "Surface");
            host.Children.Add(start);
            return host;
        }

        // The day from 8 AM to 10 PM as a ruler: block widths true to the clock, gaps left open, a tick at now.
        Control DayStrip(DayPlan plan)
        {
            DateTime from = plan.Day.Date.AddHours(8), to = plan.Day.Date.AddHours(22);
            List<CalEvent> events = plan.Earlier.Concat(plan.Current).Concat(plan.Next != null ? new[] { plan.Next } : new CalEvent[0]).Concat(plan.Later)
                .Where(e => !e.AllDay && e.End > from && e.Start < to).OrderBy(e => e.Start).ToList();
            from = events.Count > 0 && events[0].Start < from ? events[0].Start.Date.AddHours(events[0].Start.Hour) : from;
            var host = new StackPanel { Margin = new Thickness(0, 4, 0, 8) };
            var blocks = new Grid { Height = 34 };
            var track = new Border { CornerRadius = new CornerRadius(5) };
            track.SetResourceReference(Border.BackgroundProperty, "Surface");
            var lane = new Grid();
            DateTime at = from;
            foreach (CalEvent e in events)
            {
                DateTime s0 = e.Start < at ? at : e.Start, e0 = e.End > to ? to : e.End;
                if (e0 <= s0) continue;
                if (s0 > at) lane.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((s0 - at).TotalMinutes, GridUnitType.Star) });
                lane.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((e0 - s0).TotalMinutes, GridUnitType.Star) });
                bool live = e.Start <= plan.Now && e.End > plan.Now, past = e.End <= plan.Now;
                var b = new Border { CornerRadius = new CornerRadius(4), Margin = new Thickness(1, 0, 1, 0), Padding = new Thickness(4, 2, 2, 2), ClipToBounds = true };
                ToolTip.SetTip(b, e.Title + ", " + Fmt.Range(e.Start, e.End));
                b.SetResourceReference(Border.BackgroundProperty, live ? "Accent" : "Rule");
                TextBlock t = Ui.T(e.Title, 10.5, live ? "OnAccent" : past ? "Text3" : "Text");
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                if (past) t.TextDecorations = TextDecorations.Strikethrough;
                b.Child = t;
                SetColumn(b, lane.ColumnDefinitions.Count - 1);
                lane.Children.Add(b);
                at = e0;
            }
            if (at < to) lane.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((to - at).TotalMinutes, GridUnitType.Star) });
            blocks.Children.Add(track);
            blocks.Children.Add(lane);
            if (plan.IsToday && plan.Now > from && plan.Now < to)
            {
                var tick = new Grid();
                tick.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((plan.Now - from).TotalMinutes, GridUnitType.Star) });
                tick.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((to - plan.Now).TotalMinutes, GridUnitType.Star) });
                var line = new Border { Width = 2, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-1, -4, 0, -4) };
                line.SetResourceReference(Border.BackgroundProperty, "Focus");
                SetColumn(line, 1);
                tick.Children.Add(line);
                blocks.Children.Add(tick);
            }
            host.Children.Add(blocks);
            // Hour labels every two hours.
            var hours = new Grid { Margin = new Thickness(0, 3, 0, 0) };
            int first = from.Hour, span = (int)Math.Round((to - from).TotalHours);
            for (int h = 0; h < span; h += 2)
            {
                hours.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Min(2, span - h), GridUnitType.Star) });
                int hour = first + h;
                TextBlock label = Ui.T((hour % 12 == 0 ? 12 : hour % 12) + (hour < 12 ? "a" : "p"), 10.5, "Text3");
                SetColumn(label, hours.ColumnDefinitions.Count - 1);
                hours.Children.Add(label);
            }
            host.Children.Add(hours);
            return host;
        }

        // Departures' upcoming headline isn't on the yellow block, so its text goes back to normal ink.
        static void Recolor(Panel panel)
        {
            foreach (object child in panel.Children)
            {
                var t = child as TextBlock;
                if (t != null) t.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            }
        }

        // A ring for 7 AM to 11 PM with an arc per event and a hand at the current time.
        // The Day dial: the waking day as a clock face. Events sit around the ring at their true times, a hand points at
        // now, and the middle counts down to whatever is on or next.
        public static Control DialFace(DayPlan plan, double size)
        {
            DateTime start = plan.Day.Date.AddHours(6), end = plan.Day.Date.AddHours(24);
            var all = plan.Earlier.Concat(plan.Current).Concat(plan.Next != null ? new[] { plan.Next } : new CalEvent[0]).Concat(plan.Later)
                .Where(e => !e.AllDay).ToList();
            CalEvent first = all.OrderBy(e => e.Start).FirstOrDefault();
            if (first != null && first.Start < start) start = first.Start.Date.AddHours(Math.Max(0, first.Start.Hour));
            double ring = Math.Max(8, size * 0.07);
            double r = size / 2 - ring / 2 - 16, c = size / 2;
            var canvas = new Canvas { Width = size, Height = size };

            var face = new Avalonia.Controls.Shapes.Ellipse { Width = 2 * (r + ring / 2 + 10), Height = 2 * (r + ring / 2 + 10) };
            face.SetResourceReference(Avalonia.Controls.Shapes.Shape.FillProperty, "Hover");
            Canvas.SetLeft(face, c - face.Width / 2);
            Canvas.SetTop(face, c - face.Height / 2);
            canvas.Children.Add(face);
            var track = new Avalonia.Controls.Shapes.Ellipse { Width = 2 * r, Height = 2 * r, StrokeThickness = ring };
            track.SetResourceReference(Avalonia.Controls.Shapes.Shape.StrokeProperty, "Rule");
            Canvas.SetLeft(track, c - r);
            Canvas.SetTop(track, c - r);
            canvas.Children.Add(track);

            // Hour ticks, with a few hours named so the ring reads like a clock.
            double hours = (end - start).TotalHours;
            for (int h = 0; h <= (int)hours; h++)
            {
                DateTime at = start.AddHours(h);
                if (at.Minute != 0) continue;
                double ang = Frac(at, start, end) * 2 * Math.PI;
                bool major = at.Hour % 3 == 0;
                double r0 = r + ring / 2 + 2, r1 = r0 + (major ? 6 : 3);
                var tick = new Avalonia.Controls.Shapes.Line
                {
                    StartPoint = new Point(c + r0 * Math.Sin(ang), c - r0 * Math.Cos(ang)),
                    EndPoint = new Point(c + r1 * Math.Sin(ang), c - r1 * Math.Cos(ang)),
                    StrokeThickness = major ? 1.5 : 1, StrokeLineCap = PenLineCap.Round
                };
                tick.SetResourceReference(Avalonia.Controls.Shapes.Shape.StrokeProperty, "Text3");
                canvas.Children.Add(tick);
                if (major && h < hours && size >= 160)
                {
                    TextBlock label = Ui.T(at.Hour == 12 ? "12" : (at.Hour % 12 == 0 ? "12" : (at.Hour % 12).ToString(CultureInfo.InvariantCulture)), 9.5, "Text3");
                    if (at.Hour == 12) label.Text = "noon";
                    if (at.Hour == 0) label.Text = "mid";
                    double lr = r - ring / 2 - 10;
                    label.Width = 30;
                    label.TextAlignment = TextAlignment.Center;
                    Canvas.SetLeft(label, c + lr * Math.Sin(ang) - 15);
                    Canvas.SetTop(label, c - lr * Math.Cos(ang) - 7);
                    canvas.Children.Add(label);
                }
            }

            foreach (CalEvent e in all)
            {
                DateTime a = e.Start < start ? start : e.Start, b = e.End > end ? end : e.End;
                if (b <= a) continue;
                var arc = Arc(c, r, Frac(a, start, end), Frac(b, start, end));
                arc.StrokeThickness = ring;
                arc.StrokeLineCap = PenLineCap.Flat;
                arc.Stroke = e.BlockKey != null ? ThemeKit.Res("Text3") : ThemeKit.Calendar(e.CalendarIndex);
                if (e.End <= plan.Now) arc.Opacity = 0.35;
                ToolTip.SetTip(arc, e.Title + "\n" + Fmt.Range(e.Start, e.End));
                canvas.Children.Add(arc);
            }

            if (plan.Now > start && plan.Now < end)
            {
                double ang = Frac(plan.Now, start, end) * 2 * Math.PI;
                var hand = new Avalonia.Controls.Shapes.Line
                {
                    StartPoint = new Point(c + (r - ring / 2 - 4) * Math.Sin(ang), c - (r - ring / 2 - 4) * Math.Cos(ang)),
                    EndPoint = new Point(c + (r + ring / 2 + 4) * Math.Sin(ang), c - (r + ring / 2 + 4) * Math.Cos(ang)),
                    StrokeThickness = 2.5, StrokeLineCap = PenLineCap.Round
                };
                hand.SetResourceReference(Avalonia.Controls.Shapes.Shape.StrokeProperty, "Accent");
                canvas.Children.Add(hand);
                var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 7, Height = 7 };
                dot.SetResourceReference(Avalonia.Controls.Shapes.Shape.FillProperty, "Accent");
                Canvas.SetLeft(dot, c + (r + ring / 2 + 4) * Math.Sin(ang) - 3.5);
                Canvas.SetTop(dot, c - (r + ring / 2 + 4) * Math.Cos(ang) - 3.5);
                canvas.Children.Add(dot);
            }

            // The middle: a countdown to what's on or next, or the time when the day is clear.
            CalEvent focus = plan.Current.FirstOrDefault(e => !e.AllDay) ?? plan.Next;
            var mid = new StackPanel { Width = size * 0.56, HorizontalAlignment = HorizontalAlignment.Center };
            string bigText, unitText, whatText = "";
            IBrush tint = null;
            if (focus != null && plan.IsToday)
            {
                bool live = focus.Start <= plan.Now;
                TimeSpan left = live ? focus.End - plan.Now : focus.Start - plan.Now;
                int mins = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
                bigText = mins >= 100 ? Fmt.Span(TimeSpan.FromMinutes(mins)).Replace(" hr", "h").Replace(" min", "m") : mins.ToString(CultureInfo.CurrentCulture);
                unitText = mins >= 100 ? (live ? "left" : "to go") : (live ? "min left" : "min to go");
                whatText = (live ? "" : "until ") + focus.Title;
                tint = ThemeKit.Calendar(focus.CalendarIndex);
            }
            else
            {
                bigText = Fmt.Time(plan.Now).Replace(" AM", "").Replace(" PM", "");
                unitText = "day is clear";
            }
            TextBlock big = Ui.T(bigText, Math.Round(size * 0.11), "Text", FontWeight.Medium);
            if (tint != null) big.Foreground = tint;
            big.HorizontalAlignment = HorizontalAlignment.Center;
            big.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            Typography.SetNumeralAlignment(big, FontNumeralAlignment.Tabular);
            mid.Children.Add(big);
            TextBlock unit = Ui.T(unitText, 11, "Text2");
            unit.HorizontalAlignment = HorizontalAlignment.Center;
            mid.Children.Add(unit);
            if (whatText.Length > 0 && size >= 160)
            {
                TextBlock what = Ui.T(whatText, 11.5, "Text", FontWeight.Medium);
                what.HorizontalAlignment = HorizontalAlignment.Center;
                what.TextAlignment = TextAlignment.Center;
                what.TextTrimming = TextTrimming.CharacterEllipsis;
                what.MaxWidth = size * 0.5;
                what.Margin = new Thickness(0, 2, 0, 0);
                mid.Children.Add(what);
            }
            mid.Measure(new Size(size, size));
            Canvas.SetLeft(mid, c - mid.Width / 2);
            Canvas.SetTop(mid, c - mid.DesiredSize.Height / 2);
            canvas.Children.Add(mid);
            AutomationProperties.SetName(canvas, "Day dial: " + unitText + (whatText.Length > 0 ? ", " + whatText : ""));
            return canvas;
        }

        static double Frac(DateTime t, DateTime a, DateTime b)
        {
            return Math.Max(0, Math.Min(1, (t - a).TotalMinutes / (b - a).TotalMinutes));
        }

        static Avalonia.Controls.Shapes.Path Arc(double c, double r, double from, double to)
        {
            double a0 = from * 2 * Math.PI, a1 = Math.Max(to, from + 0.004) * 2 * Math.PI;
            // An open, unfilled figure: closed, Avalonia would draw the chord too.
            var fig = new PathFigure { StartPoint = new Point(c + r * Math.Sin(a0), c - r * Math.Cos(a0)), IsClosed = false, IsFilled = false };
            fig.Segments.Add(new ArcSegment { Point = new Point(c + r * Math.Sin(a1), c - r * Math.Cos(a1)), Size = new Size(r, r), IsLargeArc = a1 - a0 > Math.PI, SweepDirection = SweepDirection.Clockwise });
            return new Avalonia.Controls.Shapes.Path { Data = new PathGeometry { Figures = new PathFigures { fig } } };
        }

        // "NOW ... 25 min left" or "NEXT ... in 40 min"
        static Control Countdown(CalEvent e, DateTime now)
        {
            bool live = e.Start <= now;
            bool soon = !live && (e.Start - now).TotalMinutes <= 10;
            var top = new Grid();
            bool classic = Look == SkinId.Classic, board = Look == SkinId.Departures && live;
            TextBlock label = Ui.T(classic ? (live ? "NOW" : "NEXT") : (live ? "Now" : "Next"), classic ? 11 : 12.5, null, FontWeight.Medium);
            if (board) label.SetResourceReference(TextBlock.ForegroundProperty, "OnAccent");
            else if (Look == SkinId.Notebook) { label.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); label.SetResourceReference(TextBlock.FontFamilyProperty, "HandFont"); label.FontSize = 15; label.FontWeight = FontWeight.Normal; }
            else label.Foreground = ThemeKit.Calendar(e.CalendarIndex);
            top.Children.Add(label);
            TextBlock when = Ui.T(live ? Fmt.Span(e.End - now) + " left" : "in " + Fmt.Span(e.Start - now), 12, board ? "OnAccent" : soon ? "Warn" : "Text2", soon || board ? FontWeight.Medium : FontWeight.Normal);
            if (Look == SkinId.Notebook) { when.SetResourceReference(TextBlock.FontFamilyProperty, "HandFont"); when.FontSize = 15; when.SetResourceReference(TextBlock.ForegroundProperty, "Text"); }
            when.HorizontalAlignment = HorizontalAlignment.Right;
            top.Children.Add(when);
            return top;
        }

        Button JoinButton(CalEvent e, string style, double top)
        {
            Button join = Ui.Btn("Join meeting", style, () => { if (JoinClicked != null) JoinClicked(e.MeetUrl); });
            join.HorizontalAlignment = HorizontalAlignment.Left;
            join.Margin = new Thickness(0, top, 0, 0);
            return join;
        }

        static string TimeAndPlace(CalEvent e)
        {
            string place = PlaceOf(e);
            if (e.AllDay) return place;
            return Fmt.Range(e.Start, e.End) + (place.Length > 0 ? " · " + place : "");
        }

        static string ConflictOf(DayPlan plan, CalEvent e)
        {
            string other;
            return plan.Conflicts.TryGetValue(e.Key, out other) ? "Overlaps " + other : null;
        }

        void AddHeadlineNotes(StackPanel panel, CalEvent e)
        {
            bool open = expanded.Contains(e.Key);
            bool longNotes = e.Notes.Length > 120 || e.Notes.Count(c => c == '\n') > 2;
            TextBlock notes = Ui.T(e.Notes, 12.5, "Text");
            if (open || !longNotes) Ui.Wrapped(notes);
            else Ui.Wrapped(notes, 3, 17);
            notes.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(notes);
            if (!longNotes) return;
            TextBlock more = Ui.T(open ? "Show less" : "Show more", 12, "Text3");
            var link = new Button { Content = more, Classes = { "RowButton" }, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-10, 0, 0, -4) };
            link.Click += (s, a) => Toggle(e.Key);
            panel.Children.Add(link);
        }

        static Control Progress(CalEvent e, DateTime now)
        {
            double done = (now - e.Start).TotalSeconds / (e.End - e.Start).TotalSeconds;
            done = Math.Max(0.01, Math.Min(1, done));
            var bar = new Grid { Height = 3, Margin = new Thickness(0, 9, 0, 0) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(done, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - done, GridUnitType.Star) });
            var track = new Border { CornerRadius = new CornerRadius(1.5) };
            track.SetResourceReference(Border.BackgroundProperty, "Hover");
            SetColumnSpan(track, 2);
            bar.Children.Add(track);
            var fill = new Border { CornerRadius = new CornerRadius(1.5) };
            if (Look == SkinId.Departures) { fill.SetResourceReference(Border.BackgroundProperty, "OnAccent"); track.Opacity = 0.0; bar.Children.Insert(0, new Border { Background = new SolidColorBrush(Color.FromArgb(64, 19, 41, 75)) { }, CornerRadius = new CornerRadius(1.5) }); SetColumnSpan((Control)bar.Children[0], 2); }
            else if (Look == SkinId.Lyceum || Look == SkinId.Notebook) fill.SetResourceReference(Border.BackgroundProperty, "Accent");
            else fill.Background = ThemeKit.Calendar(e.CalendarIndex);
            bar.Children.Add(fill);
            return bar;
        }

        void AddNeeds(List<NeedItem> needs)
        {
            bool adding = addOpen && !addingTask;
            if (needs.Count == 0 && !adding) return;
            var box = new StackPanel { Margin = new Thickness(10, 4, 10, 6) };

            var heading = new Grid { Margin = new Thickness(0, 0, 0, 3) };
            heading.Children.Add(Ui.T("What you need", 12, "Text3", FontWeight.Medium));
            if (needs.Count > 0)
            {
                TextBlock count = Ui.T(needs.Count(n => n.Done) + " of " + needs.Count, 12, "Text3");
                count.HorizontalAlignment = HorizontalAlignment.Right;
                heading.Children.Add(count);
            }
            box.Children.Add(heading);

            foreach (NeedItem item in needs) box.Children.Add(NeedRow(item));
            if (adding) box.Children.Add(AddFieldRow());
            body.Children.Add(box);
        }

        Control NeedRow(NeedItem item)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel();
            TextBlock label = Ui.Wrapped(Ui.T(item.Text, 13, item.Done ? "Text3" : "Text"));
            if (item.Done) label.TextDecorations = TextDecorations.Strikethrough;
            text.Children.Add(label);
            // Which class it's for goes in the tooltip: one line per thing keeps the list short.
            if (!string.IsNullOrEmpty(item.Source)) ToolTip.SetTip(text, "For " + item.Source);

            var check = new CheckBox { Content = text, IsChecked = item.Done };
            AutomationProperties.SetName(check, item.Text);
            // Checked and Unchecked, not Click, so assistive tools count too. Deferred because the handler
            // rebuilds this row, and the checkbox is still in the middle of toggling.
            EventHandler<RoutedEventArgs> changed = (s, a) => Dispatcher.UIThread.Post((() =>
            {
                if (NeedToggled != null) NeedToggled(item, check.IsChecked == true);
            }));
            check.Checked += changed;
            check.Unchecked += changed;
            row.Children.Add(check);

            if (item.Manual)
            {
                Button remove = IconButton("", "Remove " + item.Text, () => { if (NeedRemoved != null) NeedRemoved(item); });
                remove.Width = remove.Height = 20;
                remove.FontSize = 9;
                remove.VerticalAlignment = VerticalAlignment.Top;
                remove.Margin = new Thickness(4, 0, -4, 0);
                SetColumn(remove, 1);
                row.Children.Add(remove);
            }
            return row;
        }

        void OpenAddField()
        {
            addingTask = false;
            addOpen = true;
            focusAdd = true;
            Fire(rerender);
        }

        Control AddFieldRow()
        {
            var host = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            var field = new TextBox { Classes = { "Field" }, FontFamily = new FontFamily("Segoe UI"), FontSize = 12.5, Text = addDraft };
            AutomationProperties.SetName(field, addingTask ? "New task" : "New item");
            host.Children.Add(field);
            TextBlock hint = Ui.T(addingTask ? "HW 3 due Fri 11:59, then Enter" : "Add an item, then press Enter", 12.5, "Text3");
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(9, 6, 0, 0);
            hint.IsVisible = addDraft.Length == 0;
            host.Children.Add(hint);

            field.TextChanged += (s, a) =>
            {
                addDraft = field.Text;
                hint.IsVisible = addDraft.Length == 0;
            };
            field.KeyDown += (s, a) =>
            {
                if (a.Key == Key.Enter)
                {
                    a.Handled = true;
                    string text = addDraft.Trim();
                    if (text.Length == 0) return;
                    addDraft = "";
                    focusAdd = true;    // stays open for the next item
                    if (addingTask) { if (TaskAdded != null) TaskAdded(text); }
                    else if (NeedAdded != null) NeedAdded(text);
                }
                else if (a.Key == Key.Escape)
                {
                    a.Handled = true;
                    addDraft = "";
                    CloseAddField();
                }
            };
            field.LostFocus += (s, a) =>
            {
                if (addDraft.Trim().Length == 0 && addField == field)
                    Dispatcher.UIThread.Post((() => { if (addField == field && !field.IsKeyboardFocusWithin) CloseAddField(); }), DispatcherPriority.Background);
            };
            if (focusAdd)
            {
                focusAdd = false;
                field.Loaded += (s, a) =>
                {
                    field.Focus();
                    field.CaretIndex = field.Text.Length;
                };
            }
            addField = field;
            return host;
        }

        void OpenTaskField()
        {
            if (!showingToday) Step(0);
            addingTask = true;
            addOpen = true;
            dueOpen = true;
            focusAdd = true;
            Fire(rerender);
        }

        string LeaveBy(CalEvent e, DateTime now, string prefix)
        {
            if (extras.TravelMinutes <= 0 || PlaceOf(e).Length == 0 || e.AllDay) return "";
            DateTime leave = e.Start.AddMinutes(-extras.TravelMinutes);
            return leave > now.AddMinutes(-1) ? prefix + Fmt.Time(leave) : "";
        }

        // Free time between events, with a way to fill it.
        void AddGap(Gap g)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TimeColumn) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock time = Ui.T(Fmt.Time(g.Start), 12.5, "Free");
            Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
            grid.Children.Add(time);
            var mark = new Border { BorderThickness = new Thickness(1.5, 0, 0, 0), Margin = new Thickness(0, 2, 0, 2) };
            mark.SetResourceReference(Border.BorderBrushProperty, "Free");
            SetColumn(mark, 1);
            grid.Children.Add(mark);
            TextBlock text = Ui.T("Free for " + Fmt.Span(g.Length), 12.5, "Free");
            text.Margin = new Thickness(10, 0, 0, 0);
            SetColumn(text, 2);
            grid.Children.Add(text);
            Button add = IconButton("\ue710", "Plan this free time: study, to-dos, a break", null);
            add.Click += (s, e) => FreeTimeMenu.Open(add, g, extras.Due, planNow, idea => { if (GapFilled != null) GapFilled(g, idea); }, OpenTaskField);
            add.Width = add.Height = 22;
            add.FontSize = 10;
            add.Margin = new Thickness(0, -3, -4, -3);
            SetColumn(add, 3);
            grid.Children.Add(add);
            if (Look == SkinId.Lyceum)
            {
                var dash = new Avalonia.Controls.Shapes.Rectangle { StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 4, 3 }, StrokeThickness = 1, RadiusX = 6, RadiusY = 6 };
                dash.SetResourceReference(Avalonia.Controls.Shapes.Shape.StrokeProperty, "Free");
                var host = new Grid { Margin = new Thickness(0, 2, 0, 2), MinHeight = Math.Max(34, Math.Min(110, g.Length.TotalMinutes * 0.75)) };
                host.Children.Add(dash);
                mark.Opacity = 0;
                grid.Margin = new Thickness(10, 6, 10, 6);
                host.Children.Add(grid);
                body.Children.Add(host);
                return;
            }
            if (Look == SkinId.Notebook) mark.Opacity = 0;
            body.Children.Add(new Border { Padding = new Thickness(10, 4, 10, 4), Child = grid });
            if (Look == SkinId.Departures) AddRule();
        }

        // Deadlines from Canvas, Lyceum and tasks typed here.
        void AddDue(DateTime now)
        {
            bool adding = addOpen && addingTask;
            if (extras.Due.Count == 0 && !adding && extras.Problem == null && extras.Filter == "all") return;
            var box = new StackPanel { Margin = new Thickness(10, 8, 10, 6) };
            var heading = new Grid { Margin = new Thickness(0, 0, 0, 3) };
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            label.Children.Add(Ui.T("Due soon", 12, "Text3", FontWeight.Medium));
            Control chevron = Icons.Make(dueOpen ? "" : "", 10, "Text3");
            chevron.Margin = new Thickness(6, 2, 0, 0);
            label.Children.Add(chevron);
            var toggle = new Button { Content = label, Classes = { "RowButton" }, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-10, -4, 0, -4) };
            AutomationProperties.SetName(toggle, dueOpen ? "Hide due soon" : "Show due soon");
            toggle.Click += (s, a) => { dueOpen = !dueOpen; Fire(rerender); };
            heading.Children.Add(toggle);
            {
                // School, life or both: click to switch.
                string f = extras.Filter;
                string word = f == "school" ? "School" : f == "life" ? "Life" : "All";
                Button filter = Ui.Btn(word + "  " + extras.Due.Count.ToString(CultureInfo.CurrentCulture), "RowButton", () => { if (DueFilterChanged != null) DueFilterChanged(DueList.NextFilter(f)); });
                filter.FontSize = 12;
                filter.SetResourceReference(TemplatedControl.ForegroundProperty, f == "all" ? "Text3" : "Accent");
                filter.HorizontalAlignment = HorizontalAlignment.Right;
                filter.Margin = new Thickness(0, -4, -10, -4);
                ToolTip.SetTip(filter, "Showing " + (f == "school" ? "school work only" : f == "life" ? "your own to-dos only" : "school and life") + ". Click to switch.");
                AutomationProperties.SetName(filter, (ToolTip.GetTip(filter) ?? "").ToString());
                heading.Children.Add(filter);
            }
            box.Children.Add(heading);
            if (extras.FitNote != null)
            {
                TextBlock fit = Ui.Wrapped(Ui.T(extras.FitNote, 11.5, extras.FitOver ? "Warn" : "Text3"));
                fit.Margin = new Thickness(0, 0, 0, 4);
                box.Children.Add(fit);
            }
            if (dueOpen)
            {
                foreach (DueItem f in extras.Feedback.Take(3))
                {
                    DueItem it = f;
                    Button link = Ui.Btn("Feedback on " + f.Title, "RowButton", () => { if (FeedbackOpened != null) FeedbackOpened(it); });
                    link.FontSize = 12.5;
                    link.HorizontalAlignment = HorizontalAlignment.Left;
                    link.Margin = new Thickness(-10, 0, 0, 2);
                    ToolTip.SetTip(link, "Open the feedback in Canvas");
                    AutomationProperties.SetName(link, "Feedback on " + f.Title + ", open in Canvas");
                    box.Children.Add(link);
                }
                foreach (DueItem item in extras.Due.Take(8)) box.Children.Add(DueRow(item, now));
                if (extras.Due.Count > 8)
                {
                    TextBlock more = Ui.T("+" + (extras.Due.Count - 8) + " more this week", 12, "Text3");
                    more.Margin = new Thickness(0, 2, 0, 0);
                    box.Children.Add(more);
                }
                if (extras.Due.Count == 0) box.Children.Add(Ui.T(extras.Filter == "school" ? "No school work due this week." : "No to-dos due this week.", 12, "Text3"));
                if (adding) box.Children.Add(AddFieldRow());
                if (extras.Problem != null)
                {
                    TextBlock p = Ui.Wrapped(Ui.T(extras.Problem, 12, "Warn"));
                    p.Margin = new Thickness(0, 4, 0, 0);
                    box.Children.Add(p);
                }
            }
            body.Children.Add(box);
        }

        // The last thing for today was ticked: a short, theme-matched moment over the card.
        public void Celebrate()
        {
            string text;
            switch (Look)
            {
                case SkinId.Departures: text = "ALL DEPARTED"; break;
                case SkinId.Dial: text = "Circle complete"; break;
                case SkinId.Notebook: text = "Page done"; break;
                case SkinId.Lyceum: text = "Day complete"; break;
                case SkinId.Chalk: text = "Class dismissed"; break;
                case SkinId.Route: text = "You've arrived"; break;
                case SkinId.Cards: text = "All cards cleared"; break;
                case SkinId.Strip: text = "Strip clear"; break;
                default: text = "All done for today"; break;
            }
            var label = Ui.T(text, 26, Look == SkinId.Departures ? "OnAccent" : "Text", FontWeight.Medium);
            label.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            var sub = Ui.T("Everything for today is done.", 13, Look == SkinId.Departures ? "OnAccent" : "Text2");
            sub.HorizontalAlignment = HorizontalAlignment.Center;
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(label);
            stack.Children.Add(sub);
            var overlay = new Border { Child = stack, Margin = new Thickness(ShadowPad), CornerRadius = card.CornerRadius, IsHitTestVisible = false, Opacity = 0 };
            overlay.SetResourceReference(Border.BackgroundProperty, Look == SkinId.Departures ? "Accent" : "MenuBg");
            AutomationProperties.SetName(overlay, text);
            Children.Add(overlay);
            Program.Trace("celebrate: " + text);
            // Fade in, hold, fade out.
            overlay.Transitions = new Avalonia.Animation.Transitions { new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(0.35) } };
            Dispatcher.UIThread.Post(() => overlay.Opacity = 0.96, DispatcherPriority.Background);
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                overlay.Opacity = 0;
                var gone = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.4) };
                gone.Tick += (s2, e2) => { gone.Stop(); Children.Remove(overlay); };
                gone.Start();
            };
            t.Start();
        }

        // Habits for this part of the day that aren't done yet, each with one tap to log it.
        void AddHabits(DateTime now)
        {
            var box = new StackPanel { Margin = new Thickness(10, 4, 10, 6) };
            Button head = Ui.Btn("Habits", "RowButton", () => { if (HabitsOpened != null) HabitsOpened(); });
            head.FontSize = 12;
            head.SetResourceReference(TemplatedControl.ForegroundProperty, "Text3");
            head.HorizontalAlignment = HorizontalAlignment.Left;
            head.Margin = new Thickness(-10, -4, 0, -2);
            ToolTip.SetTip(head, "Open habits");
            box.Children.Add(head);
            foreach (Habit h in extras.Habits.Take(5))
            {
                Habit it = h;
                var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var text = new StackPanel();
                text.Children.Add(Ui.T(h.Name, 13, "Text"));
                string streak = h.StreakText(now);
                text.Children.Add(Ui.T(h.Progress(now) + (streak.Length > 0 ? " · " + streak : ""), 11.5, "Text3"));
                row.Children.Add(text);
                int amount = h.Kind == "count" ? 1 : h.Kind == "timer" ? Math.Min(h.Target - h.On(now), 10) : h.Target;
                string label = h.Kind == "count" ? "+1" : h.Kind == "timer" ? "+" + amount + " min" : "Done";
                Button log = Ui.Btn(label, "RowButton", () => { if (HabitLogged != null) HabitLogged(it, amount); });
                log.FontSize = 12;
                log.VerticalAlignment = VerticalAlignment.Center;
                log.Margin = new Thickness(4, 0, -8, 0);
                AutomationProperties.SetName(log, label + " for " + h.Name);
                SetColumn(log, 1);
                row.Children.Add(log);
                box.Children.Add(row);
            }
            body.Children.Add(box);
        }

        // The red strip at the top in the evening: what still has to be turned in tonight.
        Control HeadsUpStrip()
        {
            TextBlock t = Ui.Wrapped(Ui.T(extras.HeadsUp, 13.5, "Text", FontWeight.Medium));
            var b = new Border { BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10, 5, 8, 5), Margin = new Thickness(10, 4, 10, 6), Child = t };
            b.SetResourceReference(Border.BorderBrushProperty, "Accent");
            b.SetResourceReference(Border.BackgroundProperty, "Hover");
            AutomationProperties.SetName(b, extras.HeadsUp);
            return b;
        }

        Control TonightBanner(DateTime now)
        {
            var panel = new StackPanel();
            TextBlock head = Ui.T("Due tonight", 12, "Text", FontWeight.Medium);
            head.Foreground = Brushes.White;
            panel.Children.Add(head);
            foreach (DueItem d in extras.Tonight.Take(4))
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var check = new CheckBox { IsChecked = false, Foreground = Brushes.White };
                TextBlock t = Ui.T(d.Title + (d.DateOnly ? "" : ", " + Fmt.Time(d.Due.Value)), 13, "Text");
                t.Foreground = Brushes.White;
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                check.Content = t;
                DueItem it = d;
                AutomationProperties.SetName(check, it.Title + ", due tonight");
                check.Checked += (s, a) => Dispatcher.UIThread.Post((() => { if (DueToggled != null) DueToggled(it, true); }));
                row.Children.Add(check);
                if (d.Url != null)
                {
                    Button open = Ui.Btn("Open", "RowButton", () => { if (LinkOpened != null) LinkOpened(it.Url); });
                    open.Foreground = Brushes.White;
                    open.FontSize = 12;
                    open.Margin = new Thickness(4, -4, -8, -4);
                    AutomationProperties.SetName(open, "Open " + it.Title);
                    SetColumn(open, 1);
                    row.Children.Add(open);
                }
                panel.Children.Add(row);
            }
            var b = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(10, 4, 10, 6), Child = panel };
            b.SetResourceReference(Border.BackgroundProperty, "Warn");
            return b;
        }

        Control DueRow(DueItem item, DateTime now)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel();
            text.Children.Add(Ui.Wrapped(Ui.T(item.Title, 13, "Text"), 2, 17));
            string when = DueList.When(item, now);
            var parts = new List<string>();
            if (item.Course.Length > 0) parts.Add(item.Course);
            if (when.Length > 0) parts.Add(when);
            if (item.Source != "Dayline") parts.Add(item.Source);
            string badges = item.Badges();
            if (badges.Length > 0) parts.Insert(0, badges);
            string more = DueList.Extras(item, now);
            if (more.Length > 0) parts.Add(more.Replace(", ", " · "));
            bool hot = item.IsOverdue(now) || item.Has("missing") || (item.Due.HasValue && item.Due.Value.Date == now.Date && item.Kind != "review");
            TextBlock sub = Ui.T(string.Join(" · ", parts), 11.5, hot ? "Warn" : "Text3");
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(sub);

            var check = new CheckBox { Content = text, IsChecked = item.Done };
            AutomationProperties.SetName(check, item.Title + (when.Length > 0 ? ", due " + when : ""));
            EventHandler<RoutedEventArgs> changed = (s, a) => Dispatcher.UIThread.Post((() =>
            {
                if (DueToggled != null) DueToggled(item, check.IsChecked == true);
            }));
            check.Checked += changed;
            check.Unchecked += changed;
            row.Children.Add(check);

            Button action = null;
            if (item.Url != null) action = IconButton("", "Open " + item.Title + " in " + item.Source, () => { if (LinkOpened != null) LinkOpened(item.Url); });
            else if (item.Source == "Lyceum" && LyceumOpened != null) action = IconButton("", "Open " + item.Title + " in Lyceum", () => LyceumOpened(item.Key));
            else if (item.Source == "Dayline") action = IconButton("", "Remove " + item.Title, () => { if (TaskRemoved != null) TaskRemoved(item); });
            if (action != null)
            {
                action.Width = action.Height = 20;
                action.FontSize = 9;
                action.VerticalAlignment = VerticalAlignment.Top;
                action.Margin = new Thickness(4, 0, -4, 0);
                SetColumn(action, 1);
                row.Children.Add(action);
            }
            return row;
        }

        void CloseAddField()
        {
            addOpen = false;
            addField = null;
            Fire(rerender);
        }

        void AddRow(DayPlan plan, CalEvent e, string timeLabel, bool dim)
        {
            // Every calendar event opens to its details and a way into Google Calendar; planned blocks have their own buttons.
            bool hasDetail = e.BlockKey == null;
            bool open = hasDetail && expanded.Contains(e.Key);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TimeColumn) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock time = Ui.T(timeLabel, 12.5, "Text2");
            time.Margin = new Thickness(0, 1, 0, 0);
            Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
            grid.Children.Add(time);

            var mark = new Border { CornerRadius = new CornerRadius(1.5), Background = ThemeKit.Calendar(e.CalendarIndex), Margin = new Thickness(0, 2, 0, 2) };
            if (e.BlockKey != null) mark.SetResourceReference(Border.BackgroundProperty, "Free");
            if (Look == SkinId.Notebook || Look == SkinId.Lyceum || Look == SkinId.Cards) mark.Opacity = 0;
            SetColumn(mark, 1);
            grid.Children.Add(mark);

            var text = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
            TextBlock name = Ui.Wrapped(Ui.T(e.Title, Look == SkinId.Notebook ? 15 : 14, "Text", FontWeight.Medium), 2, 19);
            name.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            text.Children.Add(name);
            string sub = open ? "" : e.BlockKey != null ? FreeTimeMenu.KindLabel(e.BlockKind) + ", " + Fmt.Range(e.Start, e.End) : SubLine(e, plan.Day);
            if (sub.Length > 0)
            {
                TextBlock line = Ui.T(sub, 12, "Text3");
                line.TextTrimming = TextTrimming.CharacterEllipsis;
                text.Children.Add(line);
            }
            string clash = dim ? null : ConflictOf(plan, e);
            if (clash != null)
            {
                TextBlock warning = Ui.T(clash, 12, "Warn");
                warning.TextTrimming = TextTrimming.CharacterEllipsis;
                text.Children.Add(warning);
            }
            SetColumn(text, 2);
            grid.Children.Add(text);

            if (Look == SkinId.Departures && !dim && plan.IsToday && !e.AllDay)
            {
                // The board's status column: when to leave, or that it's on time.
                string leave = LeaveBy(e, plan.Now, "Leave ");
                bool soonLeave = leave.Length > 0 && (e.Start - plan.Now).TotalMinutes < 120;
                if (soonLeave)
                {
                    // The board only speaks up when it's time to go; "On time" on every row was noise.
                    TextBlock status = Ui.T(leave.Replace(" AM", "").Replace(" PM", ""), 12.5, ThemeKit.IsDark ? "Accent" : "Warn", FontWeight.Medium);
                    status.Margin = new Thickness(8, 1, 0, 0);
                    SetColumn(status, 3);
                    grid.Children.Add(status);
                }
            }

            if (e.BlockKey != null)
            {
                // A block you planned yourself can be taken back out.
                string key = e.BlockKey;
                Button remove = IconButton("\ue711", "Remove this planned block", () => { if (BlockRemoved != null) BlockRemoved(key); });
                remove.Width = remove.Height = 22;
                remove.FontSize = 9;
                remove.Margin = new Thickness(4, -2, -4, 0);
                remove.VerticalAlignment = VerticalAlignment.Top;
                SetColumn(remove, 3);
                grid.Children.Add(remove);

            }

            if (dim) grid.Opacity = 0.6;

            Thickness pad = new Thickness(10, 7, 10, 7);
            if (Look == SkinId.Lyceum && !e.AllDay)
            {
                // Blocks sized by how long they last, so a three-hour lab looks long.
                double minutes = (e.End - e.Start).TotalMinutes;
                var block = new Border
                {
                    CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 2, 0, 2),
                    MinHeight = Math.Max(34, Math.Min(150, minutes * 0.75)), Child = grid
                };
                block.Background = new SolidColorBrush(((SolidColorBrush)ThemeKit.Calendar(e.CalendarIndex)).Color) { Opacity = ThemeKit.IsDark ? 0.16 : 0.12 };
                grid.Margin = new Thickness(0);
                body.Children.Add(hasDetail ? (Control)RowButtonFor(block, e, timeLabel, open) : block);
                if (open) body.Children.Add(Details(e, dim));
                return;
            }

            if (!hasDetail)
            {
                // Not interactive, so a press here still drags the widget.
                body.Children.Add(new Border { Padding = pad, Child = grid });
                if (Look == SkinId.Departures) AddRule();
                return;
            }

            Control chevron = Icons.Make(open ? "" : "", 10, "Text3");
            chevron.Margin = new Thickness(8, 4, 0, 0);
            SetColumn(chevron, 3);
            grid.Children.Add(chevron);

            body.Children.Add(RowButtonFor(grid, e, timeLabel, open));
            if (Look == SkinId.Departures) AddRule();
            if (open) body.Children.Add(Details(e, dim));
        }

        Button RowButtonFor(Control content, CalEvent e, string timeLabel, bool open)
        {
            var row = new Button { Content = content, Classes = { "RowButton" } };
            AutomationProperties.SetName(row, timeLabel + ", " + e.Title + (open ? ", hide details" : ", show details"));
            row.Click += (s, a) => Toggle(e.Key);
            return row;
        }

        void AddRule()
        {
            var rule = new Border { Height = 1, Margin = new Thickness(10, 0, 10, 0) };
            rule.SetResourceReference(Border.BackgroundProperty, "Line");
            body.Children.Add(rule);
        }

        Control Details(CalEvent e, bool dim)
        {
            var panel = new StackPanel { Margin = new Thickness(10 + TimeColumn + 3 + 10, 0, 10, 8) };
            if (dim) panel.Opacity = 0.75;
            string meta = TimeAndPlace(e);
            if (meta.Length > 0) panel.Children.Add(Ui.Wrapped(Ui.T(meta, 12, "Text2")));
            if (e.Notes.Length > 0)
            {
                TextBlock notes = Ui.Wrapped(Ui.T(e.Notes, 12.5, "Text"));
                notes.Margin = new Thickness(0, 4, 0, 0);
                panel.Children.Add(notes);
            }
            var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            if (e.MeetUrl != null) { Button join = JoinButton(e, "SecondaryButton", 0); join.Margin = new Thickness(0, 0, 6, 0); buttons.Children.Add(join); }
            string url = EventUrl != null ? EventUrl(e) : null;
            if (url != null)
            {
                Button open = Ui.Btn("Open in Google Calendar", "SecondaryButton", () => { if (JoinClicked != null) JoinClicked(url); });
                ToolTip.SetTip(open, "Opens this event in Google Calendar, where you can change it.");
                buttons.Children.Add(open);
            }
            if (buttons.Children.Count > 0) panel.Children.Add(buttons);
            return panel;
        }

        void AddEarlier(DayPlan plan)
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            label.Children.Add(Ui.T("Earlier today (" + plan.Earlier.Count + ")", 12, "Text3"));
            Control chevron = Icons.Make(earlierOpen ? "" : "", 10, "Text3");
            chevron.Margin = new Thickness(6, 3, 0, 0);
            label.Children.Add(chevron);

            var toggle = new Button { Content = label, Classes = { "RowButton" }, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 0) };
            AutomationProperties.SetName(toggle, "Earlier today, " + plan.Earlier.Count + " events");
            toggle.Click += (s, a) => { earlierOpen = !earlierOpen; Fire(rerender); };
            body.Children.Add(toggle);
            if (earlierOpen)
                foreach (CalEvent e in plan.Earlier) AddRow(plan, e, Fmt.Time(e.Start), true);
        }

        // The footer line: a peek at tomorrow that opens it, or the way back from another day.
        void FillAhead(DayPlan plan)
        {
            tomorrow.Inlines.Clear();
            tomorrowMore.Text = "";
            if (!plan.IsToday)
            {
                var back = new Run("Back to today") { FontWeight = FontWeight.Medium };
                back.SetResourceReference(TextElement.ForegroundProperty, "Text");
                tomorrow.Inlines.Add(back);
                AutomationProperties.SetName(aheadButton, "Back to today");
                return;
            }
            AutomationProperties.SetName(aheadButton, "See tomorrow");
            var heading = new Run("Tomorrow  ") { FontWeight = FontWeight.Medium };
            heading.SetResourceReference(TextElement.ForegroundProperty, "Text3");
            tomorrow.Inlines.Add(heading);
            if (plan.Tomorrow.Count == 0)
            {
                tomorrow.Inlines.Add(new Run("Nothing scheduled"));
                return;
            }
            tomorrow.Inlines.Add(new Run(FirstTomorrow(plan)));
            if (plan.Tomorrow.Count > 1) tomorrowMore.Text = "+" + (plan.Tomorrow.Count - 1);
        }

        static string FirstTomorrow(DayPlan plan)
        {
            CalEvent first = plan.Tomorrow.FirstOrDefault(e => !e.AllDay) ?? plan.Tomorrow[0];
            return first.AllDay ? first.Title : Fmt.Time(first.Start) + "  " + first.Title;
        }

        // A link in the location field already becomes the Join button.
        static string PlaceOf(CalEvent e)
        {
            return e.Location.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "" : e.Location;
        }

        static string SubLine(CalEvent e, DateTime day)
        {
            if (e.AllDay)
            {
                DateTime last = e.End.AddDays(-1);
                if (last.Date > day.Date) return "through " + last.ToString("ddd, MMM d", CultureInfo.CurrentCulture);
            }
            else if (e.End.Date > day.Date && e.Start.Date < day.Date)
            {
                return "until " + e.End.ToString("ddd", CultureInfo.CurrentCulture) + " " + Fmt.Time(e.End);
            }
            string place = PlaceOf(e);
            if (place.Length > 0) return place;
            int newline = e.Notes.IndexOf('\n');
            return newline < 0 ? e.Notes : e.Notes.Substring(0, newline);
        }
    }
}
