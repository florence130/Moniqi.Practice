using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Moniqi.Control.Protocol;
using static Moniqi.PracticeAct.CombatData;

namespace Moniqi.Desktop
{
    internal sealed class ActOverlays
    {
        private bool sending, active, reload;
        private int providerGeneration;
        internal Func<string, bool> AcceptEndpoint { get; set; }
        private readonly ActMiniParse mini = new ActMiniParse();
        private Action pending;
        private DateTime retryInstall;

        private static string Zone(uint id, string duty) => id switch
        {
            733 => "The Unending Coil of Bahamut (Ultimate)", 777 => "The Weapon's Refrain (Ultimate)",
            887 => "The Epic of Alexander (Ultimate)", 968 => "Dragonsong's Reprise (Ultimate)",
            1122 => "The Omega Protocol (Ultimate)", 1238 => "Futures Rewritten (Ultimate)",
            1363 => "Dancing Mad (Ultimate)", _ => string.IsNullOrWhiteSpace(duty) ? "Practice " + id : duty
        };
        private int serial, previewRevision;
        private DateTime next, previewUntil;
        private string lastScope, installedEndpoint;
        internal bool PreviewActive => DateTime.UtcNow < previewUntil;
        internal event Action<string> Status;
        internal event Action<PanelFrame> Display;
        internal string Installation { set => mini.Installation = value; }
        internal bool DesktopOnly { get; set; }
        internal bool KeepPreviewVisible { get; set; }

        internal static bool InPull(RuntimeSnapshot snapshot) =>
            snapshot?.state is "running" or "paused" && !snapshot.dutyComplete && snapshot.damageMeter?.finished != true;

        internal sealed class Clock
        {
            public float seconds;
            public bool paused;
            public string phase;
            public PracticeCue[] items;
        }

        internal sealed class PanelFrame
        {
            internal Clock Timeline;
            internal Dictionary<string, object> Meter;
            internal bool Preview, ActTimeline, ActMeter, LocalMeter;
        }

        internal static Clock Timeline(RuntimeSnapshot snapshot, bool preview)
        {
            if (preview) return new Clock { phase = "时间轴预览", seconds = 10, items = new[] {
                new PracticeCue { from = 9, until = 12, title = "分散站位" }, new PracticeCue { from = 15, until = 19, title = "集合分摊" } } };
            var sheet = snapshot.cues;
            var stage = snapshot.damageMeter?.phase;
            var phase = PracticeEntry.ForStage(snapshot.dutyId, stage)?.Label ??
                snapshot.duties?.FirstOrDefault(d => d?.id == snapshot.dutyId)?.phases?.FirstOrDefault(p => p?.id == snapshot.phaseId)?.name;
            return new Clock { seconds = sheet?.seconds ?? snapshot.elapsed, paused = snapshot.state == "paused", phase = phase ?? stage ?? "练习",
                items = sheet?.items ?? (snapshot.teaching == null ? Array.Empty<PracticeCue>() : new[] {
                    new PracticeCue { from = snapshot.elapsed, until = snapshot.elapsed, title = snapshot.teaching.title, instruction = snapshot.teaching.instruction } }) };
        }

        internal void TriggerPreview(TimeSpan duration)
        {
            previewUntil = DateTime.UtcNow.Add(duration);
            previewRevision++;
            next = default;
            nextProbe = default;
            probeScope = null;
        }

        internal void CheckPanels() => TriggerPreview(TimeSpan.FromSeconds(25));
        internal void StopPreview() => previewUntil = default;

        internal void SwitchProvider()
        {
            providerGeneration++;
            mini.Publish(null);
            pending = null;
            sampling = previous = null;
            lastScope = installedEndpoint = probeScope = null;
            active = reload = false;
            next = retryInstall = default;
            StopPreview();
        }

        internal static object[] Party(RuntimeSnapshot snapshot) => BuildParty(snapshot, null);

