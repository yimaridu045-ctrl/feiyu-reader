using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FeiyuReader.Core;
using Microsoft.Win32;

namespace FeiyuReader
{
    public partial class MainWindow : Window
    {
        private static readonly string[] ImageExts =
            { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".ico" };

        private readonly List<HistoryEntry> _history = new List<HistoryEntry>();
        private readonly List<Paragraph> _paragraphs = new List<Paragraph>();
        private readonly List<int> _chapterParagraph = new List<int>();
        private SearchResult _search;
        private string _imageDir;
        private string[] _imageFiles = new string[0];
        private int _imageIndex = -1;

        private string _path;
        private string _text = "";
        private string _forcedEncoding = "auto";
        private bool _imageMode;
        private bool _dark;
        private double _fontSize = 18;
        private string _fontFamily = "Microsoft YaHei UI";
        private ScrollViewer _sv;
        private bool _suppressScrollTrack;
        private bool _suppressComboEvents;
        private double _imgScale = 1;
        private Point _imgOrigin;
        private Point _imgPanStart;
        private bool _imgDragging;

        private static readonly Regex ChapterRe = new Regex(
            @"^(第\s*[0-9零一二三四五六七八九十百千两]+\s*[章节回卷篇部集]|Chapter\s+\d+|序章|序言|楔子|引子|前言|后记|尾声|番外)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public MainWindow()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Closing += OnClosing;
            FillFonts();
            FillEncodings();
        }

        /* ================= 启动 ================= */

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            LoadConfig();
            try { App.ApplyTheme(_dark); ThemeBtn.Content = _dark ? "浅色" : "深色"; } catch { }
            foreach (var h in HistoryStore.Load()) _history.Add(h);

            Reader.ApplyTemplate();
            _sv = FindChild<ScrollViewer>(Reader);
            if (_sv != null) _sv.ScrollChanged += OnScrollChanged;
            Reader.SizeChanged += (s2, e2) => FitDocumentWidth();

