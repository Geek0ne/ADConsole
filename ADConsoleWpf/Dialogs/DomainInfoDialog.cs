using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using ADConsole.Services;

namespace ADConsole.Dialogs
{
    /// <summary>域信息与密码策略对话框（纯代码构建界面）</summary>
    public class DomainInfoDialog : Window
    {
        private readonly AdService _svc;
        private readonly TabControl _tabs;

        public DomainInfoDialog(AdService svc)
        {
            _svc = svc;

            Title = "域信息与密码策略 - " + _svc.DomainDns;
            Width = 760;
            Height = 600;
            MinWidth = 640;
            MinHeight = 460;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            UiHelper.TrySetAppIcon(this);
            Grid root = new Grid { Margin = new Thickness(14) };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 页签内容留出内边距，表格不贴边
            _tabs = new TabControl { Padding = new Thickness(6) };
            Grid.SetRow(_tabs, 0);
            root.Children.Add(_tabs);

            Button close = new Button { Content = "关闭", Width = 90, IsCancel = true,
                HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            close.Click += delegate { Close(); };
            Grid.SetRow(close, 1);
            root.Children.Add(close);

            Content = root;

            // 窗口显示后再逐页读取，避免“打开即卡死”
            Loaded += delegate { LoadAsync(); };
        }

        private async void LoadAsync()
        {
            _tabs.Items.Clear();

            // 每个页签独立加载：某一项读取失败（例如无权限读 Configuration 分区）
            // 只在该页显示失败原因，不影响其它页。
            await AddTabAsync("域概览", delegate { return Safe("域概览", BuildOverview); });
            await AddTabAsync("密码与锁定策略", delegate { return Safe("密码与锁定策略", BuildPolicy); });
            await AddTabAsync("细粒度密码策略", delegate { return Safe("细粒度密码策略", BuildPsos); });
            await AddTabAsync("FSMO 角色", delegate { return Safe("FSMO 角色", BuildFsmo); });
            await AddTabAsync("域控 (DC)", delegate { return Safe("域控 (DC)", BuildDcs); });
        }

        /// <summary>执行单个页签的构建；失败时返回一行可读的错误说明。</summary>
        private List<InfoRow> Safe(string title, Func<List<InfoRow>> build)
        {
            try
            {
                return build();
            }
            catch (Exception ex)
            {
                List<InfoRow> rows = new List<InfoRow>();
                rows.Add(new InfoRow
                {
                    Key = "读取失败：" + title,
                    Value = AdError.Describe(ex) + "（HR=0x" + AdError.ErrorCode(ex).ToString("X8") + "）"
                });
                rows.Add(new InfoRow
                {
                    Key = "排查建议",
                    Value = "确认当前账户对域控有读权限；若使用 IP 登录，可改用 PDC 域名重试。"
                });
                return rows;
            }
        }

        /// <summary>先放“正在读取”占位，后台读完后替换成表格（不阻塞 UI）</summary>
        private async System.Threading.Tasks.Task AddTabAsync(string header, Func<List<InfoRow>> build)
        {
            TabItem item = new TabItem();
            item.Header = header;
            item.Content = new TextBlock
            {
                Text = "正在读取…",
                Margin = new Thickness(12),
                Foreground = System.Windows.Media.Brushes.Gray
            };
            _tabs.Items.Add(item);

            List<InfoRow> rows = await System.Threading.Tasks.Task.Run(build);

            item.Content = MakeGrid(rows);
        }

        private DataGrid MakeGrid(List<InfoRow> rows)
        {
            DataGrid grid = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal
            };

            DataGridTextColumn c1 = new DataGridTextColumn();
            c1.Header = "项目";
            c1.Binding = new System.Windows.Data.Binding("Key");
            c1.Width = 260;
            grid.Columns.Add(c1);

            DataGridTextColumn c2 = new DataGridTextColumn();
            c2.Header = "值";
            c2.Binding = new System.Windows.Data.Binding("Value");
            c2.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
            grid.Columns.Add(c2);

            grid.ItemsSource = rows;
            return grid;
        }

