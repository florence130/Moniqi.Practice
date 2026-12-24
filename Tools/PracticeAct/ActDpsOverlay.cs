using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Moniqi.Desktop;
using static Moniqi.PracticeAct.ActWire;
using static Moniqi.PracticeAct.CombatData;

namespace Moniqi.PracticeAct
{
    // Use the renderer already initialized by this copy of OverlayPlugin. Never load a
    // second CEF runtime or register a practice window in the user's saved overlay list.
    internal sealed class ActDpsOverlay : IDisposable
    {
        private const string OverlayType = "RainbowMage.HtmlRenderer.OverlayForm";
        private readonly ActMiniParse feed = new ActMiniParse { Installation = AppDomain.CurrentDomain.BaseDirectory };
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private Form temporary, original;
        private string current, originalUrl;
        private bool restoreClickThru, restoreLocked;
        private DateTime nextAttempt, nextUpdate, loadingSince;
        private Rectangle? lastPosition;
        private string lastStatus;
        private bool lastPreview, lastPaused;
        private string lastPull;

        internal static Dictionary<string, object> ReadMeter(Frame frame, PracticeEncounter combat)
        {
            if (frame.preview)
            {
                var example = Enumerable.Range(0, Seats.Length).Select(i => new MeterEntry {
                    Role = i, Player = i == 7, Job = DefaultPreviewJobs[i], Damage = DefaultPreviewDamages[i],
                    Name = Seats[i], Hits = 1 }).ToArray();
                return ForSkin(BuildCombatData(example, 60, "练习预览 · 样式测试", "塔塔露练习场", true), frame.style);
            }
            // Summary-only clients and initial page catch-up have no complete ACT
            // encounter yet. Display the anonymous exercise totals without ever
            // inserting them into the per-hit ACT table.
            if (combat?.Encounter == null || frame.page?.jobs?.Length != Seats.Length || frame.page.hits == null ||
                frame.page.first + frame.page.hits.Length < frame.page.count)
            {
                if (!frame.live || frame.totals is not { Length: > 0 and <= 9 } totals ||
                    !(frame.meterSeconds >= 0 && frame.meterSeconds <= 86400) ||
                    totals.Any(r => r == null || r.seat is < 0 or > 8 || r.damage is < 0 or > 1000000000000L) ||
                    totals.Select(r => r.seat).Distinct().Count() != totals.Length) return null;
                var summary = totals.Select(r => new MeterEntry { Role = r.seat, Player = r.self,
                    Job = r.job, Damage = r.damage, Name = r.seat == Seats.Length ? "LB" : Seats[r.seat] }).ToArray();
                var zone = PracticeEncounter.Duty((int)frame.practiceZone);
                return ForSkin(BuildCombatData(summary, frame.meterSeconds, zone + " · 练习", zone,
                    !frame.paused, minimumHits: summary.Any(r => r.Damage > 0) ? 1 : 0), frame.style);
            }
            var encounter = combat.Encounter;
            var members = encounter.GetAllies().Where(c => combat.Seat(c.Name) >= 0).ToDictionary(c => combat.Seat(c.Name));
            var rows = new List<MeterEntry>();
            for (int i = 0; i <= Seats.Length; ++i)
            {
                if (!members.TryGetValue(i, out var c) && i == Seats.Length) continue;
                rows.Add(new MeterEntry {
                    Role = i, Player = frame.page.self == i, Name = i == Seats.Length ? "LB" : Seats[i],
                    Job = i == Seats.Length ? 0 : frame.page.jobs[i], Damage = c?.Damage ?? 0, Healed = c?.Healed ?? 0,
                    Hits = c?.Hits ?? 0, Heals = c?.Heals ?? 0
                });
            }
            return ForSkin(BuildCombatData(rows, encounter.Duration.TotalSeconds, encounter.Title,
                PracticeEncounter.Duty(frame.page.zone), !frame.paused && !frame.page.ended), frame.style);
        }

