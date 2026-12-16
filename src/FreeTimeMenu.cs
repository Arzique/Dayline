using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Dayline
{
    // The menu behind a free gap's + button: study blocks, to-dos and the basics.
    static class FreeTimeMenu
    {
        public static void Open(UIElement target, Gap gap, IEnumerable<DueItem> due, DateTime now, Action<GapIdea> pick, Action addTask)
        {
            var menu = new ContextMenu { Style = Ui.S("Menu"), PlacementTarget = target, Placement = PlacementMode.Bottom, MaxHeight = 520 };
            string group = null;
            foreach (GapIdea idea in FreeTime.Ideas(gap, due, now))
            {
                if (idea.Group != group)
                {
                    if (group != null) menu.Items.Add(new Separator { Style = Ui.S("MenuLine") });
                    group = idea.Group;
                    menu.Items.Add(Heading(group == "Study" ? "Study blocks" : group == "To-do" ? "From your to-dos" : "Something else"));
                }
                GapIdea chosen = idea;
                menu.Items.Add(Row(idea.Label, () => pick(chosen)));
            }
            if (addTask != null)
            {
                menu.Items.Add(new Separator { Style = Ui.S("MenuLine") });
                menu.Items.Add(Row("Add a new task…", addTask));
            }
            menu.Opened += (o, e) => Program.Trace("free-time menu opened, " + menu.Items.Count + " rows");
            menu.Closed += (o, e) => Program.Trace("free-time menu closed");
            menu.IsOpen = true;
        }

        static MenuItem Heading(string text)
        {
            var item = new MenuItem { Header = Ui.T(text, 11.5, "Text3", FontWeights.SemiBold), Style = Ui.S("MenuRow"), IsEnabled = false, Focusable = false };
            return item;
        }

        static MenuItem Row(string text, Action click)
        {
            var item = new MenuItem { Header = Ui.T(text, 13, "Text"), Style = Ui.S("MenuRow") };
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
