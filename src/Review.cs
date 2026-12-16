using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Dayline
{
    // Looking back: personal bests, the year in squares, on-time rates and the term recap.
    // Everything here is worked out from the done log, the focus log and the habits.
    public static class Review
    {
        // Focus minutes per day live in the task file as "focus:yyyy-MM-dd".
        public static Dictionary<DateTime, int> FocusByDay(TaskList t)
        {
            var map = new Dictionary<DateTime, int>();
            foreach (var kv in t.Meta.Where(m => m.Key.StartsWith("focus:", StringComparison.Ordinal)))
            {
                DateTime d;
                int n;
                if (DateTime.TryParseExact(kv.Key.Substring(6), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)
                    && int.TryParse(kv.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) map[d] = n;
            }
            return map;
        }

        public static void AddFocus(TaskList t, DateTime day, int minutes)
        {
            string key = "focus:" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            int had;
            int.TryParse(t.Get(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out had);
            t.Set(key, (had + minutes).ToString(CultureInfo.InvariantCulture));
        }

        public static List<DoneEntry> DoneBetween(TaskList t, DateTime from, DateTime to)
        {
            return t.DoneLog.Where(d => d.At >= from && d.At < to).OrderByDescending(d => d.At).ToList();
        }

        // Small notes like "Most done in a day: 9, on Nov 3".
        public static List<string> Bests(TaskList t, DateTime now)
        {
            var list = new List<string>();
            var perDay = t.DoneLog.GroupBy(d => d.At.Date).Select(g => new { Day = g.Key, N = g.Count() }).OrderByDescending(x => x.N).ThenBy(x => x.Day).FirstOrDefault();
            if (perDay != null && perDay.N > 1) list.Add("Most done in a day: " + perDay.N + ", on " + perDay.Day.ToString("MMM d", CultureInfo.CurrentCulture));
            var focus = FocusByDay(t).OrderByDescending(x => x.Value).FirstOrDefault();
            if (focus.Value > 0) list.Add("Most focus in a day: " + DueList.Length(focus.Value) + ", on " + focus.Key.ToString("MMM d", CultureInfo.CurrentCulture));
            Habit best = t.Habits.Where(h => h.Kind != "since").OrderByDescending(h => h.BestStreak(now)).FirstOrDefault();
            if (best != null && best.BestStreak(now) > 1)
                list.Add("Longest streak: " + best.Name + ", " + best.BestStreak(now) + (best.PerWeek > 0 ? " weeks" : " days"));
            Habit since = t.Habits.Where(h => h.Kind == "since").OrderByDescending(h => h.BestStreak(now)).FirstOrDefault();
            if (since != null && since.BestStreak(now) > 0) list.Add("Longest without " + since.Name.ToLower(CultureInfo.CurrentCulture) + ": " + since.BestStreak(now) + " days");
            int onTimeRun = 0, run = 0;
            foreach (DoneEntry d in t.DoneLog.Where(d => DueItem.IsSchoolSource(d.Source)).OrderBy(d => d.At)) { run = d.Late ? 0 : run + 1; onTimeRun = Math.Max(onTimeRun, run); }
            if (onTimeRun > 2) list.Add("Most school work in a row turned in on time: " + onTimeRun);
            return list;
        }

        // Done count per day for the last 53 weeks, Monday-first columns, for the year in squares.
        public static Dictionary<DateTime, int> Year(TaskList t, DateTime now)
        {
            var map = new Dictionary<DateTime, int>();
            foreach (var g in t.DoneLog.GroupBy(d => d.At.Date)) map[g.Key] = g.Count();
            foreach (Habit h in t.Habits) foreach (var l in h.Log) if (h.Met(l.Key)) { int n; map.TryGetValue(l.Key, out n); map[l.Key] = n + 1; }
            return map;
        }

        // Share of school work finished on time, per course, from what was ticked off.
        public static List<Tuple<string, int, int>> OnTime(TaskList t, DateTime from)
        {
            return t.DoneLog.Where(d => DueItem.IsSchoolSource(d.Source) && d.At >= from && d.Course.Length > 0)
                .GroupBy(d => d.Course)
                .Select(g => Tuple.Create(g.Key, g.Count(d => !d.Late), g.Count()))
                .OrderBy(x => x.Item1).ToList();
        }

        // Spring runs January to May, summer June and July, fall August to December.
        public static Tuple<string, DateTime, DateTime> Term(DateTime now)
        {
            int y = now.Year;
            if (now.Month <= 5) return Tuple.Create("Spring " + y, new DateTime(y, 1, 1), new DateTime(y, 6, 1));
            if (now.Month <= 7) return Tuple.Create("Summer " + y, new DateTime(y, 6, 1), new DateTime(y, 8, 1));
            return Tuple.Create("Fall " + y, new DateTime(y, 8, 1), new DateTime(y + 1, 1, 1));
        }

        // The term so far: busiest week, focus hours, school work turned in, on-time share, top habit.
        public static List<Tuple<string, string>> Recap(TaskList t, DateTime now)
        {
            var term = Term(now);
            DateTime from = term.Item2, to = now < term.Item3 ? now.Date.AddDays(1) : term.Item3;
            var done = t.DoneLog.Where(d => d.At >= from && d.At < to).ToList();
            var rows = new List<Tuple<string, string>>();
            rows.Add(Tuple.Create("Things finished", done.Count.ToString(CultureInfo.CurrentCulture)));
            var school = done.Where(d => DueItem.IsSchoolSource(d.Source)).ToList();
            rows.Add(Tuple.Create("School work turned in", school.Count.ToString(CultureInfo.CurrentCulture)));
            if (school.Count > 0) rows.Add(Tuple.Create("On time", (int)Math.Round(100.0 * school.Count(d => !d.Late) / school.Count) + "%"));
            int focus = FocusByDay(t).Where(f => f.Key >= from && f.Key < to).Sum(f => f.Value);
            rows.Add(Tuple.Create("Focus time", focus > 0 ? DueList.Length(focus) : "None yet"));
            var busiest = done.GroupBy(d => d.At.Date.AddDays(-(((int)d.At.DayOfWeek + 6) % 7))).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (busiest != null) rows.Add(Tuple.Create("Busiest week", "Week of " + busiest.Key.ToString("MMM d", CultureInfo.CurrentCulture) + ", " + busiest.Count() + " done"));
            Habit top = t.Habits.Where(h => h.Kind != "since").OrderByDescending(h => h.Log.Count(l => l.Key >= from && l.Key < to && h.Met(l.Key))).FirstOrDefault();
            if (top != null)
            {
                int n = top.Log.Count(l => l.Key >= from && l.Key < to && top.Met(l.Key));
                if (n > 0) rows.Add(Tuple.Create("Top habit", top.Name + ", " + n + " days"));
            }
            var busiestDay = done.GroupBy(d => d.At.Date).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (busiestDay != null && busiestDay.Count() > 1) rows.Add(Tuple.Create("Busiest day", busiestDay.Key.ToString("dddd, MMM d", CultureInfo.CurrentCulture) + ", " + busiestDay.Count() + " done"));
            return rows;
        }
    }
}
