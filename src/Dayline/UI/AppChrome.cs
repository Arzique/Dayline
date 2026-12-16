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
    // The three ways to arrange the app window: a sidebar, a desk board with tabs on the right
    // edge and a widget shelf, and a small tray launcher that opens above the clock.
    sealed partial class AppWindow
    {
        public static readonly string[] Layouts = { "sidebar", "desk", "launcher" };

        public static string LayoutName(string id)
        {
            return id == "desk" ? "Desk board" : id == "launcher" ? "Tray launcher" : "Sidebar";
        }

        static string LayoutBlurb(string id)
        {
            if (id == "desk") return "A two-page planner spread with tabs on the right and a shelf of widgets.";
            if (id == "launcher") return "A small panel that opens above the clock from the tray. Type to add a task.";
            return "Pages down the left side and room for the whole day.";
        }

        static readonly Page[] SidebarPages = { Page.Today, Page.Week, Page.Todo, Page.Due, Page.Courses, Page.Study, Page.Habits, Page.Review, Page.Widgets };
        static readonly Page[] DeskPages = { Page.Today, Page.Week, Page.Todo, Page.Due, Page.Courses, Page.Study, Page.Habits, Page.Review, Page.Widgets, Page.Settings };
        static readonly Page[] LauncherPages = { Page.Today, Page.Todo, Page.Due, Page.Study, Page.Habits, Page.Settings };

        static string PageName(Page p)
        {
            return p == Page.Todo ? "To-do" : p.ToString();
        }

        void BuildChrome()
        {
            navButtons.Clear();
            nav = new StackPanel();
            content = new ContentControl { Focusable = false };
            syncLine = Ui.Wrapped(Ui.T(state.SyncText, 11.5, "Text3"));
            CanResize = true;
            if (page == Page.Welcome) { Content = Zoomed(WelcomeChrome(), 1120, 740); Size(1120, 740); return; }
            if (layout == "desk") { Content = Zoomed(DeskChrome(), 1200, 780); Size(1200, 780); }
            else if (layout == "launcher") { Content = LauncherChrome(); PlaceLauncher(); }
            else { Content = Zoomed(SidebarChrome(), 1120, 740); Size(1120, 740); }
            if (!(layout == "launcher" ? LauncherPages : layout == "desk" ? DeskPages : SidebarPages).Contains(page) && page != Page.Settings) page = Page.Today;
        }

        // Everything grows with the window, so a maximized window on a big screen isn't a small page
        // in a sea of space. "Size" in Settings scales on top of that.
        LayoutTransformControl zoomHost;
        double designW = 1120, designH = 740;

        Control Zoomed(Control inner, double w, double h)
        {
            designW = w; designH = h;
            zoomHost = new LayoutTransformControl { Child = inner };
            ApplyZoom();
            return zoomHost;
        }

        public double Zoom
        {
            get
            {
                double user;
                if (!double.TryParse(Opt("zoom", "1"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out user)) user = 1;
                double w = Bounds.Width > 0 ? Bounds.Width : Width, h = Bounds.Height > 0 ? Bounds.Height : Height;
                if (double.IsNaN(w) || w <= 0) return user;
                // Grow with the smaller of the two stretches, from 100% at the design size up to 160%.
                double fit = Math.Min(w / designW, h / designH);
                return Math.Round(Math.Max(1, Math.Min(1.6, fit)) * user, 3);
            }
        }

        double appliedZoom;

        void ApplyZoom()
        {
            if (zoomHost == null) return;
            double z = Zoom;
            if (Math.Abs(z - appliedZoom) < 0.01 && zoomHost.LayoutTransform != null) return;
            appliedZoom = z;
            zoomHost.LayoutTransform = new ScaleTransform(z, z);
        }

        void Size(double w, double h)
        {
            MinWidth = 760;
            MinHeight = 520;
            if (Width < w - 1 || Width > w + 1 || wasLauncher) { Width = w; Height = h; }
            if (wasLauncher) WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (wasLauncher && IsVisible)
            {
                Rect area = Desktop.WorkArea(this);
                Place(area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2);
            }
            wasLauncher = false;
        }

        bool wasLauncher;

        ScrollViewer scroller;
        Page scrolledPage = Page.Welcome;

        Vector? carried;

        ScrollViewer Scroller()
        {
            if (scroller != null) carried = scroller.Offset;      // a layout change keeps your place on the page
            scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = content };
            // Focus moving into a field shouldn't scroll the page; only a click or Tab should.
            scroller.AddHandler(RequestBringIntoViewEvent, (s, e) => { if (holdScroll) e.Handled = true; }, Avalonia.Interactivity.RoutingStrategies.Bubble);
            return scroller;
        }

        bool holdScroll;

        Control SidebarChrome()
        {
            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            root.ColumnDefinitions.Add(new ColumnDefinition());

            var side = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(12, 20, 12, 16) };
            side.SetResourceReference(Border.BackgroundProperty, "Surface");
            side.SetResourceReference(Border.BorderBrushProperty, "Line");
            var sideDock = new DockPanel();
            TextBlock brand = Ui.T("Dayline", 20, "Text", FontWeight.Medium);
            brand.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            brand.Margin = new Thickness(12, 0, 0, 20);
            DockPanel.SetDock(brand, Dock.Top);
            sideDock.Children.Add(brand);
            var search = new DockPanel();
            TextBlock keys = Ui.T(Desktop.Mod + "K", 12, "Text3");
            DockPanel.SetDock(keys, Dock.Right);
            search.Children.Add(keys);
            search.Children.Add(Ui.T("Search", 14, "Text2"));
            var searchBtn = new Button { Content = search, Classes = { "NavButton" }, HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, -8, 0, 12) };
            AutomationProperties.SetName(searchBtn, "Search");
            searchBtn.Click += (o, e) => OpenCommandBar();
            DockPanel.SetDock(searchBtn, Dock.Top);
            sideDock.Children.Add(searchBtn);
            var bottom = new StackPanel();
            bottom.Children.Add(NavButton(Page.Settings, "Settings"));
            Control status = SyncStatus();
            status.Margin = new Thickness(12, 8, 6, 0);
            bottom.Children.Add(status);
            Button sync = Ui.Btn("Sync now", "SecondaryButton", () => { if (SyncClicked != null) SyncClicked(); });
            sync.HorizontalAlignment = HorizontalAlignment.Left;
            sync.Margin = new Thickness(12, 8, 0, 0);
            bottom.Children.Add(sync);
            DockPanel.SetDock(bottom, Dock.Bottom);
            sideDock.Children.Add(bottom);
            foreach (Page p in SidebarPages) nav.Children.Add(NavButton(p, PageName(p)));
            sideDock.Children.Add(nav);
            side.Child = sideDock;
            root.Children.Add(side);

            ScrollViewer scroll = Scroller();
            Grid.SetColumn(scroll, 1);
            root.Children.Add(scroll);
            return root;
        }

        // The desk: the theme's text color laid over its background, so the pages sit on a darker surface.
        static IBrush DeskBrush()
        {
            var bg = ThemeKit.Res("AppBg") as SolidColorBrush;
            var ink = ThemeKit.Res("Text") as SolidColorBrush;
            if (bg == null || ink == null) return Brushes.SlateGray;
            Color a = bg.Color, b = ink.Color;
            double t = ThemeKit.IsDark ? 0.05 : 0.07;     // a desk a shade off the paper, so cards sit on it without shouting
            return new SolidColorBrush(Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t)));
        }

        Border deskPaper;

        void DeskPaper()
        {
            if (deskPaper == null || layout != "desk") return;
            bool sheet = page != Page.Today;
            deskPaper.BorderThickness = new Thickness(sheet ? 1 : 0);
            deskPaper.SetResourceReference(Border.BackgroundProperty, sheet ? "AppBg" : "Transparent");
            deskPaper.SetResourceReference(Border.BorderBrushProperty, "Line");
            deskPaper.Margin = new Thickness(sheet ? 28 : 12, 0, sheet ? 28 : 12, 0);
        }

        // Desk board: the pages laid on a desk. A header with every page as a tab, the page itself (Today is a board of
        // cards, the rest sit on a sheet of paper), and a shelf of widgets along the bottom.
        Control DeskChrome()
        {
            var root = new Grid { Background = DeskBrush() };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new DockPanel { Margin = new Thickness(28, 16, 28, 10) };
            TextBlock mark = Ui.T("Dayline", 20, "Text", FontWeight.Medium);
            mark.SetResourceReference(TextBlock.FontFamilyProperty, "DisplayFont");
            mark.VerticalAlignment = VerticalAlignment.Center;
            mark.Margin = new Thickness(0, 0, 28, 0);
            DockPanel.SetDock(mark, Dock.Left);
            head.Children.Add(mark);
            Control status = SyncStatus();
            status.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(status, Dock.Right);
            head.Children.Add(status);
            nav.Orientation = Orientation.Horizontal;
            nav.Margin = new Thickness(0);
            nav.VerticalAlignment = VerticalAlignment.Center;
            foreach (Page p in DeskPages)
            {
                Button tab = NavButton(p, PageName(p));
                tab.Margin = new Thickness(0, 0, 2, 0);
                tab.Padding = new Thickness(12, 6, 12, 6);
                nav.Children.Add(tab);
            }
            var tabs = new ScrollViewer { Content = nav, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            head.Children.Add(tabs);
            root.Children.Add(head);

            // Today's board brings its own cards; other pages get a sheet (see DeskPaper).
            deskPaper = new Border { CornerRadius = new CornerRadius(Math.Max(8, ThemeKit.Current.Radius)), Margin = new Thickness(28, 0, 28, 0), ClipToBounds = true, Child = Scroller() };
            DeskPaper();
            Grid.SetRow(deskPaper, 1);
            root.Children.Add(deskPaper);

            // The widget shelf: each widget is one click from the desktop, with a dot for the ones already out.
            var shelf = new WrapPanel { Margin = new Thickness(28, 12, 28, 16), VerticalAlignment = VerticalAlignment.Center };
            TextBlock label = Ui.T("Widgets", 13, "Text2", FontWeight.Medium);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(0, 0, 14, 0);
            shelf.Children.Add(label);
            foreach (string id in WidgetKinds.All)
            {
                string w = id;
                bool open = state.OpenWidgets.Contains(id);
                var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
                var dot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, StrokeThickness = 1.2 };
                dot.SetResourceReference(Shape.FillProperty, open ? "Accent" : "Transparent");
                dot.SetResourceReference(Shape.StrokeProperty, open ? "Accent" : "Text3");
                content.Children.Add(dot);
                content.Children.Add(Ui.T(WidgetKinds.Name(id), 13, "Text"));
                var b = new Button { Content = content, Classes = { "SecondaryButton" }, Margin = new Thickness(0, 0, 8, 0) };
                b.Click += (s, e) => { if (WidgetToggled != null) WidgetToggled(w, !state.OpenWidgets.Contains(w)); };
                ToolTip.SetTip(b, open ? "On your desktop. Click to put it away." : "Click to put it on your desktop.");
                AutomationProperties.SetName(b, (open ? "Take off the desktop: " : "Pin to the desktop: ") + WidgetKinds.Name(id));
                shelf.Children.Add(b);
            }
            Grid.SetRow(shelf, 2);
            root.Children.Add(shelf);
            return root;
        }

        TextBox launcherField;

        Control LauncherChrome()
        {
            var root = new DockPanel();
            var top = new StackPanel { Margin = new Thickness(16, 14, 16, 8) };
            top.Children.Add(Ui.T("Add a task", 12, "Text2"));
            launcherField = new TextBox { Classes = { "Field" }, FontSize = 15, Text = draft, Margin = new Thickness(0, 4, 0, 0), Watermark = "Read ch 5 by Friday 3pm" };
            AutomationProperties.SetName(launcherField, "Add a task");
            TextBlock said = Ui.T("Type a task with a day or time, then press Enter", 12, "Text3");
            said.Margin = new Thickness(0, 6, 0, 0);
            launcherField.TextChanged += (s, e) =>
            {
                draft = launcherField.Text;
                if (draft.Trim().Length == 0) { said.Text = "Type a task with a day or time, then press Enter"; return; }
                DueItem guess = Dayline.QuickAdd.Parse(draft, DateTime.Now);
                said.Text = "Enter adds “" + guess.Title + "” to " + guess.List + (guess.Due.HasValue ? ", " + DueList.When(guess, DateTime.Now) : "");
            };
            launcherField.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { Hide(); e.Handled = true; return; }
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                string text = draft.Trim();
                if (text.Length == 0) return;
                draft = "";
                launcherField.Text = "";
                if (TaskAdded != null) TaskAdded(text);
            };
            top.Children.Add(launcherField);
            top.Children.Add(said);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            // Tabs share the width evenly, so the row lines up with the field above.
            var tabs = new UniformGrid { Rows = 1, Columns = LauncherPages.Length, Margin = new Thickness(12, 0, 12, 6) };
            foreach (Page p in LauncherPages)
            {
                Button tab = NavButton(p, PageName(p));
                tab.Margin = new Thickness(1, 0, 1, 0);
                tab.Padding = new Thickness(4, 6, 4, 6);
                tab.HorizontalAlignment = HorizontalAlignment.Stretch;
                tab.HorizontalContentAlignment = HorizontalAlignment.Center;
                ((TextBlock)tab.Content).FontSize = 13;
                tabs.Children.Add(tab);
            }
            DockPanel.SetDock(tabs, Dock.Top);
            root.Children.Add(tabs);

            var foot = new DockPanel { Margin = new Thickness(16, 6, 16, 10) };
            Button full = Ui.Btn("Full window", "SecondaryButton", () => { if (LayoutPicked != null) LayoutPicked("sidebar"); });
            ToolTip.SetTip(full, "Switch to the sidebar layout");
            DockPanel.SetDock(full, Dock.Right);
            foot.Children.Add(full);
            Control status = SyncStatus();
            status.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(status);
            DockPanel.SetDock(foot, Dock.Bottom);
            root.Children.Add(foot);

            var line = new Border { Height = 1 };
            line.SetResourceReference(Border.BackgroundProperty, "Line");
            DockPanel.SetDock(line, Dock.Bottom);
            root.Children.Add(line);
            root.Children.Add(Scroller());
            return root;
        }

        // The launcher opens in the corner above the clock, and tucks away when you click elsewhere.
        void PlaceLauncher()
        {
            MinWidth = 400;
            MinHeight = 480;
            Width = 460;
            Height = 640;
            Rect area = Desktop.WorkArea(this);
            Place(area.Right - Width - 12, area.Bottom - Height - 12);
            wasLauncher = true;
        }

        public void ShowLauncher()
        {
            if (layout != "launcher") return;
            PlaceLauncher();
            if (launcherField != null) Dispatcher.UIThread.Post((() => { launcherField.Focus(); }), Avalonia.Threading.DispatcherPriority.Input);
        }

        void HideLauncherWhenLeft()
        {
            if (layout == "launcher" && page != Page.Welcome && IsVisible && !Program.IsPreview) Hide();
        }

        // Window position in device-independent pixels.
        public void Place(double left, double top)
        {
            double s = RenderScaling > 0 ? RenderScaling : 1;
            Position = new PixelPoint((int)Math.Round(left * s), (int)Math.Round(top * s));
        }

        Control LayoutChoices()
        {
            var grid = new UniformGrid { Columns = layout == "launcher" ? 1 : 3 };
            foreach (string id in Layouts)
            {
                string l = id;
                var card = new StackPanel();
                card.Children.Add(LayoutPicture(id));
                TextBlock name = Ui.T(LayoutName(id), 14, "Text", FontWeight.Medium);
                name.Margin = new Thickness(0, 8, 0, 0);
                card.Children.Add(name);
                card.Children.Add(Ui.Wrapped(Ui.T(LayoutBlurb(id), 12, "Text2")));
                var pick = new RadioButton { Content = card, GroupName = "layout", IsChecked = layout == id, Classes = { "CardChoice" }, Margin = new Thickness(0, 0, 12, 12) };
                AutomationProperties.SetName(pick, LayoutName(id) + " layout");
                pick.Checked += (o, e) => { if (LayoutPicked != null) LayoutPicked(l); };
                grid.Children.Add(pick);
            }
            return grid;
        }

        // A tiny wireframe of each layout.
        static Control LayoutPicture(string id)
        {
            var box = new Grid { Height = 72 };
            var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
            frame.SetResourceReference(Border.BorderBrushProperty, "Line");
            frame.SetResourceReference(Border.BackgroundProperty, "Panel");
            box.Children.Add(frame);
            Func<double, double, double, double, string, Border> block = (x, y, w, h, brush) =>
            {
                var b = new Border { Width = w, Height = h, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(x, y, 0, 0), CornerRadius = new CornerRadius(2) };
                b.SetResourceReference(Border.BackgroundProperty, brush);
                box.Children.Add(b);
                return b;
            };
            if (id == "sidebar")
            {
                block(6, 6, 30, 60, "Hover");
                block(44, 10, 60, 6, "Text3");
                for (int i = 0; i < 4; i++) block(44, 24 + i * 10, 90, 5, "Hover");
            }
            else if (id == "desk")
            {
                frame.SetResourceReference(Border.BackgroundProperty, "Text3");
                block(8, 8, 56, 46, "Panel");
                block(66, 8, 56, 46, "Panel");
                block(124, 12, 14, 8, "Highlight");
                block(124, 22, 14, 8, "Hover");
                block(8, 58, 120, 6, "Hover");
            }
            else
            {
                block(90, 8, 60, 56, "Hover");
                block(94, 12, 52, 6, "Panel");
                block(94, 22, 40, 4, "Text3");
                block(8, 60, 76, 6, "Text3");
            }
            return box;
        }
    }
}