        private List<InfoRow> BuildOverview()
        {
            List<InfoRow> rows = new List<InfoRow>();
            Dictionary<string, int> counts = _svc.GetOverview();

            rows.Add(new InfoRow { Key = "域名 (DNS)", Value = _svc.DomainDns });
            rows.Add(new InfoRow { Key = "域根 DN", Value = _svc.RootDn });
            rows.Add(new InfoRow { Key = "配置分区 DN", Value = _svc.ForestDn });
            rows.Add(new InfoRow { Key = "PDC / 首选域控", Value = _svc.PdcHost });
            rows.Add(new InfoRow { Key = "登录账户", Value = _svc.AuthUser });

            rows.Add(new InfoRow { Key = "用户数", Value = counts["用户"].ToString() });
            rows.Add(new InfoRow { Key = "组数", Value = counts["组"].ToString() });
            rows.Add(new InfoRow { Key = "计算机数", Value = counts["计算机"].ToString() });
            rows.Add(new InfoRow { Key = "OU 数", Value = counts["OU"].ToString() });
            return rows;
        }

        private List<InfoRow> BuildPolicy()
        {
            return _svc.GetDomainPolicy();
        }

        private List<InfoRow> BuildPsos()
        {
            List<InfoRow> rows = new List<InfoRow>();
            List<PsoInfo> psos = _svc.GetPsos();

            if (psos.Count == 0)
            {
                rows.Add(new InfoRow { Key = "细粒度密码策略", Value = "未配置（全部使用域默认策略）" });
                return rows;
            }

            foreach (PsoInfo p in psos)
            {
                rows.Add(new InfoRow { Key = p.Name + "（优先级 " + p.Precedence + "）", Value = "", IsSection = true });
                rows.Add(new InfoRow { Key = "  最小长度", Value = p.MinLength + " 位" });
                rows.Add(new InfoRow { Key = "  复杂度", Value = p.Complexity ? "启用" : "禁用" });
                rows.Add(new InfoRow { Key = "  历史记录", Value = p.History + " 个" });
                rows.Add(new InfoRow
                {
                    Key = "  最长使用期限",
                    Value = p.MaxAgeDays <= 0 ? "不过期" : p.MaxAgeDays.ToString("0") + " 天"
                });
                rows.Add(new InfoRow { Key = "  最短使用期限", Value = p.MinAgeDays.ToString("0") + " 天" });
                rows.Add(new InfoRow
                {
                    Key = "  锁定阈值",
                    Value = p.LockoutThreshold == 0 ? "不锁定" : p.LockoutThreshold + " 次"
                });
                rows.Add(new InfoRow { Key = "  锁定时长", Value = p.LockoutMinutes.ToString("0") + " 分钟" });
                rows.Add(new InfoRow { Key = "  应用于", Value = p.AppliesTo });
            }
            return rows;
        }

        private List<InfoRow> BuildFsmo()
        {
            return _svc.GetFsmoRoles();
        }

        private List<InfoRow> BuildDcs()
        {
            List<InfoRow> rows = new List<InfoRow>();
            List<string> gcs = _svc.GetGlobalCatalogs();

            List<AdObject> dcs = _svc.GetDomainControllers();
            foreach (AdObject d in dcs)
            {
                bool isGc = false;
                foreach (string g in gcs)
                {
                    if (string.Equals(g, d.Name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(g, d.SamAccountName, StringComparison.OrdinalIgnoreCase))
                    {
                        isGc = true;
                        break;
                    }
                }

                rows.Add(new InfoRow
                {
                    Key = d.Name + (isGc ? "   [全局编目]" : ""),
                    Value = (d.DnsHostName ?? "—") + "     " + (d.OperatingSystem ?? "")
                });
            }

            if (rows.Count == 0)
            {
                rows.Add(new InfoRow { Key = "提示", Value = "未查询到域控对象（可能无权限读取）。" });
            }
            return rows;
        }
    }
}
