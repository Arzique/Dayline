using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Dayline
{
    // What the widget should say right now, derived from the day's events and the clock.
    public sealed class DayPlan
    {
        public DateTime Now;
        public DateTime Day;                    // the date on show
        public bool IsToday;
        public readonly List<CalEvent> AllDay = new List<CalEvent>();
        public readonly List<CalEvent> Current = new List<CalEvent>();
        public CalEvent Next;                   // headline event, only when nothing is in progress
        public readonly List<CalEvent> Later = new List<CalEvent>();
        public readonly List<CalEvent> Earlier = new List<CalEvent>();
        public readonly List<CalEvent> Tomorrow = new List<CalEvent>();
        public readonly Dictionary<string, string> Conflicts = new Dictionary<string, string>();    // event key -> title it overlaps
        public string Summary = "";

        // Merges calendars, dropping an event that appears on more than one of them.
        public static List<CalEvent> Merge(IEnumerable<IcsCalendar> calendars, DateTime from, DateTime to)
        {
            var seen = new HashSet<string>();
            var all = new List<CalEvent>();
            foreach (IcsCalendar cal in calendars)
            {
                if (cal == null) continue;
                foreach (CalEvent e in cal.Between(from, to))
                    if (seen.Add(e.Key)) all.Add(e);
            }
            return all.OrderBy(e => e.Start).ThenBy(e => e.End).ThenBy(e => e.Title, StringComparer.CurrentCulture).ToList();
        }

        public static DayPlan Build(DateTime now, List<CalEvent> today, List<CalEvent> tomorrow)
        {
            var plan = new DayPlan { Now = now, Day = now.Date, IsToday = true };
            DateTime dayStart = now.Date, dayEnd = dayStart.AddDays(1);
            var upcoming = new List<CalEvent>();
            foreach (CalEvent e in today)
            {
                if (e.AllDay || (e.Start <= dayStart && e.End >= dayEnd)) plan.AllDay.Add(e);
                else if (e.End <= now && e.Start < now) plan.Earlier.Add(e);
                else if (e.Start <= now) plan.Current.Add(e);
                else upcoming.Add(e);
            }

            if (plan.Current.Count == 0 && upcoming.Count > 0)
            {
                plan.Next = upcoming[0];
                plan.Later.AddRange(upcoming.Skip(1));
            }
            else
            {
                plan.Later.AddRange(upcoming);
            }

            // Tomorrow means things that begin then; a late event running past midnight belongs to today.
            plan.Tomorrow.AddRange(tomorrow.Where(e => e.AllDay || e.Start >= dayEnd));
            plan.FindConflicts(today);
            plan.Summary = Summarize(plan, today.Count);
            return plan;
        }

        // A day other than today: no "now", just everything on it.
        public static DayPlan BuildOther(DateTime now, DateTime day, List<CalEvent> events)
        {
            var plan = new DayPlan { Now = now, Day = day.Date, IsToday = false };
            DateTime dayEnd = day.Date.AddDays(1);
            foreach (CalEvent e in events)
            {
                if (e.AllDay || (e.Start <= day.Date && e.End >= dayEnd)) plan.AllDay.Add(e);
                else plan.Later.Add(e);
            }
            plan.FindConflicts(events);

            if (plan.Later.Count > 0)
            {
                string count = plan.Later.Count == 1 ? "1 event" : plan.Later.Count + " events";
                plan.Summary = count + " · " + Fmt.Range(plan.Later.Min(e => e.Start), plan.Later.Max(e => e.End));
            }
            else
            {
                plan.Summary = events.Count > 0 ? "No timed events" : "Nothing on the calendar";
            }
            return plan;
        }

        void FindConflicts(List<CalEvent> events)
        {
            List<CalEvent> busy = events.Where(e => !e.Free && e.End > e.Start && !AllDay.Contains(e)).OrderBy(e => e.Start).ToList();
            for (int i = 0; i < busy.Count; i++)
            {
                for (int j = i + 1; j < busy.Count && busy[j].Start < busy[i].End; j++)
                {
                    if (!Conflicts.ContainsKey(busy[i].Key)) Conflicts[busy[i].Key] = busy[j].Title;
                    if (!Conflicts.ContainsKey(busy[j].Key)) Conflicts[busy[j].Key] = busy[i].Title;
                }
            }
        }

        // What the compact view shows: what's happening now, or failing that, what's next.
        // Events marked free are background, so they only count when nothing busy is on.
        public List<CalEvent> Focus()
        {
            List<CalEvent> busy = Current.Where(e => !e.Free).ToList();
            if (busy.Count > 0) return busy;
            if (Current.Count > 0) return new List<CalEvent>(Current);
            return Next != null ? new List<CalEvent> { Next } : new List<CalEvent>();
        }

        // Everything still ahead on this day, which is what the checklist draws from.
        public List<CalEvent> Upcoming()
        {
            var all = new List<CalEvent>(AllDay);
            all.AddRange(Current);
            if (Next != null) all.Add(Next);
            all.AddRange(Later);
            return all;
        }

        // Timed events starting within the window that haven't been announced yet.
        public static List<CalEvent> DueReminders(DateTime now, int minutes, IEnumerable<CalEvent> events, ICollection<string> announced)
        {
            if (minutes <= 0) return new List<CalEvent>();
            return events
                .Where(e => !e.AllDay && e.Start > now && (e.Start - now).TotalMinutes <= minutes && !announced.Contains(e.Key))
                .OrderBy(e => e.Start)
                .ToList();
        }

        static string Summarize(DayPlan p, int total)
        {
            var remaining = p.Current.Concat(p.Later).ToList();
            if (p.Next != null) remaining.Add(p.Next);
            if (remaining.Count > 0) return remaining.Count + " left · done by " + Fmt.Time(remaining.Max(e => e.End));
            if (p.Earlier.Count > 0) return "All done for today";
            return total > 0 ? "No timed events today" : "Nothing on the calendar";
        }
    }

    public static class Fmt
    {
        public static string Time(DateTime t)
        {
            // ICU (used on Mac and on newer Windows) puts a narrow no-break space before AM/PM; keep a plain one.
            return t.ToString("t", CultureInfo.CurrentCulture).Replace('\u202F', ' ').Replace('\u00A0', ' ');
        }

        // "10:00 – 11:15 AM": the first AM/PM is dropped when both ends share it.
        public static string Range(DateTime a, DateTime b)
        {
            string first = Time(a), second = Time(b);
            if (a == b) return first;
            DateTimeFormatInfo f = CultureInfo.CurrentCulture.DateTimeFormat;
            string ad = a.Hour < 12 ? f.AMDesignator : f.PMDesignator;
            string bd = b.Hour < 12 ? f.AMDesignator : f.PMDesignator;
            if (ad.Length > 0 && ad == bd && a.Date == b.Date && first.EndsWith(ad, StringComparison.Ordinal))
                first = first.Substring(0, first.Length - ad.Length).TrimEnd(' ', ' ');
            return first + " – " + second;
        }

        public static string Span(TimeSpan s)
        {
            int minutes = Math.Max(1, (int)Math.Ceiling(s.TotalMinutes));
            if (minutes < 60) return minutes + " min";
            int rest = minutes % 60;
            return rest == 0 ? minutes / 60 + " hr" : minutes / 60 + " hr " + rest + " min";
        }

        public static string Ago(DateTime then, DateTime now)
        {
            TimeSpan age = now - then;
            if (age.TotalMinutes < 1) return "just now";
            if (age.TotalMinutes < 60) return (int)age.TotalMinutes + " min ago";
            return "at " + (then.Date == now.Date ? Time(then) : then.ToString("MMM d", CultureInfo.CurrentCulture) + ", " + Time(then));
        }
    }
}