        private static object[] BuildParty(RuntimeSnapshot snapshot, Dictionary<string, string> roomIds)
        {
            var seats = new HashSet<int>();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var members = new List<object>();
            bool local = false;
            foreach (var actor in (snapshot.actors ?? Array.Empty<ActorSnapshot>())
                .Where(a => a != null && a.role >= 0 && a.role < Seats.Length && (a.kind == "player" || a.kind == "peer" || a.kind == "bot"))
                .OrderBy(a => a.kind == "player" ? 0 : a.kind == "peer" ? 1 : 2).ThenBy(a => a.role))
            {
                bool player = RoomDisplay.IsSelf(snapshot, actor.role, actor.kind == "player");
                var id = (actor.id ?? "").Replace("actor:", "").ToUpperInvariant();
                if ((player && local) || seats.Contains(actor.role) || id.Length != 8 || id == "00000000" || id == "E0000000" ||
                    !uint.TryParse(id, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _) || !ids.Add(id)) continue;
                seats.Add(actor.role);
                local |= player;
                var seat = Seats[actor.role];
                var display = RoomDisplay.Name(snapshot, actor.role, actor.name, seat);
                var name = string.IsNullOrWhiteSpace(display) ? seat : display.Trim().Replace('|', ' ').Replace('\r', ' ').Replace('\n', ' ');
                while (!names.Add(name)) name += " · " + seat;
                var job = player && snapshot.practiceJob?.effectiveJob > 0 ? snapshot.practiceJob.effectiveJob : actor.classJob;
                if (RoomDisplay.InRoom(snapshot))
                {
                    // Deduplicate native actors first. ACT uses the same synthetic seat ID on both clients.
                    var seatId = (0x10FFFF01 + actor.role).ToString("X8");
                    if (roomIds != null) roomIds[id] = seatId;
                    id = seatId;
                }
                members.Add(new { id, name, job, player, seat, actor.hp, actor.maxHp });
            }
            return members.ToArray();
        }

        // Match RaidbossLog.Translate. Keep one slot per event so the overlay cursor stays aligned.
        private static string RoomLine(string line, Dictionary<string, string> seats, HashSet<string> enemies)
        {
            if (string.IsNullOrEmpty(line)) return "";
            var fields = line.Split('|');
            (int first, int second, bool named, int length) = fields[0] switch
            {
                "20" => (2, 6, true, 14), "21" or "22" => (2, 6, true, 48),
                "25" => (2, 4, true, 7), "34" => (2, 4, true, 8), "35" => (2, 4, true, 10),
                "26" or "30" => (5, 7, true, 13), "27" => (2, 0, true, 9),
                "263" => (2, 0, false, 9), "271" => (2, 0, false, 10), "273" => (2, 0, false, 9),
                _ => (0, 0, false, 0)
            };
            if (fields.Length != length || fields[length - 1] != "") return "";
            void ReplaceActor(int index)
            {
                var id = fields[index];
                if (seats.TryGetValue(id, out var seat)) fields[index] = seat;
                // BattleCharas assigns packet-spawned enemies 0x4000FE00 + a byte slot.
                // A queued event may outlive that enemy's snapshot.
                else if (enemies.Contains(id) || (id.Length == 8 && id.StartsWith("4000FE", StringComparison.OrdinalIgnoreCase) &&
                    uint.TryParse(id, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _))) return;
                else if (id != "00000000") fields[index] = "E0000000";
                // MoniqiTimeline resolves display names from the sanitized party, even for duplicate aliases.
                if (named) fields[index + 1] = "";
            }
            ReplaceActor(first);
            if (second != 0) ReplaceActor(second);
            return string.Join("|", fields);
        }

        internal static object RaidbossPayload(RuntimeSnapshot snapshot, RaidbossEvents feed)
        {
            var room = RoomDisplay.InRoom(snapshot);
            var ids = room ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : null;
            var party = BuildParty(snapshot, ids);
            // Private practice scene records have no ACT equivalent. Preserve cursor offsets.
            var lines = feed.lines ?? Array.Empty<string>();
            if (Array.Exists(lines, line => line?.StartsWith("M", StringComparison.Ordinal) == true))
                lines = Array.ConvertAll(lines, line => line?.StartsWith("M", StringComparison.Ordinal) == true ? "" : line);
            if (room)
            {
                var enemies = new HashSet<string>((snapshot.actors ?? Array.Empty<ActorSnapshot>())
                    .Where(a => a?.kind == "enemy" && !string.IsNullOrEmpty(a.id))
                    .Select(a => a.id.Replace("actor:", "")), StringComparer.OrdinalIgnoreCase);
                lines = Array.ConvertAll(lines, line => RoomLine(line, ids, enemies));
            }
            return new { session = snapshot.runtimeId + "/" + feed.run, feed.zone, zoneName = Zone(feed.zone, snapshot.dutyId), feed.last, lines, room, party, paused = snapshot.state == "paused" };
        }

