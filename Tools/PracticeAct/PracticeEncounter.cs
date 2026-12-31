using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Advanced_Combat_Tracker;
using AnoMech.Core.Combat;
using Moniqi.Control.Protocol;
using static Moniqi.PracticeAct.ActWire;

namespace Moniqi.PracticeAct
{
    // The selected practice encounter lives in ACT's own tree. Do not replace ActiveZone,
    // the FFXIV reader, its character name or ACT's ordinary in-combat state.
    internal sealed class PracticeEncounter
    {
        internal static readonly string[] Seats = { "MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4", "LB" };
        private const string Key = "Moniqi.Practice.v1.";
        private readonly FormActMain main;
        private readonly string[] names = new string[9];
        private readonly Dictionary<string, int> allies = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private string pull, title;
        private DateTime origin;
        private int next, missing, lost;
        private bool ended, faulted, dirty;
        internal ZoneData Zone { get; private set; }
        internal EncounterData Encounter { get; private set; }
        internal bool FocusPending { get; private set; }
        private readonly object actionDataLock;

        internal PracticeEncounter(FormActMain form)
        {
            main = form;
            // ACT 3.5 has no public action-data monitor. Both hosts dispatch
            // practice pages to the UI thread and only mutate our own encounter.
            actionDataLock = typeof(FormActMain).GetProperty("AfterCombatActionDataLock")?.GetValue(form);
        }

        internal static string Duty(int zone) => zone switch
        {
            887 => "绝亚历山大", 968 => "绝龙诗", 1122 => "绝欧米茄", 1238 => "绝伊甸", _ => "模拟战斗"
        };
        internal int Seat(string name) => allies.TryGetValue(name, out var seat) ? seat : -1;

        private void Start(PracticeActPage page)
        {
            Close();
            pull = page.pull;
            title = Duty(page.zone) + " · 练习";
            next = missing = lost = 0;
            dirty = faulted = ended = false;
            allies.Clear();
            for (int seat = 0; seat < 9; ++seat)
            {
                var job = seat == 8 ? null : CombatJobCatalog.Find((uint)page.jobs[seat]);
                names[seat] = seat == 8 ? "LB 极限技" : Seats[seat] + (job == null ? "" : " " + job.Key);
                allies[names[seat]] = seat;
            }
            // Toggling a plugin must not create a second copy of a pull already in this ACT.
            Zone = main.ZoneList.LastOrDefault(z => z.Tags != null &&
                z.Tags.TryGetValue(Key + "pull", out var id) && Equals(id, pull));
            Encounter = Zone?.ActiveEncounter;
            if (Encounter != null)
            {
                next = (int)Zone.Tags[Key + "next"];
                missing = (int)Zone.Tags[Key + "missing"];
                lost = (int)Zone.Tags[Key + "lost"];
                origin = Zone.StartTime;
                ended = (bool)Zone.Tags[Key + "ended"];
                faulted = (bool)Zone.Tags[Key + "faulted"];
            }
            FocusPending = false;
        }

        private void Open(PracticeActPage page, PracticeActHit first)
        {
            var time = DateTime.Now.AddMilliseconds(first.ms - page.hits[page.hits.Length - 1].ms);
            origin = time.AddMilliseconds(-first.ms);
            var label = "塔塔露练习 · " + Duty(page.zone) + " · " + time.ToString("HHmmss", CultureInfo.InvariantCulture) +
                " · " + pull.Substring(0, 6);
            var zone = new ZoneData(origin, label, false, false, false);
            // The four-argument overload enables selective parsing and can silently drop all seats.
            var encounter = new EncounterData(names[page.self < 0 ? first.seat : page.self], label, zone)
                { Active = true, Title = title };
            encounter.StartTimes.Add(time);
            zone.Items.Add(encounter);
            zone.ActiveEncounter = encounter;
            Zone = zone;
            Encounter = encounter;
            Remember();
            main.ZoneList.Add(zone);
            FocusPending = true;
        }

        private void Remember()
        {
            if (Zone == null) return;
            Zone.Tags[Key + "pull"] = pull;
            Zone.Tags[Key + "next"] = next;
            Zone.Tags[Key + "missing"] = missing;
            Zone.Tags[Key + "lost"] = lost;
            Zone.Tags[Key + "ended"] = ended;
            Zone.Tags[Key + "faulted"] = faulted;
        }

        internal void Close()
        {
            if (Encounter == null || ended) return;
            Encounter.EndCombat(false);
            ended = true;
            Refresh();
            Remember();
        }

        private void Refresh()
        {
            Encounter.SetAllies(Encounter.Items.Values.Where(c => allies.ContainsKey(c.Name)).ToList());
            Encounter.Title = title + (faulted ? "（入账异常）" : missing + lost > 0 ? "（部分记录）" : "");
            dirty = true;
        }

        // ACT 3.8 caches the selected historical table. It automatically refreshes the live
        // parser's ActiveZone only. Rebind our own selected encounter at most once per tick.
        // Preserve the user's selection when viewing ordinary encounters or a drill-down.
        internal void RefreshSelection()
        {
            if (!dirty || Zone == null || main.InCombat || !main.ZoneList.Contains(Zone)) return;
            var tree = main.MainTreeView;
            var node = tree.SelectedNode;
            if (node?.Parent == null || !Equals(node.Tag, "EncounterData") ||
                !node.Parent.Text.StartsWith(Zone.ZoneName, StringComparison.Ordinal)) return;
            tree.BeginUpdate();
            try
            {
                tree.SelectedNode = node.Parent;
                tree.SelectedNode = node;
                dirty = false;
            }
            finally { tree.EndUpdate(); }
        }

