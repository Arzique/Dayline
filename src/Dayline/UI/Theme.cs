using System.Linq;
using System.Reflection;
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
using Avalonia.Styling;
using Avalonia.Media.Immutable;

namespace Dayline
{
    public enum SkinId { Classic, Notebook, Departures, Dial, Lyceum, Cards, Route, Chalk, Strip }

    // One look for the app and its widgets: colors for light and dark, fonts, and corner shape.
    // Widget layouts also vary by skin (see WidgetView), so a skin is more than a palette.
    sealed class Skin
    {
        public SkinId Id;
        public string Name, Blurb;
        public string Body = "Segoe UI, SF Pro Text, Helvetica Neue", Display = "Segoe UI, SF Pro Display, Helvetica Neue", Hand = "Segoe UI, SF Pro Text, Helvetica Neue";
        public double Radius = 12;
        public bool Ruled;                      // notebook paper lines behind the card
        public double Frame = 1;                // card border width: the chalkboard's wood frame is thick
        public string FrameLight, FrameDark;    // frame color; the Line color when not set
        public string[] Light, Dark;            // palette, in the order of Keys
        public string[] LightCalendars, DarkCalendars;

        public static readonly string[] Keys =
        {
            "Panel", "Line", "Text", "Text2", "Text3", "Hover", "Surface", "FieldBg", "Primary", "OnPrimary",
            "Focus", "Warn", "Free", "Accent", "OnAccent", "Highlight", "Rule", "Margin"
        };

