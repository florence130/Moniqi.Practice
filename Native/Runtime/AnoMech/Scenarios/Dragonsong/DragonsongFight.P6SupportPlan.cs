using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P6Dragons;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight
{
    internal enum P6SupportState { Planned, Pending, CommandConfirmed, Missed, Skipped }
    internal sealed record P6SupportStep(string Key, uint Job, uint Action, Move? Move, PartyRole Role,
        float From, float Preferred, float Until, int Flow = 0, bool PreparationGcd = false, PartyRole? RecipientRole = null);
    internal sealed class P6SupportEntry(P6SupportStep step, ActionActorSnapshot? owner, uint action, ActionActorSnapshot? recipient)
    {
        public P6SupportStep Step { get; } = step;
        public ActionActorSnapshot? Owner { get; } = owner;
        public uint Action { get; } = action;
        public ActionActorSnapshot? Recipient { get; } = recipient;
        public uint RecipientJob { get; } = step.RecipientRole != null && recipient != null ? P6Job(recipient.Actor) : 0;
        public P6SupportState State { get; set; } = owner == null || recipient == null ? P6SupportState.Missed : P6SupportState.Planned;
        public string Reason { get; set; } = owner == null ? "No explicitly enabled actor for this job in the current roster" : recipient == null ? "No current intended recipient in the party" : "Reserved on the phase plan";
        public Func<bool>? NativeConfirmed { get; set; }
        public Func<bool>? NativeFailed { get; set; }
        public Func<double, IReadOnlyList<uint>, bool>? MitigationCoverage { get; set; }
        public DamageEventContext? Context { get; set; }
        public float? SubmittedAt { get; set; }
        public float? ConfirmedAt { get; set; }
        public double EstimatedClip { get; set; }
        public Vector3? GroundPosition { get; set; }
    }
    internal sealed record P6SupportReservation(P6SupportEntry Entry, int Revision, ActionActorSnapshot Dragon,
        DamageEventContext Context, Func<bool> Current);

    private static readonly P6SupportStep[] P6SupportSteps =
    [
        new("sch-eos-preparation", 28, 17215, null, PartyRole.ShieldHealer, -3f, 0f, 65.3f, PreparationGcd: true),
        new("plume1-war-rampart", 21, 7531, null, PartyRole.MainTank, 40f, 42f, 46f),
        new("plume1-pld-rampart", 19, 7531, null, PartyRole.OffTank, 40f, 42f, 46f),
        // An off-tank Dark Knight can still be recovering Rampart and Shadow Wall from P5 Heel.
        new("plume1-drk-oblation", 32, 25754, null, PartyRole.OffTank, 44f, 45f, 48.4f),
        new("plume1-war-thrill", 21, 40, null, PartyRole.MainTank, 44f, 45f, 48f),
        new("plume1-pld-benison", 24, 7432, null, PartyRole.RegenHealer, 39.5f, 40.5f, 43f, RecipientRole: PartyRole.OffTank),
        new("plume1-war-aquaveil", 24, 25861, null, PartyRole.RegenHealer, 45f, 46f, 49.5f, RecipientRole: PartyRole.MainTank),
        new("plume1-war-bloodwhetting", 21, 25751, null, PartyRole.MainTank, 48.7f, 49.3f, 50.9f),
        new("plume1-pld-holy-sheltron", 19, 25746, null, PartyRole.OffTank, 48.7f, 49.3f, 50.9f),
        new("sch-seraph", 28, 16545, null, PartyRole.ShieldHealer, 63.2f, 66f, 69.9f),
        new("whm-temperance", 24, 16536, null, PartyRole.RegenHealer, 66.5f, 67f, 70f),
        new("sch-whisper", 28, 16537, null, PartyRole.ShieldHealer, 66.4f, 68f, 70f),
        new("whm-bell", 24, 25862, null, PartyRole.RegenHealer, 63.8f, 64.2f, 73f),
        new("sch-expedient-backup", 28, 25868, null, PartyRole.ShieldHealer, 70f, 71.3f, 74f),
        new("sch-soil", 28, 188, null, PartyRole.ShieldHealer, 70.5f, 72f, 74f, 1),
        // Plume I already spends the off-tank Reprisal and the main-tank party shield.
        new("wroth-reprisal", 0, 0, Move.Reprisal, PartyRole.MainTank, 72f, 72.5f, 74.5f),
        new("wroth-manaward", 25, 157, null, PartyRole.CasterDps, 66.5f, 68.5f, 73.5f),
        new("wroth-addle", 0, 0, Move.Addle, PartyRole.CasterDps, 71.4f, 71.7f, 74.3f),
        new("wroth-feint", 0, 0, Move.Feint, PartyRole.MeleeDpsB, 71.4f, 72.5f, 74.5f),
        new("wroth-ranged", 0, 0, Move.RangedParty, PartyRole.PhysRangedDps, 69.9f, 71.4f, 74.5f),
        new("wroth-tank-party", 0, 0, Move.TankParty, PartyRole.OffTank, 69.5f, 71f, 74.5f),
        new("wroth-magick-barrier", 0, 0, Move.MagickBarrier, PartyRole.CasterDps, 72.1f, 72.25f, 75.25f),
        new("sch-consolation-1", 28, 16546, null, PartyRole.ShieldHealer, 72.8f, 73.5f, 75.4f),
        new("sch-consolation-2", 28, 16546, null, PartyRole.ShieldHealer, 77.6f, 78.05f, 79.45f),
        new("sch-indom", 28, 3583, null, PartyRole.ShieldHealer, 78.8f, 79.35f, 80.55f, 1),
        // Touchdown starts at 107. Reach PLD before Mogu splits the party at 110.72.
        // Original 15s Benison can last to 119.16; native damage still owns earlier consumption.
        new("plume2-pld-benison", 24, 7432, null, PartyRole.RegenHealer, 108f, 109f, 110.5f, RecipientRole: PartyRole.OffTank),
        new("plume2-war-benison", 24, 7432, null, PartyRole.RegenHealer, 111f, 112f, 117.8f, RecipientRole: PartyRole.MainTank),
        new("plume2-war-aquaveil", 24, 25861, null, PartyRole.RegenHealer, 112.5f, 114f, 118.3f, RecipientRole: PartyRole.MainTank),
        new("plume2-pld-bulwark", 19, 22, null, PartyRole.OffTank, 114f, 115f, 116.5f),
        new("plume2-pld-holy-sheltron", 19, 25746, null, PartyRole.OffTank, 116.8f, 117.5f, 118.4f),
        new("plume2-war-bloodwhetting", 21, 25751, null, PartyRole.MainTank, 116.8f, 117.5f, 118.4f),
    ];
    private sealed record P6SupportPath(DamageEventContext Context, int Generation, Vector3[] Points);
    private P6SupportPath? p6SupportPath;
    internal void BindP6SupportPath(SimWorld world, IReadOnlyList<Vector3> localPoints)
    {
        if (ReferenceEquals(Of(world), this) && phase == "P6" && localPoints.Count == 4 &&
            localPoints.All(p => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)))
            p6SupportPath = new(world.DamageContext, PhaseGeneration, localPoints.ToArray());
    }
    internal IReadOnlyList<Vector3> CurrentP6SupportPath(SimWorld world)
        => p6SupportPath is { } path && path.Context == world.DamageContext && path.Generation == PhaseGeneration &&
            ReferenceEquals(Of(world), this) && phase == "P6" ? path.Points : [];
    internal bool TryP6GroundPosition(SimWorld world, SimCharacter source, CombatGroundEffectRule rule, out Vector3 global)
    {
        global = default;
        var points = CurrentP6SupportPath(world);
        if (points.Count != 4 || source.Proxy is not { Exists: true } proxy) return false;
        // Existing 7.5y steps put every stop within 11.25y of this middle segment midpoint.
        // Still check the actual supplied path and reserve 2y for party jitter/manual movement.
        var local = (points[1] + points[2]) / 2;
        var caster = world.Coordinates.ToLocal(proxy.Position);
        var offset = local - caster;
        if (offset.Length() > rule.PlacementRange)
            local = caster + Vector3.Normalize(offset) * (rule.PlacementRange - .1f);
        if (points.Any(p => Vector3.Distance(p, local) + 2f > rule.HealingRadius)) return false;
        global = world.Coordinates.ToGlobal(local);
        return Vector3.Distance(proxy.Position, global) <= rule.PlacementRange;
    }

    internal bool TryPrepareP6GroundPosition(SimWorld world, SimCharacter source, P6SupportEntry entry,
        CombatGroundEffectRule rule, out Vector3 position)
    {
        if (TryP6GroundPosition(world, source, rule, out position)) return true;
        if (CurrentP6SupportPath(world).Count == 0 && entry.State == P6SupportState.Planned)
        {
            entry.State = P6SupportState.Missed;
            entry.Reason = "No current Wroth stack path for the planned ground effect";
        }
        return false;
    }

    private ActionActorSnapshot? p6EligiblePlayer;
    private DamageEventContext? p6PlayerContext;
    private uint p6PlayerJob;
    private int p6SupportRosterRevision;
    internal void SetP6PlayerSupportOwner(SimWorld world, SimPlayer? eligiblePlayer)
    {
        var next = SourceOwnsP6Healing && SourceOwnsActions && phase == "P6" && ReferenceEquals(Of(world), this) &&
            ReferenceEquals(world.Party.Player, eligiblePlayer) && eligiblePlayer != null
            ? ActionActorSnapshot.Capture(eligiblePlayer) : null;
        var job = (uint?)(next?.Proxy.ClassJob) ?? 0u;
        if (next?.Actor == p6EligiblePlayer?.Actor && next?.LifeRevision == p6EligiblePlayer?.LifeRevision &&
            next?.Proxy == p6EligiblePlayer?.Proxy && job == p6PlayerJob && p6PlayerContext == world.DamageContext) return;
        p6EligiblePlayer = next;
        p6PlayerContext = world.DamageContext;
        p6PlayerJob = job;
        p6SupportRosterRevision++;
        var now = LogTime(world) ?? float.NaN;
        for (var i = 0; i < p6SupportEntries.Count; i++)
        {
            var entry = p6SupportEntries[i];
            if (entry.SubmittedAt != null || now > entry.Step.Until ||
                !(entry.State == P6SupportState.Planned || entry.Owner == null && entry.State == P6SupportState.Missed)) continue;
            p6SupportEntries[i] = AssignP6Support(world, entry.Step);
        }
    }
    private bool P6OwnerEligible(SimWorld world, ActionActorSnapshot? owner)
        => owner is { IsCurrent: true } && (owner.Actor is SimPartyNpc bot && bot.AiEnabled && world.Party.IsBotDriven(bot) ||
            ReferenceEquals(owner.Actor, p6EligiblePlayer?.Actor) && p6EligiblePlayer is { IsCurrent: true } &&
            p6PlayerContext == world.DamageContext && owner.Proxy.ClassJob == p6PlayerJob);
    private static uint P6Job(SimCharacter actor) => actor is SimPartyNpc bot ? bot.ClassJob : (uint?)(actor.Proxy?.ClassJob) ?? 0u;
    private static bool P6JobMatches(P6SupportStep step, SimCharacter actor)
        => (!step.PreparationGcd || actor is SimPlayer) && actor.Proxy != null && (step.Job != 0 ? P6Job(actor) == step.Job : Kit.For(P6Job(actor), step.Move!.Value) != null);
    private P6SupportEntry AssignP6Support(SimWorld world, P6SupportStep step)
    {
        var plumeTank = step.Role.IsTank() && step.Key.StartsWith("plume", StringComparison.Ordinal);
        if (plumeTank && world.Party.Get(step.Role) is { } tank)
        {
            var job = P6Job(tank);
            var move = step.Key switch
            {
                "plume1-war-rampart" or "plume1-pld-rampart" => Move.Rampart,
                "plume1-war-bloodwhetting" or "plume1-pld-holy-sheltron" or
                "plume2-war-bloodwhetting" or "plume2-pld-holy-sheltron" => Move.Short,
                "plume1-war-thrill" => job switch { 21 => Move.ThrillOfBattle, 19 => Move.Bulwark, _ => Move.SecondaryDefense },
                "plume2-pld-bulwark" => job == 19 ? Move.Bulwark : Move.Major,
                _ => step.Move,
            };
            if (move != null) step = step with { Job = 0, Action = 0, Move = move };
        }
        var owner = world.Party.AllMembers().Where(actor => (!plumeTank || ReferenceEquals(actor, world.Party.Get(step.Role))) &&
                P6JobMatches(step, actor) && P6OwnerEligible(world, ActionActorSnapshot.Capture(actor)))
            .OrderBy(actor => (actor as ISimPartyMember)?.Role == world.Party.SwapJobSeat(step.Role) ? 0 : 1)
            .ThenBy(actor => (actor as ISimPartyMember)?.Role).FirstOrDefault();
        // Plume bait follows the mechanic seat. The historical WAR/PLD keys identify timing only.
        var recipient = owner;
        if (step.RecipientRole is { } role)
        {
            recipient = world.Party.Get(role);
            if (!role.IsTank() || recipient == null || CombatJobCatalog.Find(P6Job(recipient))?.Role != "tank" ||
                ActionActorSnapshot.Capture(recipient) is not { IsCurrent: true }) recipient = null;
        }
        return new(step, owner == null ? null : ActionActorSnapshot.Capture(owner), step.Action != 0 ? step.Action :
            owner == null ? 0 : Kit.For(P6Job(owner), step.Move!.Value)!.ActionId,
            recipient == null ? null : ActionActorSnapshot.Capture(recipient));
    }

    private static bool P6RecipientCurrent(SimWorld world, P6SupportEntry entry)
        => entry.Recipient is { IsCurrent: true } recipient && world.Party.AllMembers().Contains(recipient.Actor) &&
            (entry.Step.RecipientRole is not { } role ||
             ReferenceEquals(world.Party.Get(role), recipient.Actor) && P6Job(recipient.Actor) == entry.RecipientJob);

    // Shared with the legal player input route. Never silently replace the frozen recipient.
    internal bool TryP6SupportTarget(SimWorld world, SimCharacter source, P6SupportEntry entry,
        CombatJobActionMetadata metadata, out SimCharacter? target)
    {
        target = null;
        if (!ReferenceEquals(Of(world), this) || phase != "P6" || !SourceOwnsActions || !SourceOwnsP6Healing ||
            !p6SupportEntries.Contains(entry) || !ReferenceEquals(entry.Owner?.Actor, source) || !P6OwnerEligible(world, entry.Owner) ||
            !P6RecipientCurrent(world, entry) || !metadata.HasTargetPermissions || metadata.ActionId != entry.Action) return false;
        var hostile = metadata.CanTargetHostile && !metadata.CanTargetSelf && !metadata.CanTargetParty;
        var candidate = hostile ? p6SupportDragon?.Actor : entry.Recipient!.Actor;
        if (candidate?.Proxy is not { Exists: true } to || source.Proxy is not { Exists: true } from ||
            hostile && candidate is not SimEnemy { Targetable: true } ||
            !hostile && (ReferenceEquals(candidate, source) ? !metadata.CanTargetSelf : !metadata.CanTargetParty) ||
            !float.IsFinite(metadata.EffectiveRange) || metadata.EffectiveRange < 0 ||
            Vector3.Distance(from.Position, to.Position) > metadata.EffectiveRange + source.HitboxRadius + candidate.HitboxRadius) return false;
        target = candidate;
        return true;
    }

    internal static IReadOnlyList<float> P6AkhMornSnapshots()
    {
        if (Natives.Data.Action(DragonsongActions.AkhMorn.ActionId) is not { } first) return [];
        var bar = DragonsongActions.AkhMorn.Cast.CastSecondsOverride ?? MathF.Max(0, first.CastSeconds - CastSpec.ActionEffectOffset);
        return [DragonsongP6State.AkhMornCastAt + bar + DragonsongActions.AkhMorn.Timing.ResolveSnapshotOffset,
            .. DragonsongP6State.AkhMornAt.Skip(1).Select(t => t + DragonsongActions.AkhMornRest.Timing.ResolveSnapshotOffset)];
    }
    internal static IReadOnlyList<float> P6AkhMornImpacts()
        => P6AkhMornSnapshots().Select((t, i) => t + (i == 0 ? DragonsongActions.AkhMorn : DragonsongActions.AkhMornRest).Timing.DamageDelay).ToArray();

    private readonly List<P6SupportEntry> p6SupportEntries = [];
    private ActionActorSnapshot? p6SupportDragon;
    private int p6SupportGeneration = -1, p6SupportRevision;
    private Guid p6SupportEpoch;
    private float p6SupportLastClock;
    private Guid? p6ObservedExecution;
    private long p6ObservedCastRevision;
    private bool p6PlanCancelled;
    private float? p6ObservedCastEndDeviation;

    internal object P6SupportSnapshot => new
    {
        Revision = p6SupportRevision, RosterRevision = p6SupportRosterRevision, p6PlanCancelled, NativeCastEndDeviation = p6ObservedCastEndDeviation,
        Entries = p6SupportEntries.Select(e => new { e.Step.Key, e.Action, e.Step.From, e.Step.Preferred, e.Step.Until, e.Step.PreparationGcd,
            Actor = e.Owner?.EntityId, Recipient = e.Recipient?.EntityId, e.RecipientJob, State = e.State.ToString(), e.Reason, e.SubmittedAt, e.ConfirmedAt, e.EstimatedClip, e.GroundPosition }).ToArray(),
    };

    private bool P6PlanClock(SimWorld world, out float now)
    {
        now = LogTime(world) ?? float.NaN;
        if (!SourceOwnsP6Healing || !SourceOwnsActions || phase != "P6" || !ReferenceEquals(Of(world), this) || !float.IsFinite(now)) return false;
        if (p6SupportGeneration != PhaseGeneration || p6SupportEpoch != world.DamageContext.RunEpoch || now < p6SupportLastClock - .5f)
        {
            p6SupportEntries.Clear();
            p6SupportDragon = null;
            p6SupportGeneration = PhaseGeneration;
            p6SupportEpoch = world.DamageContext.RunEpoch;
            p6SupportRevision++;
            p6ObservedExecution = null;
            p6ObservedCastEndDeviation = null;
            p6PlanCancelled = false;
        }
        p6SupportLastClock = now;
        if (p6SupportDragon == null)
        {
            var dragons = world.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.NidhoggP6 && e.IsAlive()).Take(2).ToArray();
            if (dragons.Length != 1 || ActionActorSnapshot.Capture(dragons[0]) is not { } dragon) return false;
            p6SupportDragon = dragon;
            foreach (var step in P6SupportSteps) p6SupportEntries.Add(AssignP6Support(world, step));
        }
        if (p6SupportDragon is not { IsCurrent: true } || world.Children.OfType<SimEnemy>().Count(e =>
            e.BNpcBaseId == DragonsongConstants.BNpcBaseId.NidhoggP6 && e.IsAlive()) != 1) p6PlanCancelled = true;
        if (TryObserveP6AkhMorn(world, float.PositiveInfinity, out var caster, out var remaining))
        {
            if (p6ObservedExecution != null && p6ObservedExecution != caster!.Casting.ActionExecutionId &&
                now < DragonsongP6State.AkhMornAt[0] - .3f) p6PlanCancelled = true;
            p6ObservedExecution ??= caster!.Casting.ActionExecutionId;
            p6ObservedCastRevision = caster!.Casting.Revision;
            if (P6AkhMornSnapshots() is { Count: 4 } snapshots)
                p6ObservedCastEndDeviation = now + remaining - (snapshots[0] - DragonsongActions.AkhMorn.Timing.ResolveSnapshotOffset);
        }
        else if (p6ObservedExecution != null && now < DragonsongP6State.AkhMornAt[0] - .3f &&
            p6SupportDragon.Actor.Casting.Revision != p6ObservedCastRevision &&
            p6SupportDragon.Actor.Casting.ActionExecutionId != p6ObservedExecution) p6PlanCancelled = true;
        foreach (var entry in p6SupportEntries)
        {
            if (entry.State is P6SupportState.CommandConfirmed or P6SupportState.Missed or P6SupportState.Skipped) continue;
            if (p6PlanCancelled || !P6OwnerEligible(world, entry.Owner) || !P6RecipientCurrent(world, entry) || !P6JobMatches(entry.Step, entry.Owner!.Actor) ||
                entry.State == P6SupportState.Pending && entry.Context != world.DamageContext)
            { entry.State = P6SupportState.Missed; entry.Reason = "Original phase, actor life, or pending block context ended"; continue; }
            if (entry.State == P6SupportState.Pending && entry.NativeFailed?.Invoke() == true)
            { entry.State = P6SupportState.Missed; entry.Reason = "Source/native input failed without fallback state fabrication"; continue; }
            if (entry.State == P6SupportState.Pending && entry.NativeConfirmed?.Invoke() == true)
            { entry.State = P6SupportState.CommandConfirmed; entry.ConfirmedAt = now; entry.Reason = "Command has a native input confirmation; delayed pet/heal coverage still requires its original effect receipt"; continue; }
            if (now > entry.Step.Until + (entry.State == P6SupportState.Pending ? 2f : 0f))
            { entry.State = P6SupportState.Missed; entry.Reason = "Planned input or native confirmation deadline missed"; }
        }
        return !p6PlanCancelled;
    }

    internal IReadOnlyList<P6SupportEntry> PlannedP6Support(SimWorld world, SimCharacter source, out float now)
    {
        if (!P6PlanClock(world, out now)) return [];
        var clock = now;
        return p6SupportEntries.Where(e => ReferenceEquals(e.Owner?.Actor, source) &&
            e.State == P6SupportState.Planned && clock >= e.Step.From && clock <= e.Step.Until).OrderBy(e => e.Step.Until).ToArray();
    }

    internal static bool NeedsP6GroupRecovery(SimWorld world, uint action) => action is 3583 or 16546 &&
        world.Party.ActiveMembers().Count(m => m.IsAlive() && m.Health < .7m * m.MaxHealth) >= 2;

    internal enum P6SupportReadiness { Ready, Waiting, Skip }
    internal P6SupportReadiness EvaluateP6Support(SimWorld world, SimCharacter source, CombatJobModelBridge model,
        P6SupportEntry entry, float now, out string reason)
    {
        reason = "Original action resources and role prerequisites are ready";
        if (!ReferenceEquals(entry.Owner?.Actor, source) || !P6OwnerEligible(world, entry.Owner) || !P6RecipientCurrent(world, entry) || !P6JobMatches(entry.Step, source))
        { reason = "Original assigned actor is not eligible"; return P6SupportReadiness.Waiting; }
        if (P6Job(source) is 24 or 28 && !NeedsP6GroupRecovery(world, entry.Action) && world.Party.AllMembers().Any(m => !m.Dead && m.MaxHealth > 0 && m.Health / (decimal)m.MaxHealth <= .3m))
        { reason = "Critical recovery takes priority"; return P6SupportReadiness.Waiting; }
        if (entry.Action == 7549 && P6Job(source) == 30 && model.Resource("MUDRA") > 0)
        { reason = "Finish the current mudra before weaving Feint"; return P6SupportReadiness.Waiting; }
        if (entry.Action == 25746 && model.Resource("OATH_GAUGE") < 50)
        { reason = "Original 50 Oath is unavailable; Bulwark and actual Benison coverage remain required"; return P6SupportReadiness.Waiting; }
        if (entry.Step.PreparationGcd)
        {
            var pet = model.PersistentSummonRules.SingleOrDefault(r => r.JobId == P6Job(source) && r.InputActionId == entry.Action);
            if (pet == null) { reason = "No original persistent-pet preparation contract"; return P6SupportReadiness.Waiting; }
            if (model.Summons.Any(p => p.State == "ready"))
            { reason = "An original pet is already ready; no preparation GCD is required"; return P6SupportReadiness.Skip; }
            if (model.Summons.Count > 0 || model.Resource(pet.Resource) > 0 ||
                pet.SuppressedResources.Concat(pet.InputBlockedResources).Any(key => model.Resource(key) > 0))
            { reason = "Original pet summon or suppression is still pending"; return P6SupportReadiness.Waiting; }
            if (model.Resource("IN_COMBAT") > 0 && world.Children.OfType<SimEnemy>().Any(e => e.IsAlive() && e.Targetable && e.SpawnConfig.IsHostile))
            { reason = "PreparationGcd requires actual setup or target downtime; preserve active output"; return P6SupportReadiness.Waiting; }
            reason = "Explicit original Eos preparation GCD in setup/downtime";
            return P6SupportReadiness.Ready;
        }
        if (entry.Step.Key == "sch-expedient-backup" && !P6TemperanceMissing(world))
        {
            reason = "All eight actual Temperance recipient states and the live aura cover the final snapshot; retain Expedient";
            return now >= entry.Step.Until - .1f ? P6SupportReadiness.Skip : P6SupportReadiness.Waiting;
        }
        if (entry.Step.Key == "sch-seraph")
        {
            // The original Seraph stays at the summon position. Leave room for the stack's
            // exit-side offset inside Consolation's Action-sheet radius (16547, 30y).
            var radius = Natives.Data.Action(16547)?.EffectRange ?? 30;
            if (CurrentP6SupportPath(world).Any(point => Vector3.Distance(source.Position, point) + 2.5f > radius))
            {
                reason = "Moving into Consolation range of the four planned stacks";
                return P6SupportReadiness.Waiting;
            }
        }
        if (entry.Step.Key == "sch-seraph" && !model.Summons.Any(p => p.PetRow == 6 && p.State == "ready") ||
            entry.Step.Key == "sch-whisper" && !model.Summons.Any(p => p.PetRow is 6 or 15 && p.State == "ready") ||
            entry.Step.Key.StartsWith("sch-consolation") && (model.Resource("SERAPH_SUMMON_TIMER") <= 0 || !model.Summons.Any(p => p.PetRow == 15 && p.State == "ready")))
        { reason = "Original required pet is not ready"; return P6SupportReadiness.Waiting; }
        if (entry.Step.Key == "sch-consolation-2" && world.Party.AllMembers().Count(m => !m.Dead && m.FindStatus(1917, source.GameObjectId) == null) < 3)
        { reason = "Previous native shields still cover the party"; return P6SupportReadiness.Waiting; }
        if (entry.Step.Key == "sch-indom" && !world.Party.AllMembers().Any(m => !m.Dead && m.MaxHealth > 0 && m.Health / (decimal)m.MaxHealth < .9m))
        { reason = "No injured recipient at this recovery window"; return now >= entry.Step.Until - .1f ? P6SupportReadiness.Skip : P6SupportReadiness.Waiting; }
        if (entry.Step.Flow > 0 && model.Resource("AETHERFLOW") < entry.Step.Flow && !(entry.Action == 3583 && model.Resource("RECITATION") > 0))
        { reason = "Reserved original Aetherflow/Recitation is unavailable"; return P6SupportReadiness.Waiting; }
        return P6SupportReadiness.Ready;
    }

    internal bool P6TemperanceMissing(SimWorld world)
    {
        if (!P6PlanClock(world, out var now) || now < 70f) return false;
        var entry = p6SupportEntries.First(e => e.Step.Key == "whm-temperance");
        var party = world.Party.AllMembers().ToArray();
        var until = world.Events.Elapsed + Math.Max(0, P6AkhMornSnapshots().Last() - now);
        return entry.State != P6SupportState.CommandConfirmed || !P6OwnerEligible(world, entry.Owner) ||
            party.Length != 8 || party.Any(m => m.Dead || !m.IsActive || m.Health == 0) ||
            entry.MitigationCoverage?.Invoke(until, party.Select(m => m.EntityId).ToArray()) != true;
    }

    internal bool P6CoreCoverageMissing(SimWorld world)
        => !P6PlanClock(world, out _) || (p6ObservedCastEndDeviation is { } deviation && MathF.Abs(deviation) > 1f ||
            p6SupportEntries.Any(e => e.Step.Key is "whm-bell" or "sch-soil" or "sch-seraph" or "sch-consolation-1" or "sch-consolation-2" or "sch-indom" && e.State == P6SupportState.Missed));

    internal int P6ReservedAetherflow(SimWorld world, SimCharacter source, CombatJobModelBridge? model = null)
    {
        if (!P6PlanClock(world, out var now)) return 0;
        if (now > 80.7f)
        {
            if (model == null || now > 157.7f) return 0;
            // A refill can occur at 87s and be unavailable at the 144.4s dive Soil.
            // Reserve only costs falling before the next usable refill, using the actual cooldowns.
            var refillAt = now + SecondsToSourceCooldown(model, "cd_AETHERFLOW") + 1.2;
            var soil = now <= 149f && now + SecondsToSourceCooldown(model, "cd_SACRED_SOIL") <= 149f && refillAt > 144.4f;
            var indom = now + SecondsToSourceCooldown(model, "cd_INDOMITABILITY") <= 157.7f && refillAt > 153.1f;
            return (soil ? 1 : 0) + (indom ? 1 : 0);
        }
        if (now < 60f)
        {
            if (model == null || model.Resource("AETHERFLOW") == 0) return 0;
            // A full-duty refill can land at 37s. Its 60s recast cannot fund Wroth Soil at 70.5s.
            var refill = model.Snapshot.GetProperty("cooldowns").EnumerateArray().FirstOrDefault(c => c.GetProperty("key").GetString() == "cd_AETHERFLOW");
            if (refill.ValueKind == System.Text.Json.JsonValueKind.Object &&
                (refill.GetProperty("stacks").GetInt32() > 0 || now + refill.GetProperty("nextStack").GetDouble() + 2.5 <= 70.5f)) return 0;
        }
        return p6SupportEntries.Where(e => ReferenceEquals(e.Owner?.Actor, source) &&
            e.State is P6SupportState.Planned or P6SupportState.Pending).Sum(e => e.Step.Flow);
    }

    internal float? P6NextPlannedHit(SimWorld world)
        => P6PlanClock(world, out var now) ? P6AkhMornImpacts().Prepend(DragonsongP6State.Wings1At + DragonsongActions.HallowedPlume.Timing.DamageDelay).Append(DragonsongP6State.Wings2At + DragonsongActions.HallowedPlume.Timing.DamageDelay).Where(t => t >= now).Select(t => (float?)(t - now)).FirstOrDefault() : null;

    internal void SkipP6Support(P6SupportEntry entry, string reason)
    { if (entry.State == P6SupportState.Planned) { entry.State = P6SupportState.Skipped; entry.Reason = reason; } }

    private void RetireP6SupportPlan()
    {
        p6PlanCancelled = true;
        p6SupportPath = null;
        p6EligiblePlayer = null;
        p6PlayerContext = null;
        foreach (var entry in p6SupportEntries.Where(e => e.State is P6SupportState.Planned or P6SupportState.Pending))
        { entry.State = P6SupportState.Missed; entry.Reason = "The phase plan ended"; }
    }

    internal P6SupportReservation? ReserveP6Support(SimWorld world, P6SupportEntry entry, double estimatedClip, Func<bool>? targetCurrent = null)
    {
        if (!P6PlanClock(world, out var now) || !p6SupportEntries.Contains(entry) || entry.State != P6SupportState.Planned ||
            now < entry.Step.From || now > entry.Step.Until || !P6RecipientCurrent(world, entry) || targetCurrent?.Invoke() == false || !P6OwnerEligible(world, entry.Owner) || !P6JobMatches(entry.Step, entry.Owner!.Actor) || p6SupportDragon is not { IsCurrent: true } dragon) return null;
        var revision = p6SupportRevision;
        var generation = PhaseGeneration;
        var context = world.DamageContext;
        entry.State = P6SupportState.Pending;
        entry.Context = context;
        entry.SubmittedAt = now;
        entry.EstimatedClip = estimatedClip;
        entry.Reason = "Reserved; native input confirmation is still pending";
        bool Current() => ReferenceEquals(Of(world), this) && SourceOwnsP6Healing && SourceOwnsActions && phase == "P6" &&
            PhaseGeneration == generation && p6SupportRevision == revision && world.DamageContext == context &&
            P6OwnerEligible(world, entry.Owner) && P6RecipientCurrent(world, entry) && targetCurrent?.Invoke() != false && P6JobMatches(entry.Step, entry.Owner!.Actor) && dragon.IsCurrent && !p6PlanCancelled && entry.State == P6SupportState.Pending &&
            P6PlanClock(world, out var clock) && clock <= entry.Step.Until;
        return new(entry, revision, dragon, context, Current);
    }

    internal void ResolveP6Support(SimWorld world, P6SupportReservation reservation, bool accepted, Func<bool> confirmed, Func<bool> failed)
    {
        var entry = reservation.Entry;
        if (reservation.Revision != p6SupportRevision || entry.State != P6SupportState.Pending) return;
        if (!accepted)
        {
            var retry = reservation.Current() && !failed();
            entry.State = retry ? P6SupportState.Planned : P6SupportState.Missed;
            entry.Reason = retry ? "Preparation cancelled before a confirmed source input; retry within its window" : "Input rejected or original plan owner retired";
            return;
        }
        entry.NativeConfirmed = confirmed;
        entry.NativeFailed = failed;
        P6PlanClock(world, out _);
    }
}
