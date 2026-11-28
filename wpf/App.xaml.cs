using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace FeiyuReader
{
    public partial class App : Application
    {
        /// <summary>浅色 / 深色主题的整套配色（WPF 版用 Brush 动态替换，不需要重绘）。</summary>
        public static readonly Dictionary<string, Color> Light = new Dictionary<string, Color>
        {
            { "BgBrush",     Color.FromRgb(0xF6, 0xF7, 0xF9) },
            { "CardBrush",   Color.FromRgb(0xFF, 0xFF, 0xFF) },
            { "TextBrush",   Color.FromRgb(0x1B, 0x1F, 0x27) },
            { "SubBrush",    Color.FromRgb(0x6B, 0x72, 0x80) },
            { "AccentBrush", Color.FromRgb(0x4D, 0x6B, 0xFE) },
            { "LineBrush",   Color.FromRgb(0xE5, 0xE7, 0xEB) },
            { "HoverBrush",  Color.FromRgb(0xEE, 0xF1, 0xF7) },
            { "MatchBrush",  Color.FromRgb(0xFF, 0xF3, 0xB0) },
            { "SelectBrush", Color.FromRgb(0xCF, 0xE0, 0xFF) },
        };

        public static readonly Dictionary<string, Color> Dark = new Dictionary<string, Color>
        {
            { "BgBrush",     Color.FromRgb(0x16, 0x18, 0x1C) },
            { "CardBrush",   Color.FromRgb(0x1D, 0x21, 0x29) },
            { "TextBrush",   Color.FromRgb(0xE8, 0xEA, 0xED) },
            { "SubBrush",    Color.FromRgb(0x9A, 0xA0, 0xAA) },
            { "AccentBrush", Color.FromRgb(0x6B, 0x86, 0xFF) },
            { "LineBrush",   Color.FromRgb(0x2E, 0x34, 0x40) },
            { "HoverBrush",  Color.FromRgb(0x26, 0x2B, 0x35) },
            { "MatchBrush",  Color.FromRgb(0x4A, 0x3F, 0x00) },
            { "SelectBrush", Color.FromRgb(0x2A, 0x40, 0x66) },
        };

        static App()
        {
            // .NET 8 默认只有 Unicode 编码，GBK/Big5 需要注册代码页提供程序
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        }

        public static void ApplyTheme(bool dark)
        {
            var set = dark ? Dark : Light;
            foreach (var kv in set)
                Current.Resources[kv.Key] = new SolidColorBrush(kv.Value);
        }
    }
}



