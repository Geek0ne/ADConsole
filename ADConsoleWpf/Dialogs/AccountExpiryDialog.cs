using System;
using System.Windows;
using System.Windows.Controls;

namespace ADConsole.Dialogs
{
    /// <summary>设置账户到期时间；勾选“永不过期”表示清除</summary>
    public class AccountExpiryDialog : Window
    {
        private readonly DatePicker _date;
        private readonly CheckBox _never;
        private readonly TextBlock _error;

        /// <summary>到期时间；null 表示永不过期</summary>
        public DateTime? Expiry { get; private set; }

        public AccountExpiryDialog(string account, DateTime? current)
        {
            Title = "设置账户到期时间";
            Width = 420;
            SizeToContent = SizeToContent.Height;
            MinHeight = 250;
            MaxHeight = 400;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            UiHelper.TrySetAppIcon(this);

            StackPanel root = new StackPanel { Margin = new Thickness(18) };

            string accountText = string.IsNullOrEmpty(account) ? "（未命名）" : account;
            root.Children.Add(new TextBlock
            {
                Text = "账户：" + accountText,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = accountText,
                Margin = new Thickness(0, 0, 0, 14)
            });

            root.Children.Add(new TextBlock
            {
                Text = "到期日期",
                Margin = new Thickness(0, 0, 0, 6)
            });

            // 日期框按内容取合适宽度，避免在对话框里拉得过长
            _date = new DatePicker
            {
                Width = 190,
                Height = 30,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(6, 2, 2, 2),
                SelectedDate = current.HasValue ? current.Value.Date : DateTime.Today.AddMonths(3)
            };

            // 日历弹层留出内边距，避免日期格子紧贴边框
            Style calendarStyle = new Style(typeof(Calendar));
            calendarStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(6)));
            _date.CalendarStyle = calendarStyle;
            root.Children.Add(_date);

            _never = new CheckBox
            {
                Content = "永不过期（清除到期时间）",
                IsChecked = !current.HasValue,
                Margin = new Thickness(0, 12, 0, 0)
            };
            _date.IsEnabled = current.HasValue;
            _never.Checked += delegate { _date.IsEnabled = false; };
            _never.Unchecked += delegate
            {
                _date.IsEnabled = true;
                _date.Focus();
            };
            root.Children.Add(_never);

            root.Children.Add(new TextBlock
            {
                Text = "到期后该账户将无法再登录域。",
                Foreground = System.Windows.Media.Brushes.Gray,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0)
            });

            _error = new TextBlock
            {
                Foreground = System.Windows.Media.Brushes.Red,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 6, 0, 0)
            };
            root.Children.Add(_error);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 16, 0, 0)
            };
            root.Children.Add(buttons);

            Button ok = new Button { Content = "确定", Width = 88, IsDefault = true };
            ok.Click += Ok_Click;
            buttons.Children.Add(ok);

            Button cancel = new Button { Content = "取消", Width = 88, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
            cancel.Click += delegate { DialogResult = false; };
            buttons.Children.Add(cancel);

            Content = root;
            Loaded += delegate { if (_date.IsEnabled) _date.Focus(); };
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (_never.IsChecked == true)
            {
                Expiry = null;
                DialogResult = true;
                return;
            }

            if (!_date.SelectedDate.HasValue)
            {
                _error.Text = "请选择到期日期，或勾选“永不过期”。";
                _error.Visibility = Visibility.Visible;
                return;
            }

            // 到期时刻取当天 23:59:59
            Expiry = _date.SelectedDate.Value.Date.AddDays(1).AddSeconds(-1);
            DialogResult = true;
        }
    }
}
