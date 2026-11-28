using System;
using System.Windows;
using System.Windows.Media;

namespace FeiyuReader
{
    /// <summary>一套配色方案（浅色/深色各一个主色）。</summary>
    public sealed class ColorScheme
    {
        public string Name { get; set; }
        public Color LightAccent { get; set; }
        public Color DarkAccent { get; set; }
    }

    /// <summary>一套背景方案（浅色/深色各自的底色与卡片色）。</summary>
    public sealed class BgPalette
    {
        public string Name { get; set; }
        public Color LightBg { get; set; }
        public Color LightCard { get; set; }
        public Color LightLine { get; set; }
        public Color DarkBg { get; set; }
        public Color DarkCard { get; set; }
        public Color DarkLine { get; set; }
    }

    public partial class App : Application
    {
        public static readonly BgPalette[] Palettes =
        {
            new BgPalette { Name = "经典白", LightBg = Hex("F6F7F9"), LightCard = Hex("FFFFFF"), LightLine = Hex("E5E7EB"),
                            DarkBg = Hex("16181C"), DarkCard = Hex("1D2129"), DarkLine = Hex("2E3440") },
            new BgPalette { Name = "羊皮纸", LightBg = Hex("F3EADA"), LightCard = Hex("FBF5E7"), LightLine = Hex("E6D9C3"),
                            DarkBg = Hex("221C16"), DarkCard = Hex("2C2520"), DarkLine = Hex("3F372E") },
            new BgPalette { Name = "护眼绿", LightBg = Hex("E7F0E3"), LightCard = Hex("F5F9F2"), LightLine = Hex("D5E3CE"),
                            DarkBg = Hex("151C17"), DarkCard = Hex("1D2620"), DarkLine = Hex("2F3B32") },
            new BgPalette { Name = "冷雾蓝", LightBg = Hex("E9EEF5"), LightCard = Hex("F7FAFD"), LightLine = Hex("D8E1EC"),
                            DarkBg = Hex("131A24"), DarkCard = Hex("1B2431"), DarkLine = Hex("2C3A4C") },
            new BgPalette { Name = "纯白", LightBg = Hex("FFFFFF"), LightCard = Hex("FFFFFF"), LightLine = Hex("E8E8E8"),
                            DarkBg = Hex("0E0E10"), DarkCard = Hex("17171A"), DarkLine = Hex("2A2A2E") },
        };

        public static int PaletteIndex = 0;
        public static readonly ColorScheme[] Schemes =
        {
            new ColorScheme { Name = "深海蓝", LightAccent = Hex("4D6BFE"), DarkAccent = Hex("6B86FF") },
            new ColorScheme { Name = "松石绿", LightAccent = Hex("1D9A87"), DarkAccent = Hex("35C3AC") },
            new ColorScheme { Name = "琥珀橙", LightAccent = Hex("D97706"), DarkAccent = Hex("F0A03C") },
            new ColorScheme { Name = "玫瑰红", LightAccent = Hex("C8335E"), DarkAccent = Hex("EE5C86") },
            new ColorScheme { Name = "紫罗兰", LightAccent = Hex("6D4AFF"), DarkAccent = Hex("9377FF") },
            new ColorScheme { Name = "石墨灰", LightAccent = Hex("4B5563"), DarkAccent = Hex("9AA3AF") },
        };

        public static int SchemeIndex = 0;
        public static bool IsDark = false;

        static App()
        {
            // .NET 8 默认只有 Unicode 编码，GBK/Big5 需要注册代码页提供程序
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        }

        /// <summary>浅色/深色的基础配色（主色由配色方案覆盖）。</summary>
        private static readonly System.Collections.Generic.Dictionary<string, Color> LightBase =
            new System.Collections.Generic.Dictionary<string, Color>
        {
            { "BgBrush",    Hex("F6F7F9") },
            { "CardBrush",  Hex("FFFFFF") },
            { "TextBrush",  Hex("1B1F27") },
            { "SubBrush",   Hex("6B7280") },
            { "LineBrush",  Hex("E5E7EB") },
            { "MatchBrush", Hex("FFF3B0") },
            { "SelectBrush",Hex("CFE0FF") },
        };

        private static readonly System.Collections.Generic.Dictionary<string, Color> DarkBase =
            new System.Collections.Generic.Dictionary<string, Color>
        {
            { "BgBrush",    Hex("16181C") },
            { "CardBrush",  Hex("1D2129") },
            { "TextBrush",  Hex("E8EAED") },
            { "SubBrush",   Hex("9AA0AA") },
            { "LineBrush",  Hex("2E3440") },
            { "MatchBrush", Hex("4A3F00") },
            { "SelectBrush",Hex("2A4066") },
        };

        public static void ApplyTheme(bool dark) { ApplyTheme(dark, SchemeIndex); }

        public static void ApplyTheme(bool dark, int schemeIndex) { ApplyTheme(dark, schemeIndex, PaletteIndex); }

        public static void ApplyTheme(bool dark, int schemeIndex, int paletteIndex)
        {
            PaletteIndex = Math.Max(0, Math.Min(Palettes.Length - 1, paletteIndex));
            ApplyThemeCore(dark, schemeIndex);
        }

        /// <summary>应用主题：背景方案 + 配色方案主色（悬停底色、图标底衬按主色混合生成）。</summary>
        private static void ApplyThemeCore(bool dark, int schemeIndex)
        {
            IsDark = dark;
            SchemeIndex = Math.Max(0, Math.Min(Schemes.Length - 1, schemeIndex));

            var baseSet = dark ? DarkBase : LightBase;
            var pal = Palettes[PaletteIndex];
            // 背景方案覆盖底色
            baseSet = new System.Collections.Generic.Dictionary<string, Color>(baseSet);
            baseSet["BgBrush"] = dark ? pal.DarkBg : pal.LightBg;
            baseSet["CardBrush"] = dark ? pal.DarkCard : pal.LightCard;
            baseSet["LineBrush"] = dark ? pal.DarkLine : pal.LightLine;

            var scheme = Schemes[SchemeIndex];
            Color accent = dark ? scheme.DarkAccent : scheme.LightAccent;

            var res = Current.Resources;
            foreach (var kv in baseSet) res[kv.Key] = new SolidColorBrush(kv.Value);

            res["AccentBrush"] = new SolidColorBrush(accent);

            // 悬停/选中底色：卡片色与主色混合，保证整窗观感统一
            Color card = baseSet["CardBrush"];
            res["HoverBrush"] = new SolidColorBrush(Blend(card, accent, dark ? 0.22 : 0.10));

            // 顶部标题旁的图标底衬：主色淡化
            res["LogoBackBrush"] = new SolidColorBrush(Blend(card, accent, dark ? 0.30 : 0.14));
        }

        private static Color Blend(Color a, Color b, double t)
        {
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            return Color.FromRgb(
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        private static Color Hex(string hex)
        {
            return Color.FromRgb(
                Convert.ToByte(hex.Substring(0, 2), 16),
                Convert.ToByte(hex.Substring(2, 2), 16),
                Convert.ToByte(hex.Substring(4, 2), 16));
        }
    }
}

