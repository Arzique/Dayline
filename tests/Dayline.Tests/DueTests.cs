using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dayline;

// Due list, quick capture, free gaps, Canvas and Lyceum parsing.
static class DueTests
{
    public static void Run(Action<string, Action> Case)
    {
        DateTime wed = new DateTime(2026, 12, 16, 10, 20, 0);   // a Wednesday

        Case("Quick add reads weekday and 11:59 as tonight-style deadline", () =>
        {
            DueItem i = QuickAdd.Parse("Diff Eq HW 3 due Fri 11:59", wed);
            Eq(i.Title, "Diff Eq HW 3");
            Eq(i.Due, new DateTime(2026, 12, 18, 23, 59, 0));
            Eq(i.DateOnly, false);
        });
        Case("Quick add keeps bare numbers in the title", () =>
        {
            DueItem i = QuickAdd.Parse("Read chapter 7", wed);
            Eq(i.Title, "Read chapter 7");
            Eq(i.Due.HasValue, false);
        });
        Case("Quick add tomorrow with pm time", () =>
        {
            DueItem i = QuickAdd.Parse("Call advisor tomorrow 3pm", wed);
            Eq(i.Title, "Call advisor");
            Eq(i.Due, new DateTime(2026, 12, 17, 15, 0, 0));
        });
        Case("Quick add month/day date only", () =>
        {
            DueItem i = QuickAdd.Parse("Lab report 12/18", wed);
            Eq(i.Title, "Lab report");
            Eq(i.Due, new DateTime(2026, 12, 18));
            Eq(i.DateOnly, true);
        });
        Case("Quick add tonight", () =>
        {
            Eq(QuickAdd.Parse("Essay tonight", wed).Due, new DateTime(2026, 12, 16, 23, 59, 0));
        });
        Case("Quick add same weekday means next week", () =>
        {
            Eq(QuickAdd.Parse("Quiz wed", wed).Due, new DateTime(2026, 12, 23));
        });

        Case("Quick add tonight with a clock time", () =>
        {
            DueItem i = QuickAdd.Parse("Diff Eq HW 3 due tonight 11:59", wed);
            Eq(i.Title, "Diff Eq HW 3");
            Eq(i.Due, new DateTime(2026, 12, 16, 23, 59, 0));
            Eq(QuickAdd.Parse("Date night tonight 7", wed).Due, new DateTime(2026, 12, 16, 19, 0, 0));
        });
        Case("Quick add puts #tags on a list", () =>
        {
            DueItem i = QuickAdd.Parse("Grocery shopping #errands sat", wed);
            Eq(i.Title, "Grocery shopping");
            Eq(i.Course, "Errands");
            Eq(i.List, "Errands");
            Eq(i.Due, new DateTime(2026, 12, 19));
            Eq(QuickAdd.Parse("Fix the leaky faucet", wed).List, "To-do");
        });
        Case("Quick add repeats", () =>
        {
            DueItem i = QuickAdd.Parse("Groceries every sat #home", wed);
            Eq(i.Title, "Groceries");
            Eq(i.Repeat, "weekly");
            Eq(i.Due, new DateTime(2026, 12, 19));
            DueItem d = QuickAdd.Parse("Take vitamins daily", wed);
            Eq(d.Title, "Take vitamins");
            Eq(d.Repeat, "daily");
            Eq(d.Due, new DateTime(2026, 12, 16));
        });
        Case("Ticking a repeating task moves it ahead", () =>
        {
            var t = new TaskList();
            DueItem i = QuickAdd.Parse("Groceries every sat", wed);
            t.Items.Add(i);
            t.SetDone(i, true, new DateTime(2026, 12, 19, 15, 0, 0));
            Eq(i.Done, false);
            Eq(i.Due, new DateTime(2026, 12, 26));
            TaskList back = TaskList.Parse(t.Serialize());
            Eq(back.Items[0].Repeat, "weekly");
        });
        Case("Weekday and yearly repeats", () =>
        {
            var t = new TaskList();
            DueItem i = QuickAdd.Parse("Check email weekdays", wed);
            Eq(i.Repeat, "weekdays");
            i.Due = new DateTime(2026, 12, 18); i.DateOnly = true;      // a Friday
            t.Items.Add(i);
            t.SetDone(i, true, new DateTime(2026, 12, 18, 9, 0, 0));
            Eq(i.Due, new DateTime(2026, 12, 21));                      // skips the weekend
            Eq(QuickAdd.Parse("Renew license every year", wed).Repeat, "yearly");
            DueItem form = t.Put(new DueItem { Title = "Pay rent", Due = wed.Date, DateOnly = true, Repeat = "days:14", Nag = true }, wed);
            Eq(form.Nag, true);
            Eq(TaskList.Parse(t.Serialize()).Items.First(x => x.Key == form.Key).Repeat, "days:14");
        });
        Case("Habits on certain days only", () =>
        {
            Habit study = Habit.Parse("Study 60 min weekdays", wed);
            Eq(study.Kind, "timer"); Eq(study.Name, "Study"); Eq(study.Days.Count, 5); Eq(study.Schedule(), "Weekdays");
            DateTime sat = new DateTime(2026, 12, 19);
            Eq(study.DueToday(sat), false);
            Eq(study.DueToday(sat.AddDays(2)), true);
            var t = new TaskList();
            var h = new Habit { Name = "Run", Created = wed.AddDays(-14) };
            h.Days.Add(DayOfWeek.Monday); h.Days.Add(DayOfWeek.Thursday);
            h.Log[new DateTime(2026, 12, 14)] = 1; h.Log[new DateTime(2026, 12, 17)] = 1;
            Eq(h.StreakAt(new DateTime(2026, 12, 18)), 2);                  // off days don't break it
            t.Habits.Add(h);
            TaskList back = TaskList.Parse(t.Serialize());
            Eq(back.Habits[0].Days.Count, 2);
            Eq(back.Habits[0].Days.Contains(DayOfWeek.Thursday), true);
        });
        Case("Task form adds, edits and keeps details across a save", () =>
        {
            var t = new TaskList();
            DueItem made = t.Put(new DueItem { Title = " Lab report ", Details = "graphs\r\nfrom Tuesday", Due = wed.Date.AddHours(17), Minutes = 90, Priority = 1, Place = "@library" }, wed);
            Eq(t.Items.Count, 1);
            Eq(made.Title, "Lab report");
            Eq(made.Place, "library");
            t.Put(new DueItem { Key = made.Key, Title = "Lab report v2", Details = "graphs\nfrom Tuesday" }, wed);
            Eq(t.Items.Count, 1);
            TaskList back = TaskList.Parse(t.Serialize());
            Eq(back.Items[0].Title, "Lab report v2");
            Eq(back.Items[0].Details, "graphs\nfrom Tuesday");
            Eq(back.Items[0].Due, null);
            Eq(t.Put(new DueItem { Title = "  " }, wed), null);
        });
        Case("Town suggestions read Open-Meteo results and filter by state", () =>
        {
            string json = "{\"results\":[{\"name\":\"Henderson\",\"latitude\":35.44,\"longitude\":-88.64,\"country_code\":\"US\",\"country\":\"United States\",\"admin1\":\"Tennessee\"},"
                + "{\"name\":\"Henderson\",\"latitude\":36.04,\"longitude\":-114.98,\"country_code\":\"US\",\"country\":\"United States\",\"admin1\":\"Nevada\"},"
                + "{\"name\":\"Henderson\",\"latitude\":-36.9,\"longitude\":174.6,\"country_code\":\"NZ\",\"country\":\"New Zealand\",\"admin1\":\"Auckland\"}]}";
            var all = Weather.ParsePlaces(json, "Henderson");
            Eq(all.Count, 3);
            Eq(all[0].Label, "Henderson, Tennessee");
            Eq(all[2].Label, "Henderson, Auckland, NZ");
            var tn = Weather.ParsePlaces(json, "Henderson, ten");
            Eq(tn.Count, 1);
            Eq(tn[0].Lat, 35.44);
            Eq(Weather.ParsePlaces("{}", "x").Count, 0);
        });
        Case("Google events link to their own page, series to the one meeting", () =>
        {
            string feed = "https://calendar.google.com/calendar/ical/sam%40example.com/private-abc/basic.ics";
            var one = new CalEvent { Uid = "abc123@google.com", Start = new DateTime(2026, 11, 4, 9, 0, 0) };
            string url = one.GoogleUrl(feed);
            string eid = Uri.UnescapeDataString(url.Substring(url.IndexOf("eid=") + 4));
            while (eid.Length % 4 != 0) eid += "=";
            Eq(Encoding.UTF8.GetString(Convert.FromBase64String(eid)), "abc123 sam@example.com");
            var series = new CalEvent { Uid = "abc123@google.com", Instance = "20261104T150000Z" };
            url = series.GoogleUrl(feed);
            eid = Uri.UnescapeDataString(url.Substring(url.IndexOf("eid=") + 4));
            while (eid.Length % 4 != 0) eid += "=";
            Eq(Encoding.UTF8.GetString(Convert.FromBase64String(eid)), "abc123_20261104T150000Z sam@example.com");
            Eq(new CalEvent { Uid = "x@outlook.com" }.GoogleUrl("https://outlook.office365.com/owa/calendar/a/b/calendar.ics"), null);
            Eq(new CalEvent { Uid = "x@other", Start = new DateTime(2026, 11, 4) }.GoogleUrl(feed), "https://calendar.google.com/calendar/r/day/2026/11/4");
        });
        Case("Lyceum test prep lists the test's topics weakest first", () =>
        {
            string summary = "{\"id\":\"staticsmaster\",\"next\":{\"title\":\"Practice Trusses\"},\"weak\":[{\"id\":\"fr\",\"label\":\"Friction\",\"pct\":40}],"
                + "\"upcoming\":[{\"id\":\"t1\",\"name\":\"Exam 2\",\"type\":\"test\",\"date\":\"2026-12-20\",\"ready\":62},{\"id\":\"a1\",\"name\":\"HW\",\"type\":\"assignment\",\"date\":\"2026-12-19\"},{\"id\":\"t0\",\"name\":\"Old\",\"type\":\"test\",\"date\":\"2026-12-01\"}],"
                + "\"list\":[{\"id\":\"tr\",\"label\":\"Trusses\",\"pct\":55},{\"id\":\"eq\",\"label\":\"Equilibrium\",\"pct\":90},{\"id\":\"fr\",\"label\":\"Friction\",\"pct\":40},{\"id\":\"ce\",\"label\":\"Centroids\",\"pct\":null}]}";
            string sync = "{\"subject\":\"staticsmaster\",\"storage\":{\"hub_x\":\"{\\\"tests\\\":[{\\\"id\\\":\\\"t1\\\",\\\"topics\\\":[\\\"tr\\\",\\\"eq\\\",\\\"ce\\\"]}]}\"}}";
            var topics = new Dictionary<string, List<string>>();
            Lyceum.ReadTestTopics(sync, topics);
            Eq(topics["staticsmaster:t1"].Count, 3);
            var prep = Lyceum.ParsePrep(new[] { Json.Parse(summary) }, topics, new DateTime(2026, 12, 16));
            Eq(prep.Count, 1);
            Eq(prep[0].Key, "lyceum:staticsmaster:test:t1");
            Eq(prep[0].Course, "Statics");
            Eq(prep[0].Ready, 62);
            Eq(string.Join(",", prep[0].Parts.Select(p => p.Label)), "Centroids,Trusses,Equilibrium");
            var fallback = Lyceum.ParsePrep(new[] { Json.Parse(summary) }, new Dictionary<string, List<string>>(), new DateTime(2026, 12, 16));
            Eq(fallback[0].Parts[0].Label, "Friction");
        });
        Case("Shared folder: lists, ticks and study status round-trip between two people", () =>
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dl-share-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                var sam = new SharePeer { Id = Share.FileId("Sam F."), Name = "Sam F.", Updated = wed };
                sam.Lists["Groceries"] = new List<DueItem> { new DueItem { Key = "t1", Title = "Milk" }, new DueItem { Key = "t2", Title = "Eggs", Due = wed.Date, DateOnly = true } };
                sam.Studying = "Statics"; sam.StudyingUntil = wed.AddMinutes(20);
                Share.Save(dir, sam);
                var alex = new SharePeer { Id = Share.FileId("Alex"), Name = "Alex", Updated = wed };
                alex.Ticked.Add("share:samf:t1");
                Share.Save(dir, alex);

                Eq(Share.FileId("Sam F."), "samf");
                var seenByAlex = Share.ReadOthers(dir, "alex");
                Eq(seenByAlex.Count, 1);
                Eq(seenByAlex[0].StudyingNow(wed), true);
                var items = Share.SharedItems(seenByAlex, new[] { "groceries" }, new HashSet<string>());
                Eq(items.Count, 2);
                Eq(items[1].Due, wed.Date);
                Eq(Share.SharedItems(seenByAlex, new[] { "Home" }, new HashSet<string>()).Count, 0);

                var seenBySam = Share.ReadOthers(dir, "samf");
                Eq(string.Join(",", Share.TickedByOthers(seenBySam, "samf")), "t1");
                Eq(Share.Parse("{\"app\":\"Other\"}"), null);
            }
            finally { System.IO.Directory.Delete(dir, true); }
        });
        Case("Habit description survives a save", () =>
        {
            var t = new TaskList();
            t.Habits.Add(new Habit { Name = "Water", Description = "with meals\tand between", Kind = "count", Target = 8 });
            TaskList back = TaskList.Parse(t.Serialize());
            Eq(back.Habits[0].Description, "with meals\tand between");
            Eq(back.Habits[0].Target, 8);
        });
        Case("Undated done tasks are cleared a week later", () =>
        {
            var t = new TaskList();
            DueItem i = QuickAdd.Parse("Fix bike", wed);
            t.Items.Add(i);
            t.SetDone(i, true, wed);
            t.Prune(wed.AddDays(3));
            Eq(t.Items.Count, 1);
            t = TaskList.Parse(t.Serialize());
            t.Prune(wed.AddDays(9));
            Eq(t.Items.Count, 0);
        });

        Case("Lists: tags join existing lists, rename and delete keep tasks", () =>
        {
            var t = new TaskList();
            Eq(string.Join(",", t.AllLists()), "To-do,Home,Errands,Groceries,Personal,Waiting on,Someday");
            DueItem g = t.Add("Groceries #ERRANDS-x", wed);
            Eq(g.Course, "ERRANDS x");
            DueItem h = t.Add("Fix door #home", wed);
            Eq(h.Course, "Home");
            DueItem i = t.Add("Call mom", wed, "Personal");
            Eq(i.Course, "Personal");
            DueItem j = t.Add("Thing", wed, "To-do");
            Eq(j.Course, "");
            Eq(j.List, "To-do");
            Eq(t.AddList("home"), null);
            Eq(t.AddList(" Car & bike! "), "Car bike");
            Eq(t.RenameList("Home", "House"), true);
            Eq(h.Course, "House");
            Eq(t.RenameList("House", "errands"), false);
            t.DeleteList("House");
            Eq(h.List, "To-do");
            TaskList back = TaskList.Parse(t.Serialize());
            Eq(string.Join(",", back.AllLists()), string.Join(",", t.AllLists()));
        });
        Case("Describe types a task back the same way", () =>
        {
            var t = new TaskList();
            foreach (string text in new[] { "Groceries sat 9am weekly #errands", "Lab report 12/30", "Essay tomorrow 11:59", "Fix bike #home", "Pay rent 1/1/2027 monthly", "Call mom today" })
            {
                DueItem a = t.Add(text, wed);
                DueItem b = QuickAdd.Parse(QuickAdd.Describe(a, wed), wed);
                Eq(b.Title, a.Title); Eq(b.Due, a.Due); Eq(b.DateOnly, a.DateOnly); Eq(b.Repeat, a.Repeat); Eq(b.Course, a.Course);
            }
        });
        Case("Edit, move, reschedule and undo", () =>
        {
            var t = new TaskList();
            DueItem a = t.Add("Groceries sat #errands", wed);
            string before = t.Snapshot();
            t.Edit(a, "Groceries and gas sun 10am #errands", wed);
            Eq(a.Title, "Groceries and gas");
            Eq(a.Due, new DateTime(2026, 12, 20, 10, 0, 0));
            t.MoveTo(a, "home");
            Eq(a.Course, "Home");
            t.SetDue(a, new DateTime(2026, 12, 17));
            Eq(a.Due, new DateTime(2026, 12, 17, 10, 0, 0));
            t.SetDue(a, null);
            Eq(a.Due.HasValue, false);
            t.Remove(a);
            Eq(t.Items.Count, 0);
            t.Restore(before);
            Eq(t.Items.Single().Title, "Groceries");
            Eq(t.Items.Single().Course, "Errands");
        });

        Case("Free-time ideas: study first, then to-dos, then the basics", () =>
        {
            DateTime noonish = new DateTime(2026, 12, 16, 12, 3, 0);
            var gap = new Gap { Start = new DateTime(2026, 12, 16, 12, 0, 0), End = new DateTime(2026, 12, 16, 13, 30, 0) };
            var due = new List<DueItem>
            {
                new DueItem { Key = "c1", Title = "HW 3", Source = "Canvas", Kind = "assignment", Due = new DateTime(2026, 12, 16, 23, 59, 0) },
                new DueItem { Key = "l1", Title = "Statics exam", Source = "Lyceum", Kind = "exam", Due = new DateTime(2026, 12, 18) },
                new DueItem { Key = "l2", Title = "7 flashcards to review", Course = "Statics", Source = "Lyceum", Kind = "review", Due = new DateTime(2026, 12, 16) },
                new DueItem { Key = "t1", Title = "Groceries", Source = "Dayline", Course = "Errands" }
            };
            List<GapIdea> ideas = FreeTime.Ideas(gap, due, noonish);
            Eq(ideas[0].Title, "Study for Statics exam");
            Eq(ideas[0].Minutes, 50);
            Eq(ideas[1].Title, "Work on HW 3");
            Eq(ideas.Any(i => i.Kind == "review"), true);
            Eq(ideas.Any(i => i.Kind == "task" && i.Title == "Groceries"), true);
            Eq(ideas.Any(i => i.Title == "Lunch"), true);
            PlanBlock b = FreeTime.Plan(gap, ideas[0], noonish);
            Eq(b.Start, new DateTime(2026, 12, 16, 12, 5, 0));
            Eq(b.End, new DateTime(2026, 12, 16, 12, 55, 0));
            PlanBlock whole = FreeTime.Plan(gap, ideas.Last(), noonish);
            Eq(whole.End, gap.End);
            var t = new TaskList();
            t.Blocks.Add(b);
            TaskList back = TaskList.Parse(t.Serialize());
            Eq(back.Blocks.Single().Title, "Study for Statics exam");
            Eq(back.Blocks.Single().End, b.End);
            Eq(back.BlocksOn(noonish).Count, 1);
            List<Gap> left = Gaps.Find(new[] { b.ToEvent(), new CalEvent { Start = gap.End, End = gap.End.AddHours(1) } }, noonish, 30);
            Eq(left.Single().Start, b.End);
        });

        Case("Prefix capture, parts of the day and someday", () =>
        {
            var t = new TaskList();
            Eq(t.Add("g milk", wed).Course, "Groceries");
            Eq(t.Add("g milk", wed).Title, "milk");
            Eq(t.Add("e return library book", wed).Course, "Errands");
            Eq(t.Add("h fix sink", wed).Course, "Home");
            Eq(t.Add("a book to read", wed).Title, "a book to read");
            Eq(t.Add("x marks the spot", wed).Title, "x marks the spot");
            DueItem ev = t.Add("Call mom this evening", wed);
            Eq(ev.Title, "Call mom");
            Eq(ev.Due, new DateTime(2026, 12, 16, 18, 0, 0));
            Eq(t.Add("Grocery shopping Sat morning #errands", wed).Due, new DateTime(2026, 12, 19, 9, 0, 0));
            DueItem sd = t.Add("Learn guitar someday", wed);
            Eq(sd.Title, "Learn guitar");
            Eq(sd.List, "Someday");
            Eq(TaskList.IsParked(sd), true);
        });

        Case("Week planner: free time, summary, course times and notes", () =>
        {
            DateTime mon = new DateTime(2026, 12, 14);
            Eq(Week.StartOf(new DateTime(2026, 12, 16, 9, 0, 0)), mon);
            Eq(Week.StartOf(new DateTime(2026, 12, 20)), mon);
            var evs = new List<CalEvent>();
            foreach (int d in new[] { 0, 2, 4 })
                evs.Add(new CalEvent { Title = "EGR 211 Statics", Location = "Engineering 204", Start = mon.AddDays(d).AddHours(11), End = mon.AddDays(d).AddHours(11).AddMinutes(50) });
            evs.Add(new CalEvent { Title = "Physics lab", Start = mon.AddHours(13), End = mon.AddHours(15) });
            evs.Add(new CalEvent { Title = "Holiday", AllDay = true, Start = mon, End = mon.AddDays(1) });
            Eq(Week.FreeBetween(evs, mon.AddHours(8), mon.AddHours(18)), TimeSpan.FromMinutes(600 - 50 - 120));
            CourseTimes t = CourseTimes.Find(evs, new[] { "Statics", "EGR 211" }, mon.AddDays(1));
            Eq(t.Pattern.StartsWith("Mon, Wed, Fri "), true);
            Eq(t.Place, "Engineering 204");
            Eq(t.Next.Start, mon.AddDays(2).AddHours(11));
            Eq(CourseTimes.Matches("Physics lab", new[] { "Physics II" }), true);
            Eq(t.Short, "MWF 11:00");
            Eq(CourseTimes.SameSubject("Diff Eq", "Differential Equations"), true);
            Eq(CourseTimes.SameSubject("Physics", "Physics II"), true);
            Eq(CourseTimes.SameSubject("Chemistry", "Calculus III"), false);
            Eq(CourseTimes.SameSubject("Statics", "Statistics"), false);
            Eq(CourseTimes.Matches("Astrophysics", new[] { "Physics" }), false);
            Eq(Week.Summary(evs, new[] { new DueItem { Kind = "assignment" }, new DueItem { Kind = "exam", Due = mon.AddDays(5) } }), "4 events, 1 thing due, exam on Saturday");
            var tl = new TaskList();
            tl.SetNote("Statics", "Office hours Tue 2:00\nBring a calculator");
            Eq(TaskList.Parse(tl.Serialize()).NoteFor("statics"), "Office hours Tue 2:00\nBring a calculator");
        });

        Case("Lyceum deck counts", () =>
        {
            DateTime now = new DateTime(2026, 12, 16, 12, 0, 0);
            long ms = (long)(now.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            string srs = "{\\\"a\\\":{\\\"due\\\":" + (ms - 1000) + ",\\\"interval\\\":30},\\\"b\\\":{\\\"due\\\":" + (ms + 99999999) + ",\\\"interval\\\":2},\\\"c\\\":{\\\"due\\\":" + (ms - 5) + ",\\\"interval\\\":1}}";
            string json = "{\"subject\":\"staticsmaster\",\"storage\":{\"hub_x\":\"{\\\"srs\\\":" + srs + "}\"}}";
            LyceumDeck d = Lyceum.ParseDeck(json, now);
            Eq(d.Course, "Statics");
            Eq(d.Total, 3);
            Eq(d.Due, 2);
            Eq(d.Known, 1);
        });

        Case("Task list round-trips", () =>
        {
            var t = new TaskList();
            t.Items.Add(new DueItem { Key = "t1", Title = "A\ttab", Due = new DateTime(2026, 12, 18, 23, 59, 0), Course = "Calc" });
            t.Items.Add(new DueItem { Key = "t2", Title = "B", Due = new DateTime(2026, 12, 19), DateOnly = true, Done = true });
            t.DoneElsewhere.Add("canvas:assignment:9");
            TaskList back = TaskList.Parse(t.Serialize());
            Eq(back.Items.Count, 2);
            Eq(back.Items[0].Title, "A\ttab");
            Eq(back.Items[0].Due, new DateTime(2026, 12, 18, 23, 59, 0));
            Eq(back.Items[0].Course, "Calc");
            Eq(back.Items[1].DateOnly, true);
            Eq(back.Items[1].Done, true);
            Eq(back.DoneElsewhere.Contains("canvas:assignment:9"), true);
        });

        Case("Due list hides done and far-off items, overdue first", () =>
        {
            var items = new List<DueItem>
            {
                new DueItem { Key = "a", Title = "Later", Due = wed.AddDays(20) },
                new DueItem { Key = "b", Title = "Soon", Due = wed.AddHours(5) },
                new DueItem { Key = "c", Title = "Late", Due = wed.AddDays(-1) },
                new DueItem { Key = "d", Title = "Done", Due = wed.AddHours(1), Done = true },
                new DueItem { Key = "e", Title = "Inbox" }
            };
            Eq(string.Join(",", DueList.Upcoming(items, wed, 7).Select(i => i.Title)), "Late,Soon,Inbox");
        });
        Case("Due wording", () =>
        {
            Eq(DueList.When(new DueItem { Due = new DateTime(2026, 12, 16, 23, 59, 0) }, wed), "today 11:59 PM");
            Eq(DueList.When(new DueItem { Due = new DateTime(2026, 12, 18), DateOnly = true }, wed), "Fri");
            Eq(DueList.When(new DueItem { Due = new DateTime(2026, 12, 14), DateOnly = true }, wed), "2 days late");
        });

        Case("Free gaps between classes", () =>
        {
            var ev = new List<CalEvent>
            {
                E(10, 0, 10, 50), E(11, 0, 11, 50), E(13, 0, 15, 50), E(19, 0, 20, 0)
            };
            List<Gap> g = Gaps.Find(ev, wed, 30);
            Eq(g.Count, 2);
            Eq(g[0].Start, new DateTime(2026, 12, 16, 11, 50, 0));
            Eq(g[0].End, new DateTime(2026, 12, 16, 13, 0, 0));
            Eq(g[1].Start, new DateTime(2026, 12, 16, 15, 50, 0));
            Eq(Gaps.BusyTime(ev, wed).TotalMinutes, 50 + 50 + 170 + 60.0);
        });

        Case("Canvas planner items become due items", () =>
        {
            Zones.Local = TimeZoneInfo.FindSystemTimeZoneById("Central Standard Time");
            var courses = CanvasLms.ParseCourses("[{\"id\":42,\"name\":\"Differential Equations\",\"course_code\":\"MATH 331\"},{\"id\":7,\"name\":\"Old\",\"access_restricted_by_date\":true}]");
            Eq(courses.Count, 1);
            string planner = "[" +
                "{\"plannable_type\":\"assignment\",\"plannable_id\":901,\"course_id\":42,\"plannable_date\":\"2026-12-17T05:59:00Z\",\"plannable\":{\"title\":\"HW 3\",\"due_at\":\"2026-12-17T05:59:00Z\"},\"submissions\":{\"submitted\":false},\"html_url\":\"/courses/42/assignments/901\"}," +
                "{\"plannable_type\":\"quiz\",\"plannable_id\":5,\"course_id\":42,\"plannable_date\":\"2026-12-18T15:00:00Z\",\"plannable\":{\"title\":\"Quiz 4\"},\"submissions\":{\"submitted\":true}}," +
                "{\"plannable_type\":\"announcement\",\"plannable_id\":6,\"plannable\":{\"title\":\"Hi\"},\"plannable_date\":\"2026-12-18T15:00:00Z\"}]";
            List<DueItem> items = CanvasLms.ParsePlanner(planner, "https://fhu.instructure.com", courses);
            Eq(items.Count, 2);
            Eq(items[0].Title, "HW 3");
            Eq(items[0].Course, "MATH 331");
            Eq(items[0].Due, new DateTime(2026, 12, 16, 23, 59, 0));
            Eq(items[0].Url, "https://fhu.instructure.com/courses/42/assignments/901");
            Eq(items[0].Done, false);
            Eq(items[1].Kind, "quiz");
            Eq(items[1].Done, true);
        });
        Case("Canvas badges, overrides and dismissed items", () =>
        {
            var courses = new List<CanvasCourse> { new CanvasCourse { Id = 42, Name = "Differential Equations", Code = "MATH 331" } };
            string planner = "[{\"plannable_type\":\"assignment\",\"plannable_id\":7,\"course_id\":42,\"plannable_date\":\"2026-12-14T23:59:00Z\",\"plannable\":{\"title\":\"Lab 4\"},\"submissions\":{\"submitted\":true,\"graded\":true,\"with_feedback\":true,\"late\":true}}," +
                "{\"plannable_type\":\"assignment\",\"plannable_id\":8,\"course_id\":42,\"plannable_date\":\"2026-12-12T23:59:00Z\",\"plannable\":{\"title\":\"HW 2\"},\"submissions\":{\"missing\":true},\"planner_override\":{\"id\":55,\"marked_complete\":false}}," +
                "{\"plannable_type\":\"assignment\",\"plannable_id\":9,\"course_id\":42,\"plannable_date\":\"2026-12-12T23:59:00Z\",\"plannable\":{\"title\":\"Old\"},\"submissions\":false,\"planner_override\":{\"id\":56,\"dismissed\":true}}]";
            List<DueItem> items = CanvasLms.ParsePlanner(planner, "https://fhu.instructure.com", courses);
            Eq(items.Count, 2);
            Eq(items[0].Badges(), "Late, Feedback");
            Eq(items[0].Has("feedback"), true);
            Eq(items[1].Badges(), "Missing");
            Eq(items[1].OverrideId, 55L);
            Eq(items[1].PlannableType, "assignment");
            Eq(items[1].PlannableId, "8");
        });
        Case("Due tonight only after 6 PM", () =>
        {
            var hw = new DueItem { Title = "HW", Due = wed.Date.AddHours(23).AddMinutes(59), Source = "Canvas" };
            var lab = new DueItem { Title = "Lab", Due = wed.Date.AddDays(1).AddHours(17), Source = "Canvas" };
            Eq(DueList.Tonight(new[] { hw, lab }, wed.Date.AddHours(15)).Count, 0);
            Eq(DueList.Tonight(new[] { hw, lab }, wed.Date.AddHours(19)).Count, 1);
            hw.Done = true;
            Eq(DueList.Tonight(new[] { hw, lab }, wed.Date.AddHours(19)).Count, 0);
        });
        Case("Saved values round-trip", () =>
        {
            var t = new TaskList();
            t.Set("feedback.seen", "a|b");
            Eq(TaskList.Parse(t.Serialize()).Get("feedback.seen"), "a|b");
        });
        Case("Inline tokens: length, priority, place, do date", () =>
        {
            DueItem i = QuickAdd.Parse("Return library book ~30m !high @library start tue fri #errands", wed);
            Eq(i.Title, "Return library book");
            Eq(i.Minutes, 30);
            Eq(i.Priority, 1);
            Eq(i.Place, "Library");
            Eq(i.Start, wed.Date.AddDays(6));
            Eq(i.Due, wed.Date.AddDays(2));
            Eq(i.Course, "Errands");
            Eq(QuickAdd.Parse("Essay draft ~1h30m", wed).Minutes, 90);
            Eq(QuickAdd.Parse("Read ch 4 ~2h", wed).Minutes, 120);
            DueItem back = TaskList.Parse(new TaskList { Items = { i } }.Serialize()).Items[0];
            Eq(back.Minutes, 30); Eq(back.Priority, 1); Eq(back.Place, "Library"); Eq(back.Start, wed.Date.AddDays(6));
            DueItem again = QuickAdd.Parse(QuickAdd.Describe(i, wed), wed);
            Eq(again.Minutes, 30); Eq(again.Place, "Library"); Eq(again.Start, i.Start); Eq(again.Due, i.Due);
        });
        Case("Do date hides an item until it starts", () =>
        {
            DueItem paper = QuickAdd.Parse("Paper start mon 12/30", wed);
            Eq(DueList.Upcoming(new[] { paper }, wed, 7).Count, 0);
            Eq(DueList.Upcoming(new[] { paper }, paper.Start.Value.AddHours(9), 7).Count, 1);   // far deadline, but started
            Eq(DueList.ForToday(paper, paper.Start.Value.AddHours(9)), true);
        });
        Case("Fit check adds estimates against free time", () =>
        {
            DateTime at = wed.Date.AddHours(18);
            var items = new[] { QuickAdd.Parse("Laundry today ~1h", at), QuickAdd.Parse("Problem set today ~3h", at), QuickAdd.Parse("Later fri ~5h", at) };
            var events = new List<CalEvent> { new CalEvent { Title = "Dinner", Start = at.AddHours(1), End = at.AddHours(2) } };
            FitCheck f = FitCheck.For(items, events, at, TimeSpan.FromHours(22));
            Eq(f.NeedMinutes, 240);
            Eq(f.FreeMinutes, 180);
            Eq(f.Over, true);
            Eq(f.Note().StartsWith("1 hr over"), true);
        });
        Case("Today's highlight lasts one day", () =>
        {
            var t = new TaskList();
            DueItem i = t.Add("Finish lab", wed);
            t.SetHighlight(i, wed);
            Eq(t.HighlightKey(wed), i.Key);
            Eq(t.HighlightKey(wed.AddDays(1)), null);
        });
        Case("Habits are read from plain words", () =>
        {
            Habit gym = Habit.Parse("Gym 3x a week", wed);
            Eq(gym.Name, "Gym"); Eq(gym.PerWeek, 3); Eq(gym.Kind, "check");
            Habit water = Habit.Parse("8 glasses of water", wed);
            Eq(water.Name, "Water"); Eq(water.Kind, "count"); Eq(water.Target, 8); Eq(water.Unit, "glasses");
            Habit read = Habit.Parse("Read 20 min every evening", wed);
            Eq(read.Name, "Read"); Eq(read.Kind, "timer"); Eq(read.Target, 20); Eq(read.Part, "evening");
            Habit stretch = Habit.Parse("Stretch every other day", wed);
            Eq(stretch.EveryDays, 2);
            Habit drink = Habit.Parse("Energy drink since", wed);
            Eq(drink.Kind, "since"); Eq(drink.Name, "Energy drink");
        });
        Case("Habit streaks hold through rest days", () =>
        {
            DateTime d0 = wed.Date.AddDays(-10);
            var h = new Habit { Name = "Bible reading", Created = d0 };
            for (int i = 0; i < 10; i++) if (i != 4) h.Add(d0.AddDays(i), 1);
            h.Rest.Add(d0.AddDays(4));
            Eq(h.StreakAt(wed.Date), 9);                 // today not done yet doesn't break it
            h.Add(wed.Date, 1);
            Eq(h.StreakAt(wed.Date), 10);
            h.Log.Remove(d0.AddDays(7));
            Eq(h.StreakAt(wed.Date), 3);
            Eq(h.BestStreak(wed.Date), 6);
        });
        Case("Flexible weekly targets count weeks", () =>
        {
            DateTime mon = wed.Date.AddDays(-2);
            var h = new Habit { Name = "Gym", PerWeek = 3, Created = mon.AddDays(-14) };
            foreach (int back in new[] { 14, 12, 10, 7, 5, 3 }) h.Add(mon.AddDays(-back), 1);
            h.Add(mon, 1);
            Eq(h.StreakAt(wed.Date), 2);                 // last two full weeks; this week is still going
            Eq(h.Progress(wed.Date), "1 of 3 this week");
            Eq(h.DueToday(wed.Date), true);
        });
        Case("Counted habits and days-since", () =>
        {
            Habit water = Habit.Parse("Water 8 a day", wed);
            water.Add(wed, 1); water.Add(wed, 1);
            Eq(water.Progress(wed), "2 of 8");
            Eq(water.Met(wed), false);
            Habit drink = Habit.Parse("Energy drink since", wed.AddDays(-12));
            Eq(drink.StreakText(wed), "12 days");
            drink.Reset(wed);
            Eq(drink.StreakAt(wed), 0);
            Eq(drink.BestStreak(wed), 12);
        });
        Case("Habits round-trip through the task file", () =>
        {
            var t = new TaskList();
            Habit h = Habit.Parse("Read 20 min evening", wed);
            h.Add(wed, 15); h.Rest.Add(wed.Date.AddDays(-1)); h.Notes[wed.Date] = "ch 3, good";
            t.Habits.Add(h);
            Habit back = TaskList.Parse(t.Serialize()).Habits.Single();
            Eq(back.Name, "Read"); Eq(back.Target, 20); Eq(back.On(wed), 15); Eq(back.Rested(wed.Date.AddDays(-1)), true); Eq(back.Notes[wed.Date], "ch 3, good");
        });
        Case("Shopping lists sort by aisle and pasted lists split", () =>
        {
            Eq(Aisles.For("Milk"), "Dairy and eggs");
            Eq(Aisles.For("peanut butter"), "Pantry");
            Eq(Aisles.For("Ice cream"), "Frozen");
            Eq(Aisles.For("bananas"), "Produce");
            Eq(Aisles.For("Paper towels"), "Household");
            Eq(Aisles.For("birthday card"), "Other");
            var t = new TaskList();
            Eq(Aisles.On(t, "Groceries"), true);
            Eq(Aisles.On(t, "Home"), false);
            t.Set("aisles:Groceries", "0");
            Eq(Aisles.On(t, "Groceries"), false);
            Eq(string.Join("|", Aisles.Lines("- milk\r\n* eggs\n\n1. bread\n[ ] coffee\n• apples")), "milk|eggs|bread|coffee|apples");
        });
        Case("Spaced review moves along 1, 3, 7, 14, 30 days", () =>
        {
            var t = new TaskList();
            DueItem r = Spaced.Add(t, "Ch 4 kinematics", wed, "Study");
            Eq(r.Due.Value, wed.Date.AddDays(1));
            Eq(Spaced.Text(r), "review 1 of 5");
            t.SetDone(r, true, wed.AddDays(1));
            Eq(r.Done, false);
            Eq(r.Due.Value, wed.Date.AddDays(3));
            Eq(Spaced.Text(r), "review 2 of 5");
            DueItem back = TaskList.Parse(t.Serialize()).Items.Single();
            Eq(Spaced.Step(back), 1);
            t.Edit(r, QuickAdd.Describe(r, wed), wed);
            Eq(Spaced.Is(r), true);
            for (int i = 0; i < 4; i++) t.SetDone(r, true, wed.AddDays(10 + i));
            Eq(r.Done, true);
        });
        Case("Routines parse, total and round-trip", () =>
        {
            Routine r = Routine.Parse("Morning: shower 10, breakfast 15 min, pack bag 5m, pray");
            Eq(r.Name, "Morning");
            Eq(r.Steps.Count, 4);
            Eq(r.Steps[1].Item1, "Breakfast");
            Eq(r.Steps[3].Item2, 5);
            Eq(r.Total, 35);
            Eq(r.FinishAt(wed, 0, TimeSpan.FromMinutes(10)), wed.AddMinutes(35));
            var t = new TaskList();
            t.Routines.Add(r);
            Routine back = TaskList.Parse(t.Serialize()).Routines.Single();
            Eq(back.Describe(), "Morning: Shower 10, Breakfast 15, Pack bag 5, Pray 5");
        });
        Case("Repeat after done, nag and waiting on", () =>
        {
            var t = new TaskList();
            DueItem f = t.Add("Replace HVAC filter every 90 days after done", wed);
            Eq(f.Title, "Replace HVAC filter");
            Eq(f.Repeat, "after:90");
            Eq(Spaced.Text(f), "repeats every 3 months after done");
            t.SetDone(f, true, wed.AddDays(10));
            Eq(f.Due.Value, wed.Date.AddDays(100));
            DueItem o = t.Add("Oil change every 3 months", wed);
            t.SetDone(o, true, wed.AddDays(5));
            Eq(o.Due.Value, wed.Date.AddDays(90));
            DueItem n = t.Add("Take out trash today 7pm nag", wed);
            Eq(n.Nag, true);
            Eq(n.Title, "Take out trash");
            DueItem w = t.Add("waiting on refund from Amazon", wed);
            Eq(w.List, TaskList.Waiting);
            Eq(w.Title, "Refund from Amazon");
            TaskList back = TaskList.Parse(t.Serialize());
            Eq(back.Items.Single(x => x.Key == n.Key).Nag, true);
            Eq(back.Items.Single(x => x.Key == w.Key).Added.Value, wed.Date);
            Eq(QuickAdd.Describe(f, wed).Contains("every 3 months after done"), true);
            Eq(QuickAdd.Parse(QuickAdd.Describe(f, wed), wed).Repeat, "after:90");
        });
        Case("Heads-up five minutes before an event", () =>
        {
            var ev = new List<CalEvent> { new CalEvent { Title = "Physics", Location = "Room 204", Start = wed.AddMinutes(4), End = wed.AddMinutes(54) } };
            Eq(HeadsUp.For(ev, wed), "Physics in 4 min, Room 204");
            Eq(HeadsUp.For(ev, wed.AddMinutes(-10)), null);
            Eq(HeadsUp.For(ev, wed.AddMinutes(5)), null);
        });
        Case("Weather line from an Open-Meteo forecast", () =>
        {
            string json = "{\"hourly\":{\"time\":[\"2026-12-16T10:00\",\"2026-12-16T11:00\",\"2026-12-16T14:00\",\"2026-12-16T15:00\"],\"temperature_2m\":[51.6,53,55,54],\"precipitation_probability\":[5,10,30,70],\"weather_code\":[2,3,3,61]}}";
            List<Weather.Hour> hours = Weather.ParseHours(json);
            Eq(hours.Count, 4);
            var ev = new List<CalEvent> { new CalEvent { Title = "Physics", Location = "Room 204", Start = wed.Date.AddHours(15), End = wed.Date.AddHours(16) } };
            Eq(Weather.Line(hours, ev, wed.Date.AddHours(10).AddMinutes(30)), "52°, partly cloudy. Rain likely around 3:00 PM, bring an umbrella to Physics.");
            Eq(Weather.Line(hours, ev, wed.Date.AddDays(1)), null);
        });
        Case("Replan moves slipped tasks to tomorrow", () =>
        {
            var t = new TaskList();
            DueItem a1 = t.Add("Call bank today 9am", wed);
            DueItem a2 = t.Add("Fold laundry today", wed);
            DueItem a3 = t.Add("Dinner today 6pm", wed);
            Eq(t.Replan(wed), 2);
            Eq(a1.Due.Value, wed.Date.AddDays(1).AddHours(9));
            Eq(a2.Due.Value, wed.Date.AddDays(1));
            Eq(a3.Due.Value, wed.Date.AddHours(18));
        });
        Case("Google Tasks merge both ways", () =>
        {
            var t = new TaskList();
            DueItem milk = t.Add("g milk", wed);
            DueItem call = t.Add("Call mom tomorrow 5pm", wed);
            var lists = new List<GoogleTasks.GList> { new GoogleTasks.GList { Id = "L1", Title = "My Tasks" }, new GoogleTasks.GList { Id = "L2", Title = "groceries" } };
            var remote = new List<GoogleTasks.GTask> { new GoogleTasks.GTask { Id = "a", ListId = "L2", Title = "Eggs" }, new GoogleTasks.GTask { Id = "old", ListId = "L1", Title = "Done long ago", Done = true } };
            GoogleTasks.Plan p = GoogleTasks.Merge(t, lists, remote, wed);
            Eq(p.Pulled, 1);
            Eq(t.Items.Single(i => i.Title == "Eggs").List, "Groceries");
            Eq(t.Items.Any(i => i.Title == "Done long ago"), false);
            Eq(p.Create.Count, 2);
            Eq(p.NewLists.Count, 0);
            GoogleTasks.Remember(t, milk, "m", "L2");
            GoogleTasks.Remember(t, call, "c", "L1");
            // Round two: Google ticked eggs and moved the call a day; here milk was renamed and eggs untouched.
            remote = new List<GoogleTasks.GTask>
            {
                new GoogleTasks.GTask { Id = "a", ListId = "L2", Title = "Eggs", Done = true },
                new GoogleTasks.GTask { Id = "m", ListId = "L2", Title = milk.Title },
                new GoogleTasks.GTask { Id = "c", ListId = "L1", Title = "Call mom", Due = wed.Date.AddDays(2) },
            };
            milk.Title = "Whole milk";
            p = GoogleTasks.Merge(t, lists, remote, wed);
            Eq(t.Items.Single(i => i.GoogleId == "a").Done, true);
            Eq(call.Due.Value, wed.Date.AddDays(2));
            Eq(call.List, TaskList.Inbox);
            Eq(p.Update.Count, 1);
            Eq(p.Update[0].Title, "Whole milk");
            GoogleTasks.Sent(milk);
            // Round three: milk deleted here, call deleted in Google.
            t.Remove(milk);
            remote.RemoveAll(g => g.Id == "c");
            p = GoogleTasks.Merge(t, lists, remote, wed);
            Eq(p.Delete.Single().Id, "m");
            Eq(t.Items.Any(i => i.GoogleId == "c"), false);
            Eq(TaskList.Parse(t.Serialize()).Items.Single(i => i.GoogleId == "a").GoogleList, "L2");
            Eq(GoogleTasks.Query("GET /?state=x&code=4%2F0Ab HTTP/1.1")["code"], "4/0Ab");
            Eq(GoogleTasks.Body(new DueItem { Title = "Say \"hi\"", Due = wed }), "{\"title\":\"Say \\\"hi\\\"\",\"status\":\"needsAction\",\"due\":\"2026-12-16T00:00:00.000Z\",\"completed\":null}");
        });
        Case("Bible toolkit feed and write-back", () =>
        {
            string json = "{\"version\":1,\"updated\":\"2026-12-16T07:00:00\",\"plan\":{\"name\":\"Bible in a year\",\"today\":\"Genesis 1-3\",\"behind\":2},"
                + "\"verse\":{\"ref\":\"Ps 119:105\",\"text\":\"Your word is a lamp\"},"
                + "\"items\":[{\"id\":\"r1\",\"title\":\"Read Genesis 1-3\",\"due\":\"2026-12-16\",\"kind\":\"reading\",\"minutes\":15},"
                + "{\"id\":\"m1\",\"title\":\"Review Ps 119:105\",\"due\":\"2026-12-16\",\"time\":\"21:00\",\"kind\":\"memory\",\"done\":true},{\"title\":\"no id\"}]}";
            BibleToolkit.Feed f = BibleToolkit.Parse(Json.Parse(json));
            Eq(f.Items.Count, 2);
            Eq(f.Today, "Genesis 1-3");
            Eq(f.Behind, 2);
            Eq(f.Verse, "Ps 119:105 · Your word is a lamp");
            Eq(f.Items[0].Key, "bible:r1");
            Eq(f.Items[0].Course, "Bible in a year");
            Eq(f.Items[0].Minutes, 15);
            Eq(f.Items[1].Due.Value, new DateTime(2026, 12, 16, 21, 0, 0));
            Eq(f.Items[1].Done, true);
            Eq(DueList.Shows("school", f.Items[0]), false);
            Eq(DueList.Shows("life", f.Items[0]), true);
            Eq(BibleToolkit.Back(new[] { "bible:r1", "canvas:a:1", "bible:m\"1" }, wed), "{\"version\":1,\"updated\":\"2026-12-16T10:20:00\",\"done\":[\"m\\\"1\",\"r1\"]}");
        });
        Case("Done log feeds the review", () =>
        {
            var t = new TaskList();
            DueItem a1 = t.Add("Laundry", wed), a2 = t.Add("Dishes", wed);
            t.SetDone(a1, true, wed.AddHours(1));
            t.SetDone(a2, true, wed.AddHours(2));
            var hw = new DueItem { Key = "canvas:a:1", Title = "HW 2", Course = "MATH 331", Source = "Canvas", Due = wed.AddDays(-1) };
            t.SetDone(hw, true, wed.AddHours(3));
            Eq(t.DoneLog.Count, 3);
            Eq(t.DoneLog.Single(d => d.Key == hw.Key).Late, true);
            t.SetDone(a2, false, wed.AddHours(4));
            Eq(t.DoneLog.Count, 2);
            Review.AddFocus(t, wed, 25); Review.AddFocus(t, wed, 25);
            Eq(Review.FocusByDay(t)[wed.Date], 50);
            List<string> bests = Review.Bests(TaskList.Parse(t.Serialize()), wed);
            Eq(bests.Any(b => b.StartsWith("Most done in a day: 2")), true);
            Eq(bests.Any(b => b.StartsWith("Most focus in a day: 50 min")), true);
            var rate = Review.OnTime(t, wed.AddDays(-30)).Single();
            Eq(rate.Item1, "MATH 331"); Eq(rate.Item2, 0); Eq(rate.Item3, 1);
            Eq(Review.Term(new DateTime(2026, 11, 4)).Item1, "Fall 2026");
            Eq(Review.Recap(t, wed).First().Item2, "2");
        });
        Case("Canvas address is normalized", () =>
        {
            string err;
            Eq(CanvasLms.NormalizeSite("fhu.instructure.com/courses/1", out err), "https://fhu.instructure.com");
            Eq(CanvasLms.NormalizeSite("http://evil.example", out err), null);
            Eq(CanvasLms.IsCanvasFeed("https://fhu.instructure.com/feeds/calendars/user_abc.ics"), true);
        });

        Case("Lyceum tests, flashcards and assignments", () =>
        {
            long nowMs = (long)(wed.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            string hub = "{\"tests\":[{\"id\":\"t1\",\"name\":\"Statics exam 3\",\"date\":\"2026-12-19\",\"topics\":[]}],\"srs\":{\"1\":{\"box\":1,\"due\":" + (nowMs - 1000) + "},\"2\":{\"box\":2,\"due\":" + (nowMs + 86400000) + "}}}";
            string ui = "{\"assign\":[{\"id\":\"a1\",\"title\":\"Truss set\",\"due\":\"2026-12-18\"}]}";
            string json = "{\"lyceumSync\":1,\"subject\":\"staticsmaster\",\"storage\":{\"hub_studio\":" + Q(hub) + ",\"lyceum_ui\":" + Q(ui) + "}}";
            List<DueItem> items = Lyceum.ParseSubject(json, wed);
            DueItem exam = items.Single(i => i.Kind == "exam");
            Eq(exam.Title, "Statics exam 3");
            Eq(exam.Course, "Statics");
            Eq(exam.Due, new DateTime(2026, 12, 19));
            Eq(items.Single(i => i.Kind == "review").Title, "1 flashcard to review");
            Eq(items.Single(i => i.Kind == "assignment").Due, new DateTime(2026, 12, 18));
        });
        Case("Lyceum file with no study data gives nothing", () =>
        {
            string json = "{\"lyceumSync\":1,\"subject\":\"chemmaster\",\"storage\":{\"lyceum_ui\":\"{\\\"assign\\\":[]}\",\"ls_mirror\":\"{}\"}}";
            Eq(Lyceum.ParseSubject(json, wed).Count, 0);
        });        Case("Lyceum summary: only the courses you take, due cards per course", () =>
        {
            string json = @"{""kind"":""lyceum-summary"",""version"":1,""updatedAt"":""2026-12-16T15:00:00Z"",""coursesChosen"":true,
                ""courses"":[{""id"":""p1"",""name"":""Physics 1"",""subject"":""Physics"",""appId"":""physicsmaster"",""taking"":true,""due"":5,""cards"":98,""rated"":20,""known"":4},
                             {""id"":""p2"",""name"":""Physics 2"",""subject"":""Physics"",""appId"":""physicsmaster"",""taking"":false,""due"":3,""cards"":null,""rated"":3,""known"":0},
                             {""id"":""st"",""name"":""Statics"",""subject"":""Engineering Mechanics"",""appId"":""staticsmaster"",""taking"":true,""due"":0,""cards"":null,""rated"":7,""known"":1}],
                ""items"":[{""id"":""t1"",""appId"":""physicsmaster"",""course"":""p1"",""courseName"":""Physics 1"",""type"":""test"",""name"":""Exam 2"",""date"":""2026-12-22""},
                           {""id"":""t2"",""appId"":""physicsmaster"",""course"":""p2"",""courseName"":""Physics 2"",""type"":""test"",""name"":""P2 quiz"",""date"":""2026-12-22""},
                           {""id"":""a1"",""appId"":""staticsmaster"",""course"":"""",""subject"":""Engineering Mechanics"",""type"":""assignment"",""name"":""Truss set"",""date"":""2026-12-18""},
                           {""id"":""t0"",""appId"":""staticsmaster"",""course"":""st"",""courseName"":""Statics"",""type"":""test"",""name"":""Old"",""date"":""2026-12-01""}]}";
            Lyceum.Summary s = Lyceum.ParseSummary(json, wed);
            Eq(s.Courses.Count, 2);
            DueItem rev = s.Items.Single(i => i.Kind == "review");
            Eq(rev.Title, "5 flashcards to review");
            Eq(rev.Course, "Physics 1");
            DueItem exam = s.Items.Single(i => i.Kind == "exam");
            Eq(exam.Key, "lyceum:physicsmaster:test:t1");
            Eq(exam.Course, "Physics 1");
            DueItem a = s.Items.Single(i => i.Kind == "assignment");
            Eq(a.Course, "Engineering Mechanics");
            Eq(a.Due, new DateTime(2026, 12, 18));
            Eq(Lyceum.ParseSummary("{\"lyceumSync\":1,\"subject\":\"chemmaster\"}", wed) == null, true);
        });
        Case("Lyceum items open Lyceum at the item", () =>
        {
            Eq(Lyceum.OpenArg("lyceum:physicsmaster:p1:review:2026-12-16"), "physicsmaster:review:p1");
            Eq(Lyceum.OpenArg("lyceum:staticsmaster:review:2026-12-16"), "staticsmaster:review");
            Eq(Lyceum.OpenArg("lyceum:physicsmaster:test:t1797459624322"), "physicsmaster:prepare:t1797459624322");
            Eq(Lyceum.OpenArg("lyceum:staticsmaster:assign:a1"), "staticsmaster:test");
            Eq(Lyceum.OpenArg("canvas:123"), null);
            Eq(Lyceum.OpenArg("lyceum:bad name:test:1"), null);
        });
    }

    static CalEvent E(int h1, int m1, int h2, int m2)
    {
        return new CalEvent { Key = h1 + ":" + m1, Title = "x", Start = new DateTime(2026, 12, 16, h1, m1, 0), End = new DateTime(2026, 12, 16, h2, m2, 0) };
    }

    static string Q(string s) { return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

    static void Eq(object actual, object expected)
    {
        if (!Equals(actual, expected))
            throw new Exception("expected [" + expected + "] but got [" + actual + "]");
    }
}
