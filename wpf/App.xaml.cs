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

    public partial class App : Application
    {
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

        /// <summary>应用主题：基础色 + 当前配色方案的主色（悬停底色按主色淡化生成）。</summary>
        public static void ApplyTheme(bool dark, int schemeIndex)
        {
            IsDark = dark;
            SchemeIndex = Math.Max(0, Math.Min(Schemes.Length - 1, schemeIndex));

            var baseSet = dark ? DarkBase : LightBase;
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
