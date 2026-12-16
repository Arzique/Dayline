using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Dayline
{
    // Something done regularly: "Gym 3x a week", "8 glasses of water", "Read 20 min every evening",
    // or a days-since counter for a habit being broken ("energy drink since").
    public sealed class Habit
    {
        public string Key = "h" + Guid.NewGuid().ToString("N").Substring(0, 10);
        public string Name = "";
        public string Description = "";     // optional, shown under the name
        public string Kind = "check";       // check, count, timer (minutes), since (days since last time)
        public int Target = 1;              // per day: 1 for a check, 8 glasses, 20 minutes
        public string Unit = "";            // "glasses", shown as "5 of 8 glasses"
        public int PerWeek;                 // 0: on its own schedule; 3: any three days a week
        public int EveryDays = 1;           // 1 daily, 2 every other day
        public string Part = "any";         // morning, afternoon, evening, any: when it shows on the widget
        public readonly HashSet<DayOfWeek> Days = new HashSet<DayOfWeek>();   // only these days (empty: any day)

        public bool OnDay(DateTime d) { return Days.Count == 0 || Days.Contains(d.DayOfWeek); }

        // "Weekdays", "Weekends", "Mon, Wed, Fri".
        public string DaysText()
        {
            var week = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };
            if (Days.Count == 5 && !Days.Contains(DayOfWeek.Saturday) && !Days.Contains(DayOfWeek.Sunday)) return "Weekdays";
            if (Days.Count == 2 && Days.Contains(DayOfWeek.Saturday) && Days.Contains(DayOfWeek.Sunday)) return "Weekends";
            return string.Join(", ", week.Where(Days.Contains).Select(d => CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(d)));
        }
        public DateTime Created = DateTime.Today;
        public DateTime? LastReset;         // since habits: the last slip
        public readonly Dictionary<DateTime, int> Log = new Dictionary<DateTime, int>();
        public readonly HashSet<DateTime> Rest = new HashSet<DateTime>();               // skipped on purpose
        public readonly Dictionary<DateTime, string> Notes = new Dictionary<DateTime, string>();

        public int On(DateTime day) { int v; return Log.TryGetValue(day.Date, out v) ? v : 0; }
        public bool Met(DateTime day) { return Kind != "since" && On(day) >= Target; }
        public bool Rested(DateTime day) { return Rest.Contains(day.Date); }

        public string Schedule()
        {
            if (Kind == "since") return "Days since";
            string s = Days.Count > 0 && PerWeek == 0 ? DaysText() : PerWeek > 0 ? PerWeek + (PerWeek == 1 ? " time" : " times") + " a week"
                : EveryDays == 2 ? "Every other day" : EveryDays > 2 ? "Every " + EveryDays + " days" : "Every day";
            if (Part != "any") s += ", " + Part;
            return s;
        }

        // Shows on the widget only during its part of the day.
        public bool ShowsNow(DateTime now)
        {
            int h = now.Hour;
            switch (Part)
            {
                case "morning": return h < 12;
                case "afternoon": return h >= 12 && h < 17;
                case "evening": return h >= 17;
                default: return true;
            }
        }

        static DateTime WeekStart(DateTime d) { return d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7)); }

        int DoneInWeek(DateTime anyDay)
        {
            DateTime s = WeekStart(anyDay);
            return Enumerable.Range(0, 7).Count(i => Met(s.AddDays(i)) || Rested(s.AddDays(i)));
        }

        // Still to do today: not met, not a rest day, and for flexible habits the week isn't covered yet.
        public bool DueToday(DateTime today)
        {
            if (Kind == "since" || Met(today) || Rested(today)) return false;
            if (PerWeek == 0 && !OnDay(today)) return false;
            if (PerWeek > 0) return DoneInWeek(today) < PerWeek;
            if (EveryDays > 1)
            {
                DateTime? last = LastMet(today.AddDays(-1));
                return !last.HasValue || (today.Date - last.Value).TotalDays >= EveryDays;
            }
            return true;
        }

        DateTime? LastMet(DateTime from)
        {
            for (DateTime d = from.Date; d >= Created.Date.AddDays(-1); d = d.AddDays(-1)) if (Met(d)) return d;
            return null;
        }

        // The run that ends at (or just before) this day: days for daily habits, weeks for "3x a week".
        public int StreakAt(DateTime today)
        {
            if (Kind == "since") return (int)(today.Date - (LastReset ?? Created).Date).TotalDays;
            if (PerWeek > 0)
            {
                DateTime w = WeekStart(today);
                if (DoneInWeek(w) < PerWeek) w = w.AddDays(-7);         // this week isn't over yet
                int weeks = 0;
                while (w >= WeekStart(Created).AddDays(-7) && DoneInWeek(w) >= PerWeek) { weeks++; w = w.AddDays(-7); }
                return weeks;
            }
            DateTime d = today.Date;
            if (!Met(d)) d = d.AddDays(-1);                             // today can still be done
            int run = 0, gap = 0;
            for (; d >= Created.Date.AddDays(-1); d = d.AddDays(-1))
            {
                if (Met(d)) { run++; gap = 0; }
                else if (Rested(d) || !OnDay(d)) continue;              // a planned rest or an off day keeps the streak
                else if (++gap >= EveryDays) break;
            }
            return run;
        }

        public int BestStreak(DateTime today)
        {
            if (Kind == "since")
            {
                int best = StreakAt(today);
                return Math.Max(best, Bests.Count > 0 ? Bests.Max() : 0);
            }
            int top = 0;
            for (DateTime d = Created.Date; d <= today.Date; d = d.AddDays(PerWeek > 0 ? 7 : 1)) top = Math.Max(top, StreakAt(d));
            return Math.Max(top, StreakAt(today));
        }

        public readonly List<int> Bests = new List<int>();       // since habits: the length of each run before a reset

        public string StreakText(DateTime today)
        {
            int n = StreakAt(today);
            if (Kind == "since") return n + (n == 1 ? " day" : " days");
            if (n == 0) return "";
            return n + (PerWeek > 0 ? (n == 1 ? " week" : " weeks") : (n == 1 ? " day" : " days")) + " in a row";
        }

        // "5 of 8 glasses", "12 of 20 min", "2 of 3 this week", "Done", "Rest day".
        public string Progress(DateTime today)
        {
            if (Kind == "since") return StreakText(today) + " since";
            if (Rested(today)) return "Rest day";
            if (PerWeek > 0 && Target == 1) return DoneInWeek(today) + " of " + PerWeek + " this week";
            if (Kind == "count") return On(today) + " of " + Target + (Unit.Length > 0 ? " " + Unit : "");
            if (Kind == "timer") return On(today) + " of " + Target + " min";
            return Met(today) ? "Done" : "Not yet";
        }

        public void Add(DateTime day, int amount)
        {
            int v = Math.Max(0, On(day) + amount);
            if (v == 0) Log.Remove(day.Date); else Log[day.Date] = v;
            Rest.Remove(day.Date);
        }

        public void Reset(DateTime now)
        {
            Bests.Add(StreakAt(now));
            LastReset = now.Date;
        }

        // "Gym 3x a week", "8 glasses of water", "Read 20 min evening", "Bible reading every morning",
        // "Stretch every other day", "Energy drink since".
        public static Habit Parse(string text, DateTime now)
        {
            var h = new Habit { Created = now.Date };
            string s = " " + text.Trim() + " ";
            Func<string, Match> take = pattern =>
            {
                Match m = Regex.Match(s, pattern, RegexOptions.IgnoreCase);
                if (m.Success) s = s.Remove(m.Index, m.Length).Insert(m.Index, " ");
                return m;
            };

            if (take(@"\s(?:days\s+)?since(?:\s+last)?(?=\s)").Success) h.Kind = "since";
            Match week = take(@"\s(\d+)\s*(?:x|times)\s*(?:a|per|/|each)?\s*week(?=\s)");
            if (week.Success) h.PerWeek = Math.Max(1, Math.Min(7, int.Parse(week.Groups[1].Value, CultureInfo.InvariantCulture)));
            if (take(@"\severy\s+other\s+day(?=\s)").Success) h.EveryDays = 2;
            Match every = take(@"\severy\s+(\d+)\s+days(?=\s)");
            if (every.Success) h.EveryDays = Math.Max(1, int.Parse(every.Groups[1].Value, CultureInfo.InvariantCulture));
            if (take(@"\s(?:on\s+|every\s+)?weekdays?(?=\s)").Success) foreach (DayOfWeek d in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday }) h.Days.Add(d);
            else if (take(@"\s(?:on\s+|every\s+)?weekends?(?=\s)").Success) { h.Days.Add(DayOfWeek.Saturday); h.Days.Add(DayOfWeek.Sunday); }
            Match part = take(@"\s(?:every\s+|in\s+the\s+|each\s+)?(morning|afternoon|evening|night)s?(?=\s)");
            if (part.Success) { string p = part.Groups[1].Value.ToLowerInvariant(); h.Part = p == "night" ? "evening" : p; }
            take(@"\s(?:daily|every\s+day|each\s+day|a\s+day|per\s+day)(?=\s)");
            Match minutes = take(@"\s(\d+)\s*(?:m|min|mins|minutes)(?=\s)");
            if (minutes.Success && h.Kind != "since") { h.Kind = "timer"; h.Target = int.Parse(minutes.Groups[1].Value, CultureInfo.InvariantCulture); }
            else if (h.Kind != "since")
            {
                Match count = take(@"\s(\d+)\s*(glasses|cups|pages|times|reps|chapters|steps|servings|laps|)(?:\s+of)?(?=\s)");
                if (count.Success)
                {
                    int n = int.Parse(count.Groups[1].Value, CultureInfo.InvariantCulture);
                    if (n > 1) { h.Kind = "count"; h.Target = n; h.Unit = count.Groups[2].Value.ToLowerInvariant(); }
                }
            }
            string name = Regex.Replace(s, @"\s+", " ").Trim();
            if (name.Length == 0) name = text.Trim();
            h.Name = char.ToUpper(name[0], CultureInfo.CurrentCulture) + name.Substring(1);
            return h;
        }

        // ---------------------------------------------------------------- file lines

        static string D(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
        static bool TryD(string s, out DateTime d) { return DateTime.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d); }

        public IEnumerable<string> Lines(Func<string, string> esc)
        {
            yield return string.Join("\t", "H", Key, esc(Name), Kind, Target.ToString(CultureInfo.InvariantCulture), esc(Unit),
                PerWeek.ToString(CultureInfo.InvariantCulture), EveryDays.ToString(CultureInfo.InvariantCulture), Part, D(Created),
                LastReset.HasValue ? D(LastReset.Value) : "", string.Join(",", Bests.Select(b => b.ToString(CultureInfo.InvariantCulture))), esc(Description),
                string.Join(",", Days.OrderBy(d => (int)d).Select(d => ((int)d).ToString(CultureInfo.InvariantCulture))));
            foreach (var l in Log.OrderBy(l => l.Key)) yield return string.Join("\t", "HL", Key, D(l.Key), l.Value.ToString(CultureInfo.InvariantCulture));
            foreach (DateTime r in Rest.OrderBy(r => r)) yield return string.Join("\t", "HR", Key, D(r));
            foreach (var n in Notes.OrderBy(n => n.Key)) yield return string.Join("\t", "HN", Key, D(n.Key), esc(n.Value));
        }

        // Reads one H, HL, HR or HN line into the list.
        public static void Read(string[] f, List<Habit> habits, Func<string, string> unesc)
        {
            if (f[0] == "H" && f.Length >= 10)
            {
                var h = new Habit { Key = f[1], Name = unesc(f[2]), Kind = f[3], Unit = unesc(f[5]), Part = f[8] };
                int n;
                if (int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) h.Target = Math.Max(1, n);
                if (int.TryParse(f[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) h.PerWeek = n;
                if (int.TryParse(f[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) h.EveryDays = Math.Max(1, n);
                DateTime d;
                if (TryD(f[9], out d)) h.Created = d;
                if (f.Length >= 11 && TryD(f[10], out d)) h.LastReset = d;
                if (f.Length >= 13) h.Description = unesc(f[12]);
                if (f.Length >= 14) foreach (string x in f[13].Split(',')) if (int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n >= 0 && n <= 6) h.Days.Add((DayOfWeek)n);
                if (f.Length >= 12) foreach (string b in f[11].Split(',')) if (int.TryParse(b, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) h.Bests.Add(n);
                habits.Add(h);
                return;
            }
            Habit owner = f.Length >= 3 ? habits.FirstOrDefault(x => x.Key == f[1]) : null;
            DateTime day;
            if (owner == null || !TryD(f[2], out day)) return;
            int v;
            if (f[0] == "HL" && f.Length >= 4 && int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) owner.Log[day] = v;
            else if (f[0] == "HR") owner.Rest.Add(day);
            else if (f[0] == "HN" && f.Length >= 4) owner.Notes[day] = unesc(f[3]);
        }
    }

    // A routine: steps done in order, each with a time, like "Morning: shower 10, breakfast 15, pack bag 5".
    public sealed class Routine
    {
        public string Key = Guid.NewGuid().ToString("N").Substring(0, 10);
        public string Name = "";
        public List<Tuple<string, int>> Steps = new List<Tuple<string, int>>();

        public int Total { get { return Steps.Sum(s => s.Item2); } }

        public static Routine Parse(string text)
        {
            var r = new Routine();
            text = (text ?? "").Trim();
            int colon = text.IndexOf(':');
            string rest = text;
            if (colon > 0) { r.Name = text.Substring(0, colon).Trim(); rest = text.Substring(colon + 1); }
            foreach (string raw in rest.Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string part = raw.Trim();
                if (part.Length == 0) continue;
                Match m = Regex.Match(part, @"^(.*?)\s*(\d+)\s*(m|min|mins|minutes?)?$", RegexOptions.IgnoreCase);
                if (m.Success && m.Groups[1].Value.Trim().Length > 0)
                    r.Steps.Add(Tuple.Create(Cap(m.Groups[1].Value.Trim()), Math.Max(1, Math.Min(240, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)))));
                else r.Steps.Add(Tuple.Create(Cap(part), 5));
            }
            if (r.Name.Length == 0) r.Name = r.Steps.Count > 0 ? "Routine" : Cap(rest.Trim());
            return r;
        }

        static string Cap(string s) { return s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.CurrentCulture) + s.Substring(1); }

        public string Describe()
        {
            return Name + ": " + string.Join(", ", Steps.Select(s => s.Item1 + " " + s.Item2));
        }

        // When you'd finish if you started now (or at a given step, with time left on it).
        public DateTime FinishAt(DateTime now, int step, TimeSpan leftOnStep)
        {
            return now + leftOnStep + TimeSpan.FromMinutes(Steps.Skip(step + 1).Sum(s => s.Item2));
        }

        public string Line(Func<string, string> esc)
        {
            return "RT\t" + Key + "\t" + esc(Name) + "\t" + string.Join("\u001f", Steps.Select(s => esc(s.Item1) + "\u001e" + s.Item2.ToString(CultureInfo.InvariantCulture)));
        }

        public static Routine Read(string[] f, Func<string, string> unesc)
        {
            if (f.Length < 4) return null;
            var r = new Routine { Key = f[1], Name = unesc(f[2]) };
            foreach (string s in f[3].Split(new[] { '\u001f' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = s.Split('\u001e');
                int n;
                if (p.Length == 2 && int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) r.Steps.Add(Tuple.Create(unesc(p[0]), n));
            }
            return r;
        }
    }
}
