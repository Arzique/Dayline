using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Dayline;

// Calendar engine checks. Local time is pinned to US Central so results don't depend on the machine.
static class Tests
{
    static int failed, passed;

    static int Main()
    {
        Thread.CurrentThread.CurrentCulture = new CultureInfo("en-US", false);     // false: ignore this PC's clock format
        Zones.Local = TimeZoneInfo.FindSystemTimeZoneById("Central Standard Time");

        Case("IANA zone converts across a DST change", () =>
        {
            // Series began in August (EDT); 9:00 New York is still 8:00 Central after clocks changed on Nov 1.
            var e = One(Cal(Ev("DTSTART;TZID=America/New_York:20260803T090000\nDTEND;TZID=America/New_York:20260803T100000\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR\nSUMMARY:Class")), D(2026, 11, 4));
            Eq(e.Start, new DateTime(2026, 11, 4, 8, 0, 0));
            Eq(e.End, new DateTime(2026, 11, 4, 9, 0, 0));
        });
        Case("Series meetings carry Google's instance id", () =>
        {
            var e = One(Cal(Ev("UID:abc@google.com\nDTSTART;TZID=America/Chicago:20260803T090000\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR\nSUMMARY:Class")), D(2026, 11, 4));
            Eq(e.Uid, "abc@google.com");
            Eq(e.Instance, "20261104T150000Z");
            var single = One(Cal(Ev("UID:one@google.com\nDTSTART:20261104T150000Z\nSUMMARY:Once")), D(2026, 11, 4));
            Eq(single.Instance, null);
        });
        Case("Weekly series skips days not in BYDAY", () =>
        {
            Eq(Day(Cal(Ev("DTSTART;TZID=America/Chicago:20260803T090000\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR\nSUMMARY:Class")), D(2026, 11, 3)).Count, 0);
        });
        Case("EXDATE removes one occurrence", () =>
        {
            string ics = Cal(Ev("DTSTART;TZID=America/Chicago:20260803T090000\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR\nEXDATE;TZID=America/Chicago:20261104T090000\nSUMMARY:Class"));
            Eq(Day(ics, D(2026, 11, 4)).Count, 0);
            Eq(Day(ics, D(2026, 11, 6)).Count, 1);
        });
        Case("RECURRENCE-ID moves one occurrence", () =>
        {
            string ics = Cal(
                Ev("UID:s1\nDTSTART;TZID=America/Chicago:20260803T090000\nDTEND;TZID=America/Chicago:20260803T100000\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR\nSUMMARY:Class") +
                Ev("UID:s1\nRECURRENCE-ID;TZID=America/Chicago:20261104T090000\nDTSTART;TZID=America/Chicago:20261104T150000\nDTEND;TZID=America/Chicago:20261104T160000\nSUMMARY:Class moved"));
            var e = One(ics, D(2026, 11, 4));
            Eq(e.Title, "Class moved");
            Eq(e.Start.Hour, 15);
            Eq(Day(ics, D(2026, 11, 6))[0].Title, "Class");
        });
        Case("Cancelled override removes the occurrence", () =>
        {
            string ics = Cal(
                Ev("UID:s2\nDTSTART;TZID=America/Chicago:20260803T090000\nRRULE:FREQ=DAILY\nSUMMARY:Standup") +
                Ev("UID:s2\nRECURRENCE-ID;TZID=America/Chicago:20261104T090000\nDTSTART;TZID=America/Chicago:20261104T090000\nSTATUS:CANCELLED\nSUMMARY:Standup"));
            Eq(Day(ics, D(2026, 11, 4)).Count, 0);
            Eq(Day(ics, D(2026, 11, 5)).Count, 1);
        });
        Case("Cancelled single event is hidden", () =>
        {
            Eq(Day(Cal(Ev("DTSTART:20261104T150000Z\nSTATUS:CANCELLED\nSUMMARY:Gone")), D(2026, 11, 4)).Count, 0);
        });
        Case("UNTIL in UTC includes the last occurrence and nothing after", () =>
        {
            string ics = Cal(Ev("DTSTART;TZID=America/Chicago:20260803T090000\nRRULE:FREQ=WEEKLY;BYDAY=WE;UNTIL=20261104T150000Z\nSUMMARY:Class"));
            Eq(Day(ics, D(2026, 11, 4)).Count, 1);
            Eq(Day(ics, D(2026, 11, 11)).Count, 0);
        });
        Case("COUNT stops the series", () =>
        {
            string ics = Cal(Ev("DTSTART;TZID=America/Chicago:20261102T090000\nRRULE:FREQ=DAILY;COUNT=3\nSUMMARY:Three"));
            Eq(Day(ics, D(2026, 11, 4)).Count, 1);
            Eq(Day(ics, D(2026, 11, 5)).Count, 0);
        });
        Case("Every other week honors WKST", () =>
        {
            // RFC 5545's own example: same rule, different week start, different dates.
            string su = Cal(Ev("DTSTART;TZID=America/New_York:19970805T090000\nRRULE:FREQ=WEEKLY;INTERVAL=2;COUNT=4;BYDAY=TU,SU;WKST=SU\nSUMMARY:X"));
            string mo = Cal(Ev("DTSTART;TZID=America/New_York:19970805T090000\nRRULE:FREQ=WEEKLY;INTERVAL=2;COUNT=4;BYDAY=TU,SU;WKST=MO\nSUMMARY:X"));
            Func<string, string> dates = ics => string.Join(",", Enumerable.Range(1, 31)
                .Where(n => Day(ics, D(1997, 8, n)).Count > 0));
            Eq(dates(su), "5,17,19,31");
            Eq(dates(mo), "5,10,19,24");
        });
        Case("Monthly second Tuesday and last Friday", () =>
        {
            Eq(Day(Cal(Ev("DTSTART;TZID=America/Chicago:20260113T120000\nRRULE:FREQ=MONTHLY;BYDAY=2TU\nSUMMARY:X")), D(2026, 11, 10)).Count, 1);
            Eq(Day(Cal(Ev("DTSTART;TZID=America/Chicago:20260113T120000\nRRULE:FREQ=MONTHLY;BYDAY=2TU\nSUMMARY:X")), D(2026, 11, 3)).Count, 0);
            Eq(Day(Cal(Ev("DTSTART;TZID=America/Chicago:20260130T120000\nRRULE:FREQ=MONTHLY;BYDAY=-1FR\nSUMMARY:X")), D(2026, 11, 27)).Count, 1);
        });
        Case("Monthly on the 31st skips short months", () =>
        {
            string ics = Cal(Ev("DTSTART;TZID=America/Chicago:20260131T120000\nRRULE:FREQ=MONTHLY\nSUMMARY:X"));
            Eq(Day(ics, D(2026, 10, 31)).Count, 1);
            Eq(Day(ics, D(2026, 11, 30)).Count, 0);
            Eq(Day(ics, D(2026, 12, 31)).Count, 1);
        });
        Case("Monthly BYSETPOS picks the last weekday", () =>
        {
            string ics = Cal(Ev("DTSTART;TZID=America/Chicago:20260130T120000\nRRULE:FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1\nSUMMARY:X"));
            Eq(Day(ics, D(2026, 10, 30)).Count, 1);
            Eq(Day(ics, D(2026, 10, 29)).Count, 0);
            Eq(Day(ics, D(2026, 11, 30)).Count, 1);
        });
        Case("Yearly all-day event repeats on its date", () =>
        {
            var e = One(Cal(Ev("DTSTART;VALUE=DATE:20101104\nDTEND;VALUE=DATE:20101105\nRRULE:FREQ=YEARLY\nSUMMARY:Birthday")), D(2026, 11, 4));
            Eq(e.AllDay, true);
            Eq(e.Start, D(2026, 11, 4));
            Eq(e.End, D(2026, 11, 5));
        });
        Case("Multi-day all-day event covers its days, end exclusive", () =>
        {
            string ics = Cal(Ev("DTSTART;VALUE=DATE:20261102\nDTEND;VALUE=DATE:20261105\nSUMMARY:Break"));
            Eq(Day(ics, D(2026, 11, 4)).Count, 1);
            Eq(Day(ics, D(2026, 11, 5)).Count, 0);
        });
        Case("Event across midnight appears on both days", () =>
        {
            string ics = Cal(Ev("DTSTART;TZID=America/Chicago:20261104T230000\nDTEND;TZID=America/Chicago:20261105T010000\nSUMMARY:Late"));
            Eq(Day(ics, D(2026, 11, 4)).Count, 1);
            Eq(Day(ics, D(2026, 11, 5)).Count, 1);
        });
        Case("UTC and floating times", () =>
        {
            Eq(One(Cal(Ev("DTSTART:20261104T150000Z\nDTEND:20261104T160000Z\nSUMMARY:U")), D(2026, 11, 4)).Start.Hour, 9);
            Eq(One(Cal(Ev("DTSTART:20261104T150000\nDTEND:20261104T160000\nSUMMARY:F")), D(2026, 11, 4)).Start.Hour, 15);
        });
        Case("Folding, escapes, and a split multi-byte character", () =>
        {
            byte[] euro = Encoding.UTF8.GetBytes("€");
            var bytes = new List<byte>(Encoding.UTF8.GetBytes("BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nUID:f\r\nDTSTART:20261104T150000Z\r\nSUMMARY:Price "));
            bytes.Add(euro[0]);
            bytes.AddRange(Encoding.UTF8.GetBytes("\r\n "));
            bytes.AddRange(euro.Skip(1));
            bytes.AddRange(Encoding.UTF8.GetBytes("5\\, lunch\\; bring ca\r\n\tsh\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n"));
            var e = IcsCalendar.Parse(bytes.ToArray(), 0).Between(D(2026, 11, 4), D(2026, 11, 5)).Single();
            Eq(e.Title, "Price €5, lunch; bring cash");
        });
        Case("An alarm's description doesn't replace the event's", () =>
        {
            var e = One(Cal(Ev("DTSTART:20261104T150000Z\nSUMMARY:Real\nDESCRIPTION:Bring laptop\nBEGIN:VALARM\nACTION:DISPLAY\nDESCRIPTION:This is an event reminder\nEND:VALARM")), D(2026, 11, 4));
            Eq(e.Notes, "Bring laptop");
            Eq(e.Title, "Real");
        });
        Case("Declined invitations are hidden on the owner's calendar only", () =>
        {
            string body = Ev("DTSTART:20261104T150000Z\nSUMMARY:Nope\nATTENDEE;CN=me@example.com;PARTSTAT=DECLINED:mailto:me@example.com\nATTENDEE;PARTSTAT=ACCEPTED:mailto:other@example.com");
            Eq(Day(Cal(body, "me@example.com"), D(2026, 11, 4)).Count, 0);
            Eq(Day(Cal(body, "someone@example.com"), D(2026, 11, 4)).Count, 1);
        });
        Case("Notes lose HTML and Google's meeting boilerplate", () =>
        {
            var e = One(Cal(Ev("DTSTART:20261104T150000Z\nSUMMARY:M\nDESCRIPTION:<b>Bring</b> notes<br>Room &amp\\; time\\n\\n-::~:~::~:~:~::~:~::-\\nJoin with Google Meet: https://meet.google.com/abc-defg-hij\\n-::~:~::~:~:~::~:~::-")), D(2026, 11, 4));
            Eq(e.Notes, "Bring notes\nRoom & time");
            Eq(e.MeetUrl, "https://meet.google.com/abc-defg-hij");
        });
        Case("Meeting links: conference field first, unknown hosts ignored", () =>
        {
            Eq(One(Cal(Ev("DTSTART:20261104T150000Z\nSUMMARY:M\nX-GOOGLE-CONFERENCE:https://meet.google.com/xxx-yyyy-zzz\nLOCATION:https://school.zoom.us/j/123")), D(2026, 11, 4)).MeetUrl, "https://meet.google.com/xxx-yyyy-zzz");
            Eq(One(Cal(Ev("DTSTART:20261104T150000Z\nSUMMARY:M\nLOCATION:https://school.zoom.us/j/123?pwd=abc")), D(2026, 11, 4)).MeetUrl, "https://school.zoom.us/j/123?pwd=abc");
            Eq(One(Cal(Ev("DTSTART:20261104T150000Z\nSUMMARY:M\nDESCRIPTION:see https://evil.example/zoom.us/j/1")), D(2026, 11, 4)).MeetUrl, null);
            Eq(One(Cal(Ev("DTSTART:20261104T150000Z\nSUMMARY:M\nDESCRIPTION:see http://zoom.us/j/1")), D(2026, 11, 4)).MeetUrl, null);
        });
        Case("A web page is not a calendar", () =>
        {
            bool threw = false;
            try { IcsCalendar.Parse(Encoding.UTF8.GetBytes("<html>Sign in</html>"), 0); }
            catch (NotACalendarException) { threw = true; }
            Eq(threw, true);
        });
        Case("Same event on two calendars shows once", () =>
        {
            var a = IcsCalendar.Parse(Encoding.UTF8.GetBytes(Cal(Ev("UID:dup\nDTSTART:20261104T150000Z\nSUMMARY:Shared"))), 0);
            var b = IcsCalendar.Parse(Encoding.UTF8.GetBytes(Cal(Ev("UID:dup\nDTSTART:20261104T150000Z\nSUMMARY:Shared"))), 1);
            Eq(DayPlan.Merge(new[] { a, b }, D(2026, 11, 4), D(2026, 11, 5)).Count, 1);
        });

        // Day logic
        string day = Cal(
            Ev("UID:a\nDTSTART;VALUE=DATE:20261104\nDTEND;VALUE=DATE:20261105\nSUMMARY:Due date") +
            Ev("UID:b\nDTSTART;TZID=America/Chicago:20261104T080000\nDTEND;TZID=America/Chicago:20261104T085000\nSUMMARY:First") +
            Ev("UID:c\nDTSTART;TZID=America/Chicago:20261104T100000\nDTEND;TZID=America/Chicago:20261104T111500\nSUMMARY:Second") +
            Ev("UID:d\nDTSTART;TZID=America/Chicago:20261104T140000\nDTEND;TZID=America/Chicago:20261104T150000\nSUMMARY:Third") +
            Ev("UID:e\nDTSTART;TZID=America/Chicago:20261105T090000\nDTEND;TZID=America/Chicago:20261105T100000\nSUMMARY:Tomorrow item"));

        Case("Plan during an event", () =>
        {
            DayPlan p = Plan(day, new DateTime(2026, 11, 4, 10, 30, 0));
            Eq(p.AllDay.Count, 1);
            Eq(p.Earlier.Single().Title, "First");
            Eq(p.Current.Single().Title, "Second");
            Eq(p.Next, null);
            Eq(p.Later.Single().Title, "Third");
            Eq(p.Tomorrow.Single().Title, "Tomorrow item");
            Eq(p.Summary, "2 left · done by 3:00 PM");
        });
        Case("Plan between events", () =>
        {
            DayPlan p = Plan(day, new DateTime(2026, 11, 4, 9, 0, 0));
            Eq(p.Current.Count, 0);
            Eq(p.Next.Title, "Second");
            Eq(p.Later.Single().Title, "Third");
            Eq(p.Summary, "2 left · done by 3:00 PM");
        });
        Case("Plan after the last event", () =>
        {
            DayPlan p = Plan(day, new DateTime(2026, 11, 4, 18, 0, 0));
            Eq(p.Next, null);
            Eq(p.Earlier.Count, 3);
            Eq(p.Summary, "All done for today");
        });
        Case("Plan for an empty day and an all-day-only day", () =>
        {
            Eq(Plan(day, new DateTime(2026, 11, 7, 9, 0, 0)).Summary, "Nothing on the calendar");
            Eq(Plan(Cal(Ev("UID:z\nDTSTART;VALUE=DATE:20261107\nSUMMARY:Holiday")), new DateTime(2026, 11, 7, 9, 0, 0)).Summary, "No timed events today");
        });
        Case("Timed event spanning the whole day sits with all-day items", () =>
        {
            string trip = Cal(Ev("UID:t\nDTSTART;TZID=America/Chicago:20261103T150000\nDTEND;TZID=America/Chicago:20261106T090000\nSUMMARY:Trip"));
            DayPlan p = Plan(trip, new DateTime(2026, 11, 4, 12, 0, 0));
            Eq(p.AllDay.Single().Title, "Trip");
            Eq(p.Current.Count, 0);
        });
        Case("A late event running past midnight isn't listed as tomorrow's", () =>
        {
            string late = Cal(Ev("UID:l\nDTSTART;TZID=America/Chicago:20261104T230000\nDTEND;TZID=America/Chicago:20261105T010000\nSUMMARY:Late"));
            Eq(Plan(late, new DateTime(2026, 11, 4, 12, 0, 0)).Tomorrow.Count, 0);
        });
        Case("Formatting", () =>
        {
            Eq(Fmt.Range(new DateTime(2026, 11, 4, 10, 0, 0), new DateTime(2026, 11, 4, 11, 15, 0)), "10:00 – 11:15 AM");
            Eq(Fmt.Range(new DateTime(2026, 11, 4, 11, 0, 0), new DateTime(2026, 11, 4, 13, 0, 0)), "11:00 AM – 1:00 PM");
            Eq(Fmt.Span(TimeSpan.FromMinutes(25)), "25 min");
            Eq(Fmt.Span(TimeSpan.FromMinutes(65)), "1 hr 5 min");
            Eq(Fmt.Span(TimeSpan.FromMinutes(120)), "2 hr");
            Eq(Fmt.Span(TimeSpan.FromSeconds(20)), "1 min");
        });

        // Overlaps, reminders, other days
        string clashing = Cal(
            Ev("UID:x1\nDTSTART;TZID=America/Chicago:20261104T140000\nDTEND;TZID=America/Chicago:20261104T150000\nSUMMARY:Study group") +
            Ev("UID:x2\nDTSTART;TZID=America/Chicago:20261104T143000\nDTEND;TZID=America/Chicago:20261104T153000\nSUMMARY:Advising") +
            Ev("UID:x3\nDTSTART;TZID=America/Chicago:20261104T150000\nDTEND;TZID=America/Chicago:20261104T160000\nSUMMARY:Back to back") +
            Ev("UID:x4\nDTSTART;TZID=America/Chicago:20261104T090000\nDTEND;TZID=America/Chicago:20261104T170000\nTRANSP:TRANSPARENT\nSUMMARY:Office hours (free)"));
        Case("Overlaps are flagged both ways; back-to-back and free events aren't", () =>
        {
            DayPlan p = Plan(clashing, new DateTime(2026, 11, 4, 8, 0, 0));
            Eq(p.Conflicts.Values.Contains("Office hours (free)"), false);
            Eq(p.Conflicts.Keys.Any(k => k.StartsWith("x4")), false);
            Eq(p.Conflicts[p.Later.Concat(new[] { p.Next }).Single(e => e.Title == "Study group").Key], "Advising");
            Eq(p.Conflicts[p.Later.Concat(new[] { p.Next }).Single(e => e.Title == "Advising").Key], "Study group");
            Eq(p.Conflicts[p.Later.Concat(new[] { p.Next }).Single(e => e.Title == "Back to back").Key], "Advising");
        });
        Case("Reminders fire once, inside the window, never for all-day or started events", () =>
        {
            var cal = IcsCalendar.Parse(Encoding.UTF8.GetBytes(day), 0);
            List<CalEvent> events = DayPlan.Merge(new[] { cal }, D(2026, 11, 4), D(2026, 11, 5));
            var told = new HashSet<string>();
            Eq(DayPlan.DueReminders(new DateTime(2026, 11, 4, 9, 49, 0), 10, events, told).Count, 0);
            List<CalEvent> due = DayPlan.DueReminders(new DateTime(2026, 11, 4, 9, 50, 0), 10, events, told);
            Eq(due.Single().Title, "Second");
            told.Add(due[0].Key);
            Eq(DayPlan.DueReminders(new DateTime(2026, 11, 4, 9, 55, 0), 10, events, told).Count, 0);
            Eq(DayPlan.DueReminders(new DateTime(2026, 11, 4, 10, 1, 0), 10, events, new HashSet<string>()).Count, 0);
            Eq(DayPlan.DueReminders(new DateTime(2026, 11, 4, 9, 55, 0), 0, events, new HashSet<string>()).Count, 0);
        });
        Case("Another day lists everything, with no now or next", () =>
        {
            var cal = IcsCalendar.Parse(Encoding.UTF8.GetBytes(day), 0);
            DayPlan p = DayPlan.BuildOther(new DateTime(2026, 11, 3, 12, 0, 0), D(2026, 11, 4), DayPlan.Merge(new[] { cal }, D(2026, 11, 4), D(2026, 11, 5)));
            Eq(p.IsToday, false);
            Eq(p.Day, D(2026, 11, 4));
            Eq(p.AllDay.Single().Title, "Due date");
            Eq(p.Later.Count, 3);
            Eq(p.Next, null);
            Eq(p.Current.Count, 0);
            Eq(p.Summary, "3 events · 8:00 AM – 3:00 PM");
            Eq(DayPlan.BuildOther(new DateTime(2026, 11, 3, 12, 0, 0), D(2026, 11, 8), new List<CalEvent>()).Summary, "Nothing on the calendar");
        });

        // Finding what's needed in event notes
        Action<string, string> needs = (notes, expected) => Eq(string.Join(" | ", Needs.Extract(notes)), expected);
        Case("Needs: bring sentences", () =>
        {
            needs("Bring the printed reading. Quiz on chapter 7.", "Printed reading");
            needs("Bring: laptop, charger, and notebook", "Laptop | Charger | Notebook");
            needs("Quiz today - bring a calculator", "Calculator");
            needs("Please bring your ID & $5", "ID | $5");
            needs("Don't forget your ID and $5.", "ID | $5");
            needs("You'll need a calculator", "Calculator");
            needs("Make sure you have your badge", "Badge");
        });
        Case("Needs: headed lists", () =>
        {
            needs("What to bring:\n• Laptop\n• Charger\n\nMeet in the lobby", "Laptop | Charger");
            needs("Bring:\nlaptop\ncharger\n\nMeet in the lobby.", "Laptop | Charger");
            needs("Materials:\n- Goggles\n- Lab coat\nSee you there.", "Goggles | Lab coat");
        });
        Case("Needs: checkboxes and tasks stay whole", () =>
        {
            needs("- [ ] Sign the form and return it\n- [x] Buy stamps\n[ ] Call office", "Sign the form and return it | Call office");
            needs("☐ Print slides\n☑ Book room", "Print slides");
            needs("Remember to call mom and dad", "Call mom and dad");
            needs("Need to finish the report.", "Finish the report");
            needs("Don't forget to bring lunch", "Lunch");
        });
        Case("Needs: ordinary notes produce nothing", () =>
        {
            needs("", "");
            needs("Zoom link in description", "");
            needs("We will bring snacks", "");
            needs("Needs review from the team", "");
            needs("Remember that the room changed.", "");
            needs("Bring", "");
            needs("Bring whatever you think might be useful for the discussion we are planning next week", "");
            needs("Bringing the team together for planning", "");
        });

        // Checklist state
        CalEvent reading = new CalEvent { Key = "r", Title = "Psychology", Notes = "Bring the reading" };
        Case("Checklist: checks stick to the day and same item merges across events", () =>
        {
            var c = new Checklist();
            var both = new[] { reading, new CalEvent { Key = "s", Title = "Other", Notes = "Bring the reading. Bring a pen" } };
            List<NeedItem> items = c.For(D(2026, 11, 4), D(2026, 11, 4), both);
            Eq(string.Join(",", items.Select(i => i.Text)), "Reading,Pen");
            Eq(items[0].Source, "Psychology");
            c.SetDone(items[0], D(2026, 11, 4), true);
            items = c.For(D(2026, 11, 4), D(2026, 11, 4), both);
            Eq(string.Join(",", items.Select(i => i.Text)), "Pen,Reading");
            Eq(items[1].Done, true);
            Eq(c.For(D(2026, 11, 5), D(2026, 11, 5), both).All(i => !i.Done), true);
        });
        Case("Checklist: manual items roll forward until done, then clear the next day", () =>
        {
            var c = new Checklist();
            c.Add("Buy\tstamps\n", D(2026, 11, 4));
            NeedItem item = c.For(D(2026, 11, 4), D(2026, 11, 4), new CalEvent[0]).Single();
            Eq(item.Text, "Buy stamps");
            Eq(c.For(D(2026, 11, 6), D(2026, 11, 6), new CalEvent[0]).Count, 1);
            c.SetDone(item, D(2026, 11, 6), true);
            Eq(c.For(D(2026, 11, 6), D(2026, 11, 6), new CalEvent[0]).Single().Done, true);
            Eq(c.For(D(2026, 11, 7), D(2026, 11, 7), new CalEvent[0]).Count, 0);
        });
        Case("Checklist: an item added to a future day waits for it", () =>
        {
            var c = new Checklist();
            c.Add("Pack bag", D(2026, 11, 7));
            Eq(c.For(D(2026, 11, 4), D(2026, 11, 4), new CalEvent[0]).Count, 0);
            Eq(c.For(D(2026, 11, 7), D(2026, 11, 4), new CalEvent[0]).Count, 1);
            Eq(c.For(D(2026, 11, 7), D(2026, 11, 7), new CalEvent[0]).Count, 1);
        });
        Case("Checklist: survives saving, prunes old entries, ignores damage", () =>
        {
            var c = new Checklist();
            c.Add("Keep me", D(2026, 11, 4));
            c.Add("Finished yesterday", D(2026, 11, 3));
            c.SetDone(c.For(D(2026, 11, 3), D(2026, 11, 3), new CalEvent[0]).Single(i => i.Text == "Finished yesterday"), D(2026, 11, 3), true);
            NeedItem auto = c.For(D(2026, 11, 4), D(2026, 11, 4), new[] { reading }).First(i => !i.Manual);
            c.SetDone(auto, D(2026, 11, 4), true);
            string saved = c.Serialize() + "garbage line\nM\tid\tnot-a-date\t-\tBad\n";
            Checklist back = Checklist.Parse(saved, D(2026, 11, 4));
            List<NeedItem> items = back.For(D(2026, 11, 4), D(2026, 11, 4), new[] { reading });
            Eq(string.Join(",", items.Select(i => i.Text + ":" + i.Done)), "Keep me:False,Reading:True");
            NeedItem keep = items.First(i => i.Manual);
            back.Remove(keep);
            Eq(back.For(D(2026, 11, 4), D(2026, 11, 4), new CalEvent[0]).Count, 0);
        });

        // Compact view
        Func<DayPlan, string> focus = p => string.Join(",", p.Focus().Select(e => e.Title));
        Case("Compact view: what's happening now, else what's next, else nothing", () =>
        {
            Eq(focus(Plan(day, new DateTime(2026, 11, 4, 10, 30, 0))), "Second");
            Eq(focus(Plan(day, new DateTime(2026, 11, 4, 9, 0, 0))), "Second");
            Eq(focus(Plan(day, new DateTime(2026, 11, 4, 18, 0, 0))), "");
        });
        Case("Compact view: overlapping events all show, and free ones step aside", () =>
        {
            Eq(focus(Plan(clashing, new DateTime(2026, 11, 4, 14, 40, 0))), "Study group,Advising");
            Eq(focus(Plan(clashing, new DateTime(2026, 11, 4, 10, 0, 0))), "Office hours (free)");
        });

        DueTests.Run(Case);
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    static DateTime D(int y, int m, int d) { return new DateTime(y, m, d); }

    static int uid;
    static string Ev(string body)
    {
        string text = body.Contains("UID:") ? body : "UID:auto" + (++uid) + "\n" + body;
        return "BEGIN:VEVENT\n" + text + "\nEND:VEVENT\n";
    }

    static string Cal(string events, string name = "Test")
    {
        return ("BEGIN:VCALENDAR\nVERSION:2.0\nX-WR-CALNAME:" + name + "\n" + events + "END:VCALENDAR\n").Replace("\n", "\r\n");
    }

    static List<CalEvent> Day(string ics, DateTime day)
    {
        return IcsCalendar.Parse(Encoding.UTF8.GetBytes(ics), 0).Between(day, day.AddDays(1));
    }

    static CalEvent One(string ics, DateTime day) { return Day(ics, day).Single(); }

    static DayPlan Plan(string ics, DateTime now)
    {
        var cal = IcsCalendar.Parse(Encoding.UTF8.GetBytes(ics), 0);
        DateTime d = now.Date;
        return DayPlan.Build(now,
            DayPlan.Merge(new[] { cal }, d, d.AddDays(1)),
            DayPlan.Merge(new[] { cal }, d.AddDays(1), d.AddDays(2)));
    }

    static void Eq(object actual, object expected)
    {
        if (!Equals(actual, expected))
            throw new Exception("expected [" + expected + "] but got [" + actual + "]");
    }

    static void Case(string name, Action body)
    {
        try { body(); passed++; }
        catch (Exception ex)
        {
            failed++;
            Console.WriteLine("FAIL  " + name + "\n      " + ex.Message);
        }
    }
}
