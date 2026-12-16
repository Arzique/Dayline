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
    // Ctrl+K: one box that finds any task, deadline, event, page or setting, and runs a few commands.
    sealed partial class AppWindow
    {
        sealed class Hit
        {
            public string Title, Detail, Group;
            public Action Run;
            public int Score;
        }

        Popup commandBar;

        void OpenCommandBar()
        {
            if (commandBar != null && commandBar.IsOpen) return;
            var field = new TextBox { Classes = { "Field" }, FontSize = 16 };
            field.SetResourceReference(TemplatedControl.FontFamilyProperty, "BodyFont");
            AutomationProperties.SetName(field, "Search Dayline");
            var hint = Ui.T("Find a task, class or page, or type a command…", 16, "Text3");
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(12, 9, 0, 0);
            var top = new Grid();
            top.Children.Add(field);
            top.Children.Add(hint);
            var results = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var scroll = new ScrollViewer { Content = results, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var stack = new StackPanel();
            stack.Children.Add(top);
            stack.Children.Add(scroll);
            var card = new Border { Width = 620, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Padding = new Thickness(14), Child = stack, Margin = new Thickness(20) };
            card.SetResourceReference(Border.BackgroundProperty, "MenuBg");
            card.SetResourceReference(Border.BorderBrushProperty, "Line");
            card.Effect = new DropShadowDirectionEffect { BlurRadius = 24, ShadowDepth = 4, Direction = 270, Opacity = 0.3, Color = Colors.Black };
            card.SetResourceReference(Border.BackgroundProperty, "MenuBg");
            commandBar = new Popup { Child = card, PlacementTarget = this, Placement = PlacementMode.Center, IsLightDismissEnabled = true };
            commandBar.VerticalOffset = -120;

            List<Hit> shown = new List<Hit>();
            int selected = 0;
            Action draw = null;
            Action<Hit> run = h => { commandBar.IsOpen = false; h.Run(); };
            draw = () =>
            {
                hint.IsVisible = field.Text.Length == 0;
                shown = Search(field.Text.Trim());
                results.Children.Clear();
                if (selected >= shown.Count) selected = 0;
                string group = null;
                for (int i = 0; i < shown.Count; i++)
                {
                    Hit h = shown[i];
                    if (h.Group != group)
                    {
                        group = h.Group;
                        TextBlock g = Ui.T(group, 12, "Text3", FontWeight.Medium);
                        g.Margin = new Thickness(10, i == 0 ? 0 : 8, 0, 2);
                        results.Children.Add(g);
                    }
                    var row = new DockPanel();
                    if (!string.IsNullOrEmpty(h.Detail))
                    {
                        TextBlock d = Ui.T(h.Detail, 12.5, "Text3");
                        d.VerticalAlignment = VerticalAlignment.Center;
                        DockPanel.SetDock(d, Dock.Right);
                        row.Children.Add(d);
                    }
                    TextBlock t = Ui.T(h.Title, 14, "Text");
                    t.TextTrimming = TextTrimming.CharacterEllipsis;
                    row.Children.Add(t);
                    Hit it = h;
                    var b = new Button { Content = row, Classes = { "RowButton" }, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 5, 10, 5), Focusable = false };
                    if (i == selected) b.SetResourceReference(TemplatedControl.BackgroundProperty, "Hover");
                    AutomationProperties.SetName(b, h.Title);
                    b.Click += (o, e) => run(it);
                    results.Children.Add(b);
                }
                if (shown.Count == 0) results.Children.Add(Ui.T("Nothing matches. Press Enter to add it as a task.", 13, "Text3"));
            };
            field.TextChanged += (o, e) => { selected = 0; draw(); };
            field.KeyDown += (o, e) =>
            {
                if (e.Key == Key.Down) { selected = Math.Min(selected + 1, Math.Max(0, shown.Count - 1)); draw(); e.Handled = true; }
                else if (e.Key == Key.Up) { selected = Math.Max(0, selected - 1); draw(); e.Handled = true; }
                else if (e.Key == Key.Escape) { commandBar.IsOpen = false; e.Handled = true; }
                else if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    if (shown.Count > 0) run(shown[selected]);
                    else if (field.Text.Trim().Length > 0) { string text = field.Text.Trim(); commandBar.IsOpen = false; if (TaskAdded != null) TaskAdded(text); }
                }
            };
            commandBar.Opened += (o, e) => { field.Focus(); Keyboard.Focus(field); };
            draw();
            commandBar.IsOpen = true;
            Program.Trace("command bar opened");
        }

        List<Hit> Search(string q)
        {
            DateTime now = state.Now;
            var hits = new List<Hit>();
            string lower = q.ToLowerInvariant();
            Func<string, int> score = text =>
            {
                if (q.Length == 0) return 1;
                string t = (text ?? "").ToLowerInvariant();
                if (t.StartsWith(lower, StringComparison.Ordinal)) return 100;
                if (t.Contains(" " + lower)) return 60;
                if (t.Contains(lower)) return 40;
                // every word of the query somewhere in the text
                return lower.Split(' ').All(w => t.Contains(w)) ? 20 : 0;
            };

            // Commands first when they match.
            var commands = new List<Tuple<string, Action>>
            {
                Tuple.Create("Start a focus session", (Action)(() => { Show(Page.Study); if (focus != null && !focus.Running) focus.Toggle(); })),
                Tuple.Create("Add a habit", (Action)(() => Show(Page.Habits))),
                Tuple.Create("Sync now", (Action)(() => { if (SyncClicked != null) SyncClicked(); })),
                Tuple.Create("Add tasks from a photo", (Action)(() => { Show(Page.Todo); PickPhoto(null); })),
                Tuple.Create("Next week", (Action)(() => { weekOffset = 1; Show(Page.Week); })),
                Tuple.Create("This week", (Action)(() => { weekOffset = 0; Show(Page.Week); })),
            };
            foreach (Skin s in Skin.All.Concat(Skin.More))
            {
                string id = s.Id.ToString();
                commands.Add(Tuple.Create("Theme: " + s.Name, (Action)(() => { if (SkinPicked != null) SkinPicked(id); })));
            }
            commands.Add(Tuple.Create("Light mode", (Action)(() => { if (ModePicked != null) ModePicked("light"); })));
            commands.Add(Tuple.Create("Dark mode", (Action)(() => { if (ModePicked != null) ModePicked("dark"); })));
            if (q.Length > 0)
                foreach (var c in commands)
                {
                    int sc = score(c.Item1);
                    if (sc > 0) hits.Add(new Hit { Title = c.Item1, Group = "Commands", Run = c.Item2, Score = sc + 5 });
                }

            // Pages.
            foreach (Page p in new[] { Page.Today, Page.Week, Page.Todo, Page.Due, Page.Courses, Page.Study, Page.Habits, Page.Review, Page.Widgets, Page.Settings })
            {
                Page go = p;
                string name = PageName(p);
                int sc = score(name);
                if (sc > 0) hits.Add(new Hit { Title = "Go to " + name, Group = "Pages", Run = () => Show(go), Score = q.Length == 0 ? 0 : sc });
            }

            if (q.Length > 0)
            {
                // Tasks and deadlines.
                var items = state.Tasks.Where(t => !t.Done).Concat(state.Month).GroupBy(i => i.Key).Select(g => g.First());
                foreach (DueItem i in items)
                {
                    int sc = Math.Max(score(i.Title), score(i.Course) / 2);
                    if (sc == 0) continue;
                    DueItem it = i;
                    string when = DueList.When(i, now);
                    hits.Add(new Hit
                    {
                        Title = i.Title, Detail = string.Join(" · ", new[] { i.Source == "Dayline" ? i.List : i.Course, when }.Where(x => !string.IsNullOrEmpty(x))),
                        Group = i.Source == "Dayline" ? "To-do" : "Due", Score = sc,
                        Run = () => { if (it.Url != null && it.Source != "Dayline") { if (LinkOpened != null) LinkOpened(it.Url); } else { todoList = it.List; Show(it.Source == "Dayline" ? Page.Todo : Page.Due); } }
                    });
                }
                // Events in the next two weeks.
                if (state.Events != null)
                    foreach (CalEvent e in state.Events(now.Date, now.Date.AddDays(14)).Where(x => x.BlockKey == null).GroupBy(x => x.Title).Select(g => g.First()))
                    {
                        int sc = Math.Max(score(e.Title), score(e.Location) / 2);
                        if (sc == 0) continue;
                        CalEvent ev = e;
                        hits.Add(new Hit
                        {
                            Title = e.Title, Detail = e.Start.ToString("ddd MMM d", CultureInfo.CurrentCulture) + (e.AllDay ? "" : ", " + Fmt.Time(e.Start)),
                            Group = "Calendar", Score = sc - 1,
                            Run = () => { weekOffset = (int)Math.Floor((Week.StartOf(ev.Start) - Week.StartOf(now)).TotalDays / 7); Show(Page.Week); }
                        });
                    }
                // Habits.
                foreach (Habit h in state.Habits)
                {
                    int sc = score(h.Name);
                    if (sc > 0) hits.Add(new Hit { Title = h.Name, Detail = h.Progress(now), Group = "Habits", Score = sc - 2, Run = () => Show(Page.Habits) });
                }
                if (hits.Count == 0 || !hits.Any(h => h.Score >= 100))
                {
                    DueItem guess = Dayline.QuickAdd.Parse(q, now);
                    string text = q;
                    hits.Add(new Hit { Title = "Add “" + guess.Title + "”", Detail = guess.Due.HasValue ? DueList.When(guess, now) : "", Group = "Add", Score = 1, Run = () => { if (TaskAdded != null) TaskAdded(text); } });
                }
            }
            string[] order = { "Commands", "To-do", "Due", "Calendar", "Habits", "Pages", "Add" };
            var best = hits.OrderByDescending(h => h.Score).Take(14).ToList();
            return best.OrderBy(h => Array.IndexOf(order, h.Group)).ThenByDescending(h => h.Score).ToList();
        }
    }
}
