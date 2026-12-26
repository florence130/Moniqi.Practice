using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using Moniqi.Control.Protocol;
using Moniqi.PracticeAct;
using static Moniqi.PracticeAct.ActWire;

namespace Moniqi.Desktop
{
    // The normal desktop connection negotiates a page using the ACT reader's cursor.
    // A lost reply requests the same page again. No second client competes for the game pipe.
    internal sealed class PracticeActLink : IDisposable
    {
        private readonly string client = Guid.NewGuid().ToString("N");
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly SemaphoreSlim writer = new SemaphoreSlim(1, 1);
        private volatile string request;
        private bool sending, disposed;
        private int generation;
        private DateTime retry, validUntil;
        private string runtime, acknowledged, installation, pipeName;
        private Receipt last;
        internal string Request => request;
        internal bool Connected => last != null && DateTime.UtcNow < validUntil;
        internal bool NeedsPartyReader => Connected && last.status is not ("busy" or "error") && !last.partyNoticeSupported;
        internal bool CanSpeak => Connected && last.tts;
        internal Receipt Drawing(RuntimeSnapshot s, bool preview) => Connected &&
            (last.preview ? preview && !ActOverlays.InPull(s) : ActOverlays.InPull(s) &&
                s.actHits?.ended != true && last.pull == s.actHits?.pull) ? last : null;

        internal void Bind(string root)
        {
            if (string.Equals(installation, root, StringComparison.OrdinalIgnoreCase)) return;
            Disconnect();
            if (string.IsNullOrEmpty(root)) return;
            try { pipeName = NameFor(root); installation = root; }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { }
        }

        internal string Describe(RuntimeSnapshot s)
        {
            if (!Connected) return "等待所选 ACT 连接。";
            if (last.status == "busy") return "ACT 练习插件已连接另一份帮手。";
            if (last.status == "error") return "ACT 未确认本局统计，请检查 ACT 的「塔塔露练习」页。";
            if (NeedsPartyReader) return "ACT 仍在用旧版练习插件，倒计时后可能提示未设置小队。保持帮手开启，退出 ACT，等插件就绪后再启动 ACT。";
            if (last.meter && last.meterStatus == null) return "ACT 中的练习插件需要更新。正常退出所选 ACT 后将自动更新。";
            if (last.preview) return "ACT 已连接，预览不会写入主表。";
            if (s == null) return "ACT 练习插件已连接，等待游戏。";
            if (last.partyNoticePaused && !ActOverlays.InPull(s)) return "ACT 已连接，已跳过正式小队检查，等待开战。";
            if (s.capabilities?.Contains(PracticeActPage.Feature) != true)
                return RoomDisplay.InRoom(s) && !s.room.host ? "ACT 已连接，等待房主开始支持逐次统计的练习。" :
                    "ACT 练习插件已连接，请在游戏中加载支持逐次统计的新版练习插件。";
            if (last.status == "cleared") return "本局记录已从 ACT 清除，下局恢复。";
            if (last.status == "sync") return $"ACT 正在补齐本局记录，已确认 {last.next:N0} 条。";
            string party = last.partyNoticePaused ? " · 已跳过正式小队检查" : "";
            if (last.next == 0) return "ACT 已连接，等待第一笔伤害或有效治疗" + party;
            string prefix = last.missing + last.lost > 0 ? $"ACT 缺 {last.missing + last.lost:N0} 条，已收" : "ACT 主表已收";
            return $"{prefix} {last.next - last.missing:N0} 条 · 伤害 {last.damage:N0} · 有效治疗 {last.healed:N0}" + party;
        }

