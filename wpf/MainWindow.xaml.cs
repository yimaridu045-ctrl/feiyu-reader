using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using FeiyuReader.Core;
using Microsoft.Win32;

namespace FeiyuReader
{
    /// <summary>正文一行。列表虚拟化后只创建可见行的容器，几百万行也不会卡。</summary>
    public sealed class LineItem : System.ComponentModel.INotifyPropertyChanged
    {
        public string Text { get; set; }
        public bool IsChapter { get; set; }
        public int Index { get; set; }

        private bool _isSelected;
        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                var h = PropertyChanged;
                if (h != null) h(this, new System.ComponentModel.PropertyChangedEventArgs("IsSelected"));
            }
        }

        private bool _isMatch;
        public bool IsMatch
        {
            get { return _isMatch; }
            set
            {
                if (_isMatch == value) return;
                _isMatch = value;
                var h = PropertyChanged;
                if (h != null) h(this, new System.ComponentModel.PropertyChangedEventArgs("IsMatch"));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
    }

    public partial class MainWindow : Window
    {
        private static readonly string[] ImageExts =
            { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff", ".ico" };

        private readonly List<HistoryEntry> _history = new List<HistoryEntry>();
        private readonly List<int> _chapterLines = new List<int>();
        private List<LineItem> _lines = new List<LineItem>();
        private enum ListMode { Toc, Images, Search, History }
        private ListMode _listMode = ListMode.History;
        private SearchResult _search;
        private string[] _imageFiles = new string[0];
        private int _imageIndex = -1;

        private string _path;
        private string _forcedEncoding = "auto";
        private bool _imageMode;
        private bool _dark;
        private int _scheme = 0;
        private int _bg = 0;
        private int _eye = 0;       // 护眼强度 0~100
        private double _fontSize = 18;
        private string _fontFamily = "Microsoft YaHei UI";
        private ScrollViewer _textScroll;
        private bool _suppressScrollTrack;
        private bool _suppressComboEvents;
        private double _imgScale = 1;
        private Point _imgOrigin;
        private Point _imgPanStart;
        private bool _imgDragging;
        private bool _loading;

        private static readonly Regex ChapterRe = new Regex(
            @"^(第\s*[0-9零一二三四五六七八九十百千两]+\s*[章节回卷篇部集]|Chapter\s+\d+|序章|序言|楔子|引子|前言|后记|尾声|番外)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);
        /// <summary>把窗口尺寸夹到当前屏幕内（物理像素 → DIP 换算）。</summary>
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        /// <summary>把窗口夹到当前屏幕工作区内（用 GetDpiForWindow 取真实缩放，避免单位歧义）。</summary>
        private void ClampToScreen()
        {
            try
            {
                var helper = new System.Windows.Interop.WindowInteropHelper(this);
                uint dpi = helper.Handle != IntPtr.Zero ? GetDpiForWindow(helper.Handle) : 96;
                if (dpi == 0) dpi = 96;
                double s = dpi / 96.0;

                int screenW = GetSystemMetrics(0);   // SM_CXSCREEN（物理）
                int screenH = GetSystemMetrics(1);   // SM_CYSCREEN（物理）
                if (screenW <= 0 || screenH <= 0) return;

                double maxW = screenW / s - 24;
                double maxH = screenH / s - 72;
                if (Width > maxW) Width = Math.Max(MinWidth, maxW);
                if (Height > maxH) Height = Math.Max(MinHeight, maxH);
            }
            catch { }
        }
        public MainWindow()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Closing += OnClosing;
            FillFonts();
            FillEncodings();
            FillSchemes();
        }

        /* ================= 启动 ================= */

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            LoadConfig();
            FillSchemes();   // 用配置里的配色/背景回填下拉（否则显示默认项）
            FillPalettes();
            Dispatcher.BeginInvoke(new Action(ClampToScreen), DispatcherPriority.Loaded);
            try { App.ApplyTheme(_dark, _scheme, _bg); ThemeBtn.Content = _dark ? "浅色" : "深色"; } catch { }
            EyeSlider.Value = _eye;
            UpdateEyeCare();
            foreach (var h in HistoryStore.Load()) _history.Add(h);

            LineList.FontSize = _fontSize;
            LineList.FontFamily = new FontFamily(_fontFamily);

            // 列表的 ScrollViewer 在模板应用后才有，延后取一次
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _textScroll = FindChild<ScrollViewer>(LineList);
                if (_textScroll != null) _textScroll.ScrollChanged += OnScrollChanged;
                AfterTextScrollReady();
            }), DispatcherPriority.Loaded);

            string[] args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && File.Exists(args[1])) Open(args[1]);
            else if (_history.Count > 0) ShowHistory();
            else SetStatus("把文件拖进来，或点「打开文件」；Ctrl+O 打开、Ctrl+F 搜索");
        }

        private long _pendingPosition;
        private bool _hasPendingPosition;

        private void AfterTextScrollReady()
        {
            if (_hasPendingPosition)
            {
                var pos = _pendingPosition;
                _hasPendingPosition = false;
                RestoreScroll(pos);
            }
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

        private async void Open(string path)
        {
            if (_loading) return;
            try
            {
                if (IsImage(path)) { OpenImage(path); return; }
                await OpenTextAsync(path);
            }
            catch (Exception ex)
            {
                LoadingPanel.Visibility = Visibility.Collapsed;
                MessageBox.Show(this, "打开失败：" + ex.Message, "肥鱼阅读器");
            }
        }

        private async Task OpenTextAsync(string path)
        {
            _loading = true;
            LoadingPanel.Visibility = Visibility.Visible;
            LoadingText.Text = "正在读取 " + Path.GetFileName(path) + " …";
            Mouse.OverrideCursor = Cursors.Wait;
            var sw = Stopwatch.StartNew();

            try
            {
                string forced = _forcedEncoding;
                // 读文件 + 解码在后台线程，UI 不卡
                var r = await Task.Run(() => TextExtract.FromFile(path, forced));
                if (r == null || string.IsNullOrEmpty(r.Text))
                {
                    MessageBox.Show(this, "这个文件没读到文本内容。", "肥鱼阅读器");
                    return;
                }

                LoadingText.Text = "正在分行与识别章节…";
                // 分行 + 章节识别也只做一次（旧版在这里 split 了两遍）
                var built = await Task.Run(() => BuildLines(r.Text));

                _path = path;
                _imageMode = false;
                _lines = built.Item1;
                _chapterLines.Clear();
                _chapterLines.AddRange(built.Item2);

                LineList.ItemsSource = _lines;
                TocList.ItemsSource = null;
                ShowTocPanel();

                LineList.Visibility = Visibility.Visible;
                ImageView.Visibility = Visibility.Collapsed;
                ImageNavPanel.Visibility = Visibility.Collapsed;
                Title = Path.GetFileName(path) + " - 肥鱼阅读器";

                long pos = HistoryPosition(path);
                _pendingPosition = pos;
                _hasPendingPosition = true;
                if (_textScroll == null) _textScroll = FindChild<ScrollViewer>(LineList);
                if (_textScroll != null) AfterTextScrollReady();

                sw.Stop();
                SetStatus(Path.GetFileName(path) + "　" + r.Format + "　" + r.Encoding + "　" +
                          FormatSize(new FileInfo(path).Length) + "　" +
                          _lines.Count.ToString("N0") + " 行　" +
                          _chapterLines.Count + " 章　载入 " + sw.ElapsedMilliseconds + "ms");

                HistoryStore.Touch(_history, path, new FileInfo(path).Length, "text", pos);
                HistoryStore.Save(_history);
            }
            finally
            {
                Mouse.OverrideCursor = null;
                LoadingPanel.Visibility = Visibility.Collapsed;
                _loading = false;
            }
        }

        /// <summary>把整段文本切成行并标记章节（后台线程执行）。</summary>
        private static Tuple<List<LineItem>, List<int>> BuildLines(string text)
        {
            var items = new List<LineItem>(Math.Max(64, text.Length / 40));
            var chapters = new List<int>();

            int start = 0, len = text.Length;
            while (start <= len)
            {
                int nl = text.IndexOf('\n', start);
                int end = nl < 0 ? len : nl;
                int realEnd = end;
                if (realEnd > start && text[realEnd - 1] == '\r') realEnd--;

                string line = realEnd > start ? text.Substring(start, realEnd - start) : "";
                bool isChapter = line.Length > 0 && line.Length <= 60 && ChapterRe.IsMatch(line.Trim());
                if (isChapter) chapters.Add(items.Count);
                items.Add(new LineItem { Text = line.Length == 0 ? " " : line, IsChapter = isChapter });

                if (nl < 0) break;
                start = nl + 1;
            }
            return Tuple.Create(items, chapters);
        }

        private void OpenImage(string path)
        {
            try
            {
                // 用 BitmapDecoder（WIC）加载：png/jpg 之外还能解 webp、tiff 多页等
                BitmapSource bmp = LoadImageSource(path);

                _path = path;
                _imageMode = true;
                string dir = Path.GetDirectoryName(path);
                _imageFiles = Directory.GetFiles(dir)
                    .Where(p => ImageExts.Contains((Path.GetExtension(p) ?? "").ToLowerInvariant()))
                    .OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray();
                _imageIndex = Array.FindIndex(_imageFiles, p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));

                ImageView.Source = bmp;
                LineList.Visibility = Visibility.Collapsed;
                ImageView.Visibility = Visibility.Visible;
                ImageNavPanel.Visibility = Visibility.Visible;
                FitImage();
                Title = Path.GetFileName(path) + " - 肥鱼阅读器";

                ShowImagesPanel();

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

        /// <summary>
        /// 加载图片：走 WIC（BitmapDecoder），可解码 webp / 多页 tiff 等；
        /// 失败时给出明确提示而不是崩掉。
        /// </summary>
        private static BitmapSource LoadImageSource(string path)
        {
            try
            {
                var decoder = BitmapDecoder.Create(new Uri(path, UriKind.Absolute),
                    BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count == 0)
                    throw new NotSupportedException("图片没有可用的帧");
                return decoder.Frames[0];
            }
            catch (Exception ex)
            {
                throw new NotSupportedException(
                    "这张图片解不开（webp 需要系统装有 WebP 图像扩展；也可能是文件损坏）：" + ex.Message);
            }
        }
        /* ================= 目录 / 历史 ================= */

        /* ================= 跨行选择 ================= */

        private static T FindAncestor<T>(DependencyObject node) where T : DependencyObject
        {
            while (node != null)
            {
                var t = node as T;
                if (t != null) return t;
                node = VisualTreeHelper.GetParent(node);
            }
            return null;
        }

        private bool TryHitText(Point p, out int lineIdx, out int chIdx)
        {
            lineIdx = -1; chIdx = 0;
            var hit = LineList.InputHitTest(p) as DependencyObject;
            if (hit == null) return false;
            var tb = FindAncestor<TextBox>(hit);
            if (tb == null) return false;
            var container = FindAncestor<ListBoxItem>(tb);
            if (container == null) return false;
            int idx = LineList.ItemContainerGenerator.IndexFromContainer(container);
            if (idx < 0 || idx >= _lines.Count) return false;

            int ch;
            try
            {
                var local = tb.PointFromScreen(LineList.PointToScreen(p));
                ch = tb.GetCharacterIndexFromPoint(local, true);
            }
            catch { ch = 0; }
            if (ch < 0) ch = 0;

            lineIdx = idx;
            chIdx = ch;
            return true;
        }

        private TextBox GetLineTextBox(int lineIdx)
        {
            if (lineIdx < 0 || lineIdx >= _lines.Count) return null;
            var container = LineList.ItemContainerGenerator.ContainerFromIndex(lineIdx) as DependencyObject;
            if (container == null) return null;
            return FindChild<TextBox>(container);
        }

        private void ClearLineSelections()
        {
            foreach (var tb in FindAll<TextBox>(LineList)) tb.Select(0, 0);
            foreach (var it in _lines) it.IsSelected = false;
        }

        private void OnTextMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_imageMode) return;
            if (e.ClickCount >= 2) { _selAnchorLine = -1; return; }   // 双击交给默认选词

            int line, ch;
            if (!TryHitText(e.GetPosition(LineList), out line, out ch)) return;

            _selAnchorLine = line; _selAnchorCh = ch;
            _selEndLine = line; _selEndCh = ch;
            _dragging = true;
            ClearLineSelections();
            try { LineList.CaptureMouse(); } catch { }
        }

        private void OnTextMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging || _imageMode) return;
            int line, ch;
            if (!TryHitText(e.GetPosition(LineList), out line, out ch)) return;
            if (line == _selEndLine && ch == _selEndCh) return;
            _selEndLine = line; _selEndCh = ch;
            ApplyRangeSelection();
        }

        private void OnTextMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            try { LineList.ReleaseMouseCapture(); } catch { }

            int a = Math.Min(_selAnchorLine, _selEndLine);
            int b = Math.Max(_selAnchorLine, _selEndLine);
            if (a >= 0 && b > a) SetStatus("已选中 " + (b - a + 1) + " 行，Ctrl+C 或右键「复制」");
        }

        /// <summary>把 anchor→当前位置的每一行在各自 TextBox 里选中（跨行高亮）。</summary>
        private void ApplyRangeSelection()
        {
            int startLine = Math.Min(_selAnchorLine, _selEndLine);
            int endLine = Math.Max(_selAnchorLine, _selEndLine);

            // 行级底色（失焦后 TextBox 选中态不可见，所以额外标一下）
            foreach (var it in _lines) it.IsSelected = false;
            for (int i = startLine; i <= endLine && i < _lines.Count; i++) _lines[i].IsSelected = true;
            bool forward = _selEndLine >= _selAnchorLine;
            int startCh = forward ? _selAnchorCh : _selEndCh;
            int endCh = forward ? _selEndCh : _selAnchorCh;

            for (int i = startLine; i <= endLine && i < _lines.Count; i++)
            {
                var tb = GetLineTextBox(i);
                if (tb == null) continue;
                string t = tb.Text ?? "";
                int s = (i == startLine) ? Math.Min(startCh, t.Length) : 0;
                int e2 = (i == endLine) ? Math.Min(endCh, t.Length) : t.Length;
                if (e2 < s) e2 = s;
                tb.Select(s, e2 - s);
            }
        }

        /// <summary>跨行选中时拼出整段文字（单行走 TextBox 自身的选择）。</summary>
        private string GetRangeText()
        {
            if (_selAnchorLine < 0 || _selEndLine < 0) return "";
            int a = Math.Min(_selAnchorLine, _selEndLine);
            int b = Math.Max(_selAnchorLine, _selEndLine);
            if (a == b) return "";

            var sb = new System.Text.StringBuilder();
            for (int i = a; i <= b && i < _lines.Count; i++)
                sb.AppendLine((_lines[i].Text ?? "").TrimEnd());
            return sb.ToString();
        }

        /* ================= 图片翻页 ================= */

        private void OnPrevImage(object sender, RoutedEventArgs e) { StepImage(-1); }
        private void OnNextImage(object sender, RoutedEventArgs e) { StepImage(1); }

        private void StepImage(int delta)
        {
            if (!_imageMode || _imageFiles.Length == 0) return;
            int n = _imageIndex + delta;
            if (n < 0) n = _imageFiles.Length - 1;
            if (n >= _imageFiles.Length) n = 0;
            Open(_imageFiles[n]);
        }
        /* ================= 正文查找 ================= */

        private FindDialog _findDialog;
        private int _lastFindLine = -1;

        private int _selAnchorLine = -1, _selAnchorCh;
        private int _selEndLine = -1, _selEndCh;
        private bool _dragging;
        private string _lastFindQuery = "";

        private void OnFindClick(object sender, RoutedEventArgs e) { OpenFind(); }

        private void OpenFind()
        {
            if (_findDialog == null)
            {
                _findDialog = new FindDialog { Owner = this };
                _findDialog.Finder = FindInText;
            }
            if (!_findDialog.IsVisible) _findDialog.Show();
            _findDialog.Activate();
            _findDialog.FocusQuery();
        }

        /// <summary>在正文中查找，命中后滚动到该行并选中命中文字。</summary>
        private bool FindInText(string query, bool forward)
        {
            if (_lines.Count == 0 || string.IsNullOrEmpty(query)) return false;

            int idx = _lastFindLine < 0 ? (forward ? -1 : 0) : _lastFindLine;
            for (int n = 0; n < _lines.Count; n++)
            {
                if (forward) { idx = (idx + 1) % _lines.Count; }
                else { idx = idx - 1; if (idx < 0) idx = _lines.Count - 1; }

                var item = _lines[idx];
                if (item == null || string.IsNullOrEmpty(item.Text)) continue;
                int at = item.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;

                _lastFindLine = idx;
                if (_lastFindQuery != query) { _lastFindQuery = query; MarkMatches(query); }
                SelectInLine(item, at, query.Length);
                return true;
            }
            return false;
        }

        /// <summary>把所有包含关键词的行标出来（整行淡黄底）。</summary>
        private void MarkMatches(string q)
        {
            foreach (var it in _lines) it.IsMatch = false;
            if (string.IsNullOrEmpty(q)) return;
            foreach (var it in _lines)
            {
                if (it.Text != null && it.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    it.IsMatch = true;
            }
        }
        /// <summary>滚动到该行，并在其 TextBox 里选中命中的字符。</summary>
        private void SelectInLine(LineItem item, int start, int length)
        {
            _suppressScrollTrack = true;
            try { LineList.ScrollIntoView(item); }
            finally { _suppressScrollTrack = false; }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    LineList.UpdateLayout();
                    // 容器是 ListBoxItem（不是 ContentPresenter），这里按 DependencyObject 取再向下找 TextBox
                    var container = LineList.ItemContainerGenerator.ContainerFromItem(item) as DependencyObject;
                    if (container == null) return;
                    var tb = FindChild<TextBox>(container);
                    if (tb == null) return;
                    tb.Focus();
                    int len = Math.Min(length, Math.Max(0, tb.Text.Length - start));
                    tb.Select(Math.Min(start, tb.Text.Length), Math.Max(0, len));
                }
                catch { }
            }), DispatcherPriority.Loaded);
        }
        /* ================= 左侧面板四种模式 ================= */

        private void ApplyPanelMode()
        {
            bool transient = _listMode == ListMode.Search || _listMode == ListMode.History;
            RecentBtn.Visibility = transient ? Visibility.Collapsed : Visibility.Visible;
            BackBtn.Visibility = transient ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowTocPanel()
        {
            _listMode = ListMode.Toc;
            TocList.Items.Clear();
            foreach (var idx in _chapterLines)
                if (idx >= 0 && idx < _lines.Count) TocList.Items.Add(_lines[idx].Text.Trim());
            TocHead.Text = _chapterLines.Count > 0 ? "目录 · " + _chapterLines.Count + " 章" : "目录 · 未识别到章节";
            if (_chapterLines.Count == 0) TocList.Items.Add("（未识别到章节标题）");
            ApplyPanelMode();
        }

        private void ShowImagesPanel()
        {
            _listMode = ListMode.Images;
            TocList.Items.Clear();
            foreach (var f in _imageFiles) TocList.Items.Add(Path.GetFileName(f));
            TocHead.Text = "同目录图片 · " + _imageFiles.Length + " 张";
            TocList.SelectedIndex = _imageIndex;
            ApplyPanelMode();
        }

        private void OnRecentClick(object sender, RoutedEventArgs e) { ShowHistory(); }

        private void OnBackClick(object sender, RoutedEventArgs e) { RestoreListMode(); }

        /// <summary>从搜索结果/最近阅读回到目录或图片列表。</summary>
        private void RestoreListMode()
        {
            _search = null;
            if (_imageMode) ShowImagesPanel();
            else if (_lines.Count > 0) ShowTocPanel();
            else ShowHistory();
        }

        private void OnRecentClick2(object sender, RoutedEventArgs e) { }        private void ShowHistory()
        {
            _listMode = ListMode.History;
            _search = null;
            TocList.Items.Clear();
            foreach (var h in _history)
                TocList.Items.Add(h.DisplayName + "　·　" + h.OpenedAt.ToString("MM-dd HH:mm"));
            TocHead.Text = "最近阅读 · " + _history.Count + " 个";
            SetStatus("最近阅读：" + _history.Count + " 个文件，双击/单击继续");
            ApplyPanelMode();
        }

        private void OnTocSelected(object sender, SelectionChangedEventArgs e)
        {
            int idx = TocList.SelectedIndex;
            if (idx < 0) return;

            // 搜索结果：单击不动作，双击用浏览器打开
            if (_listMode == ListMode.Search) return;

            // 最近阅读：单击即打开
            if (_listMode == ListMode.History)
            {
                if (idx < _history.Count) Open(_history[idx].Path);
                return;
            }

            if (_listMode == ListMode.Images && idx < _imageFiles.Length)
            {
                if (!string.Equals(_imageFiles[idx], _path, StringComparison.OrdinalIgnoreCase))
                    Open(_imageFiles[idx]);
                return;
            }

            if (_path == null || _lines.Count == 0)
            {
                if (idx < _history.Count) Open(_history[idx].Path);
                return;
            }

            if (idx < _chapterLines.Count)
            {
                int line = _chapterLines[idx];
                if (line >= 0 && line < _lines.Count)
                {
                    _suppressScrollTrack = true;
                    try { LineList.ScrollIntoView(_lines[line]); }
                    finally { _suppressScrollTrack = false; }
                }
            }
        }

        private void OnTocDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount < 2) return;
            if (_listMode != ListMode.Search || _search == null) return;
            int idx = TocList.SelectedIndex;
            if (idx >= 0 && idx < _search.Hits.Count)
                Process.Start(new ProcessStartInfo(_search.Hits[idx].Url) { UseShellExecute = true })?.Dispose();
        }

        /* ================= 正文选中 / 右键菜单 ================= */

        /// <summary>取当前选中的文字；没选中则取焦点所在行的整行文字。</summary>
        private string GetSelectedText(bool wholeLineIfEmpty)
        {
            var tb = Keyboard.FocusedElement as TextBox;
            if (tb != null)
            {
                if (!string.IsNullOrEmpty(tb.SelectedText))
                    return tb.SelectedText.Replace("\r", " ").Replace("\n", " ").Trim();
                if (wholeLineIfEmpty && !string.IsNullOrEmpty(tb.Text))
                    return tb.Text.Replace("\r", " ").Replace("\n", " ").Trim();
            }

            // 兜底：从界面可视元素里找带选中的 TextBox
            foreach (var tb2 in FindAll<TextBox>(LineList))
            {
                if (!string.IsNullOrEmpty(tb2.SelectedText))
                    return tb2.SelectedText.Replace("\r", " ").Replace("\n", " ").Trim();
            }
            return "";
        }

        private static IEnumerable<T> FindAll<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) yield break;
            int n = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < n; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) yield return t;
                foreach (var deep in FindAll<T>(child)) yield return deep;
            }
        }

        private ContextMenu _textMenu;

        /// <summary>正文右键菜单（代码创建，避免 TextBox 自带的菜单把它吃掉）。</summary>
        private ContextMenu TextMenu
        {
            get
            {
                if (_textMenu == null)
                {
                    _textMenu = new ContextMenu();
                    var miSearch = new MenuItem { Header = "用所选内容联网搜索" };
                    miSearch.Click += OnSearchSelected;
                    var miBrowser = new MenuItem { Header = "在浏览器里搜索所选内容" };
                    miBrowser.Click += OnBrowserSelected;
                    var miCopy = new MenuItem { Header = "复制" };
                    miCopy.Click += OnCopySelected;
                    _textMenu.Items.Add(miSearch);
                    _textMenu.Items.Add(miBrowser);
                    _textMenu.Items.Add(new Separator());
                    _textMenu.Items.Add(miCopy);
                }
                return _textMenu;
            }
        }

        private void OnLineListRightClick(object sender, MouseButtonEventArgs e)
        {
            if (_imageMode) return;
            TextMenu.PlacementTarget = LineList;
            TextMenu.Placement = PlacementMode.MousePoint;
            TextMenu.IsOpen = true;
            e.Handled = true;
        }
        private void OnSearchSelected(object sender, RoutedEventArgs e)
        {
            string text = GetSelectedText(true);
            if (string.IsNullOrWhiteSpace(text)) { SetStatus("先选中一段文字，再右键搜索"); return; }
            if (text.Length > 80) text = text.Substring(0, 80);
            SearchBox.Text = text;
            _ = DoSearch();
        }

        private void OnBrowserSelected(object sender, RoutedEventArgs e)
        {
            string text = GetSelectedText(true);
            if (string.IsNullOrWhiteSpace(text)) { SetStatus("先选中一段文字"); return; }
            Process.Start(new ProcessStartInfo(Search.BrowserUrl(text)) { UseShellExecute = true })?.Dispose();
        }

        private void OnCopySelected(object sender, RoutedEventArgs e)
        {
            string range = GetRangeText();
            if (!string.IsNullOrEmpty(range))
            {
                try { Clipboard.SetText(range); SetStatus("已复制 " + range.Split('\n').Length + " 行"); } catch { }
                return;
            }

            string text = GetSelectedText(false);
            if (string.IsNullOrEmpty(text)) return;
            try { Clipboard.SetText(text); SetStatus("已复制 " + text.Length + " 个字符"); } catch { }
        }

        /// <summary>正文里的 TextBox 会吞掉翻页键，这里统一交给列表滚动。</summary>
        private void OnLineListKeyDown(object sender, KeyEventArgs e)
        {
            if (_textScroll == null) return;
            double page = Math.Max(40, _textScroll.ViewportHeight - 40);
            switch (e.Key)
            {
                case Key.PageDown: _textScroll.ScrollToVerticalOffset(_textScroll.VerticalOffset + page); e.Handled = true; break;
                case Key.PageUp: _textScroll.ScrollToVerticalOffset(_textScroll.VerticalOffset - page); e.Handled = true; break;
                case Key.Space:
                    if (Keyboard.Modifiers == ModifierKeys.None)
                    {
                        _textScroll.ScrollToVerticalOffset(_textScroll.VerticalOffset + page);
                        e.Handled = true;
                    }
                    break;
                case Key.C:
                    if (Keyboard.Modifiers == ModifierKeys.Control)
                    {
                        string r = GetRangeText();
                        if (!string.IsNullOrEmpty(r))
                        {
                            try { Clipboard.SetText(r); SetStatus("已复制 " + r.Split('\n').Length + " 行"); } catch { }
                            e.Handled = true;
                        }
                    }
                    break;
                case Key.Home:
                    if (Keyboard.Modifiers == ModifierKeys.Control) { _textScroll.ScrollToTop(); e.Handled = true; }
                    break;
                case Key.End:
                    if (Keyboard.Modifiers == ModifierKeys.Control) { _textScroll.ScrollToBottom(); e.Handled = true; }
                    break;
            }
        }
        /* ================= 联网搜索 ================= */

        private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
        {
            SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void OnSearchClick(object sender, RoutedEventArgs e) { await DoSearch(); }

        private async void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { await DoSearch(); e.Handled = true; }
            else if (e.Key == Key.Escape) { SearchBox.Text = ""; e.Handled = true; }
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
                _listMode = ListMode.Search;
                TocHead.Text = "结果 " + res.Hits.Count + " 条" + (string.IsNullOrEmpty(res.Provider) ? "" : " · " + res.Provider);
                ApplyPanelMode();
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
            if (e.ClickCount >= 2)
            {
                if (_imgScale > 1.01) FitImage();
                else { ImgScale.ScaleX = ImgScale.ScaleY = 1; ImgOffset.X = ImgOffset.Y = 0; _imgScale = 1; }
                ProgressText.Text = Math.Round(_imgScale * 100) + "%";
                return;
            }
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
            LineList.FontSize = _fontSize;
            LineList.FontFamily = new FontFamily(_fontFamily);
        }

        private void FillSchemes()
        {
            _suppressComboEvents = true;
            SchemeBox.ItemsSource = App.Schemes;
            SchemeBox.DisplayMemberPath = "Name";
            SchemeBox.SelectedIndex = Math.Max(0, Math.Min(App.Schemes.Length - 1, _scheme));
            _suppressComboEvents = false;
        }

        private void OnSchemeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressComboEvents || SchemeBox.SelectedIndex < 0) return;
            _scheme = SchemeBox.SelectedIndex;
            App.ApplyTheme(_dark, _scheme, _bg);
            SaveConfig();
        }

        private void FillPalettes()
        {
            _suppressComboEvents = true;
            BgBox.ItemsSource = App.Palettes;
            BgBox.DisplayMemberPath = "Name";
            BgBox.SelectedIndex = Math.Max(0, Math.Min(App.Palettes.Length - 1, _bg));
            _suppressComboEvents = false;
        }

        private void OnBgChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressComboEvents || BgBox.SelectedIndex < 0) return;
            _bg = BgBox.SelectedIndex;
            App.ApplyTheme(_dark, _scheme, _bg);
            SaveConfig();
        }

        /* ---------------- 护眼模式 ---------------- */

        private void OnEyeClick(object sender, RoutedEventArgs e)
        {
            // 点击开/关；当前为 0 时给个默认强度
            _eye = _eye > 0 ? 0 : 40;
            EyeSlider.Value = _eye;
            UpdateEyeCare();
            SaveConfig();
        }

        private void OnEyeRightClick(object sender, MouseButtonEventArgs e)
        {
            EyePopup.IsOpen = true;
            e.Handled = true;
        }

        private void OnEyeSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            _eye = (int)Math.Round(e.NewValue);
            UpdateEyeCare();
            SaveConfig();
        }

        /// <summary>护眼：暖色罩按强度叠加（最高 35% 不透明度，保证可读性）。</summary>
        private void UpdateEyeCare()
        {
            if (EyeOverlay == null) return;
            double opacity = Math.Max(0, Math.Min(100, _eye)) / 100.0 * 0.35;
            EyeOverlay.Opacity = opacity;
            EyeOverlay.Visibility = opacity > 0.001 ? Visibility.Visible : Visibility.Collapsed;
            if (EyeValue != null) EyeValue.Text = _eye + "%";
            if (EyeBtn != null) EyeBtn.Content = _eye > 0 ? ("护眼 " + _eye) : "护眼";
        }
        private void OnThemeClick(object sender, RoutedEventArgs e)
        {
            _dark = !_dark;
            App.ApplyTheme(_dark, _scheme, _bg);
            ThemeBtn.Content = _dark ? "浅色" : "深色";
            SaveConfig();
        }

        /* ================= 快捷键 ================= */

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyboardDevice.Modifiers == ModifierKeys.Control)
            {
                if (e.Key == Key.O) { OnOpenClick(null, null); e.Handled = true; return; }
                if (e.Key == Key.F)
                {
                    if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) SearchBox.Focus();
                    else OpenFind();
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Add || e.Key == Key.OemPlus) { SetFont(_fontSize + 1); e.Handled = true; return; }
                if (e.Key == Key.Subtract || e.Key == Key.OemMinus) { SetFont(_fontSize - 1); e.Handled = true; return; }
            }
            if (e.Key == Key.T) { OnThemeClick(null, null); e.Handled = true; return; }
            if (e.Key == Key.Escape)
            {
                _search = null;
                if (!string.IsNullOrEmpty(SearchBox.Text)) SearchBox.Text = "";
                e.Handled = true;
            }
        }

        /* ================= 进度 / 配置 ================= */

        private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (_suppressScrollTrack) return;
            UpdateProgress();
        }

        private void UpdateProgress()
        {
            if (_textScroll == null) return;
            double ratio = _textScroll.ScrollableHeight <= 0 ? 0 : _textScroll.VerticalOffset / _textScroll.ScrollableHeight;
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
            if (_textScroll == null) { _pendingPosition = pos; _hasPendingPosition = true; return; }
            double ratio = Math.Max(0, Math.Min(1, pos / 100000.0));
            _suppressScrollTrack = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (_textScroll.ScrollableHeight > 0) _textScroll.ScrollToVerticalOffset(_textScroll.ScrollableHeight * ratio);
                }
                finally { _suppressScrollTrack = false; }
            }), DispatcherPriority.Background);
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                if (!_imageMode && _path != null && _textScroll != null && File.Exists(_path))
                {
                    double ratio = _textScroll.ScrollableHeight <= 0 ? 0 : _textScroll.VerticalOffset / _textScroll.ScrollableHeight;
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
                        case "scheme":
                            int sc; if (int.TryParse(val, out sc)) _scheme = Math.Max(0, Math.Min(App.Schemes.Length - 1, sc));
                            break;
                        case "bg":
                            int bg; if (int.TryParse(val, out bg)) _bg = Math.Max(0, Math.Min(App.Palettes.Length - 1, bg));
                            break;
                        case "eyeCare":
                            int ey; if (int.TryParse(val, out ey)) _eye = Math.Max(0, Math.Min(100, ey));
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
                    "scheme=" + _scheme,
                    "bg=" + _bg,
                    "eyeCare=" + _eye,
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






















