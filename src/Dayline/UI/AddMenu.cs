using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dayline
{
    // The Add button on To-do and Habits. By default it opens a menu of ready-made starting points (each opens the
    // form already filled in) plus "Type it in"; Settings > Adding can make it go straight to typing instead, with
    // the menu one click away.
    sealed partial class AppWindow
    {
        bool todoTyping, habitTyping;

        bool AddTypesFirst { get { return Opt("add.style", "menu") == "type"; } }

        // "+ Add task ⌄": typing first or the menu first, depending on the setting.
        Control AddButton(string text, Action typeIt, Action<Control> openMenu)
        {
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            label.Children.Add(Icons.Make(Icons.Add, 13, "OnPrimary"));
            label.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            if (!AddTypesFirst) label.Children.Add(Icons.Make(Icons.ChevronDown, 11, "OnPrimary"));
            var b = new Button { Content = label, Classes = { "PrimaryButton" }, Padding = new Thickness(14, 8, 14, 8), HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(b, text);
            b.Click += (s, e) => { if (AddTypesFirst) typeIt(); else openMenu(b); };
            return b;
        }

        static ContextMenu AddMenuShell(Control target)
        {
            return new ContextMenu { Classes = { "Menu" }, PlacementTarget = target, Placement = PlacementMode.BottomEdgeAlignedLeft, MaxHeight = 560 };
        }

        // A row with a name and a quiet line saying what it sets up.
        static MenuItem AddRow(string name, string hint, Action click)
        {
            var text = new StackPanel { Spacing = 1, Margin = new Thickness(0, 2, 0, 2) };
            text.Children.Add(Ui.T(name, 13.5, "Text"));
            if (hint != null) text.Children.Add(Ui.T(hint, 11.5, "Text3"));
            var item = new MenuItem { Header = text, Classes = { "MenuRow" }, MinWidth = 280 };
            AutomationProperties.SetName(item, name);
            item.Click += (o, e) => click();
            return item;
        }

        static MenuItem AddHeading(string text)
        {
            return new MenuItem { Header = Ui.T(text, 11.5, "Text3", FontWeight.SemiBold), Classes = { "MenuRow" }, IsEnabled = false, Focusable = false };
        }

        // ---------------------------------------------------------------- to-do

        string ListOr(string wanted, string fallback)
        {
            string hit = state.Lists.FirstOrDefault(l => string.Equals(l, wanted, StringComparison.OrdinalIgnoreCase));
            return hit ?? fallback;
        }

        void OpenTaskMenu(Control target)
        {
            DateTime now = state.Now;
            string here = todoList == TaskList.Inbox ? "" : todoList;
            var menu = AddMenuShell(target);
            menu.Items.Add(AddHeading("Start from"));
            menu.Items.Add(AddRow("Task", "A blank form with every option", () => OpenTaskForm(new DueItem { Course = here }, true)));
            menu.Items.Add(AddRow("Task with a deadline", "Due tomorrow; change the day and time", () =>
                OpenTaskForm(new DueItem { Course = here, Due = now.Date.AddDays(1), DateOnly = true }, true)));
            menu.Items.Add(AddRow("Repeating chore", "Like trash day or laundry, every week", () =>
                OpenTaskForm(new DueItem { Course = ListOr("Home", here), Due = now.Date, DateOnly = true, Repeat = "weekly", Minutes = 15 }, true)));
            menu.Items.Add(AddRow("Errand", "Something to pick up or drop off, with a place", () =>
                OpenTaskForm(new DueItem { Course = ListOr("Errands", here), Minutes = 30 }, true)));
            string groceries = state.Lists.FirstOrDefault(l => string.Equals(l, "Groceries", StringComparison.OrdinalIgnoreCase));
            menu.Items.Add(AddRow("Grocery items", "Type or paste several at once", () =>
            {
                if (groceries != null) { todoTyping = false; focusListAdd = groceries; Rebuild(); }
                else OpenTaskForm(new DueItem { Course = "Groceries" }, true);
            }));
            menu.Items.Add(AddRow("Reminder that won't let go", "Pings every 10 minutes from its time until it's ticked", () =>
            {
                DateTime at = now.Date.AddHours(now.Hour + 1);
                OpenTaskForm(new DueItem { Course = here, Due = at, DateOnly = false, Nag = true }, true);
            }));
            menu.Items.Add(AddRow("Waiting on someone", "A reply, a refund, a package", () =>
                OpenTaskForm(new DueItem { Course = ListOr("Waiting on", here), Due = now.Date.AddDays(3), DateOnly = true }, true)));
            menu.Items.Add(new Separator { Classes = { "MenuLine" } });
            menu.Items.Add(AddRow("Type it in", "Write it the way you'd say it: Call mom Fri 3pm", () => { taskForm = null; todoTyping = true; focusQuickAdd = true; Rebuild(); }));
            if (PhotoText.Available) menu.Items.Add(AddRow("From a photo", "Reads a picture of a list into tasks", () => PickPhoto(null)));
            menu.Items.Add(AddRow("New list", "Start another list next to To-do and Home", () => { taskForm = null; todoTyping = true; naming = true; Rebuild(); }));
            menu.Open(target);
        }

        // ---------------------------------------------------------------- habits

        static Habit Preset(string name, string about, string kind, int target, string unit, string part, int perWeek = 0, int every = 1, DayOfWeek[] days = null)
        {
            var h = new Habit { Name = name, Description = about, Kind = kind, Target = target, Unit = unit, Part = part, PerWeek = perWeek, EveryDays = every };
            if (days != null) foreach (DayOfWeek d in days) h.Days.Add(d);
            return h;
        }

        static readonly DayOfWeek[] Weekdays = { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };

        void OpenHabitMenu(Control target)
        {
            var menu = AddMenuShell(target);
            menu.Items.Add(AddHeading("Start from"));
            var presets = new[]
            {
                Tuple.Create("Drink water", "8 glasses a day", Preset("Water", "", "count", 8, "glasses", "any")),
                Tuple.Create("Work out", "3 times a week, any days", Preset("Workout", "", "check", 1, "", "any", 3)),
                Tuple.Create("Read", "20 minutes in the evening", Preset("Read", "", "timer", 20, "", "evening")),
                Tuple.Create("Bible reading", "Every morning", Preset("Bible reading", "", "check", 1, "", "morning")),
                Tuple.Create("Study", "An hour on weekdays", Preset("Study", "", "timer", 60, "", "any", 0, 1, Weekdays)),
                Tuple.Create("Walk", "30 minutes a day", Preset("Walk", "", "timer", 30, "", "any")),
                Tuple.Create("Stretch", "Every other day", Preset("Stretch", "", "check", 1, "", "any", 0, 2)),
                Tuple.Create("Lights out on time", "Checked off each night", Preset("Lights out by 11", "", "check", 1, "", "evening")),
                Tuple.Create("Days without something", "Counts the days since you last did it", Preset("", "", "since", 1, "", "any")),
            };
            foreach (var p in presets)
            {
                Habit h = p.Item3;
                menu.Items.Add(AddRow(p.Item1, p.Item2, () => { habitTyping = false; OpenHabitForm(h, true); }));
            }
            menu.Items.Add(new Separator { Classes = { "MenuLine" } });
            menu.Items.Add(AddRow("Custom habit", "A blank form with every option", () => { habitTyping = false; OpenHabitForm(new Habit(), true); }));
            menu.Items.Add(AddRow("Type it in", "Write it the way you'd say it: Gym 3x a week", () => { habitForm = null; habitTyping = true; Rebuild(); }));
            menu.Open(target);
        }

        public void PreviewTyping() { todoTyping = true; habitTyping = true; Rebuild(); }

        // A close button for the typing panels.
        Button ClosePanel(Action close, string name)
        {
            Button x = Ui.Btn("", "IconButton", close);
            x.Content = Icons.Make(Icons.Close, 12, "Text3");
            AutomationProperties.SetName(x, name);
            ToolTip.SetTip(x, "Close");
            return x;
        }
    }
}
