using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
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
    // Everything the app window shows, gathered by the controller.
    sealed class AppState
    {
        public DayPlan Today;
        public List<CalEvent> TodayEvents = new List<CalEvent>();
        public DayExtras Extras = new DayExtras();
        public List<DueItem> Month = new List<DueItem>();          // everything open in the next 30 days
        public List<DueItem> Tasks = new List<DueItem>();          // every task typed into Dayline, school or not
        public List<string> Lists = new List<string>(TaskList.Starter);
        public List<CanvasCourse> Courses = new List<CanvasCourse>();
        public List<DueItem> Canvas = new List<DueItem>();
        public List<DueItem> Lyceum = new List<DueItem>();
        public bool CanvasConnected;
        public string CanvasError;
        public bool GoogleConnected;
        public string GoogleStatus;
        public string LyceumFolder;
        public string SyncText = "";
        public bool SyncWarn;
        public bool BibleOn = true;
        public string BibleFolder, BibleError, BibleToday;
        public int BibleCount;                  // something didn't sync: show a button to the settings that fix it
        public bool Loaded;
        public HashSet<string> OpenWidgets = new HashSet<string>();
        public string Skin = "Lyceum", Mode = "system";
        public DateTime Now = DateTime.Now;
        public Func<DateTime, DateTime, List<CalEvent>> Events;      // calendar events plus planned blocks, for any range
        public List<LyceumDeck> Decks = new List<LyceumDeck>();
        public List<TestPrep> Prep = new List<TestPrep>();         // Lyceum's upcoming tests, with what to study
        public List<DueItem> Shared = new List<DueItem>();         // others' items on lists you share
        public List<SharePeer> Peers = new List<SharePeer>();      // everyone else in the shared folder
        public Dictionary<string, string> Notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public int TravelMinutes = 8;
        public int CalendarCount;
        public string LyceumFound;          // the sync folder on this PC, even if Lyceum is turned off
        public bool LyceumOff;
        public string Layout = "sidebar";
        public bool Welcomed = true;
        public Dictionary<string, string> Options = new Dictionary<string, string>();    // the saved "opt." settings
        public List<Habit> Habits = new List<Habit>();
        public TaskList Book = new TaskList();       // the whole task file, for the Review page's stats
    }

    // The main window: a sidebar of pages, each built from the current AppState.
    sealed partial class AppWindow : Window
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public enum Page { Today, Week, Todo, Due, Courses, Study, Habits, Review, Widgets, Settings, Welcome }

        public Action<string> TaskAdded, LinkOpened;
        public Action<DueItem, bool> DueToggled;
        public Action<DueItem> TaskRemoved;
        public Action<string, bool> WidgetToggled;
        public Action<string> SkinPicked, ModePicked;
        public Action<Gap, GapIdea> GapFilled;
        public Action<string> BlockRemoved;
        public Action<string> LyceumOpened;                                // opens Lyceum at an item (its Dayline key), when it's installed
        public Action<string, string, DateTime, DateTime> BlockChanged;    // key, title, start, end
        public Func<CalEvent, string> EventUrl;                            // the event's page in Google Calendar, or null
        public Action SyncClicked;
        public Func<Control> MakeConnections;      // the connection settings panel, built by the controller
        public Action<string> LayoutPicked;
        public Action<string, string> NoteSaved;
        public Func<string, System.Threading.Tasks.Task<string>> CalendarLinkAdded;
        public Func<string, System.Threading.Tasks.Task<string>> WeatherTownSet;     // returns an error, or null
        public Func<Weather.Place, System.Threading.Tasks.Task<string>> WeatherPlaceSet;
        public Func<string, System.Threading.Tasks.Task<List<Weather.Place>>> WeatherSearch;
        public Func<string, string, System.Threading.Tasks.Task<string>> GoogleConnect;    // client id, secret → error or null
        public Action GoogleDisconnect, GoogleSyncNow;
        public Action<bool> BibleChosen;
        public Func<string, string, System.Threading.Tasks.Task<string>> CanvasConnect;
        public Action<bool> LyceumChosen;
        public Action<string, string> OptionChanged;     // key, value: saved by the controller
        public Action WelcomeFinished, GoogleHelp;
        FocusClock focus;

        public FocusClock Focus
        {
            get { return focus; }
            set
            {
                focus = value;
                focus.Changed += () => { if (page == Page.Study && focusHost != null) focusHost.Child = FocusPanel(); };
            }
        }

        StackPanel nav = new StackPanel();
        ContentControl content = new ContentControl();
        TextBlock syncLine = Ui.Wrapped(Ui.T("", 11.5, "Text3"));
        Button syncFix;

        // The last-synced line, plus a button to Settings when something didn't sync.
        Control SyncStatus()
        {
            var panel = new StackPanel();
            panel.Children.Add(syncLine);
            syncFix = Ui.Btn("Fix in settings", "SecondaryButton", () => Show(Page.Settings));
            syncFix.HorizontalAlignment = HorizontalAlignment.Left;
            syncFix.Margin = new Thickness(0, 6, 0, 0);
            syncFix.FontSize = 12.5;
            AutomationProperties.SetName(syncFix, "Fix sync in settings");
            panel.Children.Add(syncFix);
            RefreshSync();
            return panel;
        }

        void RefreshSync()
        {
            syncLine.Text = state.SyncText;
            syncLine.SetResourceReference(TextBlock.ForegroundProperty, state.SyncWarn ? "Warn" : "Text3");
            if (syncFix != null) syncFix.IsVisible = state.SyncWarn && page != Page.Settings;
        }
        string layout = "sidebar";
        Border focusHost;
        readonly Dictionary<Page, Button> navButtons = new Dictionary<Page, Button>();
        Page page = Page.Today;
        readonly DispatcherTimer weekResize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        AppState state = new AppState();
        string draft = "";
        bool focusQuickAdd;

        public AppWindow()
        {
            Title = "Dayline";
            Width = 1120;
            Height = 740;
            MinWidth = 760;
            MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            this.SetResourceReference(BackgroundProperty, "AppBg");
            this.SetResourceReference(TextElement.FontFamilyProperty, "BodyFont");
            this.SetResourceReference(ForegroundProperty, "Text");

            BuildChrome();

            Opened += (s, e) => ApplyTitleBar();
            SizeChanged += (s, e) =>
            {
                ApplyZoom();
                // The week grid sizes its hours to the window; redraw it once resizing settles.
                if (page == Page.Week && !monthView) { weekResize.Stop(); weekResize.Start(); }
            };
            weekResize.Tick += (s, e) => { weekResize.Stop(); if (page == Page.Week) Rebuild(); };
            Deactivated += (s, e) => HideLauncherWhenLeft();
            KeyDown += (s, e) =>
            {
                if (e.Key == Key.N && Desktop.IsShortcut(e)) { Show(Page.Today); focusQuickAdd = true; Rebuild(); e.Handled = true; }
                if (e.Key == Key.K && Desktop.IsShortcut(e) && page != Page.Welcome) { OpenCommandBar(); e.Handled = true; }
            };
        }

        Button NavButton(Page p, string text)
        {
            var label = Ui.T(text, 14, "Text2");
            var b = new Button { Content = label, Classes = { "NavButton" }, Tag = p };
            AutomationProperties.SetName(b, text);
            b.Click += (s, e) => Show(p);
            navButtons[p] = b;
            return b;
        }

        public void ApplyTitleBar()
        {
            if (!OperatingSystem.IsWindows()) return;
            var handle = TryGetPlatformHandle();
            IntPtr h = handle != null ? handle.Handle : IntPtr.Zero;
            if (h == IntPtr.Zero) return;
            int dark = ThemeKit.IsDark ? 1 : 0;
            try { DwmSetWindowAttribute(h, 20, ref dark, 4); }
            catch (DllNotFoundException) { }
        }

        public void Show(Page p)
        {
            bool chrome = (page == Page.Welcome) != (p == Page.Welcome);
            page = p;
            if (chrome) BuildChrome();
            Rebuild();
        }

        public void Update(AppState s)
        {
            bool themeChanged = s.Skin != state.Skin || s.Mode != state.Mode;
            bool layoutChanged = s.Layout != layout;
            state = s;
            ApplyZoom();
            if (!s.Welcomed && page != Page.Welcome) { page = Page.Welcome; layoutChanged = true; }
            if (layoutChanged || (themeChanged && layout == "desk"))
            {
                layout = s.Layout;
                BuildChrome();
                Rebuild();
                return;
            }
            RefreshSync();
            // Don't yank a half-typed field or the settings form out from under you.
            if (IsKeyboardFocusWithin && (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is TextBox)) return;
            if (page == Page.Settings && content.Content != null && !themeChanged) return;
            Rebuild();
        }

        bool scrollTopNext;                    // the next redraw opens something at the top of the page, so go there

        void Rebuild()
        {
            foreach (var kv in navButtons)
            {
                bool on = kv.Key == page;
                kv.Value.Classes.Set("on", on);       // a class, not a local brush, so hover still works on the others
                var t = (TextBlock)kv.Value.Content;
                t.SetResourceReference(TextBlock.ForegroundProperty, on ? "Text" : "Text2");
                t.FontWeight = on ? FontWeight.Medium : FontWeight.Normal;
            }
            RefreshSync();
            ApplyTitleBar();
            DeskPaper();
            // A new page starts at the top; redrawing the same page (a theme or layout pick) stays where you were.
            Vector keep = scroller != null && scrolledPage == page && !scrollTopNext ? (carried ?? scroller.Offset) : new Vector(0, 0);
            carried = null;
            scrollTopNext = false;
            scrolledPage = page;
            holdScroll = true;
            switch (page)
            {
                case Page.Today: content.Content = layout == "desk" ? DeskToday() : layout == "launcher" ? LauncherToday() : TodayPage(); break;
                case Page.Week: content.Content = WeekPage(); break;
                case Page.Welcome: content.Content = WelcomePage(); break;
                case Page.Todo: content.Content = TodoPage(); break;
                case Page.Due: content.Content = DuePage(); break;
                case Page.Courses: content.Content = CoursesPage(); break;
                case Page.Study: content.Content = StudyPage(); break;
                case Page.Habits: content.Content = HabitsPage(); break;
                case Page.Review: content.Content = ReviewPage(); break;
                case Page.Widgets: content.Content = WidgetsPage(); break;
                case Page.Settings: content.Content = SettingsPage(); break;
            }
            if (scroller != null)
            {
                ScrollViewer sv = scroller;
                sv.Offset = keep;
                Dispatcher.UIThread.Post(() => { sv.Offset = keep; holdScroll = false; }, DispatcherPriority.Loaded);
            }
            else holdScroll = false;
        }

        // ---------------------------------------------------------------- shared pieces

        StackPanel PageShell(string title, string sub, out StackPanel body)
        {
            bool small = layout == "launcher";
            var outer = new StackPanel { Margin = small ? new Thickness(16, 12, 16, 16) : new Thickness(32, 26, 32, 32), MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Stretch };
            TextBlock h = Ui.T(title, small ? 20 : 27, "Text", FontWeight.Medium);
            h.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            outer.Children.Add(h);
            if (!string.IsNullOrEmpty(sub))
            {
                TextBlock s = Ui.Wrapped(Ui.T(sub, 14, "Text2"));
                s.Margin = new Thickness(0, 2, 0, 0);
                outer.Children.Add(s);
            }
            body = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };
            outer.Children.Add(body);
            return outer;
        }

        static Border Section(string title, Control child, string note = null)
        {
            var panel = new StackPanel();
            TextBlock h = Ui.T(title, 16, "Text", FontWeight.Medium);
            h.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            h.Margin = new Thickness(0, 0, 0, note == null ? 10 : 2);
            panel.Children.Add(h);
            if (note != null)
            {
                TextBlock n = Ui.Wrapped(Ui.T(note, 12.5, "Text3"));
                n.Margin = new Thickness(0, 0, 0, 10);
                panel.Children.Add(n);
            }
            panel.Children.Add(child);
            var box = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(ThemeKit.Current.Radius), Padding = new Thickness(18, 16, 18, 16), Margin = new Thickness(0, 0, 0, 20), Child = panel };
            box.SetResourceReference(Border.BackgroundProperty, "Surface");
            box.SetResourceReference(Border.BorderBrushProperty, "Line");
            return box;
        }

        Control QuickAdd(string example = "Lab report due Fri 5pm", string list = null)
        {
            var host = new StackPanel();
            host.Children.Add(Ui.T("Quick add (" + Desktop.Mod + "N)", 12, "Text2"));
            var grid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            var field = new TextBox { Classes = { "Field" }, FontSize = 14, Text = draft, Watermark = example, Padding = new Thickness(10, 7, 10, 7) };
            field.SetResourceReference(TextBox.FontFamilyProperty, "BodyFont");
            AutomationProperties.SetName(field, "Quick add a task");
            TextBlock preview = Ui.Wrapped(Ui.T("", 12, "Accent"));
            preview.Margin = new Thickness(0, 6, 0, 0);
            preview.IsVisible = false;      // no blank line under the box until there's something to say
            field.TextChanged += (s, e) =>
            {
                draft = field.Text;
                preview.IsVisible = draft != null && draft.Trim().Length > 0;
                if (!preview.IsVisible) { preview.Text = ""; return; }
                DueItem guess = Dayline.QuickAdd.Parse(WithList(draft, list), DateTime.Now);
                preview.Text = "Enter adds \u201c" + guess.Title + "\u201d to " + guess.List + (guess.Due.HasValue ? ", " + DueList.When(guess, DateTime.Now) : "") + (guess.Repeat.Length > 0 ? ", repeats " + guess.Repeat : "");
            };
            field.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                string text = draft.Trim();
                if (text.Length == 0) return;
                draft = "";
                focusQuickAdd = true;
                Keyboard.ClearFocus();
                if (TaskAdded != null) TaskAdded(WithList(text, list));
            };
            if (focusQuickAdd)
            {
                focusQuickAdd = false;
                field.Loaded += (s, e) => { field.Focus(); field.CaretIndex = field.Text.Length; };
            }
            grid.Children.Add(field);
            host.Children.Add(grid);
            host.Children.Add(preview);
            return host;
        }

        // Adds the list's #tag unless the text already names one.
        static string WithList(string text, string list)
        {
            if (string.IsNullOrEmpty(list) || list == "To-do" || text.Contains("#")) return text;
            return text + " #" + list.Replace(' ', '-');
        }

        Control DueRow(DueItem item, DateTime now, bool showCourse = true)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel();
            text.Children.Add(Ui.Wrapped(Ui.T(item.Title, 14, "Text")));
            var parts = new List<string>();
            if (showCourse && item.Course.Length > 0) parts.Add(item.Course);
            string when = DueList.When(item, now);
            if (when.Length > 0) parts.Add(when);
            if (item.Repeat.Length > 0) parts.Add(Spaced.Text(item));
            if (item.Source != "Dayline") parts.Add(item.Source);
            string badges = item.Badges();
            if (badges.Length > 0) parts.Insert(0, badges);
            string more = DueList.Extras(item, now);
            if (more.Length > 0) parts.Add(more.Replace(", ", " · "));
            bool hot = item.IsOverdue(now) || item.Has("missing") || (item.Due.HasValue && item.Due.Value.Date == now.Date && item.Kind != "review");
            if (parts.Count > 0) text.Children.Add(Ui.Wrapped(Ui.T(string.Join(" · ", parts), 12, hot ? "Warn" : "Text3")));
            var check = new CheckBox { Content = text, IsChecked = item.Done };
            AutomationProperties.SetName(check, item.Title);
            DueItem it = item;
            EventHandler<RoutedEventArgs> changed = (s, e) => Dispatcher.UIThread.Post((() => { if (DueToggled != null) DueToggled(it, check.IsChecked == true); }));
            check.Checked += changed;
            check.Unchecked += changed;
            row.Children.Add(check);
            Button action = null;
            if (item.Url != null) action = Ui.Btn("Open", "SecondaryButton", () => { if (LinkOpened != null) LinkOpened(it.Url); });
            else if (item.Source == "Lyceum" && LyceumOpened != null) action = Ui.Btn("Open", "SecondaryButton", () => LyceumOpened(item.Key));
            else if (item.Source == "Dayline") action = Ui.Btn("Remove", "SecondaryButton", () => { if (TaskRemoved != null) TaskRemoved(it); });
            if (action != null)
            {
                action.Classes.Add("Small");
                action.VerticalAlignment = VerticalAlignment.Top;
                action.Margin = new Thickness(8, 0, 0, 0);
                AutomationProperties.SetName(action, (item.Source == "Dayline" && item.Url == null ? "Remove " : "Open ") + item.Title);
                Grid.SetColumn(action, 1);
                row.Children.Add(action);
            }
            return row;
        }

        static Control Empty(string text)
        {
            return Ui.Wrapped(Ui.T(text, 13.5, "Text2"));
        }

        // ---------------------------------------------------------------- pages

        Control TodayPage()
        {
            DayPlan plan = state.Today;
            DateTime now = plan != null ? plan.Now : DateTime.Now;
            StackPanel body;
            string sub = plan == null ? "" : state.Loaded ? plan.Summary + (state.Extras.Gaps.Count > 0 ? ", " + state.Extras.Gaps.Count + (state.Extras.Gaps.Count == 1 ? " free gap" : " free gaps") : "") : "Loading your calendar…";
            StackPanel outer = PageShell(now.ToString("dddd, MMMM d", CultureInfo.CurrentCulture), sub, out body);

            var cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition());
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });

            Control day = DayTimeline(plan, now, true);
            Border todayCard = Section("Today", day);
            todayCard.VerticalAlignment = VerticalAlignment.Top;
            cols.Children.Add(todayCard);

            var right = new StackPanel();
            if (state.Extras.Highlight != null && !state.Extras.Highlight.Done)
                right.Children.Add(Section("Today's highlight", DueRow(state.Extras.Highlight, now), "The one thing that makes today a win."));
            var add = new StackPanel();
            add.Children.Add(QuickAdd());
            if (state.Extras.FitNote != null)
            {
                TextBlock fit = Ui.Wrapped(Ui.T(state.Extras.FitNote, 12.5, state.Extras.FitOver ? "Warn" : "Text3"));
                fit.Margin = new Thickness(0, 8, 0, 0);
                add.Children.Add(fit);
            }
            right.Children.Add(Section("Add a task", add, "Tokens: ~45m for length, !high, @place, start tue for a do date, #list."));
            var due = new StackPanel();
            foreach (DueItem d in state.Extras.Due.Where(x => !TaskList.IsParked(x) && !(x.Source == "Dayline" && x.Due.HasValue && !x.DateOnly && x.Due.Value.Date == now.Date && x.Due.Value.Hour >= 17)).Take(6)) due.Children.Add(DueRow(d, now));
            if (state.Extras.Due.Count == 0) due.Children.Add(Empty("Nothing due this week."));
            if (state.Extras.Due.Count > 6)
            {
                Button more = Ui.Btn("See all " + state.Extras.Due.Count, "SecondaryButton", () => Show(Page.Due));
                more.HorizontalAlignment = HorizontalAlignment.Left;
                more.Margin = new Thickness(0, 8, 0, 0);
                due.Children.Add(more);
            }
            // Things that only happen after classes: tasks due today from 5 PM on.
            List<DueItem> evening = state.Tasks.Where(t => !t.Done && t.Due.HasValue && !t.DateOnly && t.Due.Value.Date == now.Date && t.Due.Value.Hour >= 17).OrderBy(t => t.Due).ToList();
            if (evening.Count > 0)
            {
                var ev = new StackPanel();
                foreach (DueItem d in evening) ev.Children.Add(DueRow(d, now));
                right.Children.Add(Section("This evening", ev));
            }
            right.Children.Add(Section("Due soon", due));
            int slipped = state.Tasks.Count(t => !t.Done && t.Due.HasValue && t.Due.Value.Date <= now.Date && !TaskList.IsParked(t) && (t.DateOnly ? now.Hour >= 17 || t.Due.Value.Date < now.Date : t.Due.Value < now));
            if (slipped > 0)
            {
                var replan = new StackPanel();
                replan.Children.Add(Ui.Wrapped(Ui.T(slipped + (slipped == 1 ? " of your tasks slipped" : " of your tasks slipped") + " past its time. Move " + (slipped == 1 ? "it" : "them") + " to tomorrow, keeping the same time of day?", 13.5, "Text2")));
                Button move = Ui.Btn("Move to tomorrow", "SecondaryButton", () => { int n = 0; Change(null, t => n = t.Replan(now)); undoText = "Moved " + n + (n == 1 ? " task" : " tasks") + " to tomorrow"; Rebuild(); });
                move.HorizontalAlignment = HorizontalAlignment.Left;
                move.Margin = new Thickness(0, 8, 0, 0);
                replan.Children.Add(move);
                right.Children.Add(Section("Replan the rest of today", replan));
            }
            var widgets = new StackPanel();
            foreach (string w in WidgetKinds.All) widgets.Children.Add(WidgetToggleRow(w, false));
            right.Children.Add(Section("Desktop widgets", widgets));
            Grid.SetColumn(right, 2);
            cols.Children.Add(right);
            body.Children.Add(cols);
            return outer;
        }

        // Today's events and free gaps in order, each one expandable; the Day dial theme puts its clock face on top.
        Control DayTimeline(DayPlan plan, DateTime now, bool tomorrowLine)
        {
            var day = new StackPanel();
            if (plan != null && ThemeKit.Current.Id == SkinId.Dial)
            {
                Control dial = WidgetView.DialFace(plan, 280);
                dial.HorizontalAlignment = HorizontalAlignment.Center;
                dial.Margin = new Thickness(0, 4, 0, 16);
                day.Children.Add(dial);
            }
            if (plan != null)
            {
                foreach (CalEvent e in plan.AllDay) day.Children.Add(TimelineRow(e, now, "All day", false));
                var items = new List<Tuple<DateTime, Control>>();
                foreach (CalEvent e in state.TodayEvents.Where(e => !plan.AllDay.Contains(e)))
                    items.Add(Tuple.Create(e.Start, (Control)TimelineRow(e, now, Fmt.Time(e.Start), e.End <= now)));
                foreach (Gap g in state.Extras.Gaps) items.Add(Tuple.Create(g.Start, GapRow(g)));
                foreach (var t in items.OrderBy(t => t.Item1)) day.Children.Add(t.Item2);
                if (day.Children.Count == 0) day.Children.Add(Empty("Nothing on the calendar today."));
                if (tomorrowLine && plan.Tomorrow.Count > 0)
                {
                    CalEvent first = plan.Tomorrow.FirstOrDefault(e => !e.AllDay) ?? plan.Tomorrow[0];
                    TextBlock tm = Ui.T("Tomorrow: " + (first.AllDay ? "" : Fmt.Time(first.Start) + " ") + first.Title, 13, "Text3");
                    tm.Margin = new Thickness(0, 12, 0, 0);
                    day.Children.Add(tm);
                }
            }
            return day;
        }

        Control TimelineRow(CalEvent e, DateTime now, string time, bool past)
        {
            bool live = !e.AllDay && e.Start <= now && e.End > now;
            var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(Ui.T(time, 13, "Text2"));
            var mark = new Border { Background = ThemeKit.Calendar(e.CalendarIndex), CornerRadius = new CornerRadius(2) };
            Grid.SetColumn(mark, 1);
            grid.Children.Add(mark);
            var text = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
            TextBlock title = Ui.Wrapped(Ui.T(e.Title, 15, "Text", live ? FontWeight.Medium : FontWeight.Medium));
            title.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            text.Children.Add(title);
            string place = e.Location.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "" : e.Location;
            string meta = e.AllDay ? place : Fmt.Range(e.Start, e.End) + (place.Length > 0 ? " · " + place : "");
            if (meta.Length > 0) text.Children.Add(Ui.T(meta, 12.5, "Text3"));
            if (live) text.Children.Add(Ui.T(Fmt.Span(e.End - now) + " left", 12.5, "Accent", FontWeight.Medium));
            Grid.SetColumn(text, 2);
            grid.Children.Add(text);
            bool open = openEvents.Contains(e.Key);
            if (e.BlockKey != null)
            {
                mark.SetResourceReference(Border.BackgroundProperty, "Free");
                ((TextBlock)text.Children[1]).Text = FreeTimeMenu.KindLabel(e.BlockKind) + ", " + Fmt.Range(e.Start, e.End);
            }
            Control chevron = Icons.Make(open ? Icons.ChevronUp : Icons.ChevronDown, 11, "Text3");
            chevron.VerticalAlignment = VerticalAlignment.Top;
            chevron.Margin = new Thickness(8, 5, 0, 0);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(chevron, 3);
            grid.Children.Add(chevron);

            var row = new Button { Content = grid, Classes = { "RowButton" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 8, 10, 8) };
            AutomationProperties.SetName(row, time + ", " + e.Title + (open ? ", hide details" : ", show details"));
            string key = e.Key;
            row.Click += (s, a) => { if (!openEvents.Remove(key)) openEvents.Add(key); Rebuild(); };
            var stack = new StackPanel();
            stack.Children.Add(row);
            if (open) stack.Children.Add(EventDetails(e, 80 + 4 + 12 + 10));
            var box = new Border { CornerRadius = new CornerRadius(Math.Max(0, ThemeKit.Current.Radius - 4)), Child = stack };
            if (live) box.SetResourceReference(Border.BackgroundProperty, "Highlight");
            if (past && !open) box.Opacity = 0.55;
            return box;
        }

        readonly HashSet<string> openEvents = new HashSet<string>();      // calendar items expanded on the Today page
        string editingBlock;                                              // a planned block whose form is open

        // What opens under a calendar item: notes, the meeting link, and a way into Google Calendar to change it.
        // A block you planned in Dayline is changed right here instead.
        Control EventDetails(CalEvent e, double indent)
        {
            var panel = new StackPanel { Margin = new Thickness(indent, 0, 10, 10), Spacing = 6 };
            if (e.BlockKey != null && editingBlock == e.BlockKey) { panel.Children.Add(BlockForm(e)); return panel; }
            if (!e.AllDay) panel.Children.Add(Ui.T(e.Start.ToString("dddd, MMM d", CultureInfo.CurrentCulture) + ", " + Fmt.Range(e.Start, e.End) + " (" + Fmt.Span(e.End - e.Start) + ")", 13, "Text2"));
            if (e.Notes.Length > 0) panel.Children.Add(Ui.Wrapped(Ui.T(e.Notes, 13.5, "Text")));
            else if (e.BlockKey == null) panel.Children.Add(Ui.T("No notes on this event.", 12.5, "Text3"));
            var buttons = new WrapPanel();
            Action<Button> addButton = b => { b.Margin = new Thickness(0, 2, 8, 0); buttons.Children.Add(b); };
            if (e.MeetUrl != null) { string meet = e.MeetUrl; addButton(Ui.Btn("Join meeting", "PrimaryButton", () => { if (LinkOpened != null) LinkOpened(meet); })); }
            if (e.BlockKey != null)
            {
                string key = e.BlockKey;
                addButton(Ui.Btn("Edit", "SecondaryButton", () => { editingBlock = key; Rebuild(); }));
                Button remove = Ui.Btn("Remove", "SecondaryButton", () => { if (BlockRemoved != null) BlockRemoved(key); });
                AutomationProperties.SetName(remove, "Remove planned block " + e.Title);
                addButton(remove);
            }
            else
            {
                string url = EventUrl != null ? EventUrl(e) : null;
                if (url != null)
                {
                    Button edit = Ui.Btn("Open in Google Calendar", "SecondaryButton", () => { if (LinkOpened != null) LinkOpened(url); });
                    ToolTip.SetTip(edit, "Opens this event in Google Calendar, where you can change it. Dayline picks up the change at the next sync.");
                    addButton(edit);
                }
            }
            if (buttons.Children.Count > 0) panel.Children.Add(buttons);
            return panel;
        }

        Control BlockForm(CalEvent e)
        {
            string key = e.BlockKey;
            var stack = new StackPanel { Spacing = 8 };
            var title = new TextBox { Classes = { "Field" }, FontSize = 14, Text = e.Title, MaxWidth = 420, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 260 };
            AutomationProperties.SetName(title, "Block name");
            stack.Children.Add(title);
            string clock = Desktop.IsMac || CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains("t") ? "12HourClock" : "24HourClock";
            var from = new TimePicker { ClockIdentifier = clock, MinuteIncrement = 5, SelectedTime = e.Start.TimeOfDay };
            var to = new TimePicker { ClockIdentifier = clock, MinuteIncrement = 5, SelectedTime = e.End.TimeOfDay };
            AutomationProperties.SetName(from, "Starts");
            AutomationProperties.SetName(to, "Ends");
            var times = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            times.Children.Add(from);
            TextBlock dash = Ui.T("to", 13, "Text2");
            dash.VerticalAlignment = VerticalAlignment.Center;
            times.Children.Add(dash);
            times.Children.Add(to);
            stack.Children.Add(times);
            TextBlock problem = Ui.T("", 12.5, "Warn");
            problem.IsVisible = false;
            stack.Children.Add(problem);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            buttons.Children.Add(Ui.Btn("Save", "PrimaryButton", () =>
            {
                DateTime start = e.Start.Date + (from.SelectedTime ?? e.Start.TimeOfDay);
                DateTime end = e.Start.Date + (to.SelectedTime ?? e.End.TimeOfDay);
                if (end <= start) { problem.Text = "The end has to be after the start."; problem.IsVisible = true; return; }
                editingBlock = null;
                if (BlockChanged != null) BlockChanged(key, title.Text ?? "", start, end);
                Rebuild();
            }));
            buttons.Children.Add(Ui.Btn("Cancel", "SecondaryButton", () => { editingBlock = null; Rebuild(); }));
            stack.Children.Add(buttons);
            title.Loaded += (s, a) => title.Focus();
            return stack;
        }

        Control GapRow(Gap g)
        {
            var grid = new Grid { Margin = new Thickness(10, 4, 10, 4) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock at = Ui.T(Fmt.Time(g.Start), 13, "Free");
            at.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(at);
            TextBlock t = Ui.T("Free for " + Fmt.Span(g.Length), 13.5, "Free");
            t.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(t, 1);
            grid.Children.Add(t);
            Button add = Ui.Btn("Plan this time", "SecondaryButton", null);
            add.Classes.Add("Small");
            AutomationProperties.SetName(add, "Plan the free time at " + Fmt.Time(g.Start));
            add.Click += (o, e) => FreeTimeMenu.Open(add, g, state.Extras.Due.Concat(state.Tasks.Where(x => !x.Done && !x.Due.HasValue)), state.Now,
                idea => { if (GapFilled != null) GapFilled(g, idea); }, () => { focusQuickAdd = true; Rebuild(); });
            Grid.SetColumn(add, 2);
            grid.Children.Add(add);
            return grid;
        }

        string dueFilter = "all";

        Control DuePage()
        {
            DateTime now = state.Now;
            StackPanel body;
            StackPanel outer = PageShell("Due", "Everything with a deadline in the next 30 days, from Canvas, Lyceum and your own tasks.", out body);
            body.Children.Add(Section("Add a task", QuickAdd()));
            var chips = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var f in new[] { Tuple.Create("all", "School and life"), Tuple.Create("school", "School"), Tuple.Create("life", "Life") })
            {
                string id = f.Item1;
                var r = new RadioButton { Content = f.Item2, GroupName = "duefilter", IsChecked = dueFilter == id, Classes = { "Segment" }, MinWidth = 110 };
                r.Checked += (o, e) => { dueFilter = id; Rebuild(); };
                chips.Children.Add(r);
            }
            var chipBox = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(2), Child = chips, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16) };
            chipBox.SetResourceReference(Border.BackgroundProperty, "Hover");
            body.Children.Add(chipBox);
            List<DueItem> shown = state.Month.Where(d => !TaskList.IsParked(d) && DueList.Shows(dueFilter, d)).ToList();
            var list = new StackPanel();
            if (shown.Count == 0) list.Children.Add(Empty(dueFilter == "all" ? "Nothing due. Add a task above, or connect Canvas in Settings." : "Nothing here in the next 30 days."));
            foreach (var group in shown.GroupBy(d => !d.Due.HasValue ? "No date" : d.IsOverdue(now) ? "Late" : d.Due.Value.Date == now.Date ? "Today" : d.Due.Value.Date == now.Date.AddDays(1) ? "Tomorrow" : d.Due.Value.Date < now.Date.AddDays(7) ? "This week" : "Later"))
            {
                TextBlock h = Ui.T(group.Key, 13, group.Key == "Late" ? "Warn" : "Text2", FontWeight.Medium);
                h.Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 14, 0, 4);
                list.Children.Add(h);
                foreach (DueItem d in group) list.Children.Add(DueRow(d, now));
            }
            body.Children.Add(Section("Coming up", list));
            return outer;
        }

        Control WidgetToggleRow(string id, bool detailed)
        {
            bool open = state.OpenWidgets.Contains(id);
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            // On the Widgets page the section title already names it, so the row only describes it.
            if (detailed) text.Children.Add(Ui.Wrapped(Ui.T(WidgetKinds.Blurb(id), 13, "Text2")));
            else text.Children.Add(Ui.T(WidgetKinds.Name(id), 14, "Text"));
            row.Children.Add(text);
            Button b = Ui.Btn(open ? "Showing" : "Show", "SecondaryButton", () => { if (WidgetToggled != null) WidgetToggled(id, !open); });
            b.Classes.Set("on", open);
            b.MinWidth = 96;
            ToolTip.SetTip(b, open ? "Click to hide it" : "Put it on the desktop");
            AutomationProperties.SetName(b, (open ? "Hide " : "Show ") + WidgetKinds.Name(id));
            b.VerticalAlignment = VerticalAlignment.Center;
            b.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(b, 1);
            row.Children.Add(b);
            return row;
        }

        Control WidgetsPage()
        {
            StackPanel body;
            StackPanel outer = PageShell("Widgets", "Pin widgets to your desktop. They sit under your other windows" + (Desktop.IsWindows ? "; press Ctrl+Alt+D to bring the calendar to the front" : "") + ". Drag a widget to move it.", out body);
            foreach (string w in WidgetKinds.All)
            {
                var stack = new StackPanel();
                stack.Children.Add(WidgetToggleRow(w, true));
                Control layer = OptionSegments("layer." + w, Opt("layer." + w, "desktop"),
                    Tuple.Create("top", "On top"), Tuple.Create("normal", "Normal"), Tuple.Create("desktop", "Behind windows"));
                layer.Margin = new Thickness(0, 8, 0, 0);
                stack.Children.Add(layer);
                body.Children.Add(Section(WidgetKinds.Name(w), stack));
            }
            var manners = new StackPanel();
            manners.Children.Add(OptionCheck("clickthrough", false, "Let clicks pass through widgets", "Hold Alt to use a widget while this is on."));
            manners.Children.Add(OptionCheck("hidefullscreen", true, "Hide widgets while a game or video is full screen", null));
            manners.Children.Add(OptionCheck("hidecapture", false, "Keep Dayline out of screen sharing and recordings", "Zoom, Teams, screenshots and recordings show what's behind it instead."));
            manners.Children.Add(OptionCheck("snap", true, "Snap widgets to screen edges and to each other", null));
            body.Children.Add(Section("On the desktop", manners, "On top stays above other windows. Normal behaves like any window. Behind windows sits under everything and stays when you press Win+D."));
            return outer;
        }

        // Small helpers for the newer settings, which the controller saves by key.
        string Opt(string key, string fallback) { string v; return state.Options.TryGetValue(key, out v) ? v : fallback; }

        Control OptionCheck(string key, bool fallback, string label, string note)
        {
            var text = new StackPanel();
            text.Children.Add(Ui.Wrapped(Ui.T(label, 14, "Text")));
            if (note != null) text.Children.Add(Ui.Wrapped(Ui.T(note, 12, "Text3")));
            var box = new CheckBox { Content = text, IsChecked = Opt(key, fallback ? "true" : "false") == "true", Margin = new Thickness(0, 4, 0, 4) };
            AutomationProperties.SetName(box, label);
            EventHandler<RoutedEventArgs> changed = (s, e) => { if (OptionChanged != null) OptionChanged(key, box.IsChecked == true ? "true" : "false"); };
            box.Checked += changed;
            box.Unchecked += changed;
            return box;
        }

        Control OptionSegments(string key, string current, params Tuple<string, string>[] choices)
        {
            Panel row = choices.Length > 5 ? (Panel)new WrapPanel() : new StackPanel { Orientation = Orientation.Horizontal };
            string group = "opt-" + key + "-" + Guid.NewGuid().ToString("N");
            foreach (var c in choices)
            {
                string id = c.Item1;
                var r = new RadioButton { Content = c.Item2, GroupName = group, IsChecked = current == id, Classes = { "Segment" }, MinWidth = choices.Length > 6 ? 72 : 96 };
                AutomationProperties.SetName(r, c.Item2 + " for " + key);
                r.Checked += (o, e) => { if (OptionChanged != null) OptionChanged(key, id); };
                row.Children.Add(r);
            }
            var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(2), Child = row, HorizontalAlignment = HorizontalAlignment.Left };
            box.SetResourceReference(Border.BackgroundProperty, "Hover");
            return box;
        }

        Control BibleSettings()
        {
            var stack = new StackPanel();
            string text = !state.BibleOn ? "Off. Dayline won't look for the Bible toolkit."
                : state.BibleError != null ? state.BibleError
                : state.BibleFolder == null ? "Not found yet. Dayline checks every few minutes, so it connects on its own once the toolkit starts syncing."
                : "Connected: " + state.BibleFolder + (state.BibleToday != null ? ". Today's reading: " + state.BibleToday : "") + ". " + state.BibleCount + " open " + (state.BibleCount == 1 ? "item" : "items") + ".";
            stack.Children.Add(Ui.Wrapped(Ui.T(text, 13.5, state.BibleError != null ? "Warn" : "Text2")));
            var on = new CheckBox { IsChecked = state.BibleOn, Content = Ui.T("Look for the Bible toolkit", 14, "Text"), Margin = new Thickness(0, 10, 0, 0) };
            AutomationProperties.SetName(on, "Look for the Bible toolkit");
            on.Click += (s, e) => { if (BibleChosen != null) BibleChosen(on.IsChecked == true); };
            stack.Children.Add(on);
            return stack;
        }

        string googleNote;
        bool googleBusy;

        Control GoogleSettings()
        {
            var stack = new StackPanel();
            if (state.GoogleConnected)
            {
                stack.Children.Add(Ui.Wrapped(Ui.T(state.GoogleStatus ?? "Connected.", 13.5, state.GoogleStatus != null && state.GoogleStatus.StartsWith("Google", StringComparison.Ordinal) ? "Warn" : "Text2")));
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
                Button now = Ui.Btn("Sync now", "SecondaryButton", () => { if (GoogleSyncNow != null) GoogleSyncNow(); });
                AutomationProperties.SetName(now, "Sync Google Tasks now");
                Button off = Ui.Btn("Disconnect", "RowButton", () => { if (GoogleDisconnect != null) GoogleDisconnect(); });
                AutomationProperties.SetName(off, "Disconnect Google Tasks");
                off.Margin = new Thickness(8, 0, 0, 0);
                row.Children.Add(now);
                row.Children.Add(off);
                stack.Children.Add(row);
                return stack;
            }
            stack.Children.Add(Ui.Wrapped(Ui.T("Google needs a free “client” of your own for this. In console.cloud.google.com: make a project, turn on the Google Tasks API, set up the consent screen (External) and publish it, then under Clients make a Desktop app client. Paste its ID and secret here.", 13, "Text2")));
            var id = new TextBox { Classes = { "Field" }, FontSize = 13.5, Margin = new Thickness(0, 10, 0, 0) };
            AutomationProperties.SetName(id, "Google client ID");
            var secret = new TextBox { PasswordChar = (char)0x2022, FontSize = 13.5, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(6, 5, 6, 5) };
            AutomationProperties.SetName(secret, "Google client secret");
            var idLabel = Ui.T("Client ID", 12.5, "Text3"); idLabel.Margin = new Thickness(0, 10, 0, -6);
            var secretLabel = Ui.T("Client secret", 12.5, "Text3"); secretLabel.Margin = new Thickness(0, 10, 0, -4);
            stack.Children.Add(idLabel);
            stack.Children.Add(id);
            stack.Children.Add(secretLabel);
            stack.Children.Add(secret);
            Button connect = Ui.Btn(googleBusy ? "Finish signing in in your browser…" : "Connect Google Tasks", "PrimaryButton", null);
            connect.HorizontalAlignment = HorizontalAlignment.Left;
            connect.Margin = new Thickness(0, 12, 0, 0);
            connect.IsEnabled = !googleBusy;
            AutomationProperties.SetName(connect, "Connect Google Tasks");
            connect.Click += async (s, e) =>
            {
                if (GoogleConnect == null || id.Text.Trim().Length == 0) { googleNote = "Paste the client ID first."; Rebuild(); return; }
                googleBusy = true;
                googleNote = null;
                Rebuild();
                googleNote = await GoogleConnect(id.Text.Trim(), secret.Text.Trim());
                googleBusy = false;
                Rebuild();
            };
            stack.Children.Add(connect);
            if (googleNote != null)
            {
                TextBlock err = Ui.Wrapped(Ui.T(googleNote, 12.5, "Warn"));
                err.Margin = new Thickness(0, 8, 0, 0);
                stack.Children.Add(err);
            }
            return stack;
        }

        string weatherNote;
        bool weatherBusy;

        Control ShareSettings()
        {
            var stack = new StackPanel { Spacing = 8 };
            string folder = Opt("share.folder", "");
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
            var path = new TextBox { Classes = { "Field" }, FontSize = 13.5, Text = folder, Watermark = "No folder chosen", IsReadOnly = true };
            AutomationProperties.SetName(path, "Shared folder");
            row.Children.Add(path);
            Button pick = Ui.Btn(folder.Length > 0 ? "Change…" : "Choose folder…", "SecondaryButton", async () =>
            {
                var picked = await StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = "Choose the folder you share", AllowMultiple = false });
                string chosen = picked.Count > 0 ? Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(picked[0]) : null;
                if (chosen != null && OptionChanged != null) OptionChanged("share.folder", chosen);
            });
            pick.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(pick, 1);
            row.Children.Add(pick);
            if (folder.Length > 0)
            {
                Button stop = Ui.Btn("Stop sharing", "SecondaryButton", () => { if (OptionChanged != null) OptionChanged("share.folder", ""); });
                stop.Margin = new Thickness(8, 0, 0, 0);
                Grid.SetColumn(stop, 2);
                row.Children.Add(stop);
            }
            stack.Children.Add(row);
            if (folder.Length == 0) return stack;

            var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            TextBlock nameLabel = Ui.T("Your name", 13, "Text2");
            nameLabel.VerticalAlignment = VerticalAlignment.Center;
            nameRow.Children.Add(nameLabel);
            var name = new TextBox { Classes = { "Field" }, FontSize = 13.5, Width = 200, Text = Opt("share.name", ""), Watermark = Environment.UserName };
            AutomationProperties.SetName(name, "Your name in the group");
            name.LostFocus += (o, e) => { string v = (name.Text ?? "").Trim(); if (v != Opt("share.name", "") && OptionChanged != null) OptionChanged("share.name", v); };
            name.KeyDown += (o, e) => { if (e.Key == Key.Enter) { e.Handled = true; Keyboard.ClearFocus(); } };
            nameRow.Children.Add(name);
            stack.Children.Add(nameRow);
            TextBlock nameNote = Ui.Wrapped(Ui.T("Each computer needs its own name, so use one no one else in the group uses (like “Sam” here and “Sam Mac” on a second computer).", 12, "Text3"));
            nameNote.Margin = new Thickness(0, 4, 0, 0);
            stack.Children.Add(nameNote);

            stack.Children.Add(Ui.T("Lists to share", 13, "Text2", FontWeight.Medium));
            var shared = Opt("share.lists", "").Split('|').Where(l => l.Length > 0).ToList();
            var lists = new WrapPanel();
            foreach (string l in state.Lists.Where(l => l != TaskList.Inbox))
            {
                string list = l;
                var box = new CheckBox { Content = l, IsChecked = shared.Contains(l, StringComparer.OrdinalIgnoreCase), Margin = new Thickness(0, 0, 16, 0) };
                box.IsCheckedChanged += (o, e) =>
                {
                    var now = Opt("share.lists", "").Split('|').Where(x => x.Length > 0 && !string.Equals(x, list, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (box.IsChecked == true) now.Add(list);
                    if (OptionChanged != null) OptionChanged("share.lists", string.Join("|", now));
                };
                lists.Children.Add(box);
            }
            stack.Children.Add(lists);
            string who = state.Peers.Count == 0 ? "Nobody else has joined yet. Share the folder with them, and once their Dayline points at it too, their lists and study time show up here."
                : "In this folder: " + string.Join(", ", state.Peers.Select(p => p.Name)) + ". A list with the same name on both sides is shared.";
            stack.Children.Add(Ui.Wrapped(Ui.T(who, 12.5, "Text3")));
            return stack;
        }

        static string updateNote;
        static string updateReady;      // a newer version that's been found
        public static void UpdateFound(string version) { updateReady = version; }
        static bool updateBusy;

        Control AboutSettings()
        {
            var stack = new StackPanel { Spacing = 8 };
            stack.Children.Add(Ui.T("Version " + Updates.Version, 14, "Text"));
            if (!Updates.Installed)
            {
                stack.Children.Add(Ui.Wrapped(Ui.T("This copy runs from a build folder, so it doesn't update itself. Install Dayline from its GitHub releases to get updates.", 12.5, "Text3")));
                return stack;
            }
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (updateReady == null)
                row.Children.Add(Ui.Btn(updateBusy ? "Checking…" : "Check for updates", "SecondaryButton", async () =>
                {
                    if (updateBusy) return;
                    updateBusy = true; updateNote = null; Rebuild();
                    try { updateReady = await Updates.Check(); updateNote = updateReady == null ? "You have the latest version." : null; }
                    catch (Exception ex) { AppLog.Trace("update check: " + ex.Message); updateNote = "Couldn't reach GitHub. Check the internet connection and try again."; }
                    updateBusy = false; Rebuild();
                }));
            else
                row.Children.Add(Ui.Btn(updateBusy ? "Downloading…" : "Update to " + updateReady + " now", "PrimaryButton", async () =>
                {
                    if (updateBusy) return;
                    updateBusy = true; updateNote = "Downloading…"; Rebuild();
                    try
                    {
                        int shown = -10;
                        await Updates.Download(p => Dispatcher.UIThread.Post(() => { if (p - shown < 10 && p < 100) return; shown = p; updateNote = "Downloading… " + p + "%"; Rebuild(); }));
                        updateNote = "Restarting into the new version…"; Rebuild();
                        Updates.ApplyAndRestart();
                    }
                    catch (Exception ex) { AppLog.Trace("update: " + ex.Message); updateNote = "The download didn't finish. Try again in a moment."; updateBusy = false; Rebuild(); }
                }));
            stack.Children.Add(row);
            if (updateReady != null && updateNote == null) stack.Children.Add(Ui.Wrapped(Ui.T("Your settings, tasks and widgets carry over. Dayline restarts when it's done.", 12.5, "Text3")));
            if (updateNote != null) stack.Children.Add(Ui.Wrapped(Ui.T(updateNote, 12.5, "Text3")));
            stack.Children.Add(OptionCheck("update.auto", true, "Check for updates when Dayline starts", "Only looks; nothing installs until you choose Update now."));
            return stack;
        }

        Control WeatherSettings()
        {
            var stack = new StackPanel();
            string town = Opt("weather.town", "");
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var field = new TextBox { Classes = { "Field" }, FontSize = 14, Text = town, Watermark = "Search for your town" };
            field.SetResourceReference(TemplatedControl.FontFamilyProperty, "BodyFont");
            AutomationProperties.SetName(field, "Weather town");
            field.InnerLeftContent = new Border { Child = Icons.Make(Icons.Search, 14, "Text3"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };

            // Suggestions appear under the box as you type; pick one, or press Enter for the best match.
            var suggestions = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            List<Weather.Place> found = new List<Weather.Place>();
            int asked = 0;
            Func<Weather.Place, string, System.Threading.Tasks.Task> use = async (place, typed) =>
            {
                if (weatherBusy) return;
                weatherBusy = true;
                weatherNote = "Looking it up…";
                Rebuild();
                string error = place != null ? (WeatherPlaceSet != null ? await WeatherPlaceSet(place) : null)
                    : (WeatherTownSet != null ? await WeatherTownSet(typed) : null);
                weatherBusy = false;
                weatherNote = error;
                Rebuild();
            };
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            wait.Tick += async (s, e) =>
            {
                wait.Stop();
                string typed = (field.Text ?? "").Trim();
                int mine = ++asked;
                List<Weather.Place> got = null;
                if (typed.Length >= 2 && typed != town && WeatherSearch != null)
                    try { got = await WeatherSearch(typed); } catch (Exception ex) { AppLog.Trace("weather search: " + ex.Message); }
                if (mine != asked) return;      // a newer search is on its way
                found = got ?? new List<Weather.Place>();
                suggestions.Children.Clear();
                foreach (Weather.Place p in found.Take(6))
                {
                    Weather.Place place = p;
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                    
                    row.Children.Add(Ui.T(place.Label, 13.5, "Text"));
                    var b = new Button { Content = row, Classes = { "RowButton" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
                    AutomationProperties.SetName(b, "Use " + place.Label);
                    b.Click += async (o, a) => await use(place, null);
                    suggestions.Children.Add(b);
                }
            };
            field.TextChanged += (s, e) => { wait.Stop(); wait.Start(); };
            field.KeyDown += async (s, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; string typed = field.Text.Trim(); await use(found.Count > 0 && typed != town ? found[0] : null, typed); }
                else if (e.Key == Key.Down && suggestions.Children.Count > 0) { e.Handled = true; ((Button)suggestions.Children[0]).Focus(); }
            };
            field.DetachedFromVisualTree += (s, e) => wait.Stop();
            Button clear = Ui.Btn(town.Length > 0 ? "Turn off" : "", "SecondaryButton", async () => await use(null, ""));
            clear.IsVisible = town.Length > 0;
            clear.Margin = new Thickness(8, 0, 0, 0);
            AutomationProperties.SetName(clear, "Turn off weather");
            Grid.SetColumn(clear, 1);
            grid.Children.Add(field);
            grid.Children.Add(clear);
            stack.Children.Add(grid);
            stack.Children.Add(suggestions);
            string shown = weatherNote ?? (town.Length > 0 ? "Showing weather for " + town + "." : "Start typing your town, like “Henderson”, and pick it from the list.");
            TextBlock note = Ui.Wrapped(Ui.T(shown, 12.5, weatherNote != null && !weatherBusy && weatherNote.Length > 0 ? "Warn" : "Text3"));
            note.Margin = new Thickness(0, 6, 0, 10);
            stack.Children.Add(note);
            stack.Children.Add(OptionSegments("weather.unit", Opt("weather.unit", "F"), Tuple.Create("F", "°F"), Tuple.Create("C", "°C")));
            return stack;
        }

        Control SettingsPage()
        {
            StackPanel body;
            StackPanel outer = PageShell("Settings", null, out body);

            var themes = new UniformGrid { Columns = layout == "launcher" ? 2 : 5, Margin = new Thickness(-6) };
            foreach (Skin s in Skin.All.Concat(Skin.More))
            {
                Skin skin = s;
                bool on = string.Equals(state.Skin, s.Id.ToString(), StringComparison.OrdinalIgnoreCase);
                var card = new StackPanel();
                card.Children.Add(Swatch(s));
                TextBlock name = Ui.T(s.Name, 14, "Text", FontWeight.Medium);
                name.Margin = new Thickness(0, 8, 0, 0);
                card.Children.Add(name);
                card.Children.Add(Ui.Wrapped(Ui.T(s.Blurb, 12, "Text2")));
                var pick = new RadioButton { Content = card, GroupName = "skin", IsChecked = on, Classes = { "CardChoice" } };
                AutomationProperties.SetName(pick, s.Name + " theme");
                pick.Checked += (o, e) => { if (SkinPicked != null) SkinPicked(skin.Id.ToString()); };
                themes.Children.Add(pick);
            }
            body.Children.Add(Section("Theme", themes, "Changes the app and every widget."));
            body.Children.Add(Section("App layout", LayoutChoices(), "How this window is arranged. Every layout has the same pages."));

            var modes = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var m in new[] { Tuple.Create("system", Desktop.IsMac ? "Match macOS" : "Match Windows"), Tuple.Create("light", "Light"), Tuple.Create("dark", "Dark"), Tuple.Create("schedule", "Dark in the evening") })
            {
                string id = m.Item1;
                var r = new RadioButton { Content = m.Item2, GroupName = "mode", IsChecked = state.Mode == id, Classes = { "Segment" }, MinWidth = 120 };
                r.Checked += (o, e) => { if (ModePicked != null) ModePicked(id); };
                modes.Children.Add(r);
            }
            var modeBox = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(2), Child = modes, HorizontalAlignment = HorizontalAlignment.Left };
            modeBox.SetResourceReference(Border.BackgroundProperty, "Hover");
            body.Children.Add(Section("Light or dark", modeBox));
            var evening = new StackPanel();
            var skins = new List<Tuple<string, string>> { Tuple.Create("", "Same theme") };
            skins.AddRange(Skin.All.Concat(Skin.More).Select(s => Tuple.Create(s.Id.ToString(), s.Name)));
            var eveningSkins = new WrapPanel();
            eveningSkins.Children.Add(OptionSegments("evening.skin", Opt("evening.skin", ""), skins.ToArray()));
            evening.Children.Add(eveningSkins);
            TextBlock at = Ui.T("Evening starts at", 13, "Text2");
            at.Margin = new Thickness(0, 12, 0, 6);
            evening.Children.Add(at);
            evening.Children.Add(OptionSegments("evening.at", Opt("evening.at", "19:00"),
                Tuple.Create("17:00", "5 PM"), Tuple.Create("18:00", "6 PM"), Tuple.Create("19:00", "7 PM"), Tuple.Create("20:00", "8 PM"), Tuple.Create("21:00", "9 PM")));
            body.Children.Add(Section("Evening theme", evening, "Switch to another theme in the evening, say Notebook by day and Departures at night. “Dark in the evening” above uses the same time. Mornings start at 6 AM."));
            var modesBox = new StackPanel();
            modesBox.Children.Add(OptionCheck("finals", false, "Finals mode", "Widgets show only exams, school deadlines and study blocks. Habits and personal to-dos step aside until you turn it off."));
            TextBlock restLabel = Ui.T("Rest day", 14, "Text");
            restLabel.Margin = new Thickness(0, 14, 0, 2);
            modesBox.Children.Add(restLabel);
            modesBox.Children.Add(Ui.Wrapped(Ui.T("On this day the widgets hide school work and the time check, and show only home, church and family things.", 12.5, "Text3")));
            var restDays = OptionSegments("restday", Opt("restday", "none"), Tuple.Create("none", "None"), Tuple.Create("Saturday", "Saturday"), Tuple.Create("Sunday", "Sunday"));
            ((Control)restDays).Margin = new Thickness(0, 8, 0, 0);
            modesBox.Children.Add(restDays);
            body.Children.Add(Section("Finals and rest days", modesBox));
            var focusBox = new StackPanel();
            focusBox.Children.Add(Ui.T("Focus round", 14, "Text"));
            focusBox.Children.Add(OptionSegments("focus.minutes", Opt("focus.minutes", "25"), FocusClock.Lengths.Select(m => Tuple.Create(m.ToString(CultureInfo.InvariantCulture), m + " min")).ToArray()));
            TextBlock breakLabel = Ui.T("Break", 14, "Text");
            breakLabel.Margin = new Thickness(0, 12, 0, 0);
            focusBox.Children.Add(breakLabel);
            focusBox.Children.Add(OptionSegments("focus.break", Opt("focus.break", "5"), new[] { 3, 5, 10, 15, 20 }.Select(m => Tuple.Create(m.ToString(CultureInfo.InvariantCulture), m + " min")).ToArray()));
            Control idle = OptionCheck("idlepause", true, "Pause when I step away", "After 5 minutes with no keyboard or mouse, the timer pauses and asks you to press start when you're back.");
            idle.Margin = new Thickness(0, 12, 0, 0);
            focusBox.Children.Add(idle);
            body.Children.Add(Section("Focus timer", focusBox));
            body.Children.Add(Section("Size", OptionSegments("zoom", Opt("zoom", "1"), Tuple.Create("0.9", "Smaller"), Tuple.Create("1", "Default"), Tuple.Create("1.15", "Larger"), Tuple.Create("1.3", "Largest")),
                "The app also grows on its own when the window is large, such as full screen."));
            body.Children.Add(Section("Adding tasks and habits", OptionSegments("add.style", Opt("add.style", "menu"), Tuple.Create("menu", "Show a menu of options"), Tuple.Create("type", "Go straight to typing")),
                "What the Add button on To-do and Habits does first. The other way is always one click away."));
            // Google Tasks sync is on hold (Sam, 2026-12-16): the code stays, the section is hidden.
            body.Children.Add(Section("Bible toolkit", BibleSettings(), "When your Bible toolkit app is ready, it shares readings, memory verses and prayer items through a “Bible Toolkit Sync” folder in OneDrive, the same way Lyceum does. Ticking one here tells the toolkit."));
            body.Children.Add(Section("Share with a partner or study group", ShareSettings(), "Pick a folder everyone syncs, like a shared OneDrive folder. Each person's Dayline writes one small file there: the lists you share below, and what you're studying while a focus round runs. Nothing else leaves this computer."));
            body.Children.Add(Section("Weather", WeatherSettings(), "From Open-Meteo, free and without an account. Only your town and its map location are sent. Shows the temperature on the widget and warns when rain lines up with a class."));
            body.Children.Add(Section("Your day ends at", OptionSegments("dayends", Opt("dayends", "22:00"),
                Tuple.Create("21:00", "9 PM"), Tuple.Create("22:00", "10 PM"), Tuple.Create("23:00", "11 PM"), Tuple.Create("24:00", "Midnight")),
                "The fit check counts free time up to here when it adds up today's task estimates."));

            if (MakeConnections != null) body.Children.Add(Section("Connections and widget options", MakeConnections()));
            body.Children.Add(Section("About Dayline", AboutSettings()));
            return outer;
        }

        // A tiny picture of each theme: its background, accent and a "now" bar.
        static Control Swatch(Skin s)
        {
            string[] set = ThemeKit.IsDark ? s.Dark : s.Light;
            Func<string, Brush> c = key => ThemeKit.Brush(set[Array.IndexOf(Skin.Keys, key)]);
            var box = new Border { Height = 86, CornerRadius = new CornerRadius(Math.Min(10, s.Radius)), BorderThickness = new Thickness(1), BorderBrush = c("Line"), Background = c("Panel"), Padding = new Thickness(10, 8, 10, 8) };
            var stack = new StackPanel();
            var title = new TextBlock { Text = "Physics II", FontFamily = new FontFamily(s.Display), FontSize = 13, FontWeight = FontWeight.Medium, Foreground = c("Text") };
            if (s.Id == SkinId.Departures) { title.Foreground = c("OnAccent"); title.Background = c("Accent"); title.Padding = new Thickness(4, 1, 4, 1); }
            else if (s.Id == SkinId.Notebook) { title.Background = c("Highlight"); title.Padding = new Thickness(3, 0, 3, 0); title.HorizontalAlignment = HorizontalAlignment.Left; }
            stack.Children.Add(title);
            stack.Children.Add(new TextBlock { Text = "30 min left", FontFamily = new FontFamily(s.Body), FontSize = 11, Foreground = c("Text2"), Margin = new Thickness(0, 2, 0, 6) });
            var bar = new Grid { Height = 4 };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            var fill = new Border { Background = c("Accent"), CornerRadius = new CornerRadius(2) };
            bar.Children.Add(fill);
            stack.Children.Add(bar);
            stack.Children.Add(new TextBlock { Text = "12:00  Free hour", FontFamily = new FontFamily(s.Body), FontSize = 11, Foreground = c("Text3"), Margin = new Thickness(0, 6, 0, 0) });
            box.Child = stack;
            return box;
        }
    }
}
