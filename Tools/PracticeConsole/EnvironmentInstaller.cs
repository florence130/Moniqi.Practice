using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using SharpCompress.Archives.SevenZip;
using AnoMech.Cn;

namespace Moniqi.Desktop
{
    internal sealed partial class ReleaseInfo
    {
        public string pluginHash { get; set; }
        public string pluginUrl { get; set; }
        public string version { get; set; }
        public Dictionary<string,string> files { get; set; }
        internal static ReleaseInfo Read()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("release.json"))
            {
                if (stream == null) throw new InvalidOperationException("请使用附有发布清单的控制台。");
                using (var text = new StreamReader(stream))
                {
                    var release = Parse(text.ReadToEnd());
                    var contract = CnClientRelease.Current;
                    if (!string.Equals(release.keepaliveReferenceHash, contract.KeepaliveReference.ExecutableSha256, StringComparison.OrdinalIgnoreCase) ||
                        release.gameVersion != contract.GameVersion || !string.Equals(release.gameHash, contract.ExecutableSha256, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(release.structsDll, contract.FfcsSha256, StringComparison.OrdinalIgnoreCase) || !string.Equals(release.frameworkDll, contract.DalamudSha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("随包发布清单与游戏适配信息不一致。");
                    return release;
                }
            }
        }
    }

    internal sealed partial class EnvironmentInstaller
    {
        internal static string DefaultProfile => Path.Combine(DataPath, "PracticeClient");
        internal static string DataPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Moniqi", "Console");
        readonly string profile, cache, bundle;
        readonly ReleaseInfo release;
        internal EnvironmentInstaller(string profile, string cache, string bundle, ReleaseInfo release)
        { this.profile = profile; this.cache = cache; this.bundle = bundle; this.release = release; }
        internal static string Hash(string file)
        {
            using (var f = File.OpenRead(file)) using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(f)).Replace("-", "");
        }
        static bool Matches(string file, string hash) => File.Exists(file) && string.Equals(Hash(file), hash, StringComparison.OrdinalIgnoreCase);
        internal async Task Install(string game, string url, bool looks, IProgress<string> progress)
        {
            var version = ReadGameVersion(game);
            if (!release.AcceptsGame(version, Hash(game)))
                throw new IOException("所选游戏与此练习发布包的客户端版本或文件不匹配。");
            Directory.CreateDirectory(cache);
            using (var gate = new FileStream(Path.Combine(cache,"installation.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
            {
                var previous = ReadInstalledRelease(profile);
                if (previous != null && (previous.gameVersion == release.gameVersion || previous.AcceptsGame(version, release.gameHash)) && (previous.revision > release.revision || (previous.revision == release.revision && !string.Equals(previous.pluginHash,release.pluginHash,StringComparison.OrdinalIgnoreCase))))
                    throw new IOException("已有更新的练习版本，请重新检查更新。");
                progress.Report("正在检查卫月版本…");
                var framework = FrameworkFolder(profile, release);
                if (!FrameworkReady(framework, release))
                {
                    var archive = await Fetch("https://aonyx.ffxiv.wang/File/Get/latest." + release.frameworkArchive.ToLowerInvariant() + ".7z", release.frameworkArchive, progress);
                    Stage(framework, temp => {
                        ExtractVerifiedArchive(archive,temp);
                        File.WriteAllText(Path.Combine(temp,"version.json"),release.frameworkMetadata);
                        if (!FrameworkReady(temp, release)) throw new IOException("卫月组件校验失败。");
                    });
                }
                await EnsureLauncher(progress);
                if (looks) await InstallAppearance(progress);
                await InstallPlugin(url, progress);
                SaveInstalledRelease(profile, release);
            }
        }
        private async Task InstallAppearance(IProgress<string> progress)
        {
            foreach (var dependency in release.AppearanceComponents())
                await InstallDependency(dependency.Key, dependency.Value.version, dependency.Value.sha256, progress).ConfigureAwait(false);
        }
        private static string Child(string root,string name)
        {
            var path=Path.GetFullPath(Path.Combine(root,name));
            if (Path.IsPathRooted(name) || name.Contains(":") || !path.StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("发布包文件路径无效。");
            return path;
        }
        internal const string LoginArgument = "--practice-login";
        static string PinnedLauncher(string profile) => Path.Combine(profile,"moniqi-launcher","pinned","6.8.0-2","current","XIVLauncherCN.exe");
        internal string LauncherPath => PinnedLauncher(profile);
        static bool LauncherReady(string path) => Matches(path,"E8987FB1E6F3E7C61066C0568AC3442D4439BC1846360FA4B37AE3D7B12EB417") && Matches(Path.ChangeExtension(path,"dll"),LauncherAssemblyHash);
        private const string LauncherPackageHash="34C61D431476E15C810B5C91180C08130737B20A27E0AB3D76B4810FFD588314";
        private async Task EnsureLauncher(IProgress<string> progress)
        {
            if(LauncherReady(LauncherPath))return;
            progress.Report("正在下载配套国服启动器…");
            string archive;
            try {archive=await Fetch("https://github.com/ottercorp/FFXIVQuickLauncher/releases/download/6.8.0-2/XIVLauncherCN-win-Portable.7z",LauncherPackageHash,progress);}
            catch(Exception e) when(e is HttpRequestException || e is OperationCanceledException){progress.Report("正在切换到启动器官方发行接口…");archive=await Fetch("https://api.github.com/repos/ottercorp/FFXIVQuickLauncher/releases/assets/422339098",LauncherPackageHash,progress);}
            Stage(Path.GetDirectoryName(Path.GetDirectoryName(LauncherPath)),temp=>{
                ExtractVerifiedArchive(archive,temp);
                if(!LauncherReady(Path.Combine(temp,"current","XIVLauncherCN.exe")))throw new IOException("启动器校验失败。");
            });
        }
        private const string LauncherAssemblyHash="28AF2954E1BB141591425D25227692CC14EE5FF05CBCB84D6C9E59CD72D4CF54";
        private static void ExtractVerifiedArchive(string archive,string temp)
        {
            // The verified CN archive uses BCJ2 with a 64 MiB dictionary plus decoder history.
            SharpCompress.Common.DictionarySizeLimits.Lzma2 = 96 * 1024 * 1024;
            using (var z = SevenZipArchive.OpenArchive(archive))
            using (var reader = z.ExtractAllEntries())
                while (reader.MoveToNextEntry())
                {
                    if (reader.Entry.IsDirectory) continue;
                    var path = Child(temp,reader.Entry.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using(var output = new FileStream(path,FileMode.CreateNew)) reader.WriteEntryTo(output);
                } 
        }
        static string FrameworkFolder(string profile, ReleaseInfo selected) => Path.Combine(profile,"moniqi-framework",selected.frameworkVersion);
        static ProcessStartInfo LoginStartInfo(string profile)
        {
            var launcher=PinnedLauncher(profile);
            var selected=ReadInstalledRelease(profile) ?? ReleaseInfo.Read();
            selected.Validate();
            var framework=FrameworkFolder(profile, selected);
            if(!LauncherReady(launcher) || !FrameworkReady(framework, selected))
                throw new IOException("练习登录组件尚未就绪，请在控制台点击「一键检查并更新」。");
            DalamudRepository.Configure(profile, selected.version, selected.Repository, true);
            var runner=Path.Combine(framework,"Dalamud.Injector.exe");
            var start=new ProcessStartInfo(launcher) {
                UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(launcher),
                Arguments="--roamingPath \""+Path.GetFullPath(profile)+"\" --dalamud-runner-override \""+runner+"\""
            };
            // The portable launcher's update restart drops both practice arguments.
            start.EnvironmentVariables["XL_NOAUTOUPDATE"]="true";
            return start;
        }
        internal static void StartPracticeLogin() { using(Process.Start(LoginStartInfo(DefaultProfile))) {} }
        internal static bool MakeShortcut(string profile,string shortcutPath,bool replaceOnlyPractice=false)
        {
            var shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic shortcut=null;
            try
            {
                var desktop=Assembly.GetExecutingAssembly().Location;
                bool exists=File.Exists(shortcutPath);
                shortcut=((dynamic)shell).CreateShortcut(shortcutPath);
                if(exists && replaceOnlyPractice)
                {
                    string target=shortcut.TargetPath;
                    string arguments=shortcut.Arguments;
                    var legacy=Path.Combine(profile,"moniqi-launcher","6.8.0-2","current","XIVLauncherCN.exe");
                    if(!(string.Equals(target,legacy,StringComparison.OrdinalIgnoreCase) ||
                         (string.Equals(Path.GetFileName(target),"MoniqiConsole.exe",StringComparison.OrdinalIgnoreCase) && arguments==LoginArgument))) return false;
                }
                shortcut.TargetPath=desktop;
                shortcut.WorkingDirectory=Path.GetDirectoryName(desktop);
                shortcut.Arguments=LoginArgument;
                shortcut.Description="使用独立的国服练习配置和匹配版本的卫月登录。";
                shortcut.Save();
                return true;
            }
            finally
            {
                if(shortcut!=null)System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcut);
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
            }
        }
        static bool FrameworkReady(string root, ReleaseInfo selected)
        {
            var list=Path.Combine(root,"hashes.json");
            var metadataPath = Path.Combine(root, "version.json");
            if (!Matches(list, selected.frameworkHashList) || !File.Exists(metadataPath) ||
                !Matches(Path.Combine(root,"Dalamud.dll"),selected.frameworkDll) || !Matches(Path.Combine(root,"FFXIVClientStructs.dll"),selected.structsDll)) return false;
            if (!selected.FrameworkMatches(File.ReadAllText(metadataPath))) return false;
            var files = new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(File.ReadAllText(list));
            using(var h=MD5.Create()) foreach(var p in files)
            {
                string file=Child(root,p.Key); if(!File.Exists(file))return false;
                using(var f=File.OpenRead(file)) if(!string.Equals(BitConverter.ToString(h.ComputeHash(f)).Replace("-",""),p.Value,StringComparison.OrdinalIgnoreCase))return false;
            }
            return true;
        }
        internal async Task InstallPlugin(string url, IProgress<string> progress)
        {
            var destination = Path.Combine(profile,"installedPlugins","Moniqi.Practice",release.version);
            if (PracticeFilesReady(destination, ReadInstalledRelease(profile)))
            {
                DalamudRepository.Configure(profile, release.version, release.Repository, true);
                return;
            }
            progress.Report("正在校验练习插件…");
            var zip = Path.Combine(bundle,"Moniqi.Practice.zip");
            if (!Matches(zip, release.pluginHash))
            {
                var source = string.IsNullOrWhiteSpace(url) ? release.pluginUrl : url.Trim();
                if (string.IsNullOrWhiteSpace(source)) throw new IOException("缺少配套插件。请将 Moniqi.Practice.zip 放回控制台旁，或填写该版本的 HTTPS 下载地址。");
                zip = await Fetch(source,release.pluginHash,progress);
            }
            Stage(destination, temp => {
                using (var z = ZipFile.OpenRead(zip))
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var e in z.Entries)
                    {
                        if (!release.files.ContainsKey(e.FullName) || !seen.Add(e.FullName)) throw new InvalidDataException("插件文件清单不匹配。");
                        e.ExtractToFile(Child(temp,e.FullName));
                    }
                }
                if (!release.files.All(p => Matches(Child(temp,p.Key),p.Value))) throw new InvalidDataException("插件完整性校验失败。");
                var metadata = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(temp,"Moniqi.Practice.json")));
                if (!Equals(metadata["ApplicableVersion"],release.ManifestGameVersion) || !Equals(metadata["AssemblyVersion"],release.version)) throw new InvalidDataException("练习插件包版本与更新清单不匹配。");
                WriteInstallIdentity(temp,"Moniqi.Practice",release.Repository,Directory.Exists(destination) ? destination : PreviousPracticeFolder());
            });
            DalamudRepository.Configure(profile, release.version, release.Repository, true);
        }
        private bool PracticeFilesReady(string directory, ReleaseInfo installed)
        {
            return installed?.version == release.version && installed.ManifestGameVersion == release.ManifestGameVersion &&
                string.Equals(installed.files["Moniqi.Practice.json"], release.files["Moniqi.Practice.json"], StringComparison.OrdinalIgnoreCase) &&
                release.files.All(p => InstalledFileMatches(directory, p.Key, p.Value));
        }

        private string PreviousPracticeFolder()
        {
            var previous = ReadInstalledRelease(profile);
            var root = Path.Combine(profile,"installedPlugins","Moniqi.Practice");
            if (previous != null && Directory.Exists(Path.Combine(root,previous.version))) return Path.Combine(root,previous.version);
            if (!Directory.Exists(root)) return null;
            return Directory.GetDirectories(root)
                .Where(dir => Version.TryParse(Path.GetFileName(dir),out _) && File.Exists(Path.Combine(dir,"Moniqi.Practice.json")))
                .OrderByDescending(dir => Version.Parse(Path.GetFileName(dir))).FirstOrDefault();
        }
        private Version InstalledDependency(string name, out string previousDirectory)
        {
            var root=Path.Combine(profile,"installedPlugins",name);
            Version previousVersion = null;
            previousDirectory = null;
            foreach (var path in Directory.Exists(root) ? Directory.GetDirectories(root) : Array.Empty<string>())
            {
                if (!Version.TryParse(Path.GetFileName(path), out var found)) continue;
                var info = Path.Combine(path, name + ".json");
                if (!File.Exists(info) || !File.Exists(Path.Combine(path, name + ".dll"))) continue;
                var local = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(info));
                if (!Equals(local["InternalName"], name) || Convert.ToInt32(local["DalamudApiLevel"]) != 15 ||
                    !Equals(local["AssemblyVersion"], found.ToString())) continue;
                if (previousVersion == null || found > previousVersion)
                {
                    previousVersion = found;
                    previousDirectory = path;
                }
            }
            return previousVersion;
        }
        private async Task InstallDependency(string name,string version,string hash,IProgress<string> progress)
        {
            var installed = InstalledDependency(name, out var previousDirectory);
            if (installed != null && installed >= Version.Parse(version)) return;
            var root=Path.Combine(profile,"installedPlugins",name);
            progress.Report("正在安装职业装支持 · "+name);
            string zip=await Fetch("https://dalamud_cn_3rd.otters.cloud/plugins/"+name+"/"+version,hash,progress);
            Stage(Path.Combine(root,version),temp=> {
                using(var archive=ZipFile.OpenRead(zip))foreach(var entry in archive.Entries)
                {
                    if(entry.Name.Length==0)continue;
                    string file=Child(temp,entry.FullName);Directory.CreateDirectory(Path.GetDirectoryName(file));entry.ExtractToFile(file);
                }
                var manifest = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(temp, name + ".json")));
                if (!Equals(manifest["AssemblyVersion"], version) || !File.Exists(Path.Combine(temp, name + ".dll")))
                    throw new InvalidDataException("职业装插件文件与所选版本不匹配。");
                WriteInstallIdentity(temp,name,"https://dalamud_cn_3rd.otters.cloud/plugins/all",previousDirectory);
            });
        }
        private static void WriteInstallIdentity(string temp,string name,string from,string previousDirectory=null)
        {
            var path=Path.Combine(temp,name+".json");var serializer=new JavaScriptSerializer();
            var manifest=serializer.Deserialize<Dictionary<string,object>>(File.ReadAllText(path));
            if((string)manifest["InternalName"]!=name || Convert.ToInt32(manifest["DalamudApiLevel"])!=15)throw new InvalidDataException("插件版本不兼容。");
            var identity = Guid.Empty;
            bool disabled = false;
            var previous = previousDirectory == null ? null : Path.Combine(previousDirectory,name+".json");
            if (File.Exists(previous))
            {
                try
                {
                    var installed = serializer.Deserialize<Dictionary<string,object>>(File.ReadAllText(previous));
                    if (installed != null && installed.TryGetValue("InternalName",out var internalName) && Equals(internalName,name) &&
                        installed.TryGetValue("WorkingPluginId",out var existing))
                    {
                        Guid.TryParse(existing as string,out identity);
                        disabled = installed.TryGetValue("Disabled", out var value) && Equals(value, true);
                    }
                }
                catch (ArgumentException) { } // A damaged manifest can be repaired from the verified package.
                catch (InvalidOperationException) { }
            }
            manifest["WorkingPluginId"]=(identity == Guid.Empty ? Guid.NewGuid() : identity).ToString("D");
            manifest["InstalledFromUrl"]=from;manifest["Disabled"]=disabled;manifest["Testing"]=false;
            File.WriteAllText(path,serializer.Serialize(manifest));
        }
        private bool InstalledFileMatches(string root,string name,string hash)
        {
            var file=Child(root,name);
            if(Matches(file,hash))return true;
            if(name!="Moniqi.Practice.json" || !File.Exists(file))return false;
            try
            {
                var manifest=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(file));
                return manifest != null && Equals(manifest["InternalName"],"Moniqi.Practice") && Equals(manifest["AssemblyVersion"],release.version) &&
                    Equals(manifest["ApplicableVersion"],release.ManifestGameVersion) && Equals(manifest["DalamudApiLevel"],15) &&
                    manifest.TryGetValue("WorkingPluginId",out var existing) && Guid.TryParse(existing as string,out var id) && id != Guid.Empty;
            }
            catch(ArgumentException){return false;} catch(InvalidOperationException){return false;} catch(KeyNotFoundException){return false;}
        }
        private async Task<string> Fetch(string address,string expected,IProgress<string> progress)
        {
            if (!Uri.TryCreate(address,UriKind.Absolute,out var uri) || uri.Scheme != "https" || uri.UserInfo.Length != 0) throw new ArgumentException("下载地址必须使用 HTTPS。");
            Directory.CreateDirectory(cache);
            var cached = Path.Combine(cache,expected+".package");
            if (Matches(cached,expected)) return cached;
            var part = cached+"."+Guid.NewGuid().ToString("N")+".part";
            try
            {
                using (var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(15)))
                using (var http = new HttpClient())
                using (var request = new HttpRequestMessage(HttpMethod.Get,uri))
                {
                    request.Headers.UserAgent.ParseAdd("Moniqi-PracticeConsole/1.0");
                    request.Headers.Accept.ParseAdd("application/octet-stream");
                    using (var response = await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token))
                {
                    response.EnsureSuccessStatusCode();
                    if(response.RequestMessage.RequestUri.Scheme!="https") throw new IOException("下载重定向未使用 HTTPS。");
                    using(var input=await response.Content.ReadAsStreamAsync()) using(var output=File.Create(part))
                    {
                        var buffer=new byte[81920]; int n; long total=0; long shown=0;
                        while((n=await input.ReadAsync(buffer,0,buffer.Length,timeout.Token))>0)
                        {
                            total+=n; if(total>128*1024*1024) throw new InvalidDataException("下载文件超过发布包上限。");
                            await output.WriteAsync(buffer,0,n,timeout.Token);
                            if(total-shown>=1048576){shown=total;progress.Report("正在下载 · "+(total/1048576)+" MiB");}
                        }
                    }
                }
                }
                if(!Matches(part,expected))throw new InvalidDataException("下载文件与发布清单不匹配。");
                if(File.Exists(cached))File.Replace(part,cached,null);else File.Move(part,cached);
                return cached;
            }
            finally {if(File.Exists(part))File.Delete(part);}
        }
        private static void MoveDirectory(string source,string target)
        {
            // Windows can temporarily hold newly extracted DLLs for scanning.
            for(int attempt=0;;attempt++)
            {
                try { Directory.Move(source,target); return; }
                catch(IOException e) when(attempt<12 && ((e.HResult & 0xffff)==5 || (e.HResult & 0xffff)==32 || (e.HResult & 0xffff)==33)) { Thread.Sleep(250); }
                catch(UnauthorizedAccessException) when(attempt<12) { Thread.Sleep(250); }
            }
        }
        private void Stage(string destination, Action<string> fill)
        {
            // Stage outside the loader's plugin/version discovery directories, on the same volume.
            var work=Directory.CreateDirectory(Path.Combine(profile,"moniqi-install")).FullName;
            var staging=Directory.CreateDirectory(Path.Combine(work,Guid.NewGuid().ToString("N"))).FullName;
            string backup=null;
            try
            {
                fill(staging);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                if(Directory.Exists(destination))
                {
                    backup=Path.Combine(work,"backup-"+Guid.NewGuid().ToString("N"));
                    MoveDirectory(destination,backup);
                }
                try {MoveDirectory(staging,destination);}
                catch {if(backup!=null&&!Directory.Exists(destination))MoveDirectory(backup,destination);throw;}
            }
            finally {if(Directory.Exists(staging) && Path.GetDirectoryName(staging)==work)Directory.Delete(staging,true);}
        }
    }
}

