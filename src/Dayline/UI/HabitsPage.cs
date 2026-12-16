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
    // The Habits page: daily, weekly and counted habits, timed ones, and days-since counters.
    sealed partial class AppWindow
    {
        string habitDraft = "";
        Habit habitForm;                       // the habit open in the fill-in form, null when it's closed
        bool habitFormNew;
        string timingKey;                      // a timed habit that's running
        DateTime timingSince;
        string notingKey;                      // a habit whose note for today is being typed
        DispatcherTimer habitClock;

        Control HabitsPage()
        {
            DateTime now = state.Now;
            List<Habit> habits = state.Habits;
            int open = habits.Count(h => h.DueToday(now));
            string sub = habits.Count == 0 ? "Track what you want to keep doing, or a habit you're breaking."
                : open == 0 ? "Everything's done for today." : open + (open == 1 ? " habit" : " habits") + " left today.";
            StackPanel body;
            StackPanel outer = PageShell("Habits", sub, out body);

            if (habitForm == null || habitFormNew)
            {
                Control addButton = AddButton("Add a habit", () => { habitForm = null; habitTyping = true; Rebuild(); }, OpenHabitMenu);
                addButton.Margin = new Thickness(0, 0, 0, 16);
                body.Children.Add(addButton);
            }
            if (habitForm != null) body.Children.Add(Section(habitFormNew ? "New habit" : "Edit habit", HabitAdd()));
            else if (habitTyping)
            {
                Border typing = Section("Type a habit", HabitAdd(), "Write it the way you'd say it: “Gym 3x a week”, “8 glasses of water”, “Read 20 min every evening”, “Study 60 min weekdays”, or “Energy drink since” to count days since.");
                var head = (Panel)typing.Child;
                Button close = ClosePanel(() => { habitTyping = false; Rebuild(); }, "Close the typing box");
                close.HorizontalAlignment = HorizontalAlignment.Right;
                close.VerticalAlignment = VerticalAlignment.Top;
                close.Margin = new Thickness(0, -4, -6, 0);
                var layered = new Grid();
                typing.Child = layered;
                layered.Children.Add(head);
                layered.Children.Add(close);
                body.Children.Add(typing);
            }

            foreach (var group in new[] { Tuple.Create("morning", "Morning"), Tuple.Create("afternoon", "Afternoon"), Tuple.Create("evening", "Evening"), Tuple.Create("any", "Any time") })
            {
                List<Habit> inGroup = habits.Where(h => h.Kind != "since" && h.Part == group.Item1).ToList();
                if (inGroup.Count == 0) continue;
                var list = new StackPanel();
                foreach (Habit h in inGroup) list.Children.Add(HabitRow(h, now));
                body.Children.Add(Section(group.Item2, list));
            }
            body.Children.Add(Section("Routines", RoutineList(now), "Steps done in order, each with a time. Start one and a small card walks you through it and says when you'll be done. Write it like “Morning: shower 10, breakfast 15, pack bag 5”."));

            List<Habit> since = habits.Where(h => h.Kind == "since").ToList();
            if (since.Count > 0)
            {
                var list = new StackPanel();
                foreach (Habit h in since) list.Children.Add(HabitRow(h, now));
                body.Children.Add(Section("Days since", list, "Reset when you slip. Your longest run is kept."));
            }
            return outer;
        }

        // For the preview images: the page with its form open.
        public void PreviewForm(DateTime now)
        {
            if (page == Page.Today)
            {
                CalEvent first = state.TodayEvents.FirstOrDefault(x => !x.AllDay && x.BlockKey == null);
                if (first != null) openEvents.Add(first.Key);
                Rebuild();
            }
            else if (page == Page.Courses) { managingCourses = true; Rebuild(); }
            else if (page == Page.Habits) OpenHabitForm(new Habit { Name = "Water", Description = "A glass with each meal and one between", Kind = "count", Target = 8, Unit = "glasses" }, true);
            else OpenTaskForm(new DueItem { Title = "Lab report", Details = "Graphs from Tuesday's run", Course = "School", Due = now.Date.AddDays(2).AddHours(17), Minutes = 90, Priority = 1 }, true);
        }

        void OpenHabitForm(Habit h, bool isNew) { habitForm = h; habitFormNew = isNew; scrollTopNext = true; Rebuild(); }

        Control HabitAdd()
        {
            if (habitForm != null)
                return Forms.Habit(habitForm, habitFormNew, saved =>
                {
                    bool isNew = habitFormNew;
                    habitForm = null;
                    if (isNew) { habitDraft = ""; habitTyping = false; Change(null, t => t.Habits.Add(saved)); }
                    else Change(null, t =>
                    {
                        Habit x = t.Habits.FirstOrDefault(y => y.Key == saved.Key);
                        if (x == null) return;
                        x.Name = saved.Name; x.Description = saved.Description; x.Kind = saved.Kind; x.Target = saved.Target;
                        x.Unit = saved.Unit; x.PerWeek = saved.PerWeek; x.EveryDays = saved.EveryDays; x.Part = saved.Part;
                        x.Days.Clear(); x.Days.UnionWith(saved.Days);
                    });
                    Rebuild();
                }, () => { habitForm = null; Rebuild(); });
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var field = new TextBox { Classes = { "Field" }, FontSize = 14, Text = habitDraft, Watermark = "Gym 3 times a week, or Water 8 glasses daily" };
            field.SetResourceReference(TemplatedControl.FontFamilyProperty, "BodyFont");
            AutomationProperties.SetName(field, "New habit");
            var preview = Ui.Wrapped(Ui.T("", 12, "Text3"));
            preview.Margin = new Thickness(0, 6, 0, 0);
            Action show = () =>
            {
                habitDraft = field.Text;
                preview.IsVisible = (field.Text ?? "").Trim().Length > 0;
                if (!preview.IsVisible) { preview.Text = ""; return; }
                Habit h = Habit.Parse(field.Text, state.Now);
                string what = h.Kind == "count" ? h.Target + (h.Unit.Length > 0 ? " " + h.Unit : " times") + " a day"
                    : h.Kind == "timer" ? h.Target + " min a day" : h.Kind == "since" ? "counts days since" : h.Schedule();
                if (h.Kind == "count" || h.Kind == "timer") what += h.PerWeek > 0 ? ", " + h.Schedule() : h.Part != "any" ? ", " + h.Part : "";
                preview.Text = "“" + h.Name + "”, " + what.Substring(0, 1).ToLowerInvariant() + what.Substring(1);
            };
            Action add = () =>
            {
                string text = field.Text.Trim();
                if (text.Length == 0) return;
                habitDraft = "";
                Habit h = Habit.Parse(text, state.Now);
                Change(null, t => t.Habits.Add(h));
                Rebuild();
            };
            field.TextChanged += (s, e) => show();
            field.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; add(); } };
            Button plus = Ui.Btn("Add", "PrimaryButton", add);
            plus.Margin = new Thickness(8, 0, 0, 0);
            AutomationProperties.SetName(plus, "Add habit");
            Grid.SetColumn(plus, 1);
            grid.Children.Add(field);
            grid.Children.Add(plus);
            var stack = new StackPanel();
            stack.Children.Add(grid);
            stack.Children.Add(preview);
            Button form = Ui.Btn("Use a form instead", "RowButton", () => { habitTyping = false; OpenHabitForm(field.Text.Trim().Length > 0 ? Habit.Parse(field.Text, state.Now) : new Habit(), true); });
            form.SetResourceReference(TemplatedControl.ForegroundProperty, "Accent");
            form.HorizontalAlignment = HorizontalAlignment.Left;
            form.Margin = new Thickness(-6, 4, 0, 0);
            var links = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            links.Children.Add(form);
            Button others = Ui.Btn("Start from a common habit", "RowButton", null);
            others.SetResourceReference(TemplatedControl.ForegroundProperty, "Accent");
            others.Margin = new Thickness(0, 4, 0, 0);
            others.Click += (o, e) => OpenHabitMenu(others);
            links.Children.Add(others);
            stack.Children.Add(links);
            show();
            return stack;
        }

        Control HabitRow(Habit h, DateTime now)
        {
            var row = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Ui.Wrapped(Ui.T(h.Name, 14.5, h.Met(now) ? "Text2" : "Text")));
            if (h.Description.Length > 0) text.Children.Add(Ui.Wrapped(Ui.T(h.Description, 12.5, "Text2"), 2, 17));
            var parts = new List<string> { h.Kind == "since" ? "Best " + h.BestStreak(now) + " days" : h.Schedule(), h.Progress(now) };
            string streak = h.Kind == "since" ? "" : h.StreakText(now);
            if (streak.Length > 0) parts.Add(streak);
            text.Children.Add(Ui.T(string.Join(" · ", parts.Where(p => p.Length > 0)), 12, "Text3"));
            string note;
            if (h.Notes.TryGetValue(now.Date, out note)) text.Children.Add(Ui.Wrapped(Ui.T("Note: " + note, 12, "Text2")));
            if (notingKey == h.Key) text.Children.Add(NoteField(h, now));
            row.Children.Add(text);

            if (h.Kind != "since")
            {
                Control week = WeekDots(h, now);
                week.Margin = new Thickness(12, 0, 12, 0);
                Grid.SetColumn(week, 1);
                row.Children.Add(week);
            }

            Control control = HabitControl(h, now);
            Grid.SetColumn(control, 2);
            row.Children.Add(control);

            Button more = Ui.Btn("", "IconButton", null);
            ToolTip.SetTip(more, "More");
            AutomationProperties.SetName(more, "Options for " + h.Name);
            more.VerticalAlignment = VerticalAlignment.Center;
            more.Margin = new Thickness(4, 0, 0, 0);
            more.Click += (s, e) =>
            {
                var menu = new ContextMenu { Classes = { "Menu" }, PlacementTarget = more, Placement = PlacementMode.Bottom };
                Func<string, Action, string, MenuItem> item = (label, act, brush) =>
                {
                    var mi = new MenuItem { Header = Ui.T(label, 13, brush), Classes = { "MenuRow" } };
                    AutomationProperties.SetName(mi, label);
                    mi.Click += (o, a) => act();
                    return mi;
                };
                if (h.Kind != "since")
                    menu.Items.Add(h.Rested(now)
                        ? item("Undo rest day", () => Change(null, t => Find(t, h).Rest.Remove(now.Date)), "Text")
                        : item("Rest day today (keeps the streak)", () => Change(null, t => { Habit x = Find(t, h); x.Log.Remove(now.Date); x.Rest.Add(now.Date); }), "Text"));
                menu.Items.Add(item("Edit habit", () => OpenHabitForm(h, false), "Text"));
                menu.Items.Add(item(h.Notes.ContainsKey(now.Date) ? "Edit today's note" : "Add a note for today", () => { notingKey = h.Key; Rebuild(); }, "Text"));
                if (h.Kind != "since" && h.On(now) > 0) menu.Items.Add(item("Clear today", () => Change(null, t => Find(t, h).Log.Remove(now.Date)), "Text"));
                menu.Items.Add(new Separator { Classes = { "MenuLine" } });
                menu.Items.Add(item("Delete habit", () => Change("Deleted " + Quote(h.Name), t => t.Habits.RemoveAll(x => x.Key == h.Key)), "Warn"));
                menu.Open(more);
            };
            Grid.SetColumn(more, 3);
            row.Children.Add(more);
            return row;
        }

        string routineDraft = "";

        Control RoutineList(DateTime now)
        {
            var stack = new StackPanel();
            foreach (Routine r in state.Book.Routines)
            {
                Routine it = r;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                Button start = Ui.Btn("Start", "SecondaryButton", () => RoutineWindow.Run(it, done => Program.Trace("routine finished " + done.Name)));
                AutomationProperties.SetName(start, "Start " + r.Name);
                Button remove = Ui.Btn("", "IconButton", () => Change("Deleted the " + Quote(it.Name) + " routine", t => t.Routines.RemoveAll(x => x.Key == it.Key)));
                ToolTip.SetTip(remove, "Delete routine");
                AutomationProperties.SetName(remove, "Delete " + r.Name);
                remove.Margin = new Thickness(4, 0, 0, 0);
                buttons.Children.Add(start);
                buttons.Children.Add(remove);
                DockPanel.SetDock(buttons, Dock.Right);
                row.Children.Add(buttons);
                var text = new StackPanel();
                text.Children.Add(Ui.T(r.Name, 14.5, "Text"));
                text.Children.Add(Ui.Wrapped(Ui.T(DueList.Length(r.Total) + " · " + string.Join(", ", r.Steps.Select(s => s.Item1 + " " + s.Item2)), 12, "Text3")));
                row.Children.Add(text);
                stack.Children.Add(row);
            }
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var field = new TextBox { Classes = { "Field" }, FontSize = 14, Text = routineDraft };
            field.SetResourceReference(TemplatedControl.FontFamilyProperty, "BodyFont");
            AutomationProperties.SetName(field, "New routine");
            Action add = () =>
            {
                Routine r = Routine.Parse(field.Text);
                if (r.Steps.Count == 0) return;
                routineDraft = "";
                Change(null, t => t.Routines.Add(r));
                Rebuild();
            };
            field.TextChanged += (s, e) => routineDraft = field.Text;
            field.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; add(); } };
            Button plus = Ui.Btn("Add", "SecondaryButton", add);
            plus.Margin = new Thickness(8, 0, 0, 0);
            AutomationProperties.SetName(plus, "Add routine");
            Grid.SetColumn(plus, 1);
            grid.Children.Add(field);
            grid.Children.Add(plus);
            stack.Children.Add(grid);
            return stack;
        }

        static Habit Find(TaskList t, Habit h) { return t.Habits.FirstOrDefault(x => x.Key == h.Key) ?? h; }

        // The control that logs today: a check, − / +, a timer, or a reset.
        Control HabitControl(Habit h, DateTime now)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (h.Kind == "since")
            {
                TextBlock days = Ui.T(h.StreakAt(now).ToString(CultureInfo.CurrentCulture), 22, "Text", FontWeight.Medium);
                days.Margin = new Thickness(0, 0, 12, 0);
                days.VerticalAlignment = VerticalAlignment.Center;
                panel.Children.Add(days);
                Button reset = Ui.Btn("Reset", "SecondaryButton", () => Change("Reset " + Quote(h.Name), t => Find(t, h).Reset(now)));
                AutomationProperties.SetName(reset, "Reset " + h.Name);
                panel.Children.Add(reset);
                return panel;
            }
            if (h.Kind == "count")
            {
                Button minus = Ui.Btn("−", "SecondaryButton", () => Change(null, t => Find(t, h).Add(now, -1)));
                minus.MinWidth = 36;
                AutomationProperties.SetName(minus, "One less " + h.Name);
                Button plus = Ui.Btn("+1", h.Met(now) ? "SecondaryButton" : "PrimaryButton", () => Change(null, t => Find(t, h).Add(now, 1)));
                plus.MinWidth = 44;
                plus.Margin = new Thickness(6, 0, 0, 0);
                AutomationProperties.SetName(plus, "One more " + h.Name);
                panel.Children.Add(minus);
                panel.Children.Add(plus);
                return panel;
            }
            if (h.Kind == "timer")
            {
                bool running = timingKey == h.Key;
                if (running)
                {
                    TextBlock clock = Ui.T(Elapsed(), 14, "Accent", FontWeight.Medium);
                    clock.VerticalAlignment = VerticalAlignment.Center;
                    clock.Margin = new Thickness(0, 0, 10, 0);
                    panel.Children.Add(clock);
                    if (habitClock == null)
                    {
                        habitClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                        habitClock.Tick += (s, e) => { if (timingKey == null) habitClock.Stop(); else if (page == Page.Habits) Rebuild(); };
                    }
                    habitClock.Start();
                }
                Button go = Ui.Btn(running ? "Stop" : "Start", running ? "PrimaryButton" : "SecondaryButton", () =>
                {
                    if (timingKey == h.Key)
                    {
                        int minutes = Math.Max(1, (int)Math.Round((DateTime.Now - timingSince).TotalMinutes));
                        timingKey = null;
                        Change(null, t => Find(t, h).Add(now, minutes));
                    }
                    else { timingKey = h.Key; timingSince = DateTime.Now; }
                    Rebuild();
                });
                AutomationProperties.SetName(go, (running ? "Stop " : "Start ") + h.Name);
                Button five = Ui.Btn("+5 min", "SecondaryButton", () => Change(null, t => Find(t, h).Add(now, 5)));
                five.Margin = new Thickness(6, 0, 0, 0);
                AutomationProperties.SetName(five, "Add 5 minutes of " + h.Name);
                panel.Children.Add(go);
                panel.Children.Add(five);
                return panel;
            }
            var check = new CheckBox { IsChecked = h.Met(now), Content = Ui.T(h.Met(now) ? "Done" : "Done today", 13, "Text2"), VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(check, h.Name + " done today");
            check.Click += (s, e) => Change(null, t => { Habit x = Find(t, h); x.Log.Remove(now.Date); if (check.IsChecked == true) x.Add(now, x.Target); });
            panel.Children.Add(check);
            return panel;
        }

        string Elapsed()
        {
            TimeSpan t = DateTime.Now - timingSince;
            return ((int)t.TotalMinutes).ToString("00", CultureInfo.InvariantCulture) + ":" + t.Seconds.ToString("00", CultureInfo.InvariantCulture);
        }

        // Monday to Sunday: filled when met, ringed when partly done, a dash for a rest day.
        static Control WeekDots(Habit h, DateTime now)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DateTime start = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
            for (int i = 0; i < 7; i++)
            {
                DateTime d = start.AddDays(i);
                var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(2, 0, 2, 0), BorderThickness = new Thickness(1) };
                if (h.Met(d)) { dot.SetResourceReference(Border.BackgroundProperty, "Text2"); dot.SetResourceReference(Border.BorderBrushProperty, "Text2"); }
                else if (h.Rested(d)) { dot.Height = 2; dot.CornerRadius = new CornerRadius(1); dot.SetResourceReference(Border.BackgroundProperty, "Text3"); dot.BorderThickness = new Thickness(0); }
                else { dot.SetResourceReference(Border.BorderBrushProperty, d > now.Date ? "Line" : "Text3"); dot.Background = Brushes.Transparent; }
                if (d == now.Date) dot.Margin = new Thickness(2, 0, 2, 0);
                ToolTip.SetTip(dot, d.ToString("ddd, MMM d", CultureInfo.CurrentCulture) + (h.Met(d) ? ": done" : h.Rested(d) ? ": rest day" : h.On(d) > 0 ? ": " + h.On(d) + " of " + h.Target : ""));
                row.Children.Add(dot);
            }
            return row;
        }

        Control NoteField(Habit h, DateTime now)
        {
            string old;
            h.Notes.TryGetValue(now.Date, out old);
            var field = new TextBox { Classes = { "Field" }, FontSize = 13, Text = old ?? "", Margin = new Thickness(0, 6, 0, 0) };
            field.SetResourceReference(TemplatedControl.FontFamilyProperty, "BodyFont");
            AutomationProperties.SetName(field, "Note for " + h.Name);
            field.Loaded += (s, e) => field.Focus();
            bool closed = false;
            Action save = () =>
            {
                if (closed) return;
                closed = true;
                notingKey = null;
                string text = field.Text.Trim();
                Change(null, t => { Habit x = Find(t, h); if (text.Length == 0) x.Notes.Remove(now.Date); else x.Notes[now.Date] = text; });
                Rebuild();
            };
            field.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { e.Handled = true; save(); }
                else if (e.Key == Key.Escape) { e.Handled = true; closed = true; notingKey = null; Rebuild(); }
            };
            field.LostFocus += (s, e) => Dispatcher.UIThread.Post((save));
            return field;
        }
    }
}