            string[] args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && File.Exists(args[1])) Open(args[1]);
            else if (_history.Count > 0) ShowHistory();
            else SetStatus("把文件拖进来，或点「打开文件」；Ctrl+O 打开、Ctrl+F 搜索");
        }

        /* ================= 打开文件 / 图片 ================= */

        private void OnOpenClick(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Filter = "可读文件|*.txt;*.log;*.md;*.json;*.xml;*.yml;*.yaml;*.ini;*.csv;*.srt;*.ass;*.vtt;*.lrc;" +
                         "*.html;*.htm;*.xhtml;*.docx;*.epub;*.odt;*.rtf;*.cs;*.py;*.js;*.ts;*.java;*.go;*.rs;*.sql;" +
                         "*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.tif;*.tiff|所有文件|*.*"
            };
            if (dlg.ShowDialog() == true) Open(dlg.FileName);
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files != null && files.Length > 0) Open(files[0]);
        }

        private static bool IsImage(string path)
        {
            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            return ImageExts.Contains(ext);
        }

        private void Open(string path)
        {
            try
            {
                if (IsImage(path)) { OpenImage(path); return; }

                var r = TextExtract.FromFile(path, _forcedEncoding);
                if (r == null || string.IsNullOrEmpty(r.Text))
                {
                    MessageBox.Show(this, "这个文件没读到文本内容。", "肥鱼阅读器");
                    return;
                }

                _path = path;
                _text = r.Text;
                _imageMode = false;
                Reader.Visibility = Visibility.Visible;
                ImageView.Visibility = Visibility.Collapsed;
                Title = Path.GetFileName(path) + " - 肥鱼阅读器";
                BuildDocument(_text);
                BuildToc(_text);
                FitDocumentWidth();

                long pos = HistoryPosition(path);
                RestoreScroll(pos);
                SetStatus(Path.GetFileName(path) + "　" + r.Format + "　" + r.Encoding + "　" +
                          FormatSize(new FileInfo(path).Length) + "　" + CountChapters() + " 章");

                HistoryStore.Touch(_history, path, new FileInfo(path).Length, "text", pos);
                HistoryStore.Save(_history);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "打开失败：" + ex.Message, "肥鱼阅读器");
            }
        }

        private int CountChapters() { return _chapterParagraph.Count; }

        private void OpenImage(string path)
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(path);
                bmp.EndInit();
                bmp.Freeze();

                _path = path;
                _imageMode = true;
                _imageDir = Path.GetDirectoryName(path);
                _imageFiles = Directory.GetFiles(_imageDir)
                    .Where(p => ImageExts.Contains((Path.GetExtension(p) ?? "").ToLowerInvariant()))
                    .OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray();
                _imageIndex = Array.FindIndex(_imageFiles, p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));

                ImageView.Source = bmp;
                Reader.Visibility = Visibility.Collapsed;
                ImageView.Visibility = Visibility.Visible;
                FitImage();
                Title = Path.GetFileName(path) + " - 肥鱼阅读器";

                BuildImageList(path);
                SetStatus(Path.GetFileName(path) + "　图片　" + bmp.PixelWidth + "×" + bmp.PixelHeight +
                          "　" + (_imageIndex + 1) + "/" + _imageFiles.Length + "　" +
                          FormatSize(new FileInfo(path).Length));
                ProgressText.Text = Math.Round(_imgScale * 100) + "%";

                HistoryStore.Touch(_history, path, new FileInfo(path).Length, "image", 0);
                HistoryStore.Save(_history);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "图片打开失败：" + ex.Message, "肥鱼阅读器");
            }
        }

        /* ================= 渲染 ================= */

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
                    FontSize = _fontSize,
                    FontFamily = new FontFamily(_fontFamily)
                };
                p.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
                p.Inlines.Add(new Run(raw.Length == 0 ? " " : raw));
                if (raw.Length > 0 && raw.Length <= 60 && ChapterRe.IsMatch(raw.Trim()))
                    p.FontWeight = FontWeights.SemiBold;

                _paragraphs.Add(p);
                doc.Blocks.Add(p);
            }

            Reader.Document = doc;
            UpdateProgress();
        }

        private void FitDocumentWidth()
        {
            if (Reader.Document == null) return;
            double w = Reader.ActualWidth - 90;
            if (w < 200) w = 200;
            Reader.Document.PageWidth = w;
            Reader.Document.ColumnWidth = w;
        }

        private void BuildToc(string text)
        {
            _chapterParagraph.Clear();
            TocList.Items.Clear();

            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length > 0 && line.Length <= 60 && ChapterRe.IsMatch(line))
                {
                    _chapterParagraph.Add(i);
                    TocList.Items.Add(line);
                }
            }

            TocHead.Text = _chapterParagraph.Count > 0
                ? "目录 · " + _chapterParagraph.Count + " 章"
                : "目录 · 未识别到章节";
            if (_chapterParagraph.Count == 0) TocList.Items.Add("（未识别到章节标题）");
        }

        private void BuildImageList(string path)
        {
            TocList.Items.Clear();
            foreach (var f in _imageFiles) TocList.Items.Add(Path.GetFileName(f));
            TocHead.Text = "同目录图片 · " + _imageFiles.Length + " 张";
            TocList.SelectedIndex = _imageIndex;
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
            if (idx < 0 || _search != null) return;

            if (_imageMode && idx < _imageFiles.Length)
            {
                if (!string.Equals(_imageFiles[idx], _path, StringComparison.OrdinalIgnoreCase))
                    Open(_imageFiles[idx]);
                return;
            }
            if (_path == null) { if (idx < _history.Count) Open(_history[idx].Path); return; }
            if (idx < _chapterParagraph.Count && _chapterParagraph[idx] < _paragraphs.Count)
            {
                _suppressScrollTrack = true;
                try { _paragraphs[_chapterParagraph[idx]].BringIntoView(); }
                finally { _suppressScrollTrack = false; }
            }
        }

        private void OnTocDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount < 2) return;
            int idx = TocList.SelectedIndex;
            if (_search != null && idx >= 0 && idx < _search.Hits.Count)
                Process.Start(new ProcessStartInfo(_search.Hits[idx].Url) { UseShellExecute = true })?.Dispose();
        }

        /* ================= 联网搜索 ================= */

        private async void OnSearchClick(object sender, RoutedEventArgs e) { await DoSearch(); }

        private async void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { await DoSearch(); e.Handled = true; }
            else if (e.Key == Key.Escape) { SearchBox.Text = ""; e.Handled = true; }
        }

        private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
        {
            SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        private async Task DoSearch()
        {
            string q = (SearchBox.Text ?? "").Trim();
            if (q.Length == 0) return;

            SetStatus("正在搜索：" + q + " …");
            SearchBtn.IsEnabled = false;
            try
            {
                var res = await Task.Run(() => Search.Query(q, LoadProxy(), LoadSerperKey()));
                _search = res;
                TocList.Items.Clear();
                foreach (var h in res.Hits) TocList.Items.Add(h.ToString());
                if (res.Hits.Count == 0) TocList.Items.Add("（没有结果，可点「浏览器」）");
                TocHead.Text = "结果 " + res.Hits.Count + " 条" + (string.IsNullOrEmpty(res.Provider) ? "" : " · " + res.Provider);
                SetStatus(string.IsNullOrEmpty(res.Error) ? ("找到 " + res.Hits.Count + " 条") : res.Error);
            }
            catch (Exception ex)
            {
                SetStatus("搜索失败：" + ex.Message);
            }
            finally { SearchBtn.IsEnabled = true; }
        }

        private void OnBrowserClick(object sender, RoutedEventArgs e)
        {
            string q = (SearchBox.Text ?? "").Trim();
            if (q.Length == 0) return;
            Process.Start(new ProcessStartInfo(Search.BrowserUrl(q)) { UseShellExecute = true })?.Dispose();
        }

        /* ================= 图片交互 ================= */

        private void FitImage()
        {
            ImageView.Stretch = Stretch.Uniform;
            _imgScale = 1;
            ImgScale.ScaleX = ImgScale.ScaleY = 1;
            ImgOffset.X = ImgOffset.Y = 0;
        }

        private void OnImageWheel(object sender, MouseWheelEventArgs e)
        {
            if (!_imageMode) return;
            var pos = e.GetPosition(ImageView);
            double k = e.Delta > 0 ? 1.12 : 1 / 1.12;
            double newScale = Math.Max(0.05, Math.Min(16, _imgScale * k));
            k = newScale / _imgScale;

            ImgOffset.X = pos.X + (ImgOffset.X - pos.X) * k;
            ImgOffset.Y = pos.Y + (ImgOffset.Y - pos.Y) * k;
            _imgScale = newScale;
            ImgScale.ScaleX = ImgScale.ScaleY = newScale;

            ProgressText.Text = Math.Round(_imgScale * 100) + "%";
            e.Handled = true;
        }

        private void OnImageMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!_imageMode) return;
            if (e.ClickCount >= 2) { OnImageDoubleClick(sender, e); return; }
            _imgDragging = true;
            _imgPanStart = e.GetPosition(this);
            _imgOrigin = new Point(ImgOffset.X, ImgOffset.Y);
            ImageView.CaptureMouse();
        }

        private void OnImageMouseMove(object sender, MouseEventArgs e)
        {
            if (!_imgDragging) return;
            var p = e.GetPosition(this);
            ImgOffset.X = _imgOrigin.X + (p.X - _imgPanStart.X);
            ImgOffset.Y = _imgOrigin.Y + (p.Y - _imgPanStart.Y);
        }

        private void OnImageMouseUp(object sender, MouseButtonEventArgs e)
        {
            _imgDragging = false;
            ImageView.ReleaseMouseCapture();
        }

        private void OnImageDoubleClick(object sender, object e)
        {
            if (!_imageMode) return;
            if (_imgScale > 1.01) FitImage();
            else
            {
                ImgScale.ScaleX = ImgScale.ScaleY = 1;
                ImgOffset.X = ImgOffset.Y = 0;
                _imgScale = 1;
            }
            ProgressText.Text = Math.Round(_imgScale * 100) + "%";
        }

        /* ================= 字体 / 编码 / 主题 ================= */

        private void FillFonts()
        {
            var names = Fonts.SystemFontFamilies.Select(f => f.Source)
                .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct()
                .OrderBy(n => n, StringComparer.CurrentCulture).ToList();
            _suppressComboEvents = true;
            FontBox.ItemsSource = names;
            FontBox.SelectedItem = names.Contains(_fontFamily) ? _fontFamily : names.FirstOrDefault();
            _suppressComboEvents = false;
        }

        private void FillEncodings()
        {
            _suppressComboEvents = true;
            EncBox.ItemsSource = new[] { "自动识别", "UTF-8", "GBK", "Big5", "UTF-16" };
            EncBox.SelectedIndex = 0;
            _suppressComboEvents = false;
        }

        private void OnFontChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressComboEvents || FontBox.SelectedItem == null) return;
            _fontFamily = FontBox.SelectedItem.ToString();
            ApplyFont();
            SaveConfig();
        }

        private void OnEncodingChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressComboEvents) return;
            string map = "auto";
            switch (EncBox.SelectedIndex)
            {
                case 1: map = "utf-8"; break;
                case 2: map = "gbk"; break;
                case 3: map = "big5"; break;
                case 4: map = "utf-16le"; break;
            }
            _forcedEncoding = map;
            if (!_imageMode && !string.IsNullOrEmpty(_path) && File.Exists(_path)) Open(_path);
        }

        private void OnFontMinus(object sender, RoutedEventArgs e) { SetFont(_fontSize - 1); }
        private void OnFontPlus(object sender, RoutedEventArgs e) { SetFont(_fontSize + 1); }

        private void SetFont(double size)
        {
            _fontSize = Math.Max(12, Math.Min(48, size));
            ApplyFont();
            SaveConfig();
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
            SaveConfig();
        }

        /* ================= 快捷键 ================= */

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyboardDevice.Modifiers == ModifierKeys.Control)
            {
                if (e.Key == Key.O) { OnOpenClick(null, null); e.Handled = true; return; }
                if (e.Key == Key.F) { SearchBox.Focus(); e.Handled = true; return; }
                if (e.Key == Key.Add || e.Key == Key.OemPlus) { SetFont(_fontSize + 1); e.Handled = true; return; }
                if (e.Key == Key.Subtract || e.Key == Key.OemMinus) { SetFont(_fontSize - 1); e.Handled = true; return; }
            }
            if (e.Key == Key.T) { OnThemeClick(null, null); e.Handled = true; return; }
            if (e.Key == Key.Escape) { _search = null; if (!string.IsNullOrEmpty(SearchBox.Text)) SearchBox.Text = ""; e.Handled = true; return; }
        }

        /* ================= 进度 / 配置 ================= */

        private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (_suppressScrollTrack) return;
            UpdateProgress();
        }

        private void UpdateProgress()
        {
            if (_sv == null) return;
            double ratio = _sv.ScrollableHeight <= 0 ? 0 : _sv.VerticalOffset / _sv.ScrollableHeight;
            ProgressText.Text = Math.Round(ratio * 100) + "%";
        }

        private long HistoryPosition(string path)
        {
            foreach (var h in _history)
                if (string.Equals(h.Path, path, StringComparison.OrdinalIgnoreCase)) return h.Position;
            return 0;
        }

        private void RestoreScroll(long pos)
        {
            if (_sv == null) return;
            double ratio = Math.Max(0, Math.Min(1, pos / 100000.0));
            _suppressScrollTrack = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (_sv.ScrollableHeight > 0) _sv.ScrollToVerticalOffset(_sv.ScrollableHeight * ratio);
                }
                finally { _suppressScrollTrack = false; }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                if (!_imageMode && _path != null && _sv != null && File.Exists(_path))
                {
                    double ratio = _sv.ScrollableHeight <= 0 ? 0 : _sv.VerticalOffset / _sv.ScrollableHeight;
                    HistoryStore.Touch(_history, _path, new FileInfo(_path).Length, "text", (long)(ratio * 100000));
                    HistoryStore.Save(_history);
                }
                SaveConfig();
            }
            catch { }
        }

        private static string ConfigDir
        {
            get
            {
                string d = Environment.GetEnvironmentVariable("FY_HISTORY_DIR");
                if (string.IsNullOrEmpty(d))
                    d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "肥鱼阅读器");
                Directory.CreateDirectory(d);
                return d;
            }
        }

        private static string ConfigPath { get { return Path.Combine(ConfigDir, "config.ini"); } }

        private void LoadConfig()
        {
            try
            {
                if (!File.Exists(ConfigPath)) return;
                foreach (var raw in File.ReadAllLines(ConfigPath))
                {
                    int i = raw.IndexOf('=');
                    if (i <= 0) continue;
                    string key = raw.Substring(0, i).Trim();
                    string val = raw.Substring(i + 1).Trim();
                    switch (key)
                    {
                        case "fontSize":
                            int fs; if (int.TryParse(val, out fs)) _fontSize = Math.Max(12, Math.Min(48, fs));
                            break;
                        case "fontFamily":
                            if (val.Length > 0) _fontFamily = val;
                            break;
                        case "theme":
                            _dark = val == "dark";
                            break;
                        case "width":
                            double w; if (double.TryParse(val, out w) && w > 600) Width = w;
                            break;
                        case "height":
                            double h; if (double.TryParse(val, out h) && h > 400) Height = h;
                            break;
                    }
                }
            }
            catch { }
        }

        private void SaveConfig()
        {
            try
            {
                File.WriteAllText(ConfigPath, string.Join("\n", new[]
                {
                    "fontSize=" + _fontSize,
                    "fontFamily=" + _fontFamily,
                    "theme=" + (_dark ? "dark" : "light"),
                    "width=" + (int)ActualWidth,
                    "height=" + (int)ActualHeight
                }));
            }
            catch { }
        }

        private static string LoadProxy()
        {
            try
            {
                if (!File.Exists(ConfigPath)) return null;
                foreach (var raw in File.ReadAllLines(ConfigPath))
                    if (raw.StartsWith("proxy=")) return raw.Substring(6).Trim();
            }
            catch { }
            return null;
        }

        private static string LoadSerperKey()
        {
            try
            {
                if (!File.Exists(ConfigPath)) return null;
                foreach (var raw in File.ReadAllLines(ConfigPath))
                    if (raw.StartsWith("serperKey=")) return raw.Substring(10).Trim();
            }
            catch { }
            return null;
        }

        /* ================= 辅助 ================= */

        private void SetStatus(string s) { StatusText.Text = s ?? ""; }

        private static string FormatSize(long bytes)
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


