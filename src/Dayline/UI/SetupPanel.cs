using System;
using System.Threading.Tasks;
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
    sealed class SetupResult
    {
        public string LinkText;
        public bool Autostart;
        public bool OnTop;
        public double Opacity;
        public int ReminderMinutes;
        public string CanvasSite, CanvasToken, LyceumFolder;
        public int TravelMinutes;
    }

    // Connects calendars on first run and doubles as the settings screen afterward.
    sealed class SetupPanel : StackPanel
    {
        readonly TextBox links = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 66,
            Margin = new Thickness(0, 10, 0, 6)
        };
        readonly TextBox canvasSite = new TextBox { Margin = new Thickness(0, 4, 0, 6) };
        readonly TextBox canvasToken = new TextBox { PasswordChar = (char)0x2022, Margin = new Thickness(0, 4, 0, 6) };
        readonly CheckBox lyceum = new CheckBox { Margin = new Thickness(0, 6, 0, 4) };
        readonly string lyceumPath;
        int travelMinutes;
        readonly CheckBox startup = new CheckBox { Content = "Start with Windows", Margin = new Thickness(0, 0, 0, 6) };
        readonly CheckBox onTop = new CheckBox { Content = "Keep above other windows", Margin = new Thickness(0, 0, 0, 8) };
        readonly TextBlock error = Ui.Wrapped(Ui.T("", 12.5, "Warn"));
        readonly Button save;
        readonly Func<SetupResult, Task<string>> onSave;
        readonly Action<double> onOpacity;
        double opacity;
        int reminderMinutes;

        public SetupPanel(Settings settings, bool autostart, bool firstRun, Func<SetupResult, Task<string>> onSave,
            Action onCancel, Action onOpenGoogle, Action<double> onOpacity, string foundLyceum = null)
        {
            travelMinutes = settings.TravelMinutes;
            lyceumPath = settings.LyceumFolder.Length > 0 && settings.LyceumFolder != "off" ? settings.LyceumFolder : foundLyceum;
            this.onSave = onSave;
            this.onOpacity = onOpacity;
            opacity = settings.Opacity;
            reminderMinutes = settings.ReminderMinutes;
            Margin = new Thickness(16, 14, 16, 14);

            Children.Add(Ui.T(firstRun ? "Connect your calendars" : "Settings", 16, "Text", FontWeight.Medium));

            var open = Ui.Btn("Open Google Calendar settings", "SecondaryButton", onOpenGoogle);
            open.Margin = new Thickness(16, 0, 0, 6);
            open.HorizontalAlignment = HorizontalAlignment.Left;
            Children.Add(Step(1, new Run("Open your calendar settings:")));
            Children.Add(open);
            Children.Add(Step(2, new Run("Under "), InlineKit.Bold("Settings for my calendars"), new Run(", pick a calendar, then "), InlineKit.Bold("Integrate calendar"), new Run(".")));
            Children.Add(Step(3, new Run("Copy "), InlineKit.Bold("Secret address in iCal format"), new Run(" and paste it here. Put each extra calendar on its own line.")));

            links.Classes.Add("Field");
            links.Text = string.Join(Environment.NewLine, settings.Urls);
            Avalonia.Automation.AutomationProperties.SetName(links, "Calendar links");
            Children.Add(links);

            TextBlock note = Ui.Wrapped(Ui.T("Read-only, but anyone with this link can see that calendar. Dayline stores it encrypted for your Windows account. If the secret address is missing, your school or work admin may have turned it off.", 11.5, "Text3"));
            note.Margin = new Thickness(0, 0, 0, 10);
            Children.Add(note);

            Children.Add(Heading("Canvas courses"));
            Children.Add(Ui.Wrapped(Ui.T("Shows assignments, quizzes and due dates from your Canvas courses, and checks them off once you submit.", 12, "Text2")));
            Children.Add(Label("Your school's Canvas address"));
            canvasSite.Classes.Add("Field");
            canvasSite.Text = settings.CanvasSite.Replace("https://", "");
            Avalonia.Automation.AutomationProperties.SetName(canvasSite, "Canvas address");
            Children.Add(canvasSite);
            Children.Add(Label("Access token (Canvas: Account, Settings, New access token)"));
            canvasToken.Classes.Add("SecretField");
            canvasToken.Text = settings.CanvasToken;
            Avalonia.Automation.AutomationProperties.SetName(canvasToken, "Canvas access token");
            Children.Add(canvasToken);
            Children.Add(Ui.Wrapped(Ui.T("Read-only. The token stays encrypted on this PC. Leave both empty to skip Canvas.", 11.5, "Text3")));

            Children.Add(Heading("Lyceum"));
            lyceum.Content = Ui.Wrapped(Ui.T(lyceumPath != null ? "Show Lyceum exams and flashcards due" : "Show Lyceum exams and flashcards due (Lyceum Sync folder not found yet)", 12.5, "Text"));
            lyceum.IsChecked = settings.LyceumFolder != "off";
            Children.Add(lyceum);
            if (lyceumPath != null)
            {
                TextBlock where = Ui.T(lyceumPath, 11.5, "Text3");
                where.TextTrimming = TextTrimming.CharacterEllipsis;
                ToolTip.SetTip(where, lyceumPath);
                Children.Add(where);
            }

            Children.Add(Heading("General"));
            startup.IsChecked = autostart;
            onTop.IsChecked = settings.OnTop;
            Children.Add(startup);
            Children.Add(onTop);

            Control remind = SegmentRow("Remind me",
                ReminderChoice("Off", 0), ReminderChoice("5 min", 5), ReminderChoice("10 min", 10), ReminderChoice("15 min", 15));
            remind.Margin = new Thickness(0, 0, 0, 6);
            Children.Add(remind);
            Control travel = SegmentRow("Walk to class",
                TravelChoice("Off", 0), TravelChoice("5 min", 5), TravelChoice("8 min", 8), TravelChoice("15 min", 15));
            travel.Margin = new Thickness(0, 0, 0, 6);
            Children.Add(travel);
            Children.Add(SegmentRow("Background",
                OpacityChoice("Solid", 1.0), OpacityChoice("Soft", 0.94), OpacityChoice("Glass", 0.78)));

            TextBlock tip = Ui.Wrapped(Ui.T("Press Ctrl+Alt+D anytime to bring Dayline in front of your other windows.", 11.5, "Text3"));
            tip.Margin = new Thickness(0, 10, 0, 0);
            Children.Add(tip);

            error.IsVisible = false;
            error.Margin = new Thickness(0, 10, 0, 0);
            Children.Add(error);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            if (!firstRun)
            {
                var cancel = Ui.Btn("Cancel", "SecondaryButton", onCancel);
                cancel.Margin = new Thickness(0, 0, 8, 0);
                buttons.Children.Add(cancel);
                KeyDown += (s, e) => { if (e.Key == Key.Escape) onCancel(); };
            }
            save = Ui.Btn(firstRun ? "Connect" : "Save", "PrimaryButton", OnSave);
            buttons.Children.Add(save);
            Children.Add(buttons);

            // Only the very first run puts the cursor in the field: elsewhere it would scroll the page down to it.
            if (firstRun) Loaded += (s, e) => links.Focus();
        }

        static Control Step(int n, params Inline[] text)
        {
            var row = new Grid { Margin = new Thickness(0, 8, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(Ui.T(n.ToString(), 12.5, "Text3", FontWeight.Medium));
            TextBlock body = Ui.Wrapped(Ui.T("", 12.5, "Text2"));
            body.Inlines.AddRange(text);
            Grid.SetColumn(body, 1);
            row.Children.Add(body);
            return row;
        }

        static Control SegmentRow(string text, params Control[] options)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(204) });
            TextBlock label = Ui.T(text, 12.5, "Text");
            label.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(label);

            var choices = new UniformGrid { Rows = 1 };
            foreach (Control option in options) choices.Children.Add(option);
            var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(2), Child = choices };
            box.SetResourceReference(Border.BackgroundProperty, "Surface");
            Grid.SetColumn(box, 1);
            row.Children.Add(box);
            return row;
        }

        RadioButton OpacityChoice(string text, double value)
        {
            var r = new RadioButton { Content = text, Classes = { "Segment" }, GroupName = "opacity", IsChecked = Math.Abs(value - opacity) < 0.01 };
            r.Checked += (s, e) => { opacity = value; onOpacity(value); };
            return r;
        }

        RadioButton TravelChoice(string text, int minutes)
        {
            var r = new RadioButton { Content = text, Classes = { "Segment" }, GroupName = "travel", IsChecked = minutes == travelMinutes };
            r.Checked += (s, e) => travelMinutes = minutes;
            return r;
        }

        static TextBlock Heading(string text)
        {
            TextBlock t = Ui.T(text, 13.5, "Text", FontWeight.Medium);
            t.Margin = new Thickness(0, 14, 0, 4);
            return t;
        }

        static TextBlock Label(string text)
        {
            TextBlock t = Ui.Wrapped(Ui.T(text, 12, "Text2"));
            t.Margin = new Thickness(0, 6, 0, 0);
            return t;
        }

        RadioButton ReminderChoice(string text, int minutes)
        {
            var r = new RadioButton { Content = text, Classes = { "Segment" }, GroupName = "reminder", IsChecked = minutes == reminderMinutes };
            r.Checked += (s, e) => reminderMinutes = minutes;
            return r;
        }

        async void OnSave()
        {
            save.IsEnabled = false;
            object label = save.Content;
            save.Content = "Checking…";
            error.IsVisible = false;
            string problem = await onSave(new SetupResult
            {
                LinkText = links.Text,
                Autostart = startup.IsChecked == true,
                OnTop = onTop.IsChecked == true,
                Opacity = opacity,
                ReminderMinutes = reminderMinutes,
                CanvasSite = canvasSite.Text,
                CanvasToken = canvasToken.Text,
                LyceumFolder = lyceum.IsChecked == true ? (lyceumPath ?? "") : "off",
                TravelMinutes = travelMinutes
            });
            save.IsEnabled = true;
            save.Content = label;
            if (problem == null) return;
            error.Text = problem;
            error.IsVisible = true;
        }
    }
}
