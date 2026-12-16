using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Dayline
{
    // Something with a deadline: a Canvas assignment, a Lyceum exam, or a task typed into Dayline.
    public sealed class DueItem
    {
        public string Key = "";             // stable id, so "done" survives a refresh
        public string Title = "";
        public string Course = "";          // course name or code, empty when not tied to one
        public string Source = "";          // "Canvas", "Lyceum" or "Dayline"
        public DateTime? Due;               // null: no date (an inbox task)
        public bool DateOnly;               // due some time that day, no clock time
        public bool Done;
        public string Url;
        public string Kind = "task";        // task, assignment, quiz, exam, review
        public DateTime? DoneOn;            // when a Dayline task was ticked, so old ones can be cleared
        public string Repeat = "";          // Dayline tasks: "", "daily", "weekdays", "weekly", "days:14", "monthly", "yearly"

        // Planning: when to start on it, how long it takes, how much it matters, and where it happens.
        public DateTime? Start;             // "do date": stays out of today's lists until then
        public int Minutes;                 // time estimate, 0 when unknown
        public int Priority;                // 1 high, 3 low, 0 normal
        public string Place = "";           // "@walmart": errands that can be batched
        public string Details = "";         // Dayline tasks: free notes from the task form
        public bool Nag;                    // remind every 10 minutes from its time until ticked
        public static bool IsSchoolSource(string source) { return source == "Canvas" || source == "Lyceum"; }
        public DateTime? Added;             // when it was typed in, for "waiting 5 days"
        public string GoogleId = "", GoogleList = "", GoogleSig = "";   // the matching Google Tasks item, and how both looked at the last sync

        // Canvas only: what the planner says about the submission, and how to mark it done there.
        public string Status = "";          // comma list of missing, late, graded, feedback, excused
        public string PlannableType = "", PlannableId = "";
        public long OverrideId;

        public bool Has(string flag) { return ("," + Status + ",").IndexOf("," + flag + ",", StringComparison.Ordinal) >= 0; }

        // Badges for a row, most urgent first: "Missing", "Late", "Feedback", "Graded".
        public string Badges()
        {
            var b = new List<string>();
            if (Has("missing") && !Done) b.Add("Missing");
            else if (Has("late")) b.Add("Late");
            if (Has("feedback")) b.Add("Feedback");
            else if (Has("graded")) b.Add("Graded");
            else if (Has("excused")) b.Add("Excused");
            return string.Join(", ", b);
        }

        // A task with no course is a to-do list item; Course holds the list name ("Home", "Errands").
        public string List { get { return Source == "Dayline" ? (Course.Length > 0 ? Course : "To-do") : Course; } }

        public bool IsOverdue(DateTime now)
        {
            if (Done || !Due.HasValue) return false;
            return DateOnly ? Due.Value.Date < now.Date : Due.Value < now;
        }
    }

    public static class DueList
    {
        // School is what came from Canvas or Lyceum; life is what you typed into Dayline.
        // After 6 PM, anything still open that's due before midnight.
        public static List<DueItem> Tonight(IEnumerable<DueItem> items, DateTime now)
        {
            if (now.Hour < 18) return new List<DueItem>();
            return items.Where(i => !i.Done && i.Due.HasValue && i.Due.Value.Date == now.Date && i.Kind != "review"
                && (i.Source != "Dayline" || !i.DateOnly)                     // a to-do with no time isn't a deadline
                && (i.DateOnly || i.Due.Value >= now)).OrderBy(i => i.Due).ToList();
        }

        public static bool Shows(string filter, DueItem i)
        {
            if (filter == "school") return DueItem.IsSchoolSource(i.Source);
            if (filter == "life") return !DueItem.IsSchoolSource(i.Source);
            return true;
        }

        public static string NextFilter(string filter)
        {
            return filter == "all" ? "school" : filter == "school" ? "life" : "all";
        }

        // What the widget lists: not done, due within the window (or overdue, or undated), soonest first.
        public static List<DueItem> Upcoming(IEnumerable<DueItem> items, DateTime now, int days)
        {
            DateTime until = now.Date.AddDays(days + 1);
            return items
                .Where(i => !i.Done && !Waiting(i, now) && (!i.Due.HasValue || i.Due.Value < until || (i.Start.HasValue && i.Start.Value.Date <= now.Date)))
                .OrderBy(i => i.Priority == 1 ? 0 : 1)
                .ThenBy(i => i.Due.HasValue ? 0 : 1)
                .ThenBy(i => i.Due ?? DateTime.MaxValue)
                .ThenBy(i => i.Title, StringComparer.CurrentCulture)
                .ToList();
        }

        // Has a do date that hasn't come yet.
        public static bool Waiting(DueItem i, DateTime now) { return !i.Done && i.Start.HasValue && i.Start.Value.Date > now.Date; }

        // On today's plate: due today or earlier, or its do date has come.
        public static bool ForToday(DueItem i, DateTime now)
        {
            if (i.Done || Waiting(i, now)) return false;
            return (i.Due.HasValue && i.Due.Value.Date <= now.Date) || (i.Start.HasValue && i.Start.Value.Date <= now.Date);
        }

        // Extra words for a row: "start Tue", "~45m", "high", "@Walmart".
        public static string Extras(DueItem i, DateTime now)
        {
            var parts = new List<string>();
            if (Waiting(i, now)) parts.Add("start " + (i.Start.Value.Date == now.Date.AddDays(1) ? "tomorrow" : (i.Start.Value - now).TotalDays < 6 ? i.Start.Value.ToString("ddd", CultureInfo.CurrentCulture) : i.Start.Value.ToString("MMM d", CultureInfo.CurrentCulture)));
            if (i.Minutes > 0) parts.Add(Length(i.Minutes));
            if (i.Priority == 1) parts.Add("high");
            if (i.Place.Length > 0) parts.Add("@" + i.Place);
            return string.Join(", ", parts);
        }

        public static string Length(int minutes)
        {
            if (minutes < 60) return minutes + " min";
            return (minutes / 60) + " hr" + (minutes % 60 > 0 ? " " + (minutes % 60) + " min" : "");
        }

        // "today 11:59 PM", "tomorrow", "Fri", "in 9 days", "2 days late".
        public static string When(DueItem item, DateTime now)
        {
            if (!item.Due.HasValue) return "";
            DateTime d = item.Due.Value;
            int days = (int)(d.Date - now.Date).TotalDays;
            string time = item.DateOnly ? "" : " " + Fmt.Time(d);
            if (days < 0) return -days == 1 ? "1 day late" : -days + " days late";
            if (days == 0) return item.DateOnly ? "today" : (d < now ? "late, was" + time : "today" + time);
            if (days == 1) return "tomorrow" + time;
            if (days < 7) return d.ToString("ddd", CultureInfo.CurrentCulture) + time;
            return "in " + days + " days";
        }
    }

    // Free time between timed events, so the widget can offer to fill it.
    public sealed class Gap
    {
        public DateTime Start, End;
        public TimeSpan Length { get { return End - Start; } }
    }

    // Time set aside in a free gap: a study block, a focus session, an errand, a break.
    public sealed class PlanBlock
    {
        public string Key = "";
        public string Title = "";
        public string Kind = "custom";      // study, review, focus, task, break, meal, exercise, custom
        public DateTime Start, End;
        public string Link = "";            // the task or assignment it's for, if any

        public CalEvent ToEvent()
        {
            return new CalEvent { Key = "block:" + Key, Title = Title, Start = Start, End = End, BlockKey = Key, BlockKind = Kind, CalendarIndex = 0, Notes = "" };
        }
    }

    // One way to fill a free gap, offered in the gap's menu.
    public sealed class GapIdea
    {
        public string Group = "";           // the menu heading it sits under
        public string Title = "";           // the block's name once planned
        public string Label = "";           // the menu text
        public string Kind = "custom";
        public int Minutes;
        public string Link = "";
    }

    public static class FreeTime
    {
        // Blocks start on the next 5 minutes, or at the gap's start if that's later.
        public static DateTime StartOf(Gap g, DateTime now)
        {
            DateTime at = g.Start > now ? g.Start : now;
            long five = TimeSpan.FromMinutes(5).Ticks;
            at = new DateTime((at.Ticks + five - 1) / five * five);
            return at > g.End ? g.End : at;
        }

        public static PlanBlock Plan(Gap g, GapIdea idea, DateTime now)
        {
            DateTime start = StartOf(g, now);
            int room = (int)(g.End - start).TotalMinutes;
            int minutes = idea.Minutes <= 0 ? room : Math.Min(idea.Minutes, room);
            return new PlanBlock
            {
                Key = "b" + Guid.NewGuid().ToString("N").Substring(0, 10),
                Title = idea.Title, Kind = idea.Kind, Link = idea.Link,
                Start = start, End = start.AddMinutes(Math.Max(5, minutes))
            };
        }

        // Ideas for a gap, most useful first: study for what's due soonest, then to-dos, then the basics.
        public static List<GapIdea> Ideas(Gap g, IEnumerable<DueItem> due, DateTime now)
        {
            DateTime start = StartOf(g, now);
            int room = (int)(g.End - start).TotalMinutes;
            var ideas = new List<GapIdea>();
            if (room < 10) return ideas;
            Func<int, int> fit = m => Math.Min(m, room);
            List<DueItem> open = due.Where(d => !d.Done).ToList();

            // Study blocks for school work, soonest deadline first; exams get the long block.
            foreach (DueItem d in open.Where(d => DueItem.IsSchoolSource(d.Source) && d.Kind != "review" && d.Due.HasValue)
                                      .OrderBy(d => d.Kind == "exam" ? 0 : 1).ThenBy(d => d.Due).Take(3))
            {
                int m = fit(d.Kind == "exam" ? 50 : 45);
                ideas.Add(new GapIdea { Group = "Study", Kind = "study", Minutes = m, Link = d.Key,
                    Title = (d.Kind == "exam" ? "Study for " : "Work on ") + d.Title,
                    Label = (d.Kind == "exam" ? "Study for " : "Work on ") + d.Title + ", " + Fmt.Span(TimeSpan.FromMinutes(m)) });
            }
            foreach (DueItem d in open.Where(d => d.Kind == "review").Take(1))
            {
                int m = fit(15);
                ideas.Add(new GapIdea { Group = "Study", Kind = "review", Minutes = m, Link = d.Key, Title = d.Title + (d.Course.Length > 0 ? " (" + d.Course + ")" : ""),
                    Label = d.Title + (d.Course.Length > 0 ? " in " + d.Course : "") + ", " + Fmt.Span(TimeSpan.FromMinutes(m)) });
            }
            if (room >= 25)
                ideas.Add(new GapIdea { Group = "Study", Kind = "study", Minutes = room >= 50 ? 50 : room, Title = "Study block", Label = "Open study block, " + Fmt.Span(TimeSpan.FromMinutes(room >= 50 ? 50 : room)) });

            // Your own to-dos: dated ones first, then the rest.
            foreach (DueItem d in open.Where(d => d.Source == "Dayline").OrderBy(d => d.Due.HasValue ? 0 : 1).ThenBy(d => d.Due ?? DateTime.MaxValue).Take(3))
            {
                int m = fit(30);
                ideas.Add(new GapIdea { Group = "To-do", Kind = "task", Minutes = m, Link = d.Key, Title = d.Title,
                    Label = d.Title + (d.Course.Length > 0 ? " (" + d.Course + ")" : "") + ", " + Fmt.Span(TimeSpan.FromMinutes(m)) });
            }

            // The basics.
            if (room >= 25) ideas.Add(new GapIdea { Group = "Other", Kind = "focus", Minutes = 25, Title = "Focus session", Label = "Focus session, 25 min" });
            int hour = start.Hour;
            if (room >= 30 && (hour >= 11 && hour < 14 || hour >= 17 && hour < 20))
                ideas.Add(new GapIdea { Group = "Other", Kind = "meal", Minutes = fit(hour < 15 ? 45 : 45), Title = hour < 15 ? "Lunch" : "Dinner", Label = (hour < 15 ? "Lunch" : "Dinner") + ", " + Fmt.Span(TimeSpan.FromMinutes(fit(45))) });
            if (room >= 45) ideas.Add(new GapIdea { Group = "Other", Kind = "exercise", Minutes = fit(60), Title = "Workout", Label = "Workout, " + Fmt.Span(TimeSpan.FromMinutes(fit(60))) });
            ideas.Add(new GapIdea { Group = "Other", Kind = "break", Minutes = fit(15), Title = "Break", Label = "Break, " + Fmt.Span(TimeSpan.FromMinutes(fit(15))) });
            ideas.Add(new GapIdea { Group = "Other", Kind = "custom", Minutes = 0, Title = "Protected free time", Label = "Protect the whole " + Fmt.Span(TimeSpan.FromMinutes(room)) + " as downtime" });
            return ideas;
        }
    }

    public static class Gaps
    {
        // Gaps of at least minMinutes between from and the last event, within waking hours.
        public static List<Gap> Find(IEnumerable<CalEvent> events, DateTime from, int minMinutes)
        {
            DateTime dayEnd = from.Date.AddDays(1);
            List<CalEvent> busy = events.Where(e => !e.AllDay && !e.Free && e.End > from && e.Start < dayEnd)
                .OrderBy(e => e.Start).ToList();
            var gaps = new List<Gap>();
            DateTime cursor = from;
            foreach (CalEvent e in busy)
            {
                if (e.Start > cursor && (e.Start - cursor).TotalMinutes >= minMinutes)
                    gaps.Add(new Gap { Start = cursor, End = e.Start });
                if (e.End > cursor) cursor = e.End;
            }
            return gaps;
        }

        public static TimeSpan BusyTime(IEnumerable<CalEvent> events, DateTime day)
        {
            DateTime a = day.Date, b = a.AddDays(1);
            var spans = events.Where(e => !e.AllDay && !e.Free)
                .Select(e => new { S = e.Start < a ? a : e.Start, E = e.End > b ? b : e.End })
                .Where(s => s.E > s.S).OrderBy(s => s.S).ToList();
            TimeSpan total = TimeSpan.Zero;
            DateTime cursor = a;
            foreach (var s in spans)
            {
                DateTime start = s.S > cursor ? s.S : cursor;
                if (s.E > start) { total += s.E - start; cursor = s.E; }
            }
            return total;
        }
    }

    // Quick capture: "Diff Eq HW 3 due Fri 11:59pm", "Call advisor tomorrow", "Lab report 12/18".
    // Spaced review: a topic comes back 1, 3, 7, 14 and 30 days after you learn it. Ticking it moves it to the next gap.
    public static class Spaced
    {
        public static readonly int[] Days = { 1, 3, 7, 14, 30 };
        public static bool Is(DueItem i) { return i.Repeat.StartsWith("spaced", StringComparison.Ordinal); }
        public static int Step(DueItem i)
        {
            int n;
            return i.Repeat.Length > 7 && int.TryParse(i.Repeat.Substring(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? Math.Max(0, Math.Min(n, Days.Length - 1)) : 0;
        }
        public static string Text(DueItem i) { return Is(i) ? "review " + (Step(i) + 1) + " of " + Days.Length : "repeats " + Words(i.Repeat); }

        // "days:90" is every 90 days from the due date; "after:90" is 90 days after it was last done.
        public static int Gap(string repeat)
        {
            int n;
            int colon = repeat.IndexOf(':');
            return colon > 0 && int.TryParse(repeat.Substring(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? Math.Max(1, n) : 7;
        }

        public static string Words(string repeat)
        {
            if (repeat == "weekdays") return "every weekday";
            if (!repeat.StartsWith("days:", StringComparison.Ordinal) && !repeat.StartsWith("after:", StringComparison.Ordinal)) return repeat;
            int n = Gap(repeat);
            string every = n == 30 ? "every month" : n == 7 ? "every week" : n == 1 ? "every day"
                : n % 30 == 0 ? "every " + (n / 30) + " months" : n % 7 == 0 ? "every " + (n / 7) + " weeks" : "every " + n + " days";
            return every + (repeat.StartsWith("after:", StringComparison.Ordinal) ? " after done" : "");
        }

        public static DueItem Add(TaskList t, string topic, DateTime now, string list)
        {
            DueItem item = t.Add(topic, now, list);
            if (item == null) return null;
            item.Repeat = "spaced:0";
            item.Due = now.Date.AddDays(Days[0]);
            item.DateOnly = true;
            if (item.Minutes == 0) item.Minutes = 15;
            return item;
        }
    }

    // Store sections for shopping lists, in the order most stores are walked.
    public static class Aisles
    {
        static readonly string[][] Map =
        {
            new[] { "Produce", "apple", "banana", "berr", "grape", "orange", "lemon", "lime", "lettuce", "spinach", "salad", "tomato", "potato", "onion", "garlic", "carrot", "pepper", "cucumber", "avocado", "broccoli", "celery", "fruit", "veg", "mushroom", "cilantro", "herb", "corn", "peach", "pear", "melon" },
            new[] { "Bakery", "bread", "bagel", "bun", "tortilla", "muffin", "croissant", "roll", "cake" },
            new[] { "Meat and fish", "chicken", "beef", "pork", "turkey", "bacon", "sausage", "ham", "steak", "fish", "salmon", "tuna steak", "shrimp", "ground", "meat" },
            new[] { "Dairy and eggs", "milk", "egg", "cheese", "yogurt", "butter", "cream", "sour cream" },
            new[] { "Frozen", "frozen", "ice cream", "pizza", "fries", "waffle" },
            new[] { "Pantry", "rice", "pasta", "noodle", "flour", "sugar", "oil", "vinegar", "sauce", "salsa", "soup", "beans", "can", "cereal", "oat", "peanut butter", "jelly", "jam", "honey", "spice", "salt", "ketchup", "mustard", "mayo", "tuna", "broth", "syrup" },
            new[] { "Snacks and drinks", "chip", "cracker", "cookie", "snack", "popcorn", "pretzel", "nut", "candy", "chocolate", "soda", "juice", "coffee", "tea", "water", "drink", "energy", "gatorade", "sparkling" },
            new[] { "Household", "paper towel", "toilet paper", "tissue", "soap", "detergent", "dish", "trash bag", "foil", "wrap", "sponge", "bleach", "cleaner", "battery", "batteries", "light bulb" },
            new[] { "Personal care", "shampoo", "conditioner", "toothpaste", "toothbrush", "deodorant", "lotion", "razor", "floss", "vitamin", "medicine", "ibuprofen", "tylenol", "bandage" },
        };

        public static readonly string[] Order = Map.Select(m => m[0]).Concat(new[] { "Other" }).ToArray();

        public static string For(string item)
        {
            string t = " " + item.ToLowerInvariant() + " ";
            // Longer keywords first, so "peanut butter" beats "butter" and "ice cream" beats "cream".
            var hits = Map.SelectMany(m => m.Skip(1).Select(k => Tuple.Create(m[0], k))).Where(x => t.Contains(" " + x.Item2)).OrderByDescending(x => x.Item2.Length);
            var best = hits.FirstOrDefault();
            return best == null ? "Other" : best.Item1;
        }

        // Shopping lists are sorted by aisle unless turned off; any list can be turned on.
        public static bool On(TaskList t, string list)
        {
            string v = t.Get("aisles:" + list);
            if (v.Length > 0) return v == "1";
            string l = list.ToLowerInvariant();
            return l.Contains("grocer") || l.Contains("shopping") || l == "costco" || l == "walmart" || l == "target";
        }

        // A pasted block becomes one task per line: bullets, numbers and checkboxes are dropped.
        public static List<string> Lines(string text)
        {
            var list = new List<string>();
            foreach (string raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                string s = raw.Trim();
                s = System.Text.RegularExpressions.Regex.Replace(s, @"^(\[[ xX]?\]|[-*•·▪◦]|\d+[.)]|[a-z][.)](?=\s))\s*", "");
                s = System.Text.RegularExpressions.Regex.Replace(s, @"^\[[ xX]?\]\s*", "");
                if (s.Length > 0) list.Add(s);
            }
            return list;
        }
    }

    public static class QuickAdd
    {
        static readonly string[] Days = { "sun", "mon", "tue", "wed", "thu", "fri", "sat" };

        // The text that would type this task back in: "Grocery shopping sat 9:00am weekly #errands".
        public static string Describe(DueItem item, DateTime now)
        {
            var sb = new StringBuilder(item.Title);
            if (item.Due.HasValue)
            {
                DateTime d = item.Due.Value;
                int days = (int)(d.Date - now.Date).TotalDays;
                sb.Append(' ').Append(days == 0 ? "today" : days == 1 ? "tomorrow" : days > 1 && days < 7 ? Days[(int)d.DayOfWeek]
                    : d.ToString("M/d/yyyy", CultureInfo.InvariantCulture));
                if (!item.DateOnly) sb.Append(' ').Append(d.ToString("h:mmtt", CultureInfo.InvariantCulture).ToLowerInvariant());
            }
            if (item.Repeat.Length > 0 && !Spaced.Is(item)) sb.Append(' ').Append(Spaced.Words(item.Repeat));
            if (item.Nag) sb.Append(" nag");
            if (item.Start.HasValue)
            {
                int days = (int)(item.Start.Value.Date - now.Date).TotalDays;
                sb.Append(" start ").Append(days == 0 ? "today" : days == 1 ? "tomorrow" : days > 1 && days < 7 ? Days[(int)item.Start.Value.DayOfWeek]
                    : item.Start.Value.ToString("M/d/yyyy", CultureInfo.InvariantCulture));
            }
            if (item.Minutes > 0) sb.Append(" ~").Append(item.Minutes % 60 == 0 ? (item.Minutes / 60) + "h" : item.Minutes + "m");
            if (item.Priority == 1) sb.Append(" !high");
            if (item.Priority == 3) sb.Append(" !low");
            if (item.Place.Length > 0) sb.Append(" @").Append(item.Place.Replace(' ', '-'));
            if (item.Source == "Dayline" && item.Course.Length > 0) sb.Append(" #").Append(item.Course.Replace(' ', '-'));
            return sb.ToString();
        }

        // "tue", "next fri", "tomorrow", "12/18": the next such day.
        static DateTime? Day(string word, DateTime now)
        {
            string v = word.ToLowerInvariant();
            if (v == "today") return now.Date;
            if (v == "tomorrow" || v == "tmrw") return now.Date.AddDays(1);
            if (v.Contains("/"))
            {
                string[] p = v.Split('/');
                int m = int.Parse(p[0], CultureInfo.InvariantCulture), dd = int.Parse(p[1], CultureInfo.InvariantCulture);
                int y = p.Length > 2 ? int.Parse(p[2], CultureInfo.InvariantCulture) : now.Year;
                if (y < 100) y += 2000;
                if (m < 1 || m > 12 || dd < 1 || dd > DateTime.DaysInMonth(y, m)) return null;
                var date = new DateTime(y, m, dd);
                if (p.Length == 2 && date < now.Date) date = date.AddYears(1);
                return date;
            }
            bool next = v.StartsWith("next", StringComparison.Ordinal);
            string name = v.Replace("next", "").Trim();
            if (name.Length < 3) return null;
            int target = Array.IndexOf(Days, name.Substring(0, 3));
            if (target < 0) return null;
            int ahead = (target - (int)now.DayOfWeek + 7) % 7;
            if (ahead == 0) ahead = 7;
            if (next && ahead < 7) ahead += 7;
            return now.Date.AddDays(ahead);
        }

        public static DueItem Parse(string text, DateTime now)
        {
            string s = " " + text.Trim() + " ";
            DateTime? date = null;
            TimeSpan? time = null;
            bool timeGuessed = false;           // "tonight" means 11:59 PM unless a clock time follows
            int after = int.MaxValue;           // a bare number after "tonight" is a clock time too

            // #home puts the task on the Home list.
            string list = "";
            Match tag = Regex.Match(s, @"\s#([\p{L}\d][\p{L}\d_-]*)(?=\s)");
            if (tag.Success)
            {
                string t = tag.Groups[1].Value.Replace('_', ' ').Replace('-', ' ');
                list = t.Length <= 4 && t.ToUpperInvariant() == t ? t : char.ToUpperInvariant(t[0]) + t.Substring(1);
                s = s.Remove(tag.Index, tag.Length).Insert(tag.Index, " ");
            }

            // ~30m, ~1h, ~1.5h, ~1h30m: how long it takes
            int minutes = 0;
            Match len = Regex.Match(s, @"\s~(\d+(?:\.\d+)?)\s?(m|min|mins|h|hr|hrs)?(?:\s?(\d+)\s?m(?:in)?)?(?=\s)", RegexOptions.IgnoreCase);
            if (len.Success)
            {
                double n = double.Parse(len.Groups[1].Value, CultureInfo.InvariantCulture);
                string unit = len.Groups[2].Value.ToLowerInvariant();
                minutes = unit.StartsWith("h", StringComparison.Ordinal) ? (int)Math.Round(n * 60) : (int)Math.Round(n);
                if (len.Groups[3].Success) minutes += int.Parse(len.Groups[3].Value, CultureInfo.InvariantCulture);
                if (unit.Length == 0 && n <= 8 && !len.Groups[3].Success) minutes = (int)Math.Round(n * 60);    // "~2" means hours
                s = s.Remove(len.Index, len.Length).Insert(len.Index, " ");
            }

            // !high, !!, !low
            int priority = 0;
            Match pri = Regex.Match(s, @"\s(!high|!!|!1|!low|!3)(?=\s)", RegexOptions.IgnoreCase);
            if (pri.Success)
            {
                string pv = pri.Groups[1].Value.ToLowerInvariant();
                priority = pv == "!low" || pv == "!3" ? 3 : 1;
                s = s.Remove(pri.Index, pri.Length).Insert(pri.Index, " ");
            }

            // @walmart: where it happens
            string place = "";
            Match at = Regex.Match(s, @"\s@([\p{L}\d][\p{L}\d'_-]*)(?=\s)");
            if (at.Success)
            {
                string pv = at.Groups[1].Value.Replace('_', ' ').Replace('-', ' ');
                place = char.ToUpperInvariant(pv[0]) + pv.Substring(1);
                s = s.Remove(at.Index, at.Length).Insert(at.Index, " ");
            }

            // "start tue", "do tomorrow": a do date, separate from the deadline
            DateTime? start = null;
            Match st = Regex.Match(s, @"\s(?:start|starting|do|from)\s+(today|tomorrow|tmrw|(?:next\s+)?(?:sun|mon|tue|tues|wed|thu|thur|thurs|fri|sat)[a-z]*|\d{1,2}/\d{1,2}(?:/\d{2,4})?)(?=\s)", RegexOptions.IgnoreCase);
            if (st.Success)
            {
                start = Day(st.Groups[1].Value, now);
                if (start.HasValue) s = s.Remove(st.Index, st.Length).Insert(st.Index, " ");
            }

            // "every 3 months", "every 90 days after done": a gap in days, from the due date or from when it was last done
            string repeat = "";
            Match gap = Regex.Match(s, @"\severy\s+(\d+|other)\s+(days?|weeks?|months?)(\s+(?:after|from)\s+(?:done|last(?:\s+time)?|i\s+do\s+it))?(?=\s)", RegexOptions.IgnoreCase);
            if (gap.Success)
            {
                int n = gap.Groups[1].Value.ToLowerInvariant() == "other" ? 2 : int.Parse(gap.Groups[1].Value, CultureInfo.InvariantCulture);
                string unit = gap.Groups[2].Value.ToLowerInvariant();
                int days = Math.Max(1, Math.Min(3650, unit.StartsWith("w", StringComparison.Ordinal) ? n * 7 : unit.StartsWith("m", StringComparison.Ordinal) ? n * 30 : n));
                repeat = (gap.Groups[3].Success ? "after:" : "days:") + days.ToString(CultureInfo.InvariantCulture);
                s = s.Remove(gap.Index, gap.Length).Insert(gap.Index, " ");
            }

            // "nag": keep reminding until it's ticked
            bool nag = false;
            Match nagged = Regex.Match(s, @"\s!?nag(?:\s+me)?(?=\s)", RegexOptions.IgnoreCase);
            if (nagged.Success) { nag = true; s = s.Remove(nagged.Index, nagged.Length).Insert(nagged.Index, " "); }

            // "waiting on the landlord's reply" goes on the Waiting on list
            bool waiting = false;
            Match wait = Regex.Match(s, @"^\s*waiting\s+(?:on|for)\s+", RegexOptions.IgnoreCase);
            if (wait.Success) { waiting = true; s = " " + s.Substring(wait.Length); }

            // "every week", "weekly", "every day", "every month", "weekdays", "every year"
            Match rep = repeat.Length > 0 ? Match.Empty : Regex.Match(s, @"\s(every\s+(weekday|day|week|month|year)|weekdays|daily|weekly|monthly|yearly)(?=\s)", RegexOptions.IgnoreCase);
            if (rep.Success)
            {
                string r = rep.Groups[1].Value.ToLowerInvariant();
                repeat = r.Contains("weekday") ? "weekdays" : r.Contains("day") || r == "daily" ? "daily" : r.Contains("month") ? "monthly" : r.Contains("year") ? "yearly" : "weekly";
                s = s.Remove(rep.Index, rep.Length).Insert(rep.Index, " ");
            }
            // "every sat" repeats weekly on that day
            Match everyDay = Regex.Match(s, @"\severy\s+(?=(?:sun|mon|tue|wed|thu|fri|sat)[a-z]*\s)", RegexOptions.IgnoreCase);
            if (everyDay.Success)
            {
                repeat = "weekly";
                s = s.Remove(everyDay.Index, everyDay.Length).Insert(everyDay.Index, " ");
            }

            // Clock words first; numeric times are read after dates, so "12/18" isn't taken for 12:00.
            Match word = Regex.Match(s, @"\s(?:at\s+)?(noon|midnight)(?=\s)", RegexOptions.IgnoreCase);
            if (word.Success)
            {
                time = word.Groups[1].Value.ToLowerInvariant() == "noon" ? new TimeSpan(12, 0, 0) : new TimeSpan(23, 59, 0);
                s = s.Remove(word.Index, word.Length).Insert(word.Index, " ");
            }

            // Parts of the day: "this evening", "Sat morning", "afternoon".
            TimeSpan? partOfDay = null;
            Match part = Regex.Match(s, @"\s(?:this\s+|in\s+the\s+)?(morning|afternoon|evening)(?=\s)", RegexOptions.IgnoreCase);
            if (part.Success)
            {
                string w = part.Groups[1].Value.ToLowerInvariant();
                partOfDay = w == "morning" ? new TimeSpan(9, 0, 0) : w == "afternoon" ? new TimeSpan(14, 0, 0) : new TimeSpan(18, 0, 0);
                s = s.Remove(part.Index, part.Length).Insert(part.Index, " ");
            }

            // "someday" parks it on the Someday list.
            bool someday = false;
            Match park = Regex.Match(s, @"\s(?:some\s?day|eventually)(?=\s)", RegexOptions.IgnoreCase);
            if (park.Success)
            {
                someday = true;
                s = s.Remove(park.Index, park.Length).Insert(park.Index, " ");
            }

            // Dates: today, tonight, tomorrow, weekday names, M/D
            Match d = Regex.Match(s, @"\s(?:on\s+|by\s+)?(today|tonight|tomorrow|tmrw|(?:next\s+)?(?:sun|mon|tue|tues|wed|thu|thur|thurs|fri|sat)[a-z]*|\d{1,2}/\d{1,2}(?:/\d{2,4})?)(?=\s)", RegexOptions.IgnoreCase);
            if (d.Success)
            {
                string v = d.Groups[1].Value.ToLowerInvariant();
                if (v == "today") date = now.Date;
                else if (v == "tonight") { date = now.Date; if (!time.HasValue) { time = new TimeSpan(23, 59, 0); timeGuessed = true; after = d.Index; } }
                else if (v == "tomorrow" || v == "tmrw") date = now.Date.AddDays(1);
                else if (v.Contains("/"))
                {
                    string[] p = v.Split('/');
                    int m = int.Parse(p[0], CultureInfo.InvariantCulture), dd = int.Parse(p[1], CultureInfo.InvariantCulture);
                    int y = p.Length > 2 ? int.Parse(p[2], CultureInfo.InvariantCulture) : now.Year;
                    if (y < 100) y += 2000;
                    if (m >= 1 && m <= 12 && dd >= 1 && dd <= DateTime.DaysInMonth(y, m))
                    {
                        date = new DateTime(y, m, dd);
                        if (p.Length == 2 && date < now.Date) date = date.Value.AddYears(1);
                    }
                }
                else
                {
                    bool next = v.StartsWith("next", StringComparison.Ordinal);
                    string name = v.Replace("next", "").Trim().Substring(0, 3);
                    int target = Array.IndexOf(Days, name);
                    if (target >= 0)
                    {
                        int ahead = (target - (int)now.DayOfWeek + 7) % 7;
                        if (ahead == 0) ahead = 7;
                        if (next && ahead < 7) ahead += 7;
                        date = now.Date.AddDays(ahead);
                    }
                }
                if (date.HasValue) s = s.Remove(d.Index, d.Length).Insert(d.Index, " ");
            }

            if (!time.HasValue || timeGuessed)
            {
                // A bare number is only a time when it has minutes or am/pm, so "HW 3" stays a title.
                Match t = Regex.Matches(s, @"\s(?:at\s+)?(\d{1,2})(?::(\d{2}))?\s?(am|pm|a|p)?(?=\s)", RegexOptions.IgnoreCase)
                    .Cast<Match>().LastOrDefault(x => x.Groups[2].Success || x.Groups[3].Success || x.Index >= after);
                if (t != null)
                {
                    int h = int.Parse(t.Groups[1].Value, CultureInfo.InvariantCulture);
                    int m = t.Groups[2].Success ? int.Parse(t.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
                    string ap = t.Groups[3].Value.ToLowerInvariant();
                    if (ap.StartsWith("p", StringComparison.Ordinal) && h < 12) h += 12;
                    if (ap.StartsWith("a", StringComparison.Ordinal) && h == 12) h = 0;
                    if (ap.Length == 0 && (h >= 1 && h <= 6 || timeGuessed && h < 12)) h += 12;    // "due 5:00" and "tonight 8" mean the evening
                    if (ap.Length == 0 && h == 11 && m == 59) h = 23;  // "11:59" is the classic midnight deadline
                    if (h < 24 && m < 60)
                    {
                        time = new TimeSpan(h, m, 0);
                        s = s.Remove(t.Index, t.Length).Insert(t.Index, " ");
                    }
                }
            }

            if (!time.HasValue && partOfDay.HasValue) time = partOfDay;
            if (time.HasValue && !date.HasValue) date = now.Date + time.Value < now ? now.Date.AddDays(1) : now.Date;

            string title = Regex.Replace(s, @"\s+(due|by|at|on)\s*$", " ", RegexOptions.IgnoreCase);
            title = Regex.Replace(title, @"\s+(due|by)\s+(?=\S)", " ", RegexOptions.IgnoreCase);
            title = Regex.Replace(title, @"\s+", " ").Trim();
            if (title.Length == 0) title = text.Trim();

            if (someday && list.Length == 0) list = TaskList.Someday;
            if (waiting && list.Length == 0) list = TaskList.Waiting;
            if (waiting && title.Length > 0) title = char.ToUpper(title[0], CultureInfo.CurrentCulture) + title.Substring(1);
            var item = new DueItem { Title = title, Source = "Dayline", Kind = "task", Course = list, Repeat = repeat, Key = "t" + Guid.NewGuid().ToString("N").Substring(0, 12),
                Start = start, Minutes = minutes, Priority = priority, Place = place, Nag = nag };
            if (repeat.Length > 0 && !date.HasValue) date = now.Date;
            if (date.HasValue)
            {
                item.Due = date.Value.Date + (time ?? TimeSpan.Zero);
                item.DateOnly = !time.HasValue;
            }
            return item;
        }
    }

    // One finished thing, kept for the done list, personal bests and the term recap.
    public sealed class DoneEntry
    {
        public DateTime At;
        public string Key = "", Title = "", Course = "", Source = "";
        public bool Late;
    }

    // The tasks typed into Dayline, plus which outside items were ticked off here.
    public sealed class TaskList
    {
        public const string Inbox = "To-do";
        public const string Someday = "Someday";
        public const string Waiting = "Waiting on";
        public static readonly string[] Starter = { Inbox, "Home", "Errands", "Groceries", "Personal", Waiting, Someday };

        // Someday items are parked: they stay off the widget and the due list until given a day.
        public static bool IsParked(DueItem i) { return i.Source == "Dayline" && string.Equals(i.Course, Someday, StringComparison.CurrentCultureIgnoreCase); }

        public readonly List<DueItem> Items = new List<DueItem>();
        public readonly HashSet<string> DoneElsewhere = new HashSet<string>();   // Canvas/Lyceum keys ticked in Dayline
        public readonly List<string> Lists = new List<string>();                 // the user's lists, in order; empty means the starter set
        public readonly List<PlanBlock> Blocks = new List<PlanBlock>();          // time planned into free gaps
        public readonly Dictionary<string, string> Notes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // a note per course
        public readonly List<Habit> Habits = new List<Habit>();
        public readonly List<Routine> Routines = new List<Routine>();
        public readonly List<DoneEntry> DoneLog = new List<DoneEntry>();         // everything ticked off, for the done list and reviews
        public readonly Dictionary<string, string> Meta = new Dictionary<string, string>(StringComparer.Ordinal);   // small saved values: seen feedback, highlight, habits

        // "Replan the rest of today": your own unfinished tasks from today and earlier move to tomorrow, same time of day.
        public int Replan(DateTime now)
        {
            int moved = 0;
            foreach (DueItem i in Items.Where(i => !i.Done && i.Source == "Dayline" && i.Due.HasValue && i.Due.Value.Date <= now.Date && !TaskList.IsParked(i)
                && (i.DateOnly || i.Due.Value < now)))
            {
                i.Due = now.Date.AddDays(1) + (i.DateOnly ? TimeSpan.Zero : i.Due.Value.TimeOfDay);
                if (i.Start.HasValue && i.Start.Value.Date <= now.Date) i.Start = null;
                moved++;
            }
            return moved;
        }

        // When an item was last ticked off, from the done log.
        public DateTime? LastDone(string key)
        {
            DoneEntry d = DoneLog.Where(x => x.Key == key).OrderByDescending(x => x.At).FirstOrDefault();
            return d == null ? (DateTime?)null : d.At;
        }

        public string Get(string key) { string v; return Meta.TryGetValue(key, out v) ? v : ""; }

        // Today's highlight: the one item that makes today a win. Forgotten the next day.
        public string HighlightKey(DateTime now)
        {
            string[] h = Get("highlight").Split('|');
            return h.Length == 2 && h[1] == now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ? h[0] : null;
        }

        public void SetHighlight(DueItem item, DateTime now)
        {
            Set("highlight", item == null ? "" : item.Key + "|" + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }
        public void Set(string key, string value) { if (string.IsNullOrEmpty(value)) Meta.Remove(key); else Meta[key] = value; }

        public string NoteFor(string course)
        {
            string n;
            return Notes.TryGetValue(course ?? "", out n) ? n : "";
        }

        public void SetNote(string course, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) Notes.Remove(course);
            else Notes[course] = text.Trim();
        }

        public List<PlanBlock> BlocksOn(DateTime day)
        {
            return Blocks.Where(b => b.Start.Date == day.Date).OrderBy(b => b.Start).ToList();
        }

        // Every list in order: the saved ones, then any a task names that isn't saved yet.
        public List<string> AllLists()
        {
            var all = new List<string>(Lists.Count > 0 ? (IEnumerable<string>)Lists : Starter);
            if (!all.Contains(Inbox)) all.Insert(0, Inbox);
            if (!all.Any(l => Same(l, Someday))) all.Add(Someday);
            foreach (DueItem i in Items.Where(i => i.Source == "Dayline"))
                if (!all.Any(l => Same(l, i.List))) all.Add(i.List);
            return all;
        }

        // List names travel as #tags, so they keep to letters, digits and spaces.
        public static string CleanName(string name)
        {
            string s = Regex.Replace(name ?? "", @"[^\p{L}\d _-]", "").Replace('_', ' ').Replace('-', ' ');
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length > 30 ? s.Substring(0, 30).Trim() : s;
        }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase); }

        // Quick capture into a list. A #tag in the text wins over the list it was typed into.
        public DueItem Add(string text, DateTime now, string list = null)
        {
            // "g milk" goes on the list starting with g. A and I are words, not prefixes.
            Match prefix = Regex.Match(text.Trim(), @"^([b-hj-zB-HJ-Z])\s+(\S.*)$");
            string prefixed = null;
            if (prefix.Success && !text.Contains("#"))
            {
                char c = char.ToLowerInvariant(prefix.Groups[1].Value[0]);
                prefixed = AllLists().FirstOrDefault(l => l != Inbox && char.ToLowerInvariant(l[0]) == c);
                if (prefixed != null) text = prefix.Groups[2].Value;
            }
            DueItem item = QuickAdd.Parse(text, now);
            if (prefixed != null && item.Course.Length == 0) item.Course = prefixed;
            if (item.Course.Length == 0 && !string.IsNullOrEmpty(list)) item.Course = list;
            item.Added = now.Date;
            Canonical(item);
            Items.Add(item);
            return item;
        }

        // Retypes a task from its text, keeping who it is and whether it's done.
        public void Edit(DueItem item, string text, DateTime now)
        {
            DueItem own = Items.FirstOrDefault(i => i.Key == item.Key);
            if (own == null || text.Trim().Length == 0) return;
            DueItem fresh = QuickAdd.Parse(text, now);
            own.Title = fresh.Title;
            own.Course = fresh.Course;
            own.Due = fresh.Due;
            own.DateOnly = fresh.DateOnly;
            if (!Spaced.Is(own) || fresh.Repeat.Length > 0) own.Repeat = fresh.Repeat;
            own.Start = fresh.Start;
            own.Minutes = fresh.Minutes;
            own.Priority = fresh.Priority;
            own.Place = fresh.Place;
            Canonical(own);
        }

        // Saves a task filled in on the form: a new one is added, an existing one (same key) takes the form's fields.
        public DueItem Put(DueItem form, DateTime now)
        {
            if (form.Title.Trim().Length == 0) return null;
            DueItem own = Items.FirstOrDefault(i => i.Key == form.Key);
            if (own == null)
            {
                own = new DueItem { Key = form.Key.Length > 0 ? form.Key : "t" + Guid.NewGuid().ToString("N").Substring(0, 12), Source = "Dayline", Added = now.Date };
                Items.Add(own);
            }
            own.Title = form.Title.Trim();
            own.Details = (form.Details ?? "").Replace("\r", "").Trim();
            own.Course = form.Course ?? "";
            own.Due = form.Due;
            own.DateOnly = form.DateOnly;
            own.Start = form.Start;
            own.Minutes = Math.Max(0, form.Minutes);
            own.Priority = form.Priority;
            own.Place = (form.Place ?? "").Trim().TrimStart('@');
            own.Repeat = form.Repeat ?? "";
            own.Nag = form.Nag;
            Canonical(own);
            return own;
        }

        static DateTime NextWeekday(DateTime from)
        {
            DateTime d = from.AddDays(1);
            while (d.DayOfWeek == DayOfWeek.Saturday || d.DayOfWeek == DayOfWeek.Sunday) d = d.AddDays(1);
            return d;
        }

        public void Remove(DueItem item) { Items.RemoveAll(i => i.Key == item.Key); }

        public void MoveTo(DueItem item, string list)
        {
            DueItem own = Items.FirstOrDefault(i => i.Key == item.Key);
            if (own == null) return;
            own.Course = list;
            Canonical(own);
        }

        public void SetDue(DueItem item, DateTime? day)
        {
            DueItem own = Items.FirstOrDefault(i => i.Key == item.Key);
            if (own == null) return;
            if (!day.HasValue) { own.Due = null; own.DateOnly = false; own.Repeat = ""; return; }
            if (own.Due.HasValue && !own.DateOnly) own.Due = day.Value.Date + own.Due.Value.TimeOfDay;    // keep the time
            else { own.Due = day.Value.Date; own.DateOnly = true; }
        }

        // Returns the name used, or null when that name is taken or blank.
        public string AddList(string name)
        {
            name = CleanName(name);
            if (name.Length == 0 || AllLists().Any(l => Same(l, name))) return null;
            Pin();
            Lists.Add(name);
            return name;
        }

        public bool RenameList(string from, string to)
        {
            to = CleanName(to);
            if (to.Length == 0 || Same(from, Inbox)) return false;
            if (!Same(from, to) && AllLists().Any(l => Same(l, to))) return false;
            Pin();
            int at = Lists.FindIndex(l => Same(l, from));
            if (at >= 0) Lists[at] = to; else Lists.Add(to);
            foreach (DueItem i in Items.Where(i => i.Source == "Dayline" && Same(i.List, from))) i.Course = to;
            return true;
        }

        // Deleting a list keeps its tasks: they go back to To-do.
        public void DeleteList(string name)
        {
            if (Same(name, Inbox)) return;
            Pin();
            Lists.RemoveAll(l => Same(l, name));
            foreach (DueItem i in Items.Where(i => i.Source == "Dayline" && Same(i.List, name))) i.Course = "";
        }

        // Saves the current order so edits don't fall back to the starter set.
        void Pin()
        {
            if (Lists.Count == 0) Lists.AddRange(AllLists());
        }

        // "errands" from a #tag joins the existing "Errands" list; To-do is stored as no list.
        void Canonical(DueItem item)
        {
            if (Same(item.Course, Inbox)) { item.Course = ""; return; }
            string match = AllLists().FirstOrDefault(l => Same(l, item.Course));
            if (match != null) item.Course = match;
        }

        // For undo: the whole list as it was, and a way back to it.
        public string Snapshot() { return Serialize(); }

        public void Restore(string snapshot)
        {
            TaskList old = Parse(snapshot);
            Items.Clear(); Items.AddRange(old.Items);
            DoneElsewhere.Clear(); DoneElsewhere.UnionWith(old.DoneElsewhere);
            Lists.Clear(); Lists.AddRange(old.Lists);
            Blocks.Clear(); Blocks.AddRange(old.Blocks);
            Notes.Clear(); foreach (var n in old.Notes) Notes[n.Key] = n.Value;
            Meta.Clear(); foreach (var n in old.Meta) Meta[n.Key] = n.Value;
            Habits.Clear(); Habits.AddRange(old.Habits);
            DoneLog.Clear(); DoneLog.AddRange(old.DoneLog);
            Routines.Clear(); Routines.AddRange(old.Routines);
        }

        public static TaskList Parse(string text)
        {
            var list = new TaskList();
            foreach (string raw in text.Split('\n'))
            {
                string[] f = raw.TrimEnd('\r').Split('\t');
                if (f[0] == "T" && f.Length >= 5)
                {
                    var i = new DueItem { Key = f[1], Title = Unescape(f[2]), Source = "Dayline", Done = f[4] == "1" };
                    if (f[3].Length > 0)
                    {
                        DateTime d;
                        if (DateTime.TryParseExact(f[3], new[] { "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                        {
                            i.Due = d;
                            i.DateOnly = f[3].Length == 10;
                        }
                    }
                    if (f.Length >= 6) i.Course = Unescape(f[5]);
                    DateTime on;
                    if (f.Length >= 7 && DateTime.TryParseExact(f[6], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out on)) i.DoneOn = on;
                    if (f.Length >= 8) i.Repeat = f[7];
                    DateTime st;
                    if (f.Length >= 9 && DateTime.TryParseExact(f[8], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out st)) i.Start = st;
                    int n;
                    if (f.Length >= 10 && int.TryParse(f[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) i.Minutes = n;
                    if (f.Length >= 11 && int.TryParse(f[10], NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) i.Priority = n;
                    if (f.Length >= 12) i.Place = Unescape(f[11]);
                    if (f.Length >= 13) i.Nag = f[12].Contains("nag");
                    DateTime ad;
                    if (f.Length >= 14 && DateTime.TryParseExact(f[13], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out ad)) i.Added = ad;
                    if (f.Length >= 17) { i.GoogleId = f[14]; i.GoogleList = f[15]; i.GoogleSig = Unescape(f[16]); }
                    if (f.Length >= 18) i.Details = Unescape(f[17]);
                    list.Items.Add(i);
                }
                else if (f[0] == "X" && f.Length == 2) list.DoneElsewhere.Add(f[1]);
                else if (f[0] == "L" && f.Length == 2) list.Lists.Add(Unescape(f[1]));
                else if (f[0] == "N" && f.Length == 3) list.Notes[Unescape(f[1])] = Unescape(f[2]);
                else if (f[0] == "M" && f.Length == 3) list.Meta[Unescape(f[1])] = Unescape(f[2]);
                else if (f[0] == "H" || f[0] == "HL" || f[0] == "HR" || f[0] == "HN") Habit.Read(f, list.Habits, Unescape);
                else if (f[0] == "RT") { Routine r = Routine.Read(f, Unescape); if (r != null) list.Routines.Add(r); }
                else if (f[0] == "D" && f.Length >= 7)
                {
                    DateTime at;
                    if (DateTime.TryParseExact(f[1], "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out at))
                        list.DoneLog.Add(new DoneEntry { At = at, Key = f[2], Title = Unescape(f[3]), Course = Unescape(f[4]), Source = f[5], Late = f[6] == "1" });
                }
                else if (f[0] == "B" && f.Length >= 7)
                {
                    DateTime a, b;
                    if (DateTime.TryParseExact(f[4], "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out a) &&
                        DateTime.TryParseExact(f[5], "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out b))
                        list.Blocks.Add(new PlanBlock { Key = f[1], Title = Unescape(f[2]), Kind = f[3], Start = a, End = b, Link = Unescape(f[6]) });
                }
            }
            return list;
        }

        public string Serialize()
        {
            var sb = new StringBuilder();
            foreach (DueItem i in Items)
            {
                string due = !i.Due.HasValue ? "" : i.Due.Value.ToString(i.DateOnly ? "yyyy-MM-dd" : "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);
                sb.Append("T\t").Append(i.Key).Append('\t').Append(Escape(i.Title)).Append('\t').Append(due)
                  .Append('\t').Append(i.Done ? "1" : "0").Append('\t').Append(Escape(i.Course))
                  .Append('\t').Append(i.DoneOn.HasValue ? i.DoneOn.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "")
                  .Append('\t').Append(i.Repeat)
                  .Append('\t').Append(i.Start.HasValue ? i.Start.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "")
                  .Append('\t').Append(i.Minutes.ToString(CultureInfo.InvariantCulture))
                  .Append('\t').Append(i.Priority.ToString(CultureInfo.InvariantCulture))
                  .Append('\t').Append(Escape(i.Place))
                  .Append('\t').Append(i.Nag ? "nag" : "")
                  .Append('\t').Append(i.Added.HasValue ? i.Added.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "")
                  .Append('\t').Append(i.GoogleId).Append('\t').Append(i.GoogleList).Append('\t').Append(Escape(i.GoogleSig))
                  .Append('\t').Append(Escape(i.Details)).Append('\n');
            }
            foreach (string k in DoneElsewhere) sb.Append("X\t").Append(k).Append('\n');
            foreach (string l in Lists) sb.Append("L\t").Append(Escape(l)).Append('\n');
            foreach (var n in Notes) sb.Append("N\t").Append(Escape(n.Key)).Append('\t').Append(Escape(n.Value)).Append('\n');
            foreach (Habit h in Habits) foreach (string line in h.Lines(Escape)) sb.Append(line).Append('\n');
            foreach (Routine r in Routines) sb.Append(r.Line(Escape)).Append('\n');
            foreach (DoneEntry d in DoneLog)
                sb.Append("D\t").Append(d.At.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture)).Append('\t').Append(d.Key).Append('\t')
                  .Append(Escape(d.Title)).Append('\t').Append(Escape(d.Course)).Append('\t').Append(d.Source).Append('\t').Append(d.Late ? "1" : "0").Append('\n');
            foreach (var n in Meta) sb.Append("M\t").Append(Escape(n.Key)).Append('\t').Append(Escape(n.Value)).Append('\n');
            foreach (PlanBlock b in Blocks)
                sb.Append("B\t").Append(b.Key).Append('\t').Append(Escape(b.Title)).Append('\t').Append(b.Kind).Append('\t')
                  .Append(b.Start.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture)).Append('\t')
                  .Append(b.End.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture)).Append('\t').Append(Escape(b.Link)).Append('\n');
            return sb.ToString();
        }

        // Done tasks older than a week are dropped so the file doesn't grow forever.
        public void Prune(DateTime now)
        {
            Items.RemoveAll(i => i.Done && (i.DoneOn ?? i.Due ?? now).Date < now.Date.AddDays(-7));
            Blocks.RemoveAll(b => b.End < now.Date.AddDays(-1));
            DoneLog.RemoveAll(d => d.At < now.Date.AddDays(-400));      // a year and a bit, for the year view and term recap
        }

        // Ticking a repeating task moves it to its next date instead of finishing it.
        public void SetDone(DueItem item, bool done, DateTime now)
        {
            DoneLog.RemoveAll(d => d.Key == item.Key && d.At.Date == now.Date);
            if (done) DoneLog.Add(new DoneEntry { At = now, Key = item.Key, Title = item.Title, Course = item.Source == "Dayline" ? item.List : item.Course, Source = item.Source,
                Late = item.Due.HasValue && (item.DateOnly ? item.Due.Value.Date < now.Date : item.Due.Value < now) });
            DueItem own = Items.FirstOrDefault(i => i.Key == item.Key);
            if (own != null && done && Spaced.Is(own))
            {
                int step = Spaced.Step(own) + 1;
                if (step >= Spaced.Days.Length) { own.Done = true; own.DoneOn = now.Date; own.Repeat = ""; }
                else { own.Repeat = "spaced:" + step; own.Due = now.Date.AddDays(Spaced.Days[step] - Spaced.Days[step - 1]); own.DateOnly = true; }
            }
            else if (own != null && done && own.Repeat.Length > 0)
            {
                DateTime from = own.Due ?? now.Date;
                do
                {
                    from = own.Repeat == "daily" ? from.AddDays(1) : own.Repeat == "monthly" ? from.AddMonths(1) : own.Repeat == "yearly" ? from.AddYears(1)
                        : own.Repeat == "weekdays" ? NextWeekday(from)
                        : own.Repeat.StartsWith("days:", StringComparison.Ordinal) ? from.AddDays(Spaced.Gap(own.Repeat))
                        : own.Repeat.StartsWith("after:", StringComparison.Ordinal) ? now.Date.AddDays(Spaced.Gap(own.Repeat)) + (own.DateOnly ? TimeSpan.Zero : from.TimeOfDay)
                        : from.AddDays(7);
                } while (from.Date <= now.Date);
                own.Due = from;
                own.Done = false;
            }
            else if (own != null) { own.Done = done; own.DoneOn = done ? now.Date : (DateTime?)null; }
            else if (done) DoneElsewhere.Add(item.Key);
            else DoneElsewhere.Remove(item.Key);
        }

        // Applies ticks made in Dayline to items that came from elsewhere.
        public IEnumerable<DueItem> Overlay(IEnumerable<DueItem> outside)
        {
            foreach (DueItem i in outside)
            {
                if (DoneElsewhere.Contains(i.Key)) i.Done = true;
                yield return i;
            }
        }

        static string Escape(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n"); }
        static string Unescape(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char c = s[++i];
                    sb.Append(c == 't' ? '\t' : c == 'n' ? '\n' : c);
                }
                else sb.Append(s[i]);
            }
            return sb.ToString();
        }
    }
}
