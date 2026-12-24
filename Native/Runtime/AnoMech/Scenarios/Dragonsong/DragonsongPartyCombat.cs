using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Scenarios.Dragonsong;

// The bots' fight through the mechanics, with Codex's job formulas and models behind
// IDsrNpcCombatResolver (Control/ClientCombatRuntime): each bot free to act uses its job's next
// action. The resolver picks a support action first (a heal for whoever is low, a buff, its own
// mitigation); otherwise the bot attacks the block's boss. The strategy keeps the movement: a bot
// out of reach waits, a cast waits for the bot to stop, and walking out of a cast cancels it.
// Adapted from Codex's DsrNpcCombat, which reads its own rules engine instead of the world.
public sealed partial class DragonsongPartyCombat(IDsrNpcCombatResolver resolver, int ordinaryDecisionBudget = int.MaxValue)
{
    // Other level-90 encounters can use the ordinary cast scheduler without
    // installing a Dragonsong fight, an opening plan or a target selector.
    internal Func<SimCharacter, SimEnemy?>? OrdinaryTarget { get; init; }
    private readonly int ordinaryBudget = ordinaryDecisionBudget > 0 ? ordinaryDecisionBudget : throw new ArgumentOutOfRangeException(nameof(ordinaryDecisionBudget));
    private int ordinaryCursor;
    // The budget is per frame at the 60fps the runtime was tuned at (one decision every other frame). Below that
    // the bots would lose turns with the frame rate (the GPU-bound client ran 13-18fps on 2026-11-14 and gave
    // 7 bots ~7 decisions/s), so fight time earns decision credit and a slow frame spends what it earned.
    private const float ReferenceDecisionFrames = 30f;
    private const int MaxDecisionCredit = 4;
    private float decisionCredit;
    private float creditAt = float.NaN;
    private readonly Dictionary<SimPartyNpc, float> readyAt = [];
    private readonly Dictionary<SimPartyNpc, float> decisionAt = [];
    private readonly Dictionary<SimPartyNpc, Pending> pending = [];
    private readonly Dictionary<SimPartyNpc, (long Revision, uint Action)> completedSourceCasts = [];
    // Why the last required action of each bot was refused (DragonsongFight logs it with a missed entry).
    private readonly Dictionary<SimPartyNpc, string> refusals = [];
    internal string? RefusalOf(SimPartyNpc bot) => refusals.GetValueOrDefault(bot);
    private bool Refuse(SimPartyNpc bot, string why) { refusals[bot] = why; return false; }
    // A bot that starts nothing for a while with a boss up says why, once per idle stretch: the DPS check
    // of 2026-11-13 found both healers stuck behind a dead cast bar for a whole P2 with no log line.
    private readonly Dictionary<SimPartyNpc, float> lastBegin = [];
    private readonly Dictionary<SimPartyNpc, string> lastWhy = [];
    private readonly HashSet<SimPartyNpc> idleLogged = [];
    private float idleCheckAt;
    private const float IdleReport = 4f;

    private sealed record Planned(DragonsongFight Fight, int Generation, DragonsongFight.Move Move, SimEnemy? Boss);
    private sealed record Pending(Guid Id, SimCharacter Target, Vector3 Origin, DsrNpcCastPlan Plan, bool Support, Planned? Required = null,
        Guid? InterruptCast = null, float Started = 0f, PlayerRaise? Raise = null);

    internal static bool CeaseFire(SimWorld world)
        => DragonsongFight.Of(world) is { RoomCeaseFire: true } or { Progression: { HasSurrenderGate: true, Surrendered: true } };

    // The boss the party attacks: of the targetable hostile bosses up, the one with the most HP
    // left, so two bosses fought together (P4's eyes, P6's dragons) go down evenly.
    public static SimEnemy? Target(SimWorld world)
        => CeaseFire(world) ? null : world.Children.OfType<SimEnemy>()
            .Where(e => CombatAttackTarget.Available(e) &&
                DragonsongNumbers.MaxHealth(e.BNpcBaseId) != null)
            .OrderByDescending(e => e.Health / (double)Math.Max(1u, e.MaxHealth))
            .FirstOrDefault();

    internal static bool MeleeOrTank(SimCharacter source)
        => CombatJobCatalog.Find(source is SimPartyNpc bot ? bot.ClassJob : source.Proxy?.ClassJob ?? 0)?.Role is "tank" or "melee";
    internal static bool InMelee(SimCharacter source, SimEnemy enemy)
        => CombatAttackTarget.InRange(source, enemy, 3f);

    internal static bool BuildLightLead(SimEnemy dark, SimEnemy light) =>
        dark.MaxHealth > 0 && light.MaxHealth > 0 &&
        light.Health / (double)light.MaxHealth + .12 > dark.Health / (double)dark.MaxHealth;

