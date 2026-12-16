using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Dayline
{
    // When a course meets, worked out from the calendar: "Mon, Wed, Fri 11:00 – 11:50 AM".
    public sealed class CourseTimes
    {
        public string Pattern = "";
        public string Short = "";       // "MWF 11:00"
        public string Place = "";
        public CalEvent Next;

        static readonly string[] Names3 = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
        static readonly string[] Letters = { "Su", "M", "T", "W", "Th", "F", "Sa" };

        // "Diff Eq" and "Differential Equations" are the same subject: each word of the short
        // name starts the matching word of the long one.
        public static bool SameSubject(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            string[] x = Words(a), y = Words(b);
            if (x.Length == 0 || y.Length == 0) return false;
            string[] shortW = x.Length <= y.Length ? x : y, longW = x.Length <= y.Length ? y : x;
            if (shortW.Length != longW.Length) return false;
            for (int i = 0; i < shortW.Length; i++)
            {
                string s = shortW[i].Length <= longW[i].Length ? shortW[i] : longW[i];
                string l = shortW[i].Length <= longW[i].Length ? longW[i] : shortW[i];
                if (!l.StartsWith(s, StringComparison.OrdinalIgnoreCase) || (s.Length < 2 && s != l)) return false;
            }
            return true;
        }

        static string[] Words(string s)
        {
            return Regex.Split(s.Trim(), @"[^A-Za-z0-9]+").Where(w => w.Length > 0 && !Regex.IsMatch(w, "^(I{1,3}|IV|V)$")).ToArray();
        }

        // A course matches an event when the event names its code ("EGR 211"), its full name,
        // or its name without a trailing roman numeral ("Physics II" matches "Physics").
        public static bool Matches(string title, IEnumerable<string> names)
        {
            foreach (string raw in names)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string n = raw.Trim();
                if (Contains(title, n)) return true;
                string bare = Regex.Replace(n, @"\s+(I{1,3}|IV|V)$", "");
                if (bare.Length >= 4 && bare != n && Contains(title, bare)) return true;
            }
            return false;
        }

        static bool Contains(string title, string word)
        {
            return Regex.IsMatch(title, @"(^|\W)" + Regex.Escape(word) + @"($|\W)", RegexOptions.IgnoreCase);
        }

        public static CourseTimes Find(IEnumerable<CalEvent> events, IEnumerable<string> names, DateTime now)
        {
            var list = names.ToList();
            List<CalEvent> hits = events.Where(e => !e.AllDay && e.BlockKey == null && Matches(e.Title, list)).OrderBy(e => e.Start).ToList();
            var t = new CourseTimes();
            if (hits.Count == 0) return t;
            t.Next = hits.FirstOrDefault(e => e.End > now);
            var usual = hits.GroupBy(e => e.Start.TimeOfDay.ToString() + "|" + (e.End - e.Start).ToString())
                .OrderByDescending(g => g.Count()).First();
            var order = usual.Select(e => (int)e.Start.DayOfWeek).Distinct().OrderBy(d => d == 0 ? 7 : d).ToList();
            CalEvent one = usual.First();
            t.Pattern = string.Join(", ", order.Select(d => Names3[d])) + " " + Fmt.Range(one.Start, one.End);
            string clock = Fmt.Time(one.Start);
            DateTimeFormatInfo f = CultureInfo.CurrentCulture.DateTimeFormat;
            foreach (string ampm in new[] { f.AMDesignator, f.PMDesignator }) if (ampm.Length > 0 && clock.EndsWith(ampm, StringComparison.Ordinal)) clock = clock.Substring(0, clock.Length - ampm.Length).TrimEnd();
            t.Short = string.Join("", order.Select(d => Letters[d])) + " " + clock;
            var place = hits.Where(e => e.Location.Length > 0).GroupBy(e => e.Location).OrderByDescending(g => g.Count()).FirstOrDefault();
            t.Place = place == null ? "" : place.Key;
            return t;
        }
    }

    // A Lyceum subject's flashcards: how many there are, how many are due, how many are known.
    public sealed class LyceumDeck
    {
        public string Subject = "";
        public string Course = "";
        public int Total, Due;
        public int Known = -1;          // -1 when the deck doesn't say
    }

    public static class Week
    {
        public static DateTime StartOf(DateTime day)
        {
            int back = ((int)day.DayOfWeek + 6) % 7;      // weeks start on Monday
            return day.Date.AddDays(-back);
        }

        // Free time between two clock times on one day, ignoring all-day and "free" events.
        public static TimeSpan FreeBetween(IEnumerable<CalEvent> events, DateTime from, DateTime to)
        {
            if (to <= from) return TimeSpan.Zero;
            var spans = events.Where(e => !e.AllDay && !e.Free && e.End > from && e.Start < to)
                .Select(e => new { S = e.Start < from ? from : e.Start, E = e.End > to ? to : e.End })
                .OrderBy(s => s.S).ToList();
            TimeSpan busy = TimeSpan.Zero;
            DateTime cursor = from;
            foreach (var s in spans)
            {
                DateTime start = s.S > cursor ? s.S : cursor;
                if (s.E > start) { busy += s.E - start; cursor = s.E; }
            }
            return (to - from) - busy;
        }

        // "14 classes, 3 things due, exam on Saturday"
        public static string Summary(IEnumerable<CalEvent> events, IEnumerable<DueItem> due)
        {
            int classes = events.Count(e => !e.AllDay && e.BlockKey == null);
            List<DueItem> d = due.ToList();
            var parts = new List<string>();
            parts.Add(classes == 0 ? "Nothing on the calendar" : classes + (classes == 1 ? " event" : " events"));
            int things = d.Count(i => i.Kind != "exam" && i.Kind != "review");
            if (things > 0) parts.Add(things + (things == 1 ? " thing due" : " things due"));
            DueItem exam = d.Where(i => i.Kind == "exam" && i.Due.HasValue).OrderBy(i => i.Due).FirstOrDefault();
            if (exam != null) parts.Add("exam on " + exam.Due.Value.ToString("dddd", CultureInfo.CurrentCulture));
            return string.Join(", ", parts);
        }
    }

    // Does today's work fit in the free time left before the day ends?
    public sealed class FitCheck
    {
        public int NeedMinutes, FreeMinutes;
        public DateTime EndsAt;
        public bool Over { get { return NeedMinutes > FreeMinutes; } }

        public static FitCheck For(IEnumerable<DueItem> items, IEnumerable<CalEvent> today, DateTime now, TimeSpan dayEnds)
        {
            DateTime end = now.Date + dayEnds;
            int need = items.Where(i => i.Minutes > 0 && DueList.ForToday(i, now)).Sum(i => i.Minutes);
            TimeSpan free = Week.FreeBetween(today.Where(e => e.BlockKey == null), now, end);
            return new FitCheck { NeedMinutes = need, FreeMinutes = (int)free.TotalMinutes, EndsAt = end };
        }

        // "2 hr 10 min of tasks, 3 hr free before 10 PM" or "1 hr 20 min over: ..."; null with no estimates.
        public string Note()
        {
            if (NeedMinutes == 0) return null;
            string tail = DueList.Length(NeedMinutes) + " of tasks, " + (FreeMinutes > 0 ? DueList.Length(FreeMinutes) : "no time") + " free before " + Fmt.Time(EndsAt);
            return Over ? DueList.Length(NeedMinutes - FreeMinutes) + " over: " + tail : tail;
        }
    }

    // Five minutes before a class or event, the widget shows "Physics in 5 min, Room 204".
    public static class HeadsUp
    {
        public static string For(IEnumerable<CalEvent> today, DateTime now, int minutes = 5)
        {
            CalEvent next = today.Where(e => !e.AllDay && !e.Free && e.BlockKey == null && e.Start > now && e.Start <= now.AddMinutes(minutes))
                .OrderBy(e => e.Start).FirstOrDefault();
            if (next == null) return null;
            int m = Math.Max(1, (int)Math.Ceiling((next.Start - now).TotalMinutes));
            string where = next.Location.Length > 0 && !next.Location.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? ", " + next.Location : "";
            return next.Title + " in " + m + " min" + where;
        }
    }
}
