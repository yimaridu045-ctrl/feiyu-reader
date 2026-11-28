using System;
using System.Windows;
using System.Windows.Input;

namespace FeiyuReader
{
    /// <summary>正文查找框：输入关键词后回车/点上下去跳转并选中命中处。</summary>
    public partial class FindDialog : Window
    {
        /// <summary>由主窗口提供：在正文里查找，返回是否找到。</summary>
        public Func<string, bool, bool> Finder;

        public FindDialog()
        {
            InitializeComponent();
            Loaded += (s, e) => QueryBox.Focus();
            Closing += (s, e) =>
            {
                // 关闭只是隐藏，方便再次 Ctrl+F 打开
                e.Cancel = true;
                Hide();
            };
        }

        public void FocusQuery()
        {
            QueryBox.Focus();
            QueryBox.SelectAll();
        }

        private void OnQueryKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                DoFind(!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                Hide();
                e.Handled = true;
            }
        }

        private void OnNextClick(object sender, RoutedEventArgs e) { DoFind(true); }
        private void OnPrevClick(object sender, RoutedEventArgs e) { DoFind(false); }
        private void OnCloseClick(object sender, RoutedEventArgs e) { Hide(); }

        private void DoFind(bool forward)
        {
            string q = (QueryBox.Text ?? "").Trim();
            if (q.Length == 0) { StatusText.Text = ""; return; }
            if (Finder == null) return;

            bool ok = Finder(q, forward);
            StatusText.Text = ok ? "" : "没有找到「" + q + "」";
            Hint.Visibility = string.IsNullOrEmpty(QueryBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