        internal static Dictionary<string, object> Meter(RuntimeSnapshot snapshot)
        {
            if (snapshot == null) return null;
            var meter = snapshot.damageMeter;
            var entries = new List<MeterEntry>();
            if (meter?.rows != null && meter.rows.Length > 0)
            {
                foreach (var row in meter.rows)
                {
                    if (row == null || row.role < 0 || row.role > Seats.Length) continue;
                    if (row.role == Seats.Length) { entries.Add(new MeterEntry { Role = row.role, Damage = row.damage, Name = "LB" }); continue; }
                    var actor = snapshot.actors?.FirstOrDefault(a => a?.role == row.role && a.kind != "enemy");
                    entries.Add(new MeterEntry { Role = row.role, Job = row.job, Player = RoomDisplay.IsSelf(snapshot, row.role, row.player), Damage = row.damage, Name = RoomDisplay.Name(snapshot, row.role, actor?.name, Seats[row.role]) });
                }
            }
            else if (snapshot.actors != null)
            {
                foreach (var actor in snapshot.actors.Where(a => a != null && a.role >= 0 && a.role < Seats.Length && a.kind != "enemy"))
                {
                    bool isPlayer = RoomDisplay.IsSelf(snapshot, actor.role, actor.kind == "player");
                    int job = isPlayer && snapshot.practiceJob?.effectiveJob > 0 ? snapshot.practiceJob.effectiveJob : actor.classJob;
                    entries.Add(new MeterEntry { Role = actor.role, Job = job, Player = isPlayer, Damage = 0, Name = RoomDisplay.Name(snapshot, actor.role, actor.name, Seats[actor.role]) });
                }
            }
            if (entries.Count == 0) return null;
            var seconds = meter?.seconds ?? snapshot.elapsed;
            var zoneName = Zone(snapshot.raidboss?.zone ?? 0, snapshot.dutyId);
            bool active = snapshot.state == "running" && meter?.finished != true;
            return BuildCombatData(entries, seconds, zoneName + " · 全程", zoneName, active, minimumHits: entries.Sum(e => e.Damage) > 0 ? 1 : 0);
        }

        private static Dictionary<string, object> OverlayMeter(RuntimeSnapshot snapshot, bool preview, LastRunSnapshot fallbackRun, string preset)
        {
            var meter = preview ? PreviewMeter(snapshot, fallbackRun) : Meter(snapshot);
            return ForSkin(meter, preset);
        }

        private static Dictionary<string, object> PreviewMeter(RuntimeSnapshot snapshot, LastRunSnapshot fallbackRun)
        {
            var entries = new List<MeterEntry>();
            if (fallbackRun?.rows != null && fallbackRun.rows.Length > 0)
            {
                foreach (var row in fallbackRun.rows)
                {
                    if (row == null || row.role < 0 || row.role >= Seats.Length) continue;
                    entries.Add(new MeterEntry { Role = row.role, Job = row.job, Player = row.player, Damage = Math.Max(150000L, row.damage), Name = Seats[row.role] });
                }
                if (entries.Count > 0)
                {
                    var label = string.Join(" ", new[] { fallbackRun.duty, fallbackRun.phase }.Where(s => !string.IsNullOrWhiteSpace(s)));
                    return BuildCombatData(entries, Math.Max(15, fallbackRun.seconds),
                        "练习预览 · " + (string.IsNullOrWhiteSpace(label) ? "上局战绩" : label),
                        string.IsNullOrWhiteSpace(fallbackRun.duty) ? "塔塔露练习场" : fallbackRun.duty,
                        isActive: true, minimumHits: entries.Count);
                }
            }
            int playerRole = snapshot?.playerRoleOverride >= 0 && snapshot.playerRoleOverride < Seats.Length ? snapshot.playerRoleOverride : 7;
            int playerJob = snapshot?.practiceJob?.effectiveJob >= 19 && snapshot.practiceJob.effectiveJob <= 42 ? snapshot.practiceJob.effectiveJob : 27;
            for (int i = 0; i < Seats.Length; i++)
            {
                var seatCfg = snapshot?.partySetup?.ElementAtOrDefault(i);
                var actor = snapshot?.actors?.FirstOrDefault(a => a?.role == i && a.kind != "enemy");
                bool isPlayer = RoomDisplay.IsSelf(snapshot, i, seatCfg?.player == true || actor?.kind == "player" || (snapshot?.partySetup == null && i == playerRole));
                int job = isPlayer ? playerJob : seatCfg?.job >= 19 ? seatCfg.job : actor?.classJob >= 19 ? actor.classJob : DefaultPreviewJobs[i];
                entries.Add(new MeterEntry { Role = i, Job = job, Player = isPlayer, Damage = DefaultPreviewDamages[i], Name = RoomDisplay.Name(snapshot, i, actor?.name ?? Seats[i], Seats[i]) });
            }
            var zone = snapshot != null ? Zone(snapshot.raidboss?.zone ?? 0, snapshot.dutyId) : "塔塔露练习场";
            return BuildCombatData(entries, 60, "练习预览 · 样式测试", zone, isActive: true, minimumHits: 8);
        }

