using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

// Only encounter facts cross the room. The local decision code maps a role's
// assignment to its current job, target, cooldowns and resources.
public sealed record DragonsongAssignment(PartyRole Role, DragonsongFight.Move Move, uint Enemy, PartyRole? Target, float Until);
public readonly record struct DragonsongRoomPoint(float X, float Y, float Z)
{
    internal DragonsongRoomPoint(Vector3 point) : this(point.X, point.Y, point.Z) { }
    internal Vector3 Position() => new(X, Y, Z);
}
public sealed record DragonsongEyePermit(PartyRole Role, long Life, uint Enemy, long Grant);
public sealed record DragonsongRescueTarget(uint Ally, long Life, uint Caster, long CasterLife, ushort Recovery);
public sealed record DragonsongMeteorPlan(float Detonation, bool Acquiring, bool Pending, uint Damage, uint[] Covered,
    DragonsongRoomPoint? Ground, int Bars)
{
    internal bool SameAs(DragonsongMeteorPlan? other) => other != null &&
        (this with { Covered = other.Covered }) == other && Covered.SequenceEqual(other.Covered);
}
public sealed record DragonsongRoomPlan(string Phase, int Generation, float? LogZero, bool Preparing, bool Precast,
    float EarliestPull, float? PullAt, bool FixedPull, bool CeaseFire, bool ThordanReset, float? SoilUntil,
    bool UltimateEnd, float[]? FinalWindows, float? FinalDeadline, DragonsongAssignment[] Assignments)
{
    public bool WaitingForFormation { get; init; }
    public float? KnightsStartedAt { get; init; }
    public uint Surrendered { get; init; }
    public uint[] Steel { get; init; } = [];
    public DragonsongEyePermit[] Eyes { get; init; } = [];
    public DragonsongRescueTarget? Rescue { get; init; }
    public DragonsongMeteorPlan? Meteors { get; init; }
    public DragonsongRoomPoint? HolyGround { get; init; }
    public DragonsongRoomPoint[] Wroth { get; init; } = [];
    public float? ThordanEnd { get; init; }
    public float? NidhoggEnd { get; init; }
    public float? SecondGigaflare { get; init; }
    public float[]? Towers { get; init; }
    public float[]? Impacts { get; init; }
    public PartyRole? MeleeLimitBreak { get; init; }
    public uint ResistCaster { get; init; }
    public uint ResistAction { get; init; }
    public byte ResistSeats { get; init; }
    internal bool ShouldResist(PartyRole role) => (ResistSeats & (1 << (int)role)) != 0;

    private static bool SameTimes(float[]? first, float[]? second) =>
        ReferenceEquals(first, second) || first != null && second != null && first.AsSpan().SequenceEqual(second);

    internal bool SameAs(DragonsongRoomPlan? other) => other != null &&
        (this with { Assignments = other.Assignments, Steel = other.Steel, Eyes = other.Eyes, Wroth = other.Wroth,
            Meteors = other.Meteors, FinalWindows = other.FinalWindows, Towers = other.Towers, Impacts = other.Impacts }) == other &&
        SameTimes(FinalWindows, other.FinalWindows) && SameTimes(Towers, other.Towers) && SameTimes(Impacts, other.Impacts) &&
        (Meteors == null ? other.Meteors == null : Meteors.SameAs(other.Meteors)) &&
        Assignments.SequenceEqual(other.Assignments) && Steel.SequenceEqual(other.Steel) &&
        Eyes.SequenceEqual(other.Eyes) && Wroth.SequenceEqual(other.Wroth);
}

public sealed partial class DragonsongFight
{
    private bool crossedThordan;
    private readonly HashSet<DragonsongAssignment> submittedAssignments = [];
    internal bool RoomCeaseFire { get; private set; }
    internal bool RoomProjection { get; private set; }
    internal float? RoomKnightsStartedAt { get; private set; }
    internal SimEnemy? RoomSurrendered { get; private set; }
    internal DragonsongMeteorPlan? RoomMeteors { get; private set; }
    private readonly HashSet<SimEnemy> coveredMeteors = [];
    private PartyRole? roomMeleeLimitBreak;
    private readonly HashSet<SimEnemy> roomSteel = [];
    private readonly Dictionary<SimEnemy, DragonsongEyePermit> roomEyes = [];

