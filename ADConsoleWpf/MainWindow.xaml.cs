using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ADConsole.Services;
using ADConsole.Dialogs;
using Microsoft.Win32;

namespace ADConsole
{
    /// <summary>供菜单 IsEnabled 绑定使用的简单视图模型</summary>
    public class MainViewModel : INotifyPropertyChanged
    {
        private bool _canWrite;
        public bool CanWrite
        {
            get { return _canWrite; }
            set
            {
                if (_canWrite == value) return;
                _canWrite = value;
                OnPropertyChanged("CanWrite");
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged(string name)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>主窗口</summary>
    public partial class MainWindow : Window
    {
        private readonly AdService _svc = new AdService();
        private readonly MainViewModel _vm = new MainViewModel();

        private PermissionLevel _level = PermissionLevel.ReadOnly;           // 登录时的基准权限
        private PermissionLevel _effectiveLevel = PermissionLevel.ReadOnly;  // 当前选中对象的有效权限
        private HashSet<string> _tokenSids;
        private readonly Dictionary<string, PermissionLevel> _permCache =
            new Dictionary<string, PermissionLevel>(StringComparer.OrdinalIgnoreCase);
        private int _permSeq;
        private OuTreeNode _treeRoot;
        private OuTreeNode _currentNode;
        private AdKind _mode = AdKind.User;
        private List<AdObject> _currentList = new List<AdObject>();
        private ContextMenu _rowMenu;
        private string _loginSam;
        private int _loadSeq;

        public MainWindow(StoredCredential cred)
        {
            InitializeComponent();
            DataContext = _vm;

            // 状态栏账户徽标的人头图标（系统图标重着色；资源缺失时为 null，不影响功能）
            AccountIcon.Source = LoadIcon("user");

            try
            {
                _svc.Connect(cred);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "连接域失败：\n\n" + AdError.Describe(ex),
                    "AD 控制台", MessageBoxButton.OK, MessageBoxImage.Error);
                throw;
            }

            _loginSam = SamFromCredential(cred);

            Title = "AD 域控管理控制台 - " + _svc.DomainDns;
            ConnDomain.Text = _svc.PdcHost;
            ConnAccount.Text = cred.UserName;
            ConnDetail.Text = "  |  " + _svc.RootDn;

            // 权限在窗口显示后再检测，先给出明确状态，避免看起来像“只读”
            PermText.Text = "检测中…";
            PermBadge.Background = new SolidColorBrush(Color.FromRgb(0xE2, 0xE3, 0xE5));
            PermText.Foreground = new SolidColorBrush(Color.FromRgb(0x38, 0x3D, 0x41));
            PermBadge.ToolTip = "正在检测当前账户的写权限…";

            BuildContextMenu();

            // 关键性能优化：不在构造函数里阻塞建树和查询，
            // 等窗口显示出来后再在后台加载，登录后能立即看到主界面。
            Loaded += MainWindow_Loaded;
        }

        private static string SamFromCredential(StoredCredential cred)
        {
            string sam = cred == null ? null : cred.UserName;
            if (string.IsNullOrEmpty(sam)) return null;
            int i = sam.IndexOf('\\');
            if (i >= 0) sam = sam.Substring(i + 1);
            i = sam.IndexOf('@');
            if (i >= 0) sam = sam.Substring(0, i);
            return sam;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            Loaded -= MainWindow_Loaded;
            ApplyUiSettings();
            InitializeDirectoryAsync();
        }

        /// <summary>恢复上次的窗口大小、查看类型与列开关</summary>
        private void ApplyUiSettings()
        {
            Dictionary<string, string> s = UiSettings.Load();
            string v;

            if (s.TryGetValue("WindowState", out v) && v == "Maximized")
            {
                WindowState = WindowState.Maximized;
            }
            else
            {
                int n;
                if (s.TryGetValue("Width", out v) && int.TryParse(v, out n) &&
                    n >= MinWidth && n <= SystemParameters.WorkArea.Width) Width = n;
                if (s.TryGetValue("Height", out v) && int.TryParse(v, out n) &&
                    n >= MinHeight && n <= SystemParameters.WorkArea.Height) Height = n;
            }

            if (s.TryGetValue("Kind", out v))
            {
                int i;
                if (int.TryParse(v, out i) && i >= 0 && i < KindBox.Items.Count) KindBox.SelectedIndex = i;
            }
            ShowDeptItem.IsChecked = s.ContainsKey("ShowDept") && s["ShowDept"] == "1";
            ShowTitleItem.IsChecked = s.ContainsKey("ShowTitle") && s["ShowTitle"] == "1";
            UpdateColumnVisibility();
        }

        /// <summary>退出时保存界面状态</summary>
        private void SaveUiSettings()
        {
            Dictionary<string, string> s = new Dictionary<string, string>();
            Rect bounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, Width, Height)
                : RestoreBounds;

            s["WindowState"] = WindowState == WindowState.Maximized ? "Maximized" : "Normal";
            s["Width"] = bounds.Width.ToString("0");
            s["Height"] = bounds.Height.ToString("0");
            s["Kind"] = KindBox.SelectedIndex.ToString();
            s["ShowDept"] = ShowDeptItem.IsChecked ? "1" : "0";
            s["ShowTitle"] = ShowTitleItem.IsChecked ? "1" : "0";
            UiSettings.Save(s);
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            SaveUiSettings();
            base.OnClosing(e);
        }

        /// <summary>快捷键：F5 刷新；列表内 Enter 查看属性、Delete 删除、Ctrl+C 复制 DN</summary>
        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F5)
            {
                Menu_Refresh(null, null);
                e.Handled = true;
                return;
            }

            // 只在列表获得焦点时处理，避免干扰搜索框等输入控件
            if (!ObjectGrid.IsKeyboardFocusWithin) return;

            AdObject o = Selected;
            if (o == null) return;

            if (e.Key == Key.Enter)
            {
                ShowDetails(o);
                e.Handled = true;
            }
            else if (e.Key == Key.Delete)
            {
                if (o.Kind == AdKind.Computer) Menu_CompDelete(null, null);
                else if (o.Kind == AdKind.User) Menu_DeleteUser(null, null);
                e.Handled = true;
            }
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
            {
                CopyToClipboard(o.DistinguishedName, "DN");
                e.Handled = true;
            }
        }