        public static readonly Skin[] All =
        {
            new Skin
            {
                Id = SkinId.Classic, Name = "Classic", Blurb = "The original Dayline look",
                Light = new[] { "#FAFAF8", "#1A000000", "#1B1C1E", "#4F5258", "#6B6E74", "#0F000000", "#0A000000", "#FFFFFFFF", "#1B1C1E", "#FAFAF8", "#2563C9", "#9A5B00", "#2D7A50", "#2563C9", "#FFFFFF", "#332563C9", "#00000000", "#00000000" },
                Dark = new[] { "#1A1B1E", "#1FFFFFFF", "#F4F4F2", "#B8BABF", "#8C8E94", "#17FFFFFF", "#0FFFFFFF", "#33000000", "#E8E8E4", "#1A1B1E", "#7DB1FF", "#F6B44B", "#6FD3A0", "#7DB1FF", "#1A1B1E", "#337DB1FF", "#00000000", "#00000000" },
                LightCalendars = new[] { "#2563C9", "#12875A", "#B26A00", "#C8443E", "#7A4FD0", "#0E8791" },
                DarkCalendars = new[] { "#7DB1FF", "#5FD3A0", "#F6B44B", "#F78B85", "#BDA1FF", "#56CFD8" }
            },
            new Skin
            {
                Id = SkinId.Notebook, Name = "Notebook", Blurb = "Ruled paper and a highlighter",
                Body = "Sitka Text, Georgia, Iowan Old Style, serif", Display = "Sitka Text, Georgia, Iowan Old Style, serif", Hand = "Ink Free, Segoe Print, Bradley Hand, Noteworthy", Radius = 6, Ruled = true,
                Light = new[] { "#F4F7FB", "#26314A6B", "#1F2F57", "#4A5568", "#6B7280", "#141F2F57", "#0F1F2F57", "#FFFFFFFF", "#1F2F57", "#F4F7FB", "#1F2F57", "#B4232F", "#2F6B4C", "#C8414B", "#FFFFFF", "#F7E474", "#CFDCEC", "#C8414B" },
                Dark = new[] { "#1D2433", "#33A9B8D0", "#DDE6F3", "#AEB9CB", "#8D99AE", "#1AFFFFFF", "#12FFFFFF", "#33000000", "#DDE6F3", "#1D2433", "#9DB8E8", "#FF9AA2", "#7FD1A6", "#E0626D", "#1D2433", "#806B5A12", "#2C3648", "#B84B57" },
                LightCalendars = new[] { "#1F2F57", "#2F6B4C", "#9A5B00", "#B4232F", "#5B3FA0", "#0E6F78" },
                DarkCalendars = new[] { "#9DB8E8", "#7FD1A6", "#F2C26B", "#FF9AA2", "#C4B0FF", "#73D2DA" }
            },
            new Skin
            {
                Id = SkinId.Departures, Name = "Departures", Blurb = "A station board with leave-by times",
                Body = "Bahnschrift, DIN Alternate, Avenir Next Condensed, Segoe UI, Helvetica Neue", Display = "Bahnschrift, DIN Alternate, Avenir Next Condensed, Segoe UI, Helvetica Neue", Hand = "Bahnschrift, DIN Alternate, Avenir Next Condensed, Segoe UI, Helvetica Neue", Radius = 10,
                Light = new[] { "#F2F4F7", "#2613294B", "#13294B", "#3D5274", "#5A6B86", "#1413294B", "#0D13294B", "#FFFFFFFF", "#13294B", "#FFFFFF", "#13294B", "#A15C00", "#1E7A4F", "#FFC72C", "#13294B", "#FFC72C", "#00000000", "#00000000" },
                Dark = new[] { "#13294B", "#3324406B", "#F4F6F8", "#C9D5E6", "#8DA2C0", "#1FFFFFFF", "#0E1F3A", "#330E1F3A", "#FFC72C", "#13294B", "#FFC72C", "#FFC72C", "#7FE0B0", "#FFC72C", "#13294B", "#FFC72C", "#00000000", "#00000000" },
                LightCalendars = new[] { "#13294B", "#1E7A4F", "#A15C00", "#B23A3A", "#5B3FA0", "#0E6F78" },
                DarkCalendars = new[] { "#FFC72C", "#7FE0B0", "#8FD3F0", "#FF9E9E", "#C9B8FF", "#F4F6F8" }
            },
            new Skin
            {
                Id = SkinId.Dial, Name = "Day dial", Blurb = "Your day as a ring around the clock",
                Body = "Segoe UI Variable Text, Segoe UI, SF Pro Text, Helvetica Neue", Display = "Segoe UI Variable Display, Segoe UI, SF Pro Display, Helvetica Neue", Hand = "Segoe UI Variable Text, Segoe UI, SF Pro Text, Helvetica Neue", Radius = 14,
                Light = new[] { "#EEF2F6", "#33FFFFFF", "#1B1F24", "#3E4852", "#55606C", "#0F000000", "#0A000000", "#FFFFFFFF", "#1B1F24", "#FFFFFF", "#4C5BD4", "#A14A00", "#2F7A50", "#4C5BD4", "#FFFFFF", "#334C5BD4", "#D5DCE3", "#00000000" },
                Dark = new[] { "#1C2128", "#1FFFFFFF", "#EEF1F5", "#B9C2CC", "#8F99A5", "#17FFFFFF", "#0FFFFFFF", "#33000000", "#EEF1F5", "#1C2128", "#8E9BFF", "#F2B35E", "#6FD3A0", "#8E9BFF", "#1C2128", "#338E9BFF", "#2E3540", "#00000000" },
                LightCalendars = new[] { "#4C5BD4", "#1C8C8C", "#C77A00", "#B5406A", "#6B3FC0", "#2F7A50" },
                DarkCalendars = new[] { "#8E9BFF", "#4FC9C9", "#F2B35E", "#F08CB0", "#B79CFF", "#6FD3A0" }
            },
            new Skin
            {
                Id = SkinId.Lyceum, Name = "Lyceum", Blurb = "Matches your Lyceum study apps",
                Body = "Segoe UI Variable Text, Segoe UI, SF Pro Text, Helvetica Neue", Display = "Segoe UI Variable Display, Segoe UI, SF Pro Display, Helvetica Neue", Hand = "Segoe UI Variable Text, Segoe UI, SF Pro Text, Helvetica Neue", Radius = 12,
                Light = new[] { "#F7F5FC", "#1F2A2140", "#1E1B2E", "#4A4560", "#6A6580", "#0F2A2140", "#0C6D4FD6", "#FFFFFFFF", "#6D4FD6", "#FFFFFF", "#6D4FD6", "#A3456E", "#2D7A5A", "#6D4FD6", "#FFFFFF", "#266D4FD6", "#00000000", "#00000000" },
                Dark = new[] { "#17151F", "#2E2A3E", "#ECEAF4", "#C4C0D6", "#A19DB5", "#17FFFFFF", "#221F2E", "#33000000", "#A78BFA", "#17151F", "#A78BFA", "#F9A8D4", "#6EE7B7", "#A78BFA", "#17151F", "#3B2F66", "#00000000", "#00000000" },
                LightCalendars = new[] { "#6D4FD6", "#1F7A9A", "#A86A12", "#A3456E", "#2D7A5A", "#5A5470" },
                DarkCalendars = new[] { "#A78BFA", "#8FD3F0", "#E6C38A", "#F9A8D4", "#6EE7B7", "#C4C0D6" }
            }
        };

