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
        private static readonly int[] DefaultPreviewJobs = { 21, 19, 24, 28, 34, 39, 38, 27 };
        private static readonly long[] DefaultPreviewDamages = { 935000, 910000, 685000, 660000, 1795000, 1740000, 1485000, 1620000 };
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
        private int serial, previewRevision;
        private DateTime next, previewUntil;
        private string lastScope, installedEndpoint;
        internal bool PreviewActive => DateTime.UtcNow < previewUntil;
        internal event Action<string> Status;

        internal void TriggerPreview(TimeSpan duration)
        {
            previewUntil = DateTime.UtcNow.Add(duration);
            previewRevision++;
            next = default;
            nextProbe = default;
            probeScope = null;
        }

        internal void StopPreview() => previewUntil = default;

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
            var lines = feed.lines;
            if (room)
            {
                var enemies = new HashSet<string>((snapshot.actors ?? Array.Empty<ActorSnapshot>())
                    .Where(a => a?.kind == "enemy" && !string.IsNullOrEmpty(a.id))
                    .Select(a => a.id.Replace("actor:", "")), StringComparer.OrdinalIgnoreCase);
                lines = Array.ConvertAll(lines, line => RoomLine(line, ids, enemies));
            }
            return new { session = snapshot.runtimeId + "/" + feed.run, feed.zone, zoneName = Zone(feed.zone, snapshot.dutyId), feed.last, lines, room, party, paused = snapshot.state == "paused" };
        }

        private sealed class MeterEntry
        {
            internal int Role, Job;
            internal bool Player;
            internal long Damage;
            internal string Name;
        }

        private static Dictionary<string, object> BuildCombatData(IList<MeterEntry> sourceRows, double seconds, string title, string zoneName, bool isActive, int minimumHits = 0)
        {
            var members = new Dictionary<string, object>();
            double clampedSeconds = Math.Max(0, seconds);
            string Dps(long damage) => (clampedSeconds > 0 ? damage / clampedSeconds : 0).ToString("F2", CultureInfo.InvariantCulture);
            string DpsK(long damage) => ((long)Math.Floor(clampedSeconds > 0 ? damage / clampedSeconds / 1000d : 0)).ToString(CultureInfo.InvariantCulture);
            var rows = sourceRows.Where(r => r != null && r.Role >= 0 && r.Role <= Seats.Length).OrderByDescending(r => r.Damage).ThenBy(r => r.Role).ToArray();
            var total = rows.Sum(r => r.Damage);
            var duration = ((int)clampedSeconds / 60).ToString("D2") + ":" + ((int)clampedSeconds % 60).ToString("D2");
            var elapsed = ((int)clampedSeconds).ToString(CultureInfo.InvariantCulture);
            long totalHits = 0;
            foreach (var row in rows)
            {
                var seat = row.Role == Seats.Length ? "LB" : Seats[row.Role];
                var name = row.Player ? "YOU" : string.IsNullOrWhiteSpace(row.Name) ? seat : row.Name;
                while (members.ContainsKey(name) || (!row.Player && name == "YOU") || (row.Role != Seats.Length && name == "LB")) name += " · " + seat;
                var dps = Dps(row.Damage);
                var dpsInt = ((long)Math.Floor(clampedSeconds > 0 ? row.Damage / clampedSeconds : 0)).ToString(CultureInfo.InvariantCulture);
                var dpsK = DpsK(row.Damage);
                long hits = row.Damage > 0 ? Math.Max(1L, Math.Min(9999L, row.Damage / 25000L + 1L)) : (minimumHits > 0 ? 1L : 0L);
                totalHits += hits;
                var hitText = hits.ToString(CultureInfo.InvariantCulture);
                var dmgK = (row.Damage / 1000L).ToString(CultureInfo.InvariantCulture);
                var dmgM = (row.Damage / 1000000L).ToString(CultureInfo.InvariantCulture);
                var pct = (total == 0 ? 0 : 100d * row.Damage / total).ToString("F0", CultureInfo.InvariantCulture) + "%";
                var acc = hits > 0 ? "100.00" : "0.00";
                var accInt = hits > 0 ? "100" : "0";
                members.Add(name, new Dictionary<string, string> {
                    ["name"] = name, ["Job"] = row.Role == Seats.Length ? "LB" : Job(row.Job), ["duration"] = duration, ["DURATION"] = elapsed,
                    ["damage"] = row.Damage.ToString(CultureInfo.InvariantCulture), ["DAMAGE-k"] = dmgK, ["DAMAGE-m"] = dmgM, ["damage%"] = pct,
                    ["encdps"] = dps, ["ENCDPS"] = dps, ["ENCDPS-k"] = dpsK, ["dps"] = dps, ["DPS"] = dpsInt, ["DPS-k"] = dpsK,
                    ["Last10DPS"] = dps, ["Last30DPS"] = dps, ["Last60DPS"] = dps, ["Last180DPS"] = dps,
                    ["ENCHPS"] = "0", ["enchps"] = "0", ["ENCHPS-k"] = "0", ["hps"] = "0", ["HPS"] = "0",
                    ["healed"] = "0", ["healed%"] = "0%", ["heals"] = "0", ["cures"] = "0", ["critheals"] = "0", ["critheal%"] = "0%",
                    ["damageShield"] = "0", ["overHeal"] = "0", ["OverHealPct"] = "0%", ["absorbHeal"] = "0",
                    ["damagetaken"] = "0", ["healstaken"] = "0",
                    ["deaths"] = "0", ["swings"] = hitText, ["hits"] = hitText, ["misses"] = "0", ["tohit"] = acc, ["TOHIT"] = accInt,
                    ["crithits"] = "0", ["crithit%"] = "0%", ["DirectHitCount"] = "0", ["DirectHitPct"] = "0%", ["CritDirectHitCount"] = "0", ["CritDirectHitPct"] = "0%",
                    ["ParryPct"] = "0%", ["BlockPct"] = "0%", ["maxhit"] = "", ["MAXHIT"] = "0", ["maxheal"] = "", ["MAXHEAL"] = "0"
                });
            }
            if (totalHits < minimumHits) totalHits = minimumHits;
            var hitSum = totalHits.ToString(CultureInfo.InvariantCulture);
            var safeZone = string.IsNullOrWhiteSpace(zoneName) ? "Practice" : zoneName;
            var encounter = new Dictionary<string, string> {
                ["title"] = title, ["DURATION"] = elapsed, ["duration"] = duration, ["CurrentZoneName"] = safeZone,
                ["damage"] = total.ToString(CultureInfo.InvariantCulture), ["encdps"] = Dps(total), ["ENCDPS"] = Dps(total), ["ENCDPS-k"] = DpsK(total),
                ["ENCHPS"] = "0", ["enchps"] = "0", ["ENCHPS-k"] = "0", ["healed"] = "0",
                ["hits"] = hitSum, ["swings"] = hitSum, ["misses"] = "0", ["crithits"] = "0", ["crithit%"] = "0%",
                ["deaths"] = "0", ["maxhit"] = "", ["MAXHIT"] = "0"
            };
            return new Dictionary<string, object> {
                ["type"] = "CombatData", ["Encounter"] = encounter, ["Combatant"] = members, ["isActive"] = isActive
            };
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
            if (preset != "MopiMopi2" || meter == null) return meter;

            // MopiMopi2 coerces empty text to a number before splitting the ACT action-amount tags.
            // Only cumulative damage is measured. Keep the numeric fields and any future measured tags intact.
            foreach (var member in ((Dictionary<string, object>)meter["Combatant"]).Values)
            {
                var row = (Dictionary<string, string>)member;
                if (string.IsNullOrEmpty(row["maxhit"])) row["maxhit"] = "未统计-0";
                if (string.IsNullOrEmpty(row["maxheal"])) row["maxheal"] = "未统计-0";
            }
            return meter;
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
                var label = string.Join(" ", new[] { fallbackRun.duty, fallbackRun.phase }.Where(s => !string.IsNullOrWhiteSpace(s)));
                return BuildCombatData(entries, Math.Max(15, fallbackRun.seconds),
                    "练习预览 · " + (string.IsNullOrWhiteSpace(label) ? "上局战绩" : label),
                    string.IsNullOrWhiteSpace(fallbackRun.duty) ? "塔塔露练习场" : fallbackRun.duty,
                    isActive: true, minimumHits: Math.Max(1, entries.Count));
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

        private string PageStatus(bool dps, bool timeline, bool voice, bool hasEvents, string style, bool hasMeter, bool previewing)
        {
            var parts = new List<string>();
            if (dps)
            {
                var meter = sampling?.MeterStyle != null ? sampling : previous;
                if (!hasMeter) parts.Add("暂无练习伤害数据");
                else if (style == "MopiMopi2" && !previewing) parts.Add("练习仅统计累计伤害和 DPS，未统计治疗和单次峰值");
                if (meter == null) parts.Add("等待 DPS 窗口回应");
                else if (meter.MeterStyle == null) parts.Add("ACT 未加载练习悬浮窗：请点「复制地址」粘贴到 ACT 的 DPS 悬浮窗地址栏并重载");
                else if (meter.MeterStyle != (style ?? "custom")) parts.Add("DPS 样式不符，请重新加载所选地址");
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
                    if (voice) parts.Add(!page.Alerts && page.NoDispatch ? "raidboss 无法分发事件，请更新 cactbot 并重载" :
                        !page.Alerts ? "未收到提醒启用回执，请检查或重载 raidboss 提醒窗口" :
                        page.Muted ? "raidboss 音频或语音已关闭，请在 ACT 中开启并重载" : !hasEvents ? "raidboss 提醒已启用" :
                        $"raidboss 本局已分发 {page.Lines} 条，未验证音频");
                }
            }
            return string.Join(" · ", parts);
        }

        internal async void Observe(RuntimeSnapshot snapshot, string endpoint, bool timeline, bool dps, bool voice, string style = null, string pageId = null, LastRunSnapshot fallbackRun = null)
        {
            if (sending) { pending = () => Observe(snapshot, endpoint, timeline, dps, voice, style, pageId, fallbackRun); return; }
            bool livePull = (snapshot?.state == "running" || snapshot?.state == "paused") && (timeline || dps || voice);
            bool previewDps = !livePull && dps && DateTime.UtcNow < previewUntil;
            bool live = livePull || previewDps;
            var preset = PracticeOverlayFiles.BroadcastStyle(style);
            string scope = livePull
                ? string.Join("/", snapshot.runtimeId, snapshot.generation, snapshot.dutyId, snapshot.phaseId, snapshot.cues?.runId, snapshot.raidboss?.run, snapshot.state, timeline, dps, voice, endpoint, preset ?? pageId)
                : previewDps
                    ? string.Join("/", "preview", previewRevision, snapshot?.runtimeId ?? "idle", endpoint, preset ?? pageId)
                    : "";
            bool install = (voice || timeline) && DateTime.UtcNow >= retryInstall &&
                (endpoint != installedEndpoint || livePull && previous != null && !previous.HasRaidboss);
            if (!live || !dps) mini.Publish(null);
            if ((!active && !live && !install) || (scope == lastScope && DateTime.UtcNow < next)) return;
            sending = true;
            try
            {
                string warning = null;
                if (install) try
                {
                    await EnsureRaidbossAsync(endpoint);
                    if (!live && !active) { Status?.Invoke(reload ? "已安装，请重载 ACT 的 raidboss" : "已检查 raidboss 脚本，等待练习时确认页面"); return; }
                }
                catch (Exception ex)
                {
                    retryInstall = DateTime.UtcNow.AddSeconds(15);
                    warning = "raidboss 安装失败 · " + ex.GetBaseException().Message;
                    if (!active && !live) { Status?.Invoke(warning); return; }
                }
                object clock = null;
                if (livePull && timeline)
                {
                    var sheet = snapshot.cues;
                    clock = new { seconds = sheet?.seconds ?? snapshot.elapsed, paused = snapshot.state == "paused", phase = snapshot.phaseId,
                        items = sheet?.items ?? (snapshot.teaching == null ? Array.Empty<PracticeCue>() : new[] { new PracticeCue { from = snapshot.elapsed, until = snapshot.elapsed, title = snapshot.teaching.title, instruction = snapshot.teaching.instruction } }) };
                }
                object raidboss = null;
                if (livePull && voice && snapshot.raidboss is RaidbossEvents feed && !string.IsNullOrWhiteSpace(feed.run) && feed.lines != null)
                {
                    raidboss = RaidbossPayload(snapshot, feed);
                }
                var meter = dps && live ? OverlayMeter(snapshot, previewDps, fallbackRun, preset) : null;
                bool inCombat = previewDps || (snapshot?.state == "running" && snapshot.damageMeter?.finished != true);
                var miniPort = mini.Publish(meter, preset, inCombat);
                var probe = Sample(scope, dps, livePull && timeline, livePull && voice);
                var msg = new Dictionary<string, object> {
                    ["active"] = live, ["scope"] = scope, ["voice"] = livePull && voice, ["paused"] = livePull && snapshot?.state == "paused",
                    ["raidboss"] = raidboss, ["timeline"] = clock, ["meter"] = meter, ["miniPort"] = miniPort, ["miniReady"] = mini.Connected
                };
                msg["style"] = preset ?? "custom";
                if (preset == null) msg["page"] = pageId;
                if (probe != null) msg["probe"] = probe.Id;
                var id = ++serial;
                await OverlayConnection.Call(endpoint, new { call = "broadcast", source = "Moniqi.Practice.v1", rseq = id, msg }, id, CancellationToken.None, probe);
                active = live; lastScope = scope; next = DateTime.UtcNow.AddMilliseconds(livePull && voice ? 150 : 350);
                bool events = raidboss != null && snapshot.raidboss.last > 0 && snapshot.raidboss.lines?.Length > 0;
                var status = live ? PageStatus(dps, livePull && timeline, livePull && voice, events, preset, meter != null, previewDps) : "样式已就绪（待命时回退常规显示）";
                if (reload && (timeline || voice) && sampling?.HasRaidboss != true && previous == null)
                    status = "脚本已更新，请重载 raidboss · " + status;
                Status?.Invoke(warning == null ? status : warning + " · " + status);
            }
            catch (Exception ex)
            {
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
