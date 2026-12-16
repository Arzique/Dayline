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
    // The Review page: what got done, personal bests, the year in squares and the term so far.
    sealed partial class AppWindow
    {
        Control ReviewPage()
        {
            DateTime now = state.Now;
            TaskList book = state.Book;
            DateTime weekStart = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
            List<DoneEntry> today = Review.DoneBetween(book, now.Date, now.Date.AddDays(1));
            List<DoneEntry> week = Review.DoneBetween(book, weekStart, now.Date.AddDays(1));
            StackPanel body;
            StackPanel outer = PageShell("Review", today.Count == 0 ? "Nothing ticked off yet today." : today.Count + " done today, " + week.Count + " this week.", out body);

            var cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition());
            if (layout != "launcher")
            {
                cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                cols.ColumnDefinitions.Add(new ColumnDefinition());
            }

            var left = new StackPanel();
            left.Children.Add(Section("One good thing today", JournalBox(book, now), "One line a day. It's saved to the day, and the last two weeks show below it."));
            var done = new StackPanel();
            if (week.Count == 0) done.Children.Add(Ui.Wrapped(Ui.T("Tick something off and it shows up here, so a busy day looks like progress.", 13.5, "Text2")));
            foreach (var day in week.GroupBy(d => d.At.Date).OrderByDescending(g => g.Key))
            {
                TextBlock h = Ui.T(day.Key == now.Date ? "Today" : day.Key.ToString("dddd", CultureInfo.CurrentCulture), 13, "Text3", FontWeight.Medium);
                h.Margin = new Thickness(0, done.Children.Count == 0 ? 0 : 10, 0, 2);
                done.Children.Add(h);
                foreach (DoneEntry d in day)
                {
                    var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                    TextBlock time = Ui.T(Fmt.Time(d.At), 12.5, "Text3");
                    DockPanel.SetDock(time, Dock.Right);
                    row.Children.Add(time);
                    var text = new StackPanel();
                    text.Children.Add(Ui.Wrapped(Ui.T(d.Title, 14, "Text")));
                    string meta = string.Join(" · ", new[] { d.Course, d.Source == "Dayline" ? "" : d.Source, d.Late ? "late" : "" }.Where(x => x.Length > 0));
                    if (meta.Length > 0) text.Children.Add(Ui.T(meta, 12, "Text3"));
                    row.Children.Add(text);
                    done.Children.Add(row);
                }
            }
            left.Children.Add(Section("Done this week", done));

            var bests = new StackPanel();
            List<string> list = Review.Bests(book, now);
            if (list.Count == 0) bests.Children.Add(Ui.Wrapped(Ui.T("Your bests show up once there's some history: most done in a day, most focus, longest streaks.", 13.5, "Text2")));
            foreach (string b in list)
            {
                TextBlock t = Ui.Wrapped(Ui.T(b, 14, "Text"));
                t.Margin = new Thickness(0, 3, 0, 3);
                bests.Children.Add(t);
            }
            left.Children.Add(Section("Personal bests", bests));
            cols.Children.Add(left);

            var right = new StackPanel();
            var term = Review.Term(now);
            var recap = new Grid();
            recap.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Auto) });
            recap.ColumnDefinitions.Add(new ColumnDefinition());
            int r = 0;
            foreach (var row in Review.Recap(book, now))
            {
                recap.RowDefinitions.Add(new RowDefinition());
                TextBlock k = Ui.T(row.Item1, 13.5, "Text2");
                k.Margin = new Thickness(0, 4, 16, 4);
                Grid.SetRow(k, r);
                recap.Children.Add(k);
                TextBlock v = Ui.Wrapped(Ui.T(row.Item2, 14, "Text", FontWeight.Medium));
                v.Margin = new Thickness(0, 4, 0, 4);
                Grid.SetRow(v, r);
                Grid.SetColumn(v, 1);
                recap.Children.Add(v);
                r++;
            }
            bool over = now >= term.Item3.AddDays(-14);
            right.Children.Add(Section(term.Item1 + (over ? " recap" : " so far"), recap, over ? "The term in numbers." : "Fills in as the term goes. The full recap is ready in the last two weeks."));

            right.Children.Add(Section("This year", YearSquares(book, now), "Each square is a day, stronger for more finished tasks and habits."));

            var onTime = new StackPanel();
            List<Tuple<string, int, int>> rates = Review.OnTime(book, term.Item2);
            if (rates.Count == 0) onTime.Children.Add(Ui.Wrapped(Ui.T("Tick off Canvas work in Dayline and the on-time share for each course shows here.", 13.5, "Text2")));
            foreach (var c in rates)
            {
                var line = new DockPanel { Margin = new Thickness(0, 4, 0, 2) };
                TextBlock pct = Ui.T(c.Item2 + " of " + c.Item3 + " on time", 13, "Text2");
                DockPanel.SetDock(pct, Dock.Right);
                line.Children.Add(pct);
                line.Children.Add(Ui.T(c.Item1, 14, "Text"));
                onTime.Children.Add(line);
                onTime.Children.Add(Bar((double)c.Item2 / Math.Max(1, c.Item3), "Text2"));
            }
            right.Children.Add(Section("On time by course", onTime));

            if (layout == "launcher") { left.Children.Add(right); }
            else { Grid.SetColumn(right, 2); cols.Children.Add(right); }
            body.Children.Add(cols);
            return outer;
        }

        Control JournalBox(TaskList book, DateTime now)
        {
            var stack = new StackPanel();
            string key = "journal:" + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var field = new TextBox { Classes = { "Field" }, FontSize = 14, Text = book.Get(key), Watermark = "One good thing about today" };
            field.SetResourceReference(TemplatedControl.FontFamilyProperty, "BodyFont");
            AutomationProperties.SetName(field, "One good thing today");
            Action save = () => { string text = field.Text.Trim(); if (text != book.Get(key)) Change(null, t => t.Set(key, text)); };
            field.LostFocus += (s, e) => save();
            field.KeyDown += (s, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; save(); Rebuild(); } };
            stack.Children.Add(field);
            foreach (var kv in book.Meta.Where(m => m.Key.StartsWith("journal:", StringComparison.Ordinal) && m.Value.Length > 0 && m.Key != key).OrderByDescending(m => m.Key).Take(14))
            {
                DateTime d;
                if (!DateTime.TryParseExact(kv.Key.Substring(8), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) continue;
                var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                TextBlock when = Ui.T(d.ToString("ddd MMM d", CultureInfo.CurrentCulture), 12.5, "Text3");
                when.Width = 96;
                row.Children.Add(when);
                row.Children.Add(Ui.Wrapped(Ui.T(kv.Value, 13.5, "Text")));
                stack.Children.Add(row);
            }
            return stack;
        }

        // A GitHub-style grid: 53 columns of weeks, Monday at the top.
        static Control YearSquares(TaskList book, DateTime now)
        {
            Dictionary<DateTime, int> counts = Review.Year(book, now);
            int max = Math.Max(1, counts.Count == 0 ? 1 : counts.Values.Max());
            DateTime end = now.Date;
            DateTime start = end.AddDays(-(((int)end.DayOfWeek + 6) % 7)).AddDays(-52 * 7);
            var grid = new UniformGrid { Rows = 7, Columns = 53, HorizontalAlignment = HorizontalAlignment.Left };
            for (int row = 0; row < 7; row++)
                for (int col = 0; col < 53; col++)
                {
                    DateTime d = start.AddDays(col * 7 + row);
                    var cell = new Border { Width = 7, Height = 7, Margin = new Thickness(1), CornerRadius = new CornerRadius(1.5) };
                    int n;
                    counts.TryGetValue(d, out n);
                    if (d > end) cell.Background = Brushes.Transparent;
                    else if (n == 0) cell.SetResourceReference(Border.BackgroundProperty, "Hover");
                    else
                    {
                        cell.SetResourceReference(Border.BackgroundProperty, "Text");
                        cell.Opacity = 0.25 + 0.75 * Math.Min(1.0, (double)n / max);
                    }
                    ToolTip.SetTip(cell, d.ToString("ddd, MMM d", CultureInfo.CurrentCulture) + ": " + n + " done");
                    grid.Children.Add(cell);
                }
            return new Viewbox { Child = grid, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left };
        }
    }
}
