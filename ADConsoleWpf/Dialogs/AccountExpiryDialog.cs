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
            Width = 440;
            SizeToContent = SizeToContent.Height;
            MinHeight = 230;
            MaxHeight = 380;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            UiHelper.TrySetAppIcon(this);

            Grid root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock lb = new TextBlock
            {
                Text = "账户：" + (string.IsNullOrEmpty(account) ? "（未命名）" : account),
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid.SetRow(lb, 0);
            root.Children.Add(lb);

            _date = new DatePicker
            {
                SelectedDate = current.HasValue ? current.Value.Date : DateTime.Today.AddMonths(3)
            };
            Grid.SetRow(_date, 1);
            root.Children.Add(_date);

            _never = new CheckBox
            {
                Content = "永不过期（清除到期时间）",
                IsChecked = !current.HasValue,
                Margin = new Thickness(0, 10, 0, 0)
            };
            _date.IsEnabled = current.HasValue;
            _never.Checked += delegate { _date.IsEnabled = false; };
            _never.Unchecked += delegate { _date.IsEnabled = true; };
            Grid.SetRow(_never, 2);
            root.Children.Add(_never);

            _error = new TextBlock
            {
                Foreground = System.Windows.Media.Brushes.Red,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 8, 0, 0)
            };
            Grid.SetRow(_error, 3);
            root.Children.Add(_error);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 14, 0, 0)
            };
            Grid.SetRow(buttons, 4);
            root.Children.Add(buttons);

            Button cancel = new Button { Content = "取消", Width = 88, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            cancel.Click += delegate { DialogResult = false; };
            buttons.Children.Add(cancel);

            Button ok = new Button { Content = "确定", Width = 88, IsDefault = true };
            ok.Click += Ok_Click;
            buttons.Children.Add(ok);

            Content = root;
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