    internal long? RoomEyeGrant(SimEnemy target) => roomEyes.GetValueOrDefault(target)?.Grant;

    internal DragonsongRescueTarget? RoomRescue()
    {
        if (Phase != "P4.5" || RescueRecipient is not { IsCurrent: true } ally) return null;
        if (RescueRecovery is { Source.IsCurrent: true, Status.IsActive: true } recovery &&
            ReferenceEquals(recovery.Target.Actor, ally.Actor))
            return new(ally.EntityId, ally.LifeRevision, recovery.Source.EntityId, recovery.Source.LifeRevision,
                recovery.Status.StatusId);
        return new(ally.EntityId, ally.LifeRevision, 0, 0, 0);
    }

    // The plan names the two original actors. Only the ordered status list can
    // establish the actual penalty, its provider and its remaining duration.
    private void FollowRescue(SimWorld world, DragonsongRescueTarget? rescue, Func<uint, SimEnemy?> enemy)
    {
        var recipient = RescueRecipient;
        var recovery = RescueRecovery;
        RescueRecipient = null;
        RescueRecovery = null;
        if (Phase != "P4.5" || rescue is not { Ally: > 0 } ||
            enemy(rescue.Ally) is not { BNpcBaseId: DragonsongConstants.BNpcBaseId.Haurchefant,
                SpawnConfig: { IsHostile: false, ProtectWithParty: true }, PacketSpawnPending: false } actor ||
            actor.LifeRevision != rescue.Life || actor.MaxHealth != CombatDsrRescueRules.Embedded.MaximumHealth) return;
        var ally = recipient is { IsCurrent: true } && ReferenceEquals(recipient.Actor, actor)
            ? recipient : ActionActorSnapshot.Capture(actor);
        if (ally == null) return;
        RescueRecipient = ally;
        if (rescue.Recovery == 0 || rescue.Caster == 0 ||
            !CombatDsrRescueRules.Embedded.ReceivedHealing.Any(r => r.StatusId == rescue.Recovery) ||
            enemy(rescue.Caster) is not { BNpcBaseId: DragonsongConstants.BNpcBaseId.SerZephirin } caster ||
            caster.LifeRevision != rescue.CasterLife ||
            actor.FindStatus(rescue.Recovery, default) is not { RoomObservation: true, RemainingTime: > 0 } status) return;
        if (recovery?.Matches(caster, actor, status) == true)
        {
            RescueRecovery = recovery;
            return;
        }
        if (ActionActorSnapshot.Capture(caster) is not { } source ||
            ally.Proxy is not ICombatStatusReadback reader || reader.ReadCombatStatuses() is not { } rows ||
            rows.Where(r => r.StatusId == status.StatusId).ToArray() is not [var row] ||
            row.SourceEntityId != status.SourceObject.ObjectId || row.Param != status.Stacks ||
            !float.IsFinite(row.RemainingTime) || row.RemainingTime is <= 0 or > 60.01f) return;
        RescueRecovery = new(world, source, ally, status);
    }

    // Only the encounter's current target and permit are relevant here. A
    // transition between mechanics on the same boss keeps its damage window.
    internal bool AcceptRoomDamage(SimWorld world, SimCharacter source, SimEnemy target, uint action,
        long? generation, long? grant)
    {
        if (generation != PhaseGeneration || !CombatAttackTarget.Available(target)) return false;
        var permission = QuoteOutgoingDamage(world, source, target, CombatDamageCategory.Direct, action);
        if (permission.State != CombatDamageAdmissionState.Allowed) return false;
        return Phase != "P4" || target.BNpcBaseId is not (DragonsongConstants.BNpcBaseId.LeftEye or DragonsongConstants.BNpcBaseId.RightEye)
            || grant == permission.PermitRevision;
    }

