using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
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
using Avalonia.Platform;
using Avalonia.Controls.ApplicationLifetimes;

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
                readonly HashSet<string> announced = new HashSet<string>();
        readonly TaskList tasks;
        List<DueItem> canvasDue = new List<DueItem>(), lyceumDue = new List<DueItem>();
        BibleToolkit.Feed bible = new BibleToolkit.Feed();
        string bibleFolder, bibleError;
        bool googleFailed;
        IEnumerable<DueItem> Outside { get { return canvasDue.Concat(lyceumDue).Concat(bible.Items); } }      // shared list items stay on the To-do page

        // ---------------------------------------------------------------- sharing through a synced folder

        List<SharePeer> sharePeers = new List<SharePeer>();
        List<DueItem> sharedDue = new List<DueItem>();
        string ShareFolder { get { return settings.Opt("share.folder", ""); } }
        string ShareName { get { string n = settings.Opt("share.name", ""); return n.Length > 0 ? n : Environment.UserName; } }
        List<string> SharedLists { get { return settings.Opt("share.lists", "").Split('|').Where(l => l.Length > 0).ToList(); } }

        // The shared folder is usually in OneDrive, where opening a file can wait on a download, so the reading and
        // writing happen off the UI thread; only applying what was read touches the task list.
        bool shareReading;
        string shareSeen = "";
        readonly object shareLock = new object();

        void ReadShare()
        {
            string folder = ShareFolder;
            if (folder.Length == 0)
            {
                if (sharePeers.Count > 0 || sharedDue.Count > 0) { sharePeers = new List<SharePeer>(); sharedDue = new List<DueItem>(); shareSeen = ""; Render(true); }
                return;
            }
            if (shareReading) return;
            shareReading = true;
            string myId = Share.FileId(ShareName);
            Task.Run(() =>
            {
                try { return Share.ReadOthers(folder, myId); }
                catch (Exception ex) { AppLog.Trace("share read: " + ex.Message); return null; }
            }).ContinueWith(t => Dispatcher.UIThread.Post(() =>
            {
                shareReading = false;
                if (t.Result != null && folder == ShareFolder) ApplyShare(t.Result, myId);
            }));
        }

        void ApplyShare(List<SharePeer> peers, string myId)
        {
            sharePeers = peers;
            sharedDue = Share.SharedItems(sharePeers, SharedLists, tasks.DoneElsewhere);

            // Your own items someone else ticked: done here too, once (untick it and it stays open).
            string appliedText;
            tasks.Meta.TryGetValue("share.applied", out appliedText);
            var applied = new HashSet<string>((appliedText ?? "").Split('|').Where(k => k.Length > 0), StringComparer.Ordinal);
            bool changed = false;
            foreach (string key in Share.TickedByOthers(sharePeers, myId))
            {
                if (!applied.Add(key)) continue;
                DueItem own = tasks.Items.FirstOrDefault(i => i.Key == key && !i.Done);
                if (own != null) tasks.SetDone(own, true, clock());
                changed = true;
            }
            if (changed)
            {
                tasks.Meta["share.applied"] = string.Join("|", applied.Where(k => tasks.Items.Any(i => i.Key == k)));
                TaskFile.Save(tasks);
            }

            // Redraw only when something you'd see is different.
            string seen = string.Join("|", sharedDue.Select(i => i.Key + (i.Done ? "+" : "-") + i.Title))
                + "#" + string.Join("|", sharePeers.Select(p => p.Name + ":" + p.Studying + ":" + p.StudyingUntil + ":" + p.StudyBlocks.Count));
            if (changed || seen != shareSeen) { shareSeen = seen; Render(true); }
        }

        void WriteShare()
        {
            if (ShareFolder.Length == 0) return;
            DateTime now = clock();
            var me = new SharePeer { Id = Share.FileId(ShareName), Name = ShareName, Updated = now };
            foreach (string list in SharedLists)
                me.Lists[list] = tasks.Items.Where(i => i.Source == "Dayline" && string.Equals(i.List, list, StringComparison.OrdinalIgnoreCase) && (!i.Done || (i.DoneOn.HasValue && i.DoneOn.Value > now.AddDays(-7))))
                    .Select(i => new DueItem { Key = i.Key, Title = i.Title, Done = i.Done, Due = i.Due, DateOnly = i.DateOnly }).ToList();   // copies: saved on another thread
            foreach (string k in tasks.DoneElsewhere.Where(k => k.StartsWith("share:", StringComparison.Ordinal))) me.Ticked.Add(k);
            if (focus != null && focus.Running && !focus.Resting && focus.EndsAt.HasValue)
            {
                me.Studying = focus.Label.Length > 0 ? focus.Label : focus.Context;
                me.StudyingUntil = focus.EndsAt;
            }
            foreach (PlanBlock b in tasks.Blocks.Where(b => b.Start.Date == now.Date && (b.Kind == "study" || b.Kind == "review" || b.Kind == "focus")))
                me.StudyBlocks.Add(Tuple.Create(b.Title, b.Start, b.End));
            string folder = ShareFolder;
            Task.Run(() =>
            {
                lock (shareLock)
                {
                    try { Share.Save(folder, me); }
                    catch (Exception ex) { AppLog.Trace("share write: " + ex.Message); }
                }
            });
        }

        LocalInbox inbox;

        // The browser add-on adds tasks through a door on 127.0.0.1.
        void StartInbox()
        {
            if (settings.Opt("addon", "on") == "off") return;
            inbox = new LocalInbox(f => Dispatcher.UIThread.Invoke(f));
            inbox.Lists = () => tasks.AllLists();
            inbox.Add = (text, url, list) =>
            {
                string into = list != null && tasks.AllLists().Contains(list) ? list : null;
                DueItem item = tasks.Add(text, clock(), into);
                if (item == null) return null;
                if (url != null) tasks.Set("link:" + item.Key, url);      // the page it came from
                AppLog.Trace("add-on added: " + item.Title + " to " + item.List);
                TasksChanged();
                return item.Title;
            };
            if (!inbox.Start(Paths.IsTest ? LocalInbox.TestPort : LocalInbox.Port)) AppLog.Trace("add-on door busy");
        }

        // The Bible toolkit's shared folder: found automatically like Lyceum's, or turned off.
        void ReadBible()
        {
            bibleError = null;
            string chosen = settings.Opt("bible.folder", "");
            if (chosen == "off" || (UsesFiles && chosen.Length == 0)) { bible = new BibleToolkit.Feed(); bibleFolder = null; return; }
            bibleFolder = chosen.Length > 0 ? (Directory.Exists(chosen) ? chosen : null) : BibleToolkit.FindFolderCached();
            try { bible = BibleToolkit.Read(bibleFolder); }
            catch (FormatException ex) { bibleError = ex.Message; }
            catch (IOException ex) { bibleError = "Couldn't read the Bible toolkit's folder: " + ex.Message; }
            catch (UnauthorizedAccessException) { bibleError = "Dayline isn't allowed to read the Bible toolkit's folder."; }
            AppLog.Trace("bible: " + (bibleFolder ?? "no folder") + ", " + bible.Items.Count + " items" + (bibleError != null ? ", " + bibleError : ""));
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
        TrayIcon tray;
        NativeMenuItem showItem, compactItem, onTopItem;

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
            view.EventUrl = EventUrl;
            view.LyceumOpened = Desktop.OpenLyceum;
            view.DayStepped = delta =>
            {
                dayOffset = delta == 0 ? 0 : dayOffset + delta;
                browsedAt = DateTime.Now;
                Render(true);
            };
            view.ContextRequested += (s, e) => { WidgetMenu().Open(view); e.Handled = true; };

            BuildTray();
            BuildApp();
            ApplyDesktopRules();
            if (settings.Widgets.Contains(WidgetKinds.Calendar)) CreateWindow();
            foreach (string id in settings.Widgets.Where(w => w != WidgetKinds.Calendar).ToList()) OpenMini(id);

            ReadLyceum();
            ReadBible();
            ReadShare();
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

            if (options.Command != null) Run(options.Command);

            // Like Lyceum: look for a new version at start, and say so; installing waits for Settings > About.
            if (settings.Flag("update.auto", true) && Updates.Installed)
                Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromSeconds(20));
                    try
                    {
                        string v = await Updates.Check();
                        if (v != null) Dispatcher.UIThread.Post(() =>
                        {
                            AppWindow.UpdateFound(v);
                            Notifier.Show("Dayline " + v + " is ready", "Open Settings, then About, and choose Update now.", 10000);
                        });
                    }
                    catch (Exception ex) { AppLog.Trace("update check: " + ex.Message); }
                });

            // Light or dark changed in the system settings.
            if (Application.Current.PlatformSettings != null)
                Application.Current.PlatformSettings.ColorValuesChanged += (s, e) => Dispatcher.UIThread.Post(OnThemeChanged);
            if (app != null && app.Screens != null) app.Screens.Changed += (s, e) => Dispatcher.UIThread.Post(() => { if (window != null) window.FitOnScreen(); });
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
            window.Moved = () =>
            {
                settings.Left = window.Left;
                settings.Top = window.Top;
                settings.Save();
            };
            window.Closed += (s, e) => { ((Window)s).Content = null; };
            window.Show();
            window.ApplyLayer();
            view.IsVisible = true;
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

        DateTime lastTick = DateTime.Now;

        void Tick()
        {
            // A long gap between ticks means the computer slept: sync soon after it wakes.
            if (DateTime.Now - lastTick > TimeSpan.FromMinutes(2)) SyncSoon();
            lastTick = DateTime.Now;
            DateTime now = clock();
            long minute = now.Ticks / TimeSpan.TicksPerMinute;
            if (window != null) window.RefreshLayer();
            foreach (WidgetWindow w in minis.Values) w.RefreshLayer();

            // Don't leave the desktop showing some other day long after you looked at it.
            if (dayOffset != 0 && !setupOpen && (window == null || !window.IsPointerOver) && DateTime.Now - browsedAt > BrowseTimeout)
            {
                dayOffset = 0;
                shownMinute = -1;
            }

            if (Evening(now) != themeEvening && (settings.Mode == "schedule" || settings.Opt("evening.skin", "").Length > 0)) { ApplyTheme(); Render(true); }
            if (minute != shownMinute)
            {
                if (minute % 5 == 0) ReadBible();
                ReadShare();
                WriteShare();
                Render();
                if (!UsesFiles && settings.Opt("weather.town", "").Length > 0 && DateTime.Now - weatherAt > TimeSpan.FromMinutes(60))
                    RefreshWeather(false).ContinueWith(t => Dispatcher.UIThread.Post(() => Render(true)));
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
                Notifier.Show(Clip("Still to do: " + i.Title, 63), i.DateOnly ? "Tick it off in Dayline to stop these reminders." : "Due " + Fmt.Time(i.Due.Value) + ". Tick it off to stop these reminders.");
                AppLog.Trace("nag: " + i.Title);
            }
        }

        void CheckReminders(DateTime now)
        {
            RefreshEvents(now);
            List<CalEvent> due = DayPlan.DueReminders(now, settings.ReminderMinutes, today.Concat(tomorrow), announced);
            if (due.Count == 0) return;
            foreach (CalEvent e in due) announced.Add(e.Key);
            if (DateTime.Now < remindersPausedUntil) return;
            if (pauseItem != null && pauseItem.IsChecked) pauseItem.IsChecked = false;     // the hour is up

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
            Notifier.Show(Clip(title, 63), Clip(text, 255));
            AppLog.Trace("reminder: " + title);
        }

        static string Clip(string s, int max)
        {
            return s.Length > max ? s.Substring(0, max - 1) + "…" : s;
        }

        void SyncSoon()
        {
            Dispatcher.UIThread.Post(() => nextSync = DateTime.Now.AddSeconds(8));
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
            if (onTopItem != null) { quietMenu = true; onTopItem.IsChecked = WidgetKinds.All.All(w => settings.LayerFor(w) == "top"); quietMenu = false; }
        }

        void OptionChanged(string key, string value)
        {
            settings.SetOpt(key, value);
            if (key.StartsWith("layer.", StringComparison.Ordinal)) settings.OnTop = WidgetKinds.All.All(w => settings.LayerFor(w) == "top");
            settings.Save();
            ApplyDesktopRules();
            if (key.StartsWith("evening.", StringComparison.Ordinal)) ApplyTheme();
            if (key.StartsWith("focus.", StringComparison.Ordinal)) ApplyFocusLengths();
            if (key.StartsWith("share.", StringComparison.Ordinal)) { WriteShare(); ReadShare(); }
            if (key == "weather.unit") { var ignored = RefreshWeather(true).ContinueWith(t => Dispatcher.UIThread.Post(() => Render(true))); }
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
                AppLog.Trace("canvas planner: " + item.Key + (done ? " done" : " not done"));
            }
            catch (CanvasException ex) { canvasError = ex.Message; Render(); }
            catch (Exception ex) { AppLog.Trace("canvas planner: " + ex.Message); canvasError = "Couldn't reach Canvas to mark it done there."; Render(); }     // async void: never let one escape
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
                Notifier.Show(Clip("Feedback on " + fresh[0].Title, 63),
                    Clip(fresh.Count == 1 ? fresh[0].Course + ". Open Dayline to read it in Canvas." : (fresh.Count - 1) + " more items have new feedback too.", 255));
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
        List<TestPrep> lyceumPrep = new List<TestPrep>();

        void ReadLyceum()
        {
            if (settings.LyceumFolder == "off") { lyceumDue = new List<DueItem>(); lyceumDecks = new List<LyceumDeck>(); lyceumPrep = new List<TestPrep>(); return; }
            string folder = settings.LyceumFolder.Length > 0 ? settings.LyceumFolder : Lyceum.FindFolderCached();
            try { lyceumDue = Lyceum.Read(folder, clock()); lyceumDecks = Lyceum.Decks(folder, clock()); lyceumPrep = Lyceum.Prep(Lyceum.DataFolder(), folder, clock()); }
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
                WeatherCode = WeatherNow(now) != null ? WeatherNow(now).Code : -1,
                WeatherNight = now.Hour < 6 || now.Hour >= 19,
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

        string EventUrl(CalEvent e)
        {
            if (e.BlockKey != null || e.CalendarIndex < 0 || e.CalendarIndex >= settings.Urls.Count) return null;
            return e.GoogleUrl(settings.Urls[e.CalendarIndex]);
        }

        void ChangeBlock(string key, string title, DateTime start, DateTime end)
        {
            PlanBlock b = tasks.Blocks.FirstOrDefault(x => x.Key == key);
            if (b == null || end <= start) return;
            if (title.Trim().Length > 0) b.Title = title.Trim();
            b.Start = start;
            b.End = end;
            TasksChanged();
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
            WriteShare();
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
            compactItem.IsChecked = compact;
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
            tray.ToolTipText = Clip(tip, 63);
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

        Control MakeConnections()
        {
            bool firstRun = sources.Count == 0 && !settings.HasCanvas;
            return new SetupPanel(settings, firstRun || Autostart.IsEnabled, firstRun, SaveSetup, () => ShowApp(AppWindow.Page.Today),
                () => OpenLink(SettingsPage), PreviewOpacity, Lyceum.FindFolderCached());
        }

        void BuildApp()
        {
            app = new AppWindow();
            app.TaskAdded = text => { tasks.Add(text, clock()); TasksChanged(); };
            app.TaskEdit = change => { change(tasks); TasksChanged(); };
            app.GapFilled = FillGap;
            app.BlockRemoved = RemoveBlock;
            app.LyceumOpened = Desktop.OpenLyceum;
            app.BlockChanged = ChangeBlock;
            app.EventUrl = EventUrl;
            app.DueToggled = Tick;
            app.OptionChanged = OptionChanged;
            app.Opened += (s, e) => WidgetWindow.ExcludeFromCapture(app, WidgetWindow.HideFromCapture);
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
            app.WeatherPlaceSet = SetWeatherPlace;
            app.WeatherSearch = Weather.Search;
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

        TrayAdd trayAdd;

        void OpenQuickAdd()
        {
            if (trayAdd == null)
            {
                trayAdd = new TrayAdd { Clock = clock };
                trayAdd.Added = text => { tasks.Add(text, clock()); TasksChanged(); AppLog.Trace("tray add: " + text); };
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
                Prep = lyceumPrep,
                Shared = tasks.Overlay(sharedDue).ToList(),
                Peers = sharePeers,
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
                    dueWidget.Opened = item => { if (item.Url != null) OpenLink(item.Url); else if (item.Source == "Lyceum") Desktop.OpenLyceum(item.Key); };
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
            Spot place;
            if (settings.WidgetPlaces.TryGetValue(id, out place)) { w.Left = place.X; w.Top = place.Y; }
            else
            {
                Rect area = Desktop.WorkArea();
                w.Left = area.Right - card.Width - (window != null ? WidgetView.CardWidth + 8 : 0) + WidgetView.ShadowPad - 16;
                w.Top = area.Top - WidgetView.ShadowPad + 16 + 40 * minis.Count;
            }
            w.Moved = () => { settings.WidgetPlaces[id] = new Spot(w.Left, w.Top); settings.Save(); };
            card.ContextRequested += (s, e) => { WidgetMenu().Open(card); e.Handled = true; };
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
            ThemeKit.Apply(ThemeKit.IsDark, value);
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
            onTopItem.IsChecked = settings.OnTop;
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
            Desktop.Open(url);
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
            bool dark = mode == "dark" || (mode == "schedule" ? evening : mode != "light" && ThemeKit.SystemIsDark());
            string skin = options.Skin ?? settings.Skin;
            string eveningSkin = settings.Opt("evening.skin", "");
            if (options.Skin == null && evening && eveningSkin.Length > 0) skin = eveningSkin;
            ThemeKit.Apply(Skin.Find(skin), dark, settings.Opacity);
            themeEvening = evening;
            if (app != null) app.ApplyTitleBar();
        }

        bool themeEvening;
        List<Weather.Hour> weatherHours;
        Weather.Hour WeatherNow(DateTime now) { return settings.Opt("weather.town", "").Length > 0 ? Weather.Current(weatherHours, now) : null; }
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
            catch (Exception ex) { AppLog.Trace("weather: " + ex.Message); weatherAt = DateTime.Now.AddMinutes(-45); }    // try again in 10 minutes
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
            catch (Exception ex) { AppLog.Trace("google connect: " + ex); return "Couldn't reach Google. Check the internet connection and try again."; }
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
                AppLog.Trace("google: " + result);
            }
            catch (GoogleTasks.GoogleException ex) { googleFailed = true; googleStatus = ex.Message.StartsWith("Google", StringComparison.Ordinal) ? ex.Message : "Google Tasks: " + ex.Message; }
            catch (Exception ex) { AppLog.Trace("google: " + ex.Message); googleFailed = true; googleStatus = "Google Tasks couldn't sync just now. Dayline will try again in a few minutes."; }
            finally { googleBusy = false; googleAt = DateTime.Now; }
            Render(true);
        }

        async Task<string> SetWeatherPlace(Weather.Place place)
        {
            settings.SetOpt("weather.town", place.Label);
            settings.SetOpt("weather.lat", place.Lat.ToString("0.####", CultureInfo.InvariantCulture));
            settings.SetOpt("weather.lon", place.Lon.ToString("0.####", CultureInfo.InvariantCulture));
            settings.Save();
            try { await RefreshWeather(true); }
            catch (Exception ex) { AppLog.Trace("weather: " + ex.Message); return "Saved " + place.Label + ", but couldn't reach Open-Meteo yet. It will try again."; }
            Render(true);
            return null;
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
                return await SetWeatherPlace(new Weather.Place { Label = place.Item1, Lat = place.Item2, Lon = place.Item3 });
            }
            catch (Exception ex)
            {
                AppLog.Trace("weather town: " + ex.Message);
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

        NativeMenuItem pauseItem;
        DateTime remindersPausedUntil = DateTime.MinValue;

        // The tray (Windows) or menu bar (Mac) icon and its menu.
        void BuildTray()
        {
            var menu = new NativeMenu();
            menu.Add(Item("Open Dayline", () => ShowApp(AppWindow.Page.Today)));
            showItem = Item("Bring widget to front", Peek);
            menu.Add(showItem);
            menu.Add(Item("Add a task…", OpenQuickAdd));
            menu.Add(Item("Start focus timer", StartFocus));
            pauseItem = new NativeMenuItem("Pause reminders for an hour") { ToggleType = NativeMenuItemToggleType.CheckBox };
            pauseItem.Click += (s, e) =>
            {
                pauseItem.IsChecked = !pauseItem.IsChecked;
                remindersPausedUntil = pauseItem.IsChecked ? DateTime.Now.AddHours(1) : DateTime.MinValue;
            };
            menu.Add(pauseItem);
            menu.Add(Item("Sync now", () => { var ignored = Sync(); }));
            menu.Add(Item("Open Google Calendar", OpenCalendar));
            menu.Add(new NativeMenuItemSeparator());
            compactItem = new NativeMenuItem("Compact view") { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = settings.Compact };
            compactItem.Click += (s, e) => SetCompact(!settings.Compact);
            menu.Add(compactItem);
            onTopItem = new NativeMenuItem("Keep above other windows") { ToggleType = NativeMenuItemToggleType.CheckBox, IsChecked = settings.OnTop };
            onTopItem.Click += (s, e) =>
            {
                if (quietMenu) return;
                settings.OnTop = !settings.OnTop;
                onTopItem.IsChecked = settings.OnTop;
                SetAllLayers(settings.OnTop ? "top" : "desktop");
            };
            menu.Add(onTopItem);
            menu.Add(Item("Widgets…", () => ShowApp(AppWindow.Page.Widgets)));
            menu.Add(Item(Desktop.IsMac ? "Settings…" : "Settings…", OpenSetup));
            menu.Add(new NativeMenuItemSeparator());
            menu.Add(Item("Quit Dayline", Quit));

            tray = new TrayIcon
            {
                Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Dayline/Assets/dayline.ico"))),
                ToolTipText = "Dayline: click to add a task",
                Menu = menu,
                IsVisible = true
            };
            // Windows: a click adds a task. A Mac's menu bar icon opens its menu on click instead.
            tray.Clicked += (s, e) => OpenQuickAdd();
            TrayIcon.SetIcons(Application.Current, new TrayIcons { tray });
            Notifier.Clicked = Peek;
            focus.Finished = msg => Notifier.Show("Focus timer", msg, 8000);
            bool wasRunning = false;
            focus.Changed += () => { if (focus.Running != wasRunning) { wasRunning = focus.Running; WriteShare(); } };     // the study group sees you start and stop
            ApplyFocusLengths();
            focus.LengthChanged = minutes => { settings.SetOpt("focus.minutes", minutes.ToString(CultureInfo.InvariantCulture)); settings.Save(); Render(true); };
            focus.RoundDone = (minutes, label) => { Review.AddFocus(tasks, clock(), minutes); TaskFile.Save(tasks); };
        }

        static NativeMenuItem Item(string text, Action click)
        {
            var item = new NativeMenuItem(text);
            item.Click += (s, e) => click();
            return item;
        }

        // The same choices as the tray menu, as a themed menu on a widget.
        ContextMenu WidgetMenu()
        {
            var menu = new ContextMenu();
            Action<string, Action> add = (text, click) =>
            {
                var item = new MenuItem { Header = text };
                item.Click += (s, e) => click();
                menu.Items.Add(item);
            };
            add("Open Dayline", () => ShowApp(AppWindow.Page.Today));
            add("Add a task…", OpenQuickAdd);
            add("Start focus timer", StartFocus);
            add(remindersPausedUntil > DateTime.Now ? "Resume reminders" : "Pause reminders for an hour", () =>
            {
                remindersPausedUntil = remindersPausedUntil > DateTime.Now ? DateTime.MinValue : DateTime.Now.AddHours(1);
                pauseItem.IsChecked = remindersPausedUntil > DateTime.Now;
            });
            add("Sync now", () => { var ignored = Sync(); });
            add("Open Google Calendar", OpenCalendar);
            menu.Items.Add(new Separator());
            add(settings.Compact ? "Full view" : "Compact view", () => SetCompact(!settings.Compact));
            add(settings.OnTop ? "Stop keeping above other windows" : "Keep above other windows", () =>
            {
                settings.OnTop = !settings.OnTop;
                onTopItem.IsChecked = settings.OnTop;
                SetAllLayers(settings.OnTop ? "top" : "desktop");
            });
            add("Widgets…", () => ShowApp(AppWindow.Page.Widgets));
            add("Settings…", OpenSetup);
            menu.Items.Add(new Separator());
            add("Quit Dayline", Quit);
            return menu;
        }

        void ApplyFocusLengths()
        {
            int work, rest;
            if (!int.TryParse(settings.Opt("focus.minutes", "25"), out work)) work = 25;
            if (!int.TryParse(settings.Opt("focus.break", "5"), out rest)) rest = 5;
            focus.SetLengths(work, rest);
        }

        void Quit()
        {
            quitting = true;
            if (tray != null) { tray.IsVisible = false; tray.Dispose(); }
            if (window != null) window.Close();
            foreach (WidgetWindow w in minis.Values.ToList()) w.Close();
            if (app != null) app.Close();
            if (inbox != null) inbox.Stop();
            Dispatcher.UIThread.InvokeShutdown();
            Environment.Exit(0);
        }

    }
}