        private OverlayConnection.Probe sampling, previous;
        private DateTime nextProbe;
        private string probeScope;

        private async Task EnsureRaidbossAsync(string endpoint)
        {
            // Both distributions resolve the configured user directory before enumerating files.
            // Query an empty namespace so large raidboss trigger collections never cross the socket.
            var request = ++serial;
            var user = await OverlayConnection.Call(endpoint, new { call = "cactbotLoadUser", source = "",
                overlayName = "MoniqiDirectoryProbe", rseq = request }, request, CancellationToken.None);
            var changed = PracticeOverlayFiles.InstallRaidboss(user);
            reload = changed || endpoint == installedEndpoint && reload;
            installedEndpoint = endpoint;
            retryInstall = DateTime.UtcNow.AddSeconds(15);
        }

        internal async Task<string> ReloadRaidbossAsync(string endpoint)
        {
            try
            {
                // ACT can be switched from Cafe to DieMoe on the same loopback endpoint.
                await EnsureRaidbossAsync(endpoint);
                int id = ++serial;
                await OverlayConnection.Call(endpoint, new { call = "cactbotReloadOverlays", rseq = id }, id, CancellationToken.None);
                if (endpoint == installedEndpoint) reload = false;
                probeScope = null;
                // A reload acknowledgement comes from ACT, not the raidboss page.
                // Poll only on explicit reload, without starting a fake encounter.
                for (int attempt = 0; attempt < 3; ++attempt)
                {
                    await Task.Delay(550);
                    var probe = new OverlayConnection.Probe { WantRaidboss = true };
                    var sequence = ++serial;
                    await OverlayConnection.Call(endpoint, new { call = "broadcast", source = "Moniqi.Practice.v1",
                        rseq = sequence, msg = new { probe = probe.Id } }, sequence, CancellationToken.None, probe);
                    for (int i = 0; i < 25 && !probe.Finished && !probe.HasRaidboss; ++i) await Task.Delay(50);
                    if (!probe.HasRaidboss) continue;
                    if (probe.NoDispatch) return "raidboss 已连接，但当前页面无法分发日志，请更新 cactbot。";
                    return "raidboss 已回应。选择「cactbot 技能提醒」后开局，下方会显示读条解析结果。语音需在 raidboss 中开启。";
                }
                return "OverlayPlugin 已连接，但 raidboss 未回应。请确认 ACT 已打开 raidboss 悬浮窗，再重载。";
            }
            catch (Exception ex) { return "重载请求未确认，请检查 ACT 和 cactbot · " + ex.GetBaseException().Message; }
        }

        private OverlayConnection.Probe Sample(string scope, bool meter, bool timeline, bool voice)
        {
            if (scope != probeScope)
            {
                probeScope = scope;
                previous = sampling = null;
                nextProbe = default;
            }
            if (sampling?.Finished == true) { previous = sampling; sampling = null; }
            if (scope.Length == 0 || sampling != null || DateTime.UtcNow < nextProbe) return null;
            nextProbe = DateTime.UtcNow.AddSeconds(5);
            return sampling = new OverlayConnection.Probe { WantMeter = meter, WantTimeline = timeline, WantAlerts = voice };
        }

