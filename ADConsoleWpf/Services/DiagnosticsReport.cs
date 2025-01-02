using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ADConsole.Services
{
    /// <summary>
    /// 生成诊断报告：环境与连接信息 + 最近日志，便于用户反馈问题时附带。
    /// 绝不包含密码等凭据。
    /// </summary>
    public static class DiagnosticsReport
    {
        public static string Build(string domain, string rootDn, string pdcHost, string ldapHost,
            string account, string permission, int logLines)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("ADConsole 诊断信息");
            sb.AppendLine("生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("程序版本：" + typeof(DiagnosticsReport).Assembly.GetName().Version);
            sb.AppendLine("操作系统：" + Environment.OSVersion);
            sb.AppendLine("CLR：" + Environment.Version + "（64 位进程：" + Environment.Is64BitProcess + "）");
            sb.AppendLine("计算机名：" + Environment.MachineName);
            sb.AppendLine();
            sb.AppendLine("[连接]");
            sb.AppendLine("域：" + N(domain));
            sb.AppendLine("域根 DN：" + N(rootDn));
            sb.AppendLine("PDC：" + N(pdcHost));
            sb.AppendLine("LDAP 主机：" + N(ldapHost));
            sb.AppendLine("登录账户：" + N(account));
            sb.AppendLine("当前权限：" + N(permission));
            sb.AppendLine();
            sb.AppendLine("[日志]");
            sb.AppendLine("应用日志：" + AppLog.FilePath);
            sb.AppendLine("审计日志：" + AuditLog.FilePath);
            sb.AppendLine();
            sb.AppendLine("===== app.log（最近 " + logLines + " 行）=====");
            sb.AppendLine(Tail(AppLog.FilePath, logLines));
            sb.AppendLine("===== audit.log（最近 " + logLines + " 行）=====");
            sb.AppendLine(Tail(AuditLog.FilePath, logLines));
            return sb.ToString();
        }

        private static string N(string s)
        {
            return string.IsNullOrEmpty(s) ? "（未知）" : s;
        }

        /// <summary>读取文件末尾若干行；文件不存在或被占用时返回说明，不抛异常</summary>
        public static string Tail(string path, int maxLines)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "（无日志文件）";
            if (maxLines < 1) maxLines = 1;

            try
            {
                Queue<string> q = new Queue<string>();
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        q.Enqueue(line);
                        if (q.Count > maxLines) q.Dequeue();
                    }
                }
                return string.Join(Environment.NewLine, q.ToArray());
            }
            catch (Exception ex)
            {
                return "（读取失败：" + ex.Message + "）";
            }
        }
    }
}
