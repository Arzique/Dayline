using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Dayline
{
    sealed class Source
    {
        public string Link;
        public int Index;
        public IcsCalendar Calendar;
        public DateTime? Synced;
        public string Error;
    }

    // Owns the app's state and keeps the widget, the tray icon, and the sync timer in step.
    sealed class Controller
    {
        const string SettingsPage = "https://calendar.google.com/calendar/u/0/r/settings";
        static readonly TimeSpan SyncEvery = TimeSpan.FromMinutes(15);
        static readonly TimeSpan BrowseTimeout = TimeSpan.FromMinutes(2);

        readonly Options options;
        readonly Settings settings;
        readonly Checklist checklist;
        readonly Func<DateTime> clock;
        readonly List<Source> sources = new List<Source>();
        readonly WidgetView view = new WidgetView();
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        readonly HashSet<string> announced = new HashSet<string>();
        readonly TaskList tasks;
        List<DueItem> canvasDue = new List<DueItem>(), lyceumDue = new List<DueItem>();
        BibleToolkit.Feed bible = new BibleToolkit.Feed();
        string bibleFolder, bibleError;
        bool googleFailed;
        IEnumerable<DueItem> Outside { get { return canvasDue.Concat(lyceumDue).Concat(bible.Items); } }

        LocalInbox inbox;

        // The browser add-on adds tasks through a door on 127.0.0.1.
        void StartInbox()
        {
            if (settings.Opt("addon", "on") == "off") return;
            inbox = new LocalInbox(dispatcher);
            inbox.Lists = () => tasks.AllLists();
            inbox.Add = (text, url, list) =>
            {
                string into = list != null && tasks.AllLists().Contains(list) ? list : null;
                DueItem item = tasks.Add(text, clock(), into);
                if (item == null) return null;
                if (url != null) tasks.Set("link:" + item.Key, url);      // the page it came from
                Program.Trace("add-on added: " + item.Title + " to " + item.List);
                TasksChanged();
                return item.Title;
            };
            if (!inbox.Start(Paths.IsTest ? LocalInbox.TestPort : LocalInbox.Port)) Program.Trace("add-on door busy");
        }

        // The Bible toolkit's shared folder: found automatically like Lyceum's, or turned off.
        void ReadBible()
        {
            bibleError = null;
            string chosen = settings.Opt("bible.folder", "");
            if (chosen == "off" || (UsesFiles && chosen.Length == 0)) { bible = new BibleToolkit.Feed(); bibleFolder = null; return; }
            bibleFolder = chosen.Length > 0 ? (Directory.Exists(chosen) ? chosen : null) : BibleToolkit.FindFolder();
            try { bible = BibleToolkit.Read(bibleFolder); }
            catch (FormatException ex) { bibleError = ex.Message; }
            catch (IOException ex) { bibleError = "Couldn't read the Bible toolkit's folder: " + ex.Message; }
            catch (UnauthorizedAccessException) { bibleError = "Dayline isn't allowed to read the Bible toolkit's folder."; }
            Program.Trace("bible: " + (bibleFolder ?? "no folder") + ", " + bible.Items.Count + " items" + (bibleError != null ? ", " + bibleError : ""));
        }
        List<CanvasCourse> courses = new List<CanvasCourse>();
        string canvasError;

        WidgetWindow window;                // the calendar widget, or null when it's off the desktop
        AppWindow app;
        readonly Dictionary<string, WidgetWindow> minis = new Dictionary<string, WidgetWindow>();
        DueWidget dueWidget;
        CountdownWidget countdownWidget;
        FocusWidget focusWidget;
        readonly FocusClock focus = new FocusClock();
        Forms.NotifyIcon tray;
        Forms.ContextMenuStrip menu;
        Forms.ToolStripMenuItem showItem, compactItem, onTopItem;

        List<CalEvent> today = new List<CalEvent>(), tomorrow = new List<CalEvent>();
        DateTime eventsFor = DateTime.MinValue;
        DateTime nextSync = DateTime.MaxValue;
        DateTime browsedAt;
        int dayOffset;
        long shownMinute = -1;
        int failures;
        bool syncing, setupOpen, quitting;

        public Controller(Options options)
        {
            this.options = options;
            settings = Settings.Load();
            DateTime launch = DateTime.Now;
            clock = options.Now.HasValue ? (Func<DateTime>)(() => options.Now.Value + (DateTime.Now - launch)) : () => DateTime.Now;
            checklist = ChecklistFile.Load(clock().Date);
            tasks = TaskFile.Load();
            tasks.Prune(clock());
        }

        bool UsesFiles { get { return options.Files != null; } }

        public void Start()
        {
            ApplyTheme();
            SetSources(UsesFiles ? options.Files : settings.Urls);
            LoadCached();

            view.SyncClicked = () => { var ignored = Sync(); };
            view.SettingsClicked = OpenSetup;
            view.OpenCalendarClicked = OpenCalendar;
            view.JoinClicked = OpenLink;
            view.NeedToggled = (item, done) =>
            {
                checklist.SetDone(item, ShownDay(), done);
                ChecklistChanged();
            };
            view.NeedAdded = text =>
            {
                checklist.Add(text, ShownDay());
                ChecklistChanged();
            };
            view.NeedRemoved = item =>
            {
                checklist.Remove(item);
                ChecklistChanged();
            };
            view.CompactToggled = SetCompact;
            view.DueToggled = Tick;
            view.FeedbackOpened = item => { MarkFeedbackRead(item); OpenLink(item.Url); };
            view.HabitLogged = (h, amount) => { h.Add(clock(), amount); TasksChanged(); };
            view.HabitsOpened = () => ShowApp(AppWindow.Page.Habits);
            view.TaskAdded = text =>
            {
                tasks.Add(text, clock());
                TasksChanged();
            };
            view.TaskRemoved = item =>
            {
                tasks.Items.RemoveAll(i => i.Key == item.Key);
                TasksChanged();
            };
            view.LinkOpened = OpenLink;
            view.GapFilled = FillGap;
            view.DueFilterChanged = f => { settings.DueFilter = f; settings.Save(); Render(true); };
            view.BlockRemoved = RemoveBlock;
            view.DayStepped = delta =>
            {
                dayOffset = delta == 0 ? 0 : dayOffset + delta;
                browsedAt = DateTime.Now;
                Render(true);
            };
            view.MouseRightButtonUp += (s, e) =>
            {
                menu.Show(Forms.Cursor.Position);
                e.Handled = true;
            };

            BuildTray();
            BuildApp();
            ApplyDesktopRules();
            if (settings.Widgets.Contains(WidgetKinds.Calendar)) CreateWindow();
            foreach (string id in settings.Widgets.Where(w => w != WidgetKinds.Calendar).ToList()) OpenMini(id);

            ReadLyceum();
            ReadBible();
            StartInbox();
            if (sources.Count > 0 || settings.HasCanvas) settings.Welcomed = true;      // already connected: no first-run steps
            if (!settings.Welcomed) { Render(true); ShowApp(AppWindow.Page.Welcome); }
            else if (sources.Count == 0 && !settings.HasCanvas) OpenSetup();
            else
            {
                if (!options.Background) ShowApp(AppWindow.Page.Today);
                Render(true);
                var ignored = Sync();
            }

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            timer.Tick += (s, e) => Tick();
            timer.Start();

            var second = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            second.Tick += (s, e) => ShowTaskbarProgress();
            second.Start();
            BuildJumpList();
            if (options.Command != null) Run(options.Command);

            SystemEvents.PowerModeChanged += (s, e) => { if (e.Mode == PowerModes.Resume) SyncSoon(); };
            SystemEvents.SessionSwitch += (s, e) => { if (e.Reason == SessionSwitchReason.SessionUnlock) SyncSoon(); };
            SystemEvents.DisplaySettingsChanged += (s, e) => dispatcher.BeginInvoke(new Action(() => { if (window != null) window.FitOnScreen(); }));
            SystemEvents.UserPreferenceChanged += (s, e) =>
            {
                if (e.Category == UserPreferenceCategory.General) dispatcher.BeginInvoke(new Action(OnThemeChanged));
            };
        }

        // The shell owns the window, so restarting Explorer destroys it. Build a new one when the shell is back.
        void CreateWindow()
        {
            window = new WidgetWindow(view) { Layer = settings.LayerFor(WidgetKinds.Calendar), HoldFront = setupOpen };
            if (double.IsNaN(settings.Left) || double.IsNaN(settings.Top)) window.PlaceDefault();
            else
            {
                window.Left = settings.Left;
                window.Top = settings.Top;
            }
            window.PositionChanged = () =>
            {
                settings.Left = window.Left;
                settings.Top = window.Top;
                settings.Save();
            };
            window.Closed += (s, e) =>
            {
                ((Window)s).Content = null;
                if (quitting || !settings.Widgets.Contains(WidgetKinds.Calendar) || window != s) return;
                var retry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                retry.Tick += (t, a) => { retry.Stop(); CreateWindow(); };
                retry.Start();
            };
            window.Show();
            window.ApplyLayer();
            showItem.ShortcutKeyDisplayString = window.HotkeyRegistered ? "Ctrl+Alt+D" : null;
            view.Visibility = Visibility.Visible;
        }

        void SetSources(IEnumerable<string> links)
        {
            sources.Clear();
            foreach (string link in links) sources.Add(new Source { Link = link, Index = sources.Count });
            eventsFor = DateTime.MinValue;
        }

        void LoadCached()
        {
            if (UsesFiles) return;
            foreach (Source s in sources)
            {
                byte[] data;
                DateTime written;
                if (!FeedCache.TryRead(s.Link, out data, out written)) continue;
                try
                {
                    s.Calendar = IcsCalendar.Parse(data, s.Index);
                    s.Synced = written;
                }
                catch (NotACalendarException) { }
            }
        }

        void Tick()
        {
            DateTime now = clock();
            long minute = now.Ticks / TimeSpan.TicksPerMinute;
            if (window != null) window.RefreshLayer();
            foreach (WidgetWindow w in minis.Values) w.RefreshLayer();

            // Don't leave the desktop showing some other day long after you looked at it.
            if (dayOffset != 0 && !setupOpen && (window == null || !window.IsMouseOver) && DateTime.Now - browsedAt > BrowseTimeout)
            {
                dayOffset = 0;
                shownMinute = -1;
            }

            if (Evening(now) != themeEvening && (settings.Mode == "schedule" || settings.Opt("evening.skin", "").Length > 0)) { ApplyTheme(); Render(true); }
            if (minute != shownMinute)
            {
                if (minute % 5 == 0) ReadBible();
                Render();
                if (!UsesFiles && settings.Opt("weather.town", "").Length > 0 && DateTime.Now - weatherAt > TimeSpan.FromMinutes(60))
                    RefreshWeather(false).ContinueWith(t => dispatcher.BeginInvoke(new Action(() => Render(true))));
            }
            CheckReminders(now);
            CheckNags(now);
            if (settings.HasGoogle && !UsesFiles && (DateTime.Now >= googleSoon || DateTime.Now - googleAt > TimeSpan.FromMinutes(5))) { var g = SyncGoogle(); }
            if (DateTime.Now >= nextSync) { var ignored = Sync(); }
        }

        // "nag" items: from their time (or 6 PM for a day-only item) a balloon every 10 minutes until ticked.
        readonly Dictionary<string, DateTime> nagged = new Dictionary<string, DateTime>();

        void CheckNags(DateTime now)
        {
            if (DateTime.Now < remindersPausedUntil) return;
            foreach (DueItem i in tasks.Items.Where(x => x.Nag && !x.Done && x.Due.HasValue))
            {
                DateTime from = i.DateOnly ? i.Due.Value.Date.AddHours(18) : i.Due.Value.AddMinutes(-30);
                if (now < from || i.Due.Value.Date < now.Date.AddDays(-1)) continue;
                DateTime last;
                if (nagged.TryGetValue(i.Key, out last) && now - last < TimeSpan.FromMinutes(10)) continue;
                nagged[i.Key] = now;
                tray.ShowBalloonTip(10000, Clip("Still to do: " + i.Title, 63), i.DateOnly ? "Tick it off in Dayline to stop these reminders." : "Due " + Fmt.Time(i.Due.Value) + ". Tick it off to stop these reminders.", Forms.ToolTipIcon.None);
                Program.Trace("nag: " + i.Title);
            }
        }

        void CheckReminders(DateTime now)
        {
            RefreshEvents(now);
            List<CalEvent> due = DayPlan.DueReminders(now, settings.ReminderMinutes, today.Concat(tomorrow), announced);
            if (due.Count == 0) return;
            foreach (CalEvent e in due) announced.Add(e.Key);
            if (DateTime.Now < remindersPausedUntil) return;
            if (pauseItem != null && pauseItem.Checked) pauseItem.Checked = false;     // the hour is up

            string title, text;
            if (due.Count == 1)
            {
                CalEvent e = due[0];
                title = e.Title;
                text = "In " + Fmt.Span(e.Start - now) + " · " + Fmt.Range(e.Start, e.End);
                if (e.Location.Length > 0 && !e.Location.StartsWith("http", StringComparison.OrdinalIgnoreCase)) text += "\n" + e.Location;
                List<string> needs = Needs.Extract(e.Notes);
                if (needs.Count > 0) text += "\nBring: " + string.Join(", ", needs);
            }
            else
            {
                title = due.Count + " events coming up";
                text = string.Join("\n", due.Select(e => Fmt.Time(e.Start) + "  " + e.Title));
            }
            tray.ShowBalloonTip(10000, Clip(title, 63), Clip(text, 255), Forms.ToolTipIcon.None);
            Program.Trace("reminder: " + title);
        }

        static string Clip(string s, int max)
        {
            return s.Length > max ? s.Substring(0, max - 1) + "…" : s;
        }

        void SyncSoon()
        {
            dispatcher.BeginInvoke(new Action(() => nextSync = DateTime.Now.AddSeconds(8)));
        }

        async Task Sync()
        {
            if (syncing || setupOpen || (sources.Count == 0 && !settings.HasCanvas)) return;
            syncing = true;
            Render();
            await Task.WhenAll(sources.ToList().Select(SyncOne).Concat(new[] { SyncCanvas() }));
            ReadLyceum();
            ReadBible();
            await RefreshWeather(false);
            AnnounceFeedback();
            openToday = OpenToday(clock());
            syncing = false;

            // Back off gently while offline instead of hammering the feed.
            failures = sources.Any(s => s.Error != null) ? failures + 1 : 0;
            TimeSpan wait = failures == 0 ? SyncEvery : failures == 1 ? TimeSpan.FromMinutes(2) : failures == 2 ? TimeSpan.FromMinutes(5) : SyncEvery;
            nextSync = DateTime.Now + wait;
            eventsFor = DateTime.MinValue;
            Render();
        }

        async Task SyncOne(Source s)
        {
            try
            {
                s.Calendar = await Feed.Load(s.Link, s.Index, !UsesFiles);
                s.Synced = DateTime.Now;
                s.Error = null;
            }
            catch (FeedException ex) { s.Error = ex.Message; }
            catch (IOException) { s.Error = "Couldn't read that calendar."; }
            catch (UnauthorizedAccessException) { s.Error = "Couldn't read that calendar."; }
        }

        async Task SyncCanvas()
        {
            if (!settings.HasCanvas || UsesFiles) { canvasDue = new List<DueItem>(); canvasError = null; return; }
            try
            {
                if (courses.Count == 0) courses = await CanvasLms.Courses(settings.CanvasSite, settings.CanvasToken);
                canvasDue = await CanvasLms.Upcoming(settings.CanvasSite, settings.CanvasToken, courses, clock());
                canvasError = null;
            }
            catch (CanvasException ex) { canvasError = ex.Message; }
            catch (ArgumentException) { canvasError = "Canvas sent something Dayline couldn't read."; }
            catch (InvalidOperationException) { canvasError = "Canvas sent something Dayline couldn't read."; }
        }

        // The tray's "Keep above other windows" sets every widget at once.
        bool quietMenu;

        void SetAllLayers(string layer)
        {
            foreach (string id in WidgetKinds.All) settings.SetOpt("layer." + id, layer);
            settings.Save();
            ApplyDesktopRules();
        }

        // Pushes the desktop settings out to every widget window (and the app, for screen sharing).
        void ApplyDesktopRules()
        {
            WidgetWindow.ClickThrough = settings.Flag("clickthrough", false);
            WidgetWindow.HideForFullscreen = settings.Flag("hidefullscreen", true);
            WidgetWindow.HideFromCapture = settings.Flag("hidecapture", false);
            WidgetWindow.SnapOn = settings.Flag("snap", true);
            FocusClock.PauseWhenIdle = settings.Flag("idlepause", true);
            if (window != null) { window.Layer = settings.LayerFor(WidgetKinds.Calendar); window.ApplyLayer(); window.ApplyCapture(); }
            foreach (var kv in minis) { kv.Value.Layer = settings.LayerFor(kv.Key); kv.Value.ApplyLayer(); kv.Value.ApplyCapture(); }
            if (app != null) WidgetWindow.ExcludeFromCapture(app, WidgetWindow.HideFromCapture);
            if (onTopItem != null) { quietMenu = true; onTopItem.Checked = WidgetKinds.All.All(w => settings.LayerFor(w) == "top"); quietMenu = false; }
        }

        void OptionChanged(string key, string value)
        {
            settings.SetOpt(key, value);
            if (key.StartsWith("layer.", StringComparison.Ordinal)) settings.OnTop = WidgetKinds.All.All(w => settings.LayerFor(w) == "top");
            settings.Save();
            ApplyDesktopRules();
            if (key.StartsWith("evening.", StringComparison.Ordinal)) ApplyTheme();
            if (key == "weather.unit") { var ignored = RefreshWeather(true).ContinueWith(t => dispatcher.BeginInvoke(new Action(() => Render(true)))); }
            Render(true);
        }

        // Ticking in Dayline: saved here, and for Canvas items also marked done in Canvas's planner.
        void Tick(DueItem item, bool done)
        {
            tasks.SetDone(item, done, clock());
            TasksChanged();
            if (item.Source == "Canvas") PushToCanvas(item, done);
            if (item.Source == BibleToolkit.Source && bibleFolder != null)
            {
                try { BibleToolkit.WriteBack(bibleFolder, tasks.DoneElsewhere, clock()); }
                catch (IOException ex) { bibleError = "Couldn't tell the Bible toolkit what you ticked: " + ex.Message; Render(true); }
                catch (UnauthorizedAccessException) { bibleError = "Dayline isn't allowed to write to the Bible toolkit's folder."; Render(true); }
            }
        }

        async void PushToCanvas(DueItem item, bool done)
        {
            if (!settings.HasCanvas || UsesFiles) return;
            try
            {
                item.OverrideId = await CanvasLms.MarkComplete(settings.CanvasSite, settings.CanvasToken, item, done);
                Program.Trace("canvas planner: " + item.Key + (done ? " done" : " not done"));
            }
            catch (CanvasException ex) { canvasError = ex.Message; Render(); }
        }

        // New feedback from a professor: a tray note once, and a line on the widget until it's opened.
        void AnnounceFeedback()
        {
            var seen = new HashSet<string>(tasks.Get("feedback.seen").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
            List<DueItem> fresh = canvasDue.Where(i => i.Has("feedback") && !seen.Contains(i.Key)).ToList();
            if (fresh.Count == 0) return;
            bool first = tasks.Get("feedback.init").Length == 0;     // the first sync only learns what's already there
            foreach (DueItem i in fresh) seen.Add(i.Key);
            tasks.Set("feedback.seen", string.Join("|", seen.Reverse().Take(200)));
            tasks.Set("feedback.init", "1");
            if (!first)
            {
                var unread = new List<string>(tasks.Get("feedback.unread").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
                unread.AddRange(fresh.Select(i => i.Key));
                tasks.Set("feedback.unread", string.Join("|", unread.Distinct()));
                if (tray != null) tray.ShowBalloonTip(10000, Clip("Feedback on " + fresh[0].Title, 63),
                    Clip(fresh.Count == 1 ? fresh[0].Course + ". Open Dayline to read it in Canvas." : (fresh.Count - 1) + " more items have new feedback too.", 255), Forms.ToolTipIcon.None);
            }
            TasksChanged();
        }

        void MarkFeedbackRead(DueItem item)
        {
            tasks.Set("feedback.unread", string.Join("|", tasks.Get("feedback.unread").Split('|').Where(k => k.Length > 0 && k != item.Key)));
            TasksChanged();
        }

        List<DueItem> UnreadFeedback()
        {
            var keys = new HashSet<string>(tasks.Get("feedback.unread").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries));
            return canvasDue.Where(i => keys.Contains(i.Key) && i.Url != null).ToList();
        }

        // Lyceum's sync files are local, so reading them is quick and needs no network.
        List<LyceumDeck> lyceumDecks = new List<LyceumDeck>();

        void ReadLyceum()
        {
            if (settings.LyceumFolder == "off") { lyceumDue = new List<DueItem>(); lyceumDecks = new List<LyceumDeck>(); return; }
            string folder = settings.LyceumFolder.Length > 0 ? settings.LyceumFolder : Lyceum.FindFolder();
            try { lyceumDue = Lyceum.Read(folder, clock()); lyceumDecks = Lyceum.Decks(folder, clock()); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        DayExtras Extras(DateTime now)
        {
            var all = tasks.Items.Concat(tasks.Overlay(Outside)).Where(i => !TaskList.IsParked(i)).ToList();
            List<DueItem> tonight = DueList.Tonight(all, now);
            string hk = tasks.HighlightKey(now);
            TimeSpan ends;
            string endText = settings.Opt("dayends", "22:00");
            if (endText == "24:00") ends = TimeSpan.FromHours(24);
            else if (!TimeSpan.TryParse(endText, CultureInfo.InvariantCulture, out ends)) ends = TimeSpan.FromHours(22);
            FitCheck fit = FitCheck.For(all, TodayWithBlocks(now), now, ends);
            // Finals mode keeps only school work; a rest day keeps only life things and drops the fit check.
            bool finals = settings.Flag("finals", false);
            bool rest = settings.Opt("restday", "none") == now.DayOfWeek.ToString();
            string filter = finals ? "school" : rest ? "life" : settings.DueFilter;
            if (rest) fit = new FitCheck();
            return new DayExtras
            {
                Highlight = hk == null ? null : all.FirstOrDefault(i => i.Key == hk),
                Habits = finals ? new List<Habit>() : tasks.Habits.Where(h => h.ShowsNow(now) && h.DueToday(now)).ToList(),
                HeadsUp = HeadsUp.For(TodayWithBlocks(now), now),
                Weather = settings.Opt("weather.town", "").Length > 0 ? Weather.Line(weatherHours, TodayWithBlocks(now), now) : null,
                FitNote = fit.Note(),
                FitOver = fit.Over,
                Due = DueList.Upcoming(all.Where(i => DueList.Shows(filter, i) && !tonight.Contains(i)), now, 7),
                Tonight = tonight.Where(i => DueList.Shows(rest ? "life" : "all", i)).ToList(),
                Feedback = UnreadFeedback(),
                Filter = filter,
                Gaps = Gaps.Find(TodayWithBlocks(now), now, 30),
                TravelMinutes = settings.TravelMinutes,
                Problem = canvasError
            };
        }

        // Any stretch of days, for the week and month views: every calendar plus planned blocks.
        List<CalEvent> EventsBetween(DateTime from, DateTime to)
        {
            List<IcsCalendar> calendars = sources.Select(s => s.Calendar).Where(c => c != null).ToList();
            return DayPlan.Merge(calendars, from, to)
                .Concat(tasks.Blocks.Where(b => b.End > from && b.Start < to).Select(b => b.ToEvent()))
                .OrderBy(e => e.Start).ToList();
        }

        // The calendar's events plus the blocks planned into today's free time.
        List<CalEvent> TodayWithBlocks(DateTime now)
        {
            return today.Concat(tasks.BlocksOn(now.Date).Select(b => b.ToEvent())).OrderBy(e => e.Start).ToList();
        }

        void FillGap(Gap gap, GapIdea idea)
        {
            DateTime now = clock();
            PlanBlock block = FreeTime.Plan(gap, idea, now);
            tasks.Blocks.Add(block);
            TasksChanged();
            if (idea.Kind == "focus" && block.Start <= now.AddMinutes(5)) SetWidget(WidgetKinds.Focus, true);
        }

        void RemoveBlock(string key)
        {
            tasks.Blocks.RemoveAll(b => b.Key == key);
            TasksChanged();
        }

        int openToday = -1;

        int OpenToday(DateTime now)
        {
            return tasks.Items.Concat(tasks.Overlay(Outside)).Count(i => DueList.ForToday(i, now) && !TaskList.IsParked(i));
        }

        void TasksChanged()
        {
            TaskFile.Save(tasks);
            if (settings.HasGoogle && googleSoon == DateTime.MaxValue) googleSoon = DateTime.Now.AddSeconds(15);
            DateTime now = clock();
            int open = OpenToday(now);
            if (openToday > 0 && open == 0 && tasks.DoneLog.Any(d => d.At.Date == now.Date)) view.Celebrate();
            openToday = open;
            Render(true);
        }

        void RefreshEvents(DateTime now)
        {
            if (eventsFor == now.Date) return;
            List<IcsCalendar> calendars = sources.Select(s => s.Calendar).ToList();
            today = DayPlan.Merge(calendars, now.Date, now.Date.AddDays(1));
            tomorrow = DayPlan.Merge(calendars, now.Date.AddDays(1), now.Date.AddDays(2));
            eventsFor = now.Date;
        }

        DateTime ShownDay()
        {
            return clock().Date.AddDays(dayOffset);
        }

        // A background refresh waits while someone is typing; their own actions always redraw.
        void Render(bool force = false)
        {
            if (setupOpen || (!force && view.IsEditing)) return;
            DateTime now = clock();
            shownMinute = now.Ticks / TimeSpan.TicksPerMinute;
            RefreshEvents(now);

            DayPlan todayPlan = DayPlan.Build(now, TodayWithBlocks(now), tomorrow);
            DayPlan shown = todayPlan;
            if (dayOffset != 0)
            {
                DateTime day = ShownDay();
                shown = DayPlan.BuildOther(now, day, DayPlan.Merge(sources.Select(s => s.Calendar), day, day.AddDays(1)));
            }

            string text, detail;
            bool warn;
            DescribeSync(out text, out detail, out warn);
            bool loaded = sources.Any(s => s.Calendar != null);
            DayExtras extras = Extras(now);
            if (settings.Compact) view.ShowCompact(todayPlan, extras, text, detail, warn, loaded);
            else view.ShowDay(shown, checklist.For(shown.Day, now.Date, shown.Upcoming()), extras, text, detail, warn, loaded);
            UpdateTrayTip(todayPlan);
            UpdateMinis(todayPlan, extras, now);
            syncWarn = warn;
            UpdateApp(todayPlan, extras, now, text, loaded);
        }

        void SetCompact(bool compact)
        {
            if (settings.Compact == compact) return;
            settings.Compact = compact;
            settings.Save();
            compactItem.Checked = compact;
            dayOffset = 0;      // the compact card is always about today
            Render(true);
        }

        void ChecklistChanged()
        {
            ChecklistFile.Save(checklist);
            Render(true);
        }

        bool syncWarn;

        void DescribeSync(out string text, out string detail, out bool warn)
        {
            detail = null;
            warn = false;
            if (syncing)
            {
                text = "Syncing…";
                return;
            }
            DateTime[] times = sources.Where(s => s.Synced.HasValue).Select(s => s.Synced.Value).ToArray();
            string age = times.Length > 0 ? Fmt.Ago(times.Max(), DateTime.Now) : null;
            // Everything that feeds Dayline, by name, with what went wrong.
            var problems = new List<Tuple<string, string>>();
            List<Source> bad = sources.Where(s => s.Error != null).ToList();
            if (bad.Count > 0) problems.Add(Tuple.Create(bad.Count == 1 ? "A calendar" : bad.Count + " calendars", bad[0].Error));
            if (canvasError != null) problems.Add(Tuple.Create("Canvas", canvasError));
            if (googleFailed) problems.Add(Tuple.Create("Google Tasks", googleStatus));
            if (bibleError != null) problems.Add(Tuple.Create("The Bible toolkit", bibleError));
            if (problems.Count == 0)
            {
                text = age != null ? "Synced " + age : "Waiting to sync";
                return;
            }
            warn = true;
            detail = string.Join("\n", problems.Select(p => p.Item1 + ": " + p.Item2));
            if (bad.Count > 0 && bad.Count == sources.Count) text = age != null ? "Can't sync · updated " + age : "Can't sync";
            else text = problems.Count == 1 ? problems[0].Item1 + (problems[0].Item1.EndsWith("calendars", StringComparison.Ordinal) ? " didn't sync" : " didn't sync") : problems.Count + " things didn't sync";
        }

        void UpdateTrayTip(DayPlan plan)
        {
            if (tray == null) return;
            CalEvent live = plan.Current.FirstOrDefault();
            string tip = live != null ? "Now: " + live.Title
                : plan.Next != null ? Fmt.Time(plan.Next.Start) + ": " + plan.Next.Title
                : "Dayline";
            tray.Text = Clip(tip, 63);
        }

        // Settings live on the app's Settings page; the first run opens straight to it.
        void OpenSetup()
        {
            ShowApp(AppWindow.Page.Settings);
        }

        void CloseSetup()
        {
            setupOpen = false;
            ApplyTheme();
            Render(true);
        }

        UIElement MakeConnections()
        {
            bool firstRun = sources.Count == 0 && !settings.HasCanvas;
            return new SetupPanel(settings, firstRun || Autostart.IsEnabled, firstRun, SaveSetup, () => ShowApp(AppWindow.Page.Today),
                () => OpenLink(SettingsPage), PreviewOpacity, Lyceum.FindFolder());
        }

        void BuildApp()
        {
            app = new AppWindow();
            app.TaskAdded = text => { tasks.Add(text, clock()); TasksChanged(); };
            app.TaskEdit = change => { change(tasks); TasksChanged(); };
            app.GapFilled = FillGap;
            app.BlockRemoved = RemoveBlock;
            app.DueToggled = Tick;
            app.OptionChanged = OptionChanged;
            app.SourceInitialized += (s, e) => WidgetWindow.ExcludeFromCapture(app, WidgetWindow.HideFromCapture);
            app.TaskRemoved = item => { tasks.Items.RemoveAll(i => i.Key == item.Key); TasksChanged(); };
            app.LinkOpened = OpenLink;
            app.SyncClicked = () => { var ignored = Sync(); };
            app.WidgetToggled = SetWidget;
            app.SkinPicked = name => { settings.Skin = name; settings.Save(); ApplyTheme(); Render(true); };
            app.ModePicked = mode => { settings.Mode = mode; settings.Save(); ApplyTheme(); Render(true); };
            app.MakeConnections = MakeConnections;
            app.Focus = focus;
            app.LayoutPicked = l => { settings.Layout = l; settings.Save(); Render(true); if (l == "launcher") app.ShowLauncher(); };
            app.NoteSaved = (course, text) => { tasks.SetNote(course, text); TaskFile.Save(tasks); };
            app.CalendarLinkAdded = AddCalendarLink;
            app.WeatherTownSet = SetWeatherTown;
            app.GoogleConnect = ConnectGoogle;
            app.GoogleSyncNow = () => { var ignored = SyncGoogle(); };
            app.GoogleDisconnect = () =>
            {
                settings.GoogleClientId = settings.GoogleSecret = settings.GoogleRefresh = "";
                settings.Save();
                googleStatus = null;
                Render(true);
            };
            app.CanvasConnect = ConnectCanvas;
            app.BibleChosen = on => { settings.SetOpt("bible.folder", on ? "" : "off"); settings.Save(); ReadBible(); Render(true); };
            app.LyceumChosen = on => { settings.LyceumFolder = on ? "" : "off"; settings.Save(); ReadLyceum(); Render(true); };
            app.GoogleHelp = () => OpenLink(SettingsPage);
            app.WelcomeFinished = () => { settings.Welcomed = true; settings.Save(); Render(true); ShowApp(AppWindow.Page.Today); var ignored = Sync(); };
            // Closing the window keeps Dayline running in the tray with its widgets.
            app.Closing += (s, e) =>
            {
                if (quitting) return;
                e.Cancel = true;
                app.Hide();
            };
        }

        // From the jump list or a second launch: "add", "today", "week", "focus", or null to just show the app.
        public void Run(string command)
        {
            switch (command)
            {
                case "add": OpenQuickAdd(); break;
                case "week": ShowApp(AppWindow.Page.Week); break;
                case "focus": StartFocus(); break;
                default: ShowApp(AppWindow.Page.Today); break;
            }
        }

        void BuildJumpList()
        {
            if (UsesFiles) return;
            var list = new JumpList { ShowFrequentCategory = false, ShowRecentCategory = false };
            foreach (var t in new[] { Tuple.Create("Add a task", "add"), Tuple.Create("Today", "today"), Tuple.Create("This week", "week"), Tuple.Create("Start focus timer", "focus") })
                list.JumpItems.Add(new JumpTask { Title = t.Item1, Arguments = "--do " + t.Item2, Description = t.Item1, IconResourcePath = Assembly.GetExecutingAssembly().Location });
            try { JumpList.SetJumpList(Application.Current, list); list.Apply(); }
            catch (InvalidOperationException) { }
        }

        TrayAdd trayAdd;

        void OpenQuickAdd()
        {
            if (trayAdd == null)
            {
                trayAdd = new TrayAdd { Clock = clock };
                trayAdd.Added = text => { tasks.Add(text, clock()); TasksChanged(); Program.Trace("tray add: " + text); };
                trayAdd.OpenApp = () => ShowApp(AppWindow.Page.Today);
            }
            trayAdd.SetLists(tasks.AllLists());
            trayAdd.Open();
        }

        void StartFocus()
        {
            if (!focus.Running) focus.Start("");
            SetWidget(WidgetKinds.Focus, true);
        }

        // The taskbar button fills while a focus round runs, and goes yellow when it's paused mid-round.
        void ShowTaskbarProgress()
        {
            if (app == null) return;
            if (app.TaskbarItemInfo == null) app.TaskbarItemInfo = new TaskbarItemInfo();
            TaskbarItemInfo info = app.TaskbarItemInfo;
            double done = focus.Total.TotalSeconds > 0 ? 1 - focus.Left.TotalSeconds / focus.Total.TotalSeconds : 0;
            TaskbarItemProgressState state = focus.Running ? TaskbarItemProgressState.Normal : !focus.Fresh ? TaskbarItemProgressState.Paused : TaskbarItemProgressState.None;
            if (info.ProgressState != state) info.ProgressState = state;
            if (state != TaskbarItemProgressState.None && Math.Abs(info.ProgressValue - done) > 0.001) info.ProgressValue = done;
        }

        public void ShowApp(AppWindow.Page page)
        {
            app.Show(page);
            app.ShowLauncher();
            if (!app.IsVisible) app.Show();
            if (app.WindowState == WindowState.Minimized) app.WindowState = WindowState.Normal;
            app.Activate();
        }

        void UpdateApp(DayPlan plan, DayExtras extras, DateTime now, string syncText, bool loaded)
        {
            if (app == null) return;
            var all = tasks.Items.Concat(tasks.Overlay(Outside)).ToList();
            var options = new Dictionary<string, string>(settings.Options);
            foreach (string w in WidgetKinds.All) options["layer." + w] = settings.LayerFor(w);
            app.Update(new AppState
            {
                Options = options,
                Habits = tasks.Habits.ToList(),
                Book = tasks,
                GoogleConnected = settings.HasGoogle,
                GoogleStatus = googleStatus,
                Today = plan,
                TodayEvents = TodayWithBlocks(now),
                Extras = extras,
                Month = DueList.Upcoming(all.Where(i => !TaskList.IsParked(i)), now, 30),
                Tasks = tasks.Items.ToList(),
                Lists = tasks.AllLists(),
                Now = now,
                Courses = courses,
                Canvas = canvasDue,
                Lyceum = lyceumDue,
                CanvasConnected = settings.HasCanvas,
                CanvasError = canvasError,
                LyceumFolder = settings.LyceumFolder == "off" ? null : (settings.LyceumFolder.Length > 0 ? settings.LyceumFolder : Lyceum.FindFolderCached()),
                SyncText = syncText,
                SyncWarn = syncWarn,
                BibleOn = settings.Opt("bible.folder", "") != "off",
                BibleFolder = bibleFolder,
                BibleError = bibleError,
                BibleCount = bible.Items.Count(i => !i.Done),
                BibleToday = bible.Today,
                Loaded = loaded,
                OpenWidgets = new HashSet<string>(settings.Widgets),
                Skin = settings.Skin,
                Mode = settings.Mode,
                Events = EventsBetween,
                Decks = lyceumDecks,
                Notes = new Dictionary<string, string>(tasks.Notes, StringComparer.OrdinalIgnoreCase),
                TravelMinutes = settings.TravelMinutes,
                CalendarCount = settings.Urls.Count,
                LyceumFound = Lyceum.FindFolderCached(),
                LyceumOff = settings.LyceumFolder == "off",
                Layout = settings.Layout,
                Welcomed = settings.Welcomed
            });
        }

        // ---------------------------------------------------------------- desktop widgets

        void SetWidget(string id, bool open)
        {
            settings.Widgets.Remove(id);
            if (open) settings.Widgets.Add(id);
            settings.Save();
            if (id == WidgetKinds.Calendar)
            {
                if (open && window == null) CreateWindow();
                else if (!open && window != null)
                {
                    WidgetWindow w = window;
                    window = null;
                    w.Close();
                }
            }
            else if (open) OpenMini(id);
            else CloseMini(id);
            Render(true);
        }

        void OpenMini(string id)
        {
            if (minis.ContainsKey(id)) return;
            MiniCard card;
            switch (id)
            {
                case WidgetKinds.Due:
                    dueWidget = new DueWidget();
                    dueWidget.Toggled = Tick;
                    card = dueWidget;
                    break;
                case WidgetKinds.Countdown:
                    card = countdownWidget = new CountdownWidget();
                    break;
                case WidgetKinds.Focus:
                    focusWidget = new FocusWidget(focus);
                    card = focusWidget;
                    break;
                default: return;
            }
            card.Closed = () => SetWidget(id, false);
            var w = new WidgetWindow(card, false) { Layer = settings.LayerFor(id) };
            Point place;
            if (settings.WidgetPlaces.TryGetValue(id, out place)) { w.Left = place.X; w.Top = place.Y; }
            else
            {
                Rect area = SystemParameters.WorkArea;
                w.Left = area.Right - card.Width - (window != null ? WidgetView.CardWidth + 8 : 0) + WidgetView.ShadowPad - 16;
                w.Top = area.Top - WidgetView.ShadowPad + 16 + 40 * minis.Count;
            }
            w.PositionChanged = () => { settings.WidgetPlaces[id] = new Point(w.Left, w.Top); settings.Save(); };
            card.MouseRightButtonUp += (s, e) => { menu.Show(Forms.Cursor.Position); e.Handled = true; };
            minis[id] = w;
            w.Show();
            w.ApplyLayer();
        }

        void CloseMini(string id)
        {
            WidgetWindow w;
            if (!minis.TryGetValue(id, out w)) return;
            minis.Remove(id);
            if (id == WidgetKinds.Due) dueWidget = null;
            if (id == WidgetKinds.Countdown) countdownWidget = null;
            if (id == WidgetKinds.Focus) focusWidget = null;
            w.Close();
        }

        void UpdateMinis(DayPlan plan, DayExtras extras, DateTime now)
        {
            if (dueWidget != null) dueWidget.Show(extras.Due.Where(d => d.Kind != "review").ToList(), now);
            if (countdownWidget != null)
            {
                var all = tasks.Items.Concat(tasks.Overlay(Outside)).Where(d => !d.Done).ToList();
                countdownWidget.Show(all, now);
            }
            if (focusWidget != null)
            {
                CalEvent on = plan.Current.FirstOrDefault(e => !e.Free);
                DueItem first = extras.Due.FirstOrDefault(d => d.Kind != "review");
                focusWidget.SetContext(on != null ? on.Title : first != null ? first.Title : "");
                focusWidget.Restyle();
            }
        }

        void PreviewOpacity(double value)
        {
            Theme.Apply(Theme.IsDark, value);
        }

        // Returns what went wrong, or null once everything is saved and the day view is back.
        // First run: add one calendar link at a time.
        async Task<string> AddCalendarLink(string text)
        {
            string reason;
            string link = Feed.Normalize(text, out reason);
            if (link == null) return reason;
            if (settings.Urls.Contains(link)) return null;
            IcsCalendar cal;
            try { cal = await Feed.Load(link, settings.Urls.Count, true); }
            catch (FeedException ex) { return ex.Message; }
            settings.Urls.Add(link);
            settings.Save();
            SetSources(settings.Urls);
            sources[sources.Count - 1].Calendar = cal;
            sources[sources.Count - 1].Synced = DateTime.Now;
            failures = 0;
            Render(true);
            var ignored = Sync();
            return null;
        }

        async Task<string> ConnectCanvas(string siteText, string token)
        {
            string reason;
            string site = CanvasLms.NormalizeSite(siteText, out reason);
            if (site == null) return "Canvas: " + reason;
            if (token.Length == 0) return "Canvas: paste an access token too.";
            List<CanvasCourse> found;
            try { found = await CanvasLms.Courses(site, token); }
            catch (CanvasException ex) { return "Canvas: " + ex.Message; }
            catch (ArgumentException) { return "Canvas: that address didn't answer like Canvas."; }
            catch (InvalidOperationException) { return "Canvas: that address didn't answer like Canvas."; }
            settings.CanvasSite = site;
            settings.CanvasToken = token;
            settings.Save();
            courses = found;
            nextSync = DateTime.Now.AddSeconds(2);
            Render(true);
            var ignored = Sync();
            return null;
        }

        async Task<string> SaveSetup(SetupResult result)
        {
            var links = new List<string>();
            string[] lines = result.LinkText.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
            for (int i = 0; i < lines.Length; i++)
            {
                string reason;
                string link = Feed.Normalize(lines[i], out reason);
                if (link == null) return Which(i, lines.Length) + reason;
                if (!links.Contains(link)) links.Add(link);
            }
            string site = "", token = (result.CanvasToken ?? "").Trim();
            if ((result.CanvasSite ?? "").Trim().Length > 0 || token.Length > 0)
            {
                string reason;
                site = CanvasLms.NormalizeSite(result.CanvasSite, out reason);
                if (site == null) return "Canvas: " + reason;
                if (token.Length == 0) return "Canvas: paste an access token too.";
            }
            if (links.Count == 0 && site.Length == 0) return "Paste at least one calendar link, or connect Canvas.";

            List<CanvasCourse> found = courses;
            if (site.Length > 0 && (site != settings.CanvasSite || token != settings.CanvasToken || courses.Count == 0))
            {
                try { found = await CanvasLms.Courses(site, token); }
                catch (CanvasException ex) { return "Canvas: " + ex.Message; }
                catch (ArgumentException) { return "Canvas: that address didn't answer like Canvas."; }
                catch (InvalidOperationException) { return "Canvas: that address didn't answer like Canvas."; }
            }

            Task<IcsCalendar>[] loads = links.Select((link, i) => Feed.Load(link, i, true)).ToArray();
            for (int i = 0; i < loads.Length; i++)
            {
                try { await loads[i]; }
                catch (FeedException ex) { return Which(i, loads.Length) + ex.Message; }
            }

            try
            {
                if (result.Autostart) Autostart.Enable();
                else Autostart.Disable();
            }
            catch (Exception ex)
            {
                if (ex is OutOfMemoryException) throw;
                return "Couldn't set up Start with Windows: " + ex.Message;
            }

            settings.Urls = links;
            settings.OnTop = result.OnTop;
            settings.Opacity = result.Opacity;
            settings.ReminderMinutes = result.ReminderMinutes;
            settings.CanvasSite = site;
            settings.CanvasToken = site.Length > 0 ? token : "";
            settings.LyceumFolder = result.LyceumFolder ?? "";
            settings.TravelMinutes = result.TravelMinutes;
            settings.Save();
            courses = site.Length > 0 ? found : new List<CanvasCourse>();
            FeedCache.Prune(links);

            SetSources(links);
            for (int i = 0; i < sources.Count; i++)
            {
                sources[i].Calendar = loads[i].Result;
                sources[i].Synced = DateTime.Now;
            }
            failures = 0;
            nextSync = DateTime.Now.AddSeconds(2);      // pull Canvas and Lyceum right away
            onTopItem.Checked = settings.OnTop;
            SetAllLayers(settings.OnTop ? "top" : "desktop");
            CloseSetup();
            ShowApp(AppWindow.Page.Today);
            return null;
        }

        static string Which(int index, int count)
        {
            return count > 1 ? "Calendar " + (index + 1) + ": " : "";
        }

        void OpenCalendar()
        {
            DateTime d = ShownDay();
            OpenLink(string.Format(CultureInfo.InvariantCulture, "https://calendar.google.com/calendar/u/0/r/day/{0}/{1}/{2}", d.Year, d.Month, d.Day));
        }

        void OpenLink(string url)
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }

        public void Peek()
        {
            if (window != null) window.Peek();
            else ShowApp(AppWindow.Page.Today);
        }

        void ApplyTheme()
        {
            string mode = options.Theme ?? settings.Mode;
            bool evening = Evening(clock());
            bool dark = mode == "dark" || (mode == "schedule" ? evening : mode != "light" && Theme.SystemIsDark());
            string skin = options.Skin ?? settings.Skin;
            string eveningSkin = settings.Opt("evening.skin", "");
            if (options.Skin == null && evening && eveningSkin.Length > 0) skin = eveningSkin;
            Theme.Apply(Skin.Find(skin), dark, settings.Opacity);
            themeEvening = evening;
            if (app != null) app.ApplyTitleBar();
            if (menu != null) StyleMenu();
        }

        bool themeEvening;
        List<Weather.Hour> weatherHours;
        DateTime weatherAt = DateTime.MinValue;
        bool weatherBusy;

        // Hourly at most; the forecast covers today and tomorrow.
        async Task RefreshWeather(bool force)
        {
            double lat, lon;
            if (settings.Opt("weather.town", "").Length == 0) { weatherHours = null; return; }
            if (!force && (weatherBusy || DateTime.Now - weatherAt < TimeSpan.FromMinutes(55))) return;
            if (!double.TryParse(settings.Opt("weather.lat", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out lat)
                || !double.TryParse(settings.Opt("weather.lon", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out lon)) return;
            weatherBusy = true;
            try
            {
                weatherHours = await Weather.Forecast(lat, lon, settings.Opt("weather.unit", "F") == "F");
                weatherAt = DateTime.Now;
            }
            catch (Exception ex) { Program.Trace("weather: " + ex.Message); weatherAt = DateTime.Now.AddMinutes(-45); }    // try again in 10 minutes
            finally { weatherBusy = false; }
        }

        string googleStatus;
        bool googleBusy;
        DateTime googleAt = DateTime.MinValue, googleSoon = DateTime.MaxValue;

        async Task<string> ConnectGoogle(string clientId, string secret)
        {
            try
            {
                string refresh = await GoogleTasks.SignIn(clientId, secret, OpenLink);
                settings.GoogleClientId = clientId;
                settings.GoogleSecret = secret;
                settings.GoogleRefresh = refresh;
                settings.Save();
                await SyncGoogle();
                return null;
            }
            catch (GoogleTasks.GoogleException ex) { return ex.Message; }
            catch (Exception ex) { Program.Trace("google connect: " + ex); return "Couldn't reach Google. Check the internet connection and try again."; }
        }

        // Every 5 minutes, and 15 seconds after you change something here.
        async Task SyncGoogle()
        {
            if (!settings.HasGoogle || googleBusy) return;
            googleBusy = true;
            googleSoon = DateTime.MaxValue;
            try
            {
                string result = await GoogleTasks.Sync(settings.GoogleClientId, settings.GoogleSecret, settings.GoogleRefresh, tasks, clock());
                TaskFile.Save(tasks);
                googleStatus = "Synced " + Fmt.Time(DateTime.Now) + ". " + result + ".";
                googleFailed = false;
                Program.Trace("google: " + result);
            }
            catch (GoogleTasks.GoogleException ex) { googleFailed = true; googleStatus = ex.Message.StartsWith("Google", StringComparison.Ordinal) ? ex.Message : "Google Tasks: " + ex.Message; }
            catch (Exception ex) { Program.Trace("google: " + ex.Message); googleFailed = true; googleStatus = "Google Tasks couldn't sync just now. Dayline will try again in a few minutes."; }
            finally { googleBusy = false; googleAt = DateTime.Now; }
            Render(true);
        }

        async Task<string> SetWeatherTown(string town)
        {
            if (town.Length == 0)
            {
                settings.SetOpt("weather.town", ""); settings.Save();
                weatherHours = null; Render(true);
                return null;
            }
            try
            {
                var place = await Weather.Find(town);
                if (place == null) return "Open-Meteo doesn't know “" + town + "”. Try the nearest bigger town.";
                settings.SetOpt("weather.town", place.Item1);
                settings.SetOpt("weather.lat", place.Item2.ToString("0.####", CultureInfo.InvariantCulture));
                settings.SetOpt("weather.lon", place.Item3.ToString("0.####", CultureInfo.InvariantCulture));
                settings.Save();
                await RefreshWeather(true);
                Render(true);
                return null;
            }
            catch (Exception ex)
            {
                Program.Trace("weather town: " + ex.Message);
                return "Couldn't reach Open-Meteo. Check the internet connection and try again.";
            }
        }

        // Evening for the theme schedule: from the chosen time (default 7 PM) until 6 AM.
        bool Evening(DateTime now)
        {
            TimeSpan from;
            if (!TimeSpan.TryParse(settings.Opt("evening.at", "19:00"), CultureInfo.InvariantCulture, out from)) from = TimeSpan.FromHours(19);
            return now.TimeOfDay >= from || now.TimeOfDay < TimeSpan.FromHours(6);
        }

        void OnThemeChanged()
        {
            ApplyTheme();
            Render(true);
        }

        Forms.ToolStripMenuItem pauseItem;
        DateTime remindersPausedUntil = DateTime.MinValue;

        void BuildTray()
        {
            menu = new Forms.ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
            menu.Items.Add(new Forms.ToolStripMenuItem("Open Dayline", null, (s, e) => ShowApp(AppWindow.Page.Today)) { Font = new Drawing.Font(Forms.SystemInformation.MenuFont, Drawing.FontStyle.Bold) });
            showItem = new Forms.ToolStripMenuItem("Bring widget to front", null, (s, e) => Peek());
            menu.Items.Add(showItem);
            menu.Items.Add("Add a task…", null, (s, e) => OpenQuickAdd());
            menu.Items.Add("Start focus timer", null, (s, e) => StartFocus());
            pauseItem = new Forms.ToolStripMenuItem("Pause reminders for an hour") { CheckOnClick = true };
            pauseItem.CheckedChanged += (s, e) => remindersPausedUntil = pauseItem.Checked ? DateTime.Now.AddHours(1) : DateTime.MinValue;
            menu.Items.Add(pauseItem);
            menu.Items.Add("Sync now", null, (s, e) => { var ignored = Sync(); });
            menu.Items.Add("Open Google Calendar", null, (s, e) => OpenCalendar());
            menu.Items.Add("Settings…", null, (s, e) => { OpenSetup(); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            compactItem = new Forms.ToolStripMenuItem("Compact view") { Checked = settings.Compact, CheckOnClick = true };
            compactItem.CheckedChanged += (s, e) => SetCompact(compactItem.Checked);
            menu.Items.Add(compactItem);
            onTopItem = new Forms.ToolStripMenuItem("Keep above other windows") { Checked = settings.OnTop, CheckOnClick = true };
            onTopItem.CheckedChanged += (s, e) =>
            {
                if (quietMenu) return;
                settings.OnTop = onTopItem.Checked;
                SetAllLayers(settings.OnTop ? "top" : "desktop");
            };
            menu.Items.Add(onTopItem);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quit Dayline", null, (s, e) => Quit());
            menu.Items.Insert(menu.Items.Count - 2, new Forms.ToolStripMenuItem("Widgets…", null, (s, e) => ShowApp(AppWindow.Page.Widgets)));
            menu.Opened += (s, e) => { if (window != null) window.MenuOpened(); };
            menu.Closed += (s, e) => { if (window != null) window.MenuClosed(); };
            StyleMenu();

            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Dayline.ico"))
            {
                tray = new Forms.NotifyIcon
                {
                    Icon = new Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
                    Text = "Dayline",
                    ContextMenuStrip = menu,
                    Visible = true
                };
            }
            tray.MouseClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) OpenQuickAdd(); };
            tray.MouseDoubleClick += (s, e) => { if (e.Button == Forms.MouseButtons.Left) { if (trayAdd != null) trayAdd.Hide(); ShowApp(AppWindow.Page.Today); } };
            tray.Text = "Dayline: click to add a task, double-click to open";
            tray.BalloonTipClicked += (s, e) => Peek();
            focus.Finished = msg => tray.ShowBalloonTip(8000, "Focus timer", msg, Forms.ToolTipIcon.None);
            focus.RoundDone = (minutes, label) => { Review.AddFocus(tasks, clock(), minutes); TaskFile.Save(tasks); };
        }

        void StyleMenu()
        {
            menu.Renderer = new Forms.ToolStripProfessionalRenderer(new MenuColors(Theme.IsDark));
            menu.ForeColor = Theme.IsDark ? Drawing.Color.FromArgb(244, 244, 242) : Drawing.Color.FromArgb(27, 28, 30);
        }

        void Quit()
        {
            quitting = true;
            tray.Visible = false;
            tray.Dispose();
            if (window != null) window.Close();
            foreach (WidgetWindow w in minis.Values.ToList()) w.Close();
            if (app != null) app.Close();
            Application.Current.Shutdown();
        }

        sealed class MenuColors : Forms.ProfessionalColorTable
        {
            readonly Drawing.Color back, hover, line, check;

            public MenuColors(bool dark)
            {
                back = dark ? Drawing.Color.FromArgb(32, 33, 36) : Drawing.Color.FromArgb(250, 250, 248);
                hover = dark ? Drawing.Color.FromArgb(58, 59, 63) : Drawing.Color.FromArgb(232, 232, 229);
                line = dark ? Drawing.Color.FromArgb(70, 71, 75) : Drawing.Color.FromArgb(214, 214, 211);
                check = dark ? Drawing.Color.FromArgb(120, 122, 128) : Drawing.Color.FromArgb(214, 214, 211);
            }

            public override Drawing.Color ToolStripDropDownBackground { get { return back; } }
            public override Drawing.Color ImageMarginGradientBegin { get { return back; } }
            public override Drawing.Color ImageMarginGradientMiddle { get { return back; } }
            public override Drawing.Color ImageMarginGradientEnd { get { return back; } }
            public override Drawing.Color MenuBorder { get { return line; } }
            public override Drawing.Color MenuItemBorder { get { return hover; } }
            public override Drawing.Color MenuItemSelected { get { return hover; } }
            public override Drawing.Color SeparatorDark { get { return line; } }
            public override Drawing.Color SeparatorLight { get { return back; } }
            public override Drawing.Color CheckBackground { get { return check; } }
            public override Drawing.Color CheckSelectedBackground { get { return check; } }
            public override Drawing.Color CheckPressedBackground { get { return check; } }
        }
    }
}
