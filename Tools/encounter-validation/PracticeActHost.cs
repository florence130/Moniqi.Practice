// Compile against the user's ACT API in a fresh portable folder. This is a test host only.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Advanced_Combat_Tracker;

internal static partial class PracticeActHost
{
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private static readonly string Client = Guid.NewGuid().ToString("N");
    private const BindingFlags Internal = BindingFlags.NonPublic | BindingFlags.Static;
    private static Assembly helper;
    private static ActPluginData plugin;
    private static Type frame;
    private static MethodInfo exchange;
    private static string pipe;
    private static bool started;
    private static void Log(string s) { File.AppendAllText("result.log", s + Environment.NewLine); }
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Log("PASS " + message);
    }

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            if (!args.Contains("-portable") || !args.Contains("-noload") || !File.Exists("fixture.json"))
                throw new InvalidOperationException("Use the isolated test runner.");
            helper = Assembly.LoadFrom(File.ReadAllText("helper.path"));
            PrepareProfile();
            var timer = new System.Windows.Forms.Timer { Interval = 150 };
            timer.Tick += async delegate
            {
                foreach (var form in Application.OpenForms.Cast<Form>().ToArray())
                {
                    if (form.GetType().Name == "OverlayForm")
                    {
                        if (form != originalOverlay && form != otherOverlay) form.Location = new Point(-24000, -24000);
                        continue;
                    }
                    form.Opacity = 0;
                    form.ShowInTaskbar = false;
                    form.Location = new Point(-24000, -24000);
                }
                var main = ActGlobals.oFormActMain;
                if (started || main == null || !main.InitActDone || CombatantData.ColumnDefs.Count == 0) return;
                started = true;
                try { await Test(main); Log("PASS completed"); Environment.Exit(0); }
                catch (Exception err) { Log(err.ToString()); Environment.Exit(1); }
            };
            Application.Idle += delegate { if (!timer.Enabled) timer.Start(); };
            ActLoader.Main(args);
            return 1;
        }
        catch (Exception err) { Log(err.ToString()); return 1; }
    }

    private static void PrepareProfile()
    {
        string root = Environment.CurrentDirectory;
        bool cafe = File.Exists("cafe.flag");
        string config = cafe ? @"AppData\Advanced Combat Tracker\Config\CafeACT.config.xml" : @"Config\Advanced Combat Tracker.config.xml";
        string folder = Path.GetDirectoryName(config);
        Directory.CreateDirectory(folder);
        const string receiver = @"Plugins\Moniqi.Practice\Moniqi.Practice.ACT.dll";
        if (File.Exists(config) || File.Exists("Advanced Combat Tracker.exe") ||
            !File.Exists(@"Plugins\EmptyParser.dll") || !File.Exists("PracticeActHost.exe"))
            throw new InvalidOperationException("The test profile must be empty.");
        string parser = @"Plugins\FFXIV_ACT_Plugin.dll";
        if (cafe)
        {
            parser = Path.Combine(root, @"Plugins\FFXIV_ACT_Plugin\FFXIV_ACT_Plugin.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(parser));
            File.WriteAllText(parser, "inert parser marker");
            File.WriteAllText("CafeACT.exe", "inert installation marker");
        }
        else
        {
            File.WriteAllText("ACT.DieMoe.version", "isolated test");
            File.WriteAllText("Advanced Combat Tracker.exe", "inert installation marker");
        }
        string original = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<Config>\r\n" +
            "    <!-- keep the user's existing choices -->\r\n    <ActPlugins>\r\n" +
            "        <Plugin Enabled=\"True\" Path=\"" + System.Security.SecurityElement.Escape(parser) + "\" />\r\n" +
            "    </ActPlugins>\r\n    <Other Value='测试 &amp; keep' />\r\n</Config>\r\n";
        File.WriteAllText(config, original, new UTF8Encoding(true));
        var bytes = File.ReadAllBytes(config);
        var setup = helper.GetType("Moniqi.Desktop.PracticeActSetup", true);
        var apply = setup.GetMethod("Apply", Internal);
        Func<bool, string, bool, string> change = (remove, digest, busy) => (string)apply.Invoke(null,
            new object[] { root, remove, digest, new Func<bool>(() => busy) });
        Action<Action, string> refuse = (action, message) =>
        {
            try { action(); }
            catch (TargetInvocationException e)
            {
                if (!(e.InnerException is IOException) && !(e.InnerException is InvalidDataException) &&
                    !(e.InnerException is System.Xml.XmlException)) throw;
                Check(true, message);
                return;
            }
            throw new InvalidOperationException(message);
        };
        refuse(() => change(false, null, true), "a running host blocks registration");
        Check(bytes.SequenceEqual(File.ReadAllBytes(config)) && !File.Exists(receiver), "no writes while ACT is running");
        File.WriteAllText(config, "<!DOCTYPE Config><Config/>");
        refuse(() => change(false, null, false), "DTD and unexpected configuration rejected");
        File.WriteAllBytes(config, bytes);
        var hash = change(false, null, false);
        var updated = File.ReadAllBytes(config);
        Check(hash.Length == 64 && File.Exists(receiver) && bytes.SequenceEqual(File.ReadAllBytes(
            Directory.GetFiles(folder, "*.bak").Single())), "console resource installed with byte-exact backup");
        if (File.Exists("plugin.path"))
            Check(File.ReadAllBytes(receiver).SequenceEqual(File.ReadAllBytes(File.ReadAllText("plugin.path"))),
                "packaged reader equals the independently built plugin");
        Check(change(false, hash, false) == hash && updated.SequenceEqual(File.ReadAllBytes(config)) &&
            Directory.GetFiles(folder, "*.bak").Length == 1, "second registration makes no change");
        string path = System.Security.SecurityElement.Escape(cafe ? Path.Combine(root, receiver) : receiver);
        File.WriteAllText(config, File.ReadAllText(config).Replace("Enabled=\"True\" Path=\"" + path,
            "Enabled=\"False\" Path=\"" + path));
        refuse(() => change(false, hash, false), "manually disabled entry stays disabled");
        File.WriteAllBytes(config, updated);
        File.AppendAllText(receiver, "changed");
        refuse(() => change(true, hash, false), "foreign or modified component is preserved");
        using (var stream = helper.GetManifestResourceStream(cafe ? "Moniqi.Practice.Cafe.ACT.dll" : "Moniqi.Practice.ACT.dll"))
        using (var output = File.Create(receiver)) stream.CopyTo(output);
        Check(change(true, hash, false) == null && bytes.SequenceEqual(File.ReadAllBytes(config)) && !File.Exists(receiver),
            "removal restores identical settings without restoring over other plugins");
        change(false, null, false);
        // The test executable has its own portable profile name. It must only load our empty
        // parser and the entry that the packaged console itself just registered.
        File.WriteAllText(@"Config\PracticeActHost.config.xml", File.ReadAllText(config)
            .Replace(System.Security.SecurityElement.Escape(parser), @"Plugins\EmptyParser.dll"));
    }

    private static async Task<Dictionary<string, object>> Send(object request)
    {
        var body = Json.Deserialize(Json.Serialize(request), frame);
        var pending = (Task)exchange.Invoke(null, new object[] { pipe, body, CancellationToken.None });
        await pending;
        string json = Json.Serialize(pending.GetType().GetProperty("Result").GetValue(pending, null));
        var reply = Json.Deserialize<Dictionary<string, object>>(json);
        Log("receipt " + reply["status"] + " next=" + reply["next"] + " damage=" + reply["damage"] +
            " healed=" + reply["healed"] + " meter=" + reply["meter"]);
        Check((string)reply["client"] == (string)frame.GetProperty("client").GetValue(body, null), "correlated desktop reply");
        return reply;
    }

    private static void CaptureWindow(FormActMain main, string name)
    {
        // The optional window bitmap helper was added after the 3.5 and 3.6 hosts.
        var print = typeof(FormActMain).GetMethod("PrintWindow", BindingFlags.Static | BindingFlags.Public,
            null, new[] { typeof(IntPtr) }, null);
        if (print == null)
        {
            Capture(main, name);
            return;
        }
        using (var bitmap = (Image)print.Invoke(null, new object[] { main.Handle }))
            bitmap.Save(name + ".png", System.Drawing.Imaging.ImageFormat.Png);
    }

    private static void Capture(Control control, string name)
    {
        using (var bitmap = new Bitmap(control.Width, control.Height))
        {
            control.DrawToBitmap(bitmap, new Rectangle(Point.Empty, control.Size));
            bitmap.Save(name + ".png", System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (Control child in Descendants(c)) yield return child;
        }
    }

    private static Dictionary<string, object> SkinRows(object input)
    {
        var receiver = plugin.pluginObj.GetType();
        var assembly = receiver.Assembly;
        var f = Json.Deserialize(Json.Serialize(input), assembly.GetType("Moniqi.PracticeAct.ActWire+Frame"));
        object encounter = receiver.GetField("combat", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(plugin.pluginObj);
        var read = assembly.GetType("Moniqi.PracticeAct.ActDpsOverlay").GetMethod("ReadMeter", Internal);
        var data = (Dictionary<string, object>)read.Invoke(null, new[] { f, encounter });
        File.WriteAllText("skin-data.json", Json.Serialize(data));
        return (Dictionary<string, object>)data["Combatant"];
    }

    private static async Task Test(FormActMain main)
    {
        Check(Path.GetFullPath(main.AppDataFolder.FullName).TrimEnd('\\') == Environment.CurrentDirectory &&
            main.TemporaryFolder.FullName.StartsWith(Environment.CurrentDirectory + "\\", StringComparison.OrdinalIgnoreCase),
            "ACT portable profile and temp are isolated");
        Log("ACT " + typeof(EncounterData).Assembly.GetName().Version);
        // This portable profile has no game parser or saved column configuration.
        // Exercise ACT's built-in table setup instead of attaching the live game parser.
        Log("defaults " + String.Join(" ", CombatantData.ColumnDefs.Values.Where(c => c.DefaultVisible).Select(c => c.Label)));
        main.ValidateLists();
        main.ValidateTableSetup();
        var type = helper.GetType("Moniqi.Desktop.PracticeActLink", true);
        frame = helper.GetType("Moniqi.PracticeAct.ActWire+Frame", true);
        exchange = type.GetMethod("Exchange", Internal);
        var nameFor = helper.GetType("Moniqi.PracticeAct.ActWire").GetMethod("NameFor", Internal);
        pipe = (string)nameFor.Invoke(null, new object[] { Environment.CurrentDirectory });
        Check((string)nameFor.Invoke(null, new object[] { Environment.CurrentDirectory.ToUpperInvariant() + "\\" }) == pipe &&
            (string)nameFor.Invoke(null, new object[] { Environment.CurrentDirectory + "\\Other" }) != pipe &&
            !pipe.Contains(Environment.CurrentDirectory), "the desktop targets one portable ACT directory without disclosing its path");
        plugin = main.ActPlugins.Single(p => p.tpPluginSpace.Text == "塔塔露练习");
        Check(plugin.pluginObj != null && plugin.cbEnabled.Checked && main.ActPlugins.Count == 2,
            "ACT automatically loaded the registered reader on startup, without a manual DLL selection");
        await Task.Delay(450);
        int initial = main.ZoneList.Count;
        var active = main.ActiveZone;
        var before = ActGlobals.charName;
        var idle = await Send(new { version = 1, client = Client, live = false });
        Check((string)idle["status"] == "idle" && main.ZoneList.Count == initial, "no preview or idle encounter");
        await CheckPracticePartyNotice();
        var busy = await Send(new { version = 1, client = Guid.NewGuid().ToString("N"), live = false });
        Check((string)busy["status"] == "busy" && !(bool)busy["tts"], "a second desktop cannot take over");
        var said = new List<string>();
        main.PlayTtsMethod = text => said.Add(text);
        var voice = new { version = 1, client = Client, speechId = Guid.NewGuid().ToString("N"), speech = "准备躲避" };
        var spoken = await Send(voice);
        await Send(voice);
        var nextVoice = new { version = 1, client = Client, speechId = Guid.NewGuid().ToString("N"), speech = "上北踩塔" };
        await Send(nextVoice);
        await Send(nextVoice);
        await Send(voice);
        Check((bool)idle["tts"] && (string)spoken["speechId"] == voice.speechId && said.SequenceEqual(new[] { voice.speech, nextVoice.speech }) &&
            main.ZoneList.Count == initial, "ACT called TTS exactly once for each of two repeated events, without WebSocket or a fake encounter");
        Check(helper.GetType("Moniqi.Desktop.ChairBoard") == null && helper.GetType("Moniqi.Desktop.ChairOverlay") == null &&
            frame.GetProperty("board") == null, "no desktop minimap or ACT board payload");
        var preview = await Send(new { version = 1, client = Client, preview = true, meter = true, style = "MopiMopi2", timeline = true,
            seconds = 10, cues = new[] { new { from = 12, until = 15, title = "分散站位" } } });
        Check((string)preview["status"] == "preview" && !preview.ContainsKey("map") && !(bool)preview["meter"] &&
            (string)preview["meterStatus"] == "unavailable" &&
            (bool)preview["timeline"] && main.ZoneList.Count == initial && main.ActiveZone == active,
            "absent OverlayPlugin does not create a substitute DPS table or preview encounter");
        var previewPanel = Application.OpenForms.Cast<Form>().Single(f => f.GetType().Name == "PracticeWindow");
        Check(!previewPanel.Text.Contains("地图"), "the only preview is the report");
        Capture(previewPanel, "preview-panel");
        var page = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText("fixture.json"));
        var invalid = await Send(new { version = 1, client = Client, preview = true, page });
        Check((string)invalid["status"] == "error" && main.ZoneList.Count == initial, "preview cannot submit real statistics");
        var input = new { version = 1, client = Client, page, live = true, meter = true, style = "MopiMopi2", timeline = true,
            phase = "P2 · 测试", seconds = 8, cues = new[] { new { from = 12, until = 15, title = "分散站位" },
                new { from = 19, until = 22, title = "集合分摊" } } };
        var first = await Send(input);
        Log("plugin: " + plugin.lblPluginStatus.Text);
        Check((string)first["status"] == "ok" && (int)first["next"] == 4, "accepted all four runtime settlements");
        Check(!(bool)first["meter"] && (string)first["meterStatus"] == "unavailable" && (bool)first["timeline"] &&
            !first.ContainsKey("map"), "timeline remains independent when the renderer is unavailable");
        Check(main.ZoneList.Count == initial + 1 && main.ActiveZone == active && !main.InCombat && ActGlobals.charName == before,
            "native practice zone did not take over normal combat");
        var zone = main.ZoneList.Single(z => z.ZoneName.StartsWith("塔塔露练习"));
        var encounter = zone.ActiveEncounter;
        var sch = encounter.GetCombatant("H2 SCH");
        Check(encounter.Damage == 9000 && encounter.Healed == 6723 && sch.Healed == 6723 && sch.Heals == 2 &&
            encounter.GetCombatant("ST PLD").HealsTaken == 6723, "native SCH, ST and total damage/healing match runtime HP changes");
        Log("native ACT: duration=" + encounter.Duration + " DPS=" + encounter.DPS);
        Check(encounter.Duration.TotalSeconds > 0 && encounter.DPS > 0, "native DPS uses elapsed combat time");
        var rows = SkinRows(input);
        var you = (Dictionary<string, string>)rows["YOU"];
        Check(rows.Count == 8 && you["Job"] == "SCH" && you["damage"] == "9000" && you["healed"] == "6723" &&
            you["hits"] == "2" && you["heals"] == "2" && you["encdps"] == encounter.DPS.ToString("F2", CultureInfo.InvariantCulture) &&
            you["enchps"] == (6723 / encounter.Duration.TotalSeconds).ToString("F2", CultureInfo.InvariantCulture),
            "MopiMopi2 receives all eight seats and the native SCH damage, healing, counts, DPS and HPS");
        if (File.Exists("HtmlRenderer.dll"))
        {
            page["pull"] = Guid.NewGuid().ToString("N");
            page["zone"] = 1122;
            main.LastKnownTime = DateTime.Now;
            main.ChangeZone("TOP parser signal");
            Check(main.SetEncounter(DateTime.Now, "Other", "Target") && main.InCombat,
                "the ordinary parser also reports combat during the simulated TOP pull");
            var omega = new { version = 1, client = Client, page, live = true, practiceZone = 1122,
                meter = true, style = "MopiMopi2" };
            await TestSkin(omega);
            return;
        }
        var panel = Application.OpenForms.Cast<Form>().Single(f => f.GetType().Name == "PracticeWindow");
        Check(panel == previewPanel && !panel.Text.Contains("地图"), "no second window during a pull");
        Capture(panel, "act-timeline");
        await Task.Delay(2200);
        Log("tree " + String.Join(" / ", main.MainTreeView.Nodes.Cast<TreeNode>().Select(n => n.Text)));
        Log("selected " + (main.MainTreeView.SelectedNode == null ? "-" : main.MainTreeView.SelectedNode.Text));
        main.StartPosition = FormStartPosition.Manual;
        main.Location = new Point(-20000, -20000);
        main.Opacity = 0;
        main.ShowInTaskbar = false;
        main.WindowState = FormWindowState.Normal;
        main.Size = new Size(1220, 700);
        if (!main.Visible) main.Show();
        for (Control c = main.MainTreeView; c != null; c = c.Parent)
            if (c is TabPage && c.Parent is TabControl) ((TabControl)c.Parent).SelectedTab = (TabPage)c;
        await Task.Delay(900);
        var table = Descendants(main).OfType<ListView>().Single(c => c.Name == "lvDG");
        Log("native columns " + String.Join(" | ", table.Columns.Cast<ColumnHeader>().Select(c => c.Text)));
        Log("native rows " + table.Items.Count + " virtual=" + table.VirtualMode + " draw=" + table.OwnerDraw);
        for (var i = 0; i < table.Items.Count; i++)
            Log("row " + String.Join(" | ", table.Items[i].SubItems.Cast<ListViewItem.ListViewSubItem>().Select(c => c.Text)));
        Func<string, ListViewItem> findRow = name => Enumerable.Range(0, table.Items.Count).Select(i => table.Items[i])
            .Single(row => row.Text == name);
        var scholarRow = findRow("H2 SCH");
        Func<ListViewItem, string, double> number = (row, key) => Double.Parse(row.SubItems[
            table.Columns.Cast<ColumnHeader>().Single(c => c.Text.EndsWith(key, StringComparison.Ordinal)).Index].Text,
            CultureInfo.CurrentCulture);
        Check(number(scholarRow, "Damage") == 9000 && Math.Abs(number(scholarRow, "EncDPS") - encounter.DPS) < .01 &&
            Math.Abs(number(scholarRow, "EncHPS") - 6723 / encounter.Duration.TotalSeconds) < .01,
            "rendered ACT main table contains SCH 9000 damage and matching DPS and HPS");
        Capture(main, "act-main");
        CaptureWindow(main, "act-window");
        Check(main.MainTreeView.Nodes.Cast<TreeNode>().Any(n => n.Text.StartsWith(zone.ZoneName) &&
            n.Nodes.Cast<TreeNode>().Any(t => t.Text.Contains("绝龙诗"))), "ACT main tree contains the named encounter");
        var again = await Send(input);
        Check((int)again["next"] == 4 && encounter.Damage == 9000 && sch.Heals == 2, "lost acknowledgement does not replay a swing");
        plugin.cbEnabled.Checked = false;
        await Task.Delay(500);
        Check(!Application.OpenForms.Cast<Form>().Any(f => f.GetType().Name == "PracticeWindow"), "unload closes ACT practice views");
        plugin.cbEnabled.Checked = true;
        await Task.Delay(500);
        var reloaded = await Send(input);
        Check((int)reloaded["next"] == 4 && main.ZoneList.Count == initial + 1 && sch.Heals == 2, "hot reload reuses ACT data without duplicates");
        var second = Json.Deserialize<Dictionary<string, object>>(File.ReadAllText("fixture.json"));
        main.MainTreeView.AfterSelect += (sender, args) => Log("selected node " + args.Node.Text);
        second["first"] = 5;
        second["count"] = 6;
        second["hits"] = new[] { new { ms = 9900, seat = 7, target = -1, action = 7, amount = 17 } };
        var gap = await Send(new { version = 1, client = Client, page = second });
        Check((string)gap["status"] == "sync" && (int)gap["next"] == 4 && encounter.Damage == 9000,
            "an out-of-order batch requests the missing cursor without advancing");
        second["first"] = 4;
        second["count"] = 13;
        second["damage"] = 9900;
        second["hits"] = Enumerable.Range(0, 9).Select(seat => new { ms = 9200 + 100 * seat, seat,
            target = -1, action = 7, amount = 100 }).ToArray();
        var added = await Send(new { version = 1, client = Client, page = second, live = true, meter = true });
        Check((string)added["status"] == "ok" && encounter.Damage == 9900 &&
            encounter.GetAllies().Count == 9 && encounter.GetCombatant("LB 极限技").Damage == 100,
            "one live encounter advances to eight party seats and a separate limit break");
        rows = SkinRows(new { page = second, style = "MopiMopi2" });
        Check(rows.Count == 9 && ((Dictionary<string, string>)rows["LB"])["damage"] == "100", "overlay receives LB separately");
        await Task.Delay(1800);
        Log("updated list: " + table.Items.Count + " selected " + (main.MainTreeView.SelectedNode == null ? "-" : main.MainTreeView.SelectedNode.Text));
        for (var i = 0; i < table.Items.Count; i++)
            Log("updated " + String.Join(" | ", table.Items[i].SubItems.Cast<ListViewItem.ListViewSubItem>().Select(c => c.Text)));
        CaptureWindow(main, "act-party");
        Check(table.Items.Count == 10 && number(findRow("H2 SCH"), "Damage") == 9100 &&
            number(findRow("LB 极限技"), "Damage") == 100, "ACT refreshed existing main table cells and new rows during the pull");
        second["ended"] = true;
        var end = await Send(new { version = 1, client = Client, page = second, live = false });
        Check((string)end["status"] == "ended" && !encounter.Active && encounter.Healed == 6723, "terminal page closes only practice encounter");
        main.LastKnownTime = DateTime.Now;
        main.ChangeZone("Non-practice test");
        Check(main.SetEncounter(DateTime.Now, "Other", "Target") && main.InCombat && main.ActiveZone != zone,
            "ordinary ACT parser can still start an independent encounter");
        var ordinary = main.ActiveZone;
        page["pull"] = Guid.NewGuid().ToString("N");
        page["ended"] = false;
        var restarted = await Send(input);
        Check((string)restarted["status"] == "ok" && main.ActiveZone == ordinary && main.InCombat &&
            !(bool)restarted["meter"] && (string)restarted["meterStatus"] == "combat" &&
            ordinary.ActiveEncounter.Damage == 0 && zone.ActiveEncounter.Damage == 9900,
            "a fresh practice pull cannot interrupt or contaminate ordinary ACT combat");
        var last = main.ZoneList.Last(z => z.ZoneName.StartsWith("塔塔露练习"));
        main.ZoneList.Remove(last);
        var cleared = await Send(input);
        Check((string)cleared["status"] == "cleared" && !main.ZoneList.Contains(last),
            "a manually cleared practice encounter is not restored by the next poll");
        page["pull"] = Guid.NewGuid().ToString("N");
        page["lost"] = 3;
        var lost = await Send(input);
        Check((string)lost["status"] == "partial" && (int)lost["lost"] == 3 &&
            (int)lost["damage"] == 9000 && (int)lost["healed"] == 6723 &&
            main.ZoneList.Last(z => z.ZoneName.StartsWith("塔塔露练习")).ActiveEncounter.Title.Contains("部分记录"),
            "a new pull recovers and explicitly labels missing room rows");
        plugin.cbEnabled.Checked = false;
    }
}
