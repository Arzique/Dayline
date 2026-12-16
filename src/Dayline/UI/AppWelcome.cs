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
    // First run: connect calendars, Canvas and Lyceum, pick a theme, put widgets on the desktop.
    // Also the Today page for the desk board and the tray launcher layouts.
    sealed partial class AppWindow
    {
        int welcomeStep = 1;
        public int WelcomeStep { set { welcomeStep = value; if (page == Page.Welcome) BuildChrome(); } }
        string welcomeError = "";
        bool connecting;

        static readonly string[] Steps = { "Welcome", "Connect your school day", "Pick a widget theme", "Put it on your desktop" };

        Control WelcomeChrome()
        {
            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            root.ColumnDefinitions.Add(new ColumnDefinition());
            var rail = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(32, 40, 32, 40) };
            rail.SetResourceReference(Border.BorderBrushProperty, "Line");
            var steps = new StackPanel();
            TextBlock brand = Ui.T("Dayline", 18, "Text", FontWeight.Medium);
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
                text.Children.Add(Ui.T(Steps[i - 1], 14, on ? "Text" : "Text2", on ? FontWeight.Medium : FontWeight.Normal));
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

        Control WelcomePage()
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
                TextBlock h = Ui.Wrapped(Ui.T(title, 32, "Text", FontWeight.Medium));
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
                Button start = Ui.Btn("Get started", "PrimaryButton", () => GoStep(2));     // right under the words, not out at the far edge
                start.Padding = new Thickness(24, 10, 24, 10);
                start.HorizontalAlignment = HorizontalAlignment.Left;
                start.Margin = new Thickness(0, 24, 0, 0);
                main.Children.Add(start);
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
                Control preview = FoundSoFar();
                Grid.SetColumn(preview, 2);
                outer.Children.Add(preview);
            }
            else if (welcomeStep == 3)
            {
                heading("Pick a widget theme", "You can change it any time in Settings. The theme dresses the widget and this app.");
                var themes = new UniformGrid { Columns = 4, Margin = new Thickness(-6) };
                foreach (Skin s in Skin.All.Concat(Skin.More))
                {
                    Skin skin = s;
                    bool on = string.Equals(state.Skin, s.Id.ToString(), StringComparison.OrdinalIgnoreCase);
                    var card = new StackPanel();
                    card.Children.Add(Swatch(s));
                    TextBlock name = Ui.T(s.Name, 14, "Text", FontWeight.Medium);
                    name.Margin = new Thickness(0, 8, 0, 0);
                    card.Children.Add(name);
                    var pick = new RadioButton { Content = card, GroupName = "skin", IsChecked = on, Classes = { "CardChoice" } };
                    AutomationProperties.SetName(pick, s.Name + " theme");
                    pick.Checked += (o, e) => { if (SkinPicked != null) SkinPicked(skin.Id.ToString()); };
                    themes.Children.Add(pick);
                }
                main.Children.Add(themes);
                main.Children.Add(Footer("Continue", () => GoStep(4), null, () => GoStep(2)));
            }
            else
            {
                heading("Put it on your desktop", "Pick the widgets to pin. They sit under your other windows" + (Desktop.IsWindows ? ", and Ctrl+Alt+D brings the calendar to the front." : "."));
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

        Control Footer(string next, Action go, Action skip, Action back = null)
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

        Border AccountRow(string glyph, string title, string sub, Control right, Control below, bool focusRing)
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
            Control i = Icons.Make(glyph, 20, "Text2");
            i.HorizontalAlignment = HorizontalAlignment.Center;
            i.VerticalAlignment = VerticalAlignment.Center;
            icon.Child = i;
            g.Children.Add(icon);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Ui.T(title, 15, "Text", FontWeight.Medium));
            text.Children.Add(Ui.Wrapped(Ui.T(sub, 13, "Text2")));
            Grid.SetColumn(text, 2);
            g.Children.Add(text);
            if (right is StackPanel)
            {
                // A "Connected" line sits under the description so the description keeps its width.
                ((Control)right).Margin = new Thickness(0, 6, 0, 0);
                text.Children.Add(right);
            }
            else if (right != null)
            {
                ((Control)right).VerticalAlignment = VerticalAlignment.Center;
                ((Control)right).Margin = new Thickness(16, 0, 0, 0);
                Grid.SetColumn(right, 3);
                g.Children.Add(right);
            }
            if (below != null)
            {
                ((Control)below).Margin = new Thickness(0, 12, 0, 0);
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

        static Control Connected(string text)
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
        Control FieldWithButton(string label, Control field, string button, Action click)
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
            field.Classes.Add(field is TextBox && ((TextBox)field).PasswordChar != default(char) ? "SecretField" : "Field");
            AutomationProperties.SetName(field, label);
            row.Children.Add(field);
            stack.Children.Add(row);
            return stack;
        }

        Control GoogleRow()
        {
            var link = new TextBox { FontSize = 14, Watermark = "https://calendar.google.com/calendar/ical/.../basic.ics" };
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
            Control status = state.CalendarCount > 0 ? Connected("Connected, " + state.CalendarCount + (state.CalendarCount == 1 ? " calendar" : " calendars")) : null;
            return AccountRow("", "Google Calendar", "Classes, events and everything else on your calendar", status, below, state.CalendarCount == 0);
        }

        Control CanvasRow()
        {
            if (state.CanvasConnected)
                return AccountRow("", "Canvas", "Courses, assignments and due dates", Connected("Connected, " + state.Courses.Count + (state.Courses.Count == 1 ? " course" : " courses")), null, false);
            var site = new TextBox { FontSize = 14, Watermark = "yourschool.instructure.com" };
            var token = new TextBox { FontSize = 14, PasswordChar = (char)0x2022, Watermark = "Access token from Canvas > Account > Settings" };
            Action go = async () =>
            {
                if (CanvasConnect == null) return;
                connecting = true;
                string error = await CanvasConnect(site.Text.Trim(), token.Text.Trim());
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

        Control LyceumRow()
        {
            if (state.LyceumFound == null)
                return AccountRow("", "Lyceum", "Not found on this PC. Open Lyceum once, or turn on its sync, and it shows up here.", null, null, false);
            int decks = state.Decks.Count;
            string sub = "Found on this PC, no sign-in needed." + (decks > 0 ? " " + decks + (decks == 1 ? " deck." : " decks.") : "");
            Control right = state.LyceumOff
                ? (Control)Ui.Btn("Use these decks", "SecondaryButton", () => { if (LyceumChosen != null) LyceumChosen(true); })
                : Connected("Using these decks");
            return AccountRow("", "Lyceum", sub, right, null, false);
        }

        // The live preview: the next day with classes, as Dayline sees it so far.
        Control FoundSoFar()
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
            TextBlock head = Ui.Wrapped(Ui.T(events.Count > 0 ? dayName + " starts at " + Fmt.Time(events[0].Start) : "Nothing on the calendar yet", 20, "Text", FontWeight.Medium));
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

        Control DeskToday()
        {
            DateTime now = state.Now;
            DayPlan plan = state.Today;
            var board = new Grid { Margin = new Thickness(16, 4, 16, 8) };
            board.ColumnDefinitions.Add(new ColumnDefinition(1.25, GridUnitType.Star));
            board.ColumnDefinitions.Add(new ColumnDefinition(20, GridUnitType.Pixel));
            board.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            board.ColumnDefinitions.Add(new ColumnDefinition(20, GridUnitType.Pixel));
            board.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));

            // Column one: the day itself.
            var first = new StackPanel();
            string summary = plan == null ? "" : state.Loaded ? plan.Summary : "Loading your calendar…";
            first.Children.Add(Card(now.ToString("dddd, MMMM d", CultureInfo.CurrentCulture), plan == null ? Empty("Loading your calendar…") : DayTimeline(plan, now, true), summary, 20));
            board.Children.Add(first);

            // Column two: what's next, and what's due.
            var second = new StackPanel();
            CalEvent focus = plan == null ? null : plan.Current.FirstOrDefault(e => !e.AllDay) ?? plan.Next;
            if (focus != null) second.Children.Add(Card(focus.Start <= now ? "On now" : "Up next", NextCard(focus, now)));
            DateTime weekEnd = Week.StartOf(now).AddDays(7);
            var due = state.Month.Where(d => !TaskList.IsParked(d) && (!d.Due.HasValue || d.Due.Value < weekEnd)).Take(7).ToList();
            var dueList = new StackPanel();
            foreach (DueItem d in due) dueList.Children.Add(DueRow(d, now));
            if (due.Count == 0) dueList.Children.Add(Empty("Nothing due this week."));
            Button all = Ui.Btn("See everything due", "RowButton", () => Show(Page.Due));
            all.SetResourceReference(TemplatedControl.ForegroundProperty, "Accent");
            all.HorizontalAlignment = HorizontalAlignment.Left;
            all.Margin = new Thickness(-10, 6, 0, 0);
            dueList.Children.Add(all);
            second.Children.Add(Card("Due this week", dueList));
            Grid.SetColumn(second, 2);
            board.Children.Add(second);

            // Column three: capture, the shape of the week, and habits still open today.
            var third = new StackPanel();
            third.Children.Add(Card("Add a task", QuickAdd("Write something for today")));
            third.Children.Add(Card("This week", WeekBars(now)));
            var habits = state.Habits.Where(h => h.DueToday(now) && h.Kind != "since").Take(6).ToList();
            if (habits.Count > 0)
            {
                var list = new StackPanel { Spacing = 6 };
                foreach (Habit h in habits)
                {
                    var row = new DockPanel();
                    TextBlock progress = Ui.T(h.Met(now) ? "Done" : h.Progress(now), 12.5, h.Met(now) ? "Accent" : "Text3");
                    DockPanel.SetDock(progress, Dock.Right);
                    row.Children.Add(progress);
                    TextBlock name = Ui.T(h.Name, 14, h.Met(now) ? "Text3" : "Text");
                    name.TextTrimming = TextTrimming.CharacterEllipsis;
                    row.Children.Add(name);
                    list.Children.Add(row);
                }
                Button open = Ui.Btn("Open habits", "RowButton", () => Show(Page.Habits));
                open.SetResourceReference(TemplatedControl.ForegroundProperty, "Accent");
                open.HorizontalAlignment = HorizontalAlignment.Left;
                open.Margin = new Thickness(-10, 2, 0, 0);
                list.Children.Add(open);
                third.Children.Add(Card("Habits today", list));
            }
            Grid.SetColumn(third, 4);
            board.Children.Add(third);
            return board;
        }

        // A card on the desk: a Section with a soft shadow, so it reads as lying on the board.
        static Border Card(string title, Control child, string note = null, double titleSize = 16)
        {
            Border box = Section(title, child, note);
            box.SetResourceReference(Border.BackgroundProperty, "MenuBg");
            box.Effect = new DropShadowEffect { BlurRadius = 14, OffsetX = 0, OffsetY = 2, Opacity = ThemeKit.IsDark ? 0.35 : 0.10, Color = Colors.Black };
            if (titleSize != 16)
            {
                var panel = (StackPanel)box.Child;
                ((TextBlock)panel.Children[0]).FontSize = titleSize;
            }
            return box;
        }

        Control NextCard(CalEvent e, DateTime now)
        {
            bool live = e.Start <= now;
            var stack = new StackPanel { Spacing = 2 };
            TextBlock when = Ui.T(live ? Fmt.Span(e.End - now) + " left" : "in " + Fmt.Span(e.Start - now), 13, "Accent", FontWeight.Medium);
            stack.Children.Add(when);
            TextBlock title = Ui.Wrapped(Ui.T(e.Title, 20, "Text", FontWeight.Medium), 2, 26);
            title.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            stack.Children.Add(title);
            string place = e.Location.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "" : e.Location;
            stack.Children.Add(Ui.Wrapped(Ui.T(Fmt.Range(e.Start, e.End) + (place.Length > 0 ? " · " + place : ""), 13, "Text2")));
            if (!live && e.BlockKey == null && place.Length > 0 && state.TravelMinutes > 0)
            {
                DateTime leave = e.Start.AddMinutes(-state.TravelMinutes);
                if (leave > now) stack.Children.Add(Ui.T("Leave by " + Fmt.Time(leave), 13, (leave - now).TotalMinutes <= 10 ? "Warn" : "Text2", FontWeight.Medium));
            }
            var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            if (e.MeetUrl != null) { string meet = e.MeetUrl; Button j = Ui.Btn("Join meeting", "PrimaryButton", () => { if (LinkOpened != null) LinkOpened(meet); }); j.Margin = new Thickness(0, 0, 8, 0); buttons.Children.Add(j); }
            string url = EventUrl != null ? EventUrl(e) : null;
            if (url != null) buttons.Children.Add(Ui.Btn("Open in Google Calendar", "SecondaryButton", () => { if (LinkOpened != null) LinkOpened(url); }));
            if (buttons.Children.Count > 0) stack.Children.Add(buttons);
            return stack;
        }

        // Hours booked each day this week, with exam days in the text color.
        Control WeekBars(DateTime now)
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
                ToolTip.SetTip(bar, HoursMinutes(TimeSpan.FromHours(hours[i])) + " booked" + (exams.Contains(d) ? ", exam" : ""));
                well.Children.Add(bar);
                col.Children.Add(well);
                TextBlock label = Ui.T(d.ToString("ddd", CultureInfo.CurrentCulture), 13, "Text", d == now.Date ? FontWeight.Medium : FontWeight.Normal);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                label.Margin = new Thickness(0, 4, 0, 0);
                col.Children.Add(label);
                grid.Children.Add(col);
            }
            var stack = new StackPanel();
            stack.Children.Add(grid);
            TextBlock note = Ui.Wrapped(Ui.T("Bar height is hours booked; exam days are marked", 12.5, "Text3"));
            note.Margin = new Thickness(0, 8, 0, 0);
            stack.Children.Add(note);
            return stack;
        }

        // ---------------------------------------------------------------- tray launcher: today as a board

        Control LauncherToday()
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
            Action<Control, int> put = (el, c) => { Grid.SetRow(el, r); Grid.SetColumn(el, c); board.Children.Add(el); };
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
                TextBlock title = Ui.T(e.Title, 15, past ? "Text3" : "Text", live ? FontWeight.Medium : FontWeight.Normal);
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                t.Children.Add(title);
                string place = e.Location.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "" : e.Location;
                if (place.Length > 0 && !past)
                {
                    TextBlock where = Ui.T(place, 13, "Text2");
                    where.TextTrimming = TextTrimming.CharacterEllipsis;
                    t.Children.Add(where);
                }
                put(t, 1);
                // The right column only speaks up when there's something to do: time left, or when to leave if it's soon.
                string status = past ? "Done" : live ? Fmt.Span(e.End - now) + " left" : e.BlockKey != null ? "Planned" : "";
                string brush = live ? "Accent" : "Text3";
                DateTime leave = e.Start.AddMinutes(-state.TravelMinutes);
                if (!past && !live && e.BlockKey == null && place.Length > 0 && state.TravelMinutes > 0 && leave > now && (leave - now).TotalMinutes <= 90)
                { status = "Leave " + Fmt.Time(leave); brush = (leave - now).TotalMinutes <= 10 ? "Warn" : "Accent"; }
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
