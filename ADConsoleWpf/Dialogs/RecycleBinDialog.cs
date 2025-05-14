using System;
using System.Windows;
using System.Windows.Controls;
using ADConsole.Services;

namespace ADConsole.Dialogs
{
    /// <summary>回收站：查看已删除对象并尝试还原</summary>
    public class RecycleBinDialog : Window
    {
        private readonly AdService _svc;
        private readonly DataGrid _grid;
        private readonly Button _restoreBtn;

        public RecycleBinDialog(AdService svc)
        {
            _svc = svc;
            Title = "回收站 - " + svc.DomainDns;
            Width = 780;
            Height = 540;
            MinWidth = 560;
            MinHeight = 380;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            UiHelper.TrySetAppIcon(this);

            Grid root = new Grid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock hint = new TextBlock
            {
                Text = "列表来自 Deleted Objects 容器。还原会把对象移回原位置，请先在测试域验证。",
                Foreground = System.Windows.Media.Brushes.Gray,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(hint, 0);
            root.Children.Add(hint);

            _grid = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                SelectionMode = DataGridSelectionMode.Single
            };

            DataGridTextColumn c1 = new DataGridTextColumn();
            c1.Header = "名称"; c1.Binding = new System.Windows.Data.Binding("Name"); c1.Width = 180;
            _grid.Columns.Add(c1);
            DataGridTextColumn c2 = new DataGridTextColumn();
            c2.Header = "原位置"; c2.Binding = new System.Windows.Data.Binding("LastKnownParent"); c2.Width = 260;
            _grid.Columns.Add(c2);
            DataGridTextColumn c3 = new DataGridTextColumn();
            c3.Header = "删除时间"; c3.Binding = new System.Windows.Data.Binding("WhenChanged");
            c3.Binding.StringFormat = "yyyy-MM-dd HH:mm"; c3.Width = 130;
            _grid.Columns.Add(c3);
            DataGridTextColumn c4 = new DataGridTextColumn();
            c4.Header = "Distinguished Name"; c4.Binding = new System.Windows.Data.Binding("DistinguishedName");
            c4.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
            _grid.Columns.Add(c4);

            _grid.SelectionChanged += delegate { UpdateButtons(); };
            Grid.SetRow(_grid, 1);
            root.Children.Add(_grid);

            Grid buttons = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            Grid.SetRow(buttons, 2);
            root.Children.Add(buttons);

            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(left);

            _restoreBtn = new Button { Content = "还原…", Width = 90, IsEnabled = false };
            _restoreBtn.Click += Restore_Click;
            left.Children.Add(_restoreBtn);

            Button refresh = new Button { Content = "刷新", Width = 88, Margin = new Thickness(8, 0, 0, 0) };
            refresh.Click += delegate { Reload(); };
            left.Children.Add(refresh);

            StackPanel right = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            buttons.Children.Add(right);

            Button close = new Button { Content = "关闭", Width = 88, IsCancel = true };
            close.Click += delegate { Close(); };
            right.Children.Add(close);

            Content = root;
            Loaded += delegate { Reload(); };
        }

        private void Reload()
        {
            try
            {
                _grid.ItemsSource = _svc.GetDeletedObjects(500);
                UpdateButtons();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "读取回收站失败：\n\n" + AdError.Describe(ex), "回收站",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void UpdateButtons()
        {
            AdObject o = _grid.SelectedItem as AdObject;
            _restoreBtn.IsEnabled = o != null && !string.IsNullOrEmpty(o.LastKnownParent);
        }

        private void Restore_Click(object sender, RoutedEventArgs e)
        {
            AdObject o = _grid.SelectedItem as AdObject;
            if (o == null) return;
            if (string.IsNullOrEmpty(o.LastKnownParent))
            {
                MessageBox.Show(this, "该对象没有记录原位置，无法自动还原。", "还原对象",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (MessageBox.Show(this,
                    "确定要还原「" + o.Name + "」到：\n" + o.LastKnownParent + " 吗？",
                    "还原对象", MessageBoxButton.YesNo, MessageBoxImage.Question,
                    MessageBoxResult.No) != MessageBoxResult.Yes) return;

            try
            {
                _svc.RestoreDeletedObject(o.DistinguishedName, o.LastKnownParent, o.Name);
                MessageBox.Show(this, "已还原。", "还原对象",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                Reload();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "还原失败：\n\n" + AdError.Describe(ex), "还原对象",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
