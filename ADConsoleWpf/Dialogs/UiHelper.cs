using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ADConsole.Dialogs
{
    /// <summary>对话框通用 UI 帮助方法</summary>
    public static class UiHelper
    {
        private static readonly Brush HintBrush = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A));

        /// <summary>
        /// 输入框空内容时显示在框内的浅色占位提示（支持 TextBox / PasswordBox）。
        /// </summary>
        public static readonly DependencyProperty HintProperty = DependencyProperty.RegisterAttached(
            "Hint", typeof(string), typeof(UiHelper), new PropertyMetadata(null, OnHintChanged));

        private static readonly DependencyProperty AdornerProperty = DependencyProperty.RegisterAttached(
            "HintAdornerInternal", typeof(HintAdorner), typeof(UiHelper), new PropertyMetadata(null));

        public static string GetHint(DependencyObject obj)
        {
            return (string)obj.GetValue(HintProperty);
        }

        public static void SetHint(DependencyObject obj, string value)
        {
            obj.SetValue(HintProperty, value);
        }

        private static void OnHintChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            Control ctrl = d as Control;
            if (ctrl == null || !(ctrl is TextBox || ctrl is PasswordBox)) return;

            string hint = e.NewValue as string;
            HintAdorner adorner = ctrl.GetValue(AdornerProperty) as HintAdorner;

            if (string.IsNullOrEmpty(hint))
            {
                if (adorner != null)
                {
                    adorner.Detach();
                    ctrl.ClearValue(AdornerProperty);
                }
                return;
            }

            if (adorner == null)
            {
                adorner = new HintAdorner(ctrl, hint);
                ctrl.SetValue(AdornerProperty, adorner);
                ctrl.Loaded += delegate { adorner.Attach(); };
                ctrl.Unloaded += delegate { adorner.Detach(); };
                ctrl.SizeChanged += delegate { adorner.InvalidateVisual(); };

                TextBox tb = ctrl as TextBox;
                if (tb != null)
                {
                    tb.TextChanged += delegate { adorner.InvalidateVisual(); };
                }
                else
                {
                    PasswordBox pb = ctrl as PasswordBox;
                    if (pb != null)
                        pb.PasswordChanged += delegate { adorner.InvalidateVisual(); };
                }
            }
            else
            {
                adorner.Hint = hint;
            }

            if (ctrl.IsLoaded) adorner.Attach();
        }

        /// <summary>
        /// 从应用资源里取程序图标赋给窗口；资源缺失时静默忽略（返回 false），
        /// 保证图标加载失败不会影响对话框打开。
        /// </summary>
        public static bool TrySetAppIcon(Window window)
        {
            if (window == null) return false;
            try
            {
                object res = Application.Current == null
                    ? null
                    : Application.Current.TryFindResource("AppIcon");
                ImageSource icon = res as ImageSource;
                if (icon != null)
                {
                    window.Icon = icon;
                    return true;
                }
            }
            catch
            {
                // 图标加载失败不影响功能
            }
            return false;
        }

        private sealed class HintAdorner : Adorner
        {
            private readonly Control _owner;
            private string _hint;
            private AdornerLayer _layer;

            public HintAdorner(Control owner, string hint) : base(owner)
            {
                _owner = owner;
                _hint = hint;
                IsHitTestVisible = false;
            }

            public string Hint
            {
                get { return _hint; }
                set
                {
                    _hint = value;
                    InvalidateVisual();
                }
            }

            public void Attach()
            {
                if (_layer != null) return;
                _layer = AdornerLayer.GetAdornerLayer(_owner);
                if (_layer == null) return;
                _layer.Add(this);
            }

            public void Detach()
            {
                if (_layer == null) return;
                try { _layer.Remove(this); }
                catch
                {
                    // 层已被移除或窗口正在关闭
                }
                _layer = null;
            }

            protected override void OnRender(DrawingContext dc)
            {
                base.OnRender(dc);
                if (string.IsNullOrEmpty(_hint)) return;

                bool empty;
                TextBox tb = _owner as TextBox;
                if (tb != null)
                {
                    empty = string.IsNullOrEmpty(tb.Text);
                }
                else
                {
                    PasswordBox pb = _owner as PasswordBox;
                    if (pb == null) return;
                    empty = string.IsNullOrEmpty(pb.Password);
                }
                if (!empty) return;

                double border = 1.0;
                double paddingLeft = _owner.Padding.Left;
                double available = _owner.ActualWidth - paddingLeft - _owner.Padding.Right - border * 2;
                if (available <= 4) return;

                Typeface typeface = new Typeface(_owner.FontFamily, _owner.FontStyle,
                    _owner.FontWeight, _owner.FontStretch);
                FormattedText text = new FormattedText(_hint, CultureInfo.CurrentUICulture,
                    _owner.FlowDirection, typeface, _owner.FontSize, HintBrush,
                    VisualTreeHelper.GetDpi(_owner).PixelsPerDip);
                text.MaxTextWidth = available;
                text.Trimming = TextTrimming.CharacterEllipsis;

                double x = border + paddingLeft;
                double y;
                if (tb != null && tb.AcceptsReturn)
                    y = border + 3;
                else
                    y = (_owner.ActualHeight - text.Height) / 2.0;
                if (y < 0) y = 0;

                dc.DrawText(text, new Point(x, y));
            }
        }
    }
}
