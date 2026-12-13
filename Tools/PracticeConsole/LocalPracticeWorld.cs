using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Moniqi.Desktop
{
    internal static class LocalPracticeWorld
    {
        private const string WorldArchive = "https://xiv.zone/distrib/kawari/kawari-windows-x86_64.zip";
        private const string WorldHash = "4F35FCFABBBBBBF1CEAFEF6A9F97746F45BF0DA46C77F1844736B7CB1BE7964D";
        private const string CompressionArchive = "https://github.com/WorkingRobot/OodleUE/releases/download/2026-06-04-1357/msvc-x64-release.zip";
        private const string CompressionHash = "08844EC260E40134CE6089FFE2003D6F862CD2ABF1EBFB62A3FA8D2F69F48A2B";
        private static readonly string Root = Path.Combine(EnvironmentInstaller.DataPath, "LocalWorld");
        private const string Login = "http://127.0.0.1:21060";
        private const string Health = "http://127.0.0.1:21064/healthcheck";

        internal static Task<int> Launch(string game, IProgress<string> progress) =>
            Launch(game, "", "", progress);

        internal static async Task<int> Launch(string game, string updateSource, string zipOverride, IProgress<string> progress)
        {
            if (!File.Exists(game) || !string.Equals(Path.GetFileName(game), "ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase))
                throw new IOException("请先选择游戏目录中的 ffxiv_dx11.exe。");
            game = Path.GetFullPath(game);
            var gameDir = Path.GetDirectoryName(game);
            var version = File.ReadAllText(Path.Combine(gameDir, "ffxivgame.ver")).Trim();

            progress?.Report("正在校验卫月框架与练习插件…");
            var installer = new EnvironmentInstaller(EnvironmentInstaller.DefaultProfile,
                EnvironmentInstaller.DownloadsPath, AppDomain.CurrentDomain.BaseDirectory, ReleaseInfo.Read());
            var dalamudSpec = await installer.PrepareLocalWorldDalamud(game, updateSource, zipOverride, progress);
            if (!File.Exists(dalamudSpec.InjectorPath))
                throw new IOException("卫月注入器未就绪，请先点击「一键检查更新」。");

            Directory.CreateDirectory(Root);
            using (var gate = new FileStream(Path.Combine(Root, "launch.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            using (var local = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, CookieContainer = new CookieContainer() }) { Timeout = TimeSpan.FromSeconds(5) })
            {
                var running = ExistingClient(game);
                if (running != 0) return running;
                var location = Path.Combine(Root, "world-directory.txt");
                var world = File.Exists(location) ? Path.GetFullPath(File.ReadAllText(location).Trim()) : Path.Combine(Root, "world");
                var runner = Path.Combine(world, "kawari-run.exe");
                progress?.Report("正在准备本机练习世界…");
                if (!File.Exists(runner)) await Install(world, progress);
                var serviceUp = await Ready(local);
                if (!serviceUp)
                {
                    WriteConfig(world, gameDir);
                    using (var supervisor = Process.Start(new ProcessStartInfo(runner) { WorkingDirectory = world, UseShellExecute = false, CreateNoWindow = true }))
                    {
                        var deadline = DateTime.UtcNow.AddSeconds(40);
                        while (!await Ready(local))
                        {
                            if (supervisor.HasExited || DateTime.UtcNow >= deadline) throw new IOException("本机世界未就绪，请检查国服游戏路径、中文数据和本机服务端口。");
                            await Task.Delay(400);
                        }
                    }
                }
                if (!OwnsService(world, "kawari-login") || !OwnsService(world, "kawari-world"))
                    throw new IOException("登录服务和场地服务必须来自所选本机练习目录。");
                progress?.Report("本机世界已就绪，正在注入卫月并登录独立练习角色…");
                var args = await LocalArguments(local, world, version);
                var pid = await LaunchWithDalamud(game, args, dalamudSpec);
                using (var p = Process.GetProcessById(pid))
                {
                    // Early launcher failures can occur after CreateProcess has already succeeded.
                    if (await Task.Run(() => p.WaitForExit(12000)))
                        throw new IOException("本地客户端在启动时退出（" + p.ExitCode.ToString("X8") + "），请查看 Windows 应用程序日志。当前仍未登录本机世界。");
                    File.WriteAllLines(Path.Combine(Root, "client.txt"), new[] { p.Id.ToString(), p.StartTime.ToUniversalTime().Ticks.ToString() });
                    return p.Id;
                }
            }
        }

        private static async Task<int> LaunchWithDalamud(string game, string gameArgs, DalamudLaunchSpec spec)
        {
            var injectorArgs = new StringBuilder("launch --mode=entrypoint --no-sandbox")
                .Append(" --game=\"").Append(game).Append('"')
                .Append(" --dalamud-working-directory=\"").Append(spec.FrameworkDirectory).Append('"')
                .Append(" --dalamud-configuration-path=\"").Append(spec.ConfigurationPath).Append('"')
                .Append(" --dalamud-plugin-directory=\"").Append(spec.PluginDirectory).Append('"')
                .Append(" --dalamud-asset-directory=\"").Append(spec.AssetDirectory).Append('"')
                .Append(" --dalamud-client-language=4")
                .Append(" -- ").Append(gameArgs)
                .ToString();

            var start = new ProcessStartInfo(spec.InjectorPath, injectorArgs)
            {
                WorkingDirectory = spec.FrameworkDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            start.EnvironmentVariables["DOTNET_ROOT"] = spec.RuntimeDirectory;
            start.EnvironmentVariables["DOTNET_MULTILEVEL_LOOKUP"] = "0";
            start.EnvironmentVariables["DALAMUD_RUNTIME"] = spec.RuntimeDirectory;

            using (var injector = Process.Start(start))
            {
                var stdoutTask = injector.StandardOutput.ReadToEndAsync();
                var stderrTask = injector.StandardError.ReadToEndAsync();
                var exited = await Task.Run(() => injector.WaitForExit(30000));
                if (!exited)
                {
                    try { injector.Kill(); } catch (InvalidOperationException) { }
                    throw new IOException("卫月注入启动超时。");
                }
                var stdout = await stdoutTask;
                var stderr = await stderrTask;
                var pidMatch = Regex.Match(stdout ?? "", "\"pid\"\\s*:\\s*(\\d+)");
                if (injector.ExitCode != 0 || !pidMatch.Success || !int.TryParse(pidMatch.Groups[1].Value, out var pid) || pid <= 0)
                {
                    var detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                    throw new IOException("卫月注入启动失败（" + injector.ExitCode + "）" + (string.IsNullOrWhiteSpace(detail) ? "。" : "：" + detail.Trim()));
                }
                return pid;
            }
        }

        private static bool OwnsService(string directory, string name)
        {
            var expected = Path.Combine(directory, name + ".exe");
            foreach (var process in Process.GetProcessesByName(name)) using (process)
                try { if (string.Equals(process.MainModule.FileName, expected, StringComparison.OrdinalIgnoreCase)) return true; }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
            return false;
        }

        private static int ExistingClient(string game)
        {
            var path = Path.Combine(Root, "client.txt");
            if (!File.Exists(path)) return 0;
            var values = File.ReadAllLines(path);
            if (values.Length != 2 || !int.TryParse(values[0], out var pid) || !long.TryParse(values[1], out var ticks)) return 0;
            try { using (var p = Process.GetProcessById(pid)) return string.Equals(p.MainModule.FileName, game, StringComparison.OrdinalIgnoreCase) && p.StartTime.ToUniversalTime().Ticks == ticks ? pid : 0; }
            catch (ArgumentException) { return 0; }
            catch (InvalidOperationException) { return 0; }
        }

        private static async Task<bool> Ready(HttpClient local)
        {
            try { return (await local.GetStringAsync(Health)).Trim() == "1"; }
            catch (HttpRequestException) { return false; }
            catch (TaskCanceledException) { return false; }
        }

        private static async Task Install(string destination, IProgress<string> progress)
        {
            var staging = Path.Combine(Path.GetDirectoryName(destination), "world-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(6) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("Moniqi-PracticeConsole/1.0");
                    var worldZip = await Download(http, WorldArchive, WorldHash, progress);
                    ZipFile.ExtractToDirectory(worldZip, staging);
                    var compressionZip = await Download(http, CompressionArchive, CompressionHash, progress);
                    using (var zip = ZipFile.OpenRead(compressionZip))
                        zip.GetEntry("bin/oodle-network-shared.dll").ExtractToFile(Path.Combine(staging, "oodle-network-shared.dll"));
                }
                Directory.Move(staging, destination);
            }
            finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
        }

        private static async Task<string> Download(HttpClient http, string url, string hash, IProgress<string> progress)
        {
            var path = Path.Combine(Root, hash + ".zip");
            if (File.Exists(path) && EnvironmentInstaller.Hash(path) == hash) return path;
            var candidates = EnvironmentInstaller.CandidateDownloadUrls(url);
            Exception lastError = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (i > 0) progress?.Report("正在切换练习世界备用下载线路 (" + (i + 1) + "/" + candidates.Count + ")…");
                var temp = path + "." + Guid.NewGuid().ToString("N");
                try
                {
                    using (var resp = await http.GetAsync(candidates[i], HttpCompletionOption.ResponseHeadersRead))
                    {
                        resp.EnsureSuccessStatusCode();
                        if (resp.RequestMessage.RequestUri.Scheme != Uri.UriSchemeHttps)
                            throw new IOException("下载重定向未使用 HTTPS。");
                        using (var stream = await resp.Content.ReadAsStreamAsync())
                        using (var file = File.Create(temp))
                            await stream.CopyToAsync(file);
                    }
                    if (EnvironmentInstaller.Hash(temp) != hash) throw new IOException("下载内容与此版练习世界不匹配。");
                    if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
                    return path;
                }
                catch (Exception ex) when (i + 1 < candidates.Count && (ex is HttpRequestException || ex is OperationCanceledException || ex is IOException))
                {
                    lastError = ex;
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            throw lastError ?? new IOException("下载本机练习世界组件失败。");
        }

        private static void WriteConfig(string world, string gameDir)
        {
            var lines = new List<string> { "filesystem:", "  game_path: '" + gameDir.Replace("'", "''") + "'" };
            var services = new[] { "admin", "frontier", "lobby", "login", "patch", "web", "world" };
            for (var i = 0; i < services.Length; ++i)
            {
                var name = services[i]; var port = 21057 + i;
                lines.Add(name + ":"); lines.Add("  listen_address: 127.0.0.1"); lines.Add("  port: " + port);
                lines.Add("  server_name: " + (name == "lobby" || name == "world" ? "127.0.0.1" : "http://127.0.0.1:" + port));
            }
            lines.Add("  language: chs"); lines.Add("  generate_navmesh: false");
            File.WriteAllLines(Path.Combine(world, "config.yaml"), lines, new UTF8Encoding(false));
        }

        private static async Task<string> LocalArguments(HttpClient http, string world, string version)
        {
            var account = Path.Combine(world, "moniqi-local-account.bin");
            string[] credentials;
            var register = !File.Exists(account);
            if (register) credentials = new[] { "practice" + Guid.NewGuid().ToString("N").Substring(0, 10), Guid.NewGuid().ToString("N") };
            else credentials = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(account), null, DataProtectionScope.CurrentUser)).Split('\n');
            using (var form = new FormUrlEncodedContent(new[] { new KeyValuePair<string,string>("username", credentials[0]), new KeyValuePair<string,string>("password", credentials[1]) }))
            using (var response = await http.PostAsync(Login + (register ? "/oauth/oa/registlist" : "/oauth/oa/oauthlogin"), form))
            {
                if ((int)response.StatusCode < 300 || (int)response.StatusCode >= 400 || response.Headers.Location?.OriginalString != "/account/app/svc/manage") throw new IOException("本机练习身份登录失败。");
            }
            using (var post = new FormUrlEncodedContent(Array.Empty<KeyValuePair<string,string>>()))
            using (var response = await http.PostAsync(Login + "/account/app/svc/login_generate", post))
            {
                response.EnsureSuccessStatusCode();
                var html = await response.Content.ReadAsStringAsync();
                var sid = Regex.Match(html, @"\bDEV\.TestSID=([A-Za-z0-9_\-]{1,256})\s");
                var build = Regex.Match(html, @"\bversion=([0-9.]+)\s");
                if (!sid.Success || !build.Success || version != build.Groups[1].Value) throw new IOException("本地登录页面未返回与所选游戏匹配的会话。");
                if (register) File.WriteAllBytes(account, ProtectedData.Protect(Encoding.UTF8.GetBytes(string.Join("\n", credentials)), null, DataProtectionScope.CurrentUser));
                var args = new StringBuilder("DEV.TestSID=").Append(sid.Groups[1].Value).Append(" DEV.UseSqPack=1 DEV.DataPathType=1 SYS.region=3 language=1 version=").Append(version).Append(" DEV.MaxEntitledExpansionID=5");
                for (var i=1; i<=12; i++) args.AppendFormat(" DEV.LobbyHost{0:00}=127.0.0.1 DEV.LobbyPort{0:00}=21059", i);
                return args.ToString();
            }
        }
    }
}
