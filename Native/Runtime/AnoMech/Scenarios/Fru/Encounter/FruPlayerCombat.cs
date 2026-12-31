using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private readonly (PartyRole Seat, CombatRotationInput Clock)[] alternateInputs =
        Enum.GetValues<PartyRole>().Select(seat => (seat, new CombatRotationInput())).ToArray();
    private static readonly string[] DisengagedDragoonPriority = [.. CombatJobActionPolicy.Priority("DRG"), "PIERCING_TALON"];
    private static readonly string[] DragoonSurgePriority = ["LIFE_SURGE", .. CombatJobActionPolicy.Priority("DRG")];
    private float[] partyBurstWindows = [];

    internal static bool UsesAlternateRotation(SimCharacter actor) => actor.Proxy is { Exists: true, Level: 100 } proxy && actor is ISimPartyMember &&
        ((actor is SimPlayer or SimPartyNpc) && proxy.ClassJob is 20 or 21 or 33 or 37 or 40 ||
         proxy.ClassJob is 23 or 25 or 27 or 31 or 34 or 41 or 42 || actor is SimPartyNpc && proxy.ClassJob == 22);

    protected override bool AutomaticPartyInput(SimCharacter actor) => !encounter.LocalSeatOnly && actor is SimPartyNpc { AiEnabled: true } npc && npc.ManualActionUntil <= world.Events.Elapsed && !peerCasts.ContainsKey(actor) ||
        actor is SimPlayer && RequestPlayerInput != null && DebugBotControl.Enabled && world.Party.IsBotDriven(actor);

    private static bool LandsBeforeJointHide(EdenActor target, double elapsed, CombatJobModelAction action) =>
        FruJointSequence.JointTargetableFor(target, elapsed) is not { } left ||
        Math.Max(action.CastSeconds, action.Availability.GetProperty("timeTillDamageApplication").GetDouble()) +
            CombatAutomaticInput.ModelBatchSeconds < left;

    private SimEnemy? AimJointAttack(SimCharacter actor, IReadOnlyList<SimEnemy> enemies, SimEnemy? preferred,
        CombatJobActionMetadata row, CombatJobModelAction action)
    {
        // A last direct hit such as Raiton can still be in flight when the Usurper
        // hides. Prefer the extra second on the Oracle if the same attack reaches it.
        if (enemies.Count == 2 && !LandsBeforeJointHide(EdenActor.JointUsurper, world.Events.Elapsed - entered, action))
            preferred = enemies.FirstOrDefault(e => e.BNpcBaseId == (uint)EdenActor.JointOracle) ?? preferred;
        return row.CastType is 3 or 4 or 8 or 12 or 13 && enemies.Count == 2 && Natives.Data.Action(row.ActionId) is { } shape
            ? CombatAttackTarget.AimAtBoth(actor, enemies, preferred, row, shape.XAxisModifier,
                enemy => encounter.CanApplyPartyDamage(world, actor, enemy, row.ActionId, world.DamageContext))
            : CombatAttackTarget.FirstReachable(actor, enemies, row.EffectiveRange, preferred);
    }

    // Mobile casting does not authorize a gap closer to replace a mechanic route.
    internal static bool HoldSummonerDash(SimCharacter actor, string key) =>
        key == "CRIMSON_CYCLONE" && (actor.NeedsCastTravel || FruPositioning.MechanicOwnsMovement(actor));

    // Protect the narrow Pulsar / Memory's End overlap and the first joint Morn Afah.
    // Only look ahead in this seat's routed plan. Once due, PendingDebuff takes over.
    internal static float UntilAssignedAddle(EdenPhase? phase, PartyRole seat, float elapsedMs,
        IReadOnlyList<FruPartyProfile.Input> plan, int first)
    {
        if (phase is not (EdenPhase.Oracle or EdenPhase.Both)) return 0;
        for (int i = first; i < plan.Count && plan[i].TimeMs <= elapsedMs + 5000; i++)
        {
            var next = plan[i];
            if (next.Seat == seat && next.Action == 7560 && (phase == EdenPhase.Both || next.TimeMs > 140000))
                return Math.Max(0, next.TimeMs - elapsedMs);
        }
        return 0;
    }

    internal static bool CrowdsAddle(float untilMs, CombatJobModelAction attack) =>
        untilMs > 0 && !CombatJobActionPolicy.FitsBeforeAssignment(attack, untilMs / 1000d, false);

    private string[]? DragoonPriority(SimCharacter actor, SimEnemy target, CombatJobModelBridge model, float now)
    {
        var distance = FruDragoonPlayer.DistanceToHitbox(actor, target);
        bool returning = actor.MoveDestination is { } destination &&
            Vector3.Distance(destination, target.Position) <= target.HitboxRadius + actor.HitboxRadius + 3;
        if (distance > 3)
        {
            // Let a short return finish within one animation lock. A longer route
            // can spend a ranged GCD without replacing the walk or resetting the combo.
            if (FruDragoonPlayer.ReachableWeaponskill(distance, 75) != 90 ||
                returning && distance <= 3 + AiManager.RunSpeed * .7f) return null;
            return DisengagedDragoonPriority;
        }
        // The next weaponskill is Heavens' Thrust or Drakesbane on either branch.
        // Let the shared selector own charges, weave fit and the actual press.
        if (actor.MoveDestination.HasValue && !returning || actor.IsForcedMoving || model.Resource("LIFE_SURGE") > 0 ||
            model.Resource("DRG_HEAVENS_COMBO_TRACKER") is not (2 or 4) && model.Resource("DRG_CHAOS_COMBO_TRACKER") != 4)
            return null;
        var gcd = CombatJobActionPolicy.GcdRemaining(model);
        if (actor.PlannedDepartureAt is { } departure && departure <= now + gcd ||
            !DragoonWindow(target, actor).CanWeave(83, gcd)) return null;
        return DragoonSurgePriority;
    }

    private void TickAlternateRotation(float now, PartyRole seat, CombatRotationInput clock)
    {
        if (world.Party.Get(seat) is not { } actor || !UsesAlternateRotation(actor) || !AutomaticPartyInput(actor) ||
            !actor.IsAlive() || actor.ActionsLocked || actor.Casting.IsBusy || world.Party.IsUsingLimitBreak(actor) ||
            actor is SimPartyNpc bot && casting.ContainsKey(bot) || !clock.DecisionDue(now)) return;
        if (TryRestoreSummonerPet(actor, seat, now)) return;
        if (preparing)
        {
            PrepareAlternateInput(actor, seat, now);
            return;
        }
        if (Model(actor) is not { Faulted: false } model) return;
        var turn = AlternateTarget(actor, seat, model, now);
        if (!turn.CanPlan) return;
        if (CombatJobActionPolicy.InputRecoveryDue(model, now - lastModelUpdate.GetValueOrDefault(model, lastUpdate)))
            AdvanceModel(actor, model, now);

        var timing = PlanAlternateWindow(turn);
        var holds = PlanAlternateHolds(turn, timing);
        var weaveTime = turn.Original != null && actor is SimPlayer ? ReadPlayerGcdRemaining?.Invoke(turn.BasicAttack) : null;
        SimCharacter? healingTarget = null;
        bool Submit(CombatJobModelAction action) => SubmitAlternateAction(turn, action, healingTarget);
        CombatJobModelAction? Choose(Func<CombatJobModelAction, bool> held)
        {
            // A rejected input may be retried with another target in the same turn.
            healingTarget = null;
            if (turn.Healing)
            {
                if (ChooseAlternateHeal(turn, timing, held, out healingTarget) is { } heal) return heal;
                if (turn.Original == null) return null;
            }
            return ChooseAlternateAttack(turn, timing, holds, held);
        }

        if (TryAlternateDefense(turn, weaveTime, Submit) || TryAlternateMedicine(turn, weaveTime)) return;
        var recovery = turn.Original != null && weaveTime == null
            ? CombatJobActionPolicy.GcdRemaining(model) - (now - lastModelUpdate.GetValueOrDefault(model, lastUpdate)) : (double?)null;
        if (clock.TrySubmit(now, Choose, Submit, weaveTime, recovery, turn.Samurai ? timing.PandoraRelease : null) && actor is SimPlayer)
            AcceptedPlayerRequests++;
    }

    private bool TryRestoreSummonerPet(SimCharacter actor, PartyRole seat, float now)
    {
        if (actor.Proxy?.ClassJob != 27 || Model(actor) is not { Faulted: false } model ||
            model.MissingPersistentPetSpell() is not { } pet) return false;
        if (actor is SimPlayer owner) RequestAutomaticCast(owner, owner, pet.ActionId, pet.CastSeconds, now);
        else SubmitSelfPreparation(actor, seat, model, pet, now);
        return true;
    }

    private void PrepareAlternateInput(SimCharacter actor, PartyRole seat, float now)
    {
        if (encounter is not IFruCombatTimeline { CountdownRemaining: > 0 and <= 5 } countdown ||
            Model(actor) is not { Faulted: false } model) return;
        var action = actor switch
        {
            SimPlayer { Proxy.ClassJob: 34 } when model.JobRotationProfile == CombatJobActionPolicy.Samurai100 =>
                CombatJobActionPolicy.PrepareTargetReturn(model, countdown.CountdownRemaining.Value, a => a.ActionId != 7499),
            { Proxy.ClassJob: 31 } when model.JobRotationProfile == CombatJobActionPolicy.Machinist100 && model.Resource("REASSEMBLED") == 0 =>
                model.Actions(2876).FirstOrDefault(a => a.Key == "REASSEMBLE" && a.Ready),
            _ => null
        };
        if (action == null) return;
        if (actor is SimPlayer player)
        {
            if (RequestPlayerInput!(action.ActionId, player, player, action.CastSeconds)) AcceptedPlayerRequests++;
            return;
        }
        SubmitSelfPreparation(actor, seat, model, action, now);
    }

    private void SubmitSelfPreparation(SimCharacter actor, PartyRole seat, CombatJobModelBridge model, CombatJobModelAction action, float now)
    {
        if (actor is not SimPartyNpc npc || Metadata(actor, action.ActionId) is not { } row) return;
        SubmitNpc(npc, actor, model, row, action,
            new((int)((now - entered) * 1000), seat, action.ActionId, -((int)seat + 1), 0), null, now);
    }

    private void RequestAutomaticCast(SimPlayer player, SimCharacter target, uint action, float seconds, float now)
    {
        bool stationary = seconds > 0 && !CanCastWhileSteering(player);
        if (stationary && (player.IsForcedMoving || player.IsIntercepting || !player.CastFitsBeforeDeparture(now, seconds) ||
            player.NeedsCastTravel && !CanPauseForCast(player, now, seconds))) return;
        if (RequestPlayerInput!(action, player, target, seconds) && stationary && player.NeedsCastTravel)
            player.TryPauseNavigationForCast(now, seconds);
    }

    private void TryOpeningSpell(float now, PartyRole seat, SimCharacter actor)
    {
        if (encounter.CountdownTarget is not { } boss || actor.Proxy is not { Level: 100 } proxy ||
            !AutomaticPartyInput(actor) || !actor.IsAlive() || actor.ActionsLocked || actor.Casting.IsBusy || actor.IsForcedMoving ||
            actor is SimPartyNpc busy && casting.ContainsKey(busy)) return;
        uint id = CombatCountdown.Level100(proxy.ClassJob, proxy.Level);
        if (id == 0 || Model(actor) is not { Faulted: false } model ||
            model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready) is not { } spell ||
            !encounter.CanPrecast(actor, boss, id, spell.CastSeconds)) return;
        if (Metadata(actor, id) is not { CanTargetHostile: true } row ||
            !CombatAttackTarget.InRange(actor, boss, row.EffectiveRange)) return;
        if (actor is SimPartyNpc npc)
            SubmitNpc(npc, boss, model, row, spell, new(0, seat, id, (int)boss.BNpcBaseId, 0), null, now);
        else if (actor is SimPlayer player) RequestAutomaticCast(player, boss, id, spell.CastSeconds, now);
    }
}
