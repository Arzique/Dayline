using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Dayline
{
    public sealed class NeedItem
    {
        public string Id;
        public string Text;
        public string Source;       // the event it came from, if any
        public bool Manual;
        public bool Done;
    }

    // Finds the things to bring or do in an event's notes, without asking anyone to use a special format.
    public static class Needs
    {
        const int MaxPerEvent = 12;
        const int MaxWords = 8;
        const RegexOptions Options = RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace;

        static readonly Regex BoxRx = new Regex(@"^(?:[-*•]\s+)?(?:\[(?<state>[ x]?)\]|(?<glyph>[☐☑☒]))\s*(?<text>.+)$", Options);
        static readonly Regex BulletRx = new Regex(@"^[-*•–◦]\s+(?<text>.+)$", Options);
        static readonly Regex ClauseRx = new Regex(@"(?<=[.!?;])\s+|\s+[-–—]\s+", Options);

        // "Remember to call the office" is a task, so it stays whole.
        static readonly Regex TaskCueRx = new Regex(@"
            ^(?:please\s+)?
            (?:remember\s+to | (?:don['’]?t|do\s+not)\s+forget\s+to | need\s+to | make\s+sure\s+to)
            \s+(?!bring\b|have\b)(?<rest>.+)$", Options);

        // "Bring a laptop and charger" is a list of things.
        static readonly Regex ListCueRx = new Regex(@"
            ^(?:please\s+)?
            (?: (?:don['’]?t|do\s+not)\s+forget(?:\s+to\s+bring)?
              | remember(?:\s+to\s+bring)?
              | (?:make|be)\s+sure\s+(?:to|you)\s+(?:bring|have)
              | you(?:['’]ll|\s+will)?\s+need(?:\s+to\s+bring)?
              | need\s+to\s+(?:bring|have)
              | to\s+bring | bring | pack
              | need(?=\s*:|\s+(?:a|an|the|your|my)\b)
              | what\s+(?:to\s+bring|you(?:['’]ll|\s+will)?\s+need)
              | (?:things|items?)\s+to\s+bring
              | (?:materials?|supplies|packing\s+list|required|needed)(?:\s+needed)?(?=\s*:)
            )\b
            (?:\s*[:–-]\s*|\s+|$)(?<rest>.*)$", Options);

        static readonly Regex SplitRx = new Regex(@"\s*,\s*(?:and\s+|&\s+)?|\s+(?:and|&)\s+", Options);
        static readonly Regex LeadRx = new Regex(@"^(?:the|your|a|an|my|some|any)\s+", Options);
        static readonly Regex ProseRx = new Regex(@"^(?:that|this|these|those|when|how|why|if|we|you|i|it|they|he|she|to|more|less|time)\b", Options);

        public static List<string> Extract(string notes)
        {
            var found = new List<string>();
            if (string.IsNullOrWhiteSpace(notes)) return found;
            bool inList = false, plainLinesCount = false;
            foreach (string raw in notes.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0)
                {
                    inList = false;
                    continue;
                }

                Match box = BoxRx.Match(line);
                if (box.Success)
                {
                    bool done = box.Groups["state"].Value.Equals("x", StringComparison.OrdinalIgnoreCase) || (box.Groups["glyph"].Success && box.Groups["glyph"].Value != "☐");
                    if (!done) AddWhole(found, box.Groups["text"].Value);
                    continue;
                }

                if (inList)
                {
                    Match bullet = BulletRx.Match(line);
                    if (bullet.Success)
                    {
                        AddList(found, bullet.Groups["text"].Value);
                        continue;
                    }
                    if (plainLinesCount && Words(line) <= MaxWords && !line.EndsWith(".", StringComparison.Ordinal))
                    {
                        AddList(found, line);
                        continue;
                    }
                    inList = false;
                }

                foreach (string clause in ClauseRx.Split(line))
                {
                    Match task = TaskCueRx.Match(clause);
                    if (task.Success)
                    {
                        AddWhole(found, task.Groups["rest"].Value);
                        continue;
                    }
                    Match cue = ListCueRx.Match(clause);
                    if (!cue.Success) continue;
                    string rest = cue.Groups["rest"].Value.Trim();
                    if (rest.Length > 0)
                    {
                        AddList(found, rest);
                    }
                    else
                    {
                        // A heading such as "What to bring:" introduces the lines below it.
                        inList = true;
                        plainLinesCount = clause.TrimEnd().EndsWith(":", StringComparison.Ordinal);
                    }
                }
            }
            return found.Take(MaxPerEvent).ToList();
        }

        static void AddList(List<string> found, string text)
        {
            foreach (string piece in SplitRx.Split(text)) AddPiece(found, piece);
        }

        static void AddPiece(List<string> found, string piece)
        {
            string item = Tidy(piece);
            while (LeadRx.IsMatch(item)) item = LeadRx.Replace(item, "");
            if (item.Length == 0 || ProseRx.IsMatch(item) || Words(item) > MaxWords) return;
            Add(found, item);
        }

        static void AddWhole(List<string> found, string text)
        {
            string item = Tidy(text);
            if (item.Length > 0 && Words(item) <= MaxWords + 4) Add(found, item);
        }

        static string Tidy(string s) { return s.Trim().TrimEnd('.', ',', ';', ':', '!', ' '); }

        static int Words(string s) { return s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length; }

        static void Add(List<string> found, string item)
        {
            string text = char.ToUpper(item[0], CultureInfo.CurrentCulture) + item.Substring(1);
            if (!found.Any(f => f.Equals(text, StringComparison.OrdinalIgnoreCase))) found.Add(text);
        }

        public static List<NeedItem> FromEvents(IEnumerable<CalEvent> events)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var items = new List<NeedItem>();
            foreach (CalEvent e in events)
            {
                foreach (string text in Extract(e.Notes))
                {
                    if (seen.Add(text))
                        items.Add(new NeedItem { Id = "auto|" + text.ToLowerInvariant(), Text = text, Source = e.Title });
                }
            }
            return items;
        }
    }

    // What's been checked off, plus items typed in by hand. Unfinished manual items roll
    // forward day to day; finished ones and old check marks are dropped on the next start.
    public sealed class Checklist
    {
        sealed class Entry
        {
            public string Id, Text;
            public DateTime Day;
            public DateTime? DoneOn;
        }

        const string DateFormat = "yyyy-MM-dd";
        readonly List<Entry> manual = new List<Entry>();
        readonly HashSet<string> autoDone = new HashSet<string>();

        static string AutoKey(DateTime day, string id) { return Stamp(day) + "\t" + id; }
        static string Stamp(DateTime day) { return day.ToString(DateFormat, CultureInfo.InvariantCulture); }
        static DateTime Unstamp(string s) { return DateTime.ParseExact(s, DateFormat, CultureInfo.InvariantCulture); }

        public static Checklist Parse(string text, DateTime today)
        {
            var c = new Checklist();
            foreach (string line in text.Split('\n'))
            {
                string[] f = line.TrimEnd('\r').Split('\t');
                try
                {
                    if (f[0] == "A" && f.Length == 3)
                    {
                        if (Unstamp(f[1]) >= today) c.autoDone.Add(f[1] + "\t" + f[2]);
                    }
                    else if (f[0] == "M" && f.Length == 5)
                    {
                        var e = new Entry { Id = f[1], Day = Unstamp(f[2]), DoneOn = f[3] == "-" ? (DateTime?)null : Unstamp(f[3]), Text = f[4] };
                        if (e.DoneOn == null || e.DoneOn.Value >= today) c.manual.Add(e);
                    }
                }
                catch (FormatException) { }     // skip a damaged line, keep the rest
            }
            return c;
        }

        public string Serialize()
        {
            var b = new StringBuilder();
            foreach (Entry e in manual)
                b.Append("M\t").Append(e.Id).Append('\t').Append(Stamp(e.Day)).Append('\t').Append(e.DoneOn.HasValue ? Stamp(e.DoneOn.Value) : "-").Append('\t').Append(e.Text).Append('\n');
            foreach (string key in autoDone)
                b.Append("A\t").Append(key).Append('\n');
            return b.ToString();
        }

        // Open items first, then finished ones, so what's left stays at the top.
        public List<NeedItem> For(DateTime day, DateTime today, IEnumerable<CalEvent> events)
        {
            List<NeedItem> items = Needs.FromEvents(events);
            foreach (NeedItem item in items) item.Done = autoDone.Contains(AutoKey(day, item.Id));
            foreach (Entry e in manual)
            {
                bool visible = day == today
                    ? e.Day <= today && (e.DoneOn == null || e.DoneOn.Value == today)
                    : e.Day == day;
                if (visible) items.Add(new NeedItem { Id = e.Id, Text = e.Text, Manual = true, Done = e.DoneOn.HasValue });
            }
            return items.Where(i => !i.Done).Concat(items.Where(i => i.Done)).ToList();
        }

        public void Add(string text, DateTime day)
        {
            string clean = text.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Trim();
            if (clean.Length == 0) return;
            if (clean.Length > 120) clean = clean.Substring(0, 120);
            manual.Add(new Entry { Id = Guid.NewGuid().ToString("N"), Text = clean, Day = day });
        }

        public void SetDone(NeedItem item, DateTime day, bool done)
        {
            if (!item.Manual)
            {
                if (done) autoDone.Add(AutoKey(day, item.Id));
                else autoDone.Remove(AutoKey(day, item.Id));
                return;
            }
            foreach (Entry e in manual)
                if (e.Id == item.Id) e.DoneOn = done ? day : (DateTime?)null;
        }

        public void Remove(NeedItem item)
        {
            manual.RemoveAll(e => e.Id == item.Id);
        }
    }
}
