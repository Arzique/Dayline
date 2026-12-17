using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using System.IO.Pipes;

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
        public int WindowWidth, WindowHeight;     // --size 1600x1000: render the app at this window size

        public static Options Parse(string[] args)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string next = i + 1 < args.Length ? args[i + 1] : null;
                switch (args[i])
                {
                    case "--ics": o.Files = next.Split(';').Select(System.IO.Path.GetFullPath).ToList(); i++; break;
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
                    case "--size": { string[] wh = next.Split('x'); o.WindowWidth = int.Parse(wh[0], CultureInfo.InvariantCulture); o.WindowHeight = int.Parse(wh[1], CultureInfo.InvariantCulture); i++; break; }
                    case "--offset": o.Offset = int.Parse(next, CultureInfo.InvariantCulture); i++; break;
                }
            }
            return o;
        }
    }

    static class Program
    {
        static Options startup;
        static Controller controller;
        const string PipeName = "Dayline.Instance.v2";

        [STAThread]
        static int Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) => AppLog.Error((Exception)e.ExceptionObject);
            Velopack.VelopackApp.Build().Run();
            startup = Options.Parse(args);
            if (startup.PreviewPath != null) return RenderPreview(startup);

            string name = Paths.IsTest || startup.Files != null ? "Dayline.Test" : "Dayline";
            bool first;
            using (var instance = new Mutex(true, name + ".Instance", out first))
            {
                if (!first) { TellRunningCopy(name, startup.Command ?? "show"); return 0; }
                BuildAvalonia().Start(AppMain, args);
                GC.KeepAlive(instance);
            }
            return 0;
        }

        public static AppBuilder BuildAvalonia()
        {
            return AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace()
                .With(new MacOSPlatformOptions { ShowInDock = true })
                .With(new Win32PlatformOptions { });
        }

        static void AppMain(Application app, string[] args)
        {
            Keyboard.Init();
            Dispatcher.UIThread.UnhandledException += (s, e) => { AppLog.Error(e.Exception); e.Handled = true; };
            controller = new Controller(startup);
            controller.Start();
            ListenForOtherCopies(startup.Files != null || Paths.IsTest ? "Dayline.Test" : "Dayline");
            Dispatcher.UIThread.MainLoop(CancellationToken.None);
        }

        // A second launch hands its command (show, add, week, focus) to the running copy and exits.
        static void TellRunningCopy(string name, string command)
        {
            try
            {
                using (var pipe = new NamedPipeClientStream(".", PipeName + "." + name + "." + Environment.UserName, PipeDirection.Out))
                {
                    pipe.Connect(2000);
                    byte[] bytes = Encoding.UTF8.GetBytes(command);
                    pipe.Write(bytes, 0, bytes.Length);
                }
            }
            catch (Exception) { }
        }

        static void ListenForOtherCopies(string name)
        {
            var thread = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        using (var pipe = new NamedPipeServerStream(PipeName + "." + name + "." + Environment.UserName, PipeDirection.In, 1))
                        {
                            pipe.WaitForConnection();
                            var reader = new StreamReader(pipe, Encoding.UTF8);
                            string command = reader.ReadToEnd().Trim();
                            Dispatcher.UIThread.Post(() => controller.Run(command == "show" ? null : command));
                        }
                    }
                    catch (Exception ex) { AppLog.Trace("pipe: " + ex.Message); Thread.Sleep(1000); }
                }
            }) { IsBackground = true, Name = "Dayline instance pipe" };
            thread.Start();
        }

        public static void Trace(string line) { AppLog.Trace(line); }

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
        static Control SampleScreen(Options o)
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
            if (o.WindowWidth > 0) { app.Width = o.WindowWidth; app.Height = o.WindowHeight; }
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
                Prep = tl.Items.Where(d => d.Source == "Lyceum" && d.Kind == "exam" && d.Due.HasValue).Select(d => new TestPrep
                {
                    Key = d.Key, Name = d.Title, Course = d.Course, Date = d.Due.Value, Ready = 62,
                    Parts = new List<PrepPart> { new PrepPart { Label = "Centroids" }, new PrepPart { Label = "Friction", Percent = 40 }, new PrepPart { Label = "Trusses", Percent = 55 }, new PrepPart { Label = "Equilibrium", Percent = 90 } }
                }).ToList(),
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
            bool form = pageName.EndsWith("-form", StringComparison.OrdinalIgnoreCase);
            if (form) pageName = pageName.Substring(0, pageName.Length - 5);
            bool typing = pageName.EndsWith("-typing", StringComparison.OrdinalIgnoreCase);
            if (typing) pageName = pageName.Substring(0, pageName.Length - 7);
            app.Show((AppWindow.Page)Enum.Parse(typeof(AppWindow.Page), pageName, true));
            if (form) app.PreviewForm(now);
            if (typing) app.PreviewTyping();
            var root = (Control)app.Content;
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
            Keyboard.Init();
            AppBuilder.Configure<App>().UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
            Thread.CurrentThread.CurrentCulture = new CultureInfo("en-US", false);
            ThemeKit.Apply(Skin.Find(o.Skin ?? "classic"), o.Theme != "light", 0.94);
            Control view;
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
                    extras.Weather = "52°, cloudy. Rain likely around 3:00 PM, bring an umbrella to Physics."; extras.WeatherCode = 3;
                    extras.Habits = SampleHabits(now).Where(x => x.ShowsNow(now) && x.DueToday(now)).ToList();
                    extras.Due = extras.Due.Where(d => !extras.Tonight.Contains(d)).ToList();
                }
                if (o.Compact) widget.ShowCompact(plan, extras, "Synced 2 min ago", null, false, true);
                else widget.ShowDay(plan, new Checklist().For(plan.Day, now.Date, plan.Upcoming()), extras, "Synced 2 min ago", null, false, true);
            }

            double width = double.IsNaN(view.Width) ? (o.Widget != null ? 340 : 1120) : view.Width;
            var host = new Window { SizeToContent = double.IsNaN(view.Height) ? SizeToContent.Height : SizeToContent.Manual, Width = width, Content = view, Background = new SolidColorBrush(Color.FromRgb(74, 96, 122)) };
            if (!double.IsNaN(view.Height)) host.Height = view.Height;
            if (o.WindowWidth > 0) { host.SizeToContent = SizeToContent.Manual; host.Width = o.WindowWidth; host.Height = o.WindowHeight; view.Width = double.NaN; view.Height = double.NaN; }
            host.Show();
            for (int i = 0; i < 3; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            // DAYLINE_HOVER=1 draws every button as if the pointer were over it, to check hover shapes.
            if (Environment.GetEnvironmentVariable("DAYLINE_HOVER") == "1")
            {
                foreach (var c in host.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.TemplatedControl>().Where(c => c is Button || c is Avalonia.Controls.Primitives.ToggleButton))
                    ((Avalonia.Controls.IPseudoClasses)c.Classes).Set(":pointerover", true);
                for (int i = 0; i < 3; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
            }
            WriteableBitmap frame = host.CaptureRenderedFrame();
            if (frame == null) { Console.Error.WriteLine("nothing rendered"); return 1; }
            frame.Save(o.PreviewPath);
            return 0;
        }
    }
}
