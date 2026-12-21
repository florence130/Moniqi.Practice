using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Scenarios.Dragonsong.P2UltimateEnd;

public sealed class DragonsongP2UltimateEndMoguAi : IScenarioAi<DragonsongP2UltimateEndState>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    private sealed class Swing(SimEnemy caster, bool rightFirst)
    {
        public readonly SimEnemy Caster = caster;
        public readonly IBattleCharaProxy? Proxy = caster.Proxy;
        public readonly long Life = caster.LifeRevision;
        public readonly long Revision = caster.Casting.Revision;
        public readonly Guid? Execution = caster.Casting.ActionExecutionId;
        public readonly Vector3 Origin = Flat(caster.Position);
        public readonly float Facing = caster.Casting.Rotation;
        public readonly float[] Offsets = DragonsongP2UltimateEndScenario.SwingOffsets(rightFirst);
        public float Remaining;
        public bool BarFinished;
        public bool Released;
        public int Resolved;
    }

    private const float Close = 2.5f;
    private const float InFront = 5f;
    internal static readonly Vector3 GatherAtA = DragonsongP2UltimateEndState.ThordanReturnSpot + Vector3.UnitZ * InFront;
    private readonly Dictionary<SimCharacter, (long Life, Vector3 Destination)> orders = [];
    private readonly HashSet<Guid> resolved = [];
    private SimWorld world = null!;
    private DamageEventContext context = null!;
    private Swing? swing;
    private bool active;
    private bool observedSwing;

    public void Run(DragonsongP2UltimateEndState state, SimWorld world)
    {
        if (active) End();
        this.world = world;
        context = world.DamageContext;
        active = true;
        swing = null;
        observedSwing = false;
        resolved.Clear();
        world.Teaching.Explain(0, DragonsongP2UltimateEndState.RaidwideAt + 1f, "万物终结 · 集合", "骑神固定在北侧返场。",
            _ => "末塔判定后全队去 A 点集合，准备群盾和减伤。", _ => GatherAtA);
    }

    public void End()
    {
        foreach (var member in orders.Keys.ToArray()) RetireOrder(member);
        active = false;
        swing = null;
        resolved.Clear();
    }

    public void Tick(DragonsongP2UltimateEndState state, SimWorld world, float delta)
    {
        if (!active || !ReferenceEquals(this.world, world)) return;
        if (world.DamageContext != context) { End(); return; }
        foreach (var (member, order) in orders.ToArray())
            if (!Driven(member) || member.LifeRevision != order.Life) RetireOrder(member);
        ObserveCast(delta);
        Vector3? destination = swing is { } current
            ? current.Origin + Forward(current.Facing - current.Offsets[current.Resolved == 0 ? 1 : 0] * MathF.PI / 180f) * Close
            : observedSwing ? null : BeforeSwing();
        if (destination is not { } normalSpot) return;
        var sourceParty = DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true };
        foreach (var member in world.Party.AllMembers())
        {
            if (!Driven(member)) continue;
            var caster = sourceParty && member is SimPartyNpc castingNpc && world.Party.SwapJobSeat(castingNpc.Role) is PartyRole.CasterDps or PartyRole.RegenHealer or PartyRole.ShieldHealer;
            var at = normalSpot;
            if (sourceParty && swing is { } bossSwing && (member is SimPlayer || caster))
                at = bossSwing.Origin + (normalSpot - bossSwing.Origin) * .5f;
            if (sourceParty && member is SimPlayer && swing is { Resolved: 0 } first)
                at = first.Origin + Forward(first.Facing - MathF.PI) * (Close * .5f);
            var distance = Vector3.Distance(Flat(member.Position), at);
            var precise = sourceParty && (member is SimPlayer || caster && swing != null);
            var tolerance = precise ? .2f : .15f;
            if (distance <= tolerance || member.MoveDestination is { } previous && Vector3.Distance(previous, at) < .1f) continue;
            var sprint = swing is { Resolved: 0, BarFinished: false } waiting && waiting.Remaining - .3f < distance / AiManager.RunSpeed ||
                sourceParty && swing == null && member is SimPlayer && DragonsongPartyCombat.MeleeOrTank(member) && distance > 10f;
            var speed = AiManager.TravelSpeed(world, member, distance, sprint);
            if (precise)
                member.MovePreciselyTo(at, speed, tolerance);
            else member.MoveTo(at, speed);
            if (caster && swing is { Resolved: 0, BarFinished: false } cast && member.MoveDestination != null)
            {
                member.CastMoveDeadline = world.Events.Elapsed + cast.Remaining;
                member.CastMoveSpeed = AiManager.RunSpeed;
                if (member.Casting.IsCasting)
                    member.TryPauseNavigationForCast(world.Events.Elapsed, member.Casting.Total * (1 - member.Casting.Progress));
            }
            orders[member] = (member.LifeRevision, at);
        }
    }

    public void Observe(ActionReleased released)
    {
        if (!OwnedSwing() || swing is not { } current || !ReferenceEquals(released.Caster, current.Caster)
            || released.ExecutionId != current.Execution || released.Sequence == 0
            || released.Action.ActionId != current.Caster.Casting.ActionId) return;
        current.Released = true;
    }

    public void Observe(ActionResolved snapshot)
    {
        if (!OwnedSwing() || swing is not { Released: true, Resolved: < 3 } current
            || snapshot.Action.ActionId != ActionId.BroadSwingAoe
            || snapshot.Caster is not SimEnemy { BNpcBaseId: BNpcBaseId.Helper, IsActive: true } helper
            || !helper.IsAlive() || snapshot.ExecutionId is not { } execution || execution == Guid.Empty
            || Vector3.Distance(Flat(snapshot.Origin.Position), current.Origin) > .2f) return;
        var expected = current.Facing - current.Offsets[current.Resolved] * MathF.PI / 180f;
        if (MathF.Abs(MathF.IEEERemainder(snapshot.Origin.Rotation - expected, MathF.Tau)) > .04f
            || !resolved.Add(execution)) return;
        current.Resolved++;
    }

    private void ObserveCast(float delta)
    {
        var caster = world.Children.OfType<SimEnemy>().FirstOrDefault(actor => actor.BNpcBaseId == BNpcBaseId.KingThordan
            && actor.IsActive && actor.IsAlive() && actor.Casting.Total > 0
            && actor.Proxy is { Exists: true, IsCasting: true } bar && bar.CastActionId == actor.Casting.ActionId
            && bar.CastActionId is ActionId.BroadSwingRightLeft or ActionId.BroadSwingLeftRight);
        if (caster is not null)
        {
            if (swing is null || !ReferenceEquals(swing.Caster, caster) || swing.Revision != caster.Casting.Revision
                || swing.Execution != caster.Casting.ActionExecutionId || swing.Life != caster.LifeRevision)
            {
                RetireSwing();
                swing = new(caster, caster.Proxy!.CastActionId == ActionId.BroadSwingRightLeft);
                observedSwing = true;
            }
            swing.Remaining = MathF.Max(0, caster.Casting.Total - caster.Proxy!.CurrentCastTime);
        }
        if (swing is not { } current) return;
        if (!OwnedSwing()) { RetireSwing(); return; }
        if (!current.BarFinished && current.Caster.Proxy is not { IsCasting: true })
        {
            if (current.Remaining > delta + .1f) { RetireSwing(); return; }
            current.BarFinished = true;
        }
    }

    private bool OwnedSwing() => active && world.DamageContext == context && swing is { } current
        && current.Caster.IsActive && current.Caster.IsAlive() && current.Caster.LifeRevision == current.Life
        && ReferenceEquals(current.Caster.Proxy, current.Proxy) && current.Proxy is { Exists: true }
        && current.Caster.Casting.Revision == current.Revision && current.Caster.Casting.ActionExecutionId == current.Execution;

    private void RetireSwing()
    {
        foreach (var member in orders.Keys.ToArray()) RetireOrder(member);
        swing = null;
    }

    private void RetireOrder(SimCharacter member)
    {
        if (!orders.Remove(member, out var order)) return;
        if (member.LifeRevision == order.Life && member.MoveDestination is { } destination
            && Vector3.Distance(destination, order.Destination) < .01f) member.StopMoving();
    }

    private Vector3 BeforeSwing()
    {
        var thordan = world.Children.OfType<SimEnemy>().FirstOrDefault(actor => actor.BNpcBaseId == BNpcBaseId.KingThordan
            && actor.IsActive && actor.IsAlive() && (actor.Targetable ||
                DragonsongFight.Of(world) is { Phase: "P2", UltimateEndSupportPlanned: true }));
        if (thordan is null) return new Vector3(0, 0, -4);
        var at = Flat(thordan.Position);
        if (at.Length() <= InFront + 1f) return new Vector3(0, 0, -4);
        return at - Vector3.Normalize(at) * InFront;
    }

    private bool Driven(SimCharacter member) => member.IsAlive() && world.Party.IsBotDriven(member)
        && member is not SimPartyNpc { NavigationEnabled: false };
    private static Vector3 Forward(float rotation) => new(MathF.Sin(rotation), 0, MathF.Cos(rotation));
    private static Vector3 Flat(Vector3 position) => new(position.X, 0, position.Z);
}