        private static string Url(Form window) => window.GetType().GetProperty("Url")?.GetValue(window) as string;
        private static object Renderer(Form window) => window.GetType().GetProperty("Renderer")?.GetValue(window);
        internal static bool UsablePlacement(Rectangle bounds, Rectangle area)
        {
            var visible = Rectangle.Intersect(bounds, area);
            return visible.Width >= 180 && visible.Height >= 90 && visible.Top <= bounds.Top + 12;
        }

        private static bool OnScreen(Rectangle bounds) => Screen.AllScreens.Any(s => UsablePlacement(bounds, s.WorkingArea));

        internal void Present(Frame frame, PracticeEncounter combat, Receipt receipt, bool formalCombat)
        {
            if (frame.meter && ActSkins.CanOpen(frame.style)) receipt.style = frame.style;
            // ACT also raises InCombat for the local practice start. Never borrow
            // its official window or change its selection while this flag is set.
            bool practice = frame.live && IsPracticeZone(frame.practiceZone) && frame.page?.ended != true &&
                (frame.page != null ? frame.page.zone == frame.practiceZone : frame.totals?.Length > 0);
            if (!frame.meter || !ActSkins.CanOpen(frame.style) || formalCombat && !practice)
            {
                Dispose();
                if (formalCombat && frame.meter) receipt.meterStatus = "combat";
                return;
            }
            try
            {
                var now = DateTime.UtcNow;
                if (current != frame.style || lastPreview != frame.preview || lastPull != frame.page?.pull)
                {
                    Dispose();
                    current = frame.style;
                    lastPreview = frame.preview;
                    lastPull = frame.page?.pull;
                }
                if (now >= nextUpdate || lastPaused != frame.paused)
                {
                    lastPaused = frame.paused;
                    nextUpdate = now.AddMilliseconds(300);
                    lastStatus = Update(frame, combat, now, formalCombat);
                    if (lastStatus != "loading") loadingSince = default;
                    else if (loadingSince == default) loadingSince = now;
                    else if (now - loadingSince > TimeSpan.FromSeconds(15)) lastStatus = "timeout";
                }
                receipt.meterStatus = lastStatus;
                receipt.meter = lastStatus is "streaming" or "existing";
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // An optional overlay failure must not lose an accepted ACT page or interrupt TTS.
                Dispose();
                nextAttempt = DateTime.UtcNow.AddSeconds(5);
                receipt.meterStatus = "failed";
            }
        }

        private string Update(Frame frame, PracticeEncounter combat, DateTime now, bool formalCombat)
        {
            if (now < nextAttempt) return "failed";
            var data = ReadMeter(frame, combat);
            if (data == null) return "waiting";
            var type = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "HtmlRenderer")
                ?.GetType(OverlayType);
            if (type == null || !type.IsPublic || !typeof(Form).IsAssignableFrom(type)) return "unavailable";
            var candidates = Application.OpenForms.Cast<Form>().Where(f => f != temporary && f.GetType() == type &&
                !f.IsDisposed && !f.Disposing && !f.InvokeRequired).Select(f => new { Window = f, Key = ActSkins.Identify(Url(f)) })
                .Where(f => f.Key == frame.style || f.Key == "bridge" && ActSkins.MatchesBridge(Url(f.Window), frame.style))
                .OrderBy(f => f.Key == "bridge").ToArray();
            var match = formalCombat || temporary != null ? null :
                candidates.FirstOrDefault(f => f.Key == "bridge" && f.Window.Visible && OnScreen(f.Window.Bounds));
            if (match != null && match.Window == original && !feed.Connected && loadingSince != default &&
                now - loadingSince > TimeSpan.FromSeconds(5)) match = null;
            if (original != match?.Window || original != null && originalUrl != Url(original))
            {
                ReleaseOriginal();
                // A connection on the outgoing page cannot confirm delivery to its replacement.
                feed.Publish(null);
                loadingSince = default;
            }
            if (match != null)
            {
                CloseTemporary();
                if (original == null)
                {
                    original = match.Window;
                    originalUrl = Url(original);
                    // Borrow only the live form. OverlayPlugin's saved configuration
                    // stays untouched and a later user change is not reset on refresh.
                    restoreClickThru = Unlock(original, "IsClickThru");
                    restoreLocked = Unlock(original, "Locked");
                }
            }
            int port = feed.Publish(data, frame.style, !frame.paused);
            if (port == 0) { CloseTemporary(); return "source"; }
            if (original != null)
            {
                Broadcast(original, new { active = true, style = frame.style, meter = data, preview = frame.preview,
                    miniPort = port, miniReady = feed.Connected });
                return feed.Connected ? "existing" : "loading";
            }