        private static void Validate(PracticeActPage p)
        {
            if (!Guid.TryParseExact(p.pull, "N", out _) || p.hits == null || p.hits.Length > PracticeActPage.PageSize ||
                p.jobs?.Length != 8 || p.self < -1 || p.self > 7 || p.first < 0 || p.count < p.first ||
                p.hits.Length > p.count - p.first || p.damage < 0 || p.healed < 0 || p.lost is < 0 or > 10000000 ||
                p.hits.Any(h => h == null || h.ms < 0 || h.ms > 86400000 || h.seat < 0 || h.seat > 8 ||
                    h.target < -1000000 || h.target > 7 || h.amount == 0 || h.skill?.Length > 40 ||
                    h.skill?.Any(char.IsControl) == true))
                throw new InvalidDataException("Invalid practice page.");
        }

        internal Receipt Accept(PracticeActPage page)
        {
            Validate(page);
            if (main.InvokeRequired) throw new InvalidOperationException("Practice imports must run on the ACT UI thread.");
            if (actionDataLock == null) return ImportPage(page);
            lock (actionDataLock) return ImportPage(page);
        }

        private Receipt ImportPage(PracticeActPage page)
        {
            if (page.pull != pull) Start(page);
            // A manual clear stays cleared until a different pull arrives.
            if (Zone != null && !main.ZoneList.Contains(Zone))
                return new Receipt { pull = pull, next = next, status = "cleared" };
            if (faulted) return ReadBack("error");
            lost = Math.Max(lost, page.lost);
            if (!AlignCursor(page)) return ReadBack("sync");
            if (!ended) AppendPage(page);
            return ReadBack(Status(page.count));
        }

        private bool AlignCursor(PracticeActPage page)
        {
            if (page.first <= next) return true;
            // The desktop can still hold a receipt from a previous process.
            // Only a journal prefix outside the retention window is really lost.
            if (page.first != Math.Max(0, page.count - PracticeActPage.RetainedHits)) return false;
            missing += page.first - next;
            next = page.first;
            return true;
        }

        private void AppendPage(PracticeActPage page)
        {
            try
            {
                var before = next;
                for (int i = next - page.first; i < page.hits.Length; ++i)
                {
                    var hit = page.hits[i];
                    if (Encounter == null) Open(page, hit);
                    AppendHit(hit);
                    next++;
                }
                if (next != before) Refresh();
                if (next != page.count) return;
                if (page.ended) Close();
                if (missing != 0 || ((Encounter?.Damage ?? 0) == page.damage && (Encounter?.Healed ?? 0) == page.healed)) return;
                faulted = true;
                if (Encounter != null) Refresh();
            }
            catch
            {
                // A host callback may have applied a swing before throwing.
                faulted = true;
                throw;
            }
            finally { Remember(); }
        }

        private void AppendHit(PracticeActHit hit)
        {
            bool healing = hit.target >= 0;
            string target = healing ? names[hit.target] : "练习目标 " + (-hit.target).ToString(CultureInfo.InvariantCulture);
            string skill = string.IsNullOrWhiteSpace(hit.skill) || hit.skill == hit.action.ToString(CultureInfo.InvariantCulture)
                ? hit.action switch { 802 => "仙光的拥抱", 16548 => "炽天的幕帘", 0 => "未标注", _ => "技能 " + hit.action }
                : hit.skill;
            var swing = new MasterSwing((int)(healing ? SwingTypeEnum.Healing :
                hit.action == 7 ? SwingTypeEnum.Melee : SwingTypeEnum.NonMelee),
                false, new Dnum(hit.amount), origin.AddMilliseconds(hit.ms), next + 1,
                skill, names[hit.seat], healing ? "有效治疗" : "伤害", target)
                { ParentEncounter = Encounter };
            swing.Tags[Key + "action"] = hit.action;
            Encounter.AddCombatAction(swing);
        }

        private string Status(int count)
        {
            if (faulted) return "error";
            if (next < count) return "sync";
            if (missing + lost > 0) return "partial";
            if (ended) return "ended";
            return next > 0 ? "ok" : "waiting";
        }

        private Receipt ReadBack(string status) => new Receipt { pull = pull, next = next, missing = missing, lost = lost,
            damage = Encounter?.Damage ?? 0, healed = Encounter?.Healed ?? 0, status = status };

        internal bool Select()
        {
            if (Zone == null || main.InCombat) return false;
            foreach (System.Windows.Forms.TreeNode root in main.MainTreeView.Nodes)
            {
                if (!root.Text.StartsWith(Zone.ZoneName, StringComparison.Ordinal)) continue;
                root.Expand();
                foreach (System.Windows.Forms.TreeNode child in root.Nodes)
                {
                    if (!Equals(child.Tag, "EncounterData")) continue;
                    main.MainTreeView.SelectedNode = child;
                    child.EnsureVisible();
                    FocusPending = false;
                    dirty = false;
                    return true;
                }
            }
            return false;
        }
    }
}
