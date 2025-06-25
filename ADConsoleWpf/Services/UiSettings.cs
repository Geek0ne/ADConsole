using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ADConsole.Services
{
    /// <summary>
    /// 界面状态持久化（窗口大小、查看类型、列开关等）。
    /// 保存在 %APPDATA%\ADConsole\ui.ini，纯 key=value，读写失败不影响使用。
    /// </summary>
    public static class UiSettings
    {
        public static string FilePath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "ADConsole", "ui.ini");
            }
        }

        public static Dictionary<string, string> Load()
        {
            Dictionary<string, string> d =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(FilePath)) return d;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("读取界面设置失败", ex);
            }
            return d;
        }

        public static void Save(Dictionary<string, string> values)
        {
            try
            {
                string dir = Path.GetDirectoryName(FilePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                StringBuilder sb = new StringBuilder();
                if (values != null)
                {
                    foreach (KeyValuePair<string, string> kv in values)
                    {
                        sb.AppendLine(kv.Key + "=" + (kv.Value ?? ""));
                    }
                }
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                AppLog.Write("保存界面设置失败", ex);
            }
        }
    }
}
