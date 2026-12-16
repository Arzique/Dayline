using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Dayline
{
    // Small helpers that keep the UI code close to how it read in WPF.
    static class Compat
    {
        // Follows a theme resource, so the element recolors when the theme changes.
        public static void SetResourceReference(this StyledElement e, AvaloniaProperty p, string key)
        {
            e.Bind(p, e.GetResourceObservable(key));
        }
    }

    static class Cursors
    {
        public static readonly Cursor Hand = new Cursor(StandardCursorType.Hand);
        public static readonly Cursor Arrow = new Cursor(StandardCursorType.Arrow);
        public static readonly Cursor IBeam = new Cursor(StandardCursorType.Ibeam);
        public static readonly Cursor SizeAll = new Cursor(StandardCursorType.SizeAll);
    }

    // Line icons drawn as paths on a 24 px grid, so they look the same on Windows and Mac.
    // Keys are the Segoe MDL2 code points the Windows-only version used.
    static class Icons
    {
        public const string ChevronUp = "", ChevronDown = "", Close = "", ChevronLeft = "", ChevronRight = "",
            More = "", Check = "", School = "", Books = "", Add = "", OpenOut = "",
            Calendar = "", Refresh = "", Settings = "", Edit = "", Expand = "", Collapse = "",
            Sun = "", Cloud = "", Rain = "", Snow = "", Storm = "", Fog = "", PartSun = "", Moon = "",
            Search = "", Timer = "", Drag = "";

        static readonly Dictionary<string, string> paths = new Dictionary<string, string>
        {
            { ChevronUp, "M6 15 L12 9 L18 15" },
            { ChevronDown, "M6 9 L12 15 L18 9" },
            { ChevronLeft, "M15 6 L9 12 L15 18" },
            { ChevronRight, "M9 6 L15 12 L9 18" },
            { Close, "M6.5 6.5 L17.5 17.5 M17.5 6.5 L6.5 17.5" },
            { More, "M6 12 L6.01 12 M12 12 L12.01 12 M18 12 L18.01 12" },
            { Check, "M5 12.5 L10 17 L19 7.5" },
            { Add, "M12 5 L12 19 M5 12 L19 12" },
            { OpenOut, "M13 5 L19 5 L19 11 M19 5 L11 13 M16 14 L16 19 L5 19 L5 8 L10 8" },
            { Calendar, "M5 7 L19 7 L19 19 L5 19 Z M5 11 L19 11 M9 4.5 L9 8.5 M15 4.5 L15 8.5" },
            { Refresh, "M18.5 8.5 A7.5 7.5 0 1 0 19.5 13 M19 4 L19 9 L14 9" },
            { Settings, "M4 8 L20 8 M4 16 L20 16 M9 5 L9 11 M15 13 L15 19" },
            { School, "M2.5 9.5 L12 5 L21.5 9.5 L12 14 Z M6.5 11.5 L6.5 16 C9 18.5 15 18.5 17.5 16 L17.5 11.5" },
            { Books, "M5 4.5 L5 19.5 M9 4.5 L9 19.5 M13 5.5 L17 19" },
            { Edit, "M5 19 L5 15.5 L15.5 5 L19 8.5 L8.5 19 Z M13 7.5 L16.5 11" },
            { Expand, "M14 5 L19 5 L19 10 M10 19 L5 19 L5 14 M19 5 L13.5 10.5 M5 19 L10.5 13.5" },
            { Collapse, "M19 5 L14 10 M14 6 L14 10 L18 10 M5 19 L10 14 M10 18 L10 14 L6 14" },
            { Sun, "M12 8.5 A3.5 3.5 0 1 1 11.99 8.5 M12 3 L12 5 M12 19 L12 21 M3 12 L5 12 M19 12 L21 12 M5.6 5.6 L7 7 M17 17 L18.4 18.4 M5.6 18.4 L7 17 M17 7 L18.4 5.6" },
            { Moon, "M19 14.5 A7.5 7.5 0 1 1 9.5 5 A6 6 0 0 0 19 14.5 Z" },
            { Cloud, "M7 18 A4 4 0 0 1 7 10 A5.5 5.5 0 0 1 17.5 10.5 A3.75 3.75 0 0 1 17 18 Z" },
            { PartSun, "M8 6.5 A3 3 0 0 1 12.5 8 M8 2.5 L8 3.5 M3 7.5 L4 7.5 M4.5 4 L5.2 4.7 M8.5 19 A3.5 3.5 0 0 1 8.5 12 A5 5 0 0 1 18 12.5 A3.25 3.25 0 0 1 17.5 19 Z" },
            { Rain, "M7 15 A4 4 0 0 1 7 7 A5.5 5.5 0 0 1 17.5 7.5 A3.75 3.75 0 0 1 17 15 Z M8 18 L7 20.5 M12 18 L11 20.5 M16 18 L15 20.5" },
            { Snow, "M7 14 A4 4 0 0 1 7 6 A5.5 5.5 0 0 1 17.5 6.5 A3.75 3.75 0 0 1 17 14 Z M8 18 L8.01 18 M12 19 L12.01 19 M16 18 L16.01 18 M10 21 L10.01 21 M14 21 L14.01 21" },
            { Storm, "M7 14 A4 4 0 0 1 7 6 A5.5 5.5 0 0 1 17.5 6.5 A3.75 3.75 0 0 1 17 14 Z M12.5 14 L10.5 17.5 L13.5 17.5 L11.5 21" },
            { Fog, "M4 9 L20 9 M6 13 L18 13 M4 17 L20 17" },
            { Search, "M10.5 4.5 A6 6 0 1 1 10.49 4.5 M15 15 L20 20" },
            { Timer, "M12 7.5 A6.5 6.5 0 1 1 11.99 7.5 M12 10.5 L12 14 M10 3.5 L14 3.5" },
            { Drag, "M9 6 L9.01 6 M15 6 L15.01 6 M9 12 L9.01 12 M15 12 L15.01 12 M9 18 L9.01 18 M15 18 L15.01 18" },
        };

        // The icon for a WMO weather code.
        public static string ForWeather(int code, bool night)
        {
            if (code == 0) return night ? Moon : Sun;
            if (code <= 2) return night ? Moon : PartSun;
            if (code == 3) return Cloud;
            if (code == 45 || code == 48) return Fog;
            if (code >= 71 && code <= 77 || code == 85 || code == 86) return Snow;
            if (code >= 95) return Storm;
            if (code >= 51) return Rain;
            return Cloud;
        }

        public static bool Has(string glyph) { return glyph != null && paths.ContainsKey(glyph); }

        // A line icon the size of text at this font size, colored by the theme resource (or the parent's text color).
        public static Control Make(string glyph, double size = 14, string brush = null)
        {
            string data;
            if (!paths.TryGetValue(glyph ?? "", out data)) return new TextBlock { Text = glyph };
            var path = new Path
            {
                Data = Geometry.Parse(data),
                StrokeThickness = glyph == More || glyph == Drag || glyph == Snow ? 2.6 : 1.6,
                StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round,
                Stretch = Stretch.Uniform,
                Width = size, Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            // The path is drawn in a 24 px box; keep its margins by stretching a fixed-size viewbox.
            var box = new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, Child = new Canvas { Width = 24, Height = 24, Children = { path } } };
            path.Width = double.NaN; path.Height = double.NaN; path.Stretch = Stretch.None;
            if (brush != null) path.SetResourceReference(Shape.StrokeProperty, brush);
            else path.Bind(Shape.StrokeProperty, path.GetObservable(Avalonia.Controls.Documents.TextElement.ForegroundProperty));
            return box;
        }
    }
}

