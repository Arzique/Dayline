using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Dayline
{
    // The one-line add box that opens from a left-click on the tray icon (or the jump list).
    // It reads the text as you type, so "g milk sat" shows where and when it will land.
    sealed class TrayAdd : Window
    {
        public Action<string> Added;
        public Action OpenApp;
        public Func<DateTime> Clock = () => DateTime.Now;

        readonly TextBox field;
        readonly TextBlock preview;
        readonly List<string> lists = new List<string>(TaskList.Starter);

        public TrayAdd()
        {
            Title = "Add a task";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Width = 400;
            SizeToContent = SizeToContent.Height;

            var stack = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            Button open = Ui.Btn("Open Dayline", "RowButton", () => { Hide(); if (OpenApp != null) OpenApp(); });
            open.FontSize = 12.5;
            DockPanel.SetDock(open, Dock.Right);
            head.Children.Add(open);
            head.Children.Add(Ui.T("Add a task", 14, "Text", FontWeights.Medium));
            stack.Children.Add(head);

            field = new TextBox { Style = Ui.S("Field"), FontSize = 14 };
            field.SetResourceReference(Control.FontFamilyProperty, "BodyFont");
            AutomationProperties.SetName(field, "Add a task");
            stack.Children.Add(field);
            preview = Ui.Wrapped(Ui.T("", 12, "Text3"));
            preview.Margin = new Thickness(0, 6, 0, 0);
            stack.Children.Add(preview);

            var card = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(14), Child = stack };
            card.SetResourceReference(Border.BackgroundProperty, "Panel");
            card.SetResourceReference(Border.BorderBrushProperty, "Line");
            card.Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.25 };
            Content = card;

            field.TextChanged += (s, e) => ShowPreview();
            field.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; Hide(); }
                else if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    string text = field.Text.Trim();
                    if (text.Length == 0) return;
                    if (Added != null) Added(text);
                    field.Text = "";
                    preview.Text = "Added. Type another, or press Esc.";
                }
            };
            Deactivated += (s, e) => Hide();
        }

        public void SetLists(IEnumerable<string> names)
        {
            lists.Clear();
            lists.AddRange(names);
        }

        void ShowPreview()
        {
            string text = field.Text.Trim();
            if (text.Length == 0) { preview.Text = "Try “g milk”, “essay ~2h fri 5pm” or “call mom tonight”."; return; }
            var t = new TaskList();
            t.Lists.AddRange(lists);
            DueItem item = t.Add(text, Clock());
            var parts = new List<string> { item.List };
            string when = DueList.When(item, Clock());
            if (when.Length > 0) parts.Add(when);
            string extra = DueList.Extras(item, Clock());
            if (extra.Length > 0) parts.Add(extra);
            preview.Text = "“" + item.Title + "”, " + string.Join(", ", parts);
        }

        // Sits above the tray, bottom-right of the screen's work area.
        public void Open()
        {
            Rect area = SystemParameters.WorkArea;
            field.Text = "";
            ShowPreview();
            Show();
            UpdateLayout();
            Left = area.Right - ActualWidth - 4;
            Top = area.Bottom - ActualHeight - 4;
            Activate();
            field.Focus();
            Keyboard.Focus(field);
        }
    }
}