        public static readonly Skin[] More =
        {
            new Skin
            {
                Id = SkinId.Cards, Name = "Index cards", Blurb = "Typed 3x5 cards, red ribbon ink",
                Body = "Consolas, Cascadia Mono, Menlo, SF Mono, monospace", Display = "Consolas, Cascadia Mono, Menlo, SF Mono, monospace", Hand = "Consolas, Cascadia Mono, Menlo, SF Mono, monospace", Radius = 4,
                Light = new[] { "#FBF8F1", "#262A2622", "#2A2622", "#5E574F", "#7A7268", "#122A2622", "#F1ECE1", "#FFFFFFFF", "#2A2622", "#FBF8F1", "#B3362F", "#B3362F", "#4F7A5A", "#B3362F", "#FBF8F1", "#26B3362F", "#DCE3EC", "#D98C86" },
                Dark = new[] { "#2B2723", "#33F1ECE4", "#F1ECE4", "#CFC6BA", "#A39B90", "#17FFFFFF", "#352F2A", "#33000000", "#F1ECE4", "#2B2723", "#E8837B", "#E8837B", "#8DC49A", "#E8837B", "#2B2723", "#33E8837B", "#3A3530", "#A8554F" },
                LightCalendars = new[] { "#2A2622", "#B3362F", "#4F7A5A", "#8A5A1E", "#3F5E8C", "#6B4A8A" },
                DarkCalendars = new[] { "#F1ECE4", "#E8837B", "#8DC49A", "#E2B36E", "#9BB8E3", "#C4A8E6" }
            },
            new Skin
            {
                Id = SkinId.Route, Name = "Campus route", Blurb = "Your day as walks, leave-by in green",
                Body = "Segoe UI Variable Text, Segoe UI, SF Pro Text, Helvetica Neue", Display = "Segoe UI Variable Display, Segoe UI, SF Pro Display, Helvetica Neue", Hand = "Segoe UI Variable Text, Segoe UI, SF Pro Text, Helvetica Neue", Radius = 16,
                Light = new[] { "#FAFAF7", "#141E241E", "#1E241E", "#4A5249", "#5C635B", "#0F1E241E", "#ECEEE7", "#FFFFFFFF", "#1E241E", "#FAFAF7", "#2F7D5B", "#A3591E", "#2F7D5B", "#2F7D5B", "#FFFFFF", "#262F7D5B", "#DCE0D6", "#00000000" },
                Dark = new[] { "#1B211D", "#1FFFFFFF", "#EEF1EC", "#C2C9C0", "#97A095", "#17FFFFFF", "#252C27", "#33000000", "#EEF1EC", "#1B211D", "#6CC79A", "#F0B27A", "#6CC79A", "#6CC79A", "#1B211D", "#336CC79A", "#2E3630", "#00000000" },
                LightCalendars = new[] { "#2F7D5B", "#4A5249", "#A3591E", "#2E6A8C", "#7A4F8C", "#8C7A2E" },
                DarkCalendars = new[] { "#6CC79A", "#C2C9C0", "#F0B27A", "#8EC3E0", "#C9A6DB", "#D9C77A" }
            },
            new Skin
            {
                Id = SkinId.Chalk, Name = "Chalkboard", Blurb = "Green slate, wood frame, yellow chalk",
                Body = "Segoe UI Variable Text, Segoe UI, SF Pro Text, Helvetica Neue", Display = "Segoe Print, Ink Free, Chalkboard SE, Chalkboard, Noteworthy", Hand = "Segoe Print, Ink Free, Chalkboard SE, Chalkboard, Noteworthy", Radius = 8, Frame = 6,
                FrameLight = "#6B5440", FrameDark = "#5A4634",
                Light = new[] { "#2F403A", "#1FE9EDE6", "#EEF2EB", "#B9C4BD", "#98A59D", "#1AFFFFFF", "#384A43", "#26000000", "#F2D06B", "#2F403A", "#F2D06B", "#F2A06B", "#9FD8B0", "#F2D06B", "#2F403A", "#26F2D06B", "#00000000", "#00000000" },
                Dark = new[] { "#263430", "#1AE9EDE6", "#E9EDE6", "#A9B5AE", "#87958D", "#17FFFFFF", "#2E3E39", "#33000000", "#F2D06B", "#263430", "#F2D06B", "#F2A06B", "#9FD8B0", "#F2D06B", "#263430", "#26F2D06B", "#00000000", "#00000000" },
                LightCalendars = new[] { "#F2D06B", "#9FD8B0", "#F5F5F0", "#F2A6A6", "#A6C8F2", "#D8B0F2" },
                DarkCalendars = new[] { "#F2D06B", "#9FD8B0", "#E9EDE6", "#F2A6A6", "#A6C8F2", "#D8B0F2" }
            },
            new Skin
            {
                Id = SkinId.Strip, Name = "Day strip", Blurb = "The day as a ruler, true to the clock",
                Body = "Segoe UI Variable Text, Segoe UI, SF Pro Text, Helvetica Neue", Display = "Segoe UI Variable Display, Segoe UI, SF Pro Display, Helvetica Neue", Hand = "Segoe UI Variable Text, Segoe UI, SF Pro Text, Helvetica Neue", Radius = 16,
                Light = new[] { "#F5F7FA", "#14111827", "#111827", "#4B5565", "#6B7487", "#0F111827", "#ECEFF4", "#FFFFFFFF", "#2B5FD9", "#FFFFFF", "#1E4FC0", "#B4532A", "#2F7A50", "#2B5FD9", "#FFFFFF", "#1F2B5FD9", "#DDE3EC", "#00000000" },
                Dark = new[] { "#151A23", "#1FFFFFFF", "#EEF1F5", "#BCC4D1", "#8F99A8", "#17FFFFFF", "#1F2632", "#33000000", "#7BA2FF", "#151A23", "#7BA2FF", "#F2A97A", "#6FD3A0", "#7BA2FF", "#151A23", "#337BA2FF", "#2A3342", "#00000000" },
                LightCalendars = new[] { "#2B5FD9", "#2F7A50", "#B4532A", "#7A4FD0", "#0E8791", "#4B5565" },
                DarkCalendars = new[] { "#7BA2FF", "#6FD3A0", "#F2A97A", "#BDA1FF", "#56CFD8", "#BCC4D1" }
            }
        };

