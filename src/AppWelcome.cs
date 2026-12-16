using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Dayline
{
    // First run: connect calendars, Canvas and Lyceum, pick a theme, put widgets on the desktop.
    // Also the Today page for the desk board and the tray launcher layouts.
    sealed partial class AppWindow
    {
        int welcomeStep = 1;
        public int WelcomeStep { set { welcomeStep = value; if (page == Page.Welcome) BuildChrome(); } }
        string welcomeError = "";
        bool connecting;

        static readonly string[] Steps = { "Welcome", "Connect your school day", "Pick a widget theme", "Put it on your desktop" };

        UIElement WelcomeChrome()
        {
            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            root.ColumnDefinitions.Add(new ColumnDefinition());
            var rail = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(32, 40, 32, 40) };
            rail.SetResourceReference(Border.BorderBrushProperty, "Line");
            var steps = new StackPanel();
            TextBlock brand = Ui.T("Dayline", 18, "Text", FontWeights.Medium);
            brand.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            brand.Margin = new Thickness(0, 0, 0, 40);
            steps.Children.Add(brand);
            for (int i = 1; i <= Steps.Length; i++)
            {
                bool done = i < welcomeStep, on = i == welcomeStep;
                var row = new Grid { Margin = new Thickness(0, 0, 0, 20) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                var dot = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(on ? 2 : 1), VerticalAlignment = VerticalAlignment.Top };
                dot.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : done ? "Text" : "Line");
                if (done) dot.SetResourceReference(Border.BackgroundProperty, "Text");
                TextBlock mark = Ui.T(done ? "" : i.ToString(CultureInfo.InvariantCulture), done ? 10 : 12, done ? "Panel" : on ? "Accent" : "Text2");
                if (done) mark.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
                mark.HorizontalAlignment = HorizontalAlignment.Center;
                mark.VerticalAlignment = VerticalAlignment.Center;
                dot.Child = mark;
                row.Children.Add(dot);
                var text = new StackPanel();
                text.Children.Add(Ui.T(Steps[i - 1], 14, on ? "Text" : "Text2", on ? FontWeights.Medium : FontWeights.Normal));
                if (i == 2 && on) text.Children.Add(Ui.Wrapped(Ui.T("Calendar, classes and study decks", 13, "Text2")));
                Grid.SetColumn(text, 2);
                row.Children.Add(text);
                steps.Children.Add(row);
            }
            rail.Child = steps;
            root.Children.Add(rail);
            ScrollViewer scroll = Scroller();
            Grid.SetColumn(scroll, 1);
            root.Children.Add(scroll);
            return root;
        }

        void GoStep(int step)
        {
            welcomeStep = step;
            welcomeError = "";
            BuildChrome();
            Rebuild();
        }

        UIElement WelcomePage()
        {
            var outer = new Grid { Margin = new Thickness(64, 56, 64, 40) };
            outer.ColumnDefinitions.Add(new ColumnDefinition());
            if (welcomeStep == 2)
            {
                outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
                outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
            }
            var main = new StackPanel { MaxWidth = welcomeStep == 3 ? 900 : 640, HorizontalAlignment = HorizontalAlignment.Left };
            outer.Children.Add(main);
            Action<string, string> heading = (title, sub) =>
            {
                TextBlock h = Ui.Wrapped(Ui.T(title, 32, "Text", FontWeights.Medium));
                h.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
                main.Children.Add(h);
                TextBlock s = Ui.Wrapped(Ui.T(sub, 15, "Text2"));
                s.Margin = new Thickness(0, 8, 0, 24);
                s.MaxWidth = 520;
                s.HorizontalAlignment = HorizontalAlignment.Left;
                main.Children.Add(s);
            };

            if (welcomeStep == 1)
            {
                heading("Your day, on your desktop", "Dayline puts your classes, deadlines and study time in one place: a widget that shows what's next and when to leave, and this app for planning the week.");
                main.Children.Add(Footer("Get started", () => GoStep(2), null));
            }
            else if (welcomeStep == 2)
            {
                heading("Connect your school day", "Dayline reads your classes, assignments and study decks so it can tell you what's next and when to leave. It never posts or changes anything.");
                main.Children.Add(GoogleRow());
                main.Children.Add(CanvasRow());
                main.Children.Add(LyceumRow());
                if (welcomeError.Length > 0)
                {
                    TextBlock err = Ui.Wrapped(Ui.T(welcomeError, 13, "Warn"));
                    err.Margin = new Thickness(0, 4, 0, 0);
                    main.Children.Add(err);
                }
                main.Children.Add(Footer("Continue", () => GoStep(3), () => GoStep(3)));
                UIElement preview = FoundSoFar();
                Grid.SetColumn(preview, 2);
                outer.Children.Add(preview);
            }
            else if (welcomeStep == 3)
            {
                heading("Pick a widget theme", "You can change it any time in Settings. The theme dresses the widget and this app.");
                var themes = new UniformGrid { Columns = 4 };
                foreach (Skin s in Skin.All.Concat(Skin.More))
                {
                    Skin skin = s;
                    bool on = string.Equals(state.Skin, s.Id.ToString(), StringComparison.OrdinalIgnoreCase);
                    var card = new StackPanel();
                    card.Children.Add(Swatch(s));
                    TextBlock name = Ui.T(s.Name, 14, "Text", FontWeights.Medium);
                    name.Margin = new Thickness(0, 8, 0, 0);
                    card.Children.Add(name);
                    var pick = new RadioButton { Content = card, GroupName = "skin", IsChecked = on, Style = Ui.S("CardChoice"), Margin = new Thickness(0, 0, 12, 12) };
                    AutomationProperties.SetName(pick, s.Name + " theme");
                    pick.Checked += (o, e) => { if (SkinPicked != null) SkinPicked(skin.Id.ToString()); };
                    themes.Children.Add(pick);
                }
                main.Children.Add(themes);
                main.Children.Add(Footer("Continue", () => GoStep(4), null, () => GoStep(2)));
            }
            else
            {
                heading("Put it on your desktop", "Pick the widgets to pin. They sit under your other windows, and Ctrl+Alt+D brings the calendar to the front.");
                var list = new StackPanel();
                foreach (string w in WidgetKinds.All) list.Children.Add(WidgetToggleRow(w, true));
                main.Children.Add(Card(list, new Thickness(20, 12, 20, 12)));
                TextBlock lay = Label("App layout");
                lay.Margin = new Thickness(0, 24, 0, 8);
                main.Children.Add(lay);
                main.Children.Add(LayoutChoices());
                main.Children.Add(Footer("Done", () => { if (WelcomeFinished != null) WelcomeFinished(); }, null, () => GoStep(3)));
            }
            return outer;
        }

        UIElement Footer(string next, Action go, Action skip, Action back = null)
        {
            var row = new DockPanel { Margin = new Thickness(0, 24, 0, 0), LastChildFill = false };
            Button primary = Ui.Btn(next, "PrimaryButton", go);
            primary.Padding = new Thickness(24, 10, 24, 10);
            DockPanel.SetDock(primary, Dock.Right);
            row.Children.Add(primary);
            if (back != null)
            {
                Button b = Ui.Btn("Back", "SecondaryButton", back);
                b.Margin = new Thickness(0, 0, 8, 0);
                DockPanel.SetDock(b, Dock.Right);
                row.Children.Add(b);
            }
            if (skip != null)
            {
                var link = new TextBlock();
                var h = new Hyperlink(new Run("Skip for now"));
                h.Click += (s, e) => skip();
                link.Inlines.Add(h);
                link.FontSize = 14;
                link.VerticalAlignment = VerticalAlignment.Center;
                link.SetResourceReference(TextBlock.ForegroundProperty, "Text2");
                row.Children.Add(link);
            }
            return row;
        }

        Border AccountRow(string glyph, string title, string sub, UIElement right, UIElement below, bool focusRing)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var icon = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(8) };
            icon.SetResourceReference(Border.BackgroundProperty, "Hover");
            TextBlock i = Ui.T(glyph, 18, "Text2");
            i.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            i.HorizontalAlignment = HorizontalAlignment.Center;
            i.VerticalAlignment = VerticalAlignment.Center;
            icon.Child = i;
            g.Children.Add(icon);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Ui.T(title, 15, "Text", FontWeights.Medium));
            text.Children.Add(Ui.Wrapped(Ui.T(sub, 13, "Text2")));
            Grid.SetColumn(text, 2);
            g.Children.Add(text);
            if (right is StackPanel)
            {
                // A "Connected" line sits under the description so the description keeps its width.
                ((FrameworkElement)right).Margin = new Thickness(0, 6, 0, 0);
                text.Children.Add(right);
            }
            else if (right != null)
            {
                ((FrameworkElement)right).VerticalAlignment = VerticalAlignment.Center;
                ((FrameworkElement)right).Margin = new Thickness(16, 0, 0, 0);
                Grid.SetColumn(right, 3);
                g.Children.Add(right);
            }
            if (below != null)
            {
                ((FrameworkElement)below).Margin = new Thickness(0, 12, 0, 0);
                Grid.SetRow(below, 1);
                Grid.SetColumn(below, 2);
                Grid.SetColumnSpan(below, 2);
                g.Children.Add(below);
            }
            var box = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(20, 16, 20, 16), Margin = new Thickness(0, 0, 0, 12), Child = g };
            box.SetResourceReference(Border.BackgroundProperty, "Surface");
            box.SetResourceReference(Border.BorderBrushProperty, focusRing ? "Text3" : "Line");
            return box;
        }

        static UIElement Connected(string text)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            TextBlock tick = Ui.T("", 12, "Text");
            tick.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            tick.VerticalAlignment = VerticalAlignment.Center;
            tick.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(tick);
            row.Children.Add(Ui.T(text, 13, "Text"));
            return row;
        }

        // A labelled field with a button beside it.
        UIElement FieldWithButton(string label, Control field, string button, Action click)
        {
            var stack = new StackPanel();
            stack.Children.Add(Ui.T(label, 12, "Text2"));
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            if (button != null)
            {
                Button b = Ui.Btn(button, "PrimaryButton", click);
                b.Margin = new Thickness(8, 0, 0, 0);
                b.IsEnabled = !connecting;
                DockPanel.SetDock(b, Dock.Right);
                row.Children.Add(b);
            }
            field.Style = Ui.S(field is PasswordBox ? "SecretField" : "Field");
            AutomationProperties.SetName(field, label);
            row.Children.Add(field);
            stack.Children.Add(row);
            return stack;
        }

        UIElement GoogleRow()
        {
            var link = new TextBox { FontSize = 14 };
            Action add = async () =>
            {
                if (CalendarLinkAdded == null || link.Text.Trim().Length == 0) return;
                connecting = true;
                welcomeError = "";
                string error = await CalendarLinkAdded(link.Text.Trim());
                connecting = false;
                welcomeError = error ?? "";
                Rebuild();
            };
            link.KeyDown += (s, e) => { if (e.Key == Key.Enter) add(); };
            var below = new StackPanel();
            below.Children.Add(FieldWithButton(state.CalendarCount > 0 ? "Add another calendar" : "Your calendar's secret address in iCal format", link, connecting ? "Checking…" : "Add", add));
            var help = new TextBlock { Margin = new Thickness(0, 6, 0, 0), FontSize = 12 };
            var h = new Hyperlink(new Run("Where to find it in Google Calendar"));
            h.Click += (s, e) => { if (GoogleHelp != null) GoogleHelp(); };
            help.Inlines.Add(h);
            below.Children.Add(help);
            UIElement status = state.CalendarCount > 0 ? Connected("Connected, " + state.CalendarCount + (state.CalendarCount == 1 ? " calendar" : " calendars")) : null;
            return AccountRow("", "Google Calendar", "Classes, events and everything else on your calendar", status, below, state.CalendarCount == 0);
        }

        UIElement CanvasRow()
        {
            if (state.CanvasConnected)
                return AccountRow("", "Canvas", "Courses, assignments and due dates", Connected("Connected, " + state.Courses.Count + (state.Courses.Count == 1 ? " course" : " courses")), null, false);
            var site = new TextBox { FontSize = 14 };
            var token = new PasswordBox { FontSize = 14 };
            Action go = async () =>
            {
                if (CanvasConnect == null) return;
                connecting = true;
                string error = await CanvasConnect(site.Text.Trim(), token.Password.Trim());
                connecting = false;
                welcomeError = error ?? "";
                Rebuild();
            };
            var below = new StackPanel();
            below.Children.Add(FieldWithButton("Your school's Canvas address", site, null, null));
            TextBlock hint = Ui.T("yourschool.instructure.com", 14, "Text3");
            var gap = new Border { Height = 8 };
            below.Children.Add(gap);
            below.Children.Add(FieldWithButton("Access token: in Canvas, open Account, Settings, then New access token", token, connecting ? "Checking…" : "Connect", go));
            return AccountRow("", "Canvas", "Courses, assignments and due dates", null, below, false);
        }

        UIElement LyceumRow()
        {
            if (state.LyceumFound == null)
                return AccountRow("", "Lyceum", "Not found on this PC. Turn on sync in a Lyceum app and it shows up here.", null, null, false);
            int decks = state.Decks.Count;
            string sub = "Found on this PC, no sign-in needed." + (decks > 0 ? " " + decks + (decks == 1 ? " deck." : " decks.") : "");
            UIElement right = state.LyceumOff
                ? (UIElement)Ui.Btn("Use these decks", "SecondaryButton", () => { if (LyceumChosen != null) LyceumChosen(true); })
                : Connected("Using these decks");
            return AccountRow("", "Lyceum", sub, right, null, false);
        }

        // The live preview: the next day with classes, as Dayline sees it so far.
        UIElement FoundSoFar()
        {
            DateTime now = state.Now;
            DateTime day = now.Date.AddDays(1);
            List<CalEvent> events = new List<CalEvent>();
            for (int i = 1; i <= 7; i++)
            {
                day = now.Date.AddDays(i);
                events = EventsIn(day, day.AddDays(1)).Where(e => !e.AllDay && e.BlockKey == null).OrderBy(e => e.Start).ToList();
                if (events.Count > 0) break;
            }
            var panel = new StackPanel();
            panel.Children.Add(Label("Found so far"));
            string dayName = day == now.Date.AddDays(1) ? "Tomorrow" : day.ToString("dddd", CultureInfo.CurrentCulture);
            TextBlock head = Ui.Wrapped(Ui.T(events.Count > 0 ? dayName + " starts at " + Fmt.Time(events[0].Start) : "Nothing on the calendar yet", 20, "Text", FontWeights.Medium));
            head.Margin = new Thickness(0, 4, 0, 16);
            panel.Children.Add(head);
            foreach (CalEvent e in events.Take(4))
            {
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(Ui.T(Fmt.Time(e.Start), 14, "Text2"));
                var t = new StackPanel();
                t.Children.Add(Ui.T(e.Title, 14, "Text"));
                if (e.Location.Length > 0)
                {
                    var sub = new TextBlock { FontSize = 13 };
                    sub.SetResourceReference(TextBlock.ForegroundProperty, "Text2");
                    sub.Inlines.Add(new Run(e.Location));
                    if (state.TravelMinutes > 0)
                    {
                        var leave = new Run(", leave " + Fmt.Time(e.Start.AddMinutes(-state.TravelMinutes)));
                        leave.SetResourceReference(TextElement.ForegroundProperty, "Accent");
                        sub.Inlines.Add(leave);
                    }
                    t.Children.Add(sub);
                }
                Grid.SetColumn(t, 1);
                row.Children.Add(t);
                panel.Children.Add(Hairline(new Thickness(0)));
                panel.Children.Add(new Border { Padding = new Thickness(0, 8, 0, 8), Child = row });
            }
            panel.Children.Add(Hairline(new Thickness(0)));
            var dueRow = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            dueRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            dueRow.ColumnDefinitions.Add(new ColumnDefinition());
            dueRow.Children.Add(Ui.T("Due", 14, "Text3"));
            var dueText = new StackPanel();
            List<DueItem> due = state.Month.Where(d => d.Source != "Dayline").Take(2).ToList();
            if (due.Count == 0) dueText.Children.Add(Ui.Wrapped(Ui.T(state.CanvasConnected ? "Nothing due soon" : "Assignments show up once Canvas is connected", 14, "Text3")));
            foreach (DueItem d in due) dueText.Children.Add(Ui.Wrapped(Ui.T(d.Title + ", " + DueList.When(d, now), 14, "Text")));
            Grid.SetColumn(dueText, 1);
            dueRow.Children.Add(dueText);
            panel.Children.Add(dueRow);
            TextBlock foot = Ui.T("This fills in as you connect each account", 13, "Text2");
            foot.Margin = new Thickness(0, 12, 0, 0);
            panel.Children.Add(foot);
            Border card = Card(panel, new Thickness(20));
            card.CornerRadius = new CornerRadius(16);
            card.VerticalAlignment = VerticalAlignment.Top;
            return card;
        }

        // ---------------------------------------------------------------- desk board: today as a two-page spread

        UIElement DeskToday()
        {
            DateTime now = state.Now;
            var spread = new Grid { Margin = new Thickness(0) };
            spread.ColumnDefinitions.Add(new ColumnDefinition());
            spread.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
            spread.ColumnDefinitions.Add(new ColumnDefinition());

            var left = new StackPanel { Margin = new Thickness(40, 24, 28, 24) };
            TextBlock h = Ui.T(now.ToString("dddd, MMMM d", CultureInfo.CurrentCulture), 28, "Text", FontWeights.Medium);
            h.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            left.Children.Add(h);
            if (state.Today != null) left.Children.Add(Ui.Wrapped(Ui.T(state.Today.Summary, 15, "Text2")));
            var lines = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            var gaps = new Queue<Gap>(state.Extras.Gaps);
            foreach (CalEvent e in state.TodayEvents.Where(x => !x.AllDay).OrderBy(x => x.Start))
            {
                while (gaps.Count > 0 && gaps.Peek().End <= e.Start) lines.Children.Add(DeskGap(gaps.Dequeue()));
                lines.Children.Add(DeskLine(e, now));
            }
            while (gaps.Count > 0) lines.Children.Add(DeskGap(gaps.Dequeue()));
            if (lines.Children.Count == 0) lines.Children.Add(Empty("Nothing on the calendar today."));
            left.Children.Add(lines);
            var add = QuickAdd("Write something for today");
            ((FrameworkElement)add).Margin = new Thickness(0, 24, 0, 0);
            left.Children.Add(add);
            spread.Children.Add(left);

            var fold = new Border();
            fold.SetResourceReference(Border.BackgroundProperty, "Line");
            Grid.SetColumn(fold, 1);
            spread.Children.Add(fold);

            var right = new StackPanel { Margin = new Thickness(36, 24, 36, 24) };
            TextBlock d1 = Ui.T("Due this week", 20, "Text", FontWeights.Medium);
            d1.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            right.Children.Add(d1);
            DateTime weekEnd = Week.StartOf(now).AddDays(7);
            var due = state.Month.Where(d => !TaskList.IsParked(d) && (!d.Due.HasValue || d.Due.Value < weekEnd)).Take(8).ToList();
            if (due.Count == 0) right.Children.Add(Empty("Nothing due this week."));
            foreach (DueItem d in due) right.Children.Add(DueRow(d, now));
            TextBlock d2 = Ui.T("This week", 20, "Text", FontWeights.Medium);
            d2.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            d2.Margin = new Thickness(0, 32, 0, 8);
            right.Children.Add(d2);
            right.Children.Add(WeekBars(now));
            Grid.SetColumn(right, 2);
            spread.Children.Add(right);
            return spread;
        }

        UIElement DeskLine(CalEvent e, DateTime now)
        {
            bool live = e.Start <= now && e.End > now, past = e.End <= now;
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            string place = e.Location.Length > 0 ? ", " + e.Location : "";
            if (live)
            {
                TextBlock left = Ui.T(Fmt.Span(e.End - now) + " left", 16, "Accent");
                DockPanel.SetDock(left, Dock.Right);
                row.Children.Add(left);
            }
            else if (!past && e.BlockKey == null && e.Location.Length > 0 && state.TravelMinutes > 0 && e.Start.AddMinutes(-state.TravelMinutes) > now)
            {
                TextBlock leave = Ui.T("leave " + Fmt.Time(e.Start.AddMinutes(-state.TravelMinutes)), 16, "Accent");
                DockPanel.SetDock(leave, Dock.Right);
                row.Children.Add(leave);
            }
            TextBlock t = Ui.T(Fmt.Time(e.Start) + " " + e.Title + place, live ? 18 : 16, past ? "Text3" : e.BlockKey != null ? "Text2" : "Text", live ? FontWeights.Medium : FontWeights.Normal);
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            if (past) t.TextDecorations = TextDecorations.Strikethrough;
            row.Children.Add(t);
            var line = new Border { Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(-8, 0, -8, 0), Child = row };
            if (live) line.SetResourceReference(Border.BackgroundProperty, "Highlight");
            return line;
        }

        UIElement DeskGap(Gap g)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            Gap gap = g;
            Button plan = Ui.Btn("Plan", "SecondaryButton", null);
            plan.Click += (o, e) => FreeTimeMenu.Open(plan, gap, state.Extras.Due.Concat(state.Tasks.Where(x => !x.Done && !x.Due.HasValue)), state.Now,
                idea => { if (GapFilled != null) GapFilled(gap, idea); }, () => { focusQuickAdd = true; Rebuild(); });
            AutomationProperties.SetName(plan, "Plan the free time at " + Fmt.Time(g.Start));
            plan.Padding = new Thickness(10, 2, 10, 2);
            DockPanel.SetDock(plan, Dock.Right);
            row.Children.Add(plan);
            row.Children.Add(Ui.T(Fmt.Range(g.Start, g.End) + " free", 16, "Text3"));
            return new Border { Padding = new Thickness(0, 4, 0, 4), Child = row };
        }

        // Hours booked each day this week, with exam days in the text color.
        UIElement WeekBars(DateTime now)
        {
            DateTime start = Week.StartOf(now);
            List<CalEvent> events = EventsIn(start, start.AddDays(7));
            var exams = new HashSet<DateTime>(state.Month.Where(d => d.Kind == "exam" && d.Due.HasValue).Select(d => d.Due.Value.Date));
            var grid = new UniformGrid { Columns = 7, Rows = 1 };
            double most = 1;
            var hours = new double[7];
            for (int i = 0; i < 7; i++) { hours[i] = Gaps.BusyTime(events, start.AddDays(i)).TotalHours; most = Math.Max(most, hours[i]); }
            for (int i = 0; i < 7; i++)
            {
                DateTime d = start.AddDays(i);
                var col = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };
                var well = new Grid { Height = 56 };
                var bar = new Border { CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Bottom, Height = Math.Max(4, 56 * hours[i] / most) };
                bar.SetResourceReference(Border.BackgroundProperty, exams.Contains(d) ? "Warn" : d == now.Date ? "Text" : "Hover");
                bar.ToolTip = HoursMinutes(TimeSpan.FromHours(hours[i])) + " booked" + (exams.Contains(d) ? ", exam" : "");
                well.Children.Add(bar);
                col.Children.Add(well);
                TextBlock label = Ui.T(d.ToString("ddd", CultureInfo.CurrentCulture), 13, "Text", d == now.Date ? FontWeights.Medium : FontWeights.Normal);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                label.Margin = new Thickness(0, 4, 0, 0);
                col.Children.Add(label);
                grid.Children.Add(col);
            }
            var stack = new StackPanel();
            stack.Children.Add(grid);
            TextBlock note = Ui.T("Bar height is hours booked; exam days are marked", 13, "Text2");
            note.Margin = new Thickness(0, 8, 0, 0);
            stack.Children.Add(note);
            return stack;
        }

        // ---------------------------------------------------------------- tray launcher: today as a board

        UIElement LauncherToday()
        {
            DateTime now = state.Now;
            var page = new StackPanel { Margin = new Thickness(16, 8, 16, 16) };
            var board = new Grid();
            board.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            board.ColumnDefinitions.Add(new ColumnDefinition());
            board.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            int r = 0;
            var gaps = new Queue<Gap>(state.Extras.Gaps);
            Action<Gap> addGap = null;
            Action<CalEvent> addEvent = null;
            Action<UIElement, int> put = (el, c) => { Grid.SetRow(el, r); Grid.SetColumn(el, c); board.Children.Add(el); };
            Action newRow = () =>
            {
                board.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var rule = new Border { BorderThickness = new Thickness(0, 1, 0, 0) };
                rule.SetResourceReference(Border.BorderBrushProperty, "Line");
                Grid.SetRow(rule, r);
                Grid.SetColumnSpan(rule, 3);
                board.Children.Add(rule);
            };
            addGap = g =>
            {
                newRow();
                put(Cell(Fmt.Time(g.Start).Replace(" AM", "").Replace(" PM", ""), "Text3"), 0);
                put(Cell("Free for " + Fmt.Span(g.Length), "Text3"), 1);
                Gap gap = g;
                Button plan = Ui.Btn("Plan", "SecondaryButton", null);
                plan.Padding = new Thickness(10, 2, 10, 2);
                plan.Margin = new Thickness(8, 6, 0, 6);
                plan.Click += (o, e) => FreeTimeMenu.Open(plan, gap, state.Extras.Due.Concat(state.Tasks.Where(x => !x.Done && !x.Due.HasValue)), state.Now,
                    idea => { if (GapFilled != null) GapFilled(gap, idea); }, () => { if (launcherField != null) launcherField.Focus(); });
                AutomationProperties.SetName(plan, "Plan the free time at " + Fmt.Time(g.Start));
                put(plan, 2);
                r++;
            };
            addEvent = e =>
            {
                bool live = e.Start <= now && e.End > now, past = e.End <= now;
                newRow();
                put(Cell(Fmt.Time(e.Start).Replace(" AM", "").Replace(" PM", ""), live ? "Accent" : past ? "Text3" : "Text"), 0);
                var t = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
                TextBlock title = Ui.T(e.Title, 15, past ? "Text3" : "Text", live ? FontWeights.Medium : FontWeights.Normal);
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                t.Children.Add(title);
                if (e.Location.Length > 0 && !past) t.Children.Add(Ui.T(e.Location, 13, "Text2"));
                put(t, 1);
                string status = past ? "Done" : live ? Fmt.Span(e.End - now) + " left" : "";
                string brush = live ? "Accent" : "Text3";
                if (!past && !live && e.BlockKey == null && e.Location.Length > 0 && state.TravelMinutes > 0 && e.Start.AddMinutes(-state.TravelMinutes) > now)
                { status = "Leave " + Fmt.Time(e.Start.AddMinutes(-state.TravelMinutes)); brush = "Accent"; }
                else if (!past && !live) status = e.BlockKey != null ? "Planned" : "On time";
                TextBlock s = Cell(status, brush);
                s.HorizontalAlignment = HorizontalAlignment.Right;
                put(s, 2);
                r++;
            };
            foreach (CalEvent e in state.TodayEvents.Where(x => !x.AllDay).OrderBy(x => x.Start))
            {
                while (gaps.Count > 0 && gaps.Peek().End <= e.Start) addGap(gaps.Dequeue());
                addEvent(e);
            }
            while (gaps.Count > 0) addGap(gaps.Dequeue());
            if (r == 0) page.Children.Add(Empty("Nothing on the calendar today."));
            else page.Children.Add(board);

            var due = state.Extras.Due.Where(d => d.Kind != "review").Take(4).ToList();
            if (due.Count > 0)
            {
                var foot = new StackPanel();
                foreach (DueItem d in due)
                {
                    var line = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                    TextBlock w = Ui.T(DueList.When(d, now), 14, d.IsOverdue(now) ? "Warn" : "Text2");
                    DockPanel.SetDock(w, Dock.Right);
                    line.Children.Add(w);
                    TextBlock t = Ui.T(d.Title, 14, "Text");
                    t.TextTrimming = TextTrimming.CharacterEllipsis;
                    line.Children.Add(t);
                    foot.Children.Add(line);
                }
                var box = new Border { Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 16, 0, 0), CornerRadius = new CornerRadius(8), Child = foot };
                box.SetResourceReference(Border.BackgroundProperty, "Hover");
                page.Children.Add(box);
            }
            return page;
        }

        static TextBlock Cell(string text, string brush)
        {
            TextBlock t = Ui.T(text, 15, brush);
            t.Margin = new Thickness(0, 8, 0, 8);
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            return t;
        }
    }
}
