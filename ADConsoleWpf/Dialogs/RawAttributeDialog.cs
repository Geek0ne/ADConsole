using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using ADConsole.Services;

namespace ADConsole.Dialogs
{
    /// <summary>
    /// 原始属性编辑器：查看对象的全部 LDAP 属性，并在有写权限时直接修改。
    /// 高风险操作，保存前会二次确认。
    /// </summary>
    public class RawAttributeDialog : Window
    {
        private readonly AdService _svc;
        private readonly AdObject _target;
        private readonly bool _canWrite;

        private readonly DataGrid _grid;
        private readonly TextBox _filter;
        private readonly TextBox _valueBox;
        private readonly TextBlock _attrLabel;
        private readonly Button _saveBtn;
        private readonly Button _clearBtn;

        private List<KeyValueRow> _all = new List<KeyValueRow>();

        public RawAttributeDialog(AdService svc, AdObject target, bool canWrite)
        {
            _svc = svc;
            _target = target;
            _canWrite = canWrite;

            Title = "原始属性编辑器 - " + target.DisplayNameOrName;
            Width = 760;
            Height = 600;
            MinWidth = 560;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            UiHelper.TrySetAppIcon(this);

            Grid root = new Grid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock warn = new TextBlock
            {
                Text = "直接修改 AD 属性有风险：错误的属性值可能导致对象异常。请确认后再保存。",
                Foreground = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(0xB4, 0x5F, 0x06)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(warn, 0);
            root.Children.Add(warn);

            StackPanel filterRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(filterRow, 1);
            root.Children.Add(filterRow);

            filterRow.Children.Add(new TextBlock
            {
                Text = "筛选：",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            });
            _filter = new TextBox { Width = 260 };
            _filter.TextChanged += delegate { ApplyFilter(); };
            filterRow.Children.Add(_filter);

            _grid = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                SelectionMode = DataGridSelectionMode.Single
            };
            DataGridTextColumn c1 = new DataGridTextColumn();
            c1.Header = "属性";
            c1.Binding = new System.Windows.Data.Binding("Key");
            c1.Width = 240;
            _grid.Columns.Add(c1);
            DataGridTextColumn c2 = new DataGridTextColumn();
            c2.Header = "值";
            c2.Binding = new System.Windows.Data.Binding("Value");
            c2.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
            _grid.Columns.Add(c2);
            _grid.SelectionChanged += Grid_SelectionChanged;
            Grid.SetRow(_grid, 2);
            root.Children.Add(_grid);

            StackPanel editor = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            Grid.SetRow(editor, 3);
            root.Children.Add(editor);

            _attrLabel = new TextBlock
            {
                Text = "（选择上面的属性）",
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 4)
            };
            editor.Children.Add(_attrLabel);

            _valueBox = new TextBox
            {
                Height = 64,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                IsEnabled = false
            };
            editor.Children.Add(_valueBox);

            editor.Children.Add(new TextBlock
            {
                Text = "保存会用输入内容替换该属性的全部值（多值属性会合并为单值）；清空表示删除该属性。二进制属性只读。",
                Foreground = System.Windows.Media.Brushes.Gray,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            });

            Grid buttons = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            Grid.SetRow(buttons, 4);
            root.Children.Add(buttons);

            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(left);

            _saveBtn = new Button { Content = "保存", Width = 88, IsEnabled = false };
            _saveBtn.Click += Save_Click;
            left.Children.Add(_saveBtn);

            _clearBtn = new Button { Content = "清空属性", Width = 96, IsEnabled = false, Margin = new Thickness(8, 0, 0, 0) };
            _clearBtn.Click += Clear_Click;
            left.Children.Add(_clearBtn);

            Button copyBtn = new Button { Content = "复制值", Width = 88, Margin = new Thickness(8, 0, 0, 0) };
            copyBtn.Click += delegate
            {
                try
                {
                    if (string.IsNullOrEmpty(_valueBox.Text)) return;
                    Clipboard.SetText(_valueBox.Text);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "复制失败：\n\n" + ex.Message, "原始属性编辑器",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };
            left.Children.Add(copyBtn);

            StackPanel right = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            buttons.Children.Add(right);

            Button refresh = new Button { Content = "刷新", Width = 88 };
            refresh.Click += delegate { Reload(); };
            right.Children.Add(refresh);

            Button close = new Button { Content = "关闭", Width = 88, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) };
            close.Click += delegate { Close(); };
            right.Children.Add(close);

            Content = root;

            Loaded += delegate { Reload(); };
        }

        private void Reload()
        {
            try
            {
                _all = _svc.GetRawAttributes(_target.DistinguishedName);
            }
            catch (Exception ex)
            {
                _all = new List<KeyValueRow>();
                MessageBox.Show(this, "读取属性失败：\n\n" + AdError.Describe(ex), "原始属性编辑器",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            string kw = _filter.Text.Trim();
            List<KeyValueRow> view = new List<KeyValueRow>();
            foreach (KeyValueRow r in _all)
            {
                if (kw.Length == 0 ||
                    r.Key.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (r.Value ?? "").IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    view.Add(r);
                }
            }

            _grid.ItemsSource = view;
            _valueBox.Text = "";
            _valueBox.IsEnabled = false;
            _attrLabel.Text = "（选择上面的属性）";
            _saveBtn.IsEnabled = false;
            _clearBtn.IsEnabled = false;
        }

        private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            KeyValueRow row = _grid.SelectedItem as KeyValueRow;
            if (row == null)
            {
                _attrLabel.Text = "（选择上面的属性）";
                _valueBox.Text = "";
                _valueBox.IsEnabled = false;
                _saveBtn.IsEnabled = false;
                _clearBtn.IsEnabled = false;
                return;
            }

            _attrLabel.Text = row.Key +
                (row.IsMultiValued ? "（多值）" : "") +
                (row.IsBinary ? "（二进制，只读）" : "");
            _valueBox.Text = row.Value ?? "";

            bool editable = _canWrite && !row.IsBinary;
            _valueBox.IsEnabled = editable;
            _saveBtn.IsEnabled = editable;
            _clearBtn.IsEnabled = editable;
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            KeyValueRow row = _grid.SelectedItem as KeyValueRow;
            if (row == null) return;

            if (MessageBox.Show(this,
                    "确定要修改属性「" + row.Key + "」吗？\n\n新值：" + Shorten(_valueBox.Text),
                    "确认修改", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                    MessageBoxResult.No) != MessageBoxResult.Yes) return;

            try
            {
                _svc.SetRawAttribute(_target.DistinguishedName, row.Key, _valueBox.Text);
                Reload();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "保存失败：\n\n" + AdError.Describe(ex), "原始属性编辑器",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            KeyValueRow row = _grid.SelectedItem as KeyValueRow;
            if (row == null) return;

            if (MessageBox.Show(this, "确定要清空属性「" + row.Key + "」吗？",
                    "确认清空", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                    MessageBoxResult.No) != MessageBoxResult.Yes) return;

            try
            {
                _svc.SetRawAttribute(_target.DistinguishedName, row.Key, "");
                Reload();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "清空失败：\n\n" + AdError.Describe(ex), "原始属性编辑器",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string Shorten(string s)
        {
            if (string.IsNullOrEmpty(s)) return "（空）";
            return s.Length <= 120 ? s : s.Substring(0, 120) + "…";
        }
    }
}