        internal async void Observe(RuntimeSnapshot s, bool meter, bool timeline, bool preview, string style)
        {
            if (disposed || pipeName == null || sending || DateTime.UtcNow < retry) return;
            if (s?.runtimeId != null && runtime != s.runtimeId)
            {
                runtime = s.runtimeId;
                request = acknowledged = null;
                last = null;
            }
            int observed = generation;
            sending = true;
            try
            {
                bool live = ActOverlays.InPull(s) && s.actHits?.ended != true;
                preview = preview && !ActOverlays.InPull(s) && s?.actHits?.ended != true;
                var clock = live || preview ? ActOverlays.Timeline(s, preview) : null;
                var frame = new Frame
                {
                    practiceZone = s?.state is "entering" or "ready" or "running" or "paused" && !s.dutyComplete ? s.dutyId switch
                    {
                        "tea" => 887u, "top" => 1122u, "dragonsong" or "dsr" => 968u, "fru" => 1238u, "umad" => 1363u,
                        _ => live ? s.raidboss?.zone ?? (uint)Math.Max(0, s.actHits?.zone ?? 0) : 0u
                    } : 0u,
                    version = 1, client = client, page = preview ? null : s?.actHits, live = live, preview = preview, paused = clock?.paused == true,
                    totals = live && meter ? s.damageMeter?.rows?.Where(r => r != null && r.role is >= 0 and <= 8)
                        .Take(9).Select(r => new SeatTotal { seat = r.role, job = r.job, damage = r.damage,
                            self = r.role < 8 && RoomDisplay.IsSelf(s, r.role, r.player) }).ToArray() : null,
                    meterSeconds = live && meter ? s.damageMeter?.seconds ?? 0 : 0,
                    meter = (live || preview) && meter, style = ActSkins.CanOpen(style) ? style : null, timeline = clock != null && timeline, seconds = clock?.seconds ?? 0,
                    phase = Clean(clock?.phase),
                    cues = clock != null && timeline ? (clock.items ?? Array.Empty<PracticeCue>()).Where(c => c != null &&
                        c.until >= clock.seconds).OrderBy(c => c.from).Take(6).Select(c =>
                            new Cue { from = c.from, until = c.until, title = Clean(c.title) }).ToArray() : null
                };
                var token = stop.Token;
                var receipt = await Transmit(frame, token);
                if (disposed || observed != generation) return;
                if (receipt.version != 1 || receipt.client != client || receipt.next < 0 ||
                    receipt.missing < 0 || receipt.missing > receipt.next || receipt.lost is < 0 or > 10000000 ||
                    receipt.pull != null && (receipt.pull != frame.page?.pull || receipt.next > frame.page.count))
                    throw new InvalidDataException();
                validUntil = DateTime.UtcNow.AddSeconds(2.5);
                last = receipt;
                if (receipt.status == "busy") request = null;
                else
                {
                    // A cleared or faulted pull will not advance ACT's own cursor. Stop asking
                    // for that pull's old tail so the next pull remains reachable.
                    if (receipt.status is "cleared" or "error" || frame.page?.ended == true && receipt.next == frame.page.count)
                        acknowledged = null;
                    else if (receipt.pull != null) acknowledged = PracticeActPage.Request(receipt.pull, receipt.next);
                    request = acknowledged ?? PracticeActPage.Feature;
                }
                retry = DateTime.UtcNow.AddMilliseconds(live || receipt.status == "sync" ? 100 : 450);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (disposed || observed != generation) return;
                // A late reply may follow a write. Resume from the last acknowledged cursor,
                // including for a terminal batch that could arrive after a reconnect.
                if (!Connected) { request = null; last = null; }
                retry = DateTime.UtcNow.AddMilliseconds(Connected ? 180 : 2000);
            }
            finally { sending = false; }
        }

        internal async Task Speak(string text, CancellationToken cancellation)
        {
            if (!CanSpeak || disposed) throw new IOException();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, cancellation);
            timeout.CancelAfter(2000);
            string id = Guid.NewGuid().ToString("N");
            var result = await Transmit(new Frame { version = 1, client = client, speech = CleanSpeech(text), speechId = id }, timeout.Token);
            if (result.version != 1 || result.client != client || result.status != "tts" || result.speechId != id)
                throw new InvalidDataException();
        }

        private async Task<Receipt> Transmit(Frame frame, CancellationToken token)
        {
            string name = pipeName ?? throw new IOException();
            await writer.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (name != pipeName) throw new IOException();
                return await Task.Run(() => Exchange(name, frame, token), token).ConfigureAwait(false);
            }
            finally { writer.Release(); }
        }

        internal void Disconnect()
        {
            var previous = pipeName;
            if (previous != null && (Connected || sending)) _ = Release(previous);
            generation++;
            last = null;
            request = acknowledged = runtime = installation = pipeName = null;
            retry = default;
        }

        // Serialize release with outstanding pages, including a quick switch back to this ACT.
        // If the desktop exits during the exchange the ACT watchdog still removes its own views.
        private async Task Release(string name)
        {
            await writer.WaitAsync().ConfigureAwait(false);
            try
            {
                var frame = new Frame { version = 1, client = client, release = true };
                await Exchange(name, frame, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
            finally { writer.Release(); }
        }

        internal static async Task<Receipt> Exchange(string name, Frame frame, CancellationToken token)
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeAccessRights.ReadWrite | PipeAccessRights.ReadPermissions,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(2200);
            using var cancel = timeout.Token.Register(pipe.Dispose);
            await pipe.ConnectAsync(600, timeout.Token).ConfigureAwait(false);
            using var current = WindowsIdentity.GetCurrent();
            if (!Equals(current.User, pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier))))
                throw new UnauthorizedAccessException();
            await Send(pipe, frame, timeout.Token).ConfigureAwait(false);
            return await Receive<Receipt>(pipe, timeout.Token).ConfigureAwait(false);
        }

        private static string Clean(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            var text = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return text.Length > 80 ? text.Substring(0, char.IsHighSurrogate(text[79]) ? 79 : 80) : text;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Disconnect();
            stop.Cancel();
            stop.Dispose();
        }
    }
}
