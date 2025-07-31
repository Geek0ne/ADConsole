using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.DirectoryServices.ActiveDirectory;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics.Eventing.Reader;

namespace ADConsole.Services
{
    /// <summary>
    /// AD 操作封装（纯 LDAP / ADSI，不依赖 RSAT 模块）。
    /// 所有连接使用登录时提供的域账户凭据，因此写操作的权限由该账户决定。
    /// </summary>
    public class AdService
    {
        private string _domainDns;      // example.com
        private string _authUser;       // user1（或 DOMAIN\user / UPN）
        private string _password;
        private string _rootDn;         // DC=example,DC=com
        private string _forestDn;       // CN=Configuration,DC=example,DC=com
        private string _pdcHost;        // AD.example.com（显示用）
        private string _ldapHost;       // 192.0.2.10（实际连接用，避免主机名解析卡顿）

        public string DomainDns { get { return _domainDns; } }
        public string RootDn { get { return _rootDn; } }
        public string ForestDn { get { return _forestDn; } }
        public string PdcHost { get { return _pdcHost; } }
        public string LdapHost { get { return _ldapHost; } }
        public string AuthUser { get { return _authUser; } }
        /// <summary>当前连接账户的密码（仅供同程序集内的权限判定使用，不对外暴露）</summary>
        internal string AuthPassword { get { return _password; } }

        public void Connect(StoredCredential cred)
        {
            _domainDns = cred.Domain;
            _password = cred.Password;
            _authUser = cred.UserName;

            // 先把域名/IP 解析成 IPv4 再连接：
            // Windows LDAP 客户端解析主机名在本环境中会固定卡 22 秒（IPv4 直连则毫秒级），
            // 且原实现遍历 CN=Partitions 取 NetBIOS 名还会额外拖慢首次查询。
            _ldapHost = ResolveLdapHost(cred.Domain);

            DirectoryEntry rootDse = null;
            try
            {
                rootDse = BindDns("RootDSE");
            }
            catch (Exception ex)
            {
                // 首选域控不可用时，退回域名让 AD 定位器重新发现一台可用 DC
                AppLog.Write("首选域控连接失败，改用域名重新发现", ex);
                _ldapHost = _domainDns;
                rootDse = BindDns("RootDSE");
            }

            using (rootDse)
            {
                _rootDn = Convert.ToString(rootDse.Properties["defaultNamingContext"].Value);
                string configDn = Convert.ToString(rootDse.Properties["configurationNamingContext"].Value);
                _forestDn = configDn;

                object pdc = rootDse.Properties["dnsHostName"].Value;
                _pdcHost = pdc == null ? null : Convert.ToString(pdc);
            }

            if (string.IsNullOrEmpty(_rootDn))
            {
                throw new InvalidOperationException("无法获取域根 DN，当前账户可能不是有效的域账户。");
            }
        }

        // ---------------- 绑定 ----------------

        private string BuildPath(string dn)
        {
            // 统一走已验证的 DC（已解析为 IPv4），避免每次都触发 DC 自动发现/主机名解析。
            string host = string.IsNullOrEmpty(_ldapHost) ? _domainDns : _ldapHost;
            if (string.IsNullOrEmpty(dn)) return "LDAP://" + host;
            if (dn.Equals("RootDSE", StringComparison.OrdinalIgnoreCase))
                return "LDAP://" + host + "/RootDSE";
            return "LDAP://" + host + "/" + dn;
        }

        /// <summary>把主机名解析成 IPv4；已经是 IP 或解析失败时原样返回</summary>
        public static string ResolveLdapHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return host;

            IPAddress parsed;
            if (IPAddress.TryParse(host, out parsed)) return host;

            try
            {
                IPAddress[] addrs = Dns.GetHostAddresses(host);
                foreach (IPAddress a in addrs)
                {
                    if (a.AddressFamily == AddressFamily.InterNetwork) return a.ToString();
                }
                if (addrs.Length > 0) return addrs[0].ToString();
            }
            catch (Exception ex)
            {
                ADConsole.Services.AppLog.Write("解析 LDAP 主机名失败，按原值使用", ex);
                }
            return host;
        }

        private DirectoryEntry BindDns(string dn)
        {
            return new DirectoryEntry(BuildPath(dn), _authUser, _password, AuthenticationTypes.Secure);
        }

        private DirectoryEntry Bind(string dn)
        {
            return new DirectoryEntry(BuildPath(dn), _authUser, _password, AuthenticationTypes.Secure);
        }

        // ---------------- 查询 ----------------

        /// <summary>构建 OU 树（含 CN=Users / CN=Computers 等内置容器）</summary>
        public OuTreeNode BuildOuTree()
        {
            OuTreeNode root = new OuTreeNode();
            root.Title = _domainDns;
            root.DistinguishedName = _rootDn;
            root.Kind = AdKind.Domain;
            root.Tip = _rootDn;

            Dictionary<string, OuTreeNode> map =
                new Dictionary<string, OuTreeNode>(StringComparer.OrdinalIgnoreCase);
            map[_rootDn] = root;

            List<string[]> items = new List<string[]>();
            string filter = "(|" +
                "(objectCategory=organizationalUnit)" +
                "(objectClass=container)(objectClass=domainDNS)" +
                ")";

            using (DirectorySearcher searcher = CreateSearcher(_rootDn))
            {
                searcher.Filter = filter;
                searcher.SearchScope = SearchScope.Subtree;
                searcher.PropertiesToLoad.AddRange(new string[] { "distinguishedName", "name", "objectClass", "ou" });

                foreach (SearchResult r in searcher.FindAll())
                {
                    string dn = Convert.ToString(r.Properties["distinguishedName"][0]);
                    if (string.Equals(dn, _rootDn, StringComparison.OrdinalIgnoreCase)) continue;

                    string name = null;
                    if (r.Properties["name"].Count > 0) name = Convert.ToString(r.Properties["name"][0]);

                    bool isOu = false;
                    if (r.Properties["objectClass"].Count > 0)
                    {
                        foreach (object oc in r.Properties["objectClass"])
                        {
                            if (string.Equals(Convert.ToString(oc), "organizationalUnit", StringComparison.OrdinalIgnoreCase))
                            {
                                isOu = true;
                                break;
                            }
                        }
                    }

                    items.Add(new string[] { dn, name, isOu ? "ou" : "container" });
                }
            }

            // 按父 DN 归并
            foreach (string[] it in items)
            {
                string dn = it[0];
                if (map.ContainsKey(dn)) continue;

                OuTreeNode node = new OuTreeNode();
                node.Title = string.IsNullOrEmpty(it[1]) ? dn : it[1];
                node.DistinguishedName = dn;
                node.Kind = it[2] == "ou" ? AdKind.OrganizationalUnit : AdKind.Container;
                node.Tip = dn;
                map[dn] = node;
            }

            foreach (KeyValuePair<string, OuTreeNode> kv in map)
            {
                if (string.Equals(kv.Key, _rootDn, StringComparison.OrdinalIgnoreCase)) continue;
                string parentDn = RemoveFirstRdn(kv.Key);
                OuTreeNode parentNode;
                if (!string.IsNullOrEmpty(parentDn) && map.TryGetValue(parentDn, out parentNode))
                {
                    parentNode.Children.Add(kv.Value);
                }
            }

            SortTree(root);
            return root;
        }

        /// <summary>去掉 DN 的第一段（跳过转义字符），返回父 DN</summary>
        public static string RemoveFirstRdn(string dn)
        {
            if (string.IsNullOrEmpty(dn)) return null;
            bool escaped = false;
            for (int i = 0; i < dn.Length; i++)
            {
                char c = dn[i];
                if (escaped) { escaped = false; continue; }
                if (c == '\\') { escaped = true; continue; }
                if (c == ',')
                {
                    if (i + 1 >= dn.Length) return null;
                    return dn.Substring(i + 1);
                }
            }
            return null;
        }

        private static void SortTree(OuTreeNode node)
        {
            node.Children.Sort(delegate(OuTreeNode a, OuTreeNode b)
            {
                if (a.Kind != b.Kind) return a.Kind.CompareTo(b.Kind);
                return string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
            });
            foreach (OuTreeNode c in node.Children) SortTree(c);
        }