        /// <summary>窗口显示后在后台加载权限、OU 树和列表，避免阻塞登录</summary>
        private async void InitializeDirectoryAsync()
        {
            SetStatus("正在初始化目录数据…");

            string sam = _loginSam;
            HashSet<string> sids = null;
            PermissionLevel level = PermissionLevel.ReadOnly;
            OuTreeNode tree = null;
            Exception treeError = null;

            try
            {
                await Task.Run(delegate
                {
                    try
                    {
                        string userDn = _svc.FindUserDn(sam);
                        if (!string.IsNullOrEmpty(userDn))
                        {
                            sids = PermissionService.GetTokenGroupSids(userDn,
                                _svc.LdapHost, _svc.AuthUser, _svc.AuthPassword);
                            level = PermissionService.GetLevel(_svc.RootDn, sids,
                                _svc.LdapHost, _svc.AuthUser, _svc.AuthPassword);
                        }
                    }
                    catch (Exception ex)
                    {
                        ADConsole.Services.AppLog.Write("初始化权限或目录树失败", ex);
                        }

                    try
                    {
                        tree = _svc.BuildOuTree();
                    }
                    catch (Exception ex)
                    {
                        treeError = ex;
                    }
                });
            }
            catch (Exception ex)
            {
                treeError = ex;
            }

            _tokenSids = sids ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _level = level;
            _permCache[_svc.RootDn] = level;
            ApplyWriteGate(level);

            if (tree != null)
            {
                _treeRoot = tree;
                TreeOu.Items.Clear();
                TreeOu.Items.Add(MakeNode(tree));
                if (TreeOu.Items.Count > 0)
                {
                    ((TreeViewItem)TreeOu.Items[0]).IsSelected = true;
                }
            }
            else
            {
                SetStatus("OU 树加载失败");
                if (treeError != null)
                {
                    MessageBox.Show(this, "加载 OU 树失败：\n\n" + AdError.Describe(treeError),
                        "AD 控制台", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        /// <summary>
        /// 按当前选中的对象重算写权限。
        /// 域管理员直接放行；其余账户读取该对象自身的 DACL（AD 已合并父级继承 ACE），
        /// 因此委派在某个 OU 上的管理员只有选中该 OU 时才获得写权限。
        /// 结果按 DN 缓存，重复切换不重复查询。
        /// </summary>
        private async void RefreshWriteGate(string dn)
        {
            int seq = ++_permSeq;

            if (_level == PermissionLevel.DomainAdmin)
            {
                ApplyWriteGate(PermissionLevel.DomainAdmin);
                return;
            }
            if (string.IsNullOrEmpty(dn))
            {
                ApplyWriteGate(PermissionLevel.ReadOnly);
                return;
            }

            PermissionLevel cached;
            if (_permCache.TryGetValue(dn, out cached))
            {
                ApplyWriteGate(cached);
                return;
            }

            HashSet<string> sids = _tokenSids;
            string host = _svc.LdapHost;
            string user = _svc.AuthUser;
            string pwd = _svc.AuthPassword;
            PermissionLevel result = PermissionLevel.ReadOnly;

            await Task.Run(delegate
            {
                result = PermissionService.GetLevel(dn, sids, host, user, pwd);
            });

            // 期间用户又选了别的对象，丢弃过期结果
            if (seq != _permSeq) return;
            _permCache[dn] = result;
            ApplyWriteGate(result);
        }

        private void ApplyWriteGate(PermissionLevel level)
        {
            _effectiveLevel = level;
            _vm.CanWrite = (level != PermissionLevel.ReadOnly);
            UpdatePermBadge();
        }

        private void UpdatePermBadge()
        {
            PermissionLevel level = _effectiveLevel;
            PermText.Text = PermissionService.ShortName(level);
            if (level == PermissionLevel.DomainAdmin)
            {
                PermBadge.Background = new SolidColorBrush(Color.FromRgb(0xD4, 0xED, 0xDA));
                PermText.Foreground = new SolidColorBrush(Color.FromRgb(0x15, 0x57, 0x24));
            }
            else if (level == PermissionLevel.Delegated)
            {
                PermBadge.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF3, 0xCD));
                PermText.Foreground = new SolidColorBrush(Color.FromRgb(0x85, 0x64, 0x04));
            }
            else
            {
                PermBadge.Background = new SolidColorBrush(Color.FromRgb(0xE2, 0xE3, 0xE5));
                PermText.Foreground = new SolidColorBrush(Color.FromRgb(0x38, 0x3D, 0x41));
            }
            PermBadge.ToolTip = PermissionService.Describe(level) + "\n（按当前选中对象判定）";
        }

        // ---------------- 树 ----------------

        private TreeViewItem MakeNode(OuTreeNode node)
        {
            TreeViewItem item = new TreeViewItem();

            // 图标 + 文字（对齐 dsa.msc 的树样式）
            StackPanel header = new StackPanel();
            header.Orientation = Orientation.Horizontal;

            Image img = new Image();
            img.Source = GetKindIcon(node.Kind);
            img.Width = 16;
            img.Height = 16;
            img.Margin = new Thickness(0, 0, 5, 0);
            img.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(img);

            TextBlock tb = new TextBlock();
            tb.Text = node.Title;
            tb.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(tb);

            item.Header = header;
            item.Tag = node;
            item.ToolTip = node.Tip;
            item.IsExpanded = (node.Kind == AdKind.Domain);

            foreach (OuTreeNode c in node.Children)
            {
                item.Items.Add(MakeNode(c));
            }
            return item;
        }

        /// <summary>按对象类别取树节点图标；资源缺失时返回 null（树仍可用，只是无图标）</summary>
        private static ImageSource GetKindIcon(AdKind kind)
        {
            if (_kindIcons == null)
            {
                _kindIcons = new Dictionary<AdKind, ImageSource>();
                _kindIcons[AdKind.Domain] = LoadIcon("domain");
                _kindIcons[AdKind.OrganizationalUnit] = LoadIcon("ou");
                _kindIcons[AdKind.Container] = LoadIcon("container");
            }
            ImageSource src;
            if (_kindIcons.TryGetValue(kind, out src)) return src;
            // 用户/组/计算机不在树上出现；兜底用容器图标
            if (_kindIcons.TryGetValue(AdKind.Container, out src)) return src;
            return null;
        }

        private static Dictionary<AdKind, ImageSource> _kindIcons;

        /// <summary>从嵌入资源加载 ico；失败返回 null，不影响功能</summary>
        private static ImageSource LoadIcon(string name)
        {
            try
            {
                Uri uri = new Uri("pack://application:,,,/icons/" + name + ".ico", UriKind.Absolute);
                BitmapImage bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = uri;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private void TreeOu_Selected(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            TreeViewItem item = TreeOu.SelectedItem as TreeViewItem;
            if (item == null) return;
            OuTreeNode node = item.Tag as OuTreeNode;
            if (node == null) return;

            _currentNode = node;
            RefreshWriteGate(node.DistinguishedName);
            LoadObjects();
        }

        /// <summary>右键时选中鼠标所在节点，符合使用习惯</summary>
        private void TreeOu_RightClick(object sender, MouseButtonEventArgs e)
        {
            DependencyObject src = e.OriginalSource as DependencyObject;
            TreeViewItem item = FindVisualParent<TreeViewItem>(src);
            if (item != null)
            {
                item.IsSelected = true;
                item.Focus();
            }
        }

        private void Menu_TreeProperties(object sender, RoutedEventArgs e)
        {
            OuTreeNode n = _currentNode;
            if (n == null) return;

            AdObject o = new AdObject();
            o.Kind = n.Kind;
            o.Name = n.Title;
            o.DistinguishedName = n.DistinguishedName;

            RawAttributeDialog dlg = new RawAttributeDialog(_svc, o,
                _effectiveLevel != PermissionLevel.ReadOnly);
            dlg.Owner = this;
            dlg.ShowDialog();
        }

        private async void Menu_TreeRename(object sender, RoutedEventArgs e)
        {
            OuTreeNode n = _currentNode;
            if (n == null) return;
            if (n.Kind == AdKind.Domain ||
                string.Equals(n.DistinguishedName, _svc.RootDn, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "域根不能重命名。", "重命名",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string name = InputDialog.Prompt(this, "重命名", "新名称（CN）：", n.Title,
                "只修改对象名称（CN），不会修改其它属性。");
            if (string.IsNullOrEmpty(name) || name == n.Title) return;

            if (await RunWriteAsync("重命名对象", delegate
                {
                    _svc.RenameObject(n.DistinguishedName, name);
                }))
            {
                ReloadTree();
            }
        }

        private async void Menu_TreeMove(object sender, RoutedEventArgs e)
        {
            OuTreeNode n = _currentNode;
            if (n == null || _treeRoot == null) return;
            if (n.Kind == AdKind.Domain ||
                string.Equals(n.DistinguishedName, _svc.RootDn, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "域根不能移动。", "移动",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            OuPickerDialog dlg = new OuPickerDialog(_treeRoot,
                AdService.RemoveFirstRdn(n.DistinguishedName));
            dlg.Owner = this;
            if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.SelectedDn)) return;

            // 不能移动到自身或自己的子容器
            if (string.Equals(dlg.SelectedDn, n.DistinguishedName, StringComparison.OrdinalIgnoreCase) ||
                dlg.SelectedDn.EndsWith("," + n.DistinguishedName, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "不能把对象移动到自身或其子容器中。", "移动",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (await RunWriteAsync("移动对象", delegate
                {
                    _svc.MoveObject(n.DistinguishedName, dlg.SelectedDn);
                }))
            {
                ReloadTree();
            }
        }

        private void Menu_TreeCopyDn(object sender, RoutedEventArgs e)
        {
            OuTreeNode n = _currentNode;
            if (n != null) CopyToClipboard(n.DistinguishedName, "DN");
        }

        /// <summary>重命名/移动后重建 OU 树</summary>
        private async void ReloadTree()
        {
            try
            {
                OuTreeNode tree = await Task.Run(delegate { return _svc.BuildOuTree(); });
                _treeRoot = tree;
                TreeOu.Items.Clear();
                TreeOu.Items.Add(MakeNode(tree));
                if (TreeOu.Items.Count > 0) ((TreeViewItem)TreeOu.Items[0]).IsSelected = true;
                LoadObjects();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "刷新目录树失败：\n\n" + AdError.Describe(ex),
                    "AD 控制台", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ---------------- 列表 ----------------

        private async void LoadObjects()
        {
            if (_currentNode == null) return;

            OuTreeNode node = _currentNode;
            AdKind mode = _mode;
            string kw = SearchBox.Text == null ? string.Empty : SearchBox.Text.Trim();
            bool recursive = RecursiveBox.IsChecked == true;
            int seq = ++_loadSeq;

            SearchMode searchMode = SearchMode.Name;
            if (SearchModeBox.SelectedIndex == 1) searchMode = SearchMode.Prefix;
            else if (SearchModeBox.SelectedIndex == 2) searchMode = SearchMode.Dn;
            else if (SearchModeBox.SelectedIndex == 3) searchMode = SearchMode.LdapFilter;

            if (searchMode == SearchMode.LdapFilter && kw.Length == 0)
            {
                SetStatus("请输入 LDAP 过滤器，例如 (&(objectClass=user)(cn=admin))");
                return;
            }

            SetStatus("正在查询 " + node.Title + " …");
            Mouse.OverrideCursor = Cursors.Wait;

            List<AdObject> list = null;
            Exception error = null;
            bool truncated = false;
            try
            {
                list = await Task.Run(delegate
                {
                    return _svc.SearchObjects(mode, node.DistinguishedName, kw, recursive, searchMode, out truncated);
                });
            }
            catch (Exception ex)
            {
                error = ex;
            }

            // 期间用户又切换了节点/搜索条件，丢弃过期结果（先复位光标，避免泄漏）
            Mouse.OverrideCursor = null;
            if (seq != _loadSeq) return;

            if (error != null)
            {
                MessageBox.Show(this, "查询失败：\n\n" + AdError.Describe(error),
                    "AD 控制台", MessageBoxButton.OK, MessageBoxImage.Error);
                SetStatus("查询失败");
                return;
            }

            _currentList = list;
            ObjectGrid.ItemsSource = list;

            DetailGrid.ItemsSource = null;
            MemberGrid.ItemsSource = null;
            MemberOfGrid.ItemsSource = null;

            if (truncated)
                SetStatus("结果过多，仅显示前 " + AdService.MaxSearchResults + " 个对象，请缩小搜索范围或取消勾选“包含子容器”");
            else if (list.Count == 0)
                SetStatus("没有匹配的对象");
            else
                SetStatus("共 " + list.Count + " 个对象");
        }

        private void SetMode(AdKind kind)
        {
            _mode = kind;
            UpdateColumnVisibility();
            LoadObjects();
        }

        /// <summary>工具栏「查看」下拉：切换用户 / 组 / 计算机列表</summary>
        private void KindBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (KindBox == null) return;
            switch (KindBox.SelectedIndex)
            {
                case 1: SetMode(AdKind.Group); break;
                case 2: SetMode(AdKind.Computer); break;
                default: SetMode(AdKind.User); break;
            }
        }

        /// <summary>点击工具栏「显示列」打开可勾选的下拉菜单</summary>
        private void ColumnMenuButton_Click(object sender, RoutedEventArgs e)
        {
            ContextMenu menu = ColumnMenuButton.ContextMenu;
            if (menu == null) return;
            menu.PlacementTarget = ColumnMenuButton;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        /// <summary>勾选/取消列字段后立即刷新列表列可见性</summary>
        private void ColumnItem_Click(object sender, RoutedEventArgs e)
        {
            UpdateColumnVisibility();
        }

        /// <summary>
        /// 按当前对象类型控制列可见性：
        /// 组没有最后登录/密码时间；计算机没有部门/职位。
        /// 部门/说明、职位列需在「显示列」下拉中勾选后才显示。
        /// </summary>
        private void UpdateColumnVisibility()
        {
            if (DeptColumn == null || TitleColumn == null ||
                LastLogonColumn == null || PwdSetColumn == null) return;

            bool isUser = _mode == AdKind.User;
            bool isComputer = _mode == AdKind.Computer;

            LastLogonColumn.Visibility = (isUser || isComputer) ? Visibility.Visible : Visibility.Collapsed;
            PwdSetColumn.Visibility = isUser ? Visibility.Visible : Visibility.Collapsed;
            bool showDept = isUser && ShowDeptItem != null && ShowDeptItem.IsChecked;
            bool showTitle = isUser && ShowTitleItem != null && ShowTitleItem.IsChecked;
            DeptColumn.Visibility = showDept ? Visibility.Visible : Visibility.Collapsed;
            TitleColumn.Visibility = showTitle ? Visibility.Visible : Visibility.Collapsed;
            if (ShowDeptItem != null) ShowDeptItem.IsEnabled = isUser;
            if (ShowTitleItem != null) ShowTitleItem.IsEnabled = isUser;
        }

        // ---------------- 选中与详情 ----------------

        private AdObject Selected
        {
            get { return ObjectGrid.SelectedItem as AdObject; }
        }

        private void ObjectGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            int n = ObjectGrid.SelectedItems.Count;
            if (n > 1) SetStatus("已选 " + n + " 项：可批量启用/禁用或移动");

            AdObject o = Selected;
            RefreshWriteGate(o != null
                ? o.DistinguishedName
                : (_currentNode == null ? null : _currentNode.DistinguishedName));
        }

        /// <summary>清空搜索条件并重新加载当前容器</summary>
        private void ClearSearch_Click(object sender, RoutedEventArgs e)
        {
            SearchBox.Text = "";
            LoadObjects();
        }

        private void ObjectGrid_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            AdObject o = Selected;
            if (o == null) return;

            if (o.Kind == AdKind.OrganizationalUnit || o.Kind == AdKind.Container)
            {
                // 双击进入该容器：在树里查找并选中
                SelectTreeNode(o.DistinguishedName);
                return;
            }

            ShowDetails(o);
        }

        private void SelectTreeNode(string dn)
        {
            TreeViewItem found = FindNode(TreeOu.Items, dn);
            if (found != null)
            {
                found.IsSelected = true;
                found.BringIntoView();
            }
        }

        private TreeViewItem FindNode(ItemCollection items, string dn)
        {
            foreach (object o in items)
            {
                TreeViewItem tvi = o as TreeViewItem;
                if (tvi == null) continue;
                OuTreeNode n = tvi.Tag as OuTreeNode;
                if (n != null && string.Equals(n.DistinguishedName, dn, StringComparison.OrdinalIgnoreCase))
                    return tvi;

                TreeViewItem child = FindNode(tvi.Items, dn);
                if (child != null) return child;
            }
            return null;
        }

        private void ShowDetails(AdObject o)
        {
            List<KeyValueRow> rows = new List<KeyValueRow>();
            rows.Add(new KeyValueRow { Key = "名称", Value = o.Name });
            rows.Add(new KeyValueRow { Key = "显示名", Value = o.DisplayName });
            rows.Add(new KeyValueRow { Key = "登录名 (sAMAccountName)", Value = o.SamAccountName });
            rows.Add(new KeyValueRow { Key = "UPN", Value = o.UserPrincipalName });
            rows.Add(new KeyValueRow { Key = "对象类别", Value = o.Kind.ToString() });

            if (o.Kind == AdKind.User || o.Kind == AdKind.Computer)
            {
                rows.Add(new KeyValueRow { Key = "启用状态", Value = o.Enabled ? "已启用" : "已禁用" });
            }
            if (o.Kind == AdKind.User)
            {
                rows.Add(new KeyValueRow { Key = "锁定状态", Value = o.LockedOut ? "已锁定" : "未锁定" });
                rows.Add(new KeyValueRow { Key = "邮箱", Value = o.Email });
                rows.Add(new KeyValueRow { Key = "部门", Value = o.Department });
                rows.Add(new KeyValueRow { Key = "职位", Value = o.Title });
                rows.Add(new KeyValueRow { Key = "电话", Value = o.Phone });
                rows.Add(new KeyValueRow { Key = "办公室", Value = o.Office });
                rows.Add(new KeyValueRow { Key = "密码最后设置", Value = FormatDate(o.PasswordLastSet) });
                rows.Add(new KeyValueRow { Key = "密码永不过期", Value = o.PasswordNeverExpires ? "是" : "否" });
                rows.Add(new KeyValueRow { Key = "最近登录(近似)", Value = FormatDate(o.LastLogonApprox) });
            }
            if (o.Kind == AdKind.Computer)
            {
                rows.Add(new KeyValueRow { Key = "DNS 主机名", Value = o.DnsHostName });
                rows.Add(new KeyValueRow { Key = "操作系统", Value = o.OperatingSystem });
            }
            if (o.Kind == AdKind.Group)
            {
                rows.Add(new KeyValueRow { Key = "组类别", Value = o.GroupCategory });
                rows.Add(new KeyValueRow { Key = "组作用域", Value = o.GroupScope });
            }

            rows.Add(new KeyValueRow { Key = "创建时间", Value = FormatDate(o.WhenCreated) });
            rows.Add(new KeyValueRow { Key = "修改时间", Value = FormatDate(o.WhenChanged) });
            rows.Add(new KeyValueRow { Key = "描述", Value = o.Description });
            rows.Add(new KeyValueRow { Key = "Distinguished Name", Value = o.DistinguishedName });

            DetailGrid.ItemsSource = rows;
            DetailTabs.SelectedIndex = 0;

            LoadRelated(o);
        }

        private void LoadRelated(AdObject o)
        {
            try
            {
                if (o.Kind == AdKind.Group)
                {
                    MemberGrid.ItemsSource = _svc.GetMembers(o.DistinguishedName);
                    MemberOfGrid.ItemsSource = null;
                }
                else if (o.Kind == AdKind.User || o.Kind == AdKind.Computer)
                {
                    MemberOfGrid.ItemsSource = _svc.GetMemberOf(o.DistinguishedName);
                    MemberGrid.ItemsSource = null;
                }
                else
                {
                    MemberGrid.ItemsSource = null;
                    MemberOfGrid.ItemsSource = null;
                }
            }
            catch
            {
                MemberGrid.ItemsSource = null;
                MemberOfGrid.ItemsSource = null;
            }
        }

        private static string FormatDate(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("yyyy-MM-dd HH:mm:ss") : "—";
        }

        // ---------------- 写操作门禁 ----------------

        /// <summary>统一的写操作执行器：权限检查 + 后台执行 + 错误提示</summary>
        private async Task<bool> RunWriteAsync(string title, Action action)
        {
            if (_effectiveLevel == PermissionLevel.ReadOnly)
            {
                MessageBox.Show(this,
                    "当前账户只有只读权限，无法执行「" + title + "」。\n\n" +
                    "请使用具备域管理员权限或已被委派写权限的域账户重新登录（工具 → 重新连接）。",
                    "权限不足", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            try
            {
                SetStatus("正在执行：" + title + " …");
                Mouse.OverrideCursor = Cursors.Wait;

                // 审计目标：优先当前选中对象，其次当前 OU
                string target = Selected != null
                    ? Selected.DistinguishedName
                    : (_currentNode == null ? null : _currentNode.DistinguishedName);

                // AD 写操作放到后台线程，避免服务端超时时整个界面冻结
                await Task.Run(action);
                AuditLog.Write(_svc.AuthUser, title, target, true, null);
                SetStatus(title + " 完成");
                return true;
            }
            catch (Exception ex)
            {
                AuditLog.Write(_svc.AuthUser, title, null, false, AdError.Describe(ex));
                MessageBox.Show(this, title + " 失败：\n\n" + AdError.Describe(ex),
                    "AD 控制台", MessageBoxButton.OK, MessageBoxImage.Error);
                SetStatus(title + " 失败");
                return false;
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        private bool Confirm(string message, string title)
        {
            MessageBoxResult r = MessageBox.Show(this, message, title,
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            return r == MessageBoxResult.Yes;
        }

        // ---------------- 菜单：文件 ----------------

        private void Menu_ExportCsv(object sender, RoutedEventArgs e)
        {
            if (_currentList == null || _currentList.Count == 0)
            {
                MessageBox.Show(this, "当前列表为空，没有可导出的数据。", "导出 CSV",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SaveFileDialog dlg = new SaveFileDialog();
            dlg.Filter = "CSV 文件 (*.csv)|*.csv";
            dlg.FileName = _currentNode.Title + "-" + _mode + ".csv";
            if (dlg.ShowDialog(this) != true) return;

            try
            {
                List<string> header = new List<string>();
                header.AddRange(new string[] { "名称", "登录名", "状态", "部门", "职位",
                    "邮箱", "电话", "最后设置密码", "最近登录(近似)", "描述", "DN" });

                List<List<string>> rows = new List<List<string>>();
                foreach (AdObject o in _currentList)
                {
                    List<string> r = new List<string>();
                    r.Add(o.DisplayNameOrName);
                    r.Add(o.SamAccountName);
                    r.Add(o.StatusText);
                    r.Add(o.Department);
                    r.Add(o.Title);
                    r.Add(o.Email);
                    r.Add(o.Phone);
                    r.Add(FormatDate(o.PasswordLastSet));
                    r.Add(FormatDate(o.LastLogonApprox));
                    r.Add(o.Description);
                    r.Add(o.DistinguishedName);
                    rows.Add(r);
                }

                CsvHelper.WriteCsv(dlg.FileName, header, rows);
                SetStatus("已导出 " + rows.Count + " 条记录");
                MessageBox.Show(this, "导出完成，共 " + rows.Count + " 条记录。\n\n" + dlg.FileName,
                    "导出 CSV", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导出失败：" + ex.Message, "导出 CSV",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Menu_Exit(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Menu_Refresh(object sender, RoutedEventArgs e)
        {
            LoadObjects();
        }

        private void Menu_Reconnect(object sender, RoutedEventArgs e)
        {
            LoginWindow login = new LoginWindow(new StoredCredential
            {
                Domain = _svc.DomainDns,
                UserName = _svc.AuthUser,
                RememberPassword = true,
                AutoLogin = true
            }, null);

            if (login.ShowDialog() != true) return;

            try
            {
                _svc.Connect(login.ResultCredential);
                _loginSam = SamFromCredential(login.ResultCredential);

                PermText.Text = "检测中…";
                PermBadge.ToolTip = "正在检测当前账户的写权限…";
                ConnDomain.Text = _svc.PdcHost;
                ConnAccount.Text = login.ResultCredential.UserName;
                ConnDetail.Text = "  |  " + _svc.RootDn;

                // 权限、目录树和列表在后台重新加载，不阻塞界面
                InitializeDirectoryAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "重新连接失败：\n\n" + AdError.Describe(ex), "AD 控制台",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>打开日志目录（app.log / audit.log 所在位置）</summary>
        private void Menu_OpenLogFolder(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(AppLog.DirectoryPath);
                System.Diagnostics.Process.Start("explorer.exe", AppLog.DirectoryPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "打开日志目录失败：\n\n" + ex.Message, "打开日志目录",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>导出诊断信息（环境 + 最近日志，不含凭据）</summary>
        private void Menu_ExportDiagnostics(object sender, RoutedEventArgs e)
        {
            SaveFileDialog dlg = new SaveFileDialog();
            dlg.Filter = "文本文件 (*.txt)|*.txt";
            dlg.FileName = "ADConsole-诊断信息-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt";
            if (dlg.ShowDialog(this) != true) return;

            try
            {
                string report = DiagnosticsReport.Build(_svc.DomainDns, _svc.RootDn, _svc.PdcHost,
                    _svc.LdapHost, _svc.AuthUser, PermissionService.Describe(_effectiveLevel), 200);
                File.WriteAllText(dlg.FileName, report, new UTF8Encoding(true));
                MessageBox.Show(this, "诊断信息已导出：\n" + dlg.FileName, "导出诊断信息",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导出失败：\n\n" + AdError.Describe(ex), "导出诊断信息",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Menu_About(object sender, RoutedEventArgs e)
        {
            AboutDialog dlg = new AboutDialog(_svc.AuthUser,
                PermissionService.Describe(_effectiveLevel));
            dlg.Owner = this;
            dlg.ShowDialog();
        }

        private void Menu_Search(object sender, RoutedEventArgs e)
        {
            LoadObjects();
        }

        private void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { LoadObjects(); e.Handled = true; }
        }

        // ---------------- 菜单：用户 ----------------

        private async void Menu_NewUser(object sender, RoutedEventArgs e)
        {
            if (_currentNode == null) return;

            NewUserDialog dlg = new NewUserDialog(_svc, _currentNode.DistinguishedName, _currentNode.Title);
            dlg.Owner = this;
            if (dlg.ShowDialog() != true) return;

            await RunWriteAsync("新建用户", delegate
            {
                _svc.CreateUser(dlg.ResultOuDn, dlg.ResultName, dlg.ResultSam, dlg.ResultPassword,
                    dlg.ResultDepartment, dlg.ResultTitle, dlg.ResultEmail, dlg.ResultPhone,
                    dlg.ResultDescription);
            });
            LoadObjects();
        }

        private async void Menu_ResetPassword(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o == null) { MessageBox.Show(this, "请先选择一个用户。", "重置密码",
                MessageBoxButton.OK, MessageBoxImage.Information); return; }
            if (o.Kind != AdKind.User && o.Kind != AdKind.Computer)
            {
                MessageBox.Show(this, "请选择用户或计算机对象。", "重置密码",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            ResetPasswordDialog dlg = new ResetPasswordDialog(_svc, o);
            dlg.Owner = this;
            if (dlg.ShowDialog() != true) return;

            await RunWriteAsync("重置密码", delegate
            {
                _svc.SetPassword(o.DistinguishedName, dlg.ResultPassword);
                // 计算机账户没有“下次登录必须改密码”的语义
                if (dlg.ResultForceChange && o.Kind == AdKind.User)
                    _svc.ForceChangeAtLogon(o.DistinguishedName);
            });
            LoadObjects();
        }

        private async void Menu_Enable(object sender, RoutedEventArgs e)
        {
            List<AdObject> users = SelectedUsers();
            if (users.Count == 0) { ShowSelectUser(); return; }

            if (!Confirm(users.Count == 1
                    ? "确定要启用账户「" + users[0].DisplayNameOrName + "」吗？"
                    : "确定要启用选中的 " + users.Count + " 个账户吗？", "启用账号")) return;

            await RunWriteAsync("启用账号", delegate
            {
                foreach (AdObject u in users) _svc.SetEnabled(u.DistinguishedName, true);
            });
            LoadObjects();
        }

        private async void Menu_Disable(object sender, RoutedEventArgs e)
        {
            List<AdObject> users = SelectedUsers();
            if (users.Count == 0) { ShowSelectUser(); return; }

            if (!Confirm((users.Count == 1
                    ? "确定要禁用账户「" + users[0].DisplayNameOrName + "」吗？"
                    : "确定要禁用选中的 " + users.Count + " 个账户吗？") +
                    "\n禁用后这些用户将无法登录域。", "禁用账号")) return;

            await RunWriteAsync("禁用账号", delegate
            {
                foreach (AdObject u in users) _svc.SetEnabled(u.DistinguishedName, false);
            });
            LoadObjects();
        }

        /// <summary>当前选中的所有用户对象（支持 Ctrl/Shift 多选）</summary>
        private List<AdObject> SelectedUsers()
        {
            List<AdObject> list = new List<AdObject>();
            foreach (object item in ObjectGrid.SelectedItems)
            {
                AdObject o = item as AdObject;
                if (o != null && o.Kind == AdKind.User) list.Add(o);
            }
            return list;
        }

        private async void Menu_Unlock(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o == null || o.Kind != AdKind.User) { ShowSelectUser(); return; }

            await RunWriteAsync("解锁账号", delegate { _svc.UnlockAccount(o.DistinguishedName); });
            LoadObjects();
        }

        private async void Menu_DeleteUser(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o == null || o.Kind != AdKind.User) { ShowSelectUser(); return; }

            if (!AllowDelete(o)) return;
            string expected = string.IsNullOrEmpty(o.SamAccountName) ? o.Name : o.SamAccountName;
            if (!ConfirmDeleteDialog.Confirm(this, "删除用户",
                    "此操作不可恢复！\n\n确定要删除用户「" + o.DisplayNameOrName + "」（" +
                    o.SamAccountName + "）吗？", expected)) return;

            await RunWriteAsync("删除用户", delegate { _svc.DeleteObject(o.DistinguishedName); });
            LoadObjects();
        }

        /// <summary>删除前的自我保护：不能删当前登录账户，也不能删最后一个启用的域管理员</summary>
        private bool AllowDelete(AdObject o)
        {
            if (!string.IsNullOrEmpty(_loginSam) &&
                string.Equals(o.SamAccountName, _loginSam, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this,
                    "不能删除当前登录的账户「" + o.SamAccountName + "」。\n如需删除，请先用其它管理员账户登录。",
                    "已阻止", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (o.Kind == AdKind.User)
            {
                try
                {
                    string adminsDn = _svc.FindGroupDnBySam("Domain Admins");
                    if (!string.IsNullOrEmpty(adminsDn) && _svc.IsInGroup(o.DistinguishedName, adminsDn))
                    {
                        int n = _svc.CountEnabledDomainAdmins();
                        if (n >= 0 && n <= 1)
                        {
                            MessageBox.Show(this,
                                "「" + o.DisplayNameOrName + "」是最后一个启用的域管理员，不能删除。\n" +
                                "请先把其它账户加入 Domain Admins 再重试。",
                                "已阻止", MessageBoxButton.OK, MessageBoxImage.Warning);
                            return false;
                        }
                    }
                }
                catch
                {
                    // 保护检查失败不阻断正常删除，最终仍由 AD 服务端校验权限
                }
            }
            return true;
        }

        private void ShowSelectUser()
        {
            MessageBox.Show(this, "请先在列表中选择一个用户。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ---------------- 菜单：组 ----------------

        private async void Menu_NewGroup(object sender, RoutedEventArgs e)
        {
            if (_currentNode == null) return;
            NewGroupDialog dlg = new NewGroupDialog(_svc, _currentNode.DistinguishedName, _currentNode.Title);
            dlg.Owner = this;
            if (dlg.ShowDialog() != true) return;

            await RunWriteAsync("新建组", delegate
            {
                _svc.CreateGroup(dlg.ResultOuDn, dlg.ResultName, dlg.ResultSam, dlg.ResultDescription);
            });
            LoadObjects();
        }

        private async void Menu_AddMember(object sender, RoutedEventArgs e)
        {
            AdObject group = Selected;
            if (group == null || group.Kind != AdKind.Group)
            {
                MessageBox.Show(this, "请先选择一个组。", "添加成员",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            List<AdObject> picked = PickUsers("选择要加入组「" + group.Name + "」的用户");
            if (picked == null || picked.Count == 0) return;

            int n = 0;
            await RunWriteAsync("添加组成员", delegate
            {
                foreach (AdObject u in picked)
                {
                    _svc.AddMember(group.DistinguishedName, u.DistinguishedName);
                    n++;
                }
            });
            MessageBox.Show(this, "已添加 " + n + " 个成员。", "添加成员",
                MessageBoxButton.OK, MessageBoxImage.Information);
            LoadObjects();
        }

        private async void Menu_RemoveMember(object sender, RoutedEventArgs e)
        {
            AdObject group = Selected;
            if (group == null || group.Kind != AdKind.Group)
            {
                MessageBox.Show(this, "请先选择一个组。", "移除成员",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            List<AdObject> members;
            try { members = _svc.GetMembers(group.DistinguishedName); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "读取成员失败：" + AdError.Describe(ex), "移除成员",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (members.Count == 0)
            {
                MessageBox.Show(this, "该组没有直接成员。", "移除成员",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            PickItemsDialog dlg = new PickItemsDialog(members, "选择要从组「" + group.Name + "」移除的成员");
            dlg.Owner = this;
            if (dlg.ShowDialog() != true || dlg.Picked.Count == 0) return;

            if (!Confirm("确定要从组中移除选中的 " + dlg.Picked.Count + " 个成员吗？", "移除成员")) return;

            int n = 0;
            await RunWriteAsync("移除组成员", delegate
            {
                foreach (AdObject m in dlg.Picked)
                {
                    _svc.RemoveMember(group.DistinguishedName, m.DistinguishedName);
                    n++;
                }
            });
            MessageBox.Show(this, "已移除 " + n + " 个成员。", "移除成员",
                MessageBoxButton.OK, MessageBoxImage.Information);
            LoadObjects();
        }

        private void Menu_ViewMembers(object sender, RoutedEventArgs e)
        {
            AdObject group = Selected;
            if (group == null || group.Kind != AdKind.Group)
            {
                MessageBox.Show(this, "请先选择一个组。", "查看成员",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                int total = _svc.CountMembersRecursive(group.DistinguishedName);
                List<AdObject> direct = _svc.GetMembers(group.DistinguishedName);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("组：" + group.Name);
                sb.AppendLine("直接成员：" + direct.Count + " 个");
                sb.AppendLine("递归成员：" + total + " 个");
                sb.AppendLine();

                int shown = 0;
                foreach (AdObject m in direct)
                {
                    if (shown++ >= 40) { sb.AppendLine("…（其余省略）"); break; }
                    sb.AppendLine("  " + m.Name + "   [" + m.Kind + "]");
                }

                MessageBox.Show(this, sb.ToString(), "查看成员", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "读取成员失败：" + AdError.Describe(ex), "查看成员",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>打开用户选择器，返回选中的用户（不选则返回空列表）</summary>
        private List<AdObject> PickUsers(string title)
        {
            List<AdObject> users;
            try
            {
                SetStatus("正在加载用户列表…");
                users = _svc.SearchObjects(AdKind.User, _svc.RootDn, null, true);
                SetStatus("就绪");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "加载用户失败：" + AdError.Describe(ex), "选择用户",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }

            PickItemsDialog dlg = new PickItemsDialog(users, title);
            dlg.Owner = this;
            if (dlg.ShowDialog() != true) return null;
            return dlg.Picked;
        }

        // ---------------- 菜单：计算机 ----------------

        private async void Menu_CompEnable(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o == null || o.Kind != AdKind.Computer) { ShowSelectComputer(); return; }

            if (!Confirm("确定要启用计算机「" + o.Name + "」吗？", "启用计算机")) return;
            await RunWriteAsync("启用计算机", delegate { _svc.SetEnabled(o.DistinguishedName, true); });
            LoadObjects();
        }

        private async void Menu_CompDisable(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o == null || o.Kind != AdKind.Computer) { ShowSelectComputer(); return; }

            if (!Confirm("确定要禁用计算机「" + o.Name + "」吗？\n禁用后该计算机将无法加入域认证。", "禁用计算机")) return;
            await RunWriteAsync("禁用计算机", delegate { _svc.SetEnabled(o.DistinguishedName, false); });
            LoadObjects();
        }

        private async void Menu_CompDelete(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o == null || o.Kind != AdKind.Computer) { ShowSelectComputer(); return; }

            if (!ConfirmDeleteDialog.Confirm(this, "删除计算机",
                    "此操作不可恢复！\n\n确定要删除计算机「" + o.Name + "」吗？\n" +
                    "若该计算机仍在使用，请先在客户端执行 unjoin。", o.Name)) return;

            await RunWriteAsync("删除计算机", delegate { _svc.DeleteObject(o.DistinguishedName); });
            LoadObjects();
        }

        private void ShowSelectComputer()
        {
            MessageBox.Show(this, "请先在列表中选择一台计算机。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ---------------- 菜单：工具 ----------------

        private void Menu_DomainInfo(object sender, RoutedEventArgs e)
        {
            DomainInfoDialog dlg = new DomainInfoDialog(_svc);
            dlg.Owner = this;
            dlg.ShowDialog();
        }

        private void Menu_CsvImport(object sender, RoutedEventArgs e)
        {
            CsvImportDialog dlg = new CsvImportDialog(_svc,
                _currentNode == null ? _svc.RootDn : _currentNode.DistinguishedName);
            dlg.Owner = this;
            dlg.ShowDialog();
            LoadObjects();
        }

        private void Menu_PasswordExpiry(object sender, RoutedEventArgs e)
        {
            PasswordExpiryDialog dlg = new PasswordExpiryDialog(_svc, _effectiveLevel != PermissionLevel.ReadOnly);
            dlg.Owner = this;
            dlg.ShowDialog();
        }

        private void Menu_RecycleBin(object sender, RoutedEventArgs e)
        {
            RecycleBinDialog dlg = new RecycleBinDialog(_svc);
            dlg.Owner = this;
            dlg.ShowDialog();
            LoadObjects();
        }

        private void Menu_LoginHistory(object sender, RoutedEventArgs e)
        {
            LoginHistoryDialog dlg = new LoginHistoryDialog(_svc);
            dlg.Owner = this;
            dlg.ShowDialog();
        }

        // ---------------- 右键菜单 ----------------

        private void BuildContextMenu()
        {
            _rowMenu = new ContextMenu();

            _rowMenu.Items.Add(MakeMenuItem("查看属性", ShowDetailsMenu));
            _rowMenu.Items.Add(MakeMenuItem("复制 DN", Menu_CopyDn));
            _rowMenu.Items.Add(MakeMenuItem("复制登录名", Menu_CopySam));
            _rowMenu.Items.Add(MakeMenuItem("查看 LAPS 密码…", Menu_LapsPassword));
            _rowMenu.Items.Add(MakeMenuItem("设置到期时间…", Menu_SetExpiry));

            MenuItem mEdit = MakeMenuItem("编辑属性…", Menu_EditUser);
            mEdit.SetBinding(MenuItem.IsEnabledProperty, new System.Windows.Data.Binding("CanWrite"));
            _rowMenu.Items.Add(mEdit);

            MenuItem mMove = MakeMenuItem("移动到 OU…", Menu_MoveObject);
            mMove.SetBinding(MenuItem.IsEnabledProperty, new System.Windows.Data.Binding("CanWrite"));
            _rowMenu.Items.Add(mMove);

            MenuItem mRename = MakeMenuItem("重命名…", Menu_RenameObject);
            mRename.SetBinding(MenuItem.IsEnabledProperty, new System.Windows.Data.Binding("CanWrite"));
            _rowMenu.Items.Add(mRename);

            MenuItem mCopy = MakeMenuItem("复制为新用户…", Menu_CopyUser);
            mCopy.SetBinding(MenuItem.IsEnabledProperty, new System.Windows.Data.Binding("CanWrite"));
            _rowMenu.Items.Add(mCopy);

            _rowMenu.Items.Add(new Separator());
            _rowMenu.Items.Add(MakeMenuItem("原始属性编辑器…", Menu_RawAttributes));

            _rowMenu.Items.Add(new Separator());

            MenuItem mPwd = MakeMenuItem("重置密码…", Menu_ResetPassword);
            mPwd.SetBinding(MenuItem.IsEnabledProperty, new System.Windows.Data.Binding("CanWrite"));
            _rowMenu.Items.Add(mPwd);

            MenuItem mEnable = MakeMenuItem("启用", Menu_Enable);
            mEnable.SetBinding(MenuItem.IsEnabledProperty, new System.Windows.Data.Binding("CanWrite"));
            _rowMenu.Items.Add(mEnable);

            MenuItem mDisable = MakeMenuItem("禁用", Menu_Disable);
            mDisable.SetBinding(MenuItem.IsEnabledProperty, new System.Windows.Data.Binding("CanWrite"));
            _rowMenu.Items.Add(mDisable);

            MenuItem mUnlock = MakeMenuItem("解锁", Menu_Unlock);
            mUnlock.SetBinding(MenuItem.IsEnabledProperty, new System.Windows.Data.Binding("CanWrite"));
            _rowMenu.Items.Add(mUnlock);

            _rowMenu.Items.Add(new Separator());

            MenuItem mAdd = MakeMenuItem("加入组…", Menu_AddMember);
            mAdd.SetBinding(MenuItem.IsEnabledProperty, new System.Windows.Data.Binding("CanWrite"));
            _rowMenu.Items.Add(mAdd);

            MenuItem mDel = MakeMenuItem("删除…", Menu_DeleteUser);
            mDel.SetBinding(MenuItem.IsEnabledProperty, new System.Windows.Data.Binding("CanWrite"));
            _rowMenu.Items.Add(mDel);

            _rowMenu.Items.Add(new Separator());
            _rowMenu.Items.Add(MakeMenuItem("刷新", Menu_Refresh));

            ObjectGrid.ContextMenu = _rowMenu;

            // 左侧 OU 树的右键菜单（与系统 AD 控制台的操作对齐）
            ContextMenu treeMenu = new ContextMenu();
            treeMenu.Items.Add(MakeMenuItem("新建用户…", Menu_NewUser));
            treeMenu.Items.Add(MakeMenuItem("新建组…", Menu_NewGroup));
            treeMenu.Items.Add(new Separator());
            treeMenu.Items.Add(MakeMenuItem("查看属性…", Menu_TreeProperties));
            treeMenu.Items.Add(MakeMenuItem("重命名…", Menu_TreeRename));
            treeMenu.Items.Add(MakeMenuItem("移动到 OU…", Menu_TreeMove));
            treeMenu.Items.Add(MakeMenuItem("复制 DN", Menu_TreeCopyDn));
            treeMenu.Items.Add(new Separator());
            treeMenu.Items.Add(MakeMenuItem("刷新", Menu_Refresh));
            TreeOu.ContextMenu = treeMenu;

            // “所属组”列表：直接从用户侧把对象移出某个组
            ContextMenu memberOfMenu = new ContextMenu();
            memberOfMenu.Items.Add(MakeMenuItem("从该组中移除", Menu_RemoveFromGroup));
            MemberOfGrid.ContextMenu = memberOfMenu;
        }

        private static MenuItem MakeMenuItem(string header, RoutedEventHandler handler)
        {
            MenuItem mi = new MenuItem();
            mi.Header = header;
            if (handler != null) mi.Click += handler;
            return mi;
        }

        private void ShowDetailsMenu(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o != null) ShowDetails(o);
        }

        private void Menu_CopyDn(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o != null) CopyToClipboard(o.DistinguishedName, "DN");
        }

        private void Menu_CopySam(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o != null) CopyToClipboard(o.SamAccountName, "登录名");
        }

        /// <summary>设置用户账户到期时间（可清除为永不过期）</summary>
        private async void Menu_SetExpiry(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o == null || o.Kind != AdKind.User) { ShowSelectUser(); return; }

            AccountExpiryDialog dlg = new AccountExpiryDialog(o.DisplayNameOrName, o.AccountExpires);
            dlg.Owner = this;
            if (dlg.ShowDialog() != true) return;

            if (await RunWriteAsync("设置账户到期时间", delegate
                {
                    _svc.SetAccountExpires(o.DistinguishedName, dlg.Expiry);
                }))
            {
                LoadObjects();
            }
        }

        /// <summary>读取并显示 LAPS 本地管理员密码（只读）</summary>
        private void Menu_LapsPassword(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o == null) return;
            if (o.Kind != AdKind.Computer)
            {
                MessageBox.Show(this, "LAPS 密码只适用于计算机对象。", "LAPS",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string pwd = _svc.GetLapsPassword(o.DistinguishedName);
            if (string.IsNullOrEmpty(pwd))
            {
                MessageBox.Show(this, "未读取到 LAPS 密码。\n\n可能原因：未部署 LAPS、该对象未启用，或当前账户没有读取权限。",
                    "LAPS", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try { Clipboard.SetText(pwd); }
            catch (Exception ex) { AppLog.Write("复制 LAPS 密码失败", ex); }

            MessageBox.Show(this,
                "计算机：" + o.Name + "\n\n本地管理员密码：" + pwd +
                (_svc.LastLapsExpiration.HasValue
                    ? "\n到期时间：" + _svc.LastLapsExpiration.Value.ToString("yyyy-MM-dd HH:mm")
                    : "") +
                "\n\n密码已复制到剪贴板。",
                "LAPS", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void CopyToClipboard(string value, string label)
        {
            if (string.IsNullOrEmpty(value))
            {
                SetStatus("没有可复制的" + label);
                return;
            }
            try
            {
                Clipboard.SetText(value);
                SetStatus("已复制" + label + "：" + value);
            }
            catch (Exception ex)
            {
                AppLog.Write("复制到剪贴板失败", ex);
                MessageBox.Show(this, "复制失败：\n\n" + ex.Message, "复制",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>把选中对象（支持多选）移动到其它 OU / 容器</summary>
        private async void Menu_MoveObject(object sender, RoutedEventArgs e)
        {
            List<AdObject> targets = SelectedObjects();
            if (targets.Count == 0)
            {
                MessageBox.Show(this, "请先在列表中选择一个对象。", "提示",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (_treeRoot == null)
            {
                MessageBox.Show(this, "目录树尚未加载完成，请稍后重试。", "提示",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            OuPickerDialog dlg = new OuPickerDialog(_treeRoot,
                AdService.RemoveFirstRdn(targets[0].DistinguishedName));
            dlg.Owner = this;
            if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.SelectedDn)) return;

            if (!Confirm(targets.Count == 1
                    ? "确定要把「" + targets[0].DisplayNameOrName + "」移动到：\n" + dlg.SelectedDn + " 吗？"
                    : "确定要把选中的 " + targets.Count + " 个对象移动到：\n" + dlg.SelectedDn + " 吗？",
                    "移动对象")) return;

            bool ok = await RunWriteAsync(targets.Count == 1 ? "移动对象" : "批量移动对象", delegate
            {
                foreach (AdObject o in targets) _svc.MoveObject(o.DistinguishedName, dlg.SelectedDn);
            });
            if (ok) LoadObjects();
        }

        /// <summary>当前选中的所有对象（多选时全部返回）</summary>
        private List<AdObject> SelectedObjects()
        {
            List<AdObject> list = new List<AdObject>();
            foreach (object item in ObjectGrid.SelectedItems)
            {
                AdObject o = item as AdObject;
                if (o != null && !string.IsNullOrEmpty(o.DistinguishedName)) list.Add(o);
            }
            return list;
        }

        /// <summary>重命名对象（只改 CN，不改登录名）</summary>
        private async void Menu_RenameObject(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o == null)
            {
                MessageBox.Show(this, "请先在列表中选择一个对象。", "提示",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            bool canSyncDisplay = o.Kind == AdKind.User || o.Kind == AdKind.Computer;
            InputDialog dlg = new InputDialog("重命名", "新名称（CN）：", o.Name,
                "只修改对象名称（CN），不会修改登录名 sAMAccountName 或 UPN。",
                canSyncDisplay ? "同时更新显示名（displayName）" : null,
                canSyncDisplay);
            dlg.Owner = this;
            if (dlg.ShowDialog() != true) return;

            string newName = dlg.Value;
            bool syncDisplay = canSyncDisplay && dlg.Checked;
            if (string.IsNullOrEmpty(newName)) return;
            if (newName == o.Name && !syncDisplay) return;

            bool ok = await RunWriteAsync("重命名对象", delegate
            {
                _svc.RenameObject(o.DistinguishedName, newName, syncDisplay);
            });
            if (ok) LoadObjects();
        }

        /// <summary>以现有用户为模板创建新用户，并复制资料属性与组成员</summary>
        private async void Menu_CopyUser(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o == null || o.Kind != AdKind.User) { ShowSelectUser(); return; }

            NewUserDialog dlg = new NewUserDialog(_svc,
                _currentNode == null ? _svc.RootDn : _currentNode.DistinguishedName,
                _currentNode == null ? _svc.DomainDns : _currentNode.Title, o);
            dlg.Owner = this;
            if (dlg.ShowDialog() != true) return;

            List<string> failedGroups = new List<string>();
            bool ok = await RunWriteAsync("复制用户", delegate
            {
                _svc.CreateUser(dlg.ResultOuDn, dlg.ResultName, dlg.ResultSam, dlg.ResultPassword,
                    dlg.ResultDepartment, dlg.ResultTitle, dlg.ResultEmail, dlg.ResultPhone,
                    dlg.ResultDescription);

                string newDn = _svc.FindUserDn(dlg.ResultSam);
                if (newDn == null)
                    throw new InvalidOperationException("用户已创建，但未能定位新对象，组关系未复制。");

                failedGroups = _svc.CopyUserProfile(o.DistinguishedName, newDn);
            });

            if (!ok) return;

            if (failedGroups.Count > 0)
            {
                MessageBox.Show(this, "用户已创建，但以下组复制失败：\n\n" +
                    string.Join("\n", failedGroups.ToArray()), "复制用户",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            LoadObjects();
        }

        /// <summary>原始属性编辑器（只读账户也可查看，写操作在对话框内单独门禁）</summary>
        private void Menu_RawAttributes(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o == null)
            {
                MessageBox.Show(this, "请先在列表中选择一个对象。", "提示",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            RawAttributeDialog dlg = new RawAttributeDialog(_svc, o,
                _effectiveLevel != PermissionLevel.ReadOnly);
            dlg.Owner = this;
            dlg.ShowDialog();
            LoadObjects();
        }

        /// <summary>从“所属组”列表把当前用户移出所选组</summary>
        private async void Menu_RemoveFromGroup(object sender, RoutedEventArgs e)
        {
            AdObject user = Selected;
            AdObject group = MemberOfGrid.SelectedItem as AdObject;
            if (user == null || group == null)
            {
                MessageBox.Show(this, "请先在“所属组”列表中选择一个组。", "提示",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!Confirm("确定要把「" + user.DisplayNameOrName + "」从组「" +
                         group.Name + "」中移除吗？", "移除组成员")) return;

            bool ok = await RunWriteAsync("从组移除成员", delegate
            {
                _svc.RemoveMember(group.DistinguishedName, user.DistinguishedName);
            });
            if (ok) ShowDetails(user);
        }

        private async void Menu_EditUser(object sender, RoutedEventArgs e)
        {
            AdObject o = Selected;
            if (o == null || o.Kind != AdKind.User) { ShowSelectUser(); return; }

            EditUserDialog dlg = new EditUserDialog(o);
            dlg.Owner = this;
            if (dlg.ShowDialog() != true) return;   // 用户点「保存」才执行写操作

            if (await RunWriteAsync("编辑用户属性", delegate
            {
                _svc.UpdateUserAttributes(o.DistinguishedName, dlg.ResultDepartment, dlg.ResultTitle,
                    dlg.ResultEmail, dlg.ResultPhone, dlg.ResultDescription);
            }))
            {
                LoadObjects();
                SetStatus("已更新 " + o.DisplayNameOrName + " 的属性");
            }
        }

        private void ObjectGrid_RightClick(object sender, MouseButtonEventArgs e)
        {
            // 右键时选中鼠标所在的行，符合使用习惯
            DependencyObject src = e.OriginalSource as DependencyObject;
            DataGridRow row = FindVisualParent<DataGridRow>(src);
            if (row != null)
            {
                row.IsSelected = true;
                row.Focus();
            }
        }

        private void MemberOfGrid_RightClick(object sender, MouseButtonEventArgs e)
        {
            DependencyObject src = e.OriginalSource as DependencyObject;
            DataGridRow row = FindVisualParent<DataGridRow>(src);
            if (row != null)
            {
                row.IsSelected = true;
                row.Focus();
            }
        }

        private static T FindVisualParent<T>(DependencyObject child) where T : DependencyObject
        {
            DependencyObject current = child;
            while (current != null)
            {
                T match = current as T;
                if (match != null) return match;
                current = VisualTreeHelper.GetParent(current);
            }
            return null;
        }

        // ---------------- 工具 ----------------

        private void SetStatus(string text)
        {
            StatusText.Text = text;
        }

        /// <summary>生成 16 位随机强密码</summary>
        public static string GeneratePassword(int length)
        {
            const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
            const string lower = "abcdefghijkmnpqrstuvwxyz";
            const string digits = "23456789";
            const string special = "!@#$%^&*?-_=+";
            string all = upper + lower + digits + special;

            StringBuilder sb = new StringBuilder(length);
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                byte[] buf = new byte[4];

                // 保证四类字符各出现一次
                sb.Append(Pick(upper, rng, buf));
                sb.Append(Pick(lower, rng, buf));
                sb.Append(Pick(digits, rng, buf));
                sb.Append(Pick(special, rng, buf));

                while (sb.Length < length)
                {
                    sb.Append(Pick(all, rng, buf));
                }
            }

            // 洗牌，避免前四位固定是"大小数特"
            char[] chars = sb.ToString().ToCharArray();
            using (RNGCryptoServiceProvider rng2 = new RNGCryptoServiceProvider())
            {
                byte[] buf = new byte[4];
                for (int i = chars.Length - 1; i > 0; i--)
                {
                    int j = NextInt(rng2, buf, i + 1);
                    char t = chars[i]; chars[i] = chars[j]; chars[j] = t;
                }
            }
            return new string(chars);
        }

        private static char Pick(string set, RNGCryptoServiceProvider rng, byte[] buf)
        {
            return set[NextInt(rng, buf, set.Length)];
        }

        private static int NextInt(RNGCryptoServiceProvider rng, byte[] buf, int max)
        {
            rng.GetBytes(buf);
            uint v = BitConverter.ToUInt32(buf, 0);
            return (int)(v % (uint)max);
        }
    }
}
