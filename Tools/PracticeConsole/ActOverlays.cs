using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    internal sealed class ActOverlays
    {
        private static readonly string[] Jobs = "PLD MNK WAR DRG BRD WHM BLM ACN SMN SCH ROG NIN MCH DRK AST SAM RDM BLU GNB DNC RPR SGE VPR PCT".Split(' ');
        private static readonly string[] Seats = "MT ST H1 H2 D1 D2 D3 D4".Split(' ');
        private bool sending, active, reload;
        private readonly ActMiniParse mini = new ActMiniParse();
        private Action pending;
        private DateTime retryInstall;

        private static string Job(int id) => id >= 19 && id <= 42 ? Jobs[id - 19] : "";
        private static string Zone(uint id, string duty) => id switch
        {
            733 => "The Unending Coil of Bahamut (Ultimate)", 777 => "The Weapon's Refrain (Ultimate)",
            887 => "The Epic of Alexander (Ultimate)", 968 => "Dragonsong's Reprise (Ultimate)",
            1122 => "The Omega Protocol (Ultimate)", 1238 => "Futures Rewritten (Ultimate)",
            1363 => "Dancing Mad (Ultimate)", _ => string.IsNullOrWhiteSpace(duty) ? "Practice " + id : duty
        };
        private int serial;
        private DateTime next;
        private string lastScope, installedEndpoint;
        internal event Action<string> Status;

        internal static object[] Party(RuntimeSnapshot snapshot)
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
                bool player = actor.kind == "player";
                var id = (actor.id ?? "").Replace("actor:", "").ToUpperInvariant();
                if ((player && local) || seats.Contains(actor.role) || id.Length != 8 || id == "00000000" || id == "E0000000" ||
                    !uint.TryParse(id, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _) || !ids.Add(id)) continue;
                seats.Add(actor.role);
                local |= player;
                var seat = Seats[actor.role];
                var name = string.IsNullOrWhiteSpace(actor.name) ? seat : actor.name.Trim().Replace('|', ' ').Replace('\r', ' ').Replace('\n', ' ');
                while (!names.Add(name)) name += " · " + seat;
                var job = player && snapshot.practiceJob?.effectiveJob > 0 ? snapshot.practiceJob.effectiveJob : actor.classJob;
                members.Add(new { id, name, job, player, seat, actor.hp, actor.maxHp });
            }
            return members.ToArray();
        }

        internal static object Meter(RuntimeSnapshot snapshot)
        {
            var meter = snapshot.damageMeter;
            if (meter?.rows == null) return null;
            var members = new Dictionary<string, object>();
            double seconds = Math.Max(0, meter.seconds);
            string Dps(long damage) => (seconds > 0 ? damage / seconds : 0).ToString("F2", CultureInfo.InvariantCulture);
            var rows = meter.rows.Where(r => r != null && r.role >= 0 && r.role < Seats.Length).OrderByDescending(r => r.damage).ToArray();
            var total = rows.Sum(r => r.damage);
            var duration = ((int)seconds / 60).ToString("D2") + ":" + ((int)seconds % 60).ToString("D2");
            var elapsed = ((int)seconds).ToString(CultureInfo.InvariantCulture);
            foreach (var row in rows)
            {
                var actor = snapshot.actors?.FirstOrDefault(a => a?.role == row.role && a.kind != "enemy");
                var name = row.player ? "YOU" : string.IsNullOrWhiteSpace(actor?.name) ? Seats[row.role] : actor.name;
                if (members.ContainsKey(name) || (!row.player && name == "YOU")) name += " · " + Seats[row.role];
                var dps = Dps(row.damage);
                while (members.ContainsKey(name)) name += " · " + Seats[row.role];
                members.Add(name, new Dictionary<string, string> {
                    ["name"] = name, ["Job"] = Job(row.job), ["duration"] = duration, ["DURATION"] = elapsed,
                    ["damage"] = row.damage.ToString(CultureInfo.InvariantCulture), ["damage%"] = (total == 0 ? 0 : 100d * row.damage / total).ToString("F0", CultureInfo.InvariantCulture) + "%",
                    ["encdps"] = dps, ["ENCDPS"] = dps, ["dps"] = dps, ["DPS"] = dps, ["maxhit"] = "",
                    ["ENCHPS"] = "0", ["enchps"] = "0", ["healed"] = "0", ["deaths"] = "0", ["swings"] = "0", ["hits"] = "0"
                });
            }
            var title = "练习 · " + (string.IsNullOrEmpty(meter.phase) ? snapshot.phaseId : meter.phase);

            return new { type = "CombatData", Encounter = new { title, DURATION = elapsed, ENCHPS = "0", enchps = "0", healed = "0", CurrentZoneName = snapshot.dutyId, duration, damage = total.ToString(CultureInfo.InvariantCulture), encdps = Dps(total), ENCDPS = Dps(total) }, Combatant = members, isActive = snapshot.state == "running" && !meter.finished };
        }

        private OverlayConnection.Probe sampling, previous;
        private DateTime nextProbe;
        private string probeScope;

        internal async Task<string> ReloadRaidbossAsync(string endpoint)
        {
            try
            {
                int id = ++serial;
                await OverlayConnection.Call(endpoint, new { call = "cactbotReloadOverlays", rseq = id }, id, CancellationToken.None);
                if (endpoint == installedEndpoint) reload = false;
                probeScope = null;
                return "ACT 已接受 cactbot 悬浮窗重载请求，请在练习中确认 raidboss 回执。";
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

        private string PageStatus(bool dps, bool timeline, bool voice, bool hasEvents, string style, bool hasMeter)
        {
            var parts = new List<string>();
            if (dps)
            {
                var meter = sampling?.MeterStyle != null ? sampling : previous;
                if (!hasMeter) parts.Add("暂无练习伤害数据");
                if (meter == null) parts.Add("等待 DPS 窗口回应");
                else if (meter.MeterStyle == null) parts.Add("DPS 未回应，请重载 DPS 窗口");
                else if (meter.MeterStyle != (style ?? "custom")) parts.Add("DPS 样式不符，请重新加载所选地址");
                else if (meter.Streaming) parts.Add("DPS " + meter.MeterStyle + " 已发送练习数据，网页绘制未确认");
                else parts.Add("DPS " + meter.MeterStyle + (meter.Rendered ? $" 本地表已绘制 {meter.Rows} 行" : " 页面已回应，未确认绘制"));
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
                    if (voice) parts.Add(!page.Alerts ? "未收到提醒启用回执，请检查或重载 raidboss 提醒窗口" : !hasEvents ? "raidboss 提醒已启用" :
                        $"raidboss 本局已分发 {page.Lines} 条，未验证音频");
                }
            }
            return string.Join(" · ", parts);
        }
        internal async void Observe(RuntimeSnapshot snapshot, string endpoint, bool timeline, bool dps, bool voice, string style = null, string pageId = null)
        {
            if (sending) { pending = () => Observe(snapshot, endpoint, timeline, dps, voice, style, pageId); return; }
            bool live = (snapshot?.state == "running" || snapshot?.state == "paused") && (timeline || dps || voice);
            var preset = PracticeOverlayFiles.BroadcastStyle(style);
            string scope = live ? string.Join("/", snapshot.runtimeId, snapshot.generation, snapshot.dutyId, snapshot.phaseId, snapshot.cues?.runId, snapshot.raidboss?.run, snapshot.state, timeline, dps, voice, endpoint, preset ?? pageId) : "";
            bool install = (voice || timeline) && endpoint != installedEndpoint && DateTime.UtcNow >= retryInstall;
            if (!live || !dps) mini.Publish(null);
            if ((!active && !live && !install) || (scope == lastScope && DateTime.UtcNow < next)) return;
            sending = true;
            try
            {
                string warning = null;
                if (install) try
                {
                    int request = ++serial;
                    var user = await OverlayConnection.Call(endpoint, new { call = "cactbotLoadUser", source = "ui/raidboss/raidboss.html", overlayName = "raidboss", rseq = request }, request, CancellationToken.None);
                    reload = PracticeOverlayFiles.InstallRaidboss(user);
                    installedEndpoint = endpoint;
                    if (!live && !active) { Status?.Invoke(reload ? "已安装，请重载 ACT 的 raidboss" : "已检查 raidboss 脚本，等待练习时确认页面"); return; }
                }
                catch (Exception ex)
                {
                    retryInstall = DateTime.UtcNow.AddSeconds(15);
                    warning = "raidboss 安装失败 · " + ex.GetBaseException().Message;
                    if (!active && !live) { Status?.Invoke(warning); return; }
                }
                object clock = null;
                if (live && timeline)
                {
                    var sheet = snapshot.cues;
                    clock = new { seconds = sheet?.seconds ?? snapshot.elapsed, paused = snapshot.state == "paused", phase = snapshot.phaseId,
                        items = sheet?.items ?? (snapshot.teaching == null ? Array.Empty<PracticeCue>() : new[] { new PracticeCue { from = snapshot.elapsed, until = snapshot.elapsed, title = snapshot.teaching.title, instruction = snapshot.teaching.instruction } }) };
                }
                object raidboss = null;
                if (live && voice && snapshot.raidboss is RaidbossEvents feed && !string.IsNullOrWhiteSpace(feed.run) && feed.lines != null)
                {
                    raidboss = new { session = snapshot.runtimeId + "/" + feed.run, feed.zone, zoneName = Zone(feed.zone, snapshot.dutyId), feed.last, feed.lines, party = Party(snapshot), paused = snapshot.state == "paused" };
                }
                var meter = live && dps ? Meter(snapshot) : null;
                var miniPort = mini.Publish(meter, preset, snapshot?.state == "running" && snapshot.damageMeter?.finished == false);
                var probe = Sample(scope, dps, timeline, voice);
                var msg = new Dictionary<string, object> {
                    ["active"] = live, ["scope"] = scope, ["voice"] = voice, ["paused"] = snapshot?.state == "paused",
                    ["raidboss"] = raidboss, ["timeline"] = clock, ["meter"] = meter, ["miniPort"] = miniPort, ["miniReady"] = mini.Connected
                };
                msg["style"] = preset ?? "custom";
                if (preset == null) msg["page"] = pageId;
                if (probe != null) msg["probe"] = probe.Id;
                var id = ++serial;
                await OverlayConnection.Call(endpoint, new { call = "broadcast", source = "Moniqi.Practice.v1", rseq = id, msg }, id, CancellationToken.None, probe);
                active = live; lastScope = scope; next = DateTime.UtcNow.AddMilliseconds(voice ? 150 : 350);
                bool events = raidboss != null && snapshot.raidboss.last > 0 && snapshot.raidboss.lines?.Length > 0;
                var status = live ? PageStatus(dps, timeline, voice, events, preset, meter != null) : "练习已结束";
                if (reload && (timeline || voice) && sampling?.HasRaidboss != true && previous == null)
                    status = "脚本已更新，请重载 raidboss · " + status;
                Status?.Invoke(warning == null ? status : warning + " · " + status);
            }
            catch (Exception ex)
            {
                probeScope = null;
                lastScope = scope;
                next = DateTime.UtcNow.AddSeconds(3);
                Status?.Invoke("悬浮窗连接失败 · " + ex.GetBaseException().Message);
            }
            finally { sending = false; var follow = pending; pending = null; follow?.Invoke(); }
        }
    }
}
