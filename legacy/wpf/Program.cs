using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyTitle("Dayline")]
[assembly: AssemblyProduct("Dayline")]
[assembly: AssemblyVersion("1.2.0.0")]

namespace Dayline
{
    // Flags used for previews and testing. A normal launch passes none of these.
    //   --ics a.ics;b.ics   read these files instead of the connected calendars
    //   --now 2026-11-04T10:30   pretend it's this time
    //   --theme dark|light   ignore the Windows theme
    //   --preview out.png   render once to an image and exit
    //   --setup             with --preview, render the connection screen
    //   --offset 1          with --preview, render a day this far from today
    //   --compact           with --preview, render the compact view
    sealed class Options
    {
        public List<string> Files;
        public DateTime? Now;
        public string Theme;
        public string PreviewPath;
        public bool Setup;
        public bool Compact;
        public int Offset;
        public string Due;
        public string Skin;         // --skin notebook|departures|dial|lyceum|classic; --due "HW 3 due 11:59;Statics exam fri" sample deadlines
        public string Layout = "sidebar";   // --layout sidebar|desk|launcher, for previews
        public string AppPage;      // --app today|due|courses|study|widgets|settings: render the app window
        public bool Background;
        public bool PlanGap;        // --plan: fill the first free gap with its top idea, for previews     // --background: start in the tray (used when Windows signs in)
        public string Widget;       // --widget due|countdown|focus: render one of the small widgets
        public string Command;      // --do add|today|week|focus: from the taskbar jump list

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string next = i + 1 < args.Length ? args[i + 1] : null;
                switch (args[i])
                {
                    case "--ics": o.Files = next.Split(';').Select(Path.GetFullPath).ToList(); i++; break;
                    case "--now": o.Now = DateTime.Parse(next, CultureInfo.InvariantCulture); i++; break;
                    case "--theme": o.Theme = next; i++; break;
                    case "--preview": o.PreviewPath = next; i++; break;
                    case "--setup": o.Setup = true; break;
                    case "--compact": o.Compact = true; break;
                    case "--due": o.Due = next; i++; break;
                    case "--skin": o.Skin = next; i++; break;
                    case "--app": o.AppPage = next; i++; break;
                    case "--layout": o.Layout = next; i++; break;
                    case "--widget": o.Widget = next; i++; break;
                    case "--background": o.Background = true; break;
                    case "--plan": o.PlanGap = true; break;
                    case "--do": o.Command = next; i++; break;
                    case "--offset": o.Offset = int.Parse(next, CultureInfo.InvariantCulture); i++; break;
                }
            }
            return o;
        }
    }

    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool AllowSetForegroundWindow(int processId);

        [STAThread]
        static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log((Exception)e.ExceptionObject);
            Options options = Options.Parse(args);
            System.Windows.Forms.Application.EnableVisualStyles();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Theme.Load();
            if (options.PreviewPath != null) return RenderPreview(options);

            string name = Paths.IsTest || options.Files != null ? "Dayline.Test" : "Dayline";
            bool first;
            using (var instance = new Mutex(true, name + ".Instance", out first))
            using (var showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show"))
            {
                if (!first)
                {
                    // Already running: bring it forward instead of opening a second one.
                    AllowSetForegroundWindow(-1);
                    if (options.Command != null)
                    {
                        try { Directory.CreateDirectory(Paths.Data); File.WriteAllText(Path.Combine(Paths.Data, "command.txt"), options.Command); }
                        catch (IOException) { }
                    }
                    showRequest.Set();
                    return 0;
                }
                app.DispatcherUnhandledException += (s, e) =>
                {
                    Log(e.Exception);
                    e.Handled = true;
                };
                var controller = new Controller(options);
                app.Startup += (s, e) => controller.Start();
                ThreadPool.RegisterWaitForSingleObject(showRequest, (state, timedOut) =>
                    app.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        string command = null;
                        string file = Path.Combine(Paths.Data, "command.txt");
                        try { if (File.Exists(file)) { command = File.ReadAllText(file).Trim(); File.Delete(file); } }
                        catch (IOException) { }
                        controller.Run(command);
                    })), null, Timeout.Infinite, false);
                return app.Run();
            }
        }

        static void Log(Exception ex)
        {
            Append("error.log", ex.ToString());
        }

        // A record of things tests can't otherwise observe, such as a notification being sent.
        public static void Trace(string line)
        {
            if (Paths.IsTest) Append("trace.log", line);
        }

        static void Append(string file, string line)
        {
            try
            {
                Directory.CreateDirectory(Paths.Data);
                File.AppendAllText(Path.Combine(Paths.Data, file), DateTime.Now.ToString("s", CultureInfo.InvariantCulture) + " " + line + Environment.NewLine);
            }
            catch (IOException) { }
        }

        // A few habits with some history, for previews.
        static List<Habit> SampleHabits(DateTime now)
        {
            var list = new List<Habit>();
            foreach (string text in new[] { "Bible reading every morning", "Gym 3x a week", "8 glasses of water", "Read 20 min every evening", "Energy drink since" })
                list.Add(Habit.Parse(text, now.Date.AddDays(-30)));
            for (int i = 1; i < 30; i++) if (i != 9) list[0].Add(now.AddDays(-i), 1);
            list[0].Rest.Add(now.Date.AddDays(-9));
            foreach (int back in new[] { 2, 4, 7, 9, 11, 14, 16, 18 }) list[1].Add(now.AddDays(-back), 1);
            list[2].Add(now, 5);
            list[3].Add(now.AddDays(-1), 20); list[3].Add(now.AddDays(-2), 25); list[3].Add(now, 8);
            list[3].Notes[now.Date] = "Finished chapter 6";
            list[4].LastReset = now.Date.AddDays(-12);
            return list;
        }

        // Some history for the Review page preview.
        static TaskList SampleBook(DateTime now)
        {
            var t = new TaskList();
            t.Habits.AddRange(SampleHabits(now));
            t.Routines.Add(Routine.Parse("Morning: shower 10, breakfast 15, pack bag 5, devotional 10"));
            t.Routines.Add(Routine.Parse("Wind down: tidy desk 5, plan tomorrow 10, read 20"));
            var rnd = new Random(7);
            string[] titles = { "Laundry", "Diff Eq HW 2", "Lab report", "Groceries", "Read ch 5", "Call mom", "Quiz 3", "Fix bike light", "Essay outline", "Statics set 4" };
            for (int day = 90; day >= 0; day--)
            {
                int n = day == 0 ? 3 : rnd.Next(0, 6);
                for (int i = 0; i < n; i++)
                {
                    string title = titles[rnd.Next(titles.Length)];
                    bool school = title.Contains("HW") || title.Contains("Lab") || title.Contains("Quiz") || title.Contains("Statics") || title.Contains("Essay");
                    t.DoneLog.Add(new DoneEntry { At = now.Date.AddDays(-day).AddHours(9 + i * 2), Key = "k" + day + i, Title = title,
                        Course = school ? (title.Contains("Statics") ? "ENGR 210" : title.Contains("Quiz") ? "PSY 101" : "MATH 331") : "Home", Source = school ? "Canvas" : "Dayline", Late = school && rnd.Next(8) == 0 });
                }
                if (rnd.Next(3) > 0) Review.AddFocus(t, now.Date.AddDays(-day), 25 * rnd.Next(1, 6));
            }
            return t;
        }

        static List<DueItem> SampleDue(Options o, DateTime now)
        {
            var tl = new TaskList();
            foreach (string line in (o.Due ?? "").Split(';').Where(l => l.Trim().Length > 0)) tl.Items.Add(QuickAdd.Parse(line, now));
            foreach (DueItem d in tl.Items.Where(d => d.Title.Contains("exam"))) { d.Source = "Lyceum"; d.Course = "Statics"; d.Kind = "exam"; }
            foreach (DueItem d in tl.Items.Where(d => d.Title.Contains("HW"))) { d.Source = "Canvas"; d.Course = "MATH 331"; d.Kind = "assignment"; }
            foreach (DueItem d in tl.Items.Where(d => d.Title.Contains("Quiz"))) { d.Source = "Canvas"; d.Course = "PSY 101"; d.Status = "missing"; }
            foreach (DueItem d in tl.Items.Where(d => d.Title.Contains("Lab"))) { d.Source = "Canvas"; d.Course = "CHEM 111"; d.Status = "graded"; }
            return tl.Items;
        }

        // Sample data for previews of the app window and the small widgets.
        static FrameworkElement SampleScreen(Options o)
        {
            DateTime now = o.Now ?? DateTime.Now;
            var files = o.Files ?? new List<string>();
            var calendars = files.Select((f, i) => IcsCalendar.Parse(File.ReadAllBytes(f), i)).ToList();
            List<CalEvent> today = DayPlan.Merge(calendars, now.Date, now.Date.AddDays(1));
            DayPlan plan = DayPlan.Build(now, today, DayPlan.Merge(calendars, now.Date.AddDays(1), now.Date.AddDays(2)));
            var tl = new TaskList();
            foreach (string line in (o.Due ?? "").Split(';').Where(l => l.Trim().Length > 0)) tl.Items.Add(QuickAdd.Parse(line, now));
            foreach (DueItem d in tl.Items.Where(d => d.Title.Contains("exam") || d.Title.Contains("Exam"))) { d.Source = "Lyceum"; d.Course = "Statics"; d.Kind = "exam"; }
            foreach (DueItem d in tl.Items.Where(d => d.Title.Contains("HW") || d.Title.Contains("Lab"))) { d.Source = "Canvas"; d.Course = "MATH 331"; d.Kind = "assignment"; d.Url = "https://example.instructure.com"; }
            if (o.AppPage == "study") { DueItem sr = Spaced.Add(tl, "Ch 4 kinematics", now.AddDays(-1), "Study"); Spaced.Add(tl, "Krebs cycle #Biology", now.AddDays(-3), "Study").Repeat = "spaced:1"; }
            tl.Items.Add(new DueItem { Key = "lyceum:statics:srs", Title = "7 flashcards to review", Course = "Statics", Source = "Lyceum", Kind = "review", Due = now.Date, DateOnly = true });
            var extras = new DayExtras { Gaps = Gaps.Find(today, now, 30), Due = DueList.Upcoming(tl.Items, now, 7) };
            FitCheck fit = FitCheck.For(tl.Items, today, now, TimeSpan.FromHours(22));
            extras.FitNote = fit.Note(); extras.FitOver = fit.Over;

            if (o.Widget != null)
            {
                MiniCard card;
                if (o.Widget == "due") { var d = new DueWidget(); d.Show(extras.Due.Where(x => x.Kind != "review").ToList(), now); card = d; }
                else if (o.Widget == "countdown") { var c = new CountdownWidget(); c.Show(tl.Items, now); card = c; }
                else { var f = new FocusWidget(new FocusClock()); f.SetContext("Diff Eq HW 3"); card = f; }
                return card;
            }

            var app = new AppWindow();
            app.Focus = new FocusClock();
            app.Focus.Context = "Diff Eq HW 3";
            var blocks = new List<CalEvent>();
            if (o.PlanGap)
            {
                Gap first = extras.Gaps.FirstOrDefault();
                if (first != null) blocks.Add(FreeTime.Plan(first, FreeTime.Ideas(first, tl.Items, now)[0], now).ToEvent());
                today = today.Concat(blocks).OrderBy(e => e.Start).ToList();
                extras.Gaps = Gaps.Find(today, now, 30);
                plan = DayPlan.Build(now, today, DayPlan.Merge(calendars, now.Date.AddDays(1), now.Date.AddDays(2)));
            }
            var state = new AppState
            {
                Habits = SampleHabits(now),
                Book = SampleBook(now),
                Events = (a, b) => DayPlan.Merge(calendars, a, b).Concat(blocks.Where(x => x.End > a && x.Start < b)).OrderBy(x => x.Start).ToList(),
                Decks = new List<LyceumDeck>
                {
                    new LyceumDeck { Subject = "staticsmaster", Course = "Statics", Total = 160, Due = 12, Known = 112 },
                    new LyceumDeck { Subject = "physicsmaster", Course = "Physics", Total = 120, Due = 11, Known = 62 },
                    new LyceumDeck { Subject = "eulermaster", Course = "Diff Eq", Total = 90, Due = 0, Known = 40 }
                },
                Notes = new Dictionary<string, string> { { "MATH 331", "Office hours Tue 2:00, Math 118" } },
                TravelMinutes = 8, CalendarCount = calendars.Count, LyceumFound = @"C:\Users\you\OneDrive\.storage\Lyceum Sync",
                Layout = o.Layout, Welcomed = o.AppPage == null || !o.AppPage.ToLowerInvariant().StartsWith("welcome"),
                Today = plan, TodayEvents = today, Extras = extras,
                Month = DueList.Upcoming(tl.Items, now, 30),
                Tasks = tl.Items.Where(d => d.Source == "Dayline").ToList(),
                Lists = tl.AllLists(),
                Now = now,
                Lyceum = tl.Items.Where(d => d.Source == "Lyceum").ToList(),
                Canvas = tl.Items.Where(d => d.Source == "Canvas").ToList(),
                Courses = new List<CanvasCourse> { new CanvasCourse { Name = "Differential Equations", Code = "MATH 331" }, new CanvasCourse { Name = "Intro to Psychology", Code = "PSY 101" }, new CanvasCourse { Name = "Statistics", Code = "MATH 210" } },
                CanvasConnected = true, LyceumFolder = @"C:\Users\you\OneDrive\.storage\Lyceum Sync",
                SyncText = "Synced 2 min ago", Loaded = true,
                OpenWidgets = new HashSet<string> { "calendar", "due" },
                Skin = o.Skin ?? "classic", Mode = o.Theme ?? "system"
            };
            app.MakeConnections = () => new SetupPanel(new Settings(), true, false, r => Task.FromResult<string>(null), () => { }, () => { }, v => { });
            app.Update(state);
            string pageName = o.AppPage;
            if (pageName.StartsWith("welcome", StringComparison.OrdinalIgnoreCase) && pageName.Length > 7) { app.WelcomeStep = pageName[7] - '0'; pageName = "welcome"; }
            app.Show((AppWindow.Page)Enum.Parse(typeof(AppWindow.Page), pageName, true));
            var root = (FrameworkElement)app.Content;
            app.Content = null;
            var frame = new Border { Child = root, Width = o.Layout == "launcher" ? 460 : o.Layout == "desk" ? 1200 : 1120, Height = o.Layout == "launcher" ? 640 : 780 };
            frame.SetResourceReference(Border.BackgroundProperty, "AppBg");
            frame.SetResourceReference(TextElement.FontFamilyProperty, "BodyFont");
            frame.SetResourceReference(TextElement.ForegroundProperty, "Text");
            return frame;
        }

        public static bool IsPreview;

        static int RenderPreview(Options o)
        {
            IsPreview = true;
            Theme.Apply(Skin.Find(o.Skin ?? "classic"), o.Theme != "light", 0.94);
            FrameworkElement view;
            var widget = new WidgetView();
            view = widget;
            if (o.AppPage != null || o.Widget != null)
            {
                view = SampleScreen(o);
            }
            else if (o.Setup)
            {
                widget.ShowSetup(new SetupPanel(new Settings(), true, true, r => Task.FromResult<string>(null), () => { }, () => { }, v => { }));
            }
            else
            {
                DateTime now = o.Now ?? DateTime.Now;
                var files = o.Files ?? new List<string>();
                var calendars = files.Select((f, i) => IcsCalendar.Parse(File.ReadAllBytes(f), i)).ToList();
                List<CalEvent> todayEvents = DayPlan.Merge(calendars, now.Date, now.Date.AddDays(1));
                List<DueItem> sampleDue = SampleDue(o, now);
                if (o.PlanGap)
                {
                    Gap first = Gaps.Find(todayEvents, now, 30).FirstOrDefault();
                    if (first != null) todayEvents = todayEvents.Concat(new[] { FreeTime.Plan(first, FreeTime.Ideas(first, sampleDue, now)[0], now).ToEvent() }).OrderBy(e => e.Start).ToList();
                }
                DayPlan plan = DayPlan.Build(now,
                    todayEvents,
                    DayPlan.Merge(calendars, now.Date.AddDays(1), now.Date.AddDays(2)));
                if (o.Offset != 0)
                {
                    DateTime day = now.Date.AddDays(o.Offset);
                    plan = DayPlan.BuildOther(now, day, DayPlan.Merge(calendars, day, day.AddDays(1)));
                }
                var extras = new DayExtras { Gaps = Gaps.Find(todayEvents, now, 30) };
                if (o.Due != null)
                {
                    var tl = new TaskList();
                    foreach (string line in o.Due.Split(';')) tl.Items.Add(QuickAdd.Parse(line, now));
                    extras.Due = DueList.Upcoming(tl.Items, now, 7);
                    foreach (DueItem d in extras.Due.Where(d => d.Title.Contains("exam"))) { d.Source = "Lyceum"; d.Course = "Statics"; }
                    foreach (DueItem d in extras.Due.Where(d => d.Title.Contains("HW"))) { d.Source = "Canvas"; d.Course = "MATH 331"; }
                    foreach (DueItem d in extras.Due.Where(d => d.Title.Contains("Lab"))) { d.Source = "Canvas"; d.Course = "CHEM 111"; d.Status = "late,feedback"; d.Url = "https://example.edu"; }
                    foreach (DueItem d in extras.Due.Where(d => d.Title.Contains("Quiz"))) { d.Source = "Canvas"; d.Course = "PSY 101"; d.Status = "missing"; }
                    extras.Feedback = extras.Due.Where(d => d.Has("feedback")).ToList();
                    extras.Tonight = DueList.Tonight(extras.Due, now);
                    FitCheck fit = FitCheck.For(tl.Items, todayEvents, now, TimeSpan.FromHours(22));
                    extras.FitNote = fit.Note(); extras.FitOver = fit.Over;
                    extras.Weather = "52°, cloudy. Rain likely around 3:00 PM, bring an umbrella to Physics.";
                    extras.Habits = SampleHabits(now).Where(x => x.ShowsNow(now) && x.DueToday(now)).ToList();
                    extras.Due = extras.Due.Where(d => !extras.Tonight.Contains(d)).ToList();
                }
                if (o.Compact) widget.ShowCompact(plan, extras, "Synced 2 min ago", null, false, true);
                else widget.ShowDay(plan, new Checklist().For(plan.Day, now.Date, plan.Upcoming()), extras, "Synced 2 min ago", null, false, true);
            }

            view.Measure(new Size(double.IsNaN(view.Width) ? 1120 : view.Width, double.IsNaN(view.Height) ? double.PositiveInfinity : view.Height));
            view.Arrange(new Rect(view.DesiredSize));
            view.UpdateLayout();

            const int scale = 2;
            int w = (int)Math.Ceiling(view.ActualWidth), h = (int)Math.Ceiling(view.ActualHeight);
            var bitmap = new RenderTargetBitmap(w * scale, h * scale, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            var backdrop = new DrawingVisual();
            using (DrawingContext dc = backdrop.RenderOpen())
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(74, 96, 122)), null, new Rect(0, 0, w, h));
            bitmap.Render(backdrop);
            bitmap.Render(view);

            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (FileStream file = File.Create(o.PreviewPath)) png.Save(file);
            return 0;
        }
    }
}
