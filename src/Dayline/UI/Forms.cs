using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dayline
{
    // Small fill-in forms for habits and tasks, for when typing a sentence isn't how you want to add one.
    // Each form edits a copy and hands it back on Save, so Cancel leaves everything as it was.
    static class Forms
    {
        public static Control Habit(Habit source, bool isNew, Action<Habit> save, Action cancel)
        {
            var h = new Habit
            {
                Key = source.Key, Name = source.Name, Description = source.Description, Kind = source.Kind,
                Target = source.Target, Unit = source.Unit, PerWeek = source.PerWeek, EveryDays = source.EveryDays, Part = source.Part,
            };
            h.Days.UnionWith(source.Days);
            var stack = new StackPanel { Spacing = 12 };

            TextBox name = Field(h.Name, "Name, like Gym or Water");
            name.TextChanged += (s, e) => h.Name = name.Text ?? "";
            stack.Children.Add(Labeled("Name", name));
            TextBox about = Field(h.Description, "Optional: why, or what counts");
            about.AcceptsReturn = true;
            about.TextWrapping = TextWrapping.Wrap;
            about.MinHeight = 56;
            about.TextChanged += (s, e) => h.Description = about.Text ?? "";
            stack.Children.Add(Labeled("Description", about));

            // What kind of habit, and the amount that goes with it.
            var amountRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            var target = Stepper(h.Target, 1, 999, v => h.Target = v);
            TextBox unit = Field(h.Unit, "glasses");
            unit.Width = 140;
            unit.TextChanged += (s, e) => h.Unit = (unit.Text ?? "").Trim();
            TextBlock unitLabel = Ui.T("minutes a day", 13, "Text2");
            unitLabel.VerticalAlignment = VerticalAlignment.Center;
            amountRow.Children.Add(target);
            amountRow.Children.Add(unit);
            amountRow.Children.Add(unitLabel);
            Control amount = Labeled("Amount each day", amountRow);
            var oftenHost = new ContentControl();
            Action syncKind = () =>
            {
                amount.IsVisible = h.Kind == "count" || h.Kind == "timer";
                unit.IsVisible = h.Kind == "count";
                unitLabel.IsVisible = h.Kind == "timer";
                oftenHost.IsVisible = h.Kind != "since";
            };
            stack.Children.Add(Labeled("Kind", Segments(new[]
            {
                Tuple.Create("check", "Check off"), Tuple.Create("count", "Count"), Tuple.Create("timer", "Minutes"), Tuple.Create("since", "Days since"),
            }, h.Kind, v => { h.Kind = v; if (v == "check" || v == "since") h.Target = 1; else if (h.Target < 2) { h.Target = v == "timer" ? 20 : 8; target.Value = h.Target; } syncKind(); })));
            stack.Children.Add(amount);

            // How often, and when in the day.
            string often = h.PerWeek > 0 ? "week" : h.Days.Count > 0 ? "days" : h.EveryDays == 2 ? "other" : h.EveryDays > 2 ? "every" : "daily";
            // Certain days: a toggle per weekday, Monday first.
            var dayRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 8, 0, 0) };
            var picked = new HashSet<DayOfWeek>(h.Days.Count > 0 ? h.Days : new[] { DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday });
            foreach (DayOfWeek d in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
            {
                DayOfWeek day = d;
                var chip = new ToggleButton { Content = CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(d), IsChecked = picked.Contains(d), Classes = { "DayChip" } };
                AutomationProperties.SetName(chip, CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(d));
                chip.IsCheckedChanged += (s, e) =>
                {
                    if (chip.IsChecked == true) picked.Add(day); else picked.Remove(day);
                    if (often == "days") { h.Days.Clear(); h.Days.UnionWith(picked); }
                };
                dayRow.Children.Add(chip);
            }
            var timesRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
            var perWeek = Stepper(Math.Max(1, h.PerWeek > 0 ? h.PerWeek : 3), 1, 6, v => { if (h.PerWeek > 0) h.PerWeek = v; });
            var everyN = Stepper(Math.Max(3, h.EveryDays), 3, 30, v => { if (h.PerWeek == 0 && h.EveryDays > 2) h.EveryDays = v; });
            TextBlock timesLabel = Ui.T("", 13, "Text2");
            timesLabel.VerticalAlignment = VerticalAlignment.Center;
            timesRow.Children.Add(perWeek);
            timesRow.Children.Add(everyN);
            timesRow.Children.Add(timesLabel);
            Action syncOften = () =>
            {
                h.PerWeek = often == "week" ? (int)perWeek.Value : 0;
                h.EveryDays = often == "other" ? 2 : often == "every" ? (int)everyN.Value : 1;
                h.Days.Clear();
                if (often == "days") h.Days.UnionWith(picked);
                dayRow.IsVisible = often == "days";
                timesRow.IsVisible = often == "week" || often == "every";
                perWeek.IsVisible = often == "week";
                everyN.IsVisible = often == "every";
                timesLabel.Text = often == "week" ? "times a week, any days" : "days apart";
            };
            var oftenStack = new StackPanel();
            oftenStack.Children.Add(Segments(new[]
            {
                Tuple.Create("daily", "Every day"), Tuple.Create("days", "Certain days"), Tuple.Create("week", "Times a week"),
                Tuple.Create("other", "Every other day"), Tuple.Create("every", "Every few days"),
            }, often, v => { often = v; syncOften(); }));
            oftenStack.Children.Add(dayRow);
            oftenStack.Children.Add(timesRow);
            var partStack = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            partStack.Children.Add(Labeled("Time of day", Segments(new[]
            {
                Tuple.Create("any", "Any time"), Tuple.Create("morning", "Morning"), Tuple.Create("afternoon", "Afternoon"), Tuple.Create("evening", "Evening"),
            }, h.Part, v => h.Part = v)));
            var oftenAll = new StackPanel();
            oftenAll.Children.Add(Labeled("How often", oftenStack));
            oftenAll.Children.Add(partStack);
            oftenHost.Content = oftenAll;
            stack.Children.Add(oftenHost);
            syncKind();
            syncOften();

            stack.Children.Add(Actions(isNew ? "Add habit" : "Save", () =>
            {
                if (h.Name.Trim().Length == 0) { name.Focus(); return; }
                if (often == "days" && h.Days.Count == 0) { dayRow.Focus(); return; }
                h.Name = h.Name.Trim();
                h.Description = h.Description.Replace("\r", "").Trim();
                if (h.Kind == "check" || h.Kind == "since") { h.Target = 1; h.Unit = ""; }
                if (h.Kind == "timer") h.Unit = "";
                save(h);
            }, cancel));
            name.Loaded += (s, e) => name.Focus();
            return Card(stack, cancel);
        }

        public static Control Task(DueItem source, List<string> lists, bool isNew, DateTime now, Action<DueItem> save, Action cancel)
        {
            var t = new DueItem
            {
                Key = source.Key, Title = source.Title, Details = source.Details, Course = source.Course, Due = source.Due, DateOnly = source.DateOnly,
                Start = source.Start, Minutes = source.Minutes, Priority = source.Priority, Place = source.Place, Repeat = source.Repeat, Source = "Dayline",
                Nag = source.Nag,
            };
            var stack = new StackPanel { Spacing = 12 };

            TextBox title = Field(t.Title, "What needs doing");
            title.TextChanged += (s, e) => t.Title = title.Text ?? "";
            stack.Children.Add(Labeled("Task", title));
            TextBox details = Field(t.Details, "Optional notes, links, steps");
            details.AcceptsReturn = true;
            details.TextWrapping = TextWrapping.Wrap;
            details.MinHeight = 56;
            details.TextChanged += (s, e) => t.Details = details.Text ?? "";
            stack.Children.Add(Labeled("Details", details));

            // The list it lives on.
            var listBox = new ComboBox { MinWidth = 180 };
            var names = lists.Distinct().ToList();
            string current = t.Course.Length > 0 ? t.Course : "To-do";
            if (!names.Contains(current)) names.Add(current);
            foreach (string l in names) listBox.Items.Add(l);
            listBox.SelectedItem = current;
            listBox.SelectionChanged += (s, e) => { string v = listBox.SelectedItem as string; t.Course = v == null || v == "To-do" ? "" : v; };
            AutomationProperties.SetName(listBox, "List");

            // Due: a day, and optionally a time.
            var dueDay = new CalendarDatePicker { SelectedDate = t.Due.HasValue ? t.Due.Value.Date : (DateTime?)null, Watermark = "No date", MinWidth = 150 };
            AutomationProperties.SetName(dueDay, "Due date");
            var dueTime = new TimePicker { ClockIdentifier = Desktop.IsMac || CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains("t") ? "12HourClock" : "24HourClock", MinuteIncrement = 5 };
            if (t.Due.HasValue && !t.DateOnly) dueTime.SelectedTime = t.Due.Value.TimeOfDay;
            AutomationProperties.SetName(dueTime, "Due time");
            Button clearTime = Ui.Btn("No time", "RowButton", () => dueTime.SelectedTime = null);
            Action syncDue = () =>
            {
                DateTime? d = dueDay.SelectedDate;
                dueTime.IsEnabled = d.HasValue;
                clearTime.IsVisible = d.HasValue && dueTime.SelectedTime.HasValue;
                if (!d.HasValue) { t.Due = null; t.DateOnly = false; return; }
                TimeSpan? at = dueTime.SelectedTime;
                t.Due = d.Value.Date + (at ?? TimeSpan.Zero);
                t.DateOnly = !at.HasValue;
            };
            dueDay.SelectedDateChanged += (s, e) => syncDue();
            dueTime.SelectedTimeChanged += (s, e) => syncDue();
            var dueRow = new WrapPanel();
            dueRow.Children.Add(Spaced(dueDay));
            dueRow.Children.Add(Spaced(dueTime));
            dueRow.Children.Add(clearTime);
            clearTime.VerticalAlignment = VerticalAlignment.Center;
            // One-click days, so most deadlines never need the calendar.
            var quick = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 4, 0, 0) };
            int toSaturday = ((int)DayOfWeek.Saturday - (int)now.DayOfWeek + 7) % 7;
            int toMonday = ((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7;
            foreach (var q in new[] { Tuple.Create("Today", 0), Tuple.Create("Tomorrow", 1), Tuple.Create("This weekend", toSaturday), Tuple.Create("Next week", toMonday == 0 ? 7 : toMonday) })
            {
                int days = q.Item2;
                Button b = Ui.Btn(q.Item1, "SecondaryButton", () => dueDay.SelectedDate = now.Date.AddDays(days));
                b.Classes.Add("Small");
                quick.Children.Add(b);
            }
            var dueBox = new StackPanel();
            dueBox.Children.Add(dueRow);
            dueBox.Children.Add(quick);
            syncDue();

            var startDay = new CalendarDatePicker { SelectedDate = t.Start, Watermark = "Any day", MinWidth = 150 };
            AutomationProperties.SetName(startDay, "Start on");
            startDay.SelectedDateChanged += (s, e) => t.Start = startDay.SelectedDate.HasValue ? startDay.SelectedDate.Value.Date : (DateTime?)null;

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowSpacing = 10, ColumnSpacing = 16 };
            int row = 0;
            Action<string, Control> add = (label, c) =>
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock l = Ui.T(label, 13, "Text2");
                l.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetRow(l, row);
                Grid.SetRow(c, row);
                Grid.SetColumn(c, 1);
                grid.Children.Add(l);
                grid.Children.Add(c);
                row++;
            };
            add("List", listBox);
            add("Due", dueBox);
            add("Start on", startDay);
            add("Takes", Stepper(t.Minutes, 0, 600, v => t.Minutes = v, 5, "min"));
            add("Priority", Segments(new[] { Tuple.Create("1", "High"), Tuple.Create("0", "Normal"), Tuple.Create("3", "Low") },
                t.Priority.ToString(CultureInfo.InvariantCulture), v => t.Priority = int.Parse(v, CultureInfo.InvariantCulture)));
            add("Repeats", Segments(new[] { Tuple.Create("", "Never"), Tuple.Create("daily", "Daily"), Tuple.Create("weekdays", "Weekdays"), Tuple.Create("weekly", "Weekly"),
                Tuple.Create("days:14", "Every 2 weeks"), Tuple.Create("monthly", "Monthly"), Tuple.Create("yearly", "Yearly") },
                t.Repeat, v => t.Repeat = v));
            var nag = new CheckBox { Content = Ui.T("Keep reminding me every 10 minutes until it's done", 13, "Text"), IsChecked = t.Nag };
            nag.IsCheckedChanged += (s, e) => t.Nag = nag.IsChecked == true;
            add("Reminder", nag);
            TextBox place = Field(t.Place, "Optional, like walmart");
            place.MaxWidth = 260;
            place.HorizontalAlignment = HorizontalAlignment.Left;
            place.TextChanged += (s, e) => t.Place = place.Text ?? "";
            add("Place", place);
            stack.Children.Add(grid);

            stack.Children.Add(Actions(isNew ? "Add task" : "Save", () =>
            {
                if (t.Title.Trim().Length == 0) { title.Focus(); return; }
                if (t.Repeat.Length > 0 && !t.Due.HasValue) { t.Due = now.Date; t.DateOnly = true; }
                save(t);
            }, cancel));
            title.Loaded += (s, e) => title.Focus();
            return Card(stack, cancel);
        }

        // Parts shared by both forms.

        static TextBox Field(string text, string hint)
        {
            var box = new TextBox { Classes = { "Field" }, FontSize = 14, Text = text ?? "", Watermark = hint };
            box.SetResourceReference(TemplatedControl.FontFamilyProperty, "BodyFont");
            AutomationProperties.SetName(box, hint);
            return box;
        }

        static Control Labeled(string label, Control c)
        {
            var s = new StackPanel { Spacing = 5 };
            s.Children.Add(Ui.T(label, 12.5, "Text2", FontWeight.Medium));
            s.Children.Add(c);
            return s;
        }

        static Control Spaced(Control c) { c.Margin = new Thickness(0, 0, 8, 4); return c; }

        static NumericUpDown Stepper(int value, int min, int max, Action<int> changed, int step = 1, string suffix = null)
        {
            var n = new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, value)), Increment = step, FormatString = "0", Width = 130, HorizontalAlignment = HorizontalAlignment.Left };
            if (suffix != null) n.FormatString = "0 '" + suffix + "'";
            n.ValueChanged += (s, e) => { if (n.Value.HasValue) changed((int)n.Value.Value); };
            return n;
        }

        static Control Segments(Tuple<string, string>[] options, string current, Action<string> picked)
        {
            var row = new WrapPanel();
            string group = "form" + Guid.NewGuid().ToString("N");
            foreach (var o in options)
            {
                string id = o.Item1;
                var r = new RadioButton { Content = o.Item2, GroupName = group, IsChecked = id == current, Classes = { "Segment" }, MinWidth = 72 };
                r.IsCheckedChanged += (s, e) => { if (r.IsChecked == true) picked(id); };
                row.Children.Add(r);
            }
            var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(2), Child = row, HorizontalAlignment = HorizontalAlignment.Left };
            box.SetResourceReference(Border.BackgroundProperty, "Hover");
            return box;
        }

        static Control Actions(string saveText, Action save, Action cancel)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 0) };
            row.Children.Add(Ui.Btn(saveText, "PrimaryButton", save));
            row.Children.Add(Ui.Btn("Cancel", "SecondaryButton", cancel));
            return row;
        }

        static Control Card(Control content, Action cancel)
        {
            // The forms sit inside a page section, which already draws the card.
            var card = new Border { Child = content, Padding = new Thickness(0, 2, 0, 0) };
            card.KeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; cancel(); } };
            return card;
        }
    }
}
