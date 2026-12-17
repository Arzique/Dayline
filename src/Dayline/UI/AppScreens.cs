using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Dayline
{
    // The week planner, courses, study and focus, and the first-run steps.
    sealed partial class AppWindow
    {
        const int GridStartHour = 8, GridEndHour = 22;
        double HourHeight = 40;     // set per render so the week fits the window without scrolling

        // The hours stretch to fill what's left of the page under the title, day names and all-day row.
        double WeekHourHeight(int allDayRows)
        {
            double view = scroller != null && scroller.Bounds.Height > 0 ? scroller.Bounds.Height : layout == "desk" ? 640 : 740;
            double overhead = 186 + (allDayRows > 0 ? allDayRows * 22 + 6 : 0);
            return Math.Max(26, Math.Min(64, Math.Floor((view - overhead) / (GridEndHour - GridStartHour))));
        }

        int weekOffset;
        bool monthView;
        string selectedCourse;

        List<CalEvent> EventsIn(DateTime from, DateTime to)
        {
            if (state.Events == null) return state.TodayEvents.Where(e => e.End > from && e.Start < to).ToList();
            try { return state.Events(from, to); }
            catch (InvalidOperationException) { return new List<CalEvent>(); }
        }

        static string HoursMinutes(TimeSpan t)
        {
            int m = (int)Math.Round(t.TotalMinutes);
            if (m < 60) return m + "m";
            return m / 60 + "h" + (m % 60 > 0 ? " " + m % 60 + "m" : "");
        }

        static TextBlock Label(string text)
        {
            return Ui.T(text, 12, "Text3");
        }

        static Border Hairline(Thickness margin)
        {
            var b = new Border { Height = 1, Margin = margin };
            b.SetResourceReference(Border.BackgroundProperty, "Line");
            return b;
        }

        static Border Card(Control child, Thickness padding)
        {
            var box = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(ThemeKit.Current.Radius), Padding = padding, Child = child };
            box.SetResourceReference(Border.BackgroundProperty, "Surface");
            box.SetResourceReference(Border.BorderBrushProperty, "Line");
            return box;
        }

        // A thin progress bar: track in the hover color, fill in the given brush.
        static Grid Bar(double fraction, string fill, double height = 4)
        {
            fraction = Math.Max(0, Math.Min(1, fraction));
            var g = new Grid { Height = height, Margin = new Thickness(0, 4, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fraction, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - fraction, GridUnitType.Star) });
            var track = new Border { CornerRadius = new CornerRadius(height / 2) };
            track.SetResourceReference(Border.BackgroundProperty, "Hover");
            Grid.SetColumnSpan(track, 2);
            g.Children.Add(track);
            var bar = new Border { CornerRadius = new CornerRadius(height / 2) };
            bar.SetResourceReference(Border.BackgroundProperty, fill);
            g.Children.Add(bar);
            return g;
        }

        Border Segmented(IEnumerable<Tuple<string, bool, Action>> options)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            string group = "seg" + Guid.NewGuid().ToString("N");
            foreach (var o in options)
            {
                Action act = o.Item3;
                var r = new RadioButton { Content = o.Item1, GroupName = group, IsChecked = o.Item2, Classes = { "Segment" }, MinWidth = 64 };
                r.Checked += (s, e) => act();
                row.Children.Add(r);
            }
            var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(2), Child = row, VerticalAlignment = VerticalAlignment.Center };
            box.SetResourceReference(Border.BackgroundProperty, "Hover");
            return box;
        }

        Button Arrow(string glyph, string name, Action click)
        {
            Button b = Ui.Btn(glyph, "IconButton", click);
            b.Width = b.Height = 32;
            b.FontSize = 11;
            ToolTip.SetTip(b, name);
            AutomationProperties.SetName(b, name);
            b.Margin = new Thickness(6, 0, 0, 0);
            return b;
        }

        // ---------------------------------------------------------------- week planner

        Control WeekPage()
        {
            DateTime now = state.Now;
            DateTime start = Week.StartOf(now).AddDays(7 * weekOffset);
            if (monthView) return MonthPage();
            DateTime end = start.AddDays(7);
            List<CalEvent> events = EventsIn(start, end);
            List<DueItem> due = state.Month.Where(d => d.Due.HasValue && d.Due.Value >= start && d.Due.Value < end && !TaskList.IsParked(d)).OrderBy(d => d.Due).ToList();

            StackPanel body;
            StackPanel outer = PageShell("Week of " + start.ToString("MMMM d", CultureInfo.CurrentCulture), Week.Summary(events, due), out body);
            outer.Children.Insert(0, WeekControls(now, start));

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            grid.Children.Add(Card(WeekGrid(start, now, events, due), new Thickness(16, 16, 16, 20)));

            var side = new StackPanel();
            side.Children.Add(Section("Due this week", DueThisWeek(due, now)));
            side.Children.Add(Section("Free time", FreeTimeBars(start, now, events), "Between 8 AM and 6 PM"));
            Grid.SetColumn(side, 2);
            grid.Children.Add(side);
            body.Children.Add(grid);
            return outer;
        }

        Control WeekControls(DateTime now, DateTime start)
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, -36) };
            bar.Children.Add(Segmented(new[]
            {
                Tuple.Create("Day", false, (Action)(() => Show(Page.Today))),
                Tuple.Create("Week", !monthView, (Action)(() => { monthView = false; Rebuild(); })),
                Tuple.Create("Month", monthView, (Action)(() => { monthView = true; Rebuild(); }))
            }));
            string unit = monthView ? "month" : "week";
            bar.Children.Add(Arrow("", "Previous " + unit, () => { Step(-1); }));
            bar.Children.Add(Arrow("", "Next " + unit, () => { Step(1); }));
            if (weekOffset != 0 || monthView && monthOffset != 0)
            {
                Button back = Ui.Btn("This " + unit, "SecondaryButton", () => { weekOffset = 0; monthOffset = 0; Rebuild(); });
                back.Margin = new Thickness(8, 0, 0, 0);
                bar.Children.Add(back);
            }
            return bar;
        }

        void Step(int by)
        {
            if (monthView) monthOffset += by;
            else weekOffset += by;
            Rebuild();
        }

        // Seven columns at 40 px an hour, 8 AM to 10 PM, with deadlines as outlined blocks.
        Control WeekGrid(DateTime start, DateTime now, List<CalEvent> events, List<DueItem> due)
        {
            var root = new StackPanel();
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            for (int i = 0; i < 7; i++) head.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 7; i++)
            {
                DateTime d = start.AddDays(i);
                bool today = d == now.Date;
                TextBlock h = Ui.T(d.ToString("ddd d", CultureInfo.CurrentCulture), 12, today ? "Text" : "Text3", today ? FontWeight.Medium : FontWeight.Normal);
                h.HorizontalAlignment = HorizontalAlignment.Center;
                h.Margin = new Thickness(0, 0, 0, 8);
                Grid.SetColumn(h, i + 1);
                head.Children.Add(h);
            }
            root.Children.Add(head);

            // All-day events and date-only deadlines sit above the hours.
            var allDay = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            allDay.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            for (int i = 0; i < 7; i++) allDay.ColumnDefinitions.Add(new ColumnDefinition());
            bool anyAllDay = false;
            for (int i = 0; i < 7; i++)
            {
                DateTime d = start.AddDays(i);
                var cell = new StackPanel { Margin = new Thickness(2, 0, 2, 0) };
                foreach (CalEvent e in events.Where(e => e.AllDay && e.Start.Date <= d && e.End.Date > d)) cell.Children.Add(Chip(e.Title, false));
                foreach (DueItem item in due.Where(x => x.DateOnly && x.Due.Value.Date == d)) cell.Children.Add(Chip(item.Title, item.Kind == "exam"));
                if (cell.Children.Count > 0) anyAllDay = true;
                Grid.SetColumn(cell, i + 1);
                allDay.Children.Add(cell);
            }
            if (anyAllDay) root.Children.Add(allDay);
            HourHeight = WeekHourHeight(anyAllDay ? allDay.Children.OfType<StackPanel>().Max(c => c.Children.Count) : 0);

            double height = (GridEndHour - GridStartHour) * HourHeight;
            var hours = new Grid { Height = height };
            hours.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            for (int i = 0; i < 7; i++) hours.ColumnDefinitions.Add(new ColumnDefinition());
            for (int h = 0; h <= GridEndHour - GridStartHour; h++)
            {
                var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, h * HourHeight, 0, 0) };
                line.SetResourceReference(Border.BackgroundProperty, "Line");
                line.Opacity = 0.6;
                Grid.SetColumn(line, 1);
                Grid.SetColumnSpan(line, 7);
                hours.Children.Add(line);
                if (h % 4 == 0 && h < GridEndHour - GridStartHour)
                {
                    TextBlock label = Ui.T(Fmt.Time(start.AddHours(GridStartHour + h)).Replace(":00", ""), 11, "Text3");
                    label.VerticalAlignment = VerticalAlignment.Top;
                    label.Margin = new Thickness(0, h * HourHeight - 8, 0, 0);
                    hours.Children.Add(label);
                }
            }
            for (int i = 0; i < 7; i++)
            {
                DateTime d = start.AddDays(i);
                var col = new Grid { ClipToBounds = true };
                var rule = new Border { BorderThickness = new Thickness(1, 0, 0, 0) };
                rule.SetResourceReference(Border.BorderBrushProperty, "Line");
                col.Children.Add(rule);
                if (d == now.Date)
                {
                    var tint = new Border { Opacity = 0.35 };
                    tint.SetResourceReference(Border.BackgroundProperty, "Hover");
                    col.Children.Add(tint);
                }
                DateTime top = d.AddHours(GridStartHour), bottom = d.AddHours(GridEndHour);
                List<CalEvent> day = events.Where(e => !e.AllDay && e.End > top && e.Start < bottom).OrderBy(e => e.Start).ThenByDescending(e => e.End).ToList();
                foreach (var placed in Lanes(day))
                {
                    CalEvent e = placed.Item1;
                    double y1 = Math.Max(0, (e.Start - top).TotalHours * HourHeight), y2 = Math.Min(height, (e.End - top).TotalHours * HourHeight);
                    col.Children.Add(WeekBlock(e, now, y1, Math.Max(18, y2 - y1), placed.Item2, placed.Item3));
                }
                foreach (DueItem item in due.Where(x => !x.DateOnly && x.Due.Value.Date == d))
                {
                    double y = Math.Min(height - 26, Math.Max(0, (item.Due.Value - top).TotalHours * HourHeight - 26));
                    var box = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(5, 3, 5, 3), Height = 24, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, y, 2, 0) };
                    box.SetResourceReference(Border.BorderBrushProperty, "Text3");
                    box.SetResourceReference(Border.BackgroundProperty, "MenuBg");
                    TextBlock t = Ui.T(item.Title + ", " + Fmt.Time(item.Due.Value).Replace(" AM", "").Replace(" PM", ""), 11, "Text2");
                    t.TextTrimming = TextTrimming.CharacterEllipsis;
                    box.Child = t;
                    ToolTip.SetTip(box, item.Title + " due " + DueList.When(item, now));
                    col.Children.Add(box);
                }
                if (d == now.Date && now >= top && now < bottom)
                {
                    double y = (now - top).TotalHours * HourHeight;
                    var nowLine = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, y - 1, 0, 0) };
                    nowLine.SetResourceReference(Border.BackgroundProperty, "Accent");
                    col.Children.Add(nowLine);
                    var dot = new Ellipse { Width = 8, Height = 8, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-3, y - 4, 0, 0) };
                    dot.SetResourceReference(Shape.FillProperty, "Accent");
                    col.Children.Add(dot);
                }
                Grid.SetColumn(col, i + 1);
                hours.Children.Add(col);
            }
            root.Children.Add(hours);
            return root;
        }

        static Border Chip(string text, bool strong)
        {
            var chip = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(0, 0, 0, 2) };
            chip.SetResourceReference(Border.BorderBrushProperty, strong ? "Text2" : "Line");
            chip.SetResourceReference(Border.BackgroundProperty, "MenuBg");
            TextBlock t = Ui.T(text, 11, "Text", strong ? FontWeight.Medium : FontWeight.Normal);
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            chip.Child = t;
            ToolTip.SetTip(chip, text);
            return chip;
        }

        // Side-by-side lanes for events that overlap: (event, lane, lanes in its cluster).
        static List<Tuple<CalEvent, int, int>> Lanes(List<CalEvent> day)
        {
            var result = new List<Tuple<CalEvent, int, int>>();
            int i = 0;
            while (i < day.Count)
            {
                var cluster = new List<CalEvent> { day[i] };
                DateTime clusterEnd = day[i].End;
                int j = i + 1;
                while (j < day.Count && day[j].Start < clusterEnd) { cluster.Add(day[j]); if (day[j].End > clusterEnd) clusterEnd = day[j].End; j++; }
                var ends = new List<DateTime>();
                var lanes = new List<int>();
                foreach (CalEvent e in cluster)
                {
                    int lane = ends.FindIndex(x => x <= e.Start);
                    if (lane < 0) { lane = ends.Count; ends.Add(e.End); } else ends[lane] = e.End;
                    lanes.Add(lane);
                }
                for (int k = 0; k < cluster.Count; k++) result.Add(Tuple.Create(cluster[k], lanes[k], ends.Count));
                i = j;
            }
            return result;
        }

        Control WeekBlock(CalEvent e, DateTime now, double y, double h, int lane, int lanes)
        {
            bool live = e.Start <= now && e.End > now;
            bool past = e.End <= now;
            var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(5, 3, 5, 3), Height = h - 2, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
            var text = new StackPanel();
            TextBlock title = Ui.T(e.Title, 11, live ? "OnAccent" : past ? "Text3" : "Text", FontWeight.Normal);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(title);
            if (h >= 40)
            {
                TextBlock when = Ui.T(h >= 70 ? Fmt.Range(e.Start, e.End) : Fmt.Time(e.Start), 11, live ? "OnAccent" : "Text3");
                when.TextTrimming = TextTrimming.CharacterEllipsis;
                text.Children.Add(when);
            }
            box.Child = text;
            if (e.BlockKey != null)
            {
                // Planned free time stays quiet: a dashed outline, muted text.
                var dash = new Rectangle { StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 4, 3 }, StrokeThickness = 1, RadiusX = 6, RadiusY = 6 };
                dash.SetResourceReference(Shape.StrokeProperty, "Text3");
                title.SetResourceReference(TextBlock.ForegroundProperty, "Text2");
                var host = new Grid { Height = h - 2, VerticalAlignment = VerticalAlignment.Top };
                host.Children.Add(dash);
                box.Height = double.NaN;
                host.Children.Add(box);
                OpensDetails(host, e);
                return Place(host, y, lane, lanes);
            }
            box.SetResourceReference(Border.BackgroundProperty, live ? "Accent" : "Hover");
            if (past) box.Opacity = 0.7;
            ToolTip.SetTip(box, e.Title + "\n" + Fmt.Range(e.Start, e.End) + (e.Location.Length > 0 ? "\n" + e.Location : ""));
            OpensDetails(box, e);
            return Place(box, y, lane, lanes);
        }

        // A click on a calendar block opens its details beside it.
        void OpensDetails(Control target, CalEvent e)
        {
            target.Cursor = Cursors.Hand;
            target.PointerReleased += (s, a) =>
            {
                if (a.InitialPressMouseButton != MouseButton.Left) return;
                a.Handled = true;
                var content = new StackPanel { Width = 340, Margin = new Thickness(4) };
                TextBlock title = Ui.Wrapped(Ui.T(e.Title, 16, "Text", FontWeight.Medium));
                title.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
                title.Margin = new Thickness(0, 0, 0, 6);
                content.Children.Add(title);
                content.Children.Add(EventDetails(e, 0));
                var fly = new Flyout { Content = content, Placement = PlacementMode.RightEdgeAlignedTop, ShowMode = FlyoutShowMode.Standard };
                fly.ShowAt(target);
            };
        }

        // Lanes share the column through a star grid, so blocks stretch as the window resizes.
        static Control Place(Control block, double y, int lane, int lanes)
        {
            if (lanes <= 1)
            {
                block.HorizontalAlignment = HorizontalAlignment.Stretch;
                block.Margin = new Thickness(2, y + 1, 2, 0);
                return block;
            }
            var g = new Grid { Margin = new Thickness(2, y + 1, 2, 0), VerticalAlignment = VerticalAlignment.Top };
            for (int i = 0; i < lanes; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
            block.HorizontalAlignment = HorizontalAlignment.Stretch;
            block.Margin = new Thickness(lane > 0 ? 1 : 0, 0, 0, 0);
            Grid.SetColumn(block, lane);
            g.Children.Add(block);
            return g;
        }

        Control DueThisWeek(List<DueItem> due, DateTime now)
        {
            var list = new StackPanel();
            if (due.Count == 0) list.Children.Add(Empty("Nothing due this week."));
            foreach (DueItem d in due.Take(8))
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 12) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                bool today = d.Due.Value.Date == now.Date;
                row.Children.Add(Ui.T(d.Due.Value.ToString("ddd", CultureInfo.CurrentCulture), 14, today ? "Text" : "Text3", today ? FontWeight.Medium : FontWeight.Normal));
                var text = new StackPanel();
                text.Children.Add(Ui.Wrapped(Ui.T(d.Title, 14, "Text")));
                var parts = new List<string>();
                if (d.Course.Length > 0) parts.Add(d.Course);
                if (!d.DateOnly) parts.Add(Fmt.Time(d.Due.Value));
                if (d.Source != "Dayline") parts.Add(d.Source);
                if (d.Badges().Length > 0) parts.Insert(0, d.Badges());
                if (parts.Count > 0) text.Children.Add(Ui.Wrapped(Ui.T(string.Join(", ", parts), 12, d.Has("missing") ? "Warn" : "Text3")));
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                list.Children.Add(row);
            }
            if (list.Children.Count > 0 && list.Children[list.Children.Count - 1] is Grid last) last.Margin = new Thickness(0);
            if (due.Count > 8) list.Children.Add(Ui.T("+" + (due.Count - 8) + " more", 12, "Text3"));
            return list;
        }

        Control FreeTimeBars(DateTime start, DateTime now, List<CalEvent> events)
        {
            var list = new StackPanel();
            double span = 10;
            for (int i = 0; i < 7; i++)
            {
                DateTime d = start.AddDays(i);
                bool weekend = d.DayOfWeek == DayOfWeek.Saturday || d.DayOfWeek == DayOfWeek.Sunday;
                if (weekend && !events.Any(e => !e.AllDay && e.Start.Date == d)) continue;
                TimeSpan free = Week.FreeBetween(events, d.AddHours(8), d.AddHours(18));
                bool today = d == now.Date;
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
                var line = new DockPanel();
                TextBlock amount = Ui.T(HoursMinutes(free), 13, today ? "Text" : "Text2", today ? FontWeight.Medium : FontWeight.Normal);
                DockPanel.SetDock(amount, Dock.Right);
                line.Children.Add(amount);
                line.Children.Add(Ui.T(d.ToString("ddd", CultureInfo.CurrentCulture) + (today ? ", today" : ""), 13, "Text", today ? FontWeight.Medium : FontWeight.Normal));
                row.Children.Add(line);
                row.Children.Add(Bar(free.TotalHours / span, today ? "Text2" : "Text3"));
                list.Children.Add(row);
            }
            return list;
        }

        int monthOffset;

        Control MonthPage()
        {
            DateTime now = state.Now;
            DateTime first = new DateTime(now.Year, now.Month, 1).AddMonths(monthOffset);
            DateTime gridStart = Week.StartOf(first);
            DateTime gridEnd = gridStart.AddDays(42);
            List<CalEvent> events = EventsIn(gridStart, gridEnd);
            List<DueItem> due = state.Month.Where(d => d.Due.HasValue && !TaskList.IsParked(d)).ToList();

            StackPanel body;
            StackPanel outer = PageShell(first.ToString("MMMM yyyy", CultureInfo.CurrentCulture), Week.Summary(events.Where(e => e.Start.Month == first.Month), due.Where(d => d.Due.Value.Month == first.Month)), out body);
            outer.Children.Insert(0, WeekControls(now, gridStart));

            var grid = new UniformGrid { Columns = 7 };
            foreach (string n in new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" })
            {
                TextBlock h = Ui.T(n, 12, "Text3");
                h.Margin = new Thickness(6, 0, 0, 6);
                grid.Children.Add(h);
            }
            for (int i = 0; i < 42; i++)
            {
                DateTime d = gridStart.AddDays(i);
                if (i >= 35 && d.Month != first.Month) break;
                var cell = new StackPanel();
                bool today = d == now.Date;
                cell.Children.Add(Ui.T(d.Day.ToString(CultureInfo.CurrentCulture), 13, d.Month == first.Month ? "Text" : "Text3", today ? FontWeight.Medium : FontWeight.Normal));
                var dayEvents = events.Where(e => e.Start.Date <= d && (e.AllDay ? e.End.Date > d : e.Start.Date == d)).OrderBy(e => e.AllDay ? 0 : 1).ThenBy(e => e.Start).ToList();
                foreach (CalEvent e in dayEvents.Take(3))
                {
                    TextBlock t = Ui.T((e.AllDay ? "" : Fmt.Time(e.Start).Replace(":00", "").Replace(" AM", "a").Replace(" PM", "p") + " ") + e.Title, 11, "Text2");
                    t.TextTrimming = TextTrimming.CharacterEllipsis;
                    cell.Children.Add(t);
                }
                if (dayEvents.Count > 3) cell.Children.Add(Ui.T("+" + (dayEvents.Count - 3) + " more", 11, "Text3"));
                int dueCount = due.Count(x => x.Due.Value.Date == d);
                if (dueCount > 0) cell.Children.Add(Ui.T(dueCount + " due", 11, "Text", FontWeight.Medium));
                var box = new Border { BorderThickness = new Thickness(1, 1, 0, 0), Padding = new Thickness(6, 4, 6, 4), MinHeight = 92, Child = cell };
                box.SetResourceReference(Border.BorderBrushProperty, "Line");
                if (today) box.SetResourceReference(Border.BackgroundProperty, "Highlight");
                var open = new Button { Content = box, Classes = { "RowButton" }, Padding = new Thickness(0), CornerRadius = new CornerRadius(0), HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
                AutomationProperties.SetName(open, d.ToString("dddd, MMMM d", CultureInfo.CurrentCulture) + ", " + dayEvents.Count + " events");
                DateTime day = d;
                open.Click += (s, e) => { monthView = false; weekOffset = (int)((Week.StartOf(day) - Week.StartOf(now.Date)).TotalDays / 7); Rebuild(); };
                grid.Children.Add(open);
            }
            body.Children.Add(Card(grid, new Thickness(12)));
            return outer;
        }

        // ---------------------------------------------------------------- courses

        sealed class CourseInfo
        {
            public string Key = "", Name = "", Code = "";
            public bool FromCanvas;
            public readonly List<string> Linked = new List<string>();     // Lyceum course names you tied to this Canvas course
            public IEnumerable<string> Names { get { return new[] { Name, Code }.Concat(Linked).Where(n => n.Length > 0); } }
        }

        // Lyceum's course names, as its decks and study items spell them.
        List<string> LyceumCourseNames()
        {
            return state.Decks.Select(d => d.Course).Concat(state.Lyceum.Select(d => d.Course)).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        // How a Lyceum course is tied in: "auto" (matched by name), "separate", or the key of the Canvas course you picked.
        string LyceumLink(string name) { return Opt("course.link." + name.Trim().ToLowerInvariant(), "auto"); }
        bool CourseHidden(string key) { return Opt("course.hide." + key.Trim().ToLowerInvariant(), "false") == "true"; }

        // Every course: Canvas's, plus Lyceum courses that aren't tied to one. Hidden ones are left out unless asked for.
        List<CourseInfo> CourseList(bool withHidden = false)
        {
            var list = state.Courses.Select(c => new CourseInfo { Key = c.Code.Length > 0 ? c.Code : c.Name, Name = c.Name, Code = c.Code, FromCanvas = true }).ToList();
            foreach (string n in LyceumCourseNames())
            {
                string link = LyceumLink(n);
                CourseInfo target = link == "auto" ? list.FirstOrDefault(c => c.FromCanvas && SameCourse(c, n))
                    : link == "separate" ? null : list.FirstOrDefault(c => c.FromCanvas && string.Equals(c.Key, link, StringComparison.OrdinalIgnoreCase));
                if (target != null) { if (!target.Names.Contains(n, StringComparer.OrdinalIgnoreCase)) target.Linked.Add(n); continue; }
                if (!list.Any(c => !c.FromCanvas && string.Equals(c.Key, n, StringComparison.OrdinalIgnoreCase))) list.Add(new CourseInfo { Key = n, Name = n });
            }
            return withHidden ? list : list.Where(c => !CourseHidden(c.Key)).ToList();
        }

        // Whether a Lyceum course's items belong under this course, going by the link you chose.
        bool LyceumBelongs(CourseInfo c, string lyceumCourse)
        {
            if (string.IsNullOrEmpty(lyceumCourse)) return false;
            string link = LyceumLink(lyceumCourse);
            if (link != "auto" && link != "separate" && !state.Courses.Any(k => string.Equals(k.Code.Length > 0 ? k.Code : k.Name, link, StringComparison.OrdinalIgnoreCase)))
                link = "separate";      // the Canvas course it was tied to is gone
            if (link == "separate") return !c.FromCanvas && string.Equals(c.Key, lyceumCourse, StringComparison.OrdinalIgnoreCase);
            if (link != "auto") return c.FromCanvas ? string.Equals(c.Key, link, StringComparison.OrdinalIgnoreCase) : false;
            return SameCourse(c, lyceumCourse);
        }

        bool managingCourses;

        // Which courses show, and which Canvas course each Lyceum course belongs to.
        Control ManageCourses()
        {
            var stack = new StackPanel { Spacing = 4 };
            List<CourseInfo> all = CourseList(true);
            List<CourseInfo> canvas = all.Where(c => c.FromCanvas).ToList();
            foreach (CourseInfo c in all)
            {
                string key = c.Key;
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 2, 0, 2) };
                var show = new CheckBox { IsChecked = !CourseHidden(key), VerticalAlignment = VerticalAlignment.Center };
                var label = new StackPanel();
                label.Children.Add(Ui.T(c.Name, 14, "Text"));
                string origin = c.FromCanvas ? "Canvas" + (c.Linked.Count > 0 ? ", with Lyceum's " + string.Join(", ", c.Linked) : "") : "Lyceum";
                label.Children.Add(Ui.T(origin, 12, "Text3"));
                show.Content = label;
                AutomationProperties.SetName(show, "Show " + c.Name);
                show.IsCheckedChanged += (o, e) => { if (OptionChanged != null) OptionChanged("course.hide." + key.Trim().ToLowerInvariant(), show.IsChecked == true ? "false" : "true"); };
                row.Children.Add(show);
                stack.Children.Add(row);
            }

            List<string> lyceum = LyceumCourseNames();
            if (lyceum.Count > 0 && canvas.Count > 0)
            {
                TextBlock h = Ui.T("Lyceum courses", 14, "Text", FontWeight.Medium);
                h.Margin = new Thickness(0, 14, 0, 2);
                stack.Children.Add(h);
                stack.Children.Add(Ui.Wrapped(Ui.T("Tie each Lyceum course to its Canvas course, so its decks, study items and tests show together.", 12.5, "Text3")));
                foreach (string n in lyceum)
                {
                    string name = n;
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 6, 0, 0) };
                    TextBlock t = Ui.T(n, 14, "Text");
                    t.VerticalAlignment = VerticalAlignment.Center;
                    row.Children.Add(t);
                    var pick = new ComboBox { Width = 300 };
                    string current = LyceumLink(n);
                    CourseInfo auto = canvas.FirstOrDefault(c => SameCourse(new CourseInfo { Key = c.Key, Name = c.Name, Code = c.Code }, n));
                    var ids = new List<string> { "auto" };
                    pick.Items.Add(auto != null ? "Match by name (" + auto.Name + ")" : "Match by name (none found)");
                    foreach (CourseInfo c in canvas) { ids.Add(c.Key); pick.Items.Add(c.Name); }
                    ids.Add("separate");
                    pick.Items.Add("Keep it separate");
                    pick.SelectedIndex = Math.Max(0, ids.FindIndex(x => string.Equals(x, current, StringComparison.OrdinalIgnoreCase)));
                    AutomationProperties.SetName(pick, "Canvas course for " + n);
                    pick.SelectionChanged += (o, e) => { if (pick.SelectedIndex >= 0 && OptionChanged != null) OptionChanged("course.link." + name.Trim().ToLowerInvariant(), ids[pick.SelectedIndex]); };
                    Grid.SetColumn(pick, 1);
                    row.Children.Add(pick);
                    stack.Children.Add(row);
                }
            }
            Button done = Ui.Btn("Done", "PrimaryButton", () => { managingCourses = false; Rebuild(); });
            done.HorizontalAlignment = HorizontalAlignment.Left;
            done.Margin = new Thickness(0, 14, 0, 0);
            stack.Children.Add(done);
            return stack;
        }

        static bool SameCourse(CourseInfo c, string name)
        {
            if (string.Equals(c.Key, name, StringComparison.OrdinalIgnoreCase)) return true;
            return c.Names.Any(n => CourseTimes.SameSubject(n, name)) || CourseTimes.Matches(c.Name, new[] { name });
        }

        List<DueItem> CourseItems(CourseInfo c)
        {
            return state.Canvas.Where(d => d.Course == c.Key || SameCourse(c, d.Course))
                .Concat(state.Lyceum.Where(d => LyceumBelongs(c, d.Course)))
                .GroupBy(d => d.Key).Select(g => g.First()).ToList();
        }

        Control CoursesPage()
        {
            DateTime now = state.Now;
            List<CourseInfo> courses = CourseList();
            int linked = courses.Count(c => state.Decks.Any(d => LyceumBelongs(c, d.Course)));
            string sub = courses.Count == 0 ? "Connect Canvas to see your courses here."
                : (state.Courses.Count > 0 ? state.Courses.Count + (state.Courses.Count == 1 ? " course" : " courses") + " from Canvas" : courses.Count + (courses.Count == 1 ? " course" : " courses") + " from Lyceum")
                  + (state.Decks.Count > 0 ? ", " + linked + " linked to Lyceum decks" : "");
            StackPanel body;
            StackPanel outer = PageShell("Courses", sub, out body);
            if (state.CanvasError != null) body.Children.Add(Section("Canvas didn't sync", Ui.Wrapped(Ui.T(state.CanvasError, 13.5, "Warn"))));
            if (managingCourses) { body.Children.Add(Section("Choose your courses", ManageCourses(), "Untick a course to hide it here.")); return outer; }
            if (CourseList(true).Count > 0)
            {
                Button manage = Ui.Btn("Choose courses", "SecondaryButton", () => { managingCourses = true; Rebuild(); });
                manage.HorizontalAlignment = HorizontalAlignment.Left;
                manage.Margin = new Thickness(0, 0, 0, 14);
                body.Children.Add(manage);
            }
            if (courses.Count == 0 && CourseList(true).Count > 0) { body.Children.Add(Empty("Every course is hidden. Choose courses to bring some back.")); return outer; }
            if (courses.Count == 0)
            {
                var steps = new StackPanel();
                steps.Children.Add(Ui.Wrapped(Ui.T("In Canvas, open Account, then Settings, and choose New access token. Paste the token and your school's Canvas address under Settings here. Dayline only reads from Canvas.", 13.5, "Text2")));
                Button go = Ui.Btn("Open Settings", "PrimaryButton", () => Show(Page.Settings));
                go.HorizontalAlignment = HorizontalAlignment.Left;
                go.Margin = new Thickness(0, 12, 0, 0);
                steps.Children.Add(go);
                body.Children.Add(Section("Connect Canvas", steps));
                return outer;
            }
            CourseInfo chosen = courses.FirstOrDefault(c => c.Key == selectedCourse) ?? courses[0];
            List<CalEvent> span = EventsIn(now.Date.AddDays(-7), now.Date.AddDays(14));

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var cards = new StackPanel();
            foreach (CourseInfo c in courses)
            {
                CourseTimes t = CourseTimes.Find(span, c.Names, now);
                List<DueItem> items = CourseItems(c);
                int week = items.Count(d => !d.Done && d.Kind != "review" && d.Due.HasValue && d.Due.Value >= now.Date && d.Due.Value < now.Date.AddDays(7));
                DueItem exam = items.Where(d => d.Kind == "exam" && d.Due.HasValue && d.Due.Value >= now.Date).OrderBy(d => d.Due).FirstOrDefault();
                string status = exam != null && exam.Due.Value < now.Date.AddDays(7) ? "exam " + DueList.When(exam, now) : week == 0 ? "nothing due" : week + " due this week";
                cards.Children.Add(CourseCard(c, t.Short.Length > 0 ? t.Short + ", " + status : char.ToUpper(status[0]) + status.Substring(1), c == chosen));
            }
            grid.Children.Add(cards);
            Control detail = CourseDetail(chosen, span, now);
            Grid.SetColumn(detail, 2);
            grid.Children.Add(detail);
            body.Children.Add(grid);
            return outer;
        }

        Control CourseCard(CourseInfo c, string sub, bool on)
        {
            var text = new StackPanel();
            if (c.Code.Length > 0 && c.Code != c.Name) text.Children.Add(Ui.T(c.Code, 12, "Text3"));
            TextBlock name = Ui.T(c.Name, 15, "Text", on ? FontWeight.Medium : FontWeight.Normal);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            text.Children.Add(name);
            TextBlock s = Ui.T(sub, 12, "Text3");
            s.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(s);
            var box = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Math.Min(8, ThemeKit.Current.Radius)), Padding = new Thickness(16, 12, 16, 12), Child = text };
            // The button itself carries the fill, so its hover covers the whole card, corners and all.
            box.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "Line");
            var b = new Button { Content = box, Classes = { "RowButton", "Card" }, CornerRadius = box.CornerRadius, Padding = new Thickness(0), Margin = new Thickness(0, 0, 0, 8), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            b.Classes.Set("on", on);
            AutomationProperties.SetName(b, c.Name + ", " + sub);
            string key = c.Key;
            b.Click += (o, e) => { selectedCourse = key; Rebuild(); };
            return b;
        }

        Control CourseDetail(CourseInfo c, List<CalEvent> span, DateTime now)
        {
            CourseTimes t = CourseTimes.Find(span, c.Names, now);
            List<DueItem> items = CourseItems(c);
            var panel = new StackPanel();

            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition());
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = new StackPanel();
            string label = string.Join(", ", new[] { c.Code != c.Name ? c.Code : "", t.Place }.Where(x => x.Length > 0));
            if (label.Length > 0) title.Children.Add(Label(label));
            TextBlock name = Ui.Wrapped(Ui.T(c.Name, 28, "Text"));
            name.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            name.Margin = new Thickness(0, 4, 0, 0);
            title.Children.Add(name);
            title.Children.Add(Ui.T(t.Pattern.Length > 0 ? t.Pattern : "No class times found on your calendar", 14, "Text2"));
            top.Children.Add(title);
            if (t.Next != null)
            {
                var next = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 0, 0, 0) };
                bool live = t.Next.Start <= now;
                TextBlock l = Label(live ? "In class now" : "Next class");
                l.HorizontalAlignment = HorizontalAlignment.Right;
                next.Children.Add(l);
                string day = t.Next.Start.Date == now.Date ? "Today" : t.Next.Start.Date == now.Date.AddDays(1) ? "Tomorrow" : t.Next.Start.ToString("ddd", CultureInfo.CurrentCulture);
                TextBlock when = Ui.T(live ? Fmt.Span(t.Next.End - now) + " left" : day + " " + Fmt.Time(t.Next.Start), 20, live ? "Accent" : "Text");
                when.HorizontalAlignment = HorizontalAlignment.Right;
                next.Children.Add(when);
                if (!live && t.Next.Start.Date == now.Date && state.TravelMinutes > 0 && t.Next.Location.Length > 0)
                {
                    DateTime leave = t.Next.Start.AddMinutes(-state.TravelMinutes);
                    if (leave > now)
                    {
                        TextBlock lv = Ui.T("leave " + Fmt.Time(leave), 14, "Accent");
                        lv.HorizontalAlignment = HorizontalAlignment.Right;
                        next.Children.Add(lv);
                    }
                }
                Grid.SetColumn(next, 1);
                top.Children.Add(next);
            }
            panel.Children.Add(top);

            // Countdown and deck side by side under the header, then the work, then notes.
            var cardsRow = new UniformGrid { Rows = 1, Margin = new Thickness(0, 24, 0, 0) };
            var left = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            left.Children.Add(Label(c.FromCanvas ? "From Canvas" : "From Lyceum"));
            left.Children.Add(Hairline(new Thickness(0, 8, 0, 0)));
            var work = items.Where(d => d.Kind != "review" && (!d.Due.HasValue || d.Due.Value >= now.Date.AddDays(-14)))
                .OrderBy(d => d.Done ? 1 : 0).ThenBy(d => d.Due ?? DateTime.MaxValue).Take(10).ToList();
            if (work.Count == 0) { TextBlock none = Ui.T("Nothing due in the next few weeks.", 14, "Text2"); none.Margin = new Thickness(0, 8, 0, 0); left.Children.Add(none); }
            foreach (DueItem d in work) left.Children.Add(AssignmentRow(d, now));

            TextBlock notesLabel = Label("Notes");
            notesLabel.Margin = new Thickness(0, 24, 0, 0);
            left.Children.Add(notesLabel);
            left.Children.Add(Hairline(new Thickness(0, 8, 0, 8)));
            string note;
            state.Notes.TryGetValue(c.Key, out note);
            var notes = new TextBox { Classes = { "Field" }, Text = note ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 72, FontSize = 14 };
            notes.SetResourceReference(TemplatedControl.FontFamilyProperty, "BodyFont");
            AutomationProperties.SetName(notes, "Notes for " + c.Name);
            TextBlock hint = Ui.T("Office hours, room, what to bring to the exam", 14, "Text3");
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(8, 6, 0, 0);
            hint.IsVisible = notes.Text.Length == 0;
            notes.TextChanged += (o, e) => hint.IsVisible = notes.Text.Length == 0;
            string key = c.Key;
            notes.LostFocus += (o, e) => { if (NoteSaved != null && notes.Text != (note ?? "")) NoteSaved(key, notes.Text); };
            var noteHost = new Grid();
            noteHost.Children.Add(notes);
            noteHost.Children.Add(hint);
            left.Children.Add(noteHost);
            left.Children.Add(Absences(c.Key, c.Name));
            var right = cardsRow;
            DueItem exam = items.Where(d => d.Kind == "exam" && d.Due.HasValue && d.Due.Value >= now.Date && !d.Done).OrderBy(d => d.Due).FirstOrDefault();
            if (exam != null)
            {
                var box = new StackPanel();
                box.Children.Add(Label(exam.Title + " in"));
                int days = (int)(exam.Due.Value.Date - now.Date).TotalDays;
                TextBlock big = Ui.T(days == 0 ? "Today" : days == 1 ? "1 day" : days + " days", 40, "Text");
                big.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
                box.Children.Add(big);
                box.Children.Add(Ui.T(exam.Due.Value.ToString("dddd", CultureInfo.CurrentCulture) + (exam.DateOnly ? ", " + exam.Due.Value.ToString("MMM d", CultureInfo.CurrentCulture) : " " + Fmt.Time(exam.Due.Value)), 13, "Text2"));
                Border b = Outline(box);
                b.Margin = new Thickness(0, 0, 16, 0);
                right.Children.Add(b);
            }
            LyceumDeck deck = state.Decks.FirstOrDefault(d => LyceumBelongs(c, d.Course));
            if (deck != null) { Border d = Outline(DeckCard(deck, now)); d.Margin = new Thickness(0, 0, 16, 0); right.Children.Add(d); }
            else if (state.LyceumFolder != null)
            {
                DueItem review = items.FirstOrDefault(d => d.Kind == "review");
                if (review != null) right.Children.Add(Outline(Ui.Wrapped(Ui.T(review.Title + " in Lyceum.", 13, "Text2"))));
            }
            if (right.Children.Count == 1) right.Children.Add(new Border());
            if (right.Children.Count > 0) panel.Children.Add(right);
            left.Margin = new Thickness(0, 24, 0, 0);
            panel.Children.Add(left);
            return Card(panel, new Thickness(28, 24, 28, 24));
        }

        static Border Outline(Control child)
        {
            var b = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Math.Min(8, ThemeKit.Current.Radius)), Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 16), Child = child };
            b.SetResourceReference(Border.BorderBrushProperty, "Line");
            return b;
        }

        Control AssignmentRow(DueItem d, DateTime now)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            string when = !d.Due.HasValue ? "" : d.Due.Value.Date == now.Date ? "Today" : d.Due.Value < now.Date.AddDays(7) && d.Due.Value >= now.Date ? d.Due.Value.ToString("ddd", CultureInfo.CurrentCulture) : d.Due.Value.ToString("ddd d", CultureInfo.CurrentCulture);
            row.Children.Add(Ui.T(when, 14, "Text3"));
            TextBlock title = Ui.Wrapped(Ui.T(d.Title, 14, d.Done ? "Text3" : "Text"));
            if (d.Done) title.TextDecorations = TextDecorations.Strikethrough;
            Grid.SetColumn(title, 1);
            row.Children.Add(title);
            string status = d.Done ? "done" : d.IsOverdue(now) ? "late" : d.Kind == "exam" ? "exam" : (!d.DateOnly && d.Due.HasValue ? Fmt.Time(d.Due.Value) : "");
            TextBlock right = Ui.T(status, 14, d.IsOverdue(now) && !d.Done ? "Warn" : "Text2");
            right.Margin = new Thickness(12, 0, 0, 0);
            if (d.Url != null)
            {
                DueItem it = d;
                var link = new Hyperlink(new Run(status.Length > 0 ? status : "Open")) { Tip = "Open in Canvas" };
                link.Click += (o, e) => { if (LinkOpened != null) LinkOpened(it.Url); };
                right.Text = "";
                right.Inlines.Add(link);
            }
            Grid.SetColumn(right, 2);
            row.Children.Add(right);
            var wrap = new StackPanel();
            wrap.Children.Add(new Border { Padding = new Thickness(0, 8, 0, 8), Child = row });
            wrap.Children.Add(Hairline(new Thickness(0)));
            return wrap;
        }

        Control DeckCard(LyceumDeck deck, DateTime now)
        {
            var box = new StackPanel();
            box.Children.Add(Label("Lyceum deck, " + deck.Course));
            var line = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            TextBlock count = Ui.T(deck.Known >= 0 ? deck.Known + " of " + deck.Total : deck.Total + " cards", 14, "Text");
            DockPanel.SetDock(count, Dock.Right);
            line.Children.Add(count);
            line.Children.Add(Ui.T(deck.Known >= 0 ? "Known" : "In the deck", 14, "Text"));
            box.Children.Add(line);
            if (deck.Known >= 0) box.Children.Add(Bar(deck.Total == 0 ? 0 : (double)deck.Known / deck.Total, "Text"));
            if (deck.Due > 0)
            {
                int minutes = Math.Max(10, Math.Min(30, (int)Math.Ceiling(deck.Due * 0.5)));
                Gap gap = state.Extras.Gaps.FirstOrDefault(g => FreeTime.StartOf(g, now).AddMinutes(minutes) <= g.End);
                TextBlock t = Ui.Wrapped(Ui.T(deck.Due + (deck.Due == 1 ? " card" : " cards") + " due today." + (gap != null ? " Your " + Fmt.Time(gap.Start) + " gap fits them." : ""), 13, "Text2"));
                t.Margin = new Thickness(0, 12, 0, 0);
                box.Children.Add(t);
                if (gap != null)
                {
                    Gap g = gap;
                    var idea = new GapIdea { Kind = "review", Minutes = minutes, Title = "Review " + deck.Course + " flashcards", Link = "lyceum:" + deck.Subject };
                    Button add = Ui.Btn("Add to " + Fmt.Time(gap.Start) + " gap", "SecondaryButton", () => { if (GapFilled != null) GapFilled(g, idea); });
                    add.Margin = new Thickness(0, 12, 0, 0);
                    add.HorizontalAlignment = HorizontalAlignment.Stretch;
                    box.Children.Add(add);
                }
            }
            else
            {
                TextBlock t = Ui.T("No cards due today.", 13, "Text2");
                t.Margin = new Thickness(0, 12, 0, 0);
                box.Children.Add(t);
            }
            return box;
        }

        // ---------------------------------------------------------------- study and focus

        Control StudyPage()
        {
            DateTime now = state.Now;
            List<Gap> gaps = state.Extras.Gaps;
            TimeSpan total = new TimeSpan(gaps.Sum(g => g.Length.Ticks));
            int cards = state.Decks.Count > 0 ? state.Decks.Sum(d => d.Due) : 0;
            string sub = (gaps.Count == 0 ? "No free gaps left today" : gaps.Count + (gaps.Count == 1 ? " free gap" : " free gaps") + " today, " + HoursMinutes(total) + " in all")
                + (state.LyceumFolder != null ? ". Lyceum has " + cards + (cards == 1 ? " card" : " cards") + " due." : ".");
            StackPanel body;
            StackPanel outer = PageShell("Study", sub, out body);

            bool narrow = layout == "launcher";
            var grid = new Grid();
            if (!narrow)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                grid.ColumnDefinitions.Add(new ColumnDefinition());
            }
            focusHost = new Border();
            if (focus != null) focusHost.Child = FocusPanel();
            Border timer = Section("Focus session", focusHost);

            // Left: the timer, then Lyceum. Right: what to do with today's free time. Both columns end near the
            // same height, so the timer card is never a tall empty box.
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
            left.Children.Add(timer);
            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
            if (state.Peers.Count > 0) right.Children.Add(Section("Study group", StudyGroup(now), "From your shared folder. Start a focus round and they see you're studying too."));
            right.Children.Add(Section("Today's plan", TodaysPlan(now)));
            right.Children.Add(Section("Spaced review", SpacedReview(now), "Add what you learned and it comes back to review 1, 3, 7, 14 and 30 days later. Ticking a review sends it to the next gap."));
            if (state.LyceumFolder == null)
                left.Children.Add(Section("Lyceum not found", Ui.Wrapped(Ui.T("Dayline reads Lyceum on this PC, or its Lyceum Sync folder in your OneDrive. Open Lyceum once (1.1.1 or later), turn on sync under Settings > Your data, or check the Lyceum setting under Settings.", 13.5, "Text2"))));
            else
            {
                left.Children.Add(Section("Lyceum decks due", DeckList()));
                left.Children.Add(Section("Exams", ExamList(now)));
            }
            if (narrow) { var stack = new StackPanel(); stack.Children.Add(left); stack.Children.Add(right); body.Children.Add(stack); return outer; }
            grid.Children.Add(left);
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);
            body.Children.Add(grid);
            return outer;
        }

        // Absences against the syllabus limit: "2 of 3 used".
        Control Absences(string key, string name)
        {
            int used, max;
            int.TryParse(state.Book.Get("absent:" + key), out used);
            if (!int.TryParse(state.Book.Get("absentmax:" + key), out max)) max = 3;
            var row = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            Button minus = Ui.Btn("−", "SecondaryButton", () => Change(null, t => t.Set("absent:" + key, Math.Max(0, used - 1).ToString(CultureInfo.InvariantCulture))));
            AutomationProperties.SetName(minus, "One less absence in " + name);
            minus.MinWidth = 34;
            Button plus = Ui.Btn("+1", "SecondaryButton", () => Change("Logged an absence in " + name, t => t.Set("absent:" + key, (used + 1).ToString(CultureInfo.InvariantCulture))));
            AutomationProperties.SetName(plus, "Log an absence in " + name);
            plus.Margin = new Thickness(6, 0, 0, 0);
            Button limit = Ui.Btn("Limit " + max, "RowButton", () => Change(null, t => t.Set("absentmax:" + key, (max >= 10 ? 1 : max + 1).ToString(CultureInfo.InvariantCulture))));
            ToolTip.SetTip(limit, "Click to change the syllabus limit");
            AutomationProperties.SetName(limit, "Absence limit for " + name);
            limit.FontSize = 12.5;
            buttons.Children.Add(limit);
            buttons.Children.Add(minus);
            buttons.Children.Add(plus);
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            TextBlock text = Ui.T("Absences: " + used + " of " + max + " used", 13.5, used >= max ? "Warn" : "Text2");
            text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(text);
            return row;
        }

        string spacedDraft = "";

        Control SpacedReview(DateTime now)
        {
            var stack = new StackPanel();
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var field = new TextBox { Classes = { "Field" }, FontSize = 14, Text = spacedDraft, Watermark = "Something you learned, like Krebs cycle" };
            field.SetResourceReference(TemplatedControl.FontFamilyProperty, "BodyFont");
            AutomationProperties.SetName(field, "Topic to review");
            Action add = () =>
            {
                string text = field.Text.Trim();
                if (text.Length == 0) return;
                spacedDraft = "";
                DueItem made = null;
                Change(null, t => made = Spaced.Add(t, text, now, "Study"));
                Rebuild();
            };
            field.TextChanged += (s, e) => spacedDraft = field.Text;
            field.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; add(); } };
            Button plus = Ui.Btn("Add", "SecondaryButton", add);
            plus.Margin = new Thickness(8, 0, 0, 0);
            AutomationProperties.SetName(plus, "Add topic to review");
            Grid.SetColumn(plus, 1);
            grid.Children.Add(field);
            grid.Children.Add(plus);
            stack.Children.Add(grid);
            List<DueItem> reviews = state.Tasks.Where(t => !t.Done && Spaced.Is(t)).OrderBy(t => t.Due ?? DateTime.MaxValue).ToList();
            if (reviews.Count == 0) stack.Children.Add(Ui.Wrapped(Ui.T("Try “Ch 4 kinematics” or “Krebs cycle #Biology” after a lecture.", 12.5, "Text3")));
            foreach (DueItem r in reviews.Take(6)) stack.Children.Add(DueRow(r, now));
            return stack;
        }

        Control FocusPanel()
        {
            FocusClock f = focus;
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
            var head = new DockPanel();
            TextBlock rounds = Ui.T(f.Rounds == 0 ? "First round" : "Round " + (f.Rounds + 1), 12, "Text3");
            DockPanel.SetDock(rounds, Dock.Right);
            head.Children.Add(rounds);
            head.Children.Add(Ui.T(f.Resting ? "Break" : f.Running ? "In progress" : f.Fresh ? "Ready" : "Paused", 12, "Text3"));
            panel.Children.Add(head);

            double done = 1 - f.Left.TotalSeconds / f.Total.TotalSeconds;
            double size = layout == "launcher" ? 180 : 248;
            Grid ring = FocusRing.Make(size, 6, done, f.Resting);
            ring.Margin = new Thickness(0, 16, 0, 0);
            var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            TextBlock time = Ui.T(FocusRing.Clock(f.Left), layout == "launcher" ? 40 : 56, "Text");
            Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
            time.HorizontalAlignment = HorizontalAlignment.Center;
            center.Children.Add(time);
            TextBlock what = Ui.T(f.Showing, 16, "Text");
            what.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            what.HorizontalAlignment = HorizontalAlignment.Center;
            what.TextWrapping = TextWrapping.Wrap;
            what.TextAlignment = TextAlignment.Center;
            what.MaxLines = 2;
            what.TextTrimming = TextTrimming.CharacterEllipsis;
            what.MaxWidth = size - 36;
            center.Children.Add(what);
            ring.Children.Add(center);
            panel.Children.Add(ring);
            if (f.Fresh && !f.Resting) { Control pick = FocusRing.LengthPicker(f, 14); pick.Margin = new Thickness(0, 14, 0, 0); panel.Children.Add(pick); }

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) };
            buttons.Children.Add(Ui.Btn(f.Running ? "Pause" : f.Fresh ? "Start" : "Resume", "PrimaryButton", f.Toggle));
            if (!f.Fresh || f.Resting)
            {
                Button end = Ui.Btn("End session", "SecondaryButton", f.Reset);
                end.Margin = new Thickness(8, 0, 0, 0);
                buttons.Children.Add(end);
            }
            panel.Children.Add(buttons);
            TextBlock note = Ui.Wrapped(Ui.T((int)FocusClock.Work.TotalMinutes + " minutes of focus, then a " + (int)FocusClock.Rest.TotalMinutes + "-minute break. Dayline tells you when each one ends. Change the lengths here or in Settings.", 12, "Text3"));
            note.TextAlignment = TextAlignment.Center;
            note.Margin = new Thickness(0, 16, 0, 0);
            panel.Children.Add(note);
            return panel;
        }

        Control TodaysPlan(DateTime now)
        {
            var list = new StackPanel();
            List<CalEvent> blocks = state.TodayEvents.Where(e => e.BlockKey != null && e.End > now.AddHours(-1)).OrderBy(e => e.Start).ToList();
            foreach (CalEvent b in blocks)
            {
                bool live = b.Start <= now && b.End > now, past = b.End <= now;
                var row = new Grid { Margin = new Thickness(0, 0, 0, 0) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(layout == "launcher" ? 84 : 168) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(Ui.Wrapped(Ui.T(Fmt.Range(b.Start, b.End), 14, live ? "Accent" : "Text2")));
                var text = new StackPanel();
                text.Children.Add(Ui.Wrapped(Ui.T(b.Title, 14, past ? "Text3" : "Text")));
                text.Children.Add(Ui.T(FreeTimeMenu.KindLabel(b.BlockKind), 12, "Text3"));
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                Control action;
                string title = b.Title;
                bool thisOne = focus != null && focus.Label == title && (focus.Running || !focus.Fresh);
                if (thisOne) action = Ui.T(focus.Running ? "in progress" : "paused", 12, focus.Running ? "Accent" : "Text3");
                else if (past) action = Ui.T("done", 12, "Text3");
                else action = Ui.Btn("Start", "SecondaryButton", () => { if (focus != null) focus.Start(title); });
                ((Control)action).VerticalAlignment = VerticalAlignment.Top;
                ((Control)action).Margin = new Thickness(12, 0, 0, 0);
                Grid.SetColumn(action, 2);
                row.Children.Add(action);
                list.Children.Add(new Border { Padding = new Thickness(0, 10, 0, 10), Child = row });
                list.Children.Add(Hairline(new Thickness(0)));
            }
            foreach (Gap g in state.Extras.Gaps)
            {
                var row = new Grid { Margin = new Thickness(0, 8, 0, 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var when = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                when.Children.Add(Ui.Wrapped(Ui.T(Fmt.Range(g.Start, g.End), 14, "Text")));
                when.Children.Add(Ui.T("Free for " + Fmt.Span(g.Length), 12.5, "Text3"));
                row.Children.Add(when);
                Gap gap = g;
                Button plan = Ui.Btn("Plan this time", "SecondaryButton", null);
                plan.Classes.Add("Small");
                plan.Click += (o, e) => FreeTimeMenu.Open(plan, gap, state.Extras.Due.Concat(state.Tasks.Where(x => !x.Done && !x.Due.HasValue)), state.Now,
                    idea => { if (GapFilled != null) GapFilled(gap, idea); }, () => { focusQuickAdd = true; Show(Page.Today); });
                AutomationProperties.SetName(plan, "Plan the free time at " + Fmt.Time(g.Start));
                plan.VerticalAlignment = VerticalAlignment.Center;
                plan.Margin = new Thickness(12, 0, 0, 0);
                Grid.SetColumn(plan, 1);
                row.Children.Add(plan);
                list.Children.Add(row);
            }
            if (list.Children.Count == 0) list.Children.Add(Empty("No free time left today, and nothing planned."));
            else if (blocks.Count == 0) list.Children.Insert(0, Ui.Wrapped(Ui.T("Nothing planned yet. Pick a gap and Dayline suggests what fits.", 13, "Text2")));
            return list;
        }

        Control DeckList()
        {
            var list = new StackPanel();
            foreach (LyceumDeck d in state.Decks.Where(x => x.Due > 0).Concat(state.Decks.Where(x => x.Due == 0)).Take(6))
            {
                var row = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
                var line = new DockPanel();
                TextBlock due = Ui.T(d.Due > 0 ? d.Due + " due" : "none due", 14, "Text2");
                DockPanel.SetDock(due, Dock.Right);
                line.Children.Add(due);
                line.Children.Add(Ui.T(d.Course, 14, "Text"));
                row.Children.Add(line);
                if (d.Known >= 0) row.Children.Add(Bar(d.Total == 0 ? 0 : (double)d.Known / d.Total, d.Due > 0 ? "Text2" : "Text3"));
                list.Children.Add(row);
            }
            if (state.Decks.Count == 0)
            {
                foreach (DueItem r in state.Lyceum.Where(x => x.Kind == "review")) list.Children.Add(DueRow(r, state.Now));
                if (list.Children.Count == 0) list.Children.Add(Empty("No flashcards waiting. Nice."));
            }
            else if (state.Decks.Any(d => d.Known >= 0)) list.Children.Add(Ui.T("Bars show how much of each deck you know", 12, "Text3"));
            return list;
        }

        Control StudyGroup(DateTime now)
        {
            var stack = new StackPanel { Spacing = 8 };
            foreach (SharePeer p in state.Peers)
            {
                var row = new DockPanel();
                var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 6, 10, 0), VerticalAlignment = VerticalAlignment.Top };
                dot.SetResourceReference(Avalonia.Controls.Shapes.Shape.FillProperty, p.StudyingNow(now) ? "Accent" : "Rule");
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot);
                var text = new StackPanel();
                text.Children.Add(Ui.T(p.Name, 14, "Text", FontWeight.Medium));
                string status;
                if (p.StudyingNow(now)) status = "Studying" + (p.Studying.Length > 0 ? " " + p.Studying : "") + " until " + Fmt.Time(p.StudyingUntil.Value);
                else
                {
                    var next = p.StudyBlocks.Where(b => b.Item3 > now && b.Item2.Date == now.Date).OrderBy(b => b.Item2).FirstOrDefault();
                    status = next != null ? (next.Item2 <= now ? "In a study block until " + Fmt.Time(next.Item3) : "Plans to study " + Fmt.Range(next.Item2, next.Item3)) + ": " + next.Item1
                        : p.Updated > now.AddMinutes(-15) ? "Not studying right now" : "Last seen " + (p.Updated.Date == now.Date ? Fmt.Time(p.Updated) : p.Updated.ToString("MMM d", CultureInfo.CurrentCulture));
                }
                text.Children.Add(Ui.Wrapped(Ui.T(status, 12.5, p.StudyingNow(now) ? "Accent" : "Text2")));
                row.Children.Add(text);
                stack.Children.Add(row);
            }
            return stack;
        }

        // Upcoming exams; Lyceum's tests also show how ready you are and the topics to study, weakest first.
        Control ExamList(DateTime now)
        {
            var exams = new StackPanel();
            var items = state.Lyceum.Concat(state.Canvas).Where(d => d.Kind == "exam" && d.Due.HasValue && d.Due.Value >= now.Date).OrderBy(d => d.Due).ToList();
            var prepOnly = state.Prep.Where(p => !items.Any(d => d.Key == p.Key)).Select(p => new DueItem { Key = p.Key, Title = p.Name, Course = p.Course, Source = "Lyceum", Kind = "exam", Due = p.Date, DateOnly = true });
            foreach (DueItem d in items.Concat(prepOnly).OrderBy(d => d.Due))
            {
                int days = (int)(d.Due.Value.Date - now.Date).TotalDays;
                var row = new Grid { Margin = new Thickness(0, 6, 0, 6) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(Ui.T(days == 0 ? "Today" : days + (days == 1 ? " day" : " days"), 16, days <= 3 ? "Warn" : "Text", FontWeight.Medium));
                var t = new StackPanel { Spacing = 2 };
                t.Children.Add(Ui.T(d.Title, 14, "Text"));
                t.Children.Add(Ui.T(d.Course + ", " + d.Due.Value.ToString("dddd, MMM d", CultureInfo.CurrentCulture), 12, "Text3"));
                TestPrep prep = state.Prep.FirstOrDefault(p => p.Key == d.Key);
                if (prep != null)
                {
                    if (prep.Ready.HasValue)
                    {
                        var ready = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 6, 0, 2) };
                        ready.Children.Add(Meter(prep.Ready.Value / 100.0, prep.Ready.Value < 60 ? "Warn" : "Accent"));
                        TextBlock pct = Ui.T(prep.Ready.Value + "% ready", 12, "Text2");
                        pct.Margin = new Thickness(8, 0, 0, 0);
                        Grid.SetColumn(pct, 1);
                        ready.Children.Add(pct);
                        t.Children.Add(ready);
                    }
                    if (prep.Parts.Count > 0)
                    {
                        t.Children.Add(Ui.T("Study first", 12, "Text2", FontWeight.Medium));
                        foreach (PrepPart part in prep.Parts.Take(4))
                        {
                            var line = new DockPanel();
                            TextBlock score = Ui.T(part.Percent.HasValue ? part.Percent.Value + "%" : "not started", 12, part.Percent.HasValue && part.Percent.Value < 70 ? "Warn" : "Text3");
                            DockPanel.SetDock(score, Dock.Right);
                            line.Children.Add(score);
                            TextBlock label = Ui.T(part.Label, 13, "Text");
                            label.TextTrimming = TextTrimming.CharacterEllipsis;
                            line.Children.Add(label);
                            t.Children.Add(line);
                        }
                    }
                }
                if (d.Source == "Lyceum" && LyceumOpened != null)
                {
                    Button open = Ui.Btn("Study in Lyceum", "SecondaryButton", () => LyceumOpened(d.Key));
                    open.HorizontalAlignment = HorizontalAlignment.Left;
                    open.Margin = new Thickness(0, 6, 0, 0);
                    t.Children.Add(open);
                }
                else if (d.Url != null)
                {
                    string url = d.Url;
                    Button open = Ui.Btn("Open in Canvas", "SecondaryButton", () => { if (LinkOpened != null) LinkOpened(url); });
                    open.HorizontalAlignment = HorizontalAlignment.Left;
                    open.Margin = new Thickness(0, 6, 0, 0);
                    t.Children.Add(open);
                }
                Grid.SetColumn(t, 1);
                row.Children.Add(t);
                exams.Children.Add(row);
            }
            if (exams.Children.Count == 0) exams.Children.Add(Empty("No upcoming exams. Plan one in a Lyceum app's Test tab and it shows up here."));
            return exams;
        }

        static Control Meter(double fraction, string fill)
        {
            var g = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center };
            var track = new Border { CornerRadius = new CornerRadius(3) };
            track.SetResourceReference(Border.BackgroundProperty, "Hover");
            g.Children.Add(track);
            var bar = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
            bar.SetResourceReference(Border.BackgroundProperty, fill);
            g.Children.Add(bar);
            g.SizeChanged += (o, e) => bar.Width = Math.Max(0, Math.Min(1, fraction)) * e.NewSize.Width;
            return g;
        }
    }
}