            if (temporary == null || temporary.IsDisposed)
            {
                // Use the selected ACT's own skin origin and CEF profile, including its saved
                // page preferences. A hidden window is only a placement hint. Never unhide it.
                var area = Screen.PrimaryScreen.WorkingArea;
                var bounds = lastPosition ?? candidates.FirstOrDefault()?.Window.Bounds ??
                    new Rectangle(area.Left + 24, area.Top + 82, 540, 370);
                if (!OnScreen(bounds))
                    bounds = new Rectangle(area.Left + 24, area.Top + 82, 540, 370);
                string title = "塔塔露练习 · " + frame.style;
                string url = ActSkins.Address(frame.style, port);
                temporary = (Form)Activator.CreateInstance(type, title, Guid.NewGuid().ToString("D"), url, 30, null);
                temporary.Text = title;
                temporary.StartPosition = FormStartPosition.Manual;
                temporary.Bounds = bounds;
                temporary.ShowInTaskbar = false;
                temporary.TopMost = true;
                Unlock(temporary, "IsClickThru");
                Unlock(temporary, "Locked");
                type.GetMethod("SetAcceptFocus", new[] { typeof(bool) })?.Invoke(temporary, new object[] { false });
                var renderer = Renderer(temporary);
                renderer.GetType().GetMethod("BeginRender", Type.EmptyTypes).Invoke(renderer, null);
                temporary.Show();
                // Show without taking focus from the game, then allow an explicit
                // click to focus skin controls, including text fields.
                type.GetMethod("SetAcceptFocus", new[] { typeof(bool) })?.Invoke(temporary, new object[] { true });
            }
            return temporary.Visible && feed.Connected ? "streaming" : "loading";
        }

        private void Broadcast(Form form, object msg)
        {
            var renderer = Renderer(form);
            var body = "if(typeof window.__OverlayCallback==='function')window.__OverlayCallback(" +
                json.Serialize(new { type = "BroadcastMessage", source = "Moniqi.Practice.v1", msg }) + ");";
            renderer.GetType().GetMethod("ExecuteScript", new[] { typeof(string) }).Invoke(renderer, new object[] { body });
        }

        private static bool Unlock(Form form, string name)
        {
            var property = form.GetType().GetProperty(name);
            if (property?.CanWrite != true || property.GetValue(form) is not true) return false;
            property.SetValue(form, false);
            return true;
        }

        private void ReleaseOriginal()
        {
            var form = original;
            original = null;
            var clickThru = restoreClickThru;
            var locked = restoreLocked;
            restoreClickThru = restoreLocked = false;
            if (form == null || form.IsDisposed || form.Disposing || form.InvokeRequired) return;
            if (locked) form.GetType().GetProperty("Locked")?.SetValue(form, true);
            if (clickThru) form.GetType().GetProperty("IsClickThru")?.SetValue(form, true);
            if (Url(form) == originalUrl && ActSkins.Identify(originalUrl) == "bridge")
                Broadcast(form, new { active = false });
        }

        private void CloseTemporary()
        {
            var form = temporary;
            temporary = null;
            if (form == null || form.IsDisposed) return;
            lastPosition = form.Bounds;
            form.Dispose();
        }

        public void Dispose()
        {
            current = lastStatus = null;
            loadingSince = nextUpdate = default;
            try { ReleaseOriginal(); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
            try { CloseTemporary(); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
            feed.Publish(null);
        }
    }
}
