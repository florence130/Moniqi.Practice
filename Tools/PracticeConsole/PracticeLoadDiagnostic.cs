using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Moniqi.Desktop
{
    internal static class PracticeLoadDiagnostic
    {
        internal static string Explain(string reason)
        {
            const string legacy = "当前卫月的 Dalamud.dll 与塔塔露帮手验证的文件不匹配";
            if (reason == null || !reason.Contains(legacy)) return reason;
            return "检测到旧版塔塔露帮手的报错。请在控制台选择实际使用的蓝月或橙月，检查更新并重启游戏。手动安装时请仅启用对应的帮手仓库，重新安装插件。";
        }

        // The profile's timestamped history is independent of the process and control handshakes.
        internal static string Read(string profile)
        {
            try
            {
                using (var file = new FileStream(Path.Combine(profile, "dalamud.log"), FileMode.Open,
                    FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    const int limit = 256 * 1024;
                    bool clipped = file.Length > limit;
                    if (clipped) file.Seek(-limit, SeekOrigin.End);
                    using (var reader = new StreamReader(file, Encoding.UTF8))
                    {
                        if (clipped) reader.ReadLine();
                        return Describe(reader);
                    }
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        internal static string Describe(TextReader reader)
        {
            string failure = null, detail = null, detailTime = null;
            bool inException = false;
            for (string line; (line = reader.ReadLine()) != null;)
            {
                if (line.Contains("[LocalPlugin]") || line.Contains("[Moniqi.Practice]"))
                    line = line.Replace("Moniqi.Practice", "tataruhelper");
                if (line.Length > 31 && DateTimeOffset.TryParseExact(line.Substring(0, 30),
                    "yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
                {
                    bool loadFailed = line.EndsWith("[LocalPlugin] Error while loading tataruhelper", StringComparison.Ordinal) ||
                        line.EndsWith("[LocalPlugin] 加载 tataruhelper 时出错", StringComparison.Ordinal);
                    inException = loadFailed;
                    if (line.EndsWith("[INF] Initializing a session..", StringComparison.Ordinal) ||
                        line.EndsWith("[LocalPlugin] Finished loading tataruhelper", StringComparison.Ordinal) ||
                        line.EndsWith("[LocalPlugin] 加载插件 tataruhelper 完成", StringComparison.Ordinal) ||
                        line.EndsWith("[LocalPlugin] 正在卸载 tataruhelper", StringComparison.Ordinal) ||
                        line.EndsWith("[LocalPlugin] Unloading tataruhelper", StringComparison.Ordinal))
                        failure = detail = detailTime = null;
                    else if (line.EndsWith("[LocalPlugin] Loading tataruhelper.dll", StringComparison.Ordinal) ||
                        line.EndsWith("[LocalPlugin] 正在加载 tataruhelper.dll", StringComparison.Ordinal))
                        failure = null;
                    else if (loadFailed || line.Contains("[tataruhelper] [Plugin] Load failed during construction"))
                        failure = at.ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                }
                else if (inException && (line.StartsWith(" ---> ", StringComparison.Ordinal) || line.StartsWith("System.", StringComparison.Ordinal)))
                {
                    int end = line.IndexOf("Exception: ", StringComparison.Ordinal);
                    if (end < 0) continue;
                    var reason = line.Substring(end + "Exception: ".Length).Trim();
                    if (reason.Length == 0) continue;
                    reason = Explain(AnoMech.Cn.CnClientRelease.DescribeCompatibilityFailure(reason));
                    detail = reason.Length <= 160 ? reason : reason.Substring(0, 160) + "…";
                    detailTime = failure;
                }
            }
            if (failure == null) return null;
            var message = "练习配置记录 · " + failure + " 插件启动失败。";
            if (detail == null) return message + "详细信息见练习配置中的 dalamud.log。";
            return message + (detailTime == failure ? "" : "此前 " + detailTime + " 的错误为：") + detail;
        }
    }
}