        public static Skin Find(string name)
        {
            foreach (Skin s in All.Concat(More)) if (string.Equals(s.Id.ToString(), name, System.StringComparison.OrdinalIgnoreCase)) return s;
            return All[0];
        }
    }

    static class ThemeKit
    {
        public static bool IsDark;
        public static Skin Current = Skin.All[0];

        public static bool SystemIsDark()
        {
            var app = Application.Current;
            if (app == null) return false;
            ThemeVariant v = app.PlatformSettings != null ? (app.PlatformSettings.GetColorValues().ThemeVariant == Avalonia.Platform.PlatformThemeVariant.Dark ? ThemeVariant.Dark : ThemeVariant.Light) : app.ActualThemeVariant;
            return v == ThemeVariant.Dark;
        }

        public static void Apply(bool dark, double panelOpacity)
        {
            Apply(Current, dark, panelOpacity);
        }

        public static void Apply(Skin skin, bool dark, double panelOpacity)
        {
            Current = skin;
            IsDark = dark;
            IResourceDictionary r = Application.Current.Resources;
            Application.Current.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
            string[] set = dark ? skin.Dark : skin.Light;
            for (int i = 0; i < Skin.Keys.Length; i++) r[Skin.Keys[i]] = Brush(set[i]);

            Color paper = ((SolidColorBrush)r["Panel"]).Color;
            r["Transparent"] = Brushes.Transparent;
            r["AppBg"] = new SolidColorBrush(paper);
            r["PaperColor"] = paper;
            if (skin.Ruled)
            {
                // Ruled lines every 32 px, drawn into the background so text rows can sit on them.
                var lines = new DrawingBrush
                {
                    TileMode = TileMode.Tile,
                    DestinationRect = new RelativeRect(0, 0, 32, 32, RelativeUnit.Absolute),
                    SourceRect = new RelativeRect(0, 0, 32, 32, RelativeUnit.Absolute),
                    Drawing = new DrawingGroup
                    {
                        Children =
                        {
                            new GeometryDrawing { Brush = new SolidColorBrush(paper), Geometry = new RectangleGeometry(new Rect(0, 0, 32, 32)) },
                            new GeometryDrawing { Brush = (IBrush)r["Rule"], Geometry = new RectangleGeometry(new Rect(0, 31, 32, 1)) }
                        }
                    },
                    Opacity = panelOpacity
                };
                r["Panel"] = lines;
            }
            else
            {
                r["Panel"] = new SolidColorBrush(paper) { Opacity = panelOpacity };
            }
            r["BodyFont"] = new FontFamily(skin.Body);
            r["DisplayFont"] = new FontFamily(skin.Display);
            r["HandFont"] = new FontFamily(skin.Hand);
            r["CardRadius"] = new CornerRadius(skin.Radius);
            string frame = dark ? skin.FrameDark : skin.FrameLight;
            r["Frame"] = frame != null ? Brush(frame) : r["Line"];
            r["Free"] = r["Text3"];         // free time stays quiet in every theme: muted, never green
            // A solid surface for pop-up menus and dialogs: never see-through, whatever the widget opacity.
            r["MenuBg"] = new SolidColorBrush(Mix(paper, ((SolidColorBrush)r["Text"]).Color, dark ? 0.06 : 0.0));

            // Interaction states, worked out from each palette so every theme gets solid, matching tones:
            // a soft accent tint for "you are here", a firmer gray for a press, and a primary that shifts
            // toward its label color on hover instead of fading out.
            Color text = ((SolidColorBrush)r["Text"]).Color, accent = ((SolidColorBrush)r["Accent"]).Color;
            Color primary = ((SolidColorBrush)r["Primary"]).Color, onPrimary = ((SolidColorBrush)r["OnPrimary"]).Color;
            r["Selected"] = new SolidColorBrush(Mix(paper, accent, dark ? 0.20 : 0.10));
            r["Pressed"] = new SolidColorBrush(Mix(paper, text, dark ? 0.16 : 0.11));
            // Surface can be see-through; lay it on the paper first so the mix is the color you actually see.
            Color surface = paper;
            if (r["Surface"] is SolidColorBrush sb) surface = Mix(paper, Color.FromRgb(sb.Color.R, sb.Color.G, sb.Color.B), sb.Color.A / 255.0 * sb.Opacity);
            r["ButtonHover"] = new SolidColorBrush(Mix(surface, text, dark ? 0.09 : 0.06));
            r["ButtonPressed"] = new SolidColorBrush(Mix(surface, text, dark ? 0.15 : 0.11));
            r["PrimaryHover"] = new SolidColorBrush(Mix(primary, onPrimary, 0.12));
            r["PrimaryPressed"] = new SolidColorBrush(Mix(primary, text == onPrimary ? paper : text, 0.18));
        }

        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }

