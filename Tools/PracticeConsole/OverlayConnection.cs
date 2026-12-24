using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Moniqi.Desktop
{
    internal static class OverlayConnection
    {
        internal const string DefaultAddress = "ws://127.0.0.1:10501/ws";
        internal static bool TryEndpoint(string value, out Uri endpoint)
        {
            return Uri.TryCreate(value?.Trim(), UriKind.Absolute, out endpoint) &&
                (endpoint.Scheme == "ws" || endpoint.Scheme == "wss") && endpoint.IsLoopback &&
                endpoint.Port > 0 && endpoint.AbsolutePath == "/ws" && endpoint.UserInfo.Length == 0 &&
                endpoint.Fragment.Length == 0 && endpoint.Query.Length == 0;
        }

        internal sealed class Probe
        {
            internal readonly string Id = Guid.NewGuid().ToString("N");
            internal bool WantMeter, WantTimeline, WantAlerts, Finished;
            internal string MeterStyle;
            internal bool Streaming, Rendered, Timeline, Alerts;
            internal int Rows, Lines;
            internal bool TimelineDrawn;
            internal int Casts, Parsed;
            internal bool ParserReceipt, WaitingParty, WantRaidboss;
            internal bool HasRaidboss, Muted, NoDispatch;
            internal bool DedicatedMeter => Rendered && Rows > 0 || Streaming;
            // Timeline and alerts can be hosted in different raidboss windows.
            internal bool Complete => (!WantMeter || MeterStyle != null) && (!WantTimeline || Timeline) && (!WantAlerts || Alerts)
                && (!WantRaidboss || HasRaidboss);

            internal void Accept(Dictionary<string, object> packet)
            {
                if (!packet.TryGetValue("type", out var type) || !Equals(type, "BroadcastMessage") ||
                    !packet.TryGetValue("source", out var source) || !Equals(source, "Moniqi.Practice.Receipt.v1") ||
                    !packet.TryGetValue("msg", out var raw)) return;
                if (raw is string text)
                {
                    if (text.Length > 4096) return;
                    try { raw = new JavaScriptSerializer { RecursionLimit = 8 }.DeserializeObject(text); }
                    catch (ArgumentException) { return; }
                    catch (InvalidOperationException) { return; }
                }
                if (!(raw is Dictionary<string, object> msg) ||
                    !msg.TryGetValue("id", out var id) || !Equals(id, Id) ||
                    !msg.TryGetValue("version", out var version) || !Equals(version, 2) ||
                    !msg.TryGetValue("kind", out var kind)) return;
                if (Equals(kind, "meter") && msg.TryGetValue("style", out var value) && value is string style &&
                    (style == "custom" || PracticeOverlayFiles.BroadcastStyle(style) == style) &&
                    msg.TryGetValue("rows", out var count) && count is int rows && rows >= 0 &&
                    msg.TryGetValue("rendered", out var drawn) && drawn is bool rendered)
                {
                    if (msg.TryGetValue("visible", out var visible) && Equals(visible, false)) return;
                    MeterStyle = style; Rows = rows; Rendered = rendered;
                    Streaming = !rendered && msg.TryGetValue("streaming", out var sent) && Equals(sent, true);
                }
                if (Equals(kind, "raidboss") && msg.TryGetValue("timeline", out var clock) && clock is bool timeline &&
                    msg.TryGetValue("alerts", out var enabled) && enabled is bool alerts &&
                    msg.TryGetValue("lines", out var total) && total is int lines && lines >= 0)
                {
                    HasRaidboss = true;
                    if (msg.TryGetValue("noDispatch", out var missing) && Equals(missing, true))
                    {
                        NoDispatch = true;
                        return;
                    }
                    Timeline |= timeline;
                    TimelineDrawn |= timeline && msg.TryGetValue("timelineDrawn", out var drawnClock) && Equals(drawnClock, true);
                    if (alerts) Muted = (!Alerts || Muted) && msg.TryGetValue("muted", out var muted) && Equals(muted, true);
                    Alerts |= alerts;
                    if (alerts) Lines = Math.Max(Lines, lines);
                    if (alerts && msg.TryGetValue("waitingParty", out var waiting) && Equals(waiting, true)) WaitingParty = true;
                    if (alerts && msg.TryGetValue("casts", out var sent) && sent is int casts && casts >= 0 &&
                        msg.TryGetValue("parsed", out var received) && received is int parsed && parsed >= 0 && parsed <= casts)
                    {
                        ParserReceipt = true;
                        Casts = Math.Max(Casts, casts);
                        Parsed = Math.Max(Parsed, parsed);
                    }
                }
            }
        }

        internal static Task<Dictionary<string, object>> Call(string endpoint, object payload, int id, CancellationToken token, Probe probe = null)
        {
            var reply = new TaskCompletionSource<Dictionary<string, object>>(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = Exchange(endpoint, payload, id, token, probe, reply);
            return reply.Task;
        }

        // Observe and Exchange share the WPF dispatcher. Release the sender as soon as ACT acknowledges
        // the request, even when one of the pages is absent. Page receipts can also precede that ack.
        private static async Task Exchange(string endpoint, object payload, int id, CancellationToken token, Probe probe,
            TaskCompletionSource<Dictionary<string, object>> reply)
        {
            try
            {
                if (!TryEndpoint(endpoint, out var uri)) throw new ArgumentException("请填写本机 OverlayPlugin 的 /ws 地址。");
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                using var socket = new ClientWebSocket();
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                socket.Options.Proxy = null;
                await socket.ConnectAsync(uri, timeout.Token);
                var serializer = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
                Task Send(object data) => socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(serializer.Serialize(data))),
                    WebSocketMessageType.Text, true, timeout.Token);
                if (probe != null) await Send(new { call = "subscribe", events = new[] { "BroadcastMessage" } });
                await Send(payload);
                var buffer = new byte[4096];
                using var message = new MemoryStream();
                while (!reply.Task.IsCompleted || probe != null && !probe.Complete)
                {
                    var part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
                    if (part.MessageType != WebSocketMessageType.Text || message.Length + part.Count > serializer.MaxJsonLength)
                        throw new IOException("OverlayPlugin 返回了无效消息或已断开连接");
                    message.Write(buffer, 0, part.Count);
                    if (!part.EndOfMessage) continue;
                    var response = serializer.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
                    message.SetLength(0);
                    if (response == null) continue;
                    if (response.TryGetValue("rseq", out var received) &&
                        (Equals(received, id) || Equals(received, id.ToString(CultureInfo.InvariantCulture))))
                    {
                        if (response.TryGetValue("$error", out var error) && !Equals(error, false))
                            throw new IOException("OverlayPlugin 拒绝请求，请检查插件和接口是否可用");
                        if (reply.TrySetResult(response) && probe != null) timeout.CancelAfter(1200);
                    }
                    else probe?.Accept(response);
                }
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
            }
            catch (OperationCanceledException) { reply.TrySetException(new TimeoutException("本机 OverlayPlugin 请求超时")); }
            catch (Exception ex) { reply.TrySetException(ex); }
            finally { if (probe != null) probe.Finished = true; }
        }
    }
}
