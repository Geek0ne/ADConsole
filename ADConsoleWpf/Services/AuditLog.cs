using System;
using System.IO;
using System.Text;

namespace ADConsole.Services
{
    /// <summary>
    /// 操作审计：把写操作追加到 %APPDATA%\ADConsole\audit.log。
    /// 只记录账户、动作、目标 DN、结果与错误描述，绝不记录密码等敏感信息。
    /// </summary>
    public static class AuditLog
    {
        private static readonly object Gate = new object();
        private const long MaxBytes = 5 * 1024 * 1024; // 5 MB 后轮转一份 .1

        public static string FilePath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "ADConsole", "audit.log");
            }
        }

        /// <summary>写一条审计记录；写盘失败不影响主流程</summary>
        public static void Write(string account, string action, string targetDn,
            bool success, string detail)
        {
            try
            {
                lock (Gate)
                {
                    string dir = Path.GetDirectoryName(FilePath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    RotateIfNeeded();

                    string line = string.Format(
                        "{0:yyyy-MM-dd HH:mm:ss} | {1} | {2} | {3} | {4} | {5}",
                        DateTime.Now,
                        OneLine(account),
                        OneLine(action),
                        OneLine(targetDn),
                        success ? "成功" : "失败",
                        OneLine(detail));

                    File.AppendAllText(FilePath, line.TrimEnd() + "\r\n", new UTF8Encoding(false));
                }
            }
            catch
            {
                // 审计失败不能阻断业务操作
            }
        }

        /// <summary>压成单行，避免多行内容破坏日志格式</summary>
        private static string OneLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\r", " ").Replace("\n", " ").Replace("|", "/").Trim();
        }

        private static void RotateIfNeeded()
        {
            FileInfo fi = new FileInfo(FilePath);
            if (!fi.Exists || fi.Length < MaxBytes) return;

            string bak = FilePath + ".1";
            if (File.Exists(bak)) File.Delete(bak);
            File.Move(FilePath, bak);
        }
    }
}