namespace Dayline
{
    // Tracks which element has keyboard focus, like WPF's Keyboard.FocusedElement.
    static class Keyboard
    {
        public static Avalonia.Input.IInputElement FocusedElement { get; private set; }

        public static void Init()
        {
            Avalonia.Input.InputElement.GotFocusEvent.AddClassHandler<Avalonia.Input.InputElement>((s, e) => FocusedElement = s);
            Avalonia.Input.InputElement.LostFocusEvent.AddClassHandler<Avalonia.Input.InputElement>((s, e) => { if (FocusedElement == s) FocusedElement = null; });
        }

        public static void Focus(Avalonia.Input.InputElement e) { if (e != null) e.Focus(); }

        public static void ClearFocus()
        {
            var v = FocusedElement as Avalonia.Visual;
            var top = v != null ? Avalonia.Controls.TopLevel.GetTopLevel(v) : null;
            if (top != null && top.FocusManager != null) top.FocusManager.ClearFocus();
        }
    }

    // Tabular figures, so times line up in columns.
    static class Typography
    {
        public static void SetNumeralAlignment(Avalonia.Controls.TextBlock t, object ignored)
        {
            t.FontFeatures = new Avalonia.Media.FontFeatureCollection { Avalonia.Media.FontFeature.Parse("tnum") };
        }
    }

    enum FontNumeralAlignment { Tabular }
}

namespace Dayline
{
    // A clickable link inside a TextBlock: an underlined run in the accent color.
    sealed class Hyperlink : Avalonia.Controls.Documents.InlineUIContainer
    {
        public event EventHandler<Avalonia.Interactivity.RoutedEventArgs> Click;

        public Hyperlink(Avalonia.Controls.Documents.Run run)
        {
            var t = new Avalonia.Controls.TextBlock { Text = run.Text, TextDecorations = Avalonia.Media.TextDecorations.Underline, Cursor = Cursors.Hand };
            t.SetResourceReference(Avalonia.Controls.TextBlock.ForegroundProperty, "Focus");
            t.PointerReleased += (s, e) => { if (Click != null) Click(this, new Avalonia.Interactivity.RoutedEventArgs()); e.Handled = true; };
            Avalonia.Automation.AutomationProperties.SetName(t, run.Text);
            BaselineAlignment = Avalonia.Media.BaselineAlignment.TextBottom;
            Child = t;
        }

        public string Tip { set { Avalonia.Controls.ToolTip.SetTip(Child, value); } }
    }

    static class InlineKit
    {
        public static Avalonia.Controls.Documents.Bold Bold(string text)
        {
            var b = new Avalonia.Controls.Documents.Bold();
            b.Inlines.Add(new Avalonia.Controls.Documents.Run(text));
            return b;
        }
    }
}

namespace Dayline
{
    // A borderless, see-through window that holds one themed card (quick add, routines).
    class CardWindow : Avalonia.Controls.Window
    {
        public CardWindow()
        {
            SystemDecorations = Avalonia.Controls.SystemDecorations.None;
            TransparencyLevelHint = new[] { Avalonia.Controls.WindowTransparencyLevel.Transparent };
            Background = Avalonia.Media.Brushes.Transparent;
            CanResize = false;
        }

        double Scale { get { return RenderScaling > 0 ? RenderScaling : 1; } }
        public double Left { get { return Position.X / Scale; } set { Position = new Avalonia.PixelPoint((int)Math.Round(value * Scale), Position.Y); } }
        public double Top { get { return Position.Y / Scale; } set { Position = new Avalonia.PixelPoint(Position.X, (int)Math.Round(value * Scale)); } }

        // Drag the card by any spot that isn't a button or field.
        protected void DragFrom(Avalonia.Controls.Control c)
        {
            c.PointerPressed += (s, e) => { if (!e.Handled && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };
        }
    }
}
