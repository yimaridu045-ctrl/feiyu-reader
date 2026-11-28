using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using FeiyuReader.Core;
using Microsoft.Win32;

namespace FeiyuReader
{
    public partial class MainWindow : Window
    {
        private string _path;
        private string _text = "";
        private string _forcedEncoding;
        private bool _dark;
        private double _fontSize = 18;
        private string _fontFamily = "Microsoft YaHei UI";
        private List<string> _chapters = new List<string>();
        private readonly List<Paragraph> _paragraphs = new List<Paragraph>();
        private readonly List<int> _chapterParagraph = new List<int>();
        private List<HistoryEntry> _history = new List<HistoryEntry>();
        private ScrollViewer _sv;
        private bool _scrollingForRestore;

        private static readonly Regex ChapterRe = new Regex(
            @"^(第\s*[0-9零一二三四五六七八九十百千两]+\s*[章节回卷篇部集]|Chapter\s+\d+|序章|序言|楔子|引子|前言|后记|尾声|番外)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public MainWindow()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Closing += OnClosing;
            FillFonts();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _history = HistoryStore.Load();
            try { App.ApplyTheme(false); } catch { }

            // 找到 FlowDocumentScrollViewer 内部的 ScrollViewer，用于进度与还原
            Reader.ApplyTemplate();
            _sv = FindChild<ScrollViewer>(Reader);
            if (_sv != null) _sv.ScrollChanged += OnScrollChanged;

            string[] args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && File.Exists(args[1])) Open(args[1]);
            else if (_history.Count > 0) ShowHistory();
            else SetStatus("把文件拖进来，或点「打开文件」");
        }

        /* ---------------- 打开 ---------------- */