        public static IBrush Calendar(int index)
        {
            string[] set = IsDark ? Current.DarkCalendars : Current.LightCalendars;
            return Brush(set[index % set.Length]);
        }

        public static SolidColorBrush Brush(string hex)
        {
            return new SolidColorBrush(Color.Parse(hex));
        }

        public static IBrush Res(string key)
        {
            object v;
            return Application.Current.Resources.TryGetResource(key, null, out v) ? v as IBrush : null;
        }
    }

    static class Ui
    {
        public static TextBlock T(string text, double size, string brush, FontWeight? weight = null)
        {
            // Two weights only: regular and medium.
            FontWeight w = weight ?? FontWeight.Normal;
            if ((int)w > 500) w = FontWeight.Medium;
            var t = new TextBlock { Text = text, FontSize = size, FontWeight = w };
            if (brush != null) t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return t;
        }

        public static TextBlock Wrapped(TextBlock t, int maxLines = 0, double lineHeight = 0)
        {
            t.TextWrapping = TextWrapping.Wrap;
            if (maxLines > 0)
            {
                t.LineHeight = lineHeight;
                t.MaxLines = maxLines;
                t.TextTrimming = TextTrimming.CharacterEllipsis;
            }
            return t;
        }

        public static Button Btn(string text, string style, System.Action click)
        {
            var b = new Button { Content = style == "IconButton" && Icons.Has(text) ? (object)Icons.Make(text, 14) : text };
            b.Classes.Add(style);
            if (click != null) b.Click += (s, e) => click();
            return b;
        }
    }
}
