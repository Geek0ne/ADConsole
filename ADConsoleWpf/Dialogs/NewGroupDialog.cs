using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ADConsole.Services;

namespace ADConsole.Dialogs
{
    /// <summary>新建组对话框（纯代码构建界面）</summary>
    public class NewGroupDialog : Window
    {
        private readonly AdService _svc;
        private readonly TextBox _nameBox;
        private readonly TextBox _samBox;
        private readonly TextBox _descBox;
        private readonly ComboBox _ouCombo;
        private readonly TextBlock _hint;
        private readonly Button _okBtn;

        public string ResultName { get; private set; }
        public string ResultSam { get; private set; }
        public string ResultDescription { get; private set; }
        public string ResultOuDn { get; private set; }

        public NewGroupDialog(AdService svc, string defaultOuDn, string defaultOuTitle)
        {
            _svc = svc;

            Title = "新建组";
            Width = 400;
            SizeToContent = SizeToContent.Height;
            MaxHeight = 460;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            UiHelper.TrySetAppIcon(this);

            Grid root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid form = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top
            };
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
            for (int i = 0; i < 6; i++)
                form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _nameBox = AddRow(form, 0, "组名 (CN) *", "请输入组名");
            _samBox = AddRow(form, 1, "组登录名 *", "请输入组登录名（≤20 个字符）");
            _ouCombo = new ComboBox { Margin = new Thickness(0, 0, 0, 8), MaxDropDownHeight = 240 };
            Grid.SetRow(_ouCombo, 2);
            Grid.SetColumn(_ouCombo, 1);
            form.Children.Add(_ouCombo);
            Label formLabel = MakeLabel("所在 OU");
            Grid.SetRow(formLabel, 2); Grid.SetColumn(formLabel, 0);
            form.Children.Add(formLabel);

            _descBox = new TextBox { Margin = new Thickness(0, 0, 0, 8), Height = 46,
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
            UiHelper.SetHint(_descBox, "可选，填写组说明");
            Grid.SetRow(_descBox, 3);
            Grid.SetColumn(_descBox, 1);
            form.Children.Add(_descBox);
            Label descLabel = MakeLabel("描述");
            Grid.SetRow(descLabel, 3); Grid.SetColumn(descLabel, 0);
            descLabel.VerticalAlignment = VerticalAlignment.Top;
            descLabel.Margin = new Thickness(0, 4, 10, 8);
            form.Children.Add(descLabel);

            _hint = new TextBlock
            {
                Foreground = System.Windows.Media.Brushes.Red,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
                Visibility = Visibility.Collapsed
            };
            Grid.SetRow(_hint, 4);
            Grid.SetColumnSpan(_hint, 2);
            form.Children.Add(_hint);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 10, 0, 0)
            };
            _okBtn = new Button { Content = "创建", Width = 100, IsDefault = true, Margin = new Thickness(0) };
            _okBtn.Click += OkBtn_Click;
            Button cancel = new Button { Content = "取消", Width = 100, IsCancel = true, Margin = new Thickness(20, 0, 0, 0) };
            buttons.Children.Add(_okBtn);
            buttons.Children.Add(cancel);
            Grid.SetRow(buttons, 5);
            Grid.SetColumn(buttons, 1);
            form.Children.Add(buttons);

            root.Children.Add(form);
            Content = root;

            // 填充 OU
            OuTreeNode ouRoot = _svc.BuildOuTree();
            AddOuItems(ouRoot, 0);
            for (int i = 0; i < _ouCombo.Items.Count; i++)
            {
                NewUserDialog.OuItem it = _ouCombo.Items[i] as NewUserDialog.OuItem;
                if (it != null && string.Equals(it.Dn, defaultOuDn, StringComparison.OrdinalIgnoreCase))
                {
                    _ouCombo.SelectedIndex = i;
                    break;
                }
            }
            if (_ouCombo.SelectedIndex < 0 && _ouCombo.Items.Count > 0) _ouCombo.SelectedIndex = 0;

            _nameBox.Focus();
        }

        private void AddOuItems(OuTreeNode node, int depth)
        {
            if (node.Kind == AdKind.OrganizationalUnit)
            {
                NewUserDialog.OuItem item = new NewUserDialog.OuItem();
                item.Dn = node.DistinguishedName;
                item.Indent = depth;
                item.Title = node.Title;
                item.FullTitle = node.DistinguishedName;
                _ouCombo.Items.Add(item);
            }
            foreach (OuTreeNode c in node.Children)
                AddOuItems(c, node.Kind == AdKind.OrganizationalUnit ? depth + 1 : depth);
        }

        private static readonly Brush RequiredMarkBrush = new SolidColorBrush(Color.FromRgb(0xD9, 0x30, 0x25));

        private static Label MakeLabel(string text)
        {
            TextBlock content = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            int star = text.LastIndexOf('*');
            if (star >= 0)
            {
                string head = text.Substring(0, star).TrimEnd();
                if (head.Length > 0) content.Inlines.Add(new Run(head + " "));
                content.Inlines.Add(new Run("*") { Foreground = RequiredMarkBrush });
                if (star < text.Length - 1) content.Inlines.Add(new Run(text.Substring(star + 1)));
            }
            else
            {
                content.Text = text;
            }

            Label l = new Label
            {
                Content = content,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 10, 8)
            };
            return l;
        }

        private TextBox AddRow(Grid form, int row, string labelText, string hint)
        {
            Label l = MakeLabel(labelText);
            Grid.SetRow(l, row); Grid.SetColumn(l, 0);
            form.Children.Add(l);

            TextBox t = new TextBox { Margin = new Thickness(0, 0, 0, 8) };
            UiHelper.SetHint(t, hint);
            Grid.SetRow(t, row); Grid.SetColumn(t, 1);
            form.Children.Add(t);
            return t;
        }

        private void OkBtn_Click(object sender, RoutedEventArgs e)
        {
            string name = _nameBox.Text.Trim();
            string sam = _samBox.Text.Trim();

            if (string.IsNullOrEmpty(name)) { Err("请填写组名。"); return; }

            string samErr = AdService.ValidateSam(sam);
            if (samErr != null) { Err(samErr + "。"); return; }

            NewUserDialog.OuItem ou = _ouCombo.SelectedItem as NewUserDialog.OuItem;
            if (ou == null) { Err("请选择所在 OU。"); return; }

            _okBtn.IsEnabled = false;
            try
            {
                if (_svc.SamExists(sam)) { Err("组登录名「" + sam + "」在域中已存在。"); return; }

                ResultName = name;
                ResultSam = sam;
                ResultDescription = _descBox.Text.Trim();
                ResultOuDn = ou.Dn;

                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                Err("检查失败：" + AdError.Describe(ex));
            }
            finally
            {
                _okBtn.IsEnabled = true;
            }
        }

        private void Err(string msg)
        {
            _hint.Foreground = System.Windows.Media.Brushes.Red;
            _hint.Text = msg;
            _hint.Visibility = Visibility.Visible;
        }
    }
}