    internal SimEnemy? SelectRoomMeteor(SimWorld world, SimCharacter source, IEnumerable<SimEnemy> candidates, bool melee) =>
        RoomMeteors is { Acquiring: false } lane
            ? P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensAi.SelectMeteor(world, source, candidates, melee,
                coveredMeteors.Contains, lane.Damage, lane.Pending, Math.Max(0, lane.Detonation - world.Events.Elapsed))
            : null;

    internal LimitBreakAim? RoomMeteorLimitBreak(SimWorld world, SimCharacter actor)
    {
        if (RoomMeteors is not { Pending: true, Ground: { } ground, Bars: >= 1 and <= 3 } plan ||
            !ReferenceEquals(actor, AutomaticPartyMember(world, PartyRole.CasterDps)) ||
            world.Party.LimitBreak.BotUsageDisabled ||
            !(Vector3.Distance(actor.Position, ground.Position()) <= SimParty.CasterLimitBreakRange)) return null;
        var action = Core.UserActions.LimitBreakHandler.ActionId(actor.Proxy?.ClassJob ?? 0, plan.Bars);
        if (!Core.UserActions.LimitBreakHandler.IsCasterDamage(action) || Natives.Data.Action(action) is not { } row ||
            !(world.Events.Elapsed + row.CastSeconds + DragonsongLimitBreak.CasterDelay(action) < plan.Detonation)) return null;
        var circle = new AoeQuery(action, new Placement(ground.Position(), 0));
        return coveredMeteors.Count(e => e.IsAlive() && e.Targetable && circle.SignedDistance(e.Position) <= e.HitboxRadius) is 3 or 4
            ? new(Ground: ground.Position(), RequiredBars: plan.Bars) : null;
    }

    private IEnumerable<DragonsongEyePermit> RoomEyePermits(SimWorld world)
    {
        if (Phase != "P4" || EyeSouls == null) yield break;
        foreach (var eye in world.Children.OfType<SimEnemy>().Where(e => e.IsAlive() &&
            e.BNpcBaseId is DragonsongConstants.BNpcBaseId.LeftEye or DragonsongConstants.BNpcBaseId.RightEye))
        foreach (var (role, member) in world.Party.FilledSlots())
        {
            if (Plugin.Multiplayer?.RemoteCombatSeat(member) != true || !member.IsAlive()) continue;
            var decision = QuoteOutgoingDamage(world, member, eye, CombatDamageCategory.Direct);
            if (decision.State == CombatDamageAdmissionState.Allowed)
                yield return new(role, member.LifeRevision, eye.EntityId, decision.PermitRevision);
        }
    }

    private CombatDamageAdmissionDecision? RoomDamagePermission(SimWorld world, SimCharacter source, SimCharacter target,
        CombatDamageCategory category)
    {
        if (!RoomProjection || target is not SimEnemy enemy) return null;
        if (Phase == "P1" && roomSteel.Contains(enemy))
            return new(CombatDamageAdmissionState.Denied, "Host confirmed knight invincibility.", "DSR.P1.Steel");
        if (Phase != "P4" || enemy.BNpcBaseId is not (DragonsongConstants.BNpcBaseId.LeftEye or DragonsongConstants.BNpcBaseId.RightEye))
            return null;
        if (ReferenceEquals(source, world.Party.Player) && roomEyes.TryGetValue(enemy, out var permit) && permit.Life == source.LifeRevision)
            return new(CombatDamageAdmissionState.Allowed, "Host confirmed soul for this eye and life.", "DSR.P4.Soul", permit, permit.Grant);
        return new(category is CombatDamageCategory.PeriodicTick or CombatDamageCategory.Pet
            ? CombatDamageAdmissionState.Unresolved : CombatDamageAdmissionState.Denied, "No current soul for this eye.", "DSR.P4.Soul");
    }