        private void OnOpenClick(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Filter = "可读文件|*.txt;*.log;*.md;*.json;*.xml;*.yml;*.yaml;*.ini;*.csv;*.srt;*.ass;*.vtt;*.lrc;*.html;*.htm;*.docx;*.epub;*.odt;*.rtf;*.cs;*.py;*.js;*.ts;*.java;*.go;*.rs;*.sql|所有文件|*.*"
            };
            if (dlg.ShowDialog() == true) Open(dlg.FileName);
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files != null && files.Length > 0) Open(files[0]);
        }

        private void Open(string path)
        {
            try
            {
                var r = TextExtract.FromFile(path, _forcedEncoding);
                if (r == null || string.IsNullOrEmpty(r.Text))
                {
                    MessageBox.Show(this, "这个文件没读到文本内容。", "肥鱼阅读器");
                    return;
                }

                _path = path;
                _text = r.Text;
                Title = Path.GetFileName(path) + " - 肥鱼阅读器";
                BuildDocument(_text);
                BuildToc(_text);

                long pos = 0;
                foreach (var h in _history)
                    if (string.Equals(h.Path, path, StringComparison.OrdinalIgnoreCase)) { pos = h.Position; break; }

                RestoreScroll(pos);
                SetStatus(Path.GetFileName(path) + "　" + r.Format + "　" + r.Encoding +
                          "　" + FormatKb(new FileInfo(path).Length) + "　" + _chapters.Count + " 章");

                HistoryStore.Touch(_history, path, new FileInfo(path).Length, "text", pos);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "打开失败：" + ex.Message, "肥鱼阅读器");
            }
        }

        /* ---------------- 渲染 ---------------- */

        private void BuildDocument(string text)
        {
            var doc = new FlowDocument
            {
                PagePadding = new Thickness(0),
                FontSize = _fontSize,
                FontFamily = new FontFamily(_fontFamily),
                LineHeight = _fontSize * 1.9
            };

            _paragraphs.Clear();
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

            foreach (var raw in lines)
            {
                var p = new Paragraph
                {
                    Margin = new Thickness(0),
                    TextIndent = 0,
                    FontSize = _fontSize,
                    FontFamily = new FontFamily(_fontFamily)
                };
                p.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
                p.Inlines.Add(new Run(raw.Length == 0 ? " " : raw));

                // 章节标题加粗
                if (raw.Length > 0 && raw.Length <= 60 && ChapterRe.IsMatch(raw.Trim()))
                    p.FontWeight = FontWeights.SemiBold;

                _paragraphs.Add(p);
                doc.Blocks.Add(p);
            }

            Reader.Document = doc;
            UpdateProgress();
        }

        private void BuildToc(string text)
        {
            _chapters.Clear();
            _chapterParagraph.Clear();
            TocList.Items.Clear();

            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length > 0 && line.Length <= 60 && ChapterRe.IsMatch(line))
                {
                    _chapters.Add(line);
                    _chapterParagraph.Add(i);
                    TocList.Items.Add(line);
                }
            }

            TocHead.Text = _chapters.Count > 0 ? "目录 · " + _chapters.Count + " 章" : "目录 · 未识别到章节";
            if (_chapters.Count == 0) TocList.Items.Add("（未识别到章节标题）");
        }

        private void ShowHistory()
        {
            TocList.Items.Clear();
            foreach (var h in _history)
                TocList.Items.Add(h.DisplayName + "　·　" + h.OpenedAt.ToString("MM-dd HH:mm"));
            TocHead.Text = "最近阅读 · " + _history.Count + " 个";
            SetStatus("最近阅读：" + _history.Count + " 个文件，双击继续");
        }

        private void OnTocSelected(object sender, SelectionChangedEventArgs e)
        {
            int idx = TocList.SelectedIndex;
            if (idx < 0) return;

            // 历史模式：打开对应文件
            if (_path == null || _chapters.Count == 0)
            {
                if (idx < _history.Count) Open(_history[idx].Path);
                return;
            }

            if (idx < _chapterParagraph.Count)
            {
                int para = _chapterParagraph[idx];
                if (para >= 0 && para < _paragraphs.Count)
                {
                    _scrollingForRestore = true;
                    try { _paragraphs[para].BringIntoView(); }
                    finally { _scrollingForRestore = false; }
                }
            }
        }

        /* ---------------- 字体 / 主题 ---------------- */

        private void FillFonts()
        {
            var names = Fonts.SystemFontFamilies
                .Select(f => f.Source)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct()
                .OrderBy(n => n, StringComparer.CurrentCulture)
                .ToList();
            FontBox.ItemsSource = names;
            FontBox.SelectedItem = names.Contains(_fontFamily) ? _fontFamily : names.FirstOrDefault();
        }

        private void OnFontChanged(object sender, SelectionChangedEventArgs e)
        {
            if (FontBox.SelectedItem == null) return;
            _fontFamily = FontBox.SelectedItem.ToString();
            ApplyFont();
        }

        private void OnFontMinus(object sender, RoutedEventArgs e) { SetFont(_fontSize - 1); }
        private void OnFontPlus(object sender, RoutedEventArgs e) { SetFont(_fontSize + 1); }

        private void SetFont(double size)
        {
            _fontSize = Math.Max(12, Math.Min(48, size));
            ApplyFont();
        }

        private void ApplyFont()
        {
            if (Reader.Document == null) return;
            foreach (var p in _paragraphs)
            {
                p.FontSize = _fontSize;
                p.FontFamily = new FontFamily(_fontFamily);
            }
            Reader.Document.FontSize = _fontSize;
            Reader.Document.FontFamily = new FontFamily(_fontFamily);
            Reader.Document.LineHeight = _fontSize * 1.9;
        }

        private void OnThemeClick(object sender, RoutedEventArgs e)
        {
            _dark = !_dark;
            App.ApplyTheme(_dark);
            ThemeBtn.Content = _dark ? "浅色" : "深色";
        }

        /* ---------------- 进度 ---------------- */

        private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (_scrollingForRestore) return;
            UpdateProgress();
        }

        private void UpdateProgress()
        {
            if (_sv == null) return;
            double ratio = _sv.ScrollableHeight <= 0 ? 0 : _sv.VerticalOffset / _sv.ScrollableHeight;
            ProgressText.Text = Math.Round(ratio * 100) + "%";
        }

        private void RestoreScroll(long pos)
        {
            if (_sv == null || _sv.ScrollableHeight <= 0) return;
            // 历史位置按 0~100000 的分辨率存
            double ratio = Math.Max(0, Math.Min(1, pos / 100000.0));
            _scrollingForRestore = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { _sv.ScrollToVerticalOffset(_sv.ScrollableHeight * ratio); }
                finally { _scrollingForRestore = false; }
            }), DispatcherPriority.Background);
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_path == null || _sv == null) return;
            try
            {
                double ratio = _sv.ScrollableHeight <= 0 ? 0 : _sv.VerticalOffset / _sv.ScrollableHeight;
                HistoryStore.Touch(_history, _path, new FileInfo(_path).Length, "text", (long)(ratio * 100000));
                HistoryStore.Save(_history);
            }
            catch { }
        }

        /* ---------------- 辅助 ---------------- */

        private void SetStatus(string s) { StatusText.Text = s ?? ""; }

        private static string FormatKb(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB";
        }

        private static T FindChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) return null;
            int n = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < n; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) return t;
                var deep = FindChild<T>(child);
                if (deep != null) return deep;
            }
            return null;
        }
    }
}
