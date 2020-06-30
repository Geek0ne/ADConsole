using System;
using System.Windows;
using System.Windows.Controls;

namespace ADConsole.Dialogs
{
    /// <summary>
    /// 高风险操作的输入确认框：必须手动输入对象名才能继续。
    /// 用于删除等不可恢复操作，避免“顺手点一下确认”。
    /// </summary>
    public class ConfirmDeleteDialog : Window
    {
        private readonly string _expected;
        private readonly TextBox _input;
        private readonly Button _ok;

        public ConfirmDeleteDialog(string title, string message, string expected)
        {
            _expected = expected == null ? string.Empty : expected.Trim();

            Title = title;
            Width = 480;
            SizeToContent = SizeToContent.Height;
            MinHeight = 230;
            MaxHeight = 430;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            UiHelper.TrySetAppIcon(this);

            Grid root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock msg = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            Grid.SetRow(msg, 0);
            root.Children.Add(msg);

            _input = new TextBox { Margin = new Thickness(0, 0, 0, 6) };
            Grid.SetRow(_input, 1);
            root.Children.Add(_input);

            TextBlock hint = new TextBlock
            {
                Text = "请输入「" + _expected + "」以确认（不区分大小写）。",
                Foreground = System.Windows.Media.Brushes.Gray,
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetRow(hint, 2);
            root.Children.Add(hint);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 14, 0, 0)
            };
            Grid.SetRow(buttons, 3);
            root.Children.Add(buttons);

            Button cancel = new Button { Content = "取消", Width = 88, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            cancel.Click += delegate { DialogResult = false; };
            buttons.Children.Add(cancel);

            _ok = new Button { Content = "删除", Width = 88, IsDefault = true, IsEnabled = false };
            _ok.Click += delegate { DialogResult = true; };
            buttons.Children.Add(_ok);

            _input.TextChanged += delegate
            {
                _ok.IsEnabled = string.Equals(_input.Text.Trim(), _expected,
                    StringComparison.OrdinalIgnoreCase);
            };

            Content = root;
            Loaded += delegate { _input.Focus(); };
        }

        /// <summary>显示确认框；用户输入正确并点击删除时返回 true</summary>
        public static bool Confirm(Window owner, string title, string message, string expected)
        {
            ConfirmDeleteDialog dlg = new ConfirmDeleteDialog(title, message, expected);
            dlg.Owner = owner;
            return dlg.ShowDialog() == true;
        }
    }
}
