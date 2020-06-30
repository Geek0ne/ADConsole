using System;
using System.Windows;
using System.Windows.Controls;
using ADConsole.Services;

namespace ADConsole.Dialogs
{
    /// <summary>选择目标容器（OU / 内置容器）的树形对话框</summary>
    public class OuPickerDialog : Window
    {
        private readonly TreeView _tree;

        /// <summary>用户选中的目标容器 DN</summary>
        public string SelectedDn { get; private set; }

        public OuPickerDialog(OuTreeNode root, string currentParentDn)
        {
            Title = "选择目标容器";
            Width = 460;
            Height = 520;
            MinWidth = 380;
            MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            UiHelper.TrySetAppIcon(this);

            Grid rootGrid = new Grid { Margin = new Thickness(14) };
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _tree = new TreeView();
            Grid.SetRow(_tree, 0);
            rootGrid.Children.Add(_tree);

            if (root != null) AddNode(_tree, root);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            Grid.SetRow(buttons, 1);
            rootGrid.Children.Add(buttons);

            Button cancel = new Button { Content = "取消", Width = 88, IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
            cancel.Click += delegate { DialogResult = false; };
            buttons.Children.Add(cancel);

            Button ok = new Button { Content = "移动到这里", Width = 104, IsDefault = true, IsEnabled = false };
            ok.Click += delegate
            {
                SelectedDn = _tree.SelectedItem == null ? null : (string)((TreeViewItem)_tree.SelectedItem).Tag;
                DialogResult = true;
            };
            buttons.Children.Add(ok);

            _tree.SelectedItemChanged += delegate
            {
                TreeViewItem item = _tree.SelectedItem as TreeViewItem;
                ok.IsEnabled = item != null && !string.IsNullOrEmpty(item.Tag as string);
            };

            Content = rootGrid;

            // 展开到当前所在容器并选中它
            Loaded += delegate
            {
                TreeViewItem found = FindItem(_tree.Items, currentParentDn);
                if (found == null) return;

                DependencyObject current = found;
                while (current != null)
                {
                    TreeViewItem parentItem = ItemsControl.ItemsControlFromItemContainer(current) as TreeViewItem;
                    if (parentItem != null) parentItem.IsExpanded = true;
                    current = parentItem;
                }
                found.IsExpanded = true;
                found.IsSelected = true;
                found.BringIntoView();
            };
        }

        private static void AddNode(ItemsControl owner, OuTreeNode node)
        {
            if (node == null) return;

            TreeViewItem item = new TreeViewItem();
            item.Header = node.Title;
            item.Tag = node.DistinguishedName;
            item.IsExpanded = owner is TreeView; // 只展开根，其余按需
            owner.Items.Add(item);

            foreach (OuTreeNode child in node.Children) AddNode(item, child);
        }

        private static TreeViewItem FindItem(ItemCollection items, string dn)
        {
            if (string.IsNullOrEmpty(dn)) return null;
            foreach (object o in items)
            {
                TreeViewItem item = o as TreeViewItem;
                if (item == null) continue;
                if (string.Equals(item.Tag as string, dn, StringComparison.OrdinalIgnoreCase)) return item;
                TreeViewItem child = FindItem(item.Items, dn);
                if (child != null) return child;
            }
            return null;
        }
    }
}
