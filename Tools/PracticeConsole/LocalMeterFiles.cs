using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Moniqi.Desktop
{
    // Only serve fixed assets from the selected installed overlay. Never map a request onto a directory.
    internal sealed class LocalMeterFiles
    {
        internal const string Simple = "本地精简悬浮窗", Xephero = "Cactbot Xephero DPS", Rdmty = "Cactbot Rdmty DPS";
        internal static bool IsLocal(string key) => key == "faceroll" || key == Simple || key == Xephero || key == Rdmty;
        private readonly string root, folder, script, page;
        private readonly bool simple, faceroll;
        private LocalMeterFiles(string plugins, string key)
        {
            faceroll = key == "faceroll";
            simple = key == Simple;
            if (faceroll)
            {
                root = Path.Combine(Path.GetDirectoryName(plugins), @"Dpshow\config\faceroll");
                page = "faceroll.html";
                return;
            }
            root = Path.Combine(plugins, simple ? @"ngld\resources" : "cactbot-offline");
            folder = simple ? "" : key == Xephero ? "ui/dps/xephero/" : "ui/dps/rdmty/";
            script = key == Xephero ? "xephero" : "dps";
            page = simple ? "miniparse.html" : folder + (key == Xephero ? "xephero-cactbot.html" : "dps.html");
        }
        private bool Exists(string file) => File.Exists(Path.Combine(root, file));
        internal static LocalMeterFiles Find(string key)
        {
            LocalMeterFiles Check(string installation)
            {
                var files = new LocalMeterFiles(Path.Combine(installation, "Plugins"), key);
                if (files.faceroll) return files.Exists("faceroll_parse.js") && files.Exists("faceroll_parse.css") && files.Exists("faceroll_config.ini") ? files : null;
                return files.Exists(files.page) && (files.simple ? files.Exists("common.min.js") :
                    files.Exists(files.folder + files.script + ".bundle.js") && files.Exists(files.folder + files.script + ".css")) ? files : null;
            }
            foreach (var name in new[] { "CafeACT", "Advanced Combat Tracker" })
            foreach (var process in Process.GetProcessesByName(name))
            using (process)
            {
                try
                {
                    var path = process.MainModule?.FileName;
                    if (path != null && Check(Path.GetDirectoryName(path)) is LocalMeterFiles found) return found;
                }
                catch (Exception) { /* A process may exit or deny access. */ }
            }
            foreach (var drive in DriveInfo.GetDrives())
                if (drive.DriveType == DriveType.Fixed && Check(Path.Combine(drive.Name, "ACTCAFE")) is LocalMeterFiles installed) return installed;
            return null;
        }
        internal async Task Serve(HttpListenerContext context)
        {
            using (var response = context.Response)
            try
            {
                var path = context.Request.Url.AbsolutePath.Substring(1);
                if (context.Request.HttpMethod != "GET" || !(path == page || (faceroll ? path == "faceroll_parse.js" || path == "faceroll_parse.css" || path == "faceroll_config.ini" : simple ? path == "common.min.js" || path == "handle.png" :
                    path == folder + script + ".bundle.js" || path == folder + script + ".css" ||
                    Regex.IsMatch(path, @"\Aresources/ffxiv/jobs/[a-z]{3}\.png\z"))))
                { response.StatusCode = 404; return; }
                response.Headers["X-Content-Type-Options"] = "nosniff";
                response.Headers["Cache-Control"] = "no-store";
                response.Headers["Referrer-Policy"] = "no-referrer";
                response.ContentType = path == page ? "text/html; charset=utf-8" : (path.EndsWith(".js") || path.EndsWith(".ini")) ? "application/javascript" :
                    path.EndsWith(".css") ? "text/css" : "image/png";
                if (faceroll && path == page)
                {
                    // The installed parser consumes DOM events, not HOST_PORT.
                    var html = @"<!doctype html><meta charset=utf-8><link rel=stylesheet href=faceroll_parse.css>
<script src=faceroll_parse.js></script><script src=faceroll_config.ini></script>
<div id=table_box><div id=encounter><div></div><div class=symbol></div></div><table id=combatantTable></table></div>
<script>
if (typeof update === 'function' && typeof dmgMode !== 'undefined') {
  const socket = new WebSocket('ws://' + location.host + '/ws');
  socket.onopen = () => socket.send(JSON.stringify({call:'subscribe',events:['CombatData']}));
  socket.onmessage = e => document.dispatchEvent(new CustomEvent('onOverlayDataUpdate',{detail:JSON.parse(e.data)}));
}
</script>";
                    var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                    response.ContentLength64 = bytes.Length;
                    await response.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    return;
                }
                if (!simple && !faceroll && path == page)
                {
                    // Keep the installed markup. Skip user scripts and leave the fallback visible if CDN dependencies fail.
                    var html = Regex.Replace(File.ReadAllText(Path.Combine(root, page)),
                        @"<script src=""../../../user/(xephero|rdmty)\.js""></script>", "");
                    var guard = script == "xephero" ? "window.jQuery" : "window.React && window._";
                    html = html.Replace(@"<script defer=""defer"" src=""../../../" + folder + script + @".bundle.js""></script>",
                        "<script>if (" + guard + ") { const s=document.createElement('script'); s.src='" + script +
                        ".bundle.js'; document.addEventListener('DOMContentLoaded',()=>document.head.append(s)); }</script>");
                    var bytes = System.Text.Encoding.UTF8.GetBytes(html);
                    response.ContentLength64 = bytes.Length;
                    await response.OutputStream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    return;
                }
                using (var source = File.OpenRead(Path.Combine(root, path)))
                {
                    response.ContentLength64 = source.Length;
                    await source.CopyToAsync(response.OutputStream).ConfigureAwait(false);
                }
            }
            catch (Exception) { response.Abort(); }
        }
    }
}
