using System;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Advanced_Combat_Tracker;
using static Moniqi.PracticeAct.ActWire;

namespace Moniqi.PracticeAct
{
    public sealed class Plugin : IActPluginV1
    {
        private Label label, summary, details;
        private CheckBox focus, windows;
        private PracticeEncounter combat;
        private PracticeWindow panels;
        private readonly ActDpsOverlay dps = new ActDpsOverlay();
        private readonly PracticePartyNotice partyNotice = new PracticePartyNotice();
        private System.Windows.Forms.Timer watchdog;
        private CancellationTokenSource stop;
        private DateTime lastMessage;
        private string client;
        private readonly System.Collections.Generic.Queue<string> recentSpeech = new System.Collections.Generic.Queue<string>();
        private TabPage tab;
        private Task listener;

        public void InitPlugin(TabPage pluginScreenSpace, Label pluginStatusText)
        {
            tab = pluginScreenSpace;
            label = pluginStatusText;
            tab.Text = "塔塔露练习";
            combat = new PracticeEncounter(ActGlobals.oFormActMain);
            var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
                WrapContents = false, AutoScroll = true, Padding = new Padding(16) };
            tab.Controls.Add(layout);
            Label Line(string text)
            {
                var line = new Label { AutoSize = true, Margin = new Padding(0, 4, 0, 9), Text = text };
                layout.Controls.Add(line);
                return line;
            }
            summary = Line("等待塔塔露帮手连接");
            summary.Font = new Font(tab.Font.FontFamily, 12, FontStyle.Bold);
            details = Line("开练后，第一笔伤害或有效治疗会在 ACT 主表建立独立的练习记录。");
            var select = new Button { Text = "定位练习记录", AutoSize = true, Padding = new Padding(6, 3, 6, 3) };
            select.Click += (_, __) =>
            {
                if (!combat.Select()) details.Text = ActGlobals.oFormActMain.InCombat
                    ? "正式战斗中，保留当前选择。" : "暂时没有可定位的记录。请等待 ACT 刷新列表。";
                else
                {
                    for (System.Windows.Forms.Control c = ActGlobals.oFormActMain.MainTreeView; c != null; c = c.Parent)
                        if (c is TabPage page && page.Parent is TabControl tabs) tabs.SelectedTab = page;
                }
            };
            layout.Controls.Add(select);
            focus = new CheckBox { AutoSize = true, Checked = true, Text = "开练后自动选中本局记录（正式战斗中不切换）" };
            windows = new CheckBox { AutoSize = true, Checked = true, Text = "使用 OverlayPlugin 的 DPS 窗和练习时间轴" };
            layout.Controls.Add(focus);
            layout.Controls.Add(windows);
            windows.CheckedChanged += (_, __) => { if (!windows.Checked) HideViews(); };
            Line("主表按席位统计，仙女治疗归学者，极限技单列。只计实际回血，护盾和过量治疗不计入。");
            Line("接收本机帮手的练习数据和短语音提示，使用 ACT 当前语音引擎。");
            Line("练习使用独立的同款 DPS 窗，暂时跳过已识别的正式小队检查。不会保存小队或改写触发器配置。");
            label.Text = "塔塔露练习已加载，等待帮手";
            watchdog = new System.Windows.Forms.Timer { Interval = 750 };
            watchdog.Tick += (_, __) =>
            {
                combat.RefreshSelection();
                if (DateTime.UtcNow - lastMessage > TimeSpan.FromSeconds(4))
                {
                    partyNotice.Dispose();
                    HideViews();
                    if (client != null) label.Text = summary.Text = "帮手已断开，等待重新连接";
                    client = null;
                }
                else if (focus.Checked && combat.FocusPending && !ActGlobals.oFormActMain.InCombat)
                    combat.Select();
            };
            watchdog.Start();
            var token = (stop = new CancellationTokenSource()).Token;
            // Both editions can redirect AppData. The selected executable directory remains stable.
            var name = NameFor(Path.GetDirectoryName(Application.ExecutablePath));
            listener = Task.Run(() => Listen(name, token));
        }

