using System;
using System.IO;
using System.Text;

namespace ADConsole.Services
{
    /// <summary>
    /// 应用运行日志：记录被兜底吞掉的异常，便于故障排查。
    /// 默认写到 %APPDATA%\ADConsole\app.log；环境变量 ADCONSOLE_LOG_DIR 可覆盖（测试用）。
    /// 绝不记录密码等敏感信息。
    /// </summary>
    public static class AppLog
    {
        private static readonly object Gate = new object();
        private const long MaxBytes = 2 * 1024 * 1024; // 2 MB 后轮转一份 .1

        public static string DirectoryPath
        {
            get
            {
                string dir = Environment.GetEnvironmentVariable("ADCONSOLE_LOG_DIR");
                if (string.IsNullOrEmpty(dir))
                {
                    dir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "ADConsole");
                }
                return dir;
            }
        }

        public static string FilePath { get { return Path.Combine(DirectoryPath, "app.log"); } }

        /// <summary>记录一条异常；写盘失败不影响主流程</summary>
        public static void Write(string message, Exception ex)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(DirectoryPath);
                    RotateIfNeeded();

                    StringBuilder sb = new StringBuilder();
                    sb.Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
                    sb.Append(" | ");
                    sb.Append(string.IsNullOrEmpty(message)
                        ? "错误"
                        : message.Replace("\r", " ").Replace("\n", " "));

                    if (ex != null)
                    {
                        sb.Append(" | ");
                        sb.Append(ex.GetType().Name);
                        sb.Append(": ");
                        sb.Append((ex.Message ?? "").Replace("\r", " ").Replace("\n", " "));
                        if (!string.IsNullOrEmpty(ex.StackTrace))
                        {
                            sb.AppendLine();
                            sb.Append(ex.StackTrace);
                        }
                    }

                    File.AppendAllText(FilePath, sb.ToString().TrimEnd() + "\r\n", new UTF8Encoding(false));
                }
            }
            catch
            {
                // 日志失败绝不能影响主流程
            }
        }

        public static void Write(string message)
        {
            Write(message, null);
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
