using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ADConsole.Services;

namespace ADConsole.Dialogs
{
    /// <summary>
    /// 选择目标容器（OU / 内置容器）的树形对话框。
    /// 用 WinForms TreeView 还原 Windows AD 控制台的经典样式：
    /// 上级目录显示 +/- 展开框、虚线连接下级、每个容器前带对应图标。
    /// </summary>
    public class OuPickerDialog : Window
    {
        private readonly System.Windows.Forms.TreeView _tree;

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

            _tree = new System.Windows.Forms.TreeView();
            _tree.Dock = System.Windows.Forms.DockStyle.Fill;
            _tree.ShowLines = true;       // 虚线连接下级目录
            _tree.ShowPlusMinus = true;   // 上级目录显示 + 号
            _tree.ShowRootLines = true;
            _tree.HideSelection = false;
            _tree.ItemHeight = 20;
            _tree.ImageList = BuildIcons();

            if (root != null) AddNode(_tree.Nodes, root);

            System.Windows.Forms.Integration.WindowsFormsHost host =
                new System.Windows.Forms.Integration.WindowsFormsHost();
            host.Child = _tree;
            Grid.SetRow(host, 0);
            rootGrid.Children.Add(host);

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
                if (_tree.SelectedNode == null) return;
                SelectedDn = Convert.ToString(_tree.SelectedNode.Tag);
                DialogResult = true;
            };
            buttons.Children.Add(ok);

            _tree.AfterSelect += delegate
            {
                ok.IsEnabled = _tree.SelectedNode != null;
            };

            Content = rootGrid;

            // 展开到当前所在容器并选中它
            Loaded += delegate
            {
                System.Windows.Forms.TreeNode found = FindNode(_tree.Nodes, currentParentDn);
                if (found == null) return;
                for (System.Windows.Forms.TreeNode p = found.Parent; p != null; p = p.Parent) p.Expand();
                found.Expand();
                _tree.SelectedNode = found;
                found.EnsureVisible();
            };
        }

        private static void AddNode(System.Windows.Forms.TreeNodeCollection items, OuTreeNode node)
        {
            if (node == null) return;

            System.Windows.Forms.TreeNode tn = new System.Windows.Forms.TreeNode(node.Title);
            tn.Tag = node.DistinguishedName;

            // 与 dsa.msc 一致：域根 / OU / 内置容器各有图标
            if (node.Kind == AdKind.Domain) tn.ImageKey = "domain";
            else if (node.Kind == AdKind.OrganizationalUnit) tn.ImageKey = "ou";
            else tn.ImageKey = "container";
            tn.SelectedImageKey = tn.ImageKey;

            items.Add(tn);
            foreach (OuTreeNode child in node.Children) AddNode(tn.Nodes, child);
        }

        private static System.Windows.Forms.TreeNode FindNode(
            System.Windows.Forms.TreeNodeCollection items, string dn)
        {
            if (string.IsNullOrEmpty(dn)) return null;
            foreach (System.Windows.Forms.TreeNode tn in items)
            {
                if (string.Equals(Convert.ToString(tn.Tag), dn, StringComparison.OrdinalIgnoreCase))
                    return tn;
                System.Windows.Forms.TreeNode child = FindNode(tn.Nodes, dn);
                if (child != null) return child;
            }
            return null;
        }

        /// <summary>用程序内嵌的 ico 资源构造经典树的 16x16 图标表</summary>
        private static System.Windows.Forms.ImageList BuildIcons()
        {
            System.Windows.Forms.ImageList list = new System.Windows.Forms.ImageList();
            list.ImageSize = new System.Drawing.Size(16, 16);
            list.ColorDepth = System.Windows.Forms.ColorDepth.Depth32Bit;

            string[] names = new string[] { "domain", "ou", "container" };
            foreach (string name in names)
            {
                System.Drawing.Bitmap bmp = LoadBitmap(name);
                if (bmp != null) list.Images.Add(name, bmp);
            }
            return list;
        }

        private static System.Drawing.Bitmap LoadBitmap(string name)
        {
            try
            {
                Uri uri = new Uri("pack://application:,,,/icons/" + name + ".ico", UriKind.Absolute);
                Stream stream = Application.GetResourceStream(uri).Stream;
                using (stream)
                using (System.Drawing.Icon icon = new System.Drawing.Icon(stream))
                {
                    return icon.ToBitmap();
                }
            }
            catch
            {
                return null; // 图标缺失不影响选择功能
            }
        }
    }
}