        /// <summary>切换到另一台域控；找不到可用的其它 DC 时返回 false</summary>
        public bool SwitchToAnotherDc()
        {
            try
            {
                foreach (string h in GetDcHosts())
                {
                    if (string.IsNullOrEmpty(h)) continue;
                    string ip = ResolveLdapHost(h);
                    if (!string.Equals(ip, _ldapHost, StringComparison.OrdinalIgnoreCase))
                    {
                        _ldapHost = ip;
                        AppLog.Write("已切换域控：" + h + " (" + ip + ")");
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("切换域控失败", ex);
            }
            return false;
        }

        private DirectorySearcher CreateSearcher(string baseDn)
        {
            DirectoryEntry root;
            try
            {
                root = Bind(baseDn);
            }
            catch
            {
                // 首选域控不可用时，换一台 DC 重试一次
                if (!SwitchToAnotherDc()) throw;
                root = Bind(baseDn);
            }
            DirectorySearcher s = new DirectorySearcher(root);
            s.PageSize = 1000;           // 分页，避免超过单次查询上限
            s.SizeLimit = 0;
            s.ClientTimeout = TimeSpan.FromSeconds(30);
            s.ServerTimeLimit = TimeSpan.FromSeconds(30);
            return s;
        }

        /// <summary>单次搜索最多返回的对象数（防止大 OU 一次拉爆内存）</summary>
        public const int MaxSearchResults = 5000;

        /// <summary>按类型 + 关键字查询对象</summary>
        public List<AdObject> SearchObjects(AdKind kind, string baseDn, string keyword, bool recursive)
        {
            bool truncated;
            return SearchObjects(kind, baseDn, keyword, recursive, out truncated);
        }

        /// <summary>按类型 + 关键字查询对象（truncated 表示结果被上限截断）</summary>
        public List<AdObject> SearchObjects(AdKind kind, string baseDn, string keyword, bool recursive,
            out bool truncated)
        {
            return SearchObjects(kind, baseDn, keyword, recursive, SearchMode.Name, out truncated);
        }

        /// <summary>按指定搜索方式查询对象</summary>
        public List<AdObject> SearchObjects(AdKind kind, string baseDn, string keyword, bool recursive,
            SearchMode mode, out bool truncated)
        {
            List<AdObject> list = new List<AdObject>();
            truncated = false;

            // 原始 LDAP 过滤器可能返回任意类型，需要加载全部类型属性并按结果推断类型
            bool anyKind = mode == SearchMode.LdapFilter;
            string filter = BuildFilter(kind, keyword, mode);

            using (DirectorySearcher searcher = CreateSearcher(baseDn))
            {
                searcher.Filter = filter;
                searcher.SearchScope = recursive ? SearchScope.Subtree : SearchScope.OneLevel;
                AddProperties(searcher, kind, anyKind);

                foreach (SearchResult r in searcher.FindAll())
                {
                    if (list.Count >= MaxSearchResults)
                    {
                        truncated = true;
                        break;
                    }
                    AdObject o = FromSearchResult(r, anyKind ? KindFromResult(r) : kind);
                    if (o != null) list.Add(o);
                }
            }

            list.Sort(delegate(AdObject a, AdObject b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return list;
        }

        /// <summary>构造 LDAP 过滤器（Name=名称模糊；Dn=完整 DN；LdapFilter=原样使用）</summary>
        public static string BuildFilter(AdKind kind, string keyword, SearchMode mode)
        {
            if (mode == SearchMode.Dn)
            {
                return "(distinguishedName=" + EscapeLdap((keyword ?? "").Trim()) + ")";
            }

            if (mode == SearchMode.LdapFilter)
            {
                string f = (keyword ?? "").Trim();
                if (f.Length == 0) throw new ArgumentException("LDAP 过滤器不能为空。");
                if (!f.StartsWith("(")) f = "(" + f + ")";
                if (!f.EndsWith(")")) f = f + ")";
                return f;
            }

            string baseFilter;
            switch (kind)
            {
                case AdKind.User:
                    baseFilter = "(&(objectCategory=person)(objectClass=user)(!(objectClass=computer)))";
                    break;
                case AdKind.Group:
                    baseFilter = "(objectCategory=group)";
                    break;
                case AdKind.Computer:
                    baseFilter = "(objectCategory=computer)";
                    break;
                default:
                    baseFilter = "(objectCategory=organizationalUnit)";
                    break;
            }

            if (string.IsNullOrEmpty(keyword)) return baseFilter;

            string k = EscapeLdap(keyword);
            // 前缀匹配不带前导 *，AD 可用索引；包含匹配则相反
            string lead = mode == SearchMode.Prefix ? "" : "*";
            string kw = "(|(displayName=" + lead + k + "*)(name=" + lead + k + "*)(sAMAccountName=" + lead + k + "*))";
            if (kind == AdKind.Computer)
            {
                kw = "(|(name=" + lead + k + "*)(dNSHostName=" + lead + k + "*)(operatingSystem=*" + k + "*))";
            }
            return "(&" + baseFilter + kw + ")";
        }

        private static void AddProperties(DirectorySearcher s, AdKind kind)
        {
            AddProperties(s, kind, false);
        }

        private static void AddProperties(DirectorySearcher s, AdKind kind, bool anyKind)
        {
            List<string> p = new List<string>();
            p.Add("distinguishedName"); p.Add("name"); p.Add("cn"); p.Add("description");
            p.Add("whenCreated"); p.Add("whenChanged"); p.Add("objectClass"); p.Add("displayName");

            if (anyKind || kind == AdKind.User)
            {
                p.AddRange(new string[] {
                    "sAMAccountName","userPrincipalName","mail","department","title","telephoneNumber",
                    "physicalDeliveryOfficeName","userAccountControl","accountExpires","lastLogonTimestamp",
                    "pwdLastSet","lockoutTime","badPasswordTime","msDS-UserPasswordExpiryTimeComputed" });
            }
            if (anyKind || kind == AdKind.Group)
            {
                p.AddRange(new string[] { "sAMAccountName","groupType","whenCreated" });
            }
            if (anyKind || kind == AdKind.Computer)
            {
                p.AddRange(new string[] { "sAMAccountName","dNSHostName","operatingSystem",
                    "userAccountControl","lastLogonTimestamp" });
            }
            if (anyKind || (kind != AdKind.User && kind != AdKind.Group && kind != AdKind.Computer))
            {
                p.Add("ou");
            }

            // 去重后再请求，避免重复属性名导致 ADSI 报错
            List<string> unique = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string x in p) if (seen.Add(x)) unique.Add(x);
            s.PropertiesToLoad.AddRange(unique.ToArray());
        }

        /// <summary>按 objectClass 推断对象类型（原始 LDAP 过滤器搜索用）</summary>
        public static AdKind KindFromResult(SearchResult r)
        {
            if (r == null) return AdKind.Container;
            ResultPropertyValueCollection oc = r.Properties["objectClass"];
            if (oc == null) return AdKind.Container;
            // 计算机的 objectClass 也包含 user，必须先判断 computer
            if (oc.Contains("computer")) return AdKind.Computer;
            if (oc.Contains("user")) return AdKind.User;
            if (oc.Contains("group")) return AdKind.Group;
            if (oc.Contains("organizationalUnit")) return AdKind.OrganizationalUnit;
            if (oc.Contains("domainDNS")) return AdKind.Domain;
            return AdKind.Container;
        }

        /// <summary>从 SearchResult 构造模型。返回 null 表示跳过</summary>
        public static AdObject FromSearchResult(SearchResult r, AdKind kind)
        {
            if (r == null) return null;
            AdObject o = new AdObject();
            o.Kind = kind;

            o.DistinguishedName = GetStr(r, "distinguishedName");
            o.Name = GetStr(r, "name");
            if (string.IsNullOrEmpty(o.Name)) o.Name = GetStr(r, "cn");
            if (string.IsNullOrEmpty(o.Name)) o.Name = o.DistinguishedName;
            o.Description = GetStr(r, "description");
            o.DisplayName = GetStr(r, "displayName");
            o.WhenCreated = GetDate(r, "whenCreated");
            o.WhenChanged = GetDate(r, "whenChanged");

            if (kind == AdKind.User)
            {
                o.SamAccountName = GetStr(r, "sAMAccountName");
                o.UserPrincipalName = GetStr(r, "userPrincipalName");
                o.Email = GetStr(r, "mail");
                o.Department = GetStr(r, "department");
                o.Title = GetStr(r, "title");
                o.Phone = GetStr(r, "telephoneNumber");
                o.Office = GetStr(r, "physicalDeliveryOfficeName");

                int uac = GetInt(r, "userAccountControl");
                o.Enabled = (uac & 0x2) == 0;
                o.PasswordNeverExpires = (uac & 0x10000) != 0;

                long lockout = GetLong(r, "lockoutTime");
                long badTime = GetLong(r, "badPasswordTime");
                DateTime now = DateTime.Now;
                o.LockedOut = lockout > 0 && DateTime.FromFileTimeUtc(lockout).ToLocalTime() > now.AddMinutes(-30);

                o.PasswordLastSet = FileTimeOrNull(GetLong(r, "pwdLastSet"));
                o.LastLogonApprox = FileTimeOrNull(GetLong(r, "lastLogonTimestamp"));

                long ae = GetLong(r, "accountExpires");
                o.AccountExpires = (ae > 0 && ae != long.MaxValue)
                    ? (DateTime?)DateTime.FromFileTimeUtc(ae).ToLocalTime()
                    : null;
            }
            else if (kind == AdKind.Group)
            {
                o.SamAccountName = GetStr(r, "sAMAccountName");
                long gt = GetLong(r, "groupType");
                o.GroupScope = DescribeGroupScope(gt);
                o.GroupCategory = DescribeGroupCategory(gt);
            }
            else if (kind == AdKind.Computer)
            {
                o.SamAccountName = GetStr(r, "sAMAccountName");
                o.DnsHostName = GetStr(r, "dNSHostName");
                o.OperatingSystem = GetStr(r, "operatingSystem");
                int uac = GetInt(r, "userAccountControl");
                o.Enabled = (uac & 0x2) == 0;
                o.LastLogonApprox = FileTimeOrNull(GetLong(r, "lastLogonTimestamp"));
            }
            else
            {
                o.SamAccountName = GetStr(r, "ou");
            }

            return o;
        }

        private static string GetStr(SearchResult r, string prop)
        {
            if (r.Properties.Contains(prop) && r.Properties[prop].Count > 0)
            {
                object v = r.Properties[prop][0];
                if (v == null) return null;
                string s = v.ToString();
                return string.IsNullOrEmpty(s) ? null : s;
            }
            return null;
        }

        private static int GetInt(SearchResult r, string prop)
        {
            object v = GetObj(r, prop);
            if (v == null) return 0;
            try { return Convert.ToInt32(v); }
            catch { return 0; }
        }

        private static long GetLong(SearchResult r, string prop)
        {
            object v = GetObj(r, prop);
            if (v == null) return 0;
            try { return Convert.ToInt64(v); }
            catch { return 0; }
        }

        private static object GetObj(SearchResult r, string prop)
        {
            if (r.Properties.Contains(prop) && r.Properties[prop].Count > 0)
                return r.Properties[prop][0];
            return null;
        }

        private static DateTime? GetDate(SearchResult r, string prop)
        {
            object v = GetObj(r, prop);
            if (v == null) return null;
            if (v is DateTime) return (DateTime)v;
            try { return Convert.ToDateTime(v); }
            catch { return null; }
        }

        public static DateTime? FileTimeOrNull(long ft)
        {
            if (ft <= 0 || ft == long.MaxValue) return null;
            try { return DateTime.FromFileTimeUtc(ft).ToLocalTime(); }
            catch { return null; }
        }

        public static string DescribeGroupScope(long groupType)
        {
            // groupType 位标志：0x1 全局 / 0x2 域本地 / 0x8 通用 / 0x80000000 安全组
            long g = groupType & 0xFFFFFFFF;
            if ((g & 0x1L) != 0) return "全局";
            if ((g & 0x2L) != 0) return "域本地";
            if ((g & 0x8L) != 0) return "通用";
            return "未知";
        }

        public static string DescribeGroupCategory(long groupType)
        {
            if ((groupType & 0x80000000L) != 0) return "安全组";
            return "通讯组";
        }

        // ---------------- LDAP 转义 ----------------

        public static string EscapeLdap(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            StringBuilder sb = new StringBuilder(s.Length * 2);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\5c"); break;
                    case '*': sb.Append("\\2a"); break;
                    case '(': sb.Append("\\28"); break;
                    case ')': sb.Append("\\29"); break;
                    case '\0': sb.Append("\\00"); break;
                    case '/': sb.Append("\\2f"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        // ---------------- 写操作 ----------------

        /// <summary>新建用户（含设置密码与启用）</summary>
        public void CreateUser(string ouDn, string name, string sam, string password,
            string department, string title, string email, string phone, string description)
        {
            using (DirectoryEntry ou = Bind(ouDn))
            {
                using (DirectoryEntry user = ou.Children.Add("CN=" + EscapeRdn(name), "user"))
                {
                    user.Properties["sAMAccountName"].Value = sam;
                    user.CommitChanges();

                    // 密码必须在 CommitChanges 之后设置
                    user.Invoke("SetPassword", password);

                    user.Properties["userPrincipalName"].Value = sam + "@" + _domainDns;
                    if (!string.IsNullOrEmpty(department)) user.Properties["department"].Value = department;
                    if (!string.IsNullOrEmpty(title)) user.Properties["title"].Value = title;
                    if (!string.IsNullOrEmpty(email)) user.Properties["mail"].Value = email;
                    if (!string.IsNullOrEmpty(phone)) user.Properties["telephoneNumber"].Value = phone;
                    if (!string.IsNullOrEmpty(description)) user.Properties["description"].Value = description;

                    // 启用账户：清除 ACCOUNTDISABLE(0x2)
                    int uac = 0;
                    object v = user.Properties["userAccountControl"].Value;
                    if (v != null) uac = Convert.ToInt32(v);
                    user.Properties["userAccountControl"].Value = uac & ~0x2;
                    user.CommitChanges();
                }
            }
        }

        /// <summary>转义 RDN 值里的特殊字符</summary>
        public static string EscapeRdn(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            StringBuilder sb = new StringBuilder(s.Length * 2);
            foreach (char c in s)
            {
                if (c == ',' || c == '\\' || c == '+' || c == '"' || c == '<' || c == '>' || c == ';' || c == '=')
                    sb.Append('\\');
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>更新用户属性（部门/职位/邮箱/电话/说明）。传入空字符串表示清除该属性。</summary>
        public void UpdateUserAttributes(string dn, string department, string title,
            string email, string phone, string description)
        {
            using (DirectoryEntry e = Bind(dn))
            {
                SetOrClear(e, "department", department);
                SetOrClear(e, "title", title);
                SetOrClear(e, "mail", email);
                SetOrClear(e, "telephoneNumber", phone);
                SetOrClear(e, "description", description);
                e.CommitChanges();
            }
        }

        /// <summary>属性有变化时才写入；清空时只对已有值的属性做删除，避免 noSuchAttribute 错误</summary>
        private static void SetOrClear(DirectoryEntry e, string property, string value)
        {
            string current = null;
            try { current = Convert.ToString(e.Properties[property].Value); }
            catch (Exception ex) { ADConsole.Services.AppLog.Write("读取属性当前值失败", ex); }

            if (string.IsNullOrEmpty(value))
            {
                if (!string.IsNullOrEmpty(current)) e.Properties[property].Clear();
                return;
            }
            if (!string.Equals(current, value, StringComparison.Ordinal))
            {
                e.Properties[property].Value = value;
            }
        }

        public void SetPassword(string dn, string password)
        {
            try
            {
                using (DirectoryEntry e = Bind(dn))
                {
                    e.Invoke("SetPassword", password);
                    e.CommitChanges();
                }
            }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                // 部分环境要求 SSL/TLS 才能设置密码：改用 LDAPS(636) 重试一次
                if (SetPasswordOverLdaps(dn, password)) return;

                throw new InvalidOperationException(
                    "设置密码失败：" + AdError.Describe(ex) +
                    "\n\n已尝试通过 LDAPS(636) 重试但仍失败，请确认域控已启用 636 端口且证书有效。", ex);
            }
        }

        /// <summary>通过 LDAPS(636) 设置密码；成功返回 true</summary>
        private bool SetPasswordOverLdaps(string dn, string password)
        {
            if (string.IsNullOrEmpty(_pdcHost)) return false;
            try
            {
                using (DirectoryEntry e = new DirectoryEntry(
                    "LDAP://" + _pdcHost + ":636/" + dn, _authUser, _password,
                    AuthenticationTypes.Secure | AuthenticationTypes.SecureSocketsLayer))
                {
                    e.Invoke("SetPassword", password);
                    e.CommitChanges();
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>启用/禁用账户</summary>
        public void SetEnabled(string dn, bool enabled)
        {
            using (DirectoryEntry e = Bind(dn))
            {
                int uac = Convert.ToInt32(e.Properties["userAccountControl"].Value);
                if (enabled) uac &= ~0x2; else uac |= 0x2;
                e.Properties["userAccountControl"].Value = uac;
                e.CommitChanges();
            }
        }

        /// <summary>解锁账户</summary>
        public void UnlockAccount(string dn)
        {
            using (DirectoryEntry e = Bind(dn))
            {
                e.Properties["lockoutTime"].Value = 0;
                e.CommitChanges();
            }
        }

        /// <summary>要求用户下次登录时必须修改密码（pwdLastSet = 0）</summary>
        public void ForceChangeAtLogon(string dn)
        {
            using (DirectoryEntry e = Bind(dn))
            {
                e.Properties["pwdLastSet"].Value = 0;
                e.CommitChanges();
            }
        }

        /// <summary>删除叶子对象（用户/计算机/组等，不含子对象）</summary>
        public void DeleteObject(string dn)
        {
            try
            {
                using (DirectoryEntry e = Bind(dn))
                {
                    using (DirectoryEntry parent = e.Parent)
                    {
                        if (parent == null)
                            throw new InvalidOperationException("无法定位对象的父容器，已取消删除。");
                        parent.Children.Remove(e);
                    }
                }
            }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                uint hr = unchecked((uint)ex.ErrorCode);
                if (hr == 0x80072023 || hr == 0x80070005)
                {
                    throw new InvalidOperationException(
                        "删除被拒绝（拒绝访问）。常见原因：\n" +
                        "1) 当前账户对该对象没有删除权限；\n" +
                        "2) 对象启用了「防止意外删除」保护，需要先在 AD 管理工具里清除该保护。", ex);
                }
                throw;
            }
        }

        /// <summary>把对象移动到另一个容器（OU / CN）</summary>
        public void MoveObject(string dn, string newParentDn)
        {
            if (string.IsNullOrEmpty(dn) || string.IsNullOrEmpty(newParentDn))
                throw new ArgumentException("对象 DN 与目标容器 DN 不能为空。");

            if (string.Equals(RemoveFirstRdn(dn), newParentDn, StringComparison.OrdinalIgnoreCase))
                return; // 已在目标容器

            using (DirectoryEntry e = Bind(dn))
            using (DirectoryEntry parent = Bind(newParentDn))
            {
                e.MoveTo(parent);
            }
        }

        /// <summary>重命名对象（修改 CN；不会改登录名 sAMAccountName / UPN）</summary>
        public void RenameObject(string dn, string newCn)
        {
            RenameObject(dn, newCn, false);
        }

        /// <summary>
        /// 重命名对象（修改 CN；不会改登录名 sAMAccountName / UPN）。
        /// updateDisplayName 为 true 时，同时把用户/计算机的显示名（displayName）
        /// 更新为新名称，避免界面仍显示旧名；传 false 则只改 CN。
        /// </summary>
        public void RenameObject(string dn, string newCn, bool updateDisplayName)
        {
            if (string.IsNullOrEmpty(dn) || string.IsNullOrWhiteSpace(newCn))
                throw new ArgumentException("对象 DN 与新名称不能为空。");

            string name = newCn.Trim();
            string parentDn = RemoveFirstRdn(dn);
            string oldName = null;
            bool supportsDisplay = false;

            using (DirectoryEntry e = Bind(dn))
            {
                try
                {
                    string cls = e.SchemaClassName;
                    supportsDisplay = cls == "user" || cls == "computer" || cls == "contact";
                    if (supportsDisplay)
                    {
                        e.RefreshCache(new string[] { "name" });
                        oldName = Convert.ToString(e.Properties["name"].Value);
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Write("读取重命名对象信息失败", ex);
                }

                // CN 未变时（例如只想同步显示名）跳过重命名
                if (!string.Equals(oldName, name, StringComparison.OrdinalIgnoreCase))
                {
                    e.Rename("CN=" + EscapeRdn(name));
                    e.CommitChanges();
                }
            }

            if (!supportsDisplay || !updateDisplayName || string.IsNullOrEmpty(parentDn)) return;

            // 重命名已生效；显示名同步失败只记日志，不误报为重命名失败
            try
            {
                using (DirectoryEntry target = Bind("CN=" + EscapeRdn(name) + "," + parentDn))
                {
                    target.Properties["displayName"].Value = name;
                    target.CommitChanges();
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("重命名后同步显示名失败", ex);
            }
        }

        /// <summary>把源用户的资料属性和直接组成员关系复制到目标用户；返回复制失败的组名</summary>
        public List<string> CopyUserProfile(string sourceDn, string targetDn)
        {
            List<string> failed = new List<string>();
            if (string.IsNullOrEmpty(sourceDn) || string.IsNullOrEmpty(targetDn)) return failed;

            string[] attrs = new string[]
            {
                "department", "title", "mail", "telephoneNumber",
                "physicalDeliveryOfficeName", "description"
            };

            using (DirectoryEntry src = Bind(sourceDn))
            using (DirectoryEntry dst = Bind(targetDn))
            {
                src.RefreshCache(attrs);
                foreach (string a in attrs)
                {
                    object v = src.Properties[a].Value;
                    if (v != null) dst.Properties[a].Value = v;
                }
                dst.CommitChanges();
            }

            foreach (AdObject g in GetMemberOf(sourceDn))
            {
                try
                {
                    AddMember(g.DistinguishedName, targetDn);
                }
                catch
                {
                    failed.Add(g.Name + " (" + g.DistinguishedName + ")");
                }
            }
            return failed;
        }

        /// <summary>读取对象的全部原始属性（原始属性编辑器用）</summary>
        public List<KeyValueRow> GetRawAttributes(string dn)
        {
            List<KeyValueRow> rows = new List<KeyValueRow>();

            using (DirectoryEntry e = Bind(dn))
            {
                foreach (string name in e.Properties.PropertyNames)
                {
                    try
                    {
                        PropertyValueCollection col = e.Properties[name];
                        if (col.Count == 0) continue;

                        KeyValueRow row = new KeyValueRow();
                        row.Key = name;
                        row.IsMultiValued = col.Count > 1;

                        if (col.Count == 1)
                        {
                            row.Value = FormatAttributeValue(col.Value, row);
                        }
                        else
                        {
                            List<string> parts = new List<string>();
                            for (int i = 0; i < col.Count; i++)
                                parts.Add(FormatAttributeValue(col[i], row));
                            row.Value = string.Join("; ", parts.ToArray());
                        }
                        rows.Add(row);
                    }
                    catch
                    {
                        rows.Add(new KeyValueRow { Key = name, Value = "<无法读取>" });
                    }
                }
            }

            rows.Sort(delegate(KeyValueRow a, KeyValueRow b)
            {
                return string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
            });
            return rows;
        }

        private static string FormatAttributeValue(object v, KeyValueRow row)
        {
            if (v == null) return "";
            if (v is byte[])
            {
                row.IsBinary = true;
                return "<二进制 " + ((byte[])v).Length + " 字节>";
            }
            if (v is DateTime) return ((DateTime)v).ToString("yyyy-MM-dd HH:mm:ss");
            string s = v as string;
            if (s != null) return s;
            return Convert.ToString(v);
        }

        /// <summary>写入单个原始属性；value 为空表示清除该属性</summary>
        public void SetRawAttribute(string dn, string attribute, string value)
        {
            if (string.IsNullOrEmpty(attribute))
                throw new ArgumentException("属性名不能为空。");

            using (DirectoryEntry e = Bind(dn))
            {
                PropertyValueCollection col = e.Properties[attribute];
                if (string.IsNullOrEmpty(value)) col.Clear();
                else col.Value = value;
                e.CommitChanges();
            }
        }

        /// <summary>
        /// 读取旧版 LAPS 本地管理员密码（ms-Mcs-AdmPwd）。
        /// 用 Base 搜索而不是 RefreshCache：未安装 LAPS 架构时不会整体报错。
        /// 无权限或未启用时返回 null。
        /// </summary>
        public string GetLapsPassword(string dn)
        {
            if (string.IsNullOrEmpty(dn)) return null;
            try
            {
                using (DirectorySearcher s = CreateSearcher(dn))
                {
                    s.Filter = "(objectClass=*)";
                    s.SearchScope = SearchScope.Base;
                    s.PropertiesToLoad.AddRange(new string[] {
                        "ms-Mcs-AdmPwd", "ms-Mcs-AdmPwdExpirationTime" });

                    SearchResult r = s.FindOne();
                    if (r == null) return null;
                    string pwd = GetStr(r, "ms-Mcs-AdmPwd");
                    if (string.IsNullOrEmpty(pwd)) return null;

                    long exp = GetLong(r, "ms-Mcs-AdmPwdExpirationTime");
                    if (exp > 0) LastLapsExpiration = DateTime.FromFileTimeUtc(exp).ToLocalTime();
                    return pwd;
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("读取 LAPS 密码失败", ex);
                return null;
            }
        }

        /// <summary>最近一次读取到的 LAPS 密码到期时间（本地时间）</summary>
        public DateTime? LastLapsExpiration { get; private set; }

        /// <summary>
        /// 列出回收站中被删除的对象（只读，需要管理员或相应权限）。
        /// 通过 Tombstone 搜索 CN=Deleted Objects 容器。
        /// </summary>
        public List<AdObject> GetDeletedObjects(int max)
        {
            List<AdObject> list = new List<AdObject>();
            if (max < 1) max = 200;

            try
            {
                using (DirectorySearcher s = CreateSearcher("CN=Deleted Objects," + _rootDn))
                {
                    s.Filter = "(isDeleted=TRUE)";
                    s.SearchScope = SearchScope.Subtree;
                    s.Tombstone = true;
                    s.PropertiesToLoad.AddRange(new string[] {
                        "distinguishedName", "name", "lastKnownParent", "whenChanged" });

                    foreach (SearchResult r in s.FindAll())
                    {
                        if (list.Count >= max) break;
                        AdObject o = new AdObject();
                        o.Kind = AdKind.Container;
                        o.Name = GetStr(r, "name");
                        o.DistinguishedName = GetStr(r, "distinguishedName");
                        o.LastKnownParent = GetStr(r, "lastKnownParent");
                        o.Description = "原位置：" + (o.LastKnownParent ?? "未知");
                        o.WhenChanged = GetDate(r, "whenChanged");
                        list.Add(o);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("枚举回收站失败", ex);
            }
            return list;
        }

        /// <summary>
        /// 从回收站还原对象：把墓碑对象移回活动容器（AD 的 ModifyDN 即还原语义）。
        /// 需要回收站权限；生产环境请先在测试域验证。
        /// </summary>
        public void RestoreDeletedObject(string deletedDn, string targetParentDn, string newName)
        {
            if (string.IsNullOrEmpty(deletedDn) || string.IsNullOrEmpty(targetParentDn))
                throw new ArgumentException("对象 DN 与目标容器 DN 不能为空。");
            if (string.IsNullOrWhiteSpace(newName))
                throw new ArgumentException("新名称不能为空。");

            using (DirectoryEntry tombstone = Bind(deletedDn))
            using (DirectoryEntry parent = Bind(targetParentDn))
            {
                tombstone.MoveTo(parent, "CN=" + EscapeRdn(newName.Trim()));
            }
        }

        /// <summary>设置账户到期时间；传 null 表示永不过期</summary>
        public void SetAccountExpires(string dn, DateTime? expires)
        {
            using (DirectoryEntry e = Bind(dn))
            {
                // accountExpires：0 或 long.MaxValue 表示永不过期，否则为 FILETIME(UTC)
                e.Properties["accountExpires"].Value = expires.HasValue
                    ? (object)expires.Value.ToUniversalTime().ToFileTimeUtc()
                    : (object)0L;
                e.CommitChanges();
            }
        }

        /// <summary>列出细粒度密码策略（PSO）；无权限或无配置时返回空列表</summary>
        public List<PsoInfo> GetPsos()
        {
            List<PsoInfo> list = new List<PsoInfo>();
            string container = "CN=Password Settings Container,CN=System," + _rootDn;

            try
            {
                using (DirectorySearcher s = CreateSearcher(container))
                {
                    s.Filter = "(objectClass=msDS-PasswordSettings)";
                    s.SearchScope = SearchScope.OneLevel;
                    s.PropertiesToLoad.AddRange(new string[] {
                        "name", "msDS-PasswordSettingsPrecedence", "msDS-MinimumPasswordLength",
                        "msDS-PasswordComplexityEnabled", "msDS-PasswordHistoryLength",
                        "msDS-MaximumPasswordAge", "msDS-MinimumPasswordAge",
                        "msDS-LockoutThreshold", "msDS-LockoutDuration", "msDS-PSOAppliesTo" });

                    foreach (SearchResult r in s.FindAll())
                    {
                        PsoInfo p = new PsoInfo();
                        p.Name = GetStr(r, "name");
                        p.Precedence = GetInt(r, "msDS-PasswordSettingsPrecedence");
                        p.MinLength = GetInt(r, "msDS-MinimumPasswordLength");
                        p.Complexity = GetInt(r, "msDS-PasswordComplexityEnabled") != 0;
                        p.History = GetInt(r, "msDS-PasswordHistoryLength");
                        p.MaxAgeDays = TimeSpan.FromTicks(-GetLong(r, "msDS-MaximumPasswordAge")).TotalDays;
                        p.MinAgeDays = TimeSpan.FromTicks(-GetLong(r, "msDS-MinimumPasswordAge")).TotalDays;
                        p.LockoutThreshold = GetInt(r, "msDS-LockoutThreshold");
                        p.LockoutMinutes = TimeSpan.FromTicks(-GetLong(r, "msDS-LockoutDuration")).TotalMinutes;
                        p.AppliesTo = DescribeAppliesTo(r);
                        list.Add(p);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("读取 PSO 失败", ex);
            }

            list.Sort(delegate(PsoInfo a, PsoInfo b) { return a.Precedence.CompareTo(b.Precedence); });
            return list;
        }

        private static string DescribeAppliesTo(SearchResult r)
        {
            ResultPropertyValueCollection col = r.Properties["msDS-PSOAppliesTo"];
            if (col == null || col.Count == 0) return "（未指定，仅显式应用的用户/组）";
            List<string> names = new List<string>();
            for (int i = 0; i < col.Count; i++)
            {
                string dn = Convert.ToString(col[i]);
                string n = ExtractRdnValue(dn);
                names.Add(string.IsNullOrEmpty(n) ? dn : n);
            }
            return string.Join("；", names.ToArray());
        }

        /// <summary>递归删除对象及其全部子对象（仅用于明确要删整棵子树的场景）</summary>
        public void DeleteTree(string dn)
        {
            using (DirectoryEntry e = Bind(dn))
            {
                e.DeleteTree();
            }
        }

        /// <summary>新建组</summary>
        public void CreateGroup(string ouDn, string name, string sam, string description)
        {
            using (DirectoryEntry ou = Bind(ouDn))
            {
                using (DirectoryEntry g = ou.Children.Add("CN=" + EscapeRdn(name), "group"))
                {
                    g.Properties["sAMAccountName"].Value = sam;
                    // 0x80000000 = 安全组，0x1 = 全局作用域
                    g.Properties["groupType"].Value = unchecked((int)0x80000001L);
                    if (!string.IsNullOrEmpty(description)) g.Properties["description"].Value = description;
                    g.CommitChanges();
                }
            }
        }

        /// <summary>添加成员（支持用户/组/计算机）</summary>
        public void AddMember(string groupDn, string memberDn)
        {
            using (DirectoryEntry g = Bind(groupDn))
            {
                using (DirectoryEntry m = Bind(memberDn))
                {
                    g.Invoke("Add", new object[] { m.Path });
                    g.CommitChanges();
                }
            }
        }

        public void RemoveMember(string groupDn, string memberDn)
        {
            using (DirectoryEntry g = Bind(groupDn))
            {
                using (DirectoryEntry m = Bind(memberDn))
                {
                    g.Invoke("Remove", new object[] { m.Path });
                    g.CommitChanges();
                }
            }
        }

        /// <summary>直接成员</summary>
        public List<AdObject> GetMembers(string groupDn)
        {
            List<AdObject> list = new List<AdObject>();
            using (DirectoryEntry g = Bind(groupDn))
            {
                g.RefreshCache(new string[] { "member" });
                PropertyValueCollection col = g.Properties["member"];
                for (int i = 0; i < col.Count; i++)
                {
                    string dn = Convert.ToString(col[i]);
                    AdObject o = GetByDn(dn);
                    if (o != null) list.Add(o);
                    else
                    {
                        AdObject x = new AdObject();
                        x.DistinguishedName = dn;
                        x.Name = dn;
                        x.Kind = AdKind.Container;
                        list.Add(x);
                    }
                }
            }
            list.Sort(delegate(AdObject a, AdObject b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return list;
        }

        /// <summary>递归成员数</summary>
        public int CountMembersRecursive(string groupDn)
        {
            int count = 0;
            Queue<string> queue = new Queue<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            queue.Enqueue(groupDn);
            seen.Add(groupDn);

            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                try
                {
                    using (DirectoryEntry g = Bind(current))
                    {
                        g.RefreshCache(new string[] { "member", "objectClass" });
                        PropertyValueCollection col = g.Properties["member"];
                        for (int i = 0; i < col.Count; i++)
                        {
                            string dn = Convert.ToString(col[i]);
                            if (!seen.Add(dn)) continue;
                            count++;
                            queue.Enqueue(dn);
                        }
                    }
                }
                catch (Exception ex)
                {
                    ADConsole.Services.AppLog.Write("统计嵌套组成员失败", ex);
                }
            }
            return count;
        }

        /// <summary>对象所属的组（直接）</summary>
        public List<AdObject> GetMemberOf(string dn)
        {
            List<AdObject> list = new List<AdObject>();
            using (DirectoryEntry e = Bind(dn))
            {
                e.RefreshCache(new string[] { "memberOf" });
                PropertyValueCollection col = e.Properties["memberOf"];
                for (int i = 0; i < col.Count; i++)
                {
                    string gdn = Convert.ToString(col[i]);
                    if (string.IsNullOrEmpty(gdn)) continue;

                    // memberOf 只包含组，直接从 DN 解析名称，避免逐个组再查一次（N+1）
                    AdObject g = new AdObject();
                    g.Kind = AdKind.Group;
                    g.DistinguishedName = gdn;
                    g.Name = ExtractRdnValue(gdn);
                    if (string.IsNullOrEmpty(g.Name)) g.Name = gdn;
                    list.Add(g);
                }
            }
            list.Sort(delegate(AdObject a, AdObject b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return list;
        }

        /// <summary>按登录名查找用户真实 DN（用户可能不在 CN=Users 容器里）</summary>
        public string FindUserDn(string sam)
        {
            if (string.IsNullOrEmpty(sam)) return null;
            try
            {
                using (DirectorySearcher s = CreateSearcher(_rootDn))
                {
                    s.Filter = "(&(objectCategory=person)(objectClass=user)(sAMAccountName=" +
                        EscapeLdap(sam) + "))";
                    s.SearchScope = SearchScope.Subtree;
                    s.SizeLimit = 1;
                    s.PropertiesToLoad.Clear();
                    s.PropertiesToLoad.Add("distinguishedName");
                    SearchResult r = s.FindOne();
                    if (r != null && r.Properties["distinguishedName"].Count > 0)
                    {
                        return Convert.ToString(r.Properties["distinguishedName"][0]);
                    }
                }
            }
            catch (Exception ex)
            {
                ADConsole.Services.AppLog.Write("按登录名查找用户失败", ex);
                }
            return null;
        }

        /// <summary>按 sAMAccountName 查找组（如 Domain Admins，名称不随系统语言变化）</summary>
        public string FindGroupDnBySam(string sam)
        {
            if (string.IsNullOrEmpty(sam)) return null;
            try
            {
                using (DirectorySearcher s = CreateSearcher(_rootDn))
                {
                    s.Filter = "(&(objectCategory=group)(sAMAccountName=" + EscapeLdap(sam) + "))";
                    s.SearchScope = SearchScope.Subtree;
                    s.SizeLimit = 1;
                    s.PropertiesToLoad.Clear();
                    s.PropertiesToLoad.Add("distinguishedName");
                    SearchResult r = s.FindOne();
                    if (r != null && r.Properties["distinguishedName"].Count > 0)
                    {
                        return Convert.ToString(r.Properties["distinguishedName"][0]);
                    }
                }
            }
            catch (Exception ex)
            {
                ADConsole.Services.AppLog.Write("按名称查找组失败", ex);
                }
            return null;
        }

        /// <summary>对象是否直接属于某个组</summary>
        public bool IsInGroup(string objectDn, string groupDn)
        {
            if (string.IsNullOrEmpty(objectDn) || string.IsNullOrEmpty(groupDn)) return false;
            try
            {
                using (DirectoryEntry e = Bind(objectDn))
                {
                    e.RefreshCache(new string[] { "memberOf" });
                    foreach (object v in e.Properties["memberOf"])
                    {
                        if (string.Equals(Convert.ToString(v), groupDn, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }
            catch (Exception ex)
            {
                ADConsole.Services.AppLog.Write("判断组成员关系失败", ex);
                }
            return false;
        }

        /// <summary>
        /// 统计已启用的 Domain Admins 成员数（含组等无法判断的对象，保守计入）。
        /// 查不到时返回 -1，由调用方决定是否阻断。
        /// </summary>
        public int CountEnabledDomainAdmins()
        {
            string groupDn = FindGroupDnBySam("Domain Admins");
            if (string.IsNullOrEmpty(groupDn)) return -1;

            int count = 0;
            using (DirectoryEntry g = Bind(groupDn))
            {
                g.RefreshCache(new string[] { "member" });
                foreach (object m in g.Properties["member"])
                {
                    string dn = Convert.ToString(m);
                    if (string.IsNullOrEmpty(dn)) continue;
                    try
                    {
                        using (DirectoryEntry e = Bind(dn))
                        {
                            object uac = e.Properties["userAccountControl"].Value;
                            // 组没有 userAccountControl，保守计入
                            if (uac == null) { count++; continue; }
                            if ((Convert.ToInt32(uac) & 0x2) == 0) count++; // 已启用
                        }
                    }
                    catch
                    {
                        count++; // 读不到时保守计入，避免误判“只剩一个”
                    }
                }
            }
            return count;
        }

        /// <summary>按 DN 取单个对象（属性面板 / 成员解析用）</summary>
        public AdObject GetByDn(string dn)
        {
            if (string.IsNullOrEmpty(dn)) return null;
            try
            {
                using (DirectoryEntry e = Bind(dn))
                {
                    e.RefreshCache(new string[] { "objectClass", "objectCategory", "name", "cn", "description" });
                    object cls = e.Properties["objectClass"].Value;
                    PropertyValueCollection oc = e.Properties["objectClass"];
                    string cat = Convert.ToString(e.Properties["objectCategory"].Value);

                    AdKind kind;
                    if (oc.Contains("computer")) kind = AdKind.Computer;
                    else if (oc.Contains("group")) kind = AdKind.Group;
                    else if (oc.Contains("user")) kind = AdKind.User;
                    else if (oc.Contains("organizationalUnit")) kind = AdKind.OrganizationalUnit;
                    else if (oc.Contains("domainDNS")) kind = AdKind.Domain;
                    else kind = AdKind.Container;

                    AdObject o = new AdObject();
                    o.Kind = kind;
                    o.DistinguishedName = dn;
                    o.Name = Convert.ToString(e.Properties["name"].Value);
                    if (string.IsNullOrEmpty(o.Name)) o.Name = Convert.ToString(e.Properties["cn"].Value);
                    if (string.IsNullOrEmpty(o.Name)) o.Name = dn;
                    o.Description = Convert.ToString(e.Properties["description"].Value);

                    if (kind == AdKind.User || kind == AdKind.Computer)
                    {
                        e.RefreshCache(new string[] { "sAMAccountName", "userAccountControl", "displayName",
                            "mail", "department", "title", "telephoneNumber", "physicalDeliveryOfficeName",
                            "userPrincipalName", "pwdLastSet", "lockoutTime", "lastLogonTimestamp" });
                        o.SamAccountName = Convert.ToString(e.Properties["sAMAccountName"].Value);
                        o.DisplayName = Convert.ToString(e.Properties["displayName"].Value);
                        o.Email = Convert.ToString(e.Properties["mail"].Value);
                        o.Department = Convert.ToString(e.Properties["department"].Value);
                        o.Title = Convert.ToString(e.Properties["title"].Value);
                        o.Phone = Convert.ToString(e.Properties["telephoneNumber"].Value);
                        o.Office = Convert.ToString(e.Properties["physicalDeliveryOfficeName"].Value);
                        o.UserPrincipalName = Convert.ToString(e.Properties["userPrincipalName"].Value);
                        if (e.Properties["dNSHostName"].Count > 0)
                            o.DnsHostName = Convert.ToString(e.Properties["dNSHostName"].Value);

                        object uv = e.Properties["userAccountControl"].Value;
                        int uac = uv == null ? 0 : Convert.ToInt32(uv);
                        o.Enabled = (uac & 0x2) == 0;
                        o.PasswordNeverExpires = (uac & 0x10000) != 0;

                        object pl = e.Properties["pwdLastSet"].Value;
                        if (pl != null)
                        {
                            long ft = Convert.ToInt64(pl);
                            o.PasswordLastSet = ft > 0 ? (DateTime?)DateTime.FromFileTimeUtc(ft).ToLocalTime() : null;
                        }
                        object ll = e.Properties["lastLogonTimestamp"].Value;
                        if (ll != null)
                        {
                            long ft = Convert.ToInt64(ll);
                            o.LastLogonApprox = ft > 0 ? (DateTime?)DateTime.FromFileTimeUtc(ft).ToLocalTime() : null;
                        }
                    }
                    else if (kind == AdKind.Group)
                    {
                        e.RefreshCache(new string[] { "sAMAccountName", "groupType" });
                        o.SamAccountName = Convert.ToString(e.Properties["sAMAccountName"].Value);
                        object gv = e.Properties["groupType"].Value;
                        long gt = gv == null ? 0 : Convert.ToInt64(gv);
                        o.GroupScope = DescribeGroupScope(gt);
                        o.GroupCategory = DescribeGroupCategory(gt);
                    }
                    return o;
                }
            }
            catch
            {
                return null;
            }
        }

        // ---------------- 域信息 ----------------

        /// <summary>域概览（对象计数）：一次 OR 查询代替四次全子树扫描</summary>
        public Dictionary<string, int> GetOverview()
        {
            Dictionary<string, int> d = new Dictionary<string, int>();
            int users = 0, groups = 0, computers = 0, ous = 0;

            using (DirectorySearcher s = CreateSearcher(_rootDn))
            {
                // 各分支互斥，按 objectCategory 即可准确归类
                s.Filter = "(|(&(objectCategory=person)(objectClass=user)(!(objectClass=computer)))" +
                           "(objectCategory=group)(objectCategory=computer)(objectCategory=organizationalUnit))";
                s.SearchScope = SearchScope.Subtree;
                s.PropertiesToLoad.Add("objectCategory");

                foreach (SearchResult r in s.FindAll())
                {
                    string cat = GetStr(r, "objectCategory");
                    if (cat.IndexOf("CN=Person,", StringComparison.OrdinalIgnoreCase) >= 0) users++;
                    else if (cat.IndexOf("CN=Group,", StringComparison.OrdinalIgnoreCase) >= 0) groups++;
                    else if (cat.IndexOf("CN=Computer,", StringComparison.OrdinalIgnoreCase) >= 0) computers++;
                    else if (cat.IndexOf("CN=Organizational-Unit,", StringComparison.OrdinalIgnoreCase) >= 0) ous++;
                }
            }

            d["用户"] = users;
            d["组"] = groups;
            d["计算机"] = computers;
            d["OU"] = ous;
            return d;
        }

        /// <summary>域密码与锁定策略</summary>
        public List<InfoRow> GetDomainPolicy()
        {
            List<InfoRow> rows = new List<InfoRow>();

            // 用 Base 级搜索读取域根对象的策略属性。
            // 不再用 DirectoryEntry 的缓存刷新接口：只要请求的属性名不在架构里
            // （例如密码历史数、功能级别写错名字），ADSI 会整体失败并报「该目录服务不可用」。
            using (DirectorySearcher s = CreateSearcher(_rootDn))
            {
                s.Filter = "(objectClass=*)";
                s.SearchScope = SearchScope.Base;
                s.PropertiesToLoad.AddRange(new string[] {
                    "maxPwdAge", "minPwdAge", "minPwdLength", "pwdHistoryLength",
                    "lockoutThreshold", "lockoutDuration", "lockOutObservationWindow",
                    "msDS-Behavior-Version", "domainFunctionality", "forestFunctionality" });

                SearchResult r = s.FindOne();
                if (r == null)
                {
                    rows.Add(new InfoRow { Key = "提示", Value = "未能读取域根对象，当前账户可能缺少读取权限。" });
                    return rows;
                }

                rows.Add(new InfoRow { Key = "域", Value = _domainDns, IsSection = false });
                rows.Add(new InfoRow { Key = "域根 DN", Value = _rootDn, IsSection = false });
                rows.Add(new InfoRow { Key = "PDC / 首选域控", Value = _pdcHost, IsSection = false });

                long maxAge = GetResultLong(r, "maxPwdAge");
                rows.Add(new InfoRow
                {
                    Key = "密码最长使用期限",
                    Value = maxAge == 0 ? "永不过期" : (TimeSpan.FromTicks(-maxAge).Days + " 天"),
                    IsSection = false
                });

                rows.Add(new InfoRow
                {
                    Key = "密码最短使用期限",
                    Value = TimeSpan.FromTicks(-GetResultLong(r, "minPwdAge")).Days + " 天",
                    IsSection = false
                });

                rows.Add(new InfoRow { Key = "密码最小长度", Value = GetResultInt(r, "minPwdLength") + " 位", IsSection = false });
                rows.Add(new InfoRow { Key = "密码历史记录数", Value = GetResultInt(r, "pwdHistoryLength") + " 个", IsSection = false });

                int threshold = GetResultInt(r, "lockoutThreshold");
                rows.Add(new InfoRow { Key = "账户锁定阈值", Value = threshold == 0 ? "不锁定" : (threshold + " 次"), IsSection = false });
                if (threshold > 0)
                {
                    rows.Add(new InfoRow
                    {
                        Key = "账户锁定时长",
                        Value = TimeSpan.FromTicks(-GetResultLong(r, "lockoutDuration")).Minutes + " 分钟",
                        IsSection = false
                    });
                    rows.Add(new InfoRow
                    {
                        Key = "锁定观察窗口",
                        Value = TimeSpan.FromTicks(-GetResultLong(r, "lockOutObservationWindow")).Minutes + " 分钟",
                        IsSection = false
                    });
                }

                int behavior = GetResultInt(r, "msDS-Behavior-Version");
                rows.Add(new InfoRow
                {
                    Key = "域功能级别",
                    Value = FunctionalLevelName(behavior),
                    IsSection = false
                });
                int forestFn = GetResultInt(r, "forestFunctionality");
                if (forestFn > 0)
                {
                    rows.Add(new InfoRow
                    {
                        Key = "林功能级别",
                        Value = FunctionalLevelName(forestFn),
                        IsSection = false
                    });
                }
            }
            return rows;
        }

        private static string FunctionalLevelName(int level)
        {
            switch (level)
            {
                case 0: return "Windows 2000 本机模式";
                case 1: return "Windows Server 2003 混合模式";
                case 2: return "Windows Server 2003";
                case 3: return "Windows Server 2008";
                case 4: return "Windows Server 2008 R2";
                case 5: return "Windows Server 2012";
                case 6: return "Windows Server 2012 R2";
                case 7: return "Windows Server 2016 及以上";
                default: return level.ToString();
            }
        }

        private static long GetResultLong(SearchResult r, string prop)
        {
            if (r == null) return 0;
            ResultPropertyValueCollection c = r.Properties[prop];
            if (c == null || c.Count == 0) return 0;
            try { return Convert.ToInt64(c[0]); }
            catch { return 0; }
        }

        private static int GetResultInt(SearchResult r, string prop)
        {
            if (r == null) return 0;
            ResultPropertyValueCollection c = r.Properties[prop];
            if (c == null || c.Count == 0) return 0;
            try { return Convert.ToInt32(c[0]); }
            catch { return 0; }
        }

        /// <summary>枚举域控</summary>
        public List<AdObject> GetDomainControllers()
        {
            List<AdObject> list = new List<AdObject>();
            using (DirectorySearcher s = CreateSearcher("CN=Domain Controllers," + _rootDn))
            {
                s.Filter = "(objectCategory=computer)";
                s.SearchScope = SearchScope.OneLevel;
                s.PropertiesToLoad.AddRange(new string[] {
                    "name","dNSHostName","operatingSystem","operatingSystemVersion","distinguishedName","userAccountControl" });

                foreach (SearchResult r in s.FindAll())
                {
                    AdObject o = new AdObject();
                    o.Kind = AdKind.Computer;
                    o.DistinguishedName = GetStr(r, "distinguishedName");
                    o.Name = GetStr(r, "name");
                    o.DnsHostName = GetStr(r, "dNSHostName");
                    o.OperatingSystem = GetStr(r, "operatingSystem");
                    o.SamAccountName = GetStr(r, "name");
                    list.Add(o);
                }
            }
            return list;
        }

        /// <summary>枚举全局编目服务器</summary>
        public List<string> GetGlobalCatalogs()
        {
            List<string> gcs = new List<string>();
            string configDn = _forestDn;
            string filter = "(&(objectClass=nTDSDSA)(options:1.2.840.113556.1.4.803:=1))";

            try
            {
                using (DirectorySearcher s = CreateSearcher(configDn))
                {
                    s.Filter = filter;
                    s.SearchScope = SearchScope.Subtree;
                    s.PropertiesToLoad.AddRange(new string[] { "distinguishedName" });

                    foreach (SearchResult r in s.FindAll())
                    {
                        string ntdsDn = GetStr(r, "distinguishedName");
                        // CN=NTDS Settings,CN=xxx,CN=Servers,CN=Site,...
                        string parent = RemoveFirstRdn(ntdsDn);   // CN=xxx,...
                        string serverDn = parent;
                        string name = ExtractRdnValue(serverDn);
                        if (!string.IsNullOrEmpty(name)) gcs.Add(name);
                    }
                }
                return gcs;
            }
            catch
            {
                // 部分环境禁止读取 Configuration 分区（或目标 DC 未持有该分区）。
                // 仅在这种情况下退回本机域发现；域不匹配时不猜，直接返回空。
                try
                {
                    Domain domain = Domain.GetCurrentDomain();
                    if (string.Equals(domain.Name, _domainDns, StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (DomainController dc in domain.DomainControllers)
                        {
                            if (dc.IsGlobalCatalog()) gcs.Add(dc.Name);
                        }
                    }
                }
                catch (Exception ex)
                {
                    ADConsole.Services.AppLog.Write("枚举全局编目失败", ex);
                    }
                return gcs;
            }
        }

        private static string ExtractRdnValue(string dn)
        {
            if (string.IsNullOrEmpty(dn)) return null;
            int i = dn.IndexOf('=');
            if (i < 0) return dn;
            string v = dn.Substring(i + 1);
            int comma = -1;
            bool esc = false;
            for (int k = 0; k < v.Length; k++)
            {
                if (esc) { esc = false; continue; }
                if (v[k] == '\\') { esc = true; continue; }
                if (v[k] == ',') { comma = k; break; }
            }
            if (comma >= 0) v = v.Substring(0, comma);
            return v;
        }

        /// <summary>五个 FSMO 角色的持有者</summary>
        public List<InfoRow> GetFsmoRoles()
        {
            List<InfoRow> rows = new List<InfoRow>();
            rows.Add(new InfoRow
            {
                Key = "架构主机 (Schema Master)",
                Value = OwnerOf("CN=Schema," + _forestDn)
            });
            rows.Add(new InfoRow
            {
                Key = "域命名主机 (Domain Naming Master)",
                Value = OwnerOf(_forestDn)
            });
            rows.Add(new InfoRow
            {
                Key = "PDC 模拟器 (PDC Emulator)",
                Value = OwnerOf(_rootDn)
            });
            rows.Add(new InfoRow
            {
                Key = "RID 主机 (RID Master)",
                Value = OwnerOf("CN=RID Manager$,CN=System," + _rootDn)
            });
            rows.Add(new InfoRow
            {
                Key = "基础结构主机 (Infrastructure Master)",
                Value = OwnerOf("CN=Infrastructure," + _rootDn)
            });
            return rows;
        }

        private string OwnerOf(string dn)
        {
            try
            {
                using (DirectoryEntry e = Bind(dn))
                {
                    e.RefreshCache(new string[] { "fSMORoleOwner" });
                    object v = e.Properties["fSMORoleOwner"].Value;
                    if (v == null) return "未获取到";
                    string ownerDn = Convert.ToString(v);
                    // CN=NTDS Settings,CN=<DC>,OU=Domain Controllers,...
                    string dcDn = RemoveFirstRdn(ownerDn);
                    string host = ExtractRdnValue(dcDn);
                    return string.IsNullOrEmpty(host) ? ownerDn : host;
                }
            }
            catch (Exception ex)
            {
                return "查询失败：" + ex.Message;
            }
        }

        // ---------------- 密码到期 ----------------

        /// <summary>查询密码即将到期的账号</summary>
        public List<PasswordExpiryRow> GetPasswordExpiry(int daysAhead, bool includeExpired, bool includeNeverExpires)
        {
            List<PasswordExpiryRow> rows = new List<PasswordExpiryRow>();

            using (DirectorySearcher s = CreateSearcher(_rootDn))
            {
                s.Filter = "(&(objectCategory=person)(objectClass=user)(!(objectClass=computer)))";
                s.SearchScope = SearchScope.Subtree;
                s.PropertiesToLoad.AddRange(new string[] {
                    "name","displayName","sAMAccountName","pwdLastSet","userAccountControl",
                    "msDS-UserPasswordExpiryTimeComputed","distinguishedName" });

                foreach (SearchResult r in s.FindAll())
                {
                    string name = GetStr(r, "name");
                    string sam = GetStr(r, "sAMAccountName");
                    int uac = GetInt(r, "userAccountControl");
                    bool neverExpires = (uac & 0x10000) != 0;
                    bool enabled = (uac & 0x2) == 0;

                    long pwdSet = GetLong(r, "pwdLastSet");
                    long computed = GetLong(r, "msDS-UserPasswordExpiryTimeComputed");

                    PasswordExpiryRow row = new PasswordExpiryRow();
                    row.Name = GetStr(r, "displayName");
                    if (string.IsNullOrEmpty(row.Name)) row.Name = name;
                    row.SamAccountName = sam;
                    row.OuDn = GetStr(r, "distinguishedName");
                    // 显示完整 DN：去掉第一段会把 OU 自己的名字一起丢掉
                    row.OuDisplay = row.OuDn;
                    row.PasswordLastSet = pwdSet > 0 && pwdSet != long.MaxValue
                        ? (DateTime?)DateTime.FromFileTimeUtc(pwdSet).ToLocalTime() : null;

                    if (pwdSet == 0)
                    {
                        row.Status = "从未设置密码";
                        row.ExpireDate = null;
                        row.DaysLeft = null;
                    }
                    else if (neverExpires || computed == 0 || computed == long.MaxValue)
                    {
                        if (!includeNeverExpires) continue;
                        row.Status = "永不过期";
                        row.ExpireDate = null;
                        row.DaysLeft = null;
                    }
                    else
                    {
                        row.ExpireDate = DateTime.FromFileTimeUtc(computed).ToLocalTime();
                        int days = (int)Math.Floor((row.ExpireDate.Value - DateTime.Now).TotalDays);
                        row.DaysLeft = days;

                        if (!enabled)
                        {
                            row.Status = "已禁用";
                        }
                        else if (days < 0)
                        {
                            row.Status = "已过期";
                            if (!includeExpired) continue;
                        }
                        else if (days <= daysAhead)
                        {
                            row.Status = "即将到期";
                        }
                        else
                        {
                            continue;
                        }
                    }

                    // 从未设置密码的账号也要能被筛出来
                    if (row.DaysLeft.HasValue && row.DaysLeft.Value > daysAhead && row.Status != "已禁用")
                        continue;

                    rows.Add(row);
                }
            }

            rows.Sort(delegate(PasswordExpiryRow a, PasswordExpiryRow b)
            {
                int? x = a.DaysLeft;
                int? y = b.DaysLeft;
                if (!x.HasValue && !y.HasValue) return 0;
                if (!x.HasValue) return -1;
                if (!y.HasValue) return 1;
                return x.Value.CompareTo(y.Value);
            });
            return rows;
        }

        /// <summary>密码到期计算函数（便于测试）</summary>
        public static PasswordExpiryRow ComputeExpiry(string name, string sam, string ouDn,
            DateTime? pwdLastSet, DateTime? computedExpire, bool neverExpires, bool enabled)
        {
            PasswordExpiryRow row = new PasswordExpiryRow();
            row.Name = name;
            row.SamAccountName = sam;
            row.OuDn = ouDn;
            row.OuDisplay = ouDn;
            row.PasswordLastSet = pwdLastSet;

            if (!pwdLastSet.HasValue)
            {
                row.Status = "从未设置密码";
                return row;
            }
            if (neverExpires || !computedExpire.HasValue)
            {
                row.Status = "永不过期";
                return row;
            }

            row.ExpireDate = computedExpire;
            row.DaysLeft = (int)Math.Floor((computedExpire.Value - DateTime.Now).TotalDays);
            if (!enabled) row.Status = "已禁用";
            else if (row.DaysLeft.Value < 0) row.Status = "已过期";
            else if (row.DaysLeft.Value == 0) row.Status = "今日到期";
            else row.Status = "即将到期";
            return row;
        }

        // ---------------- 登录历史 ----------------

        /// <summary>
        /// 逐台域控汇总 lastLogon。
        /// lastLogon 不复制，必须每台查才能得到精确值。
        /// </summary>
        public void FillExactLastLogon(List<AdObject> users, Action<string> progress)
        {
            List<string> servers = GetDcHosts();
            foreach (AdObject u in users)
            {
                if (progress != null) progress(u.Name);

                DateTime? best = null;
                string bestServer = null;
                foreach (string dc in servers)
                {
                    try
                    {
                        DateTime? v = ReadLastLogonOn(dc, u.DistinguishedName);
                        if (v.HasValue && (!best.HasValue || v.Value > best.Value))
                        {
                            best = v;
                            bestServer = dc;
                        }
                    }
                    catch (Exception ex)
                    {
                        ADConsole.Services.AppLog.Write("枚举域控失败", ex);
                    }
                }
                u.LastLogonExact = best;
                u.LastLogonServer = bestServer;
            }
        }

        private List<string> GetDcHosts()
        {
            List<string> hosts = new List<string>();
            List<AdObject> dcs = GetDomainControllers();
            foreach (AdObject d in dcs)
            {
                if (!string.IsNullOrEmpty(d.DnsHostName)) hosts.Add(d.DnsHostName);
            }
            if (hosts.Count == 0 && !string.IsNullOrEmpty(_pdcHost)) hosts.Add(_pdcHost);
            return hosts;
        }

        private DateTime? ReadLastLogonOn(string dc, string userDn)
        {
            string host = ResolveLdapHost(dc);
            using (DirectoryEntry e = new DirectoryEntry(
                "LDAP://" + host + "/" + userDn, _authUser, _password, AuthenticationTypes.Secure))
            {
                e.RefreshCache(new string[] { "lastLogon" });
                object v = e.Properties["lastLogon"].Value;
                if (v == null) return null;
                long ft = Convert.ToInt64(v);
                return FileTimeOrNull(ft);
            }
        }

        /// <summary>登录类型中文名</summary>
        public static string DescribeLogonType(int type)
        {
            switch (type)
            {
                case 2: return "交互式";
                case 3: return "网络";
                case 4: return "批处理";
                case 5: return "服务";
                case 7: return "解锁";
                case 8: return "网络明文";
                case 9: return "新凭据";
                case 10: return "远程交互 (RDP)";
                case 11: return "缓存凭据";
                default: return "类型" + type;
            }
        }

        /// <summary>
        /// 查询域控安全日志中的 4624 登录事件。
        /// 需要域管理员或 Event Log Readers 权限，无权限时抛异常由调用方降级处理。
        /// </summary>
        public List<LoginEventRow> GetLogonEvents(int days, string accountFilter, Action<string> progress)
        {
            List<LoginEventRow> rows = new List<LoginEventRow>();
            List<string> servers = GetDcHosts();

            foreach (string dc in servers)
            {
                if (progress != null) progress(dc);
                try
                {
                    string q = "*[System[(EventID=4624) and TimeCreated[timediff(@SystemTime) <= " +
                               (int)TimeSpan.FromDays(days).TotalMilliseconds + "]]]";

                    // 用应用内登录的域账户凭据读取安全日志
                    string logonUser = _authUser;
                    int slash = logonUser.IndexOf('\\');
                    if (slash >= 0) logonUser = logonUser.Substring(slash + 1);

                    SecureString securePwd = new SecureString();
                    foreach (char ch in (_password ?? string.Empty)) securePwd.AppendChar(ch);
                    securePwd.MakeReadOnly();

                    EventLogSession session = new EventLogSession(
                        dc, _domainDns, logonUser, securePwd, SessionAuthentication.Default);

                    EventLogQuery query = new EventLogQuery("Security", PathType.LogName, q);
                    query.Session = session;

                    using (EventLogReader reader = new EventLogReader(query))
                    {
                        EventRecord rec;
                        int scanned = 0;
                        while ((rec = reader.ReadEvent()) != null)
                        {
                            using (rec)
                            {
                                if (++scanned > 20000) break;   // 上限保护

                                string acct = GetEventProp(rec, 5);
                                string domain = GetEventProp(rec, 6);
                                string typeText = GetEventProp(rec, 7);
                                string ip = GetEventProp(rec, 16);
                                if (string.IsNullOrEmpty(ip)) ip = GetEventProp(rec, 17);

                                if (!string.IsNullOrEmpty(acct))
                                {
                                    string full = string.IsNullOrEmpty(domain) ? acct : (domain + "\\" + acct);
                                    if (!string.IsNullOrEmpty(accountFilter) &&
                                        full.IndexOf(accountFilter, StringComparison.OrdinalIgnoreCase) < 0)
                                    {
                                        continue;
                                    }

                                    LoginEventRow row = new LoginEventRow();
                                    row.Time = rec.TimeCreated ?? DateTime.MinValue;
                                    row.Account = full;
                                    row.IpAddress = string.IsNullOrEmpty(ip) ? "—" : ip;
                                    row.DomainController = dc;

                                    int lt;
                                    if (int.TryParse(typeText, out lt)) row.LogonType = DescribeLogonType(lt);
                                    else row.LogonType = typeText;

                                    rows.Add(row);
                                }
                            }
                        }
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    throw;
                }
                catch (EventLogException ex)
                {
                    // 远程拒绝访问也以 EventLogException 形式出现
                    if (ex.Message.Contains("拒绝") || ex.Message.Contains("Access") ||
                        ex.Message.Contains("权限") || ex.Message.Contains("denied"))
                    {
                        UnauthorizedAccessException ua = new UnauthorizedAccessException(
                            "当前账户无权读取域控（" + dc + "）的安全日志。需要域管理员或 Event Log Readers 权限。", ex);
                        throw ua;
                    }
                    throw;
                }
            }

            rows.Sort(delegate(LoginEventRow a, LoginEventRow b) { return b.Time.CompareTo(a.Time); });
            return rows;
        }

        private static string GetEventProp(EventRecord rec, int index)
        {
            try
            {
                if (rec.Properties == null || index >= rec.Properties.Count) return null;
                object v = rec.Properties[index].Value;
                return v == null ? null : v.ToString();
            }
            catch
            {
                return null;
            }
        }

        // ---------------- 常用校验 ----------------

        public bool SamExists(string sam)
        {
            using (DirectorySearcher s = CreateSearcher(_rootDn))
            {
                s.Filter = "(sAMAccountName=" + EscapeLdap(sam) + ")";
                s.SearchScope = SearchScope.Subtree;
                s.PropertiesToLoad.Add("distinguishedName");
                return s.FindOne() != null;
            }
        }

        /// <summary>sAMAccountName 合法性（AD 允许的最大长度 20，且不得含以下字符）</summary>
        public static string ValidateSam(string sam)
        {
            if (string.IsNullOrEmpty(sam)) return "登录名不能为空";
            if (sam.Length > 20) return "登录名长度不能超过 20 个字符";
            if (Regex.IsMatch(sam, @"[\\""/\[\]:;|=,+*?<>@]"))
                return "登录名含非法字符";
            if (sam.IndexOf(' ') >= 0) return "登录名不能包含空格";
            if (sam.StartsWith(".")) return "登录名不能以点开头";
            if (sam.EndsWith(".")) return "登录名不能以点结尾";
            return null;
        }

        public static string ValidatePassword(string pwd)
        {
            if (string.IsNullOrEmpty(pwd)) return "密码不能为空";
            if (pwd.Length < 8) return "密码长度不能少于 8 位";
            return null;
        }
    }
}
