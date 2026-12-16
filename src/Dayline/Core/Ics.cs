using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Dayline
{
    // One occurrence of an event, in the machine's local time.
    public sealed class CalEvent
    {
        public string Key;              // stable across refreshes: uid + start
        public string Title = "";
        public string Location = "";
        public string Notes = "";
        public string MeetUrl;
        public int CalendarIndex;
        public DateTime Start;
        public DateTime End;            // exclusive for all-day events
        public bool AllDay;
        public bool Free;               // shows as "free" in Google Calendar, so it can't clash with anything
        public string BlockKey;         // set when this is a block planned in Dayline's free time
        public string BlockKind;        // study, focus, task, break, meal, exercise, custom
        public string Uid = "";         // the feed's UID, "abc123@google.com" for Google events
        public string Instance;         // for one meeting of a series: its original start, as Google names instances

        // The event's own page in Google Calendar, when it came from a Google feed; that day in Google Calendar when only the
        // feed is Google's; null for other calendars.
        public string GoogleUrl(string feedUrl)
        {
            Match cal = Regex.Match(feedUrl ?? "", @"/calendar/ical/([^/]+)/", RegexOptions.IgnoreCase);
            if (cal.Success && Uid.EndsWith("@google.com", StringComparison.OrdinalIgnoreCase))
            {
                string id = Uid.Substring(0, Uid.Length - "@google.com".Length) + (Instance != null ? "_" + Instance : "");
                string calId = Uri.UnescapeDataString(cal.Groups[1].Value);
                string eid = Convert.ToBase64String(Encoding.UTF8.GetBytes(id + " " + calId)).TrimEnd('=');
                return "https://calendar.google.com/calendar/event?eid=" + Uri.EscapeDataString(eid);
            }
            if ((feedUrl ?? "").IndexOf("google.com", StringComparison.OrdinalIgnoreCase) < 0) return null;     // another kind of calendar: no page to open
            return "https://calendar.google.com/calendar/r/day/" + Start.Year + "/" + Start.Month + "/" + Start.Day;
        }
    }

    public sealed class NotACalendarException : Exception { }

    // Google's feeds name zones in IANA form ("America/Chicago"); Windows wants its own IDs.
    public static class Zones
    {
        public static TimeZoneInfo Local = TimeZoneInfo.Local;

        static readonly Dictionary<string, TimeZoneInfo> cache =
            new Dictionary<string, TimeZoneInfo>(StringComparer.OrdinalIgnoreCase);

        [DllImport("icu.dll", CharSet = CharSet.Unicode, CallingConvention = CallingConvention.Cdecl)]
        static extern int ucal_getWindowsTimeZoneID(string id, int len, StringBuilder winid, int capacity, ref int status);

        public static TimeZoneInfo Find(string tzid)
        {
            lock (cache)
            {
                TimeZoneInfo zone;
                if (!cache.TryGetValue(tzid, out zone))
                {
                    zone = Lookup(tzid);
                    cache[tzid] = zone;
                }
                return zone;
            }
        }

        static TimeZoneInfo Lookup(string tzid)
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(tzid); }
            catch (Exception) { }
            try
            {
                var win = new StringBuilder(128);
                int status = 0;
                int n = ucal_getWindowsTimeZoneID(tzid, tzid.Length, win, win.Capacity, ref status);
                if (status <= 0 && n > 0) return TimeZoneInfo.FindSystemTimeZoneById(win.ToString());
            }
            catch (Exception) { }
            return null;    // treated as floating time
        }

        public static DateTime ToLocal(DateTime wall, TimeZoneInfo zone)
        {
            if (zone == null) return wall;
            return DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(Valid(wall, zone), zone, Local), DateTimeKind.Unspecified);
        }

        public static DateTime ToUtc(DateTime wall, TimeZoneInfo zone)
        {
            if (zone == null) return wall;
            return TimeZoneInfo.ConvertTime(Valid(wall, zone), zone, TimeZoneInfo.Utc);
        }

        // A wall-clock time inside a spring-forward gap doesn't exist; slide it past the gap.
        static DateTime Valid(DateTime wall, TimeZoneInfo zone)
        {
            var w = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
            return zone.IsInvalidTime(w) ? w.AddHours(1) : w;
        }
    }

    struct IcsTime
    {
        public DateTime Wall;
        public TimeZoneInfo Zone;       // null = floating
        public bool IsDate;

        // Identity of a moment, for matching EXDATE and RECURRENCE-ID against occurrences.
        public static long KeyOf(DateTime wall, TimeZoneInfo zone, bool isDate)
        {
            return isDate ? wall.Date.Ticks : Zones.ToUtc(wall, zone).Ticks;
        }

        public long Key { get { return KeyOf(Wall, Zone, IsDate); } }

        public static bool TryParse(string value, string tzid, out IcsTime time)
        {
            time = new IcsTime();
            value = value.Trim();
            DateTime parsed;
            if (value.Length == 8)
            {
                if (!DateTime.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) return false;
                time.Wall = parsed;
                time.IsDate = true;
                return true;
            }
            bool utc = value.EndsWith("Z", StringComparison.OrdinalIgnoreCase);
            if (utc) value = value.Substring(0, value.Length - 1);
            if (!DateTime.TryParseExact(value, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) return false;
            time.Wall = parsed;
            if (utc) time.Zone = TimeZoneInfo.Utc;
            else if (tzid != null) time.Zone = Zones.Find(tzid);
            return true;
        }
    }

    struct ByDayEntry
    {
        public int Ord;                 // 0 = every such weekday in the period
        public DayOfWeek Day;
    }

    sealed class Rule
    {
        public string Freq;
        public int Interval = 1;
        public int Count;
        public IcsTime? Until;
        public DayOfWeek Wkst = DayOfWeek.Monday;
        public readonly List<ByDayEntry> ByDay = new List<ByDayEntry>();
        public readonly List<int> ByMonthDay = new List<int>();
        public readonly List<int> ByMonth = new List<int>();
        public readonly List<int> BySetPos = new List<int>();

        static readonly string[] Weekdays = { "SU", "MO", "TU", "WE", "TH", "FR", "SA" };
        static readonly Regex ByDayRx = new Regex(@"^([+-]?\d+)?(SU|MO|TU|WE|TH|FR|SA)$", RegexOptions.IgnoreCase);

        public static Rule Parse(string text)
        {
            var r = new Rule();
            foreach (string part in text.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string v = part.Substring(eq + 1);
                switch (part.Substring(0, eq).ToUpperInvariant())
                {
                    case "FREQ": r.Freq = v.ToUpperInvariant(); break;
                    case "INTERVAL": int.TryParse(v, out r.Interval); break;
                    case "COUNT": int.TryParse(v, out r.Count); break;
                    case "UNTIL":
                        IcsTime until;
                        if (IcsTime.TryParse(v, null, out until)) r.Until = until;
                        break;
                    case "WKST":
                        int w = Array.IndexOf(Weekdays, v.ToUpperInvariant());
                        if (w >= 0) r.Wkst = (DayOfWeek)w;
                        break;
                    case "BYDAY":
                        foreach (string d in v.Split(','))
                        {
                            Match m = ByDayRx.Match(d.Trim());
                            if (!m.Success) continue;
                            r.ByDay.Add(new ByDayEntry
                            {
                                Ord = m.Groups[1].Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0,
                                Day = (DayOfWeek)Array.IndexOf(Weekdays, m.Groups[2].Value.ToUpperInvariant())
                            });
                        }
                        break;
                    case "BYMONTHDAY": AddInts(r.ByMonthDay, v); break;
                    case "BYMONTH": AddInts(r.ByMonth, v); break;
                    case "BYSETPOS": AddInts(r.BySetPos, v); break;
                }
            }
            if (r.Interval < 1) r.Interval = 1;
            bool known = r.Freq == "DAILY" || r.Freq == "WEEKLY" || r.Freq == "MONTHLY" || r.Freq == "YEARLY";
            return known ? r : null;
        }

        static void AddInts(List<int> list, string csv)
        {
            foreach (string s in csv.Split(','))
            {
                int n;
                if (int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n)) list.Add(n);
            }
        }

        // Yields occurrence wall-clock times in order, DTSTART first, up to wallLimit.
        public IEnumerable<DateTime> Expand(IcsTime start, DateTime wallLimit)
        {
            DateTime first = start.Wall;
            TimeSpan timeOfDay = first.TimeOfDay;
            if (first > wallLimit || IsPastUntil(first, start)) yield break;
            yield return first;
            int emitted = 1;
            if (Count > 0 && emitted >= Count) yield break;

            DateTime period = PeriodStart(first.Date);
            for (int guard = 0; guard < 200000; guard++)
            {
                if (period > wallLimit.Date) yield break;
                foreach (DateTime day in Candidates(period, first.Date))
                {
                    DateTime occurrence = day + timeOfDay;
                    if (occurrence <= first) continue;
                    if (occurrence > wallLimit || IsPastUntil(occurrence, start)) yield break;
                    yield return occurrence;
                    if (Count > 0 && ++emitted >= Count) yield break;
                }
                period = NextPeriod(period);
            }
        }

        bool IsPastUntil(DateTime occurrence, IcsTime start)
        {
            if (!Until.HasValue) return false;
            IcsTime u = Until.Value;
            if (u.IsDate || start.IsDate) return occurrence.Date > u.Wall.Date;
            if (u.Zone != null && start.Zone != null) return Zones.ToUtc(occurrence, start.Zone) > u.Wall;
            return occurrence > u.Wall;
        }

        DateTime PeriodStart(DateTime d)
        {
            switch (Freq)
            {
                case "WEEKLY": return d.AddDays(-(((int)d.DayOfWeek - (int)Wkst + 7) % 7));
                case "MONTHLY": return new DateTime(d.Year, d.Month, 1);
                case "YEARLY": return new DateTime(d.Year, 1, 1);
                default: return d;
            }
        }

        DateTime NextPeriod(DateTime p)
        {
            switch (Freq)
            {
                case "WEEKLY": return p.AddDays(7 * Interval);
                case "MONTHLY": return p.AddMonths(Interval);
                case "YEARLY": return p.AddYears(Interval);
                default: return p.AddDays(Interval);
            }
        }

        List<DateTime> Candidates(DateTime period, DateTime firstDay)
        {
            var days = new List<DateTime>();
            switch (Freq)
            {
                case "DAILY":
                    if (MonthAllowed(period.Month) && MonthDayAllowed(period) && WeekdayAllowed(period)) days.Add(period);
                    break;
                case "WEEKLY":
                    for (int i = 0; i < 7; i++)
                    {
                        DateTime d = period.AddDays(i);
                        bool onDay = ByDay.Count > 0 ? WeekdayAllowed(d) : d.DayOfWeek == firstDay.DayOfWeek;
                        if (onDay && MonthAllowed(d.Month)) days.Add(d);
                    }
                    break;
                case "MONTHLY":
                    if (MonthAllowed(period.Month)) AddMonthDays(days, period.Year, period.Month, firstDay);
                    break;
                case "YEARLY":
                    if (ByMonth.Count > 0)
                        foreach (int m in ByMonth) AddMonthDays(days, period.Year, m, firstDay);
                    else if (ByDay.Count > 0 || ByMonthDay.Count > 0)
                        AddYearDays(days, period.Year);
                    else
                        AddMonthDays(days, period.Year, firstDay.Month, firstDay);
                    break;
            }
            days = days.Distinct().OrderBy(d => d).ToList();
            return BySetPos.Count > 0 ? ApplySetPos(days) : days;
        }

        void AddMonthDays(List<DateTime> days, int year, int month, DateTime firstDay)
        {
            if (month < 1 || month > 12) return;
            int count = DateTime.DaysInMonth(year, month);
            if (ByMonthDay.Count > 0)
            {
                foreach (int n in ByMonthDay)
                {
                    int dom = n > 0 ? n : count + n + 1;
                    if (dom < 1 || dom > count) continue;
                    var d = new DateTime(year, month, dom);
                    if (WeekdayAllowed(d, new DateTime(year, month, 1), count)) days.Add(d);
                }
            }
            else if (ByDay.Count > 0)
            {
                var monthStart = new DateTime(year, month, 1);
                for (int i = 0; i < count; i++)
                {
                    DateTime d = monthStart.AddDays(i);
                    if (WeekdayAllowed(d, monthStart, count)) days.Add(d);
                }
            }
            else if (firstDay.Day <= count)
            {
                days.Add(new DateTime(year, month, firstDay.Day));
            }
        }

        void AddYearDays(List<DateTime> days, int year)
        {
            var yearStart = new DateTime(year, 1, 1);
            int count = DateTime.IsLeapYear(year) ? 366 : 365;
            for (int i = 0; i < count; i++)
            {
                DateTime d = yearStart.AddDays(i);
                if (MonthDayAllowed(d) && WeekdayAllowed(d, yearStart, count)) days.Add(d);
            }
        }

        List<DateTime> ApplySetPos(List<DateTime> days)
        {
            var picked = new List<DateTime>();
            foreach (int pos in BySetPos)
            {
                int i = pos > 0 ? pos - 1 : days.Count + pos;
                if (i >= 0 && i < days.Count) picked.Add(days[i]);
            }
            return picked.Distinct().OrderBy(d => d).ToList();
        }

        bool MonthAllowed(int month) { return ByMonth.Count == 0 || ByMonth.Contains(month); }

        bool MonthDayAllowed(DateTime d)
        {
            if (ByMonthDay.Count == 0) return true;
            int count = DateTime.DaysInMonth(d.Year, d.Month);
            return ByMonthDay.Any(n => (n > 0 ? n : count + n + 1) == d.Day);
        }

        bool WeekdayAllowed(DateTime d) { return ByDay.Count == 0 || ByDay.Any(b => b.Day == d.DayOfWeek); }

        // Honors ordinals like 2TU or -1FR, counted within [spanStart, spanStart + spanDays).
        bool WeekdayAllowed(DateTime d, DateTime spanStart, int spanDays)
        {
            if (ByDay.Count == 0) return true;
            int fromStart = (d - spanStart).Days / 7 + 1;
            int fromEnd = -((spanStart.AddDays(spanDays - 1) - d).Days / 7 + 1);
            foreach (ByDayEntry b in ByDay)
            {
                if (b.Day != d.DayOfWeek) continue;
                if (b.Ord == 0 || b.Ord == fromStart || b.Ord == fromEnd) return true;
            }
            return false;
        }
    }

    sealed class VEvent
    {
        public string Uid = "";
        public string Summary = "";
        public string Description = "";
        public string Location = "";
        public string Conference;
        public string Status = "";
        public bool IsFree;
        public IcsTime Start;
        public bool HasStart;
        public IcsTime End;
        public bool HasEnd;
        public TimeSpan? Duration;
        public Rule Rule;
        public IcsTime? RecurrenceId;
        public readonly HashSet<long> Excluded = new HashSet<long>();
        public readonly List<KeyValuePair<string, string>> Attendees = new List<KeyValuePair<string, string>>();

        public TimeSpan Length;
        public string Notes = "";
        public string MeetUrl;

        public bool IsCancelled { get { return string.Equals(Status, "CANCELLED", StringComparison.OrdinalIgnoreCase); } }

        public void Finish()
        {
            if (HasEnd)
            {
                if (Start.IsDate) Length = End.Wall.Date - Start.Wall.Date;
                else if (ReferenceEquals(Start.Zone, End.Zone)) Length = End.Wall - Start.Wall;
                else Length = Zones.ToUtc(End.Wall, End.Zone) - Zones.ToUtc(Start.Wall, Start.Zone);
            }
            else if (Duration.HasValue) Length = Duration.Value;
            else if (Start.IsDate) Length = TimeSpan.FromDays(1);

            if (Length < TimeSpan.Zero) Length = TimeSpan.Zero;
            if (Start.IsDate && Length < TimeSpan.FromDays(1)) Length = TimeSpan.FromDays(1);

            Notes = IcsText.CleanNotes(Description);
            MeetUrl = IcsText.FindMeetUrl(Conference, Location, Description);
        }
    }

    static class IcsText
    {
        static readonly Regex MeetRx = new Regex(
            @"https://(?:[\w-]+\.)*(?:zoom\.us/(?:j|my|w|s)/|meet\.google\.com/|teams\.microsoft\.com/l/meetup-join/|teams\.live\.com/meet/|webex\.com/)[^\s<>""'\)\]]+",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex FenceRx = new Regex(@"-::~[~:]*::-", RegexOptions.Compiled);
        static readonly Regex BreakRx = new Regex(@"<\s*br\s*/?\s*>|</\s*(?:p|div|li|ul|ol|h\d)\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex BulletRx = new Regex(@"<\s*li(?:\s[^>]*)?>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex TagRx = new Regex(@"</?[a-zA-Z][^>]*>", RegexOptions.Compiled);

        public static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var b = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\' || i + 1 == s.Length) { b.Append(c); continue; }
                char n = s[++i];
                b.Append(n == 'n' || n == 'N' ? '\n' : n);
            }
            return b.ToString();
        }

        // Event notes arrive as a mix of plain text and HTML, with Google's conferencing
        // boilerplate fenced off by "-::~:~::-" lines.
        public static string CleanNotes(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            MatchCollection fences = FenceRx.Matches(s);
            if (fences.Count >= 2)
            {
                Match last = fences[fences.Count - 1];
                s = s.Substring(0, fences[0].Index) + s.Substring(last.Index + last.Length);
            }
            else if (fences.Count == 1)
            {
                s = s.Substring(0, fences[0].Index);
            }
            s = BreakRx.Replace(s, "\n");
            s = BulletRx.Replace(s, "• ");
            s = TagRx.Replace(s, "");
            s = WebUtility.HtmlDecode(s).Replace(' ', ' ').Replace("\r", "");

            var lines = new List<string>();
            foreach (string raw in s.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 && (lines.Count == 0 || lines[lines.Count - 1].Length == 0)) continue;
                lines.Add(line);
            }
            return string.Join("\n", lines).Trim();
        }

        // Only well-known video hosts over https, since this link is opened on a click.
        public static string FindMeetUrl(params string[] texts)
        {
            foreach (string t in texts)
            {
                if (string.IsNullOrEmpty(t)) continue;
                Match m = MeetRx.Match(t);
                if (m.Success) return WebUtility.HtmlDecode(m.Value);
            }
            return null;
        }
    }

    public sealed class IcsCalendar
    {
        public string Name = "";
        public int Index;
        readonly List<VEvent> events = new List<VEvent>();

        public int EventCount { get { return events.Count; } }

        public static IcsCalendar Parse(byte[] data, int index)
        {
            string text = Unfold(data);
            if (text.IndexOf("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase) < 0)
                throw new NotACalendarException();

            var cal = new IcsCalendar { Index = index };
            VEvent cur = null;
            int nested = 0;     // inside a VALARM etc., whose props must not overwrite the event's
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0) continue;
                string name, value;
                Dictionary<string, string> ps;
                if (!SplitLine(line, out name, out ps, out value)) continue;

                if (name == "BEGIN")
                {
                    if (cur != null) nested++;
                    else if (value.Equals("VEVENT", StringComparison.OrdinalIgnoreCase)) cur = new VEvent();
                    continue;
                }
                if (name == "END")
                {
                    if (cur == null) continue;
                    if (nested > 0) { nested--; continue; }
                    if (cur.HasStart) { cur.Finish(); cal.events.Add(cur); }
                    cur = null;
                    continue;
                }
                if (cur == null)
                {
                    if (name == "X-WR-CALNAME") cal.Name = IcsText.Unescape(value);
                    continue;
                }
                if (nested == 0) Apply(cur, name, ps, value);
            }
            cal.LinkOverrides();
            return cal;
        }

        // Folding can split a multi-byte character, so unfold before decoding.
        static string Unfold(byte[] b)
        {
            var o = new byte[b.Length];
            int n = 0;
            int i = (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) ? 3 : 0;
            for (; i < b.Length; i++)
            {
                if (b[i] == 13 && i + 2 < b.Length && b[i + 1] == 10 && (b[i + 2] == 32 || b[i + 2] == 9)) { i += 2; continue; }
                if (b[i] == 10 && i + 1 < b.Length && (b[i + 1] == 32 || b[i + 1] == 9)) { i += 1; continue; }
                o[n++] = b[i];
            }
            return Encoding.UTF8.GetString(o, 0, n);
        }

        static bool SplitLine(string line, out string name, out Dictionary<string, string> ps, out string value)
        {
            name = value = null;
            ps = null;
            bool quoted = false;
            int colon = -1;
            var semis = new List<int>();
            for (int i = 0; i < line.Length && colon < 0; i++)
            {
                char c = line[i];
                if (c == '"') quoted = !quoted;
                else if (quoted) continue;
                else if (c == ':') colon = i;
                else if (c == ';') semis.Add(i);
            }
            if (colon <= 0) return false;

            name = line.Substring(0, semis.Count > 0 ? semis[0] : colon).ToUpperInvariant();
            value = line.Substring(colon + 1);
            ps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int s = 0; s < semis.Count; s++)
            {
                int from = semis[s] + 1;
                int to = s + 1 < semis.Count ? semis[s + 1] : colon;
                string p = line.Substring(from, to - from);
                int eq = p.IndexOf('=');
                if (eq > 0) ps[p.Substring(0, eq)] = p.Substring(eq + 1).Trim('"');
            }
            return true;
        }

        static void Apply(VEvent e, string name, Dictionary<string, string> ps, string value)
        {
            string tzid;
            ps.TryGetValue("TZID", out tzid);
            IcsTime t;
            switch (name)
            {
                case "UID": e.Uid = value; break;
                case "SUMMARY": e.Summary = IcsText.Unescape(value).Trim(); break;
                case "DESCRIPTION": e.Description = IcsText.Unescape(value); break;
                case "LOCATION": e.Location = IcsText.Unescape(value).Trim(); break;
                case "STATUS": e.Status = value.Trim(); break;
                case "TRANSP": e.IsFree = value.Trim().Equals("TRANSPARENT", StringComparison.OrdinalIgnoreCase); break;
                case "X-GOOGLE-CONFERENCE": e.Conference = value.Trim(); break;
                case "RRULE": e.Rule = Rule.Parse(value); break;
                case "DTSTART":
                    if (IcsTime.TryParse(value, tzid, out t)) { e.Start = t; e.HasStart = true; }
                    break;
                case "DTEND":
                    if (IcsTime.TryParse(value, tzid, out t)) { e.End = t; e.HasEnd = true; }
                    break;
                case "DURATION":
                    e.Duration = ParseDuration(value);
                    break;
                case "RECURRENCE-ID":
                    if (IcsTime.TryParse(value, tzid, out t)) e.RecurrenceId = t;
                    break;
                case "EXDATE":
                    foreach (string v in value.Split(','))
                        if (IcsTime.TryParse(v, tzid, out t)) e.Excluded.Add(t.Key);
                    break;
                case "ATTENDEE":
                    string status;
                    if (ps.TryGetValue("PARTSTAT", out status))
                        e.Attendees.Add(new KeyValuePair<string, string>(value.Replace("mailto:", "").Trim(), status));
                    break;
            }
        }

        static readonly Regex DurationRx = new Regex(@"^(-)?P(?:(\d+)W)?(?:(\d+)D)?(?:T(?:(\d+)H)?(?:(\d+)M)?(?:(\d+)S)?)?$", RegexOptions.Compiled);

        static TimeSpan? ParseDuration(string v)
        {
            Match m = DurationRx.Match(v.Trim());
            if (!m.Success) return null;
            Func<int, int> g = i => m.Groups[i].Success ? int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
            var span = new TimeSpan(g(2) * 7 + g(3), g(4), g(5), g(6));
            return m.Groups[1].Success ? span.Negate() : span;
        }

        // A VEVENT with RECURRENCE-ID replaces (or, if cancelled, removes) one occurrence of its series.
        void LinkOverrides()
        {
            var masters = new Dictionary<string, VEvent>();
            foreach (VEvent e in events)
                if (e.Rule != null && !e.RecurrenceId.HasValue) masters[e.Uid] = e;
            foreach (VEvent e in events)
            {
                VEvent master;
                if (e.RecurrenceId.HasValue && masters.TryGetValue(e.Uid, out master))
                    master.Excluded.Add(e.RecurrenceId.Value.Key);
            }
        }

        bool DeclinedByOwner(VEvent e)
        {
            // A primary calendar's feed is named after its owner's address.
            if (Name.IndexOf('@') < 0) return false;
            foreach (KeyValuePair<string, string> a in e.Attendees)
                if (a.Key.Equals(Name, StringComparison.OrdinalIgnoreCase) && a.Value.Equals("DECLINED", StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        // Every occurrence overlapping [from, to), both in local time.
        public List<CalEvent> Between(DateTime from, DateTime to)
        {
            var result = new List<CalEvent>();
            DateTime limit = to.AddDays(2);     // generous margin: occurrences are compared in local time below
            foreach (VEvent e in events)
            {
                if (e.IsCancelled || DeclinedByOwner(e)) continue;
                if (e.Rule == null || e.RecurrenceId.HasValue)
                {
                    AddIfOverlapping(result, e, e.Start.Wall, from, to);
                    continue;
                }
                foreach (DateTime wall in e.Rule.Expand(e.Start, limit))
                {
                    if (e.Excluded.Contains(IcsTime.KeyOf(wall, e.Start.Zone, e.Start.IsDate))) continue;
                    AddIfOverlapping(result, e, wall, from, to);
                }
            }
            return result;
        }

        void AddIfOverlapping(List<CalEvent> list, VEvent e, DateTime wall, DateTime from, DateTime to)
        {
            DateTime start, end;
            if (e.Start.IsDate)
            {
                start = wall.Date;
                end = start + e.Length;
            }
            else
            {
                start = Zones.ToLocal(wall, e.Start.Zone);
                end = Zones.ToLocal(wall + e.Length, e.Start.Zone);
            }
            bool overlaps = start < to && (end > from || (end == start && start >= from));
            if (!overlaps) return;
            string instance = null;
            if (e.Rule != null || e.RecurrenceId.HasValue)
            {
                IcsTime orig = e.RecurrenceId ?? e.Start;
                DateTime w = e.RecurrenceId.HasValue ? orig.Wall : wall;
                instance = orig.IsDate ? w.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
                    : Zones.ToUtc(w, orig.Zone ?? Zones.Local).ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
            }
            list.Add(new CalEvent
            {
                Uid = e.Uid,
                Instance = instance,
                Key = e.Uid + "|" + start.Ticks.ToString(CultureInfo.InvariantCulture),
                Title = e.Summary.Length > 0 ? e.Summary : "(No title)",
                Location = e.Location,
                Notes = e.Notes,
                MeetUrl = e.MeetUrl,
                CalendarIndex = Index,
                Start = start,
                End = end,
                AllDay = e.Start.IsDate,
                Free = e.IsFree
            });
        }
    }
}