    internal DragonsongRoomPlan RoomPlan(SimWorld world)
    {
        byte resistSeats = 0;
        if (knockbackObservation is { } watch)
            foreach (var (role, _) in world.Party.FilledSlots())
                if (watch.Includes(role)) resistSeats |= (byte)(1 << (int)role);
        var assignments = new List<DragonsongAssignment>();
        foreach (var entry in due)
        {
            if (!float.IsFinite(entry.Until) || entry.Until < world.Events.Elapsed || entry.Valid?.Invoke() == false) continue;
            var role = entry.AssignedRole ?? entry.Candidates().FirstOrDefault(b => b.AiEnabled || b.SimulatedWalk?.AssignToOwner == true)?.Role;
            if (role == null || world.Party.Get(role.Value) is not SimPartyNpc { SimulatedWalk.AssignToOwner: true }) continue;
            assignments.Add(new(role.Value, entry.Move, entry.Boss()?.EntityId ?? 0, (entry.Target() as ISimPartyMember)?.Role, entry.Until));
        }
        return new(Phase, PhaseGeneration, UsesScheduledP6Clock || UsesScheduledP1Clock ? scheduledLogZero ?? logZero : logZero,
            P1Preparing || P2Preparing, OpeningPrecast, earliestPull, pullAt, fixedOpeningTime, DragonsongPartyCombat.CeaseFire(world),
            crossedThordan, SoilReserved(world) ? soilHeld?.Until : null, UltimateEndSupportPlanned, finalRaidWindows,
            finalOutputDeadline, assignments.ToArray())
        {
            WaitingForFormation = WaitingForOpeningFormation,
            KnightsStartedAt = RoomProjection ? RoomKnightsStartedAt :
                (world.SimEvents.Listener as DragonsongRun)?.Opening is P1Knights.DragonsongP1KnightsScenario knights
                    ? knights.StartedAt : null,
            Surrendered = Progression?.SurrenderedActor?.EntityId ?? 0,
            Steel = p1Steel.Where(pair => P1SteelCurrent(pair.Value)).Select(pair => pair.Key.EntityId).ToArray(),
            Eyes = RoomEyePermits(world).ToArray(),
            Rescue = RoomRescue(),
            Meteors = MeteorStrategy?.RoomPlan(world),
            HolyGround = P1HolyTwoGround(world) is { } holy ? new(holy) : null,
            Wroth = CurrentP6SupportPath(world).Select(point => new DragonsongRoomPoint(point)).ToArray(),
            ThordanEnd = ThordanEnrageReleaseAt,
            NidhoggEnd = NidhoggEnrageReleaseAt,
            SecondGigaflare = SecondGigaflareAt,
            Towers = finalTowerCasts,
            Impacts = finalImpacts,
            MeleeLimitBreak = (FinalLimitBreakUser(world) as ISimPartyMember)?.Role,
            ResistCaster = knockbackObservation?.Caster ?? 0,
            ResistAction = knockbackObservation?.Action ?? 0,
            ResistSeats = resistSeats,
        };
    }