        private string PageStatus(bool dps, bool timeline, bool voice, bool hasEvents, string style, bool hasMeter, bool previewing)
        {
            var parts = new List<string>();
            if (dps)
            {
                var meter = sampling?.MeterStyle != null ? sampling : previous;
                if (!hasMeter) parts.Add("暂无练习伤害数据");
                else if (style == "MopiMopi2" && !previewing) parts.Add("练习仅统计累计伤害和 DPS，未统计治疗和单次峰值");
                if (meter == null) parts.Add("等待 DPS 窗口回应");
                else if (meter.MeterStyle == null) parts.Add("未收到所选 DPS 窗口的回应。接入所选 ACT 后可自动打开。");
                else if (meter.MeterStyle != (style ?? "custom")) parts.Add("当前 DPS 窗口与所选样式不符。");
                else if (meter.Streaming) parts.Add("DPS " + meter.MeterStyle + (previewing ? " 样式已实时切换并推送预览" : " 已连接并发送练习数据"));
                else parts.Add("DPS " + meter.MeterStyle + (meter.Rendered ? (previewing ? $" 样式已切换（预览 {meter.Rows} 行）" : $" 本地表已绘制 {meter.Rows} 行") : " 页面已回应，等待数据流连接"));
            }
            if (timeline || voice)
            {
                var page = sampling?.HasRaidboss == true && (!timeline || sampling.Timeline) && (!voice || sampling.Alerts) ? sampling : previous;
                if (voice && !hasEvents) parts.Add("当前无战斗事件可发送");
                if (page == null) parts.Add("等待 raidboss 回应");
                else if (!page.HasRaidboss) parts.Add("raidboss 未回应，请重载 raidboss 窗口");
                else
                {
                    if (timeline) parts.Add(page.Timeline ? "raidboss 时间轴已启用" : "未收到时间轴启用回执，请检查或重载 raidboss 时间轴窗口");
                    if (voice) parts.Add(RaidbossStatus(page, hasEvents));
                }
            }
            return string.Join(" · ", parts);
        }

        internal static string RaidbossStatus(OverlayConnection.Probe page, bool hasEvents)
        {
            if (!page.Alerts && page.NoDispatch) return "raidboss 无法分发事件，请更新 cactbot 并重载";
            if (!page.Alerts) return "未收到提醒启用回执，请检查或重载 raidboss 提醒窗口";
            var status = page.WaitingParty && page.Lines == 0 ? "raidboss 等待队伍与主控角色信息" :
                !hasEvents ? "raidboss 提醒已启用" :
                !page.ParserReceipt ? $"已分发 {page.Lines} 条，当前脚本未提供解析回执" :
                page.Casts == 0 ? "raidboss 等待首个读条" :
                page.Parsed == 0 ? $"已分发 {page.Casts} 次读条，raidboss 暂未解析，请检查副本触发器并重载" :
                $"raidboss 已解析 {page.Parsed}/{page.Casts} 次练习读条";
            return page.Muted ? status + " · 音频或语音已关闭" : status;
        }

