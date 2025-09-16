using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ADConsole.Dialogs
{
    /// <summary>关于窗口：版本、开发者信息与可点击的项目链接</summary>
    public class AboutDialog : Window
    {
        private const string Website = "https://geek0ne.com";
        private const string GitHub = "https://github.com/geek0ne";
        private static readonly Brush LinkForeground = CreateLinkBrush();

        private static Brush CreateLinkBrush()
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(0x2D, 0x6C, 0xDF));
            brush.Freeze();
            return brush;
        }

        public AboutDialog(string account, string permission)
        {
            Title = "关于 - AD 域控管理控制台";
            Width = 540;
            SizeToContent = SizeToContent.Height;
            MinHeight = 320;
            MaxHeight = 600;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            UiHelper.TrySetAppIcon(this);

            Grid root = new Grid { Margin = new Thickness(20) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---- 标题区：图标 + 名称 + 版本 ----
            StackPanel head = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 16)
            };

            if (Icon != null)
            {
                head.Children.Add(new Image
                {
                    Source = Icon,
                    Width = 40,
                    Height = 40,
                    Margin = new Thickness(0, 0, 12, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            StackPanel titleBox = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleBox.Children.Add(new TextBlock
            {
                Text = "AD 域控管理控制台",
                FontSize = 17,
                FontWeight = FontWeights.Bold
            });
            titleBox.Children.Add(new TextBlock
            {
                Text = "版本 " + typeof(AboutDialog).Assembly.GetName().Version,
                Foreground = Brushes.Gray,
                Margin = new Thickness(0, 3, 0, 0)
            });
            head.Children.Add(titleBox);

            Grid.SetRow(head, 0);
            root.Children.Add(head);

            // ---- 信息区：左标签右值，逐行排列，整体水平居中 ----
            Grid info = new Grid
            {
                Margin = new Thickness(0, 0, 0, 6),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            int row = 0;
            AddRow(info, row++, "开发者", Text("Geek0ne"));
            AddRow(info, row++, "项目", Text("本项目开源免费（限非商业使用），由 Geek0ne 开发并维护。"));
            AddRow(info, row++, "网站", Link("geek0ne.com", Website));
            AddRow(info, row++, "GitHub", Link("github.com/geek0ne", GitHub));
            AddRow(info, row++, "连接账户", Text(account));
            AddRow(info, row++, "权限等级", Text(permission));
            AddRow(info, row++, "技术", Text("C# + WPF (.NET Framework 4.8) + System.DirectoryServices"));
            AddRow(info, row++, "说明", Text("所有写操作均通过当前登录的域账户执行，权限由 AD 本身判定。"));

            Grid.SetRow(info, 1);
            root.Children.Add(info);

            Content = root;
        }

        private static TextBlock Text(string value)
        {
            return new TextBlock
            {
                Text = value ?? "",
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 400,
                Margin = new Thickness(0, 3, 0, 3)
            };
        }

        private static TextBlock Link(string text, string url)
        {
            TextBlock tb = new TextBlock
            {
                Margin = new Thickness(0, 3, 0, 3),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 400
            };
            // 固定链接前景色；局部值优先于默认 Hyperlink 样式的悬停触发器，避免鼠标移上去变红
            Hyperlink link = new Hyperlink(new Run(text))
            {
                ToolTip = url,
                Foreground = LinkForeground
            };
            link.Click += delegate { OpenUrl(url); };
            tb.Inlines.Add(link);
            return tb;
        }

        private static void AddRow(Grid grid, int row, string label, FrameworkElement value)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock l = new TextBlock
            {
                Text = label,
                Foreground = Brushes.Gray,
                Margin = new Thickness(0, 3, 14, 3),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Grid.SetRow(l, row);
            Grid.SetColumn(l, 0);
            grid.Children.Add(l);

            Grid.SetRow(value, row);
            Grid.SetColumn(value, 1);
            grid.Children.Add(value);
        }

        private static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法打开链接：" + url + "\n\n" + ex.Message, "关于",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