    public static SimEnemy? Target(SimWorld world, SimCharacter source, bool requiresMeleeReach = false)
    {
        if (CeaseFire(world)) return null;
        var melee = MeleeOrTank(source) || requiresMeleeReach;
        var candidates = world.Children.OfType<SimEnemy>()
            .Where(e => CombatAttackTarget.Available(e) && DragonsongNumbers.MaxHealth(e.BNpcBaseId) != null)
            .Where(e => DragonsongFight.QuoteOutgoingDamage(world, source, e, CombatDamageCategory.Direct).State
                == CombatDamageAdmissionState.Allowed);
        if (DragonsongFight.Of(world)?.MeteorStrategy is { } strategy)
            return strategy.Target(world, source, candidates.Where(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.MeteorCircle), melee);
        if (DragonsongFight.Of(world) is { RoomMeteors: not null } room)
            return room.SelectRoomMeteor(world, source, candidates.Where(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.MeteorCircle), melee);
        if (DragonsongFight.Of(world)?.Progression?.HasSurrenderGate == true
            && candidates.Where(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.MeteorCircle)
                .OrderBy(e => Vector3.DistanceSquared(source.Position, e.Position)).FirstOrDefault() is { } meteor)
            return meteor;
        if (DragonsongFight.Of(world) is { Phase: "P4", EyeSouls: { } souls })
        {
            if (souls.Elapsed >= P4Eyes.DragonsongP4EyesState.DiveAt[^1] + 1.25f &&
                DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true, Progression.IsCurrent: true })
                return candidates.Where(e => e.BNpcBaseId is DragonsongConstants.BNpcBaseId.LeftEye or DragonsongConstants.BNpcBaseId.RightEye)
                    .OrderBy(e => e.Health).FirstOrDefault();
            var remaining = P4Eyes.DragonsongP4EyesState.DiveAt.Count(at => souls.Elapsed < at) * 10;
            if (souls.Elapsed < P4Eyes.DragonsongP4EyesState.YellowBurstAt) remaining += 16;
            if (souls.Elapsed < P4Eyes.DragonsongP4EyesState.BlueBurstAt) remaining += 16;
            var eyes = candidates.OrderByDescending(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.LeftEye
                    && e.Health > (ulong)e.MaxHealth * (uint)remaining / 100 ? 2
                    : e.BNpcBaseId == DragonsongConstants.BNpcBaseId.RightEye ? 1 : 0)
                .ThenByDescending(e => e.Health / (double)Math.Max(1u, e.MaxHealth)).ToArray();
            // Melee and tanks hit the eye they stand at: the mechanics place them by one eye, and a preferred eye
            // 20 y away left both Dragoons pressing Piercing Talon all phase (23 each, no combo; game run 2026-11-14 18:56).
            if (eyes.FirstOrDefault() is { } first && melee && !InMelee(source, first) &&
                eyes.FirstOrDefault(e => InMelee(source, e)) is { } near)
                return near;
            return eyes.FirstOrDefault();
        }
        var ordered = candidates.OrderByDescending(e => e.Health / (double)Math.Max(1u, e.MaxHealth)).ToArray();
        var preferred = ordered.FirstOrDefault();
        if(preferred!=null&&DragonsongFight.Of(world) is {Phase:"P1",SourceOwnsActions:true,SourceOwnsP1Support:true} p1)
            return p1.SelectP1OutputTarget(world, source, ordered, melee);
        // P6's two dragons stand far apart. The fullest one (Hraesvelgr, 45 y away with a 19 y hitbox) stays fullest
        // because nobody can reach it, so every melee, tank and the BLM declined it all phase: MeleeDpsA/tanks/BLM used
        // 15-25 GCDs against the logs' 60-70 and P6 dealt 2.7M against ~6.9M (game run 2026-11-14 21:35). Anyone who
        // cannot reach the preferred one takes the fullest dragon they can.
        if (preferred != null && DragonsongFight.Of(world) is { Phase: "P6" } dragons)
        {
            // During Wroth the party can spend most of the dive hitting only Nidhogg.
            // Field receipts showed a 777k swing (17 percentage points). Build up to a 12-point
            // lead on Hraesvelgr between the first Akh Afah and takeoff, then balance normally.
            if (dragons is { SourceOwnsActions: true, SourceOwnsP6Healing: true } &&
                dragons.LogTime(world) is >= P6Dragons.DragonsongP6State.AkhAfah1At and < P6Dragons.DragonsongP6State.HraesvelgrTakesOffAt &&
                preferred.BNpcBaseId == DragonsongConstants.BNpcBaseId.NidhoggP6 &&
                ordered.FirstOrDefault(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.HraesvelgrP6) is { MaxHealth: > 0 } light &&
                BuildLightLead(preferred, light))
                preferred = light;
            var reach = melee ? 3f : 22f;
            return CombatAttackTarget.FirstReachable(source, ordered, reach, preferred) ?? preferred;
        }
        if (preferred != null && DragonsongFight.Of(world)?.Phase == "P1" && melee)
        {
            bool Reachable(SimEnemy enemy) => CombatAttackTarget.InRange(source, enemy, 3f);
            var highest = preferred.Health / (double)Math.Max(1u, preferred.MaxHealth);
            var selected = DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true };
            if (!Reachable(preferred) && ordered.FirstOrDefault(e => Reachable(e) &&
                    e.Health / (double)Math.Max(1u, e.MaxHealth) > (selected ? .15 : .10) &&
                    highest - e.Health / (double)Math.Max(1u, e.MaxHealth) <= (selected ? .25 : .05)) is { } nearby)
                return nearby;
        }
        return preferred;
    }

    private bool CanDecideAfterConfirmedCast(DragonsongFight? fight, SimPartyNpc source)
        => (OrdinaryTarget != null || fight is { SourceOwnsActions: true } && CombatJobModelBridge.SelectedDsrPhase(fight.Phase)) &&
            source.ClassJob is 24 or 28 && resolver.GcdRemaining(source) is >= .75 and <= 1 &&
            completedSourceCasts.TryGetValue(source, out var completed) &&
            source.Casting.Revision == completed.Revision && source.Casting.ActionId == completed.Action &&
            (!source.Casting.IsCasting || source.Casting.Progress >= 1) && !pending.ContainsKey(source);

    // Prefer separating model updates from action queries, but a busy frame must not defer
    // earned decisions indefinitely when every display frame also advances the source models.
    public void Update(SimWorld world, bool ordinaryDecisions = true)
    {
        var now = world.Events.Elapsed;
        CancelUnavailable(world);
        var fight = DragonsongFight.Of(world);
        if (fight != null) fight.SourceOwnsActions = resolver.OwnsRequiredActions;
        if (swiftRaise != null && (fight is not { SourceOwnsActions: true, OpeningPrecast: false } || !swiftRaise.Current(world)))
            swiftRaise = null;
        var pressed = fight?.PressDue(world, bot => !pending.ContainsKey(bot) && swiftRaise?.Spell.Caster != bot, resolver.OwnsRequiredActions
            ? (bot, move, enemy, target) => TryBeginRequired(world, fight, bot, move, enemy, target)
            : null, RefusalOf) ?? [];
        if (fight?.MeteorStrategy is { } meteors && world.Party.GetByJobSeat(PartyRole.PhysRangedDps) is SimPartyNpc { AiEnabled: true } ranged &&
            !pressed.Contains(ranged) && !pending.ContainsKey(ranged) && readyAt.GetValueOrDefault(ranged) <= now &&
            meteors.TryLimitBreak(world, ranged, resolver.CanQueryOrdinaryActions(ranged))) pressed.Add(ranged);
        if (fight?.FinalLimitBreakUser(world) is SimPartyNpc { AiEnabled: true } melee && !pressed.Contains(melee) &&
            !pending.ContainsKey(melee) && readyAt.GetValueOrDefault(melee) <= now && resolver.CanQueryOrdinaryActions(melee) &&
            Target(world, melee) is { BNpcBaseId: DragonsongConstants.BNpcBaseId.DragonKingThordan } king &&
            world.Party.UseMeleeLimitBreak(melee.Role, king)) pressed.Add(melee);
        var members = world.Party.AllMembers().OfType<SimPartyNpc>().ToArray();
        CloseOverdueBars(world, members, now);
        bool Available(SimPartyNpc source) => !pressed.Contains(source) && world.Party.IsBotDriven(source) && source.AiEnabled &&
            !source.Dead && !source.ActionsLocked && (!source.Casting.IsBusy || CanDecideAfterConfirmedCast(fight, source)) && !world.Party.IsUsingLimitBreak(source) &&
            !pending.ContainsKey(source) && readyAt.GetValueOrDefault(source) <= now;
        if (OrdinaryTarget != null && world.Party.LimitBreakEncounter is { } encounter)
            foreach (var member in members)
            {
                if (!Available(member) || encounter.AssignedLimitBreak(member) is not { } aim) continue;
                pressed.Add(member);
                if (resolver.CanQueryOrdinaryActions(member)) world.Party.TryAssignedLimitBreak(member, aim);
            }
        if (ordinaryBudget != int.MaxValue)
            foreach (var source in members)
                if (Available(source) && NpcCombatPresets.TryGet(source.ClassJob, out var preset) && preset != null && TryInterrupt(world, source, preset))
                    pressed.Add(source);
        var sourceCadence = OrdinaryTarget != null || fight is { SourceOwnsActions: true } && CombatJobModelBridge.SelectedDsrPhase(fight.Phase);
        bool DueForOrdinary(SimPartyNpc m) => decisionAt.GetValueOrDefault(m) <= now &&
            (!sourceCadence || resolver.CanQueryOrdinaryActions(m));
        var prioritizeWeaves = OrdinaryTarget != null || fight is { SourceOwnsActions: true, HasFinalRaidPlan90: true } or
            { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true, P2Preparing: false, OpeningPrecast: false } or
            { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } or
            { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true, MeteorStrategy: null };
        // Before the first hostile target exists, spend the first available decision on
        // the jobs that can actually complete preparation. Keep normal admission and GCDs.
        var preparing = fight is { SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            (fight is { Phase: "P1", P1Preparing: true, WaitingForOpeningFormation: false } or { Phase: "P2", P2Preparing: true });
        var first = ordinaryBudget == int.MaxValue ? 0 : ordinaryCursor;
        var decisions = 0;
        var allowed = ordinaryBudget;
        if (ordinaryBudget != int.MaxValue)
        {
            if (float.IsFinite(creditAt) && now > creditAt)
                decisionCredit = MathF.Min(decisionCredit + (now - creditAt) * ReferenceDecisionFrames * ordinaryBudget,
                    MaxDecisionCredit * ordinaryBudget);
            creditAt = now;
            allowed = Math.Max(ordinaryBudget, (int)decisionCredit);
            if (!ordinaryDecisions && decisionCredit >= 2 * ordinaryBudget) ordinaryDecisions = true;
            if (sourceCadence && !ordinaryDecisions)
                ordinaryDecisions = members.Any(m => Available(m) && DueForOrdinary(m) && resolver.GcdRemaining(m) is <= .0001);
        }
        stats.Frames++;
        if (!ordinaryDecisions) stats.Skipped++;
        // Under a budget, the bots whose GCD is up (or nearest) decide first, then the longest waiting; the rest
        // keep the round-robin order. Round-robin alone left 140-240 of ~450 frames per 10s with a bot due and
        // unserved, and model declines mid-GCD spent the budget, so every GCD started 0.1-0.25s late (BLM Fire IV
        // every 2.58s on a 2.38s GCD; P2 Thordan 323k and P3 Nidhogg 497k short at the enrages, 2026-11-14 16:43).
        var order = Enumerable.Range(0, members.Length).Select(i => (first + i) % members.Length).ToArray();
        Dictionary<SimPartyNpc, double>? gcd = null;
        if (ordinaryBudget != int.MaxValue && ordinaryDecisions)
        {
            var due = new Dictionary<SimPartyNpc, double>();
            gcd = due;
            foreach (var m in members)
                if (Available(m) && DueForOrdinary(m)) due[m] = resolver.GcdRemaining(m) ?? 0;
            // Once a GCD cannot fit a weave, polling it ahead of open weave windows starves abilities.
            // Reserve a decision before the last weave closes, even if another seat already has a ready GCD.
            order = order.OrderBy(i => due.ContainsKey(members[i]) && !pending.ContainsKey(members[i]) &&
                    (fight?.HasUrgentP1Support(world, members[i]) == true || preparing && members[i].ClassJob is 28 or 40 or 27) ? 0 : 1)
                .ThenBy(i => due.TryGetValue(members[i], out var g)
                    ? (g <= .05 ? 0 : CanDecideAfterConfirmedCast(fight, members[i]) && g <= 1 ? .5 : prioritizeWeaves ? (g >= .75 ? 1 : 2) : g) : double.MaxValue)
                .ThenBy(i => decisionAt.GetValueOrDefault(members[i])).ToArray();
        }
        for (var scanned = 0; ordinaryDecisions && scanned < members.Length && decisions < allowed; scanned++)
        {
            var index = order[scanned];
            var source = members[index];
            if (!Available(source) ||
                !NpcCombatPresets.TryGet(source.ClassJob, out var preset) || preset == null) continue;
            SimCharacter target;
            DsrNpcCastPlan? plan;
            if (ordinaryBudget == int.MaxValue && TryInterrupt(world, source, preset)) continue;
            // Legal source availability may remain unchanged for many display frames.
            // Required mitigation and interrupts above keep their original response cadence.
            if (gcd != null ? !gcd.ContainsKey(source) : !DueForOrdinary(source)) continue;
            decisions++;
            stats.Decisions++;
            ordinaryCursor = (index + 1) % members.Length;
            decisionAt[source] = now + .1f;
            if (!preparing && PartyHealerRaise.RaiseId(source) != 0 && fight is { SourceOwnsActions: true, OpeningPrecast: false } &&
                TryRaisePlayer(world, fight, source, preset))
            {
                stats.Begun++;
                continue;
            }
            if (swiftRaise?.Spell.Caster == source) continue;
            if (resolver.TryPrepareSupport(world, source, preset, out var supportPlan) && supportPlan != null)
            {
                if (Begin(world, source, supportPlan.Target, preset, supportPlan.Cast, true))
                {
                    stats.Begun++;
                    continue;
                }
                // Begin cancelled the refused plan. A ready healer can still use its
                // ordinary rotation; never submit a second input after admission.
                if (!sourceCadence || preparing || !supportPlan.Cast.SourceOwnedCadence ||
                    CombatHealerJobs.Find(source.ClassJob) == null || !Available(source) ||
                    !resolver.CanQueryOrdinaryActions(source)) continue;
            }
            var boss = OrdinaryTarget != null ? OrdinaryTarget(source) : Target(world, source, resolver.RequiresMeleeTarget(source));
            if (boss == null) { lastWhy[source] = "no boss this source may damage"; continue; }
            if (!resolver.TryPrepare(world, source, boss, preset, out plan))
            {
                stats.Declined++;
                // Nothing to weave now with the GCD far off: look again later, still inside the weave window.
                // Close to it, look again the moment it comes back.
                if (gcd != null && gcd.TryGetValue(source, out var left) && left > 0)
                    decisionAt[source] = now + (float)(left > 1.0 ? Math.Min(.3, left - .9) : Math.Max(.01, Math.Min(.1, left)));
                // Declines were ~210 of ~250 decisions per 10 s, so the one-per-frame budget went to re-asking
                // bots with nothing to press and ~20% of combat frames had a bot due and unserved (game run
                // 2026-11-14 19:24). A non-healer whose abilities are all on a real cooldown can only start something
                // new when its GCD returns, an ability comes off cooldown or its party-plan slot opens: ask it then.
                // Healers keep polling for heals.
                if (gcd != null && gcd.TryGetValue(source, out var gcdLeft) && gcdLeft > 1.0 &&
                    CombatJobCatalog.Find(source.ClassJob)?.Role is not "healer")
                {
                    var ability = resolver.NextAbilityReady(source);
                    // Only a model with every ability on a real cooldown may sleep. "None ready" is not that: right
                    // after a GCD the abilities are transiently not ready (animation lock, pending application), and
                    // sleeping on it to the next GCD skipped the weave windows (Onslaught 0/9, Bloodletter 0/14, game
                    // runs 2026-11-14 20:23 and 20:56: BRD at GCD remaining 2.0 s reported none ready). A ready or
                    // unknown ability keeps the poll above, which reaches the windows.
                    if (ability is > 0)
                    {
                        var slotOpen = DragonsongFight.Of(world)?.PartyPlanNextOpen(world, source) ?? double.MaxValue;
                        decisionAt[source] = now + (float)Math.Max(.01, Math.Min(gcdLeft, Math.Min(ability.Value, slotOpen)));
                    }
                }
                if (prioritizeWeaves && gcd != null && gcd.TryGetValue(source, out var nearGcd) && nearGcd is > 0 and < .75 &&
                    CombatJobCatalog.Find(source.ClassJob)?.Role is not "healer")
                    decisionAt[source] = now + (float)nearGcd;
                if (CanDecideAfterConfirmedCast(fight, source))
                    decisionAt[source] = now + .02f;
                lastWhy[source] = $"source model declined {boss.DisplayName} at {Vector3.Distance(source.Position, boss.Position):F1}y (hitboxes {source.HitboxRadius:F1}+{boss.HitboxRadius:F1})";
                continue;
            }
            target = plan?.PreparedTarget ?? boss;
            if (plan != null) { if (Begin(world, source, target, preset, plan, target is not SimEnemy)) stats.Begun++; }
            else lastWhy[source] = "prepared no plan";
        }
        // A decision frame spends its whole allowance, used or not, so idle bots never bank a burst.
        if (ordinaryBudget != int.MaxValue && ordinaryDecisions) decisionCredit = MathF.Max(0f, decisionCredit - allowed);
        if (ordinaryDecisions && decisions >= allowed && members.Any(m => Available(m) && DueForOrdinary(m))) stats.Starved++;
        ReportStats(world, now);
        ReportIdle(world, members, now, pressed);
    }

    // Ordinary decision throughput every 10s of fight time: the bots pressed ~17% fewer actions than the logged
    // kills (P2 60-100s, 2026-11-14) with one decision a frame; Starved counts frames that left a bot due.
    private sealed class DecisionStats { public int Frames, Skipped, Decisions, Declined, Begun, Starved; public float Since = float.NaN; }
    private readonly DecisionStats stats = new();
    private void ReportStats(SimWorld world, float now)
    {
        if (float.IsNaN(stats.Since) || now < stats.Since) { stats.Since = now; return; }
        if (now - stats.Since < 10f) return;
        Core.DiagnosticLog.Info($"[DragonsongPartyCombat] {now - stats.Since:F1}s: frames={stats.Frames} modelFrames={stats.Skipped} " +
            $"decisions={stats.Decisions} declined={stats.Declined} begun={stats.Begun} starvedFrames={stats.Starved}.");
        ReportBossStatuses(world);
        stats.Frames = stats.Skipped = stats.Decisions = stats.Declined = stats.Begun = stats.Starved = 0;
        stats.Since = now;
    }

    // The boss target bar showed no status icons although the sim enemy held Dia/Biolysis/Chaotic Spring/Chain
    // (game run 2026-11-14 14:14): compare each targetable enemy's logical statuses with its native StatusManager.
    private static void ReportBossStatuses(SimWorld world)
    {
        foreach (var enemy in world.Children.OfType<SimEnemy>().Where(e => e.IsActive && !e.Dead && e.Targetable && e.SpawnConfig.IsHostile))
        {
            var logical = string.Join(",", enemy.ActiveStatuses.Select(s =>
                $"{s.StatusId}@{s.Slot}{(s.Hidden ? "h" : "")}/{(s.ShownSource ?? s.SourceObject).ObjectId:X}"));
            var native = enemy.Proxy is ICombatStatusReadback read && read.ReadCombatStatuses() is { } rows
                ? string.Join(",", rows.Select(r => $"{r.StatusId}/{r.SourceEntityId:X}")) : "unreadable";
            Core.DiagnosticLog.Info($"[BossStatus] {enemy.DisplayName} 0x{enemy.EntityId:X}: logical=[{logical}] native=[{native}]");
        }
    }

    private void ReportIdle(SimWorld world, SimPartyNpc[] members, float now, HashSet<SimPartyNpc> pressed)
    {
        foreach (var bot in pressed) { lastBegin[bot] = now; idleLogged.Remove(bot); }
        if (now < idleCheckAt && idleCheckAt - now < 2f) return;
        idleCheckAt = now + .5f;
        var up = OrdinaryTarget == null && Target(world) != null;
        foreach (var bot in members)
        {
            if (OrdinaryTarget != null) up = OrdinaryTarget(bot) != null;
            if (!up || !world.Party.IsBotDriven(bot) || bot.Dead || !bot.AiEnabled || !lastBegin.TryGetValue(bot, out var since) || since > now)
            {
                lastBegin[bot] = now;
                idleLogged.Remove(bot);
                continue;
            }
            if (now - since < IdleReport || !idleLogged.Add(bot)) continue;
            var pendingNote = pending.TryGetValue(bot, out var cast) ? $" pending={cast.Plan.ActionId}" : "";
            Core.DiagnosticLog.Warn($"[DragonsongPartyCombat] {bot.Role} job={bot.ClassJob} idle {now - since:F1}s with a boss up: " +
                $"busy={bot.Casting.IsBusy} casting={bot.Casting.IsCasting}/{bot.Proxy?.CastActionId} locked={bot.ActionsLocked} " +
                $"lb={world.Party.IsUsingLimitBreak(bot)}{pendingNote} readyIn={readyAt.GetValueOrDefault(bot) - now:F1} " +
                $"moving={Moving(bot)} last={lastWhy.GetValueOrDefault(bot) ?? "none"} model={resolver.DescribeModel(bot) ?? "-"}.");
        }
    }

    // Retail slidecast: the last half second of a cast may be spent moving. Any move cancelled the bot's cast, and the
    // fight AI walks bots mid-cast, so healers lost ~10% of their Glare/Broil casts (137 begun, 124 landed, 2026-11-14
    // 16:43). A move before the slide point is still caught on the frame it happens (this runs every update).
    private const float SlidecastSeconds = .5f;
    private static bool MovedBeforeSlidecast(SimWorld world, SimPartyNpc source, Pending cast)
        => cast.Plan.CastSeconds > 0 && !CombatCastMovement.CanWalkDuringCast(source) &&
            world.Events.Elapsed < cast.Started + cast.Plan.CastSeconds - SlidecastSeconds &&
            Vector3.DistanceSquared(source.Position, cast.Origin) > .01f;

    internal void CancelUnavailable(SimWorld world)
    {
        foreach (var (source, cast) in pending.ToArray())
            if (!CanContinue(world, source, cast) ||
                MovedBeforeSlidecast(world, source, cast) ||
                cast.Support && NpcHealingPolicy.BasicCure(cast.Plan.ActionId) && cast.Target.Health >= cast.Target.MaxHealth &&
                world.Events.Elapsed < cast.Started + cast.Plan.CastSeconds - SlidecastSeconds)
                Cancel(world, source, cast);
    }

    internal (uint Action, SimEnemy Knight, Guid Execution)? ObservedP1Interrupt(SimWorld world, uint job, PartyRole? sourceSeat = null)
    {
        if (!resolver.OwnsRequiredActions || DragonsongFight.Of(world)?.Phase != "P1") return null;
        var action = job switch { 19 or 21 or 32 or 37 => 7538u, 23 or 31 or 38 => 7551u, _ => 0u };
        if (action == 0 || world.Children.OfType<SimEnemy>().FirstOrDefault(e => e.IsActive && !e.Dead && e.Targetable
                && e.BNpcBaseId == DragonsongConstants.BNpcBaseId.SerAdelphel && e.IsCasting
                && e.Casting.ActionId == DragonsongConstants.ActionId.HoliestHallowing) is not { } knight
            || knight.Casting.ActionExecutionId is not { } execution
            || pending.Values.Any(cast => cast.InterruptCast == execution)) return null;
        if (DragonsongFight.Of(world) is { SourceOwnsP1Support: true } fight &&
            knight.Casting.Total * (1f - knight.Casting.Progress) > 1.8f &&
            P1Knights.DragonsongP1KnightsMoguAi.InterruptSeat(world, fight.LogTime(world)) is { } lead &&
            (sourceSeat ?? world.Party.PlayerRole) != lead && world.Party.Get(lead) is { } assigned &&
            assigned.IsAlive() && !assigned.ActionsLocked &&
            assigned.Proxy?.ClassJob is 19 or 21 or 32 or 37 or 23 or 31 or 38) return null;
        return (action, knight, execution);
    }

    private bool TryInterrupt(SimWorld world, SimPartyNpc source, NpcCombatPreset preset)
    {
        if (ObservedP1Interrupt(world, source.ClassJob, source.Role) is not { } observed) return false;
        var (action, knight, execution) = observed;
        if (!resolver.TryPrepareRequiredAction(world, source, preset, new(action, knight, "Interrupt Holiest Hallowing"), out var plan)
            || plan is null) return false;
        if (plan.ActionId != action || plan.CastSeconds != 0 || !plan.SourceOwnedMana)
        {
            resolver.CancelPrepared(source, plan);
            return false;
        }
        return Begin(world, source, knight, preset, plan, false, interruptCast: execution);
    }

    private bool TryBeginRequired(SimWorld world, DragonsongFight fight, SimPartyNpc source, DragonsongFight.Move move,
        SimEnemy? boss, SimCharacter? on)
    {
        if (!NpcCombatPresets.TryGet(source.ClassJob, out var preset) || preset == null) return Refuse(source, "no preset");
        if (DragonsongFight.Intent(source, move, boss, on) is not { } intent) return Refuse(source, "no intent (kit or target)");
        if (!resolver.TryPrepareRequiredAction(world, source, preset, intent, out var plan) || plan == null)
            return Refuse(source, $"source refused {intent.ActionId}: {resolver.RequiredRefusal ?? "unknown"}");
        if (plan.ActionId != intent.ActionId || plan.CastSeconds != 0)
        {
            resolver.CancelPrepared(source, plan);
            return Refuse(source, $"source planned {plan.ActionId} cast {plan.CastSeconds}s for {intent.ActionId}");
        }
        return Begin(world, source, intent.Target, preset, plan, intent.Target is not SimEnemy,
            new(fight, fight.PhaseGeneration, move, boss));
    }

    private bool Begin(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset,
        DsrNpcCastPlan plan, bool support, Planned? required = null, Guid? interruptCast = null, PlayerRaise? raise = null)
    {
        if (!support && CeaseFire(world) || !target.IsActive || (raise == null ? target.Dead : !raise.Current(world, target)) ||
            target is SimEnemy { Targetable: false } ||
            !float.IsFinite(plan.CastSeconds) || plan.CastSeconds < 0 || !float.IsFinite(plan.RecastSeconds) || plan.RecastSeconds <= 0 ||
            !float.IsFinite(plan.Range) || plan.Range < 0 || !InReach(source, target, plan) ||
            plan.CastSeconds > 0 && !CombatCastMovement.CanWalkDuringCast(source) && (Moving(source) || !source.ReadyForStationaryCast(world.Events.Elapsed, plan.CastSeconds)) || source.Proxy is not { } proxy || proxy.Mana < plan.ManaCost ||
            !resolver.BeginPrepared(world, source, preset, plan))
        {
            resolver.CancelPrepared(source, plan);
            var why = $"begin {plan.ActionId}: ceaseFire={!support && CeaseFire(world)} target={target.IsActive}/{target.Dead} reach={InReach(source, target, plan)} range={plan.Range:F2} distance={Vector3.Distance(source.Position,target.Position):F2} hitboxes={source.HitboxRadius:F2}+{target.HitboxRadius:F2} targetId={target.EntityId:X} moving={Moving(source)}";
            lastWhy[source] = why;
            if (required != null) Refuse(source, why);
            return false;
        }
        var cast = new Pending(Guid.NewGuid(), target, source.Position, plan, support, required, interruptCast, world.Events.Elapsed, raise);
        pending[source] = cast;
        lastBegin[source] = world.Events.Elapsed;
        idleLogged.Remove(source);
        completedSourceCasts.Remove(source);
        if (!plan.SourceOwnedCadence)
            readyAt[source] = MathF.Max(readyAt.GetValueOrDefault(source), world.Events.Elapsed + plan.RecastSeconds);
        try
        {
            world.Party.Act(source, new EnemyAction(plan.ActionId != 0 ? plan.ActionId : preset.Action.ActionId)
            {
                // A zero override still adds the cast-bar offset. Confirm native instants
                // inline and leave the input lock, GCD and impact with the job model.
                Cast = new() { CastSecondsOverride = UsesOriginalInstantAction(world, preset, plan) ? null : plan.CastSeconds },
                AllowCasterWalk = true,
                CompleteSourceCastAtBarEnd = UsesOriginalSourceCast(world, preset, plan),
                OnCastMoved = () =>
                {
                    if (pending.TryGetValue(source, out var active) && ReferenceEquals(active, cast)) Cancel(world, source, cast);
                },
                PrepareExternalResponse = ctx => ctx.RegisterExternalResponse(() => Release(world, source, preset, cast)),
            }, target);
            DragonsongFight.Of(world)?.OpeningCastStarted(world, source, plan.ActionId, plan.CastSeconds);
        }
        catch
        {
            Cancel(world, source, cast);
            throw;
        }
        return true;
    }

    private static bool UsesSelectedTiming90(SimWorld world, NpcCombatPreset preset, DsrNpcCastPlan plan)
        => preset.Profile.Level == 90 && (plan.EncounterSync.IsLevel80() || plan.EncounterSync.IsLevel90() || plan.SourceOwnedDsrTiming90 &&
            DragonsongFight.Of(world) is { SourceOwnsActions: true } fight &&
            CombatJobModelBridge.SelectedDsrPhase(fight.Phase));

    private static bool UsesOriginalInstantAction(SimWorld world, NpcCombatPreset preset, DsrNpcCastPlan plan)
    {
        if (preset.Profile.Level != 90 || !plan.SourceOwnedMana || !plan.SourceOwnedCadence ||
            plan.CastSeconds != 0 || plan.ActionId == 0) return false;
        if (plan.SourceOwnedInstantWeaponskill)
            return !plan.SourceOwnedAbility && UsesSelectedTiming90(world, preset, plan) &&
                Natives.Data.Action(plan.ActionId) is { CastSeconds: 0, ActionCategory: 3, IsPlayerAction: true };
        return plan.SourceOwnedAbility &&
            (UsesSelectedTiming90(world, preset, plan) ||
             DragonsongFight.Of(world) is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true } ||
             DragonsongFight.Of(world) is { Phase: "P6", SourceOwnsActions: true, SourceOwnsP6Healing: true } ||
             DragonsongFight.Of(world) is { Phase: "P1", SourceOwnsActions: true, SourceOwnsP1Support: true } ||
             plan.SourceOwnedP1DragoonPlan && preset.JobId == 22 &&
             DragonsongFight.Of(world) is { Phase: "P1.5", SourceOwnsActions: true, SourceOwnsP1Support: true }) &&
            Natives.Data.Action(plan.ActionId) is { CastSeconds: 0, ActionCategory: 4, IsPlayerAction: true };
    }

    private static bool UsesOriginalSourceCast(SimWorld world, NpcCombatPreset preset, DsrNpcCastPlan plan)
        => preset.Profile.Level == 90 && plan.SourceOwnedMana && plan.SourceOwnedCadence &&
            !plan.SourceOwnedAbility && plan.CastSeconds > 0 && plan.ActionId != 0 &&
            (UsesSelectedTiming90(world, preset, plan) ||
             DragonsongFight.Of(world) is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true } ||
             preset.JobId is 24 or 28 &&
             DragonsongFight.Of(world) is { SourceOwnsActions: true } selected && CombatJobModelBridge.SelectedDsrPhase(selected.Phase)) &&
            Natives.Data.Action(plan.ActionId) is { CastSeconds: > 0 } row &&
            (row.IsPlayerAction || plan.ActionId is 7487 or 7489) &&
            (row.ActionCategory == 2 || row.ActionCategory == 3 && preset.JobId == 34 &&
                (UsesSelectedTiming90(world, preset, plan) ||
                 DragonsongFight.Of(world) is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true }));

    private static bool CanContinue(SimWorld world, SimPartyNpc source, Pending cast)
        => source.IsActive && source.AiEnabled && !source.Dead && !source.ActionsLocked && world.Party.IsBotDriven(source) &&
            world.Party.AllMembers().Contains(source) && !world.Party.IsUsingLimitBreak(source) &&
            (cast.Support || !CeaseFire(world)) &&
            cast.Target.IsActive && (cast.Raise == null ? !cast.Target.Dead : cast.Raise.Current(world, cast.Target)) &&
            cast.Target is not SimEnemy { Targetable: false } &&
            (cast.InterruptCast is not { } interrupted || cast.Target is SimEnemy { IsCasting: true }
                && cast.Target.Casting.ActionId == DragonsongConstants.ActionId.HoliestHallowing
                && cast.Target.Casting.ActionExecutionId == interrupted) &&
            (cast.Required is not { } required || ReferenceEquals(DragonsongFight.Of(world), required.Fight) &&
                required.Fight.PhaseGeneration == required.Generation);

    // Once the action goes off: settled by the resolver, unless the bot or its target can no
    // longer take it.
    private EnemyActionResponseDisposition Release(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, Pending cast)
    {
        if (!pending.TryGetValue(source, out var current) || current.Id != cast.Id) return EnemyActionResponseDisposition.Owned;
        pending.Remove(source);
        var plan = cast.Plan;
        if (!CanContinue(world, source, cast) || !InReach(source, cast.Target, plan) ||
            MovedBeforeSlidecast(world, source, cast) ||
            !plan.SourceOwnedMana && !source.TrySpendMana(plan.ManaCost))
        {
            resolver.CancelPrepared(source, plan);
            EndBar(source);
            return EnemyActionResponseDisposition.Owned;
        }
        var resolved = false;
        try
        {
            resolved = cast.Support
                ? resolver.ResolveSupportPrepared(world, source, cast.Target, preset, cast.Id, plan)
                : resolver.ResolvePrepared(world, source, (SimEnemy)cast.Target, preset, cast.Id, plan);
            if (resolved && cast.Raise != null) releasedRaise = cast.Raise.Spell;
            if (resolved && UsesOriginalSourceCast(world, preset, plan))
                completedSourceCasts[source] = (source.Casting.Revision, plan.ActionId);
            if (resolved && cast.Required is { } required) required.Fight.ConfirmPlannedAction(source, required.Move, required.Boss, world.Events.Elapsed);
            if (resolved && cast.InterruptCast is { } interrupted && cast.Target is SimEnemy { IsCasting: true } knight
                && cast.Target.Casting.ActionExecutionId == interrupted)
                knight.CancelCast(CastCancelReason.Interrupted);
            return resolved ? EnemyActionResponseDisposition.Owned : EnemyActionResponseDisposition.Uncertain;
        }
        finally
        {
            if (!resolved) { resolver.CancelPrepared(source, plan); EndBar(source); }
        }
    }

    // An Owned response that emits nothing leaves the bot's native bar up: the handler has already let go of
    // the cast, so only the ActionEffect or a cancel ends it, and until then Casting.IsBusy holds the bot out of
    // the fight (healer and Black Mage when Thordan went untargetable between resolve and release, 2026-11-13).
    private static void EndBar(SimPartyNpc source)
    {
        if (source.Proxy is { Exists: true, IsCasting: true }) source.Casting.Cancel(CastCancelReason.Interrupted);
    }

    // A bar no one will close: its time is up and no cast of ours is pending on it.
    private readonly Dictionary<SimPartyNpc, float> overdueSince = [];
    private void CloseOverdueBars(SimWorld world, SimPartyNpc[] members, float now)
    {
        foreach (var bot in members)
        {
            if (bot.Proxy is not { Exists: true, IsCasting: true } proxy || pending.ContainsKey(bot) || world.Party.IsUsingLimitBreak(bot)
                || proxy.TotalCastTime <= 0f || proxy.CurrentCastTime < proxy.TotalCastTime - .01f)
            {
                overdueSince.Remove(bot);
                continue;
            }
            if (!overdueSince.TryGetValue(bot, out var since) || since > now) { overdueSince[bot] = now; continue; }
            if (now - since < 1.5f) continue;
            overdueSince.Remove(bot);
            Core.DiagnosticLog.Warn($"[DragonsongPartyCombat] {bot.Role} job={bot.ClassJob}: bar {proxy.CastActionId} ended {now - since:F1}s ago with no release; cancelled.");
            bot.Casting.Cancel(CastCancelReason.Interrupted);
        }
    }

    private void Cancel(SimWorld world, SimPartyNpc source, Pending cast)
    {
        pending.Remove(source);
        completedSourceCasts.Remove(source);
        if (DragonsongFight.Of(world)?.Phase == "P7" && cast.Plan.CastSeconds > 0)
            Core.DiagnosticLog.Info($"[CastCancelled] job={source.ClassJob} action={cast.Plan.ActionId} age={world.Events.Elapsed-cast.Started:F3} cast={cast.Plan.CastSeconds:F3} moved={Vector3.Distance(source.Position,cast.Origin):F3} remainingPause={source.CastMovePauseRemaining:F3} canContinue={CanContinue(world,source,cast)}.");
        source.CastMovePauseRemaining = 0;
        resolver.CancelPrepared(source, cast.Plan);
        world.Party.CancelAction(source, CastCancelReason.Interrupted);
    }

    private static bool InReach(SimCharacter source, SimCharacter target, DsrNpcCastPlan plan)
    {
        // A self-only action (True North, a stance, a self buff) has range 0 and reaches its user wherever the
        // boss is: measured against the boss it refused the Dragoon's True North at 7.3y, and the model kept
        // offering it, so the bot attacked nothing for 16s (2026-11-13).
        if (plan.Range <= 0 && plan.ActionId != 0
            && Natives.Data.Action(plan.ActionId) is { ActionCategory: 4 } selfRow && (selfRow is { CanTargetSelf: true, CanTargetParty: false, TargetArea: false } || selfRow.TargetArea)) return true;
        var away = source.Position - target.Position;
        away.Y = 0;
        return away.Length() <= plan.Range + source.HitboxRadius + target.HitboxRadius;
    }

    private static bool Moving(SimCharacter source)
        => source.CastMovePauseRemaining <= 0 && source.MoveDestination is { } destination && Vector3.DistanceSquared(source.Position, destination) > .01f;
}
