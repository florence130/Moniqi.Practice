// Optional real renderer check. The test process runs only inside a disposable portable ACT profile.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static partial class PracticeActHost
{
    private static Form originalOverlay, otherOverlay;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetDllDirectory(string path);

    private static void TraceBrowser(object source, EventArgs args)
    {
        foreach (string name in new[] { "ErrorCode", "HttpStatusCode", "Message" })
        {
            var p = args.GetType().GetProperty(name);
            if (p == null) continue;
            var value = Convert.ToString(p.GetValue(args, null));
            if (name == "Message" && !value.StartsWith("DOM:") && !value.Contains("Error") && !value.Contains("failed")) continue;
            lock (Json) File.AppendAllText("skin.log", name + " " + value.Substring(0, Math.Min(1000, value.Length)) + Environment.NewLine);
        }
    }

    private static async Task TestSkin(object input)
    {
        var root = Environment.CurrentDirectory;
        Check(SetDllDirectory(Path.Combine(root, @"OverlayPluginCef\x64")), "isolated CEF folder selected");
        var assembly = Assembly.LoadFrom("HtmlRenderer.dll");
        Log("HtmlRenderer " + assembly.GetName().Version);
        var type = assembly.GetType("RainbowMage.HtmlRenderer.Renderer", true);
        type.GetMethod("Initialize").Invoke(null, new object[] { root, root, false });
        try
        {
            object renderer = null;
            Form window = null;
            int ready = 0;
            for (var i = 0; i < 80 && ready < 5; ++i)
            {
                await Task.Delay(410);
                var reply = await Send(input);
                string status = (string)reply["meterStatus"];
                Log("skin " + status);
                if (status == "failed" || status == "source" || status == "unavailable") break;
                if (status == "streaming") ++ready;
                if (window != null) continue;
                window = Application.OpenForms.Cast<Form>().SingleOrDefault(f => f.GetType().Name == "OverlayForm");
                if (window == null) continue;
                window.Location = new Point(-24000, -24000);
                renderer = window.GetType().GetProperty("Renderer").GetValue(window, null);
                foreach (var name in new[] { "BrowserError", "BrowserLoad", "BrowserConsoleLog" })
                {
                    var evt = type.GetEvent(name);
                    if (evt != null) evt.AddEventHandler(renderer, Delegate.CreateDelegate(evt.EventHandlerType,
                        typeof(PracticeActHost).GetMethod("TraceBrowser", Internal)));
                }
            }
            Check(renderer != null, "the selected ACT renderer created the DPS window");
            var main = Advanced_Combat_Tracker.ActGlobals.oFormActMain;
            Check(main.InCombat && main.ActiveZone.ActiveEncounter.Damage == 0 && window.TopMost,
                "a matching TOP practice frame shows a separate topmost meter without changing the parser encounter");
            Check(!(bool)window.GetType().GetProperty("Locked").GetValue(window, null) &&
                !(bool)window.GetType().GetProperty("IsClickThru").GetValue(window, null),
                "the temporary DPS window accepts clicks and drags");
            type.GetMethod("ExecuteScript", new[] { typeof(string) }).Invoke(renderer,
                new object[] { "console.log('DOM:'+document.body.innerText.slice(0,950))" });
            var screenshot = Task.Run(() => (Bitmap)type.GetMethod("Screenshot").Invoke(renderer, null));
            await Task.Delay(250);
            window.Width += 1;
            if (await Task.WhenAny(screenshot, Task.Delay(2000)) == screenshot)
                using (var bitmap = await screenshot)
                    if (bitmap != null) bitmap.Save("MopiMopi2.png", System.Drawing.Imaging.ImageFormat.Png);
            await Task.Delay(200);
            Check(ready >= 5 && File.Exists("MopiMopi2.png"), "MopiMopi2 connected to the ACT encounter and rendered a frame");
            var contents = File.ReadAllText("skin.log").Replace(",", "");
            Check(contents.Contains("YOU\t2222") && contents.Contains("9000") && contents.Contains("YOU\t1660") &&
                contents.Contains("6723"), "real page displays ACT's rounded SCH DPS, HPS, damage and healing");
            var stopped = await Send(new { version = 1, client = Client, release = true });
            Check((string)stopped["status"] == "released" && window.IsDisposed, "provider switch disposes the temporary window");
            main.EndCombat(true);
            Check(!main.InCombat, "the parser owns its normal combat exit");
            await TestExistingBridge(assembly, input);
            await Task.Delay(300);
        }
        finally
        {
            plugin.cbEnabled.Checked = false;
            type.GetMethod("Shutdown").Invoke(null, null);
        }
    }

    private static async Task TestExistingBridge(Assembly assembly, object input)
    {
        var path = Path.Combine(Directory.CreateDirectory("Overlays").FullName, "ActMeter.html");
        using (var source = helper.GetManifestResourceStream("ActMeter.html"))
        using (var target = File.Create(path)) source.CopyTo(target);
        var url = new Uri(path).AbsoluteUri + "?style=MopiMopi2";
        var kind = assembly.GetType("RainbowMage.HtmlRenderer.OverlayForm", true);
        var otherUrl = new Uri(path).AbsoluteUri + "?style=Ember";
        var match = helper.GetType("Moniqi.Desktop.ActSkins").GetMethod("MatchesBridge", Internal);
        Func<string, bool> accepts = value => (bool)match.Invoke(null, new object[] { value, "MopiMopi2" });
        Check(accepts(url) && accepts(url + "&other=1") && !accepts(otherUrl) &&
            !accepts(new Uri(path).AbsoluteUri + "?style=https%3A%2F%2Fexample.org%2Fprivate&page=unrelated") &&
            !accepts(otherUrl + "#?style=MopiMopi2"), "a saved bridge must match the selected preset, never another or custom page");
        using (var other = (Form)Activator.CreateInstance(kind, "Other ACT DPS", Guid.NewGuid().ToString(), otherUrl, 30, null))
        using (var original = (Form)Activator.CreateInstance(kind, "Existing ACT DPS", Guid.NewGuid().ToString(), url, 30, null))
        {
            originalOverlay = original;
            otherOverlay = other;
            original.StartPosition = FormStartPosition.Manual;
            var edge = Screen.AllScreens.OrderByDescending(s => s.WorkingArea.Right).First().WorkingArea;
            original.Bounds = new Rectangle(edge.Right - 475, edge.Bottom - 329, 467, 321);
            other.StartPosition = FormStartPosition.Manual;
            other.Bounds = original.Bounds;
            kind.GetProperty("IsClickThru").SetValue(other, true, null);
            var otherRenderer = kind.GetProperty("Renderer").GetValue(other, null);
            otherRenderer.GetType().GetMethod("BeginRender", Type.EmptyTypes).Invoke(otherRenderer, null);
            other.Show();
            kind.GetProperty("IsClickThru").SetValue(original, true, null);
            kind.GetProperty("Locked").SetValue(original, true, null);
            var renderer = kind.GetProperty("Renderer").GetValue(original, null);
            renderer.GetType().GetMethod("BeginRender", Type.EmptyTypes).Invoke(renderer, null);
            original.Show();
            var bounds = original.Bounds;
            int ready = 0;
            for (int n = 0; n < 45 && ready < 4; ++n)
            {
                await Task.Delay(425);
                var reply = await Send(input);
                if ((string)reply["meterStatus"] == "existing") ++ready;
                if (n == 0)
                {
                    foreach (var f in Application.OpenForms.Cast<Form>().Where(f => f.GetType() == kind))
                    {
                        var identify = helper.GetType("Moniqi.Desktop.ActSkins").GetMethod("Identify", Internal);
                        Log("fixture original=" + (f == original) + " state=" + reply["meterStatus"] + " visible=" + f.Visible +
                            " invoke=" + f.InvokeRequired + " bounds=" + f.Bounds + " edge=" + edge + " skin=" +
                            identify.Invoke(null, new[] { kind.GetProperty("Url").GetValue(f, null) }));
                    }
                }
                if (Application.OpenForms.Cast<Form>().Count(f => f.GetType() == kind) != 2)
                    throw new InvalidOperationException("duplicate DPS window opened");
            }
            Check(ready == 4 && original.Visible && original.Bounds == bounds &&
                (string)kind.GetProperty("Url").GetValue(original, null) == url, "the existing bridge streams in its original window without a second overlay");
            Check(!(bool)kind.GetProperty("IsClickThru").GetValue(original, null) &&
                !(bool)kind.GetProperty("Locked").GetValue(original, null) &&
                (bool)kind.GetProperty("IsClickThru").GetValue(other, null),
                "only the borrowed skin is interactive during practice");
            var capture = Task.Run(() => (Bitmap)renderer.GetType().GetMethod("Screenshot").Invoke(renderer, null));
            await Task.Delay(180);
            renderer.GetType().GetMethod("ExecuteScript", new[] { typeof(string) }).Invoke(renderer,
                new object[] { "document.body.style.opacity='0.999'" });
            if (await Task.WhenAny(capture, Task.Delay(1900)) == capture)
                using (var bitmap = await capture)
                    if (bitmap != null) bitmap.Save("original-MopiMopi2.png", System.Drawing.Imaging.ImageFormat.Png);
            await Send(new { version = 1, client = Client, release = true });
            Check(!original.IsDisposed && original.Visible && original.Bounds == bounds &&
                (bool)kind.GetProperty("IsClickThru").GetValue(original, null) &&
                (bool)kind.GetProperty("Locked").GetValue(original, null) &&
                (string)kind.GetProperty("Url").GetValue(original, null) == url, "release leaves the original overlay, placement, click-through and URL intact");
            original.Hide();
            original.Location = new Point(edge.Right - 1, edge.Bottom - 1);
            bounds = original.Bounds;
            await Task.Delay(425);
            await Send(input);
            var second = Application.OpenForms.Cast<Form>().Single(f => f != original && f != other && f.GetType() == kind);
            Check(!original.Visible && original.Bounds == bounds && second.Visible &&
                Screen.AllScreens.Any(s => Rectangle.Intersect(s.WorkingArea, second.Bounds).Width >= 180 &&
                    Rectangle.Intersect(s.WorkingArea, second.Bounds).Height >= 90),
                "hidden original stays hidden while the ACT renderer opens a temporary skin");
            await Send(new { version = 1, client = Client, release = true });
            Check(second.IsDisposed && !original.IsDisposed && !original.Visible, "release disposes only the temporary overlay");
            Check(other.Visible && !other.IsDisposed && (string)kind.GetProperty("Url").GetValue(other, null) == otherUrl,
                "unrelated visible skin survives both practice and the hidden-window fallback");
        }
        originalOverlay = otherOverlay = null;
    }
}
