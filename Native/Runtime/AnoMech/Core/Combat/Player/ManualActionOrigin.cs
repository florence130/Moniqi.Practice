#nullable enable
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat.Player;

// A raise is addressed to a particular death. An entity ID alone also survives
// resurrection, proxy replacement and reuse by the next pull.
internal readonly record struct ManualActorLife(SimCharacter Actor, IBattleCharaProxy Proxy, uint EntityId,
    ulong GameObjectId, long LifeRevision, bool Dead)
{
    internal static ManualActorLife? Capture(SimCharacter actor, bool dead = false) =>
        actor.IsActive && actor.Dead == dead && actor.Proxy is { Exists: true } proxy
            ? new(actor, proxy, proxy.EntityId, proxy.GameObjectId.Id, actor.LifeRevision, dead) : null;

    internal bool IsCurrent => Actor.IsActive && Actor.Dead == Dead && Actor.LifeRevision == LifeRevision &&
        ReferenceEquals(Actor.Proxy, Proxy) && Proxy.Exists && Proxy.EntityId == EntityId && Proxy.GameObjectId.Id == GameObjectId;
}

internal sealed record ManualActionOrigin(SimWorld World, DamageEventContext Context, ManualActorLife Source, ManualActorLife Target,
    Vector3? QueuedGround = null)
{
    internal static ManualActionOrigin? Capture(SimWorld world, SimCharacter actor, SimCharacter target, bool resurrection) =>
        ManualActorLife.Capture(actor) is { } source && ManualActorLife.Capture(target, resurrection) is { } recipient
            ? new(world, world.DamageContext, source, recipient) : null;

    internal bool WindowCurrent => World.DamageContext == Context;
    internal ManualActionOrigin EnterEncounter() =>
        Target.Actor is ISimPartyMember seat && ReferenceEquals(World.Party.Get(seat.Role), Target.Actor)
            ? this with { Context = World.DamageContext } : this;
    internal bool CanRelease => WindowCurrent && Source.IsCurrent && Target.IsCurrent &&
        !Source.Actor.ActionsLocked && !Source.Actor.ResurrectionActionLocked;
}
