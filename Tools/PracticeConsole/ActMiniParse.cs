using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Moniqi.Desktop
{
    // One listener per selection. A late disconnect from an old frame cannot mark its successor ready.
    internal sealed class ActMiniParse
    {
        private sealed class Feed
        {
            internal readonly HttpListener Server = new HttpListener();
            internal string Key;
            internal LocalMeterFiles Files;
            internal int Port, Connections;
            internal volatile byte[] Latest;
            internal volatile bool InCombat;
        }
        internal string Installation { get; set; }
        private Feed current;
        private DateTime retry;
        private string failedKey;
        internal bool Connected => current != null && Volatile.Read(ref current.Connections) > 0;

        internal int Publish(object meter, string preset = null, bool inCombat = true)
        {
            if (meter == null || preset == null || preset == "bars" || preset == "compact" ||
                Array.IndexOf(ActSkins.MeterPresets, preset) < 0) preset = null;
            if (current != null && current.Key != preset)
            {
                current.Latest = null;
                current.Server.Close();
                current = null;
            }
            if (preset == null || (preset == failedKey && DateTime.UtcNow < retry)) return 0;
            object payload = meter;
            if (ActSkins.StringIsActive(preset) && meter is IDictionary<string, object> dict)
            {
                var adapted = new Dictionary<string, object>(dict) { ["isActive"] = inCombat ? "true" : "false" };
                payload = adapted;
            }
            object packet = ActSkins.Modern(preset) ? payload : new { type = "broadcast", msgtype = "CombatData", msg = payload };
            var bytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(packet));
            if (current != null) { current.InCombat = inCombat; current.Latest = bytes; return current.Port; }
            var feed = new Feed { Key = preset, Latest = bytes, InCombat = inCombat };
            try
            {
                if (LocalMeterFiles.IsLocal(preset))
                    feed.Files = LocalMeterFiles.Find(preset, Installation) ?? throw new InvalidOperationException("Overlay files unavailable");
                var probe = new TcpListener(IPAddress.Loopback, 0);
                try { probe.Start(); feed.Port = ((IPEndPoint)probe.LocalEndpoint).Port; }
                finally { probe.Stop(); }
                feed.Server.Prefixes.Add($"http://127.0.0.1:{feed.Port}/");
                feed.Server.Start();
                current = feed; failedKey = null;
                _ = Listen(feed);
                return feed.Port;
            }
            catch (Exception)
            {
                feed.Server.Close(); failedKey = preset; retry = DateTime.UtcNow.AddSeconds(15); return 0;
            }
        }

        private static async Task Listen(Feed feed)
        {
            var modern = ActSkins.Modern(feed.Key);
            var origin = feed.Files != null ? $"http://127.0.0.1:{feed.Port}" : feed.Key == "kagerou" ? "https://hibiyasleep.github.io" : "https://overlays.ffcafe.cn";
            try
            {
                while (feed.Server.IsListening)
                {
                    var context = await feed.Server.GetContextAsync().ConfigureAwait(false);
                    var request = context.Request;
                    if (feed.Files != null && !request.IsWebSocketRequest && IPAddress.IsLoopback(request.RemoteEndPoint.Address))
                    { _ = feed.Files.Serve(context); continue; }
                    var path = feed.Key == "Ember" ? "/ws?fake" : modern ? "/ws" : "/MiniParse";
                    if (request.IsWebSocketRequest && request.RawUrl == path &&
                        request.Headers["Origin"] == origin && IPAddress.IsLoopback(request.RemoteEndPoint.Address))
                        _ = Stream(feed, context, modern);
                    else { context.Response.StatusCode = 403; context.Response.Close(); }
                }
            }
            catch (HttpListenerException) { }
            catch (ObjectDisposedException) { }
        }

        private static async Task Send(WebSocket socket, byte[] bytes)
        {
            using (var timeout = new CancellationTokenSource(2000))
                await socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, timeout.Token).ConfigureAwait(false);
        }

        // Read only subscription state. Never proxy calls to ACT or expose logs, commands or the ACT endpoint.
        private static async Task Stream(Feed feed, HttpListenerContext context, bool modern)
        {
            bool counted = false;
            try
            {
                using (var socket = (await context.AcceptWebSocketAsync(null).ConfigureAwait(false)).WebSocket)
                {
                    var buffer = new byte[16384];
                    var parser = new JavaScriptSerializer { MaxJsonLength = buffer.Length, RecursionLimit = 8 };
                    var subscribed = !modern;
                    var cactbot = feed.Key == LocalMeterFiles.Xephero || feed.Key == LocalMeterFiles.Rdmty;
                    bool combatState = false;
                    var deadline = DateTime.UtcNow.AddSeconds(30);
                    byte[] sent = null;
                    int used = 0;
                    Task<WebSocketReceiveResult> read = null;
                    while (feed.Latest != null && socket.State == WebSocketState.Open)
                    {
                        if (read == null) read = socket.ReceiveAsync(new ArraySegment<byte>(buffer, used, buffer.Length - used), CancellationToken.None);
                        if (read.IsCompleted)
                        {
                            var part = await read.ConfigureAwait(false);
                            read = null;
                            if (part.MessageType != WebSocketMessageType.Text) break;
                            used += part.Count;
                            if (!part.EndOfMessage) { if (used == buffer.Length) break; continue; }
                            if (modern && parser.DeserializeObject(Encoding.UTF8.GetString(buffer, 0, used)) is Dictionary<string, object> obj &&
                                obj.TryGetValue("call", out var call))
                            {
                                var subscription = Equals(call, "subscribe") || Equals(call, "unsubscribe");
                                if (subscription && obj.TryGetValue("events", out var events) && events is System.Collections.IList names)
                                {
                                    if (names.Contains("onInCombatChangedEvent")) combatState = Equals(call, "subscribe");
                                    if (names.Contains("CombatData"))
                                    {
                                        subscribed = Equals(call, "subscribe");
                                    }
                                }
                                // Empty defaults unblock startup without ever reading the user's settings or scripts.
                                if (obj.TryGetValue("rseq", out var sequence) && (sequence is int || sequence is string token && token.Length <= 128))
                                {
                                    var reply = new Dictionary<string, object> { ["rseq"] = sequence };
                                    if (cactbot && Equals(call, "cactbotLoadUser"))
                                        reply["detail"] = new { userLocation = "", localUserFiles = new object(), parserLanguage = "cn", systemLocale = "zh-CN" };
                                    else if (Equals(call, "loadData") || cactbot && Equals(call, "cactbotLoadData")) reply["data"] = new object();
                                    else if (Equals(call, "getCombatants")) reply["combatants"] = Array.Empty<object>();
                                    else if (!subscription && !(cactbot && Equals(call, "cactbotRequestState"))) reply["$error"] = "Read-only";
                                    await Send(socket, Encoding.UTF8.GetBytes(parser.Serialize(reply))).ConfigureAwait(false);
                                }
                            }
                            used = 0;
                        }
                        var deliver = subscribed && (!cactbot || combatState);
                        if (!deliver && counted)
                        {
                            Interlocked.Decrement(ref feed.Connections);
                            counted = false; sent = null; deadline = DateTime.UtcNow.AddSeconds(30);
                        }
                        if (!deliver && DateTime.UtcNow > deadline) break;
                        var frame = feed.Latest;
                        if (frame == null) break;
                        if (deliver && frame != sent)
                        {
                            if (cactbot)
                                await Send(socket, Encoding.UTF8.GetBytes(parser.Serialize(new { type = "onInCombatChangedEvent", detail = new { inACTCombat = feed.InCombat } }))).ConfigureAwait(false);
                            await Send(socket, frame).ConfigureAwait(false);
                            if (!counted) { Interlocked.Increment(ref feed.Connections); counted = true; }
                            sent = frame;
                        }
                        if (read != null) await Task.WhenAny(read, Task.Delay(150)).ConfigureAwait(false);
                        else await Task.Delay(10).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception) { /* Invalid input, page reload or listener shutdown. */ }
            finally { if (counted) Interlocked.Decrement(ref feed.Connections); }
        }
    }
}
