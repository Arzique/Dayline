using System;
using System.Collections.Generic;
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
    // The menu behind a free gap's + button: study blocks, to-dos and the basics.
    static class FreeTimeMenu
    {
        public static void Open(Control target, Gap gap, IEnumerable<DueItem> due, DateTime now, Action<GapIdea> pick, Action addTask)
        {
            var menu = new ContextMenu { Classes = { "Menu" }, PlacementTarget = target, Placement = PlacementMode.Bottom, MaxHeight = 520 };
            string group = null;
            foreach (GapIdea idea in FreeTime.Ideas(gap, due, now))
            {
                if (idea.Group != group)
                {
                    if (group != null) menu.Items.Add(new Separator { Classes = { "MenuLine" } });
                    group = idea.Group;
                    menu.Items.Add(Heading(group == "Study" ? "Study blocks" : group == "To-do" ? "From your to-dos" : "Something else"));
                }
                GapIdea chosen = idea;
                menu.Items.Add(Row(idea.Label, () => pick(chosen)));
            }
            if (addTask != null)
            {
                menu.Items.Add(new Separator { Classes = { "MenuLine" } });
                menu.Items.Add(Row("Add a new task…", addTask));
            }
            menu.Opened += (o, e) => Program.Trace("free-time menu opened, " + menu.Items.Count + " rows");
            menu.Closed += (o, e) => Program.Trace("free-time menu closed");
            menu.Open(target);
        }

        static MenuItem Heading(string text)
        {
            var item = new MenuItem { Header = Ui.T(text, 11.5, "Text3", FontWeight.SemiBold), Classes = { "MenuRow" }, IsEnabled = false, Focusable = false };
            return item;
        }

        static MenuItem Row(string text, Action click)
        {
            var item = new MenuItem { Header = Ui.T(text, 13, "Text"), Classes = { "MenuRow" } };
            item.Click += (o, e) => click();
            return item;
        }

        public static string KindLabel(string kind)
        {
            switch (kind)
            {
                case "study": return "Study block";
                case "review": return "Review";
                case "focus": return "Focus";
                case "task": return "To-do";
                case "meal": return "Meal";
                case "exercise": return "Workout";
                case "break": return "Break";
            }
            return "Planned";
        }
    }
}
