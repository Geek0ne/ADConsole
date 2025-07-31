using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ADConsole.Dialogs
{
    /// <summary>通用单行输入对话框（重命名等操作用）</summary>
    public class InputDialog : Window
    {
        private readonly TextBox _box;
        private readonly TextBlock _error;
        private readonly CheckBox _check;

        public string Value { get; private set; }
        /// <summary>可选勾选项的状态（未提供勾选项时为 false）</summary>
        public bool Checked { get; private set; }

        public InputDialog(string title, string label, string initial, string hint,
            string checkText = null, bool checkDefault = false)
        {
            Title = title;
            Width = 440;
            SizeToContent = SizeToContent.Height;
            MinHeight = 190;
            MaxHeight = 360;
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

            int row = 0;

            TextBlock lb = new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) };
            Grid.SetRow(lb, row++);
            root.Children.Add(lb);

            _box = new TextBox { Text = initial ?? "" };
            Grid.SetRow(_box, row++);
            root.Children.Add(_box);

            if (!string.IsNullOrEmpty(checkText))
            {
                _check = new CheckBox
                {
                    Content = checkText,
                    IsChecked = checkDefault,
                    Margin = new Thickness(0, 10, 0, 0)
                };
                Grid.SetRow(_check, row++);
                root.Children.Add(_check);
            }

            StackPanel hints = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            Grid.SetRow(hints, row++);
            root.Children.Add(hints);

            if (!string.IsNullOrEmpty(hint))
            {
                hints.Children.Add(new TextBlock
                {
                    Text = hint,
                    Foreground = Brushes.Gray,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            _error = new TextBlock
            {
                Foreground = Brushes.Red,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            hints.Children.Add(_error);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 14, 0, 0)
            };
            Grid.SetRow(buttons, row++);
            root.Children.Add(buttons);

            Button ok = new Button { Content = "确定", Width = 88, IsDefault = true };
            ok.Click += Ok_Click;
            buttons.Children.Add(ok);

            Button cancel = new Button { Content = "取消", Width = 88, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
            cancel.Click += delegate { DialogResult = false; };
            buttons.Children.Add(cancel);

            Content = root;
            Loaded += delegate { _box.Focus(); _box.SelectAll(); };
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            string v = _box.Text.Trim();
            if (v.Length == 0)
            {
                _error.Text = "内容不能为空。";
                _error.Visibility = Visibility.Visible;
                return;
            }
            Value = v;
            Checked = _check != null && _check.IsChecked == true;
            DialogResult = true;
        }

        /// <summary>显示输入框；取消时返回 null</summary>
        public static string Prompt(Window owner, string title, string label, string initial, string hint)
        {
            InputDialog dlg = new InputDialog(title, label, initial, hint);
            dlg.Owner = owner;
            return dlg.ShowDialog() == true ? dlg.Value : null;
        }
    }
}