        internal async void Observe(RuntimeSnapshot snapshot, string endpoint, bool timeline, bool dps, bool voice, string style = null, string pageId = null, LastRunSnapshot fallbackRun = null)
        {
            bool livePull = InPull(snapshot);
            if (livePull) StopPreview();
            bool previewDps = !livePull && PreviewActive && (dps || timeline);
            bool live = livePull && (timeline || dps || voice) || previewDps;
            var preset = PracticeOverlayFiles.BroadcastStyle(style);
            bool requestedTimeline = timeline, requestedMeter = dps;
            var clock = timeline && live ? Timeline(snapshot, previewDps) : null;
            var meter = dps && live ? OverlayMeter(snapshot, previewDps, fallbackRun, preset) : null;
            bool local = DesktopOnly;
            if (local) { dps = timeline = false; live = livePull && voice; }
            string scope = livePull
                ? string.Join("/", snapshot.runtimeId, snapshot.dutyId, snapshot.cues?.runId, snapshot.raidboss?.run, timeline, dps, voice, endpoint, preset ?? pageId)
                : previewDps
                    ? string.Join("/", "preview", previewRevision, snapshot?.runtimeId ?? "idle", timeline, dps, endpoint, preset ?? pageId)
                    : "";
            // A visible drawing can be acknowledged before the other page replies.
            var drawing = !local && scope == probeScope ? sampling : null;
            var prior = !local && scope == probeScope && drawing?.Finished != true ? previous : null;
            bool dedicated = drawing?.DedicatedMeter == true || prior?.DedicatedMeter == true;
            bool handoff = !previewDps || !KeepPreviewVisible;
            Display?.Invoke(new PanelFrame { Timeline = clock, Meter = meter, Preview = previewDps,
                ActTimeline = handoff && (drawing?.TimelineDrawn == true || prior?.TimelineDrawn == true),
                ActMeter = dedicated, LocalMeter = local });
            if (sending) { pending = () => Observe(snapshot, endpoint, requestedTimeline, requestedMeter, voice, style, pageId, fallbackRun); return; }
            if (local) { clock = null; meter = null; }
            // A DPS or speech test never installs or reloads a raidboss script.
            bool install = voice && DateTime.UtcNow >= retryInstall &&
                (endpoint != installedEndpoint || livePull && previous != null && !previous.HasRaidboss);
            if (!live || !dps) mini.Publish(null);
            if ((!active && !live && !install) || (scope == lastScope && DateTime.UtcNow < next)) return;
            sending = true;
            int generation = providerGeneration;
            try
            {
                if (AcceptEndpoint?.Invoke(endpoint) == false)
                {
                    active = false;
                    mini.Publish(null);
                    lastScope = scope;
                    next = DateTime.UtcNow.AddSeconds(2);
                    Status?.Invoke(dps && live ? "所选 ACT 的 DPS 页面未连接。" : "");
                    return;
                }
                string warning = null;
                if (install) try
                {
                    await EnsureRaidbossAsync(endpoint);
                    if (generation != providerGeneration) return;
                    if (!live && !active) { Status?.Invoke(reload ? "已安装，请重载 ACT 的 raidboss" : "已检查 raidboss 脚本，等待练习时确认页面"); return; }
                }
                catch (Exception ex)
                {
                    retryInstall = DateTime.UtcNow.AddSeconds(15);
                    warning = "raidboss 安装失败 · " + ex.GetBaseException().Message;
                    if (!active && !live) { Status?.Invoke(warning); return; }
                }
                object raidboss = null;
                if (livePull && voice && snapshot.raidboss is RaidbossEvents feed && !string.IsNullOrWhiteSpace(feed.run) && feed.lines != null)
                {
                    raidboss = RaidbossPayload(snapshot, feed);
                }
                bool inCombat = previewDps || (snapshot?.state == "running" && snapshot.damageMeter?.finished != true);
                var miniPort = mini.Publish(meter, preset, inCombat);
                var probe = Sample(live ? scope : "", dps, live && timeline, livePull && voice);
                var msg = new Dictionary<string, object> {
                    ["active"] = live, ["scope"] = scope, ["voice"] = livePull && voice, ["paused"] = livePull && snapshot?.state == "paused",
                    ["raidboss"] = raidboss, ["timeline"] = clock, ["meter"] = meter, ["miniPort"] = miniPort, ["miniReady"] = mini.Connected,
                    ["preview"] = previewDps
                };
                msg["style"] = preset ?? "custom";
                msg["matchStyle"] = true;
                if (preset == null) msg["page"] = pageId;
                if (probe != null) msg["probe"] = probe.Id;
                var id = ++serial;
                await OverlayConnection.Call(endpoint, new { call = "broadcast", source = "Moniqi.Practice.v1", rseq = id, msg }, id, CancellationToken.None, probe);
                if (generation != providerGeneration) return;
                active = live; lastScope = scope; next = DateTime.UtcNow.AddMilliseconds(livePull && voice ? 150 : 350);
                bool events = raidboss != null && snapshot.raidboss.last > 0 && snapshot.raidboss.lines?.Length > 0;
                var status = live ? PageStatus(dps, live && timeline, livePull && voice, events, preset, meter != null, previewDps) : "";
                if (reload && (timeline || voice) && sampling?.HasRaidboss != true && previous == null)
                    status = "脚本已更新，请重载 raidboss · " + status;
                Status?.Invoke(warning == null ? status : warning + " · " + status);
            }
            catch (Exception ex)
            {
                if (generation != providerGeneration) return;
                if (installedEndpoint == endpoint) installedEndpoint = null;
                probeScope = null;
                lastScope = scope;
                next = DateTime.UtcNow.AddSeconds(3);
                Status?.Invoke("悬浮窗连接失败 · " + ex.GetBaseException().Message);
            }
            finally { sending = false; var follow = pending; pending = null; follow?.Invoke(); }
        }
    }
}
