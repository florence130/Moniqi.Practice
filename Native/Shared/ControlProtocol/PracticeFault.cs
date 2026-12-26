#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Moniqi.Control.Protocol
{
    // Only catalog entries and typed metadata may cross the copy/share boundary.
    // In particular, exception messages, room details and log lines are for local display only.
    public sealed class PracticeFault
    {
        private static readonly Dictionary<string, PracticeFault> Catalog = new Dictionary<string, PracticeFault>(StringComparer.Ordinal);
        public string Code { get; }
        public string Title { get; }
        public string Advice { get; }
        public string Summary => "[" + Code + "] " + Title;
        public string Message => Summary + "。" + Advice;

        private PracticeFault(string code, string title, string advice)
        {
            Code = "MQ-" + code;
            Title = title;
            Advice = advice;
            Catalog.Add(Code, this);
        }

        public static readonly PracticeFault Load = new("P101", "插件未能加载", "在对应的蓝月或橙月环境检查更新，重启练习客户端。仍失败时请查看本机 dalamud.log。");
        public static readonly PracticeFault Compatibility = new("P102", "练习环境未通过兼容检查", "核对游戏版本与登录入口，在「环境设置」检查更新。没有匹配版本时请等待适配。");
        public static readonly PracticeFault Initialize = new("P103", "插件初始化失败", "检查游戏与卫月版本，更新对应环境后重启练习客户端。");
        public static readonly PracticeFault GameBuild = new("P104", "国服游戏文件与练习版本不匹配", "请核对游戏版本和安装路径，更新对应练习组件后重启游戏。");
        public static readonly PracticeFault FrameworkBuild = new("P105", "卫月核心文件未通过版本校验", "请从帮手的蓝月或橙月登录入口更新对应环境并重启游戏。");
        public static readonly PracticeFault StructsBuild = new("P106", "FFXIVClientStructs.dll 与卫月不配套", "请通过对应登录入口更新整套卫月组件并重启游戏。");
        public static readonly PracticeFault PluginTarget = new("P107", "插件与当前卫月渠道不配套", "请从实际使用的蓝月或橙月登录入口重新安装对应插件并重启游戏。");
        public static readonly PracticeFault FrameworkDependency = new("P108", "卫月依赖文件缺失或接口不兼容", "请从原登录入口修复卫月组件并重启游戏。仍失败时请检查帮手更新。");
        public static readonly PracticeFault FrameworkVersion = new("P109", "当前卫月版本超出插件支持范围", "请在原登录入口检查卫月和帮手更新。");
        public static readonly PracticeFault Run = new("P201", "练习流程更新失败", "请确认队伍和当前阶段。若进度停滞，返回准备后重新选择起点。");
        public static readonly PracticeFault Simulation = new("P202", "战斗模拟更新失败", "本轮判定可能不完整。请先记录阶段和发生时机，再返回准备。");
        public static readonly PracticeFault Presentation = new("P203", "场地表现更新失败", "检查场地载入和演出。若反复出现，请结束本轮并重新入场。");
        public static readonly PracticeFault Music = new("P204", "战斗音乐同步失败", "请核对音乐与机制时序，持续异常时重新入场。");
        public static readonly PracticeFault Camera = new("P205", "观战镜头更新失败", "请退出观战并重新检查视角。");
        public static readonly PracticeFault Multiplayer = new("P206", "联机同步更新失败", "请确认房主和队员的版本一致，检查房间连接状态。");
        public static readonly PracticeFault Countdown = new("P207", "开场倒计时更新失败", "先核对游戏内倒计时。若未开战，请取消倒计时后重新就位。");
        public static readonly PracticeFault Panel = new("P208", "游戏内面板操作失败", "请确认场地和队伍状态，等当前操作结束后再选择。");
        public static readonly PracticeFault Control = new("P209", "插件控制服务异常", "请查看游戏内面板，核实练习状态后再连接控制台。");
        public static readonly PracticeFault Observation = new("P210", "无法读取练习状态", "操作结果可能未确认。请先核对游戏内状态，等连接恢复后再操作。");
        public static readonly PracticeFault CommandTimeout = new("P211", "等待练习操作完成超时", "请查看游戏内载入、职业和队伍状态，确认结果前不要重复提交。");
        public static readonly PracticeFault Native = new("P212", "游戏状态同步失败", "请暂停操作，确认角色及场地恢复正常。持续异常时退出练习并重启客户端。");

        public static readonly PracticeFault PipeOpen = new("C101", "无法连接练习插件", "确认已在对应登录环境启用塔塔露帮手，选择正确的游戏进程后重新连接。");
        public static readonly PracticeFault PipeLost = new("C102", "与练习插件的连接已中断", "确认游戏仍在运行，等待插件重载完成后重新连接。");
        public static readonly PracticeFault PipeTimeout = new("C103", "等待插件响应超时", "检查游戏是否仍在载入、插件是否已启用，稍后重新连接。");
        public static readonly PracticeFault PipeOwner = new("C104", "连接与所选游戏进程不符", "请重新选择对应的游戏进程，并确认没有其他窗口占用连接。");
        public static readonly PracticeFault Protocol = new("C105", "插件返回的控制数据无效", "请同时更新控制台和对应的插件，重启练习客户端后再连接。");
        public static readonly PracticeFault PipeAccess = new("C106", "无法访问本机控制连接", "确认控制台与游戏由同一用户以相同权限启动。");
        public static readonly PracticeFault Unconfirmed = new("C107", "命令结果尚未确认", "重连后只查询回执，不会重复执行。请先在游戏中确认操作结果。");
        public static readonly PracticeFault Stale = new("C108", "练习状态已变化", "请等待界面刷新，重新确认场地、职业或队伍后再操作。");
        public static readonly PracticeFault Rejected = new("C109", "当前状态不支持该操作", "请确认插件版本、操作权限与场地状态，等当前操作结束后再试。");
        public static readonly PracticeFault Command = new("C110", "练习操作未完成", "请查看当前操作提示，确认游戏内状态后再试。");
        public static readonly PracticeFault Busy = new("C111", "插件控制队列已满", "请停止连续提交，等待已发送的操作完成。");
        public static readonly PracticeFault Entry = new("C112", "未能进入练习场地", "确认角色已进入旅馆、未在切换地图，并检查职业与装备要求。");
        public static readonly PracticeFault Opening = new("C113", "练习起点或倒计时未能就绪", "确认职业、阵容和起点。联机时请等全队入场并同步，由房主开始倒计时。");
        public static readonly PracticeFault Job = new("C114", "练习职业切换失败", "请在准备阶段核对职业、等级和装备，等待技能队列空闲。");

        public static readonly PracticeFault Startup = new("D101", "控制台无法启动", "请将完整 Windows 包解压到可写目录，并检查本机缓存目录的读写权限。");
        public static readonly PracticeFault Desktop = new("D102", "控制台运行异常", "请记录刚才的操作，重新打开控制台并核对游戏内状态。");
        public static readonly PracticeFault Shortcut = new("D103", "无法创建登录快捷方式", "请选择可写的保存位置，确认旧快捷方式未被占用。");
        public static readonly PracticeFault Login = new("D104", "练习登录未能启动", "核对登录入口和国服游戏路径，在对应环境检查更新后重试。");
        public static readonly PracticeFault LocalLogin = new("D105", "本地练习环境启动失败", "核对游戏路径和蓝月组件，或使用蓝月登录、橙月登录。");
        public static readonly PracticeFault Inspect = new("D106", "游戏连接检查失败", "确认游戏进程仍在运行，检查程序权限并重新选择游戏窗口。");
        public static readonly PracticeFault Overlay = new("D107", "无法重载 Cactbot", "请确认 ACT 正在运行，检查本机 WebSocket 地址及 raidboss 悬浮窗。");
        public static readonly PracticeFault Check = new("U101", "检查更新失败", "请核对国服游戏路径和更新源，稍后在消息中心重新检查。");
        public static readonly PracticeFault Download = new("U102", "无法取得在线组件", "请检查网络和更新源。下载线路均不可用时，可使用完整 Windows 包。");
        public static readonly PracticeFault Integrity = new("U103", "组件数据或版本校验失败", "请确认游戏与登录环境匹配，重新获取完整包。请勿混用蓝月和橙月插件。");
        public static readonly PracticeFault Update = new("U104", "环境更新未完成", "检查当前登录环境、磁盘空间及文件占用，再运行「一键检查更新」。");
        public static readonly PracticeFault Write = new("U105", "文件访问被拒绝", "请使用可写目录，并检查文件占用和本机安全软件的拦截记录。");
        public static readonly PracticeFault Missing = new("U106", "找不到所需文件或目录", "请核对游戏路径，完整解压 Windows 包并保留同目录下的所有文件。");
        public static readonly PracticeFault Unsupported = new("U107", "当前游戏暂无匹配的练习包", "请确认选中了正确的国服客户端，等待对应版本适配。");
        public static readonly PracticeFault DownloadTimeout = new("U108", "等待在线组件超时", "请检查网络连接和更新源，稍后重试或使用完整 Windows 包。");

        public static readonly PracticeFault Host = new("R101", "创建房间失败", "请确认上一个房间已关闭，并检查房主填写的 IP。");
        public static readonly PracticeFault Listen = new("R102", "无法在指定 IP 上建房", "请检查网络连接，重新复制房主自己的 IP。同机双开请填 127.0.0.1。");
        public static readonly PracticeFault Invite = new("R103", "无法识别小队密钥", "请粘贴房主在模拟器里复制的完整小队密钥。UU 房间 ID 只在 UU 中使用。");
        public static readonly PracticeFault Join4 = new("R104", "连接房主超时", "请确认全队处于同一局域网、UU 房间或 Radmin 网络，使用最新密钥并检查防火墙是否允许游戏联网。");
        public static readonly PracticeFault Join6 = new("R105", "连接 IPv6 房主超时", "确认双方 IPv6 可达，房主的路由器与电脑允许 TCP 入站。地址变化后需重新建房。");
        public static readonly PracticeFault HostSilent = new("R106", "已建立连接，房主未应答", "请房主确认仍在线，然后重新分享当前小队密钥。");
        public static readonly PracticeFault Mapping = new("R107", "未能建立 UPnP 映射", "检查路由器 UPnP、宽带公网 IPv4 和端口占用。也可改用手动映射或 IPv6 直连。");
        public static readonly PracticeFault Renewal = new("R108", "公网映射续租失败", "旧邀请码可能已失效。已连接的队员可继续练习，本轮结束后请重新建房。");
        public static readonly PracticeFault Cleanup = new("R109", "未能确认临时映射已移除", "请在路由器中检查并关闭本房间遗留的 Moniqi 规则。");
        public static readonly PracticeFault Address6 = new("R110", "所选 IPv6 地址不可用", "请重新检测本机地址。地址变更时，请在本轮结束后重新建房。");
        public static readonly PracticeFault RoomStart = new("R111", "房间开场检查未通过", "核对插件版本和站位，确认所有队员均在旅馆且已就绪。");
        public static readonly PracticeFault Disconnect = new("R112", "房间连接中断", "请检查房主状态和网络，等待自动重连。房间已关闭时请使用新密钥。");
        public static readonly PracticeFault Refused = new("R113", "房间拒绝了连接", "请确认房间仍开放、有空位且允许加入，再向房主索取当前小队密钥。");
        public static readonly PracticeFault Relay = new("R114", "暂时连不上房间服务", "请检查网络并稍后重试，或请房主在高级选项中使用直连。");

        public static PracticeFault? Find(string? code) =>
            code != null && Catalog.TryGetValue(code, out var fault) ? fault : null;

        public static PracticeFault? Prefix(string? text) =>
            text != null && text.Length >= 10 && text[0] == '[' && text[8] == ']' && text[9] == ' '
                ? Find(text.Substring(1, 7)) : null;

        public string WithDetail(string? localDetail) =>
            string.IsNullOrWhiteSpace(localDetail) ? Message : "[" + Code + "] " + localDetail;

        public static PracticeFault ForCommand(string? action) => action switch
        {
            "createRoom" => Host, "joinRoom" or "leaveRoom" => Stale, "roomStart" => RoomStart,
            "enter" => Entry, "start" or "jump" or "restart" or "pull" => Opening,
            "setPracticeJob" or "equipPracticeGearset" => Job, _ => Command
        };

        public DiagnosticSnapshot Stamp(Exception? error = null) => new DiagnosticSnapshot
        {
            code = Code, utcTicks = DateTime.UtcNow.Ticks, hresult = error?.GetBaseException().HResult ?? 0
        };

        public string Report(DiagnosticSnapshot incident, string? consoleVersion, string? pluginVersion,
            string? framework, string? pluginBuildId)
        {
            var report = new StringBuilder("塔塔露帮手 · 错误报告").AppendLine().AppendLine(Summary);
            if (incident.utcTicks > 0 && incident.utcTicks <= DateTime.MaxValue.Ticks)
                report.AppendLine("时间  " + new DateTime(incident.utcTicks, DateTimeKind.Utc).ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture));
            if (Version.TryParse(consoleVersion, out var desktop)) report.AppendLine("控制台  " + desktop);
            if (Version.TryParse(pluginVersion, out var plugin)) report.AppendLine("插件  " + plugin);
            if (framework == "blue" || framework == "soil") report.AppendLine("练习环境  " + (framework == "soil" ? "橙月" : "蓝月"));
            if (Guid.TryParseExact(pluginBuildId, "D", out var build)) report.AppendLine("插件构建  " + build.ToString("D"));
            if (incident.hresult != 0) report.AppendLine("HRESULT  0x" + incident.hresult.ToString("X8", CultureInfo.InvariantCulture));
            return report.Append("处理建议  ").Append(Advice).ToString();
        }
    }
}