        private static NamedPipeServerStream Create(string name)
        {
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User ?? throw new UnauthorizedAccessException();
            var access = new PipeSecurity();
            access.SetOwner(user);
            access.SetAccessRuleProtection(true, false);
            access.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl, AccessControlType.Deny));
            access.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
            return new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 4096, 4096, access);
        }

        private async Task Listen(string name, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var pipe = Create(name);
                    using var quit = token.Register(pipe.Dispose);
                    await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(3500);
                    using var cancel = timeout.Token.Register(pipe.Dispose);
                    var input = await Receive<Frame>(pipe, timeout.Token).ConfigureAwait(false);
                    if (input.version != 1 || !Guid.TryParseExact(input.client, "N", out _)) throw new InvalidDataException();
                    var result = new TaskCompletionSource<Receipt>(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var cancelled = timeout.Token.Register(() => result.TrySetCanceled());
                    var deadline = timeout.Token;
                    ActGlobals.oFormActMain.BeginInvoke((Action)(() =>
                    {
                        if (deadline.IsCancellationRequested) return;
                        try { result.TrySetResult(Apply(input)); }
                        catch (Exception ex)
                        {
                            HideViews();
                            label.Text = summary.Text = "练习记录未确认 · " + ex.GetType().Name;
                            result.TrySetResult(new Receipt { client = input.client, status = "error" });
                        }
                    }));
                    var reply = await result.Task.ConfigureAwait(false);
                    await Send(pipe, reply, timeout.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    if (token.IsCancellationRequested) return;
                    if (ex is UnauthorizedAccessException || ex is IOException && (ex.HResult & 65535) == 231)
                    {
                        try { ActGlobals.oFormActMain.BeginInvoke((Action)(() =>
                        {
                            if (!token.IsCancellationRequested) label.Text = summary.Text = "无法打开练习通道，请检查是否已在另一个 ACT 加载本插件。";
                        })); } catch (InvalidOperationException) { return; }
                    }
                    await Task.Delay(350).ConfigureAwait(false);
                }
            }
        }

        private Receipt Apply(Frame frame)
        {
            if (client != null && client != frame.client && DateTime.UtcNow - lastMessage <= TimeSpan.FromSeconds(4))
                return new Receipt { client = frame.client, status = "busy" };
            if (frame.release)
            {
                if (client == frame.client) { partyNotice.Dispose(); HideViews(); client = null; }
                return new Receipt { client = frame.client, status = "released" };
            }
            if (frame.speech != null)
            {
                if (client != frame.client || !Guid.TryParseExact(frame.speechId, "N", out _) ||
                    frame.speech.Length == 0 || CleanSpeech(frame.speech) != frame.speech)
                    return new Receipt { client = frame.client, status = "error" };
                if (!recentSpeech.Contains(frame.speechId))
                {
                    if (recentSpeech.Count == 64) recentSpeech.Dequeue();
                    recentSpeech.Enqueue(frame.speechId);
                    ActGlobals.oFormActMain.TTS(frame.speech);
                }
                return new Receipt { client = client, status = "tts", speechId = frame.speechId };
            }
            lastMessage = DateTime.UtcNow;
            client = frame.client;
            if (frame.preview && (frame.live || frame.page != null)) throw new InvalidDataException();
            bool pausePartyCheck = partyNotice.Observe(!frame.preview && IsPracticeZone(frame.practiceZone)
                ? frame.practiceZone : 0);
            var receipt = frame.preview ? new Receipt { status = "preview", preview = true } :
                frame.page == null ? new Receipt { status = "idle" } : combat.Accept(frame.page);
            receipt.client = client;
            receipt.tts = true;
            receipt.partyNoticeSupported = true;
            receipt.partyNoticePaused = pausePartyCheck;
            summary.Text = label.Text = receipt.status switch
            {
                "ok" => "ACT 主表已接收练习数据", "ended" => "本局已结束，记录保留在 ACT 主表",
                "partial" => "部分记录缺失 · " + (receipt.missing + receipt.lost) + " 条", "sync" => "正在补齐本局记录",
                "error" => "ACT 统计与练习记录不一致，已停止本局写入",
                "cleared" => "练习记录已手动清除，下局恢复",
                "preview" => "联动预览 · 不写入 ACT 主表",
                _ => "帮手已连接，等待练习伤害或有效治疗"
            };
            if (frame.page != null)
                details.Text = $"{PracticeEncounter.Duty(frame.page.zone)}    已接收 {receipt.next - receipt.missing:N0} 条    伤害 {receipt.damage:N0}    有效治疗 {receipt.healed:N0}";
            if (frame.meter && Moniqi.Desktop.ActSkins.CanOpen(frame.style))
            {
                receipt.style = frame.style;
                receipt.meterStatus = !windows.Checked ? "disabled" : "waiting";
            }
            if (!windows.Checked || !frame.preview && (!frame.live || frame.page?.ended == true) ||
                receipt.status is "error" or "cleared")
            {
                HideViews();
                return receipt;
            }
            if (frame.timeline)
            {
                panels ??= new PracticeWindow();
                receipt.timeline = panels.Present(frame);
            }
            else panels?.Hide();
            dps.Present(frame, combat, receipt, ActGlobals.oFormActMain.InCombat);
            if (pausePartyCheck) summary.Text += " · 已跳过正式小队检查";
            return receipt;
        }

        private void HideViews()
        {
            panels?.Hide();
            dps.Dispose();
        }

        public void DeInitPlugin()
        {
            stop?.Cancel();
            watchdog?.Dispose();
            partyNotice.Dispose();
            dps.Dispose();
            panels?.Dispose();
            panels = null;
            client = null;
            if (tab != null)
                while (tab.Controls.Count > 0) tab.Controls[0].Dispose();
            if (label != null) label.Text = "塔塔露练习已卸载";
            var source = stop;
            if (source != null) _ = listener.ContinueWith(_ => source.Dispose(), TaskScheduler.Default);
            stop = null;
        }
    }
}