    internal static void FollowRoomPlan(SimWorld world, DragonsongRoomPlan plan, Func<uint, SimEnemy?> enemy)
    {
        if (plan.Generation < 0 || string.IsNullOrEmpty(plan.Phase) || plan.Assignments is not { Length: <= 64 } ||
            plan.KnightsStartedAt is { } start && !float.IsFinite(start) ||
            plan.FinalWindows is { Length: > 16 } || plan.Towers is { Length: > 16 } || plan.Impacts is { Length: > 256 } ||
            plan.Steel is not { Length: <= 2 } || plan.Eyes is not { Length: <= 16 } || plan.Wroth is not { Length: 0 or 4 } ||
            plan.Meteors is { Covered: not { Length: <= 16 } } ||
            world.Party.Player is not { } player) return;
        var view = Of(world);
        if (view != null && (!view.RoomProjection || view.PhaseGeneration > plan.Generation ||
            view.PhaseGeneration == plan.Generation && view.Phase != plan.Phase)) return;
        if (view == null || view.PhaseGeneration != plan.Generation)
        {
            if (DragonsongNumbers.For(plan.Phase, view) is not DragonsongFight next) return;
            world.SimEvents.SetDamageContext(plan.Phase);
            view = next;
            world.Numbers = view;
            view.RoomProjection = true;
            view.PhaseGeneration = plan.Generation;
            view.submittedAssignments.Clear();
            view.SourceOwnsActions = view.SourceOwnsP1Support = view.SourceOwnsP6Healing = true;
        }
        view.ThordanOpeningPending |= plan.ThordanReset && !view.crossedThordan;
        view.crossedThordan = plan.ThordanReset;
        view.RoomKnightsStartedAt = plan.KnightsStartedAt;
        view.logZero = view.scheduledLogZero = plan.LogZero;
        view.P1Preparing = plan.Preparing && plan.Phase == "P1";
        view.P2Preparing = plan.Preparing && plan.Phase == "P2";
        view.WaitingForOpeningFormation = plan.WaitingForFormation;
        view.OpeningPrecast = plan.Precast;
        view.earliestPull = plan.EarliestPull;
        view.pullAt = plan.PullAt;
        view.fixedOpeningTime = plan.FixedPull;
        view.RoomCeaseFire = plan.CeaseFire;
        view.RoomSurrendered = plan.Surrendered != 0 ? enemy(plan.Surrendered) : null;
        view.FollowRescue(world, plan.Rescue, enemy);
        view.RoomMeteors = plan.Phase == "P5" ? plan.Meteors : null;
        view.coveredMeteors.Clear();
        if (view.RoomMeteors is { } lane)
        {
            foreach (var id in lane.Covered)
                if (enemy(id) is { } meteor) view.coveredMeteors.Add(meteor);
        }
        view.roomSteel.Clear();
        foreach (var id in plan.Steel)
            if (enemy(id) is { } knight) view.roomSteel.Add(knight);
        view.roomEyes.Clear();
        foreach (var permit in plan.Eyes)
            if (permit != null && permit.Role == player.Role && permit.Life == player.LifeRevision && enemy(permit.Enemy) is { } eye)
                view.roomEyes[eye] = permit;
        if (plan.HolyGround is { } holy) view.BindP1HolyTwoGround(world, holy.Position());
        else view.p1HolyTwoGround = null;
        if (plan.Wroth.Length == 4) view.BindP6SupportPath(world, plan.Wroth.Select(point => point.Position()).ToArray());
        else view.p6SupportPath = null;
        view.ThordanEnrageReleaseAt = plan.ThordanEnd;
        view.NidhoggEnrageReleaseAt = plan.NidhoggEnd;
        view.SecondGigaflareAt = plan.SecondGigaflare;
        view.finalImpacts = plan.Impacts;
        view.finalTowerCasts = plan.Towers;
        view.roomMeleeLimitBreak = plan.MeleeLimitBreak;
        view.knockbackObservation = plan.ResistCaster != 0 && plan.ResistAction != 0
            ? new(plan.ResistCaster, plan.ResistAction, world.DamageContext, plan.Generation, plan.ShouldResist) : null;
        view.soilHeld = plan.SoilUntil is { } until ? (until, plan.Generation) : null;
        view.UltimateEndSupportPlanned = plan.UltimateEnd;
        view.finalRaidWindows = plan.FinalWindows;
        view.finalOutputDeadline = plan.FinalDeadline;
        view.due.Clear();
        view.submittedAssignments.RemoveWhere(item => item.Until < world.Events.Elapsed);
        foreach (var item in plan.Assignments)
        {
            if (item == null || item.Role != player.Role || !Enum.IsDefined(item.Move) || !float.IsFinite(item.Until) || item.Until < world.Events.Elapsed ||
                view.submittedAssignments.Contains(item) || item.Target is { } role && !Enum.IsDefined(role)) continue;
            view.due.Add(new(() => [], item.Move, () => item.Enemy != 0 ? enemy(item.Enemy) : null,
                () => item.Target is { } target ? world.Party.Get(target) : null, item.Until, AssignedRole: item.Role, RoomAssignment: item));
        }
    }
}
