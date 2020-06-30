using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.DirectoryServices.AccountManagement;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ADConsole.Services
{
    /// <summary>
    /// 账户权限判定：
    ///   1) 校验凭据是否有效
    ///   2) 判断账户是否属于高权限组（按 RID 判断，与界面语言无关）
    ///   3) 判断账户对某个 OU 是否具有委派写权限（读取对象 ACL）
    /// </summary>
    public static class PermissionService
    {
        /// <summary>
        /// 判断 SID 是否属于真正的全权管理员组。
        /// 只认 Domain Admins(-512) 与 Enterprise Admins(-519)：
        /// 架构管理员(-518) 不管理用户对象，账户操作员(-548) 管不了管理员，
        /// BUILTIN\Administrators(-544) 在成员机上只是本机管理员。
        /// 其余账户一律按目标对象的 ACL 实际判断。
        /// </summary>
        public static bool IsHighPrivilegeSid(string sid)
        {
            if (string.IsNullOrEmpty(sid)) return false;
            return sid.EndsWith("-512", StringComparison.OrdinalIgnoreCase) ||
                   sid.EndsWith("-519", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>校验域账号密码是否有效</summary>
        public static bool ValidateCredential(string domain, string user, string password)
        {
            if (string.IsNullOrEmpty(domain) || string.IsNullOrEmpty(user) ||
                string.IsNullOrEmpty(password))
            {
                return false;
            }

            try
            {
                // 直连用户填写的服务器（先解析成 IPv4）。
                // 不用 PrincipalContext(ContextType.Domain, ...)：
                // 它会触发 DC 自动发现，输入 PDC 主机名时可能卡 20 秒以上。
                string host = AdService.ResolveLdapHost(domain);
                using (DirectoryEntry entry = new DirectoryEntry(
                    "LDAP://" + host + "/RootDSE", user, password, AuthenticationTypes.Secure))
                {
                    entry.RefreshCache(new string[] { "defaultNamingContext" });
                    return !string.IsNullOrEmpty(
                        Convert.ToString(entry.Properties["defaultNamingContext"].Value));
                }
            }
            catch
            {
                // 纯 NetBIOS 域名（不含点、无法直接 DNS 解析）时，才退回 .NET 域发现
                if (domain.IndexOf('.') < 0)
                {
                    try
                    {
                        using (PrincipalContext ctx = new PrincipalContext(ContextType.Domain, domain))
                        {
                            return ctx.ValidateCredentials(user, password, ContextOptions.Negotiate);
                        }
                    }
                    catch (Exception ex)
                    {
                        ADConsole.Services.AppLog.Write("凭据校验回退失败", ex);
                    }
                }
                return false;
            }
        }

        /// <summary>查询当前账户对指定 OU 的写权限</summary>
        public static PermissionLevel GetLevel(string domainDn, string userDn)
        {
            return GetLevel(domainDn, GetTokenGroupSids(userDn), null, null, null);
        }

        /// <summary>查询写权限（tokenGroups 已取好时用这个重载，避免重复查询）</summary>
        public static PermissionLevel GetLevel(string domainDn, HashSet<string> tokenSids)
        {
            return GetLevel(domainDn, tokenSids, null, null, null);
        }

        /// <summary>
        /// 判断账户对某个 DN（OU/对象）的有效权限等级。
        /// 直接读取该对象自身的 DACL（AD 已把父级继承 ACE 合并进来），
        /// 因此委派在子 OU 上的权限也能被正确识别。
        /// </summary>
        public static PermissionLevel GetLevel(string targetDn, HashSet<string> tokenSids,
            string server, string userName, string password)
        {
            try
            {
                if (tokenSids == null || tokenSids.Count == 0)
                {
                    return PermissionLevel.ReadOnly;
                }

                // 是否命中真正的高权限组
                foreach (string sid in tokenSids)
                {
                    if (IsHighPrivilegeSid(sid)) return PermissionLevel.DomainAdmin;
                }

                // 否则看目标对象（及其继承 ACE）上是否有写权限
                if (HasWriteAce(targetDn, tokenSids, server, userName, password))
                {
                    return PermissionLevel.Delegated;
                }

                return PermissionLevel.ReadOnly;
            }
            catch
            {
                return PermissionLevel.ReadOnly;
            }
        }

        /// <summary>判断账户对某个 DN 是否具有写权限（用于动态门禁）</summary>
        public static bool HasWritePermission(string dn, HashSet<string> tokenSids)
        {
            return HasWritePermission(dn, tokenSids, null, null, null);
        }

        /// <summary>判断账户对某个 DN 是否具有写权限（指定 DC 与登录凭据）</summary>
        public static bool HasWritePermission(string dn, HashSet<string> tokenSids,
            string server, string userName, string password)
        {
            if (tokenSids == null) return false;
            try
            {
                return HasWriteAce(dn, tokenSids, server, userName, password);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 取用户的 tokenGroups（AD 计算出的传递组 SID 集合，含主组）。
        /// 这是判定权限最可靠的方式，比遍历 memberOf 准确得多。
        /// </summary>
        public static HashSet<string> GetTokenGroupSids(string userDn)
        {
            return GetTokenGroupSids(userDn, null, null, null);
        }

        /// <summary>取 tokenGroups（指定 DC 与登录凭据）</summary>
        public static HashSet<string> GetTokenGroupSids(string userDn,
            string server, string userName, string password)
        {
            HashSet<string> sids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string path = string.IsNullOrEmpty(server)
                    ? "LDAP://" + userDn
                    : "LDAP://" + server + "/" + userDn;
                DirectoryEntry entry = string.IsNullOrEmpty(userName)
                    ? new DirectoryEntry(path)
                    : new DirectoryEntry(path, userName, password, AuthenticationTypes.Secure);

                using (entry)
                {
                    // tokenGroups 是需要显式拉取的计算属性
                    entry.RefreshCache(new string[] { "tokenGroups" });

                    for (int i = 0; i < entry.Properties["tokenGroups"].Count; i++)
                    {
                        byte[] raw = entry.Properties["tokenGroups"][i] as byte[];
                        if (raw == null || raw.Length == 0) continue;
                        try
                        {
                            SecurityIdentifier sid = new SecurityIdentifier(raw, 0);
                            sids.Add(sid.Value);
                        }
                        catch (Exception ex)
                        {
                            ADConsole.Services.AppLog.Write("解析 tokenGroups SID 失败", ex);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                ADConsole.Services.AppLog.Write("读取 tokenGroups 失败", ex);
                }
            return sids;
        }

        /// <summary>读取指定对象的 DACL，看是否对账户所在组授予了写权限</summary>
        private static bool HasWriteAce(string dn, HashSet<string> tokenSids)
        {
            return HasWriteAce(dn, tokenSids, null, null, null);
        }

        /// <summary>该访问权限是否包含“可以写/改”的位（用于门禁判断）</summary>
        public static bool IsWriteRight(ActiveDirectoryRights rights)
        {
            // 只比对具体的写权限位。
            // 不直接比对 GenericAll / GenericWrite：它们本身是多个位的组合值
            // （包含 ReadControl 等读位），按位与会把纯读权限误判成可写。
            // GenericAll / GenericWrite 已包含 WriteProperty / WriteDacl / Delete 等，
            // 因此会被下面的掩码覆盖。
            // ExtendedRight 计入：重置密码等写操作是通过控制访问权限委派的。
            return (rights & (ActiveDirectoryRights.CreateChild |
                              ActiveDirectoryRights.DeleteChild |
                              ActiveDirectoryRights.DeleteTree |
                              ActiveDirectoryRights.Delete |
                              ActiveDirectoryRights.WriteProperty |
                              ActiveDirectoryRights.WriteDacl |
                              ActiveDirectoryRights.WriteOwner |
                              ActiveDirectoryRights.ExtendedRight)) != 0;
        }

        private static bool HasWriteAce(string dn, HashSet<string> tokenSids,
            string server, string userName, string password)
        {
            string path = string.IsNullOrEmpty(server) ? "LDAP://" + dn : "LDAP://" + server + "/" + dn;
            DirectoryEntry entry = string.IsNullOrEmpty(userName)
                ? new DirectoryEntry(path)
                : new DirectoryEntry(path, userName, password, AuthenticationTypes.Secure);

            using (entry)
            {
                ActiveDirectorySecurity sec = entry.ObjectSecurity;
                AuthorizationRuleCollection rules =
                    sec.GetAccessRules(true, true, typeof(SecurityIdentifier));

                bool allowed = false;
                foreach (AuthorizationRule rule in rules)
                {
                    ActiveDirectoryAccessRule ace = rule as ActiveDirectoryAccessRule;
                    if (ace == null) continue;

                    SecurityIdentifier sid = ace.IdentityReference as SecurityIdentifier;
                    if (sid == null) continue;

                    if (!tokenSids.Contains(sid.Value)) continue;
                    if (!IsWriteRight(ace.ActiveDirectoryRights)) continue;

                    // 显式/继承的拒绝优先于允许
                    if (ace.AccessControlType == AccessControlType.Deny) return false;

                    allowed = true;
                }
                return allowed;
            }
        }

        /// <summary>权限等级的中文描述</summary>
        public static string Describe(PermissionLevel level)
        {
            switch (level)
            {
                case PermissionLevel.DomainAdmin:
                    return "域管理员（可执行所有写操作）";
                case PermissionLevel.Delegated:
                    return "已委派（可执行写操作）";
                default:
                    return "只读（写操作已禁用）";
            }
        }

        public static string ShortName(PermissionLevel level)
        {
            switch (level)
            {
                case PermissionLevel.DomainAdmin: return "域管理员";
                case PermissionLevel.Delegated: return "可写（委派）";
                default: return "只读";
            }
        }
    }
}
