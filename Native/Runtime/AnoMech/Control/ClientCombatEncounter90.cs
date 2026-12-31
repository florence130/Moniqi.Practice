using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private sealed class PeerEncounter(SimWorld world, ICombatEncounter90 contract) : ICombatEncounter90
    {
        internal readonly ICombatEncounter90 Contract = contract;
        public CombatJobSync Sync => Contract.Sync;
        public CombatEquipment90 Equipment(uint job, IReadOnlyList<uint> party) => Contract.Equipment(job, party);
        // The guest never starts a second encounter. Only host-spawned, currently
        // targetable enemies can be proposed. The host checks each resulting hit.
        public IReadOnlyList<SimEnemy> TargetsFor(SimCharacter source) => world.Children.OfType<SimEnemy>()
            .Where(e => e.SpawnConfig.IsHostile && CombatAttackTarget.Available(e)).ToArray();
    }
    private PeerEncounter? peerEncounter;
    private ICombatEncounter90? LocalEncounter90
    {
        get
        {
            if (game.CombatSession?.Scenario is not ICombatEncounter90 encounter || !encounter.Sync.IsSynchronized() ||
                game.Mode != SessionMode.Local && encounter is not Multiplayer.IRoomScaledEncounter) return null;
            if (game.Mode != SessionMode.Peer) return encounter;
            if (peerEncounter?.Contract != encounter) peerEncounter = new(game.World, encounter);
            return peerEncounter;
        }
    }

    private bool SharedPlayerRun => PlayerDragonsong || SelectedTrainingRun || LocalEncounter90 != null;
    private readonly Dictionary<uint, CombatEquipment90> encounterGear = [];
    private readonly Dictionary<CombatJobModelBridge, CombatScholarFairy> encounterFairies = [];
    private uint[]? encounterRoster;

    private void TickEncounterFairies(float now)
    {
        var encounter = LocalEncounter90;
        if (transport is not { Ready: true } owner || !owner.JobSync.IsSynchronized() || owner.UsesLevel100Rules ||
            !SharedPlayerRun || encounter?.CombatComplete == true) return;
        if (playerModelJob == 28 && playerModelActor != null && playerModel != null && playerModelFailure == null)
            Tick(playerModelActor, playerModel, "player");
        // A guest advances only its own job. Remote seats send their confirmed results to the host.
        if (RoomCombatPeer || game.Opening != null) return;
        foreach (var (actor, model) in liveJobModels)
            if (actor.ClassJob == 28 && (!RoomCombatHost || Plugin.Multiplayer?.RemoteCombatSeat(actor) != true))
                Tick(actor, model, $"npc:{actor.Role}");

        void Tick(SimCharacter actor, CombatJobModelBridge model, string stream)
        {
            if (!encounterFairies.TryGetValue(model, out var fairy))
            {
                fairy = new(game.World, owner,
                    () => transport == owner && owner.Ready && SharedPlayerRun && LocalEncounter90 == encounter &&
                        encounter?.CombatComplete != true && encounterFairies.ContainsKey(model) && !model.Faulted &&
                        (actor is SimPartyNpc npc ? liveJobModels.GetValueOrDefault(npc) == model &&
                            (!RoomCombatHost || Plugin.Multiplayer?.RemoteCombatSeat(npc) != true) :
                            playerModel == model && playerModelActor == actor && playerModelFailure == null),
                    (_, action, reason) => Core.DiagnosticLog.Warn($"[Combat] Scholar fairy action {action}: {reason}"),
                    Retain, $"{stream}.scholar.fairy.healing");
                encounterFairies.Add(model, fairy);
            }
            fairy.TickScholarFairy(now, actor, model);
        }
    }

    internal static SimEnemy? EncounterAutoTarget(ICombatEncounter90 encounter, SimCharacter actor, ulong? selected)
    {
        if (selected != null)
        {
            if (encounter.HoldsOffense(actor)) return null;
            if (encounter.AssignedTarget(actor) is { } assigned) return assigned;
            foreach (var enemy in encounter.TargetsFor(actor))
                if (enemy.GameObjectId.Id == selected && CombatAttackTarget.Available(enemy)) return enemy;
        }
        return encounter.PreferredTarget(actor);
    }

    internal static SimEnemy AimEncounterArea(ICombatEncounter90 encounter, SimCharacter actor, SimEnemy preferred,
        CombatJobActionMetadata? row)
    {
        if (row is not { CastType: 3 or 4 or 8 or 12 or 13, CanTargetHostile: true, EffectRange: > 0 }) return preferred;
        var targets = encounter.TargetsFor(actor);
        if (targets.Count != 2 || !targets.Contains(preferred)) return preferred;
        var area = Core.Combat.Player.PlayerTargeting.EffectArea(row);
        return CombatAttackTarget.AimAtBoth(actor, targets, preferred, row, area.Width,
            enemy => encounter.QuoteDamage(actor, enemy).State == CombatDamageAdmissionState.Allowed) ?? preferred;
    }

    private float? AiDepartureAt(SimCharacter source, uint action)
    {
        var planned = source.PlannedDepartureAt;
        if (!CombatNavigationActions.IsTargetedGapCloser(action) || LocalEncounter90 is not { } encounter)
            return planned;
        var next = encounter.NextImmediateMoveIn(source);
        return next == float.MaxValue ? planned : Math.Min(planned ?? float.MaxValue, game.World.Events.Elapsed + next);
    }

    private CombatBossModWindow EncounterWindow(ICombatEncounter90 encounter, SimCharacter source,
        CombatJobModelBridge model, CombatActorToken target, float castBudget, bool moving)
    {
        var now = game.World.Events.Elapsed;
        float uptime = 0;
        float away = 0;
        float? margin = null;
        var nextBurst = encounter.NextBurstIn;
        var change = false;
        foreach (var enemy in encounter.TargetsFor(source))
        {
            if (enemy.EntityId != target.EntityId) continue;
            var observed = enemy.EstimatedTargetableSeconds(game.World.DamageContext, now);
            var deadline = encounter.TargetWindowRemaining(enemy);
            uptime = Math.Min(deadline, (float)(observed ?? float.MaxValue));
            // An in-flight GCD is absent from the confirmed damage sample. Allow
            // one recast of uncertainty only when the encounter has a successor.
            change = observed.HasValue && observed.Value < deadline + 2.5 && encounter.HasSuccessor(enemy);
            var hidden = encounter.UntargetableDurationAfterWindow(enemy);
            // Only the final target with a known post-kill gap can provide
            // a pace check. A disappearing twin's individual HP cannot.
            var lastTarget = !change && hidden > 0 && nextBurst is { } next &&
                Math.Abs(next - deadline - hidden) < .1f;
            if (lastTarget && observed.HasValue) margin = deadline - (float)observed.Value;
            if (uptime == deadline || lastTarget) away = hidden;
            break;
        }
        return new(DowntimeIn: uptime, UntargetableDuration: away, Now: now, MaxCastTime: castBudget, HasMovementPlan: true,
            RaidBuffsLeft: model.ActiveBurstSeconds(target), RaidBuffsIn: nextBurst ?? float.MaxValue,
            TargetWillChange: change,
            CastWindowAfterArrival: moving && source.Proxy?.ClassJob is 24 or 28 or 34 ? CastWindowAfterArrival(encounter, source, uptime) : 0,
            SlideSeconds: Plugin.Config.CastInterruptThreshold, SecondTargetIn: encounter.SecondTargetIn(source),
            ProjectedKillMargin: margin);
    }

    private static bool ShortLivedDot(CombatJobModelAction action, bool moving) =>
        action.Key is "BIOLYSIS" or "DIA" or "CAUSTIC_BITE" or "STORMBITE" or "IRON_JAWS" or "HIGANBANA" ||
        action.Key == "THUNDER_III" && !moving;

    private CombatJobModelAction? PrepareEncounterReturn(SimCharacter actor, CombatJobModelBridge model)
    {
        if (actor.Proxy?.ClassJob is not (21 or 22 or 23 or 24 or 34 or 39) || LocalEncounter90 is not { TargetReturnsIn: { } remaining } encounter ||
            remaining <= 0 || !model.SourceCanAct || model.AwaitingInputResponse ||
            !game.World.Party.IsBotDriven(actor) || encounter.PreferredTarget(actor) != null) return null;
        if (encounter.NextBurstIn.HasValue && encounter.SecondTargetIn(actor) is { } second &&
            Math.Abs(second - remaining) < .1f && CombatRaidBurstPlanner.PrepareCleave(model, remaining) is { } cleave)
            return cleave;
        if (actor.Proxy.ClassJob == 23)
            return CombatBard90SongPolicy.PrepareReturn(model, remaining, model.NativeMetadata);
        if (actor.Proxy.ClassJob is not (34 or 39)) return null;
        if (actor.Proxy.ClassJob == 34 && CombatJobActionPolicy.PrepareTargetReturn(model, remaining,
            action => action.Key == "IKISHOTEN" && encounter.NextBurstIn is { } next && next > 5 && next <= 120) is { } preparation)
            return preparation;
        if (actor.NeedsCastTravel || actor.IsForcedMoving || actor is SimPlayer { IsMoving: true }) return null;
        var still = Math.Min(encounter.NextImmediateMoveIn(actor),
            (actor.PlannedDepartureAt ?? float.MaxValue) - game.World.Events.Elapsed);
        var available = Math.Min(still, remaining);
        return actor.Proxy.ClassJob == 39 ? CombatReaperActionPolicy.PrepareSoulsow90(model, available)
            : model.PrepareMeditation(available);
    }

    private CombatJobModelAction? PrepareEncounterPet(SimCharacter actor, CombatJobModelBridge model)
    {
        if (actor.Proxy?.ClassJob is not (27 or 28) || !game.World.Party.IsBotDriven(actor) ||
            !model.SourceCanAct || model.AwaitingInputResponse) return null;
        var encounter = LocalEncounter90;
        if (encounter == null)
        {
            // A room runs the delegated player's job on that player's machine.
            // The host's NPC preparation cannot summon on a remote player's behalf.
            if (actor is not SimPlayer || !PlayerAiEnabled || !PlayerDragonsong ||
                !RoomCombatPeer && (actor.Proxy.ClassJob != 28 ||
                    Scenarios.Dragonsong.DragonsongFight.Of(game.World) is not { SourceOwnsActions: true }) ||
                game.World.Party.ActiveMembers().Any(Scenarios.PartyRecovery.Critical) ||
                Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.RescueRecipient is { IsCurrent: true } rescue &&
                    Scenarios.PartyRecovery.Critical(rescue.Actor)) return null;
        }
        if (model.MissingPersistentPetSpell() is not { } spell) return null;
        if (spell.CastSeconds > 0 && !CombatCastMovement.CanWalkDuringCast(actor) &&
            (actor.NeedsCastTravel || actor.IsForcedMoving ||
             Math.Min(encounter?.NextImmediateMoveIn(actor) ?? float.MaxValue, (actor.PlannedDepartureAt ?? float.MaxValue) -
                 game.World.Events.Elapsed) < spell.CastSeconds)) return null;
        return spell;
    }

    // A short stop between two scripted moves can fit a cast. This is only a
    // forecast for the next choice. It never permits a cast while travelling.
    private float CastWindowAfterArrival(ICombatEncounter90 encounter, SimCharacter actor, float uptime)
    {
        if (actor.IsForcedMoving || actor.MovementLocked || actor.MoveDestination is not { } to) return 0;
        var speed = actor.SimulatedWalk?.AssignedSpeed ?? AiManager.RunSpeed;
        if (speed <= 0) return 0;
        var travel = Vector3.Distance(actor.Position, to) / speed;
        // A full Sen gauge cannot advance during a long run. Recheck on
        // arrival if it is less than half a weaponskill recast away.
        if (travel <= 0 || travel > (actor.Proxy?.ClassJob == 34 ? 1f : .55f)) return 0;
        var next = Math.Min(encounter.NextImmediateMoveIn(actor),
            (actor.PlannedDepartureAt ?? float.MaxValue) - game.World.Events.Elapsed);
        return CastTimeAtStop(travel, next, uptime, Plugin.Config.CastInterruptThreshold);
    }

    // The last step has no following move. A cast still needs a live target
    // through confirmation and application. Slide time only helps movement.
    internal static float CastTimeAtStop(float travel, float nextMove, float uptime, float slide)
    {
        if (nextMove <= travel + .1f) return 0;
        var end = MathF.Min(nextMove + slide, uptime - .55f);
        if (end == float.MaxValue || !float.IsFinite(end)) return 0;
        return MathF.Max(0, end - travel - .1f);
    }

    private bool ReserveEncounterFlow(SimCharacter actor, CombatJobModelBridge model) =>
        actor.Proxy?.ClassJob == 28 && LocalEncounter90 is { } encounter &&
        model.Resource("AETHERFLOW") is > 0 and var remaining && remaining <= encounter.ReservedHealingCharges(actor);

    private CombatJobModelAction? OptionalEncounterLily(SimCharacter actor, CombatJobModelBridge model, SimEnemy? target)
    {
        if (actor.Proxy?.ClassJob != 24 || LocalEncounter90 is not { } encounter ||
            !game.World.Party.IsBotDriven(actor) || model.Resource("LILLIES") <= encounter.ReservedHealingCharges(actor))
            return null;
        return CombatWhiteMageActionPolicy.OptionalLily90(model,
            actor.IsForcedMoving || !CombatCastMovement.CanWalkDuringCast(actor) && actor.NeedsCastTravel,
            target == null ? null : encounter.TargetWindowRemaining(target), encounter.TargetReturnsIn,
            encounter.NextBurstIn.HasValue ? encounter.SecondTargetIn(actor) : null);
    }

    private void ConfirmEncounterAbility(SimCharacter source, SimCharacter target, CombatJobModelBridge model,
        string sequence, uint action)
    {
        // The job owns pre-pull releases. Encounter callbacks require Scenario.Run.
        if (game.Opening != null) return;
        if (LocalEncounter90 != null || DragonsongFight)
            ObserveReleasedHeal(source, action, model, sequence);
        if (LocalEncounter90 is not { } encounter) return;
        if (target is not SimEnemy enemy)
        {
            encounter.ConfirmSupport(source, action);
        }
        else if (model.TryGetConfirmedStatusSequence(sequence, out var global))
            encounter.ConfirmAbility(source, enemy, action, global);
        else if (!model.HasConfirmedPlannedInput(sequence))
            encounter.AttackCommitted(source, enemy, action);
    }

    // Use the ordinary level-90 job decisions without borrowing any phase or
    // cooldown reservations from another duty. The source owns the item and lock.
    private bool UsesEncounterWeave(CombatJobModelBridge? model) =>
        LocalEncounter90?.Sync.IsLevel90() == true && model != null &&
        CombatWeave90.Supports(model.Snapshot.GetProperty("job").GetString()!);

    private bool TryUseEncounterMedicine(CombatJobModelBridge model, uint job) =>
        LocalEncounter90 is { NextBurstIn: null } && model.BossModWindow is { RaidBuffsLeft: >= 8, DowntimeIn: >= 15 } &&
        CombatJobActionPolicy.GcdRemaining(model) >= 1.2 &&
        !(job == 24 && model.BossModWindow.SecondTargetIn == 0 &&
            model.Actions(3571).Any(a => a.Key == "ASSIZE" && a.Ready && a.ComboReady)) &&
        UseReadyMedicine(model, job);

    private bool TryPrepareBurstMedicine(SimCharacter source, CombatJobModelBridge model) =>
        LocalEncounter90 is { NextBurstIn: >= 1.2f and <= 2.5f, TargetReturnsIn: >= 1.2f and <= 2.5f } encounter &&
        source.Proxy is { } actor && game.World.Party.IsBotDriven(source) && encounter.PreferredTarget(source) == null &&
        UseReadyMedicine(model, actor.ClassJob);

    private static bool UseReadyMedicine(CombatJobModelBridge model, uint job) =>
        model.SourceCanAct && !model.AwaitingInputResponse && model.SourceDeathStateReason == null &&
        model.QuickMedicineItem != 0 && model.MedicineCooldown <= 0 &&
        job != 27 && !(job == 30 && (model.Resource("MUDRA") > 0 || model.Resource("TEN_CHI_JIN") > 0)) &&
        !(job == 35 && model.Resource("DUALCAST") > 0) && model.TryUseQuickMedicine(out _);

    private CombatEquipment90? EquipmentFor(uint job)
    {
        if (LocalEncounter90 is not { } encounter) return null;
        if (encounterGear.TryGetValue(job, out var prepared)) return prepared;
        if (encounterRoster == null)
        {
            // A party NPC knows its job before the native model arrives. A late proxy
            // must not change the party bonus for actors that are already fighting.
            var jobs = game.World.Party.AllMembers().Select(member => member switch
            {
                SimPartyNpc npc => (uint)npc.ClassJob,
                SimNetworkPuppet puppet => puppet.ClassJob,
                SimPlayer { Proxy: { Exists: true } actor } => actor.ClassJob,
                _ => 0u
            }).ToArray();
            var partySize = game.ActiveScenario is Scenarios.Training.Training80Scenario ? 1 : 8;
            if (jobs.Length != partySize || jobs.Any(id => CombatJobCatalog.Find(id) == null)) return null;
            encounterRoster = jobs;
        }
        var gear = encounter.Equipment(job, encounterRoster);
        if (gear.Sync != encounter.Sync || gear.Attributes.JobId != job)
            throw new InvalidOperationException("The party equipment does not match the selected encounter.");
        encounterGear.Add(job, gear);
        return gear;
    }

    private CombatEquipment90? PlayerEquipment90()
    {
        if (game.Player?.Proxy is not { Exists: true } actor ||
            EquipmentFor(actor.ClassJob) is not { } gear || actor.Level != gear.Practice.Level) return null;
        if (PracticeOverrideActive || Natives.UserActions is Core.UserActions.UserActions)
        {
            var selected = PracticeJobOverride.Current?.ConfirmedEquipment;
            if (selected == null || selected.Sync != gear.Sync || selected.Practice.JobId != actor.ClassJob ||
                selected.ConfiguredPartyJobs?.SequenceEqual(encounterRoster!) != true) return null;
            return selected;
        }
        return gear;
    }

    private void CaptureEncounter90(CombatSnapshot snapshot, CombatJobSync sync, bool preparing)
    {
        var gear = preparing ? PracticeJobOverride.Current?.ConfirmedEquipment : PlayerEquipment90();
        if (preparing && gear != null && (gear.Sync != sync || Natives.BattleCharas.LocalPlayer is not { Exists: true } player ||
            sync.IsLevel80() && !Scenarios.Tea.TeaControlDuty.Matches(gear, player.ClassJob,
                game.Zone == Scenarios.Training.TrainingZone.Instance ? [player.ClassJob] : Scenarios.Tea.TeaControlDuty.PartyJobs(game, player.ClassJob)) ||
            sync.IsLevel90() && !Scenarios.Top.TopControlDuty.Matches(gear, player.ClassJob, Scenarios.Top.TopControlDuty.PartyJobs(game, player.ClassJob))))
            gear = null;
        var attributes = gear?.Attributes;
        var numeric = attributes?.Numeric;
        var active = !preparing && gear != null && OwnsDsrPlayerModel && playerModel is { Faulted: false } &&
            playerModelFailure == null && transport?.JobSync == gear.Sync;
        snapshot.state = active ? "active" : preparing && gear != null ? "reference" : "unavailable";
        snapshot.profileScope = $"{sync.Equipment().Level} 级／装等同步 {sync.Equipment().ItemLevel} 练习配装";
        snapshot.reason = active || preparing && gear != null ? $"模拟队伍加成 {attributes!.PartyBonusPercent}%，无食物，临时药效按释放时结算。"
            : playerModelFailure ?? "等待确认练习配装和完整队伍。";
        snapshot.numericProfile = numeric?.Source ?? "";
        snapshot.level = numeric?.Level ?? 0;
        snapshot.weaponDamage = numeric?.WeaponDamage ?? 0;
        snapshot.mainStat = numeric?.MainStat ?? 0;
        snapshot.criticalHit = attributes?.HitAttributes.CriticalHit ?? 0;
        snapshot.directHit = attributes?.HitAttributes.DirectHit ?? 0;
        snapshot.determination = numeric?.Determination ?? 0;
        snapshot.tenacity = numeric?.Tenacity ?? 0;
        snapshot.skillSpeed = attributes?.HitAttributes.SkillSpeed ?? 0;
        snapshot.spellSpeed = attributes?.HitAttributes.SpellSpeed ?? 0;
    }
}
