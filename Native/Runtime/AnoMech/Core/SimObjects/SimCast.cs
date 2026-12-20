using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace AnoMech.Core.SimObjects;

// A caster's server-shaped cast packets: the ActorCast that raises the bar and omen, the
// ActionEffect that plays the release, and the interrupt. Holds the animation lock that roots
// the caster after a release. Positions in and out are scenario-local; they go world-space only
// at the proxy.
public sealed class SimCast : ISimObject
{
    private readonly SimCharacter parent;
    private readonly Coordinates coordinates;

    private float remainingAnimationLock;

    public bool IsCasting => parent.Proxy?.IsCasting ?? false;

    // Read live from CastInfo against the bar's own length.
    public float Progress
    {
        get
        {
            if (parent.Proxy is not { Exists: true } chara || Total <= 0f) return 0f;
            return Math.Clamp(chara.CurrentCastTime / Total, 0f, 1f);
        }
    }

    public uint ActionId { get; private set; }
    public long Revision { get; private set; }
    public Guid? ActionExecutionId { get; private set; }
    public float Total { get; private set; }
    public float OmenDelay { get; private set; }
    // Absolute, with any omen offset already folded in.
    public float Rotation { get; private set; }
    public Vector3? TargetLocation { get; private set; }
    public GameObjectId? TargetId { get; private set; }

    // True while the cast bar is up or the release animation is still playing. A following boss
    // roots itself while busy so the action animation finishes in place instead of sliding.
    public bool IsBusy => IsCasting || remainingAnimationLock > 0f;

    // Owned and ticked by its SimCharacter, never reaped by liveness.
    public bool IsActive => true;

    internal void BeginActionExecution(Guid executionId) => ActionExecutionId = executionId;

    internal SimCast(SimCharacter parent, Coordinates coordinates)
    {
        this.parent = parent;
        this.coordinates = coordinates;
    }

    public void NativeCast(uint actionId, ActionType actionType, float omenDelay, float castTime, bool interruptible, float? rotation = null, Vector3? position = null, GameObjectId? targetId = null, GameObjectId? ballistaId = null)
    {
        Revision++;
        var castRotation = rotation ?? parent.Rotation;
        var cast = new ActorCastData(
            actionId, actionType, castTime, omenDelay, interruptible,
            castRotation, coordinates.ToGlobal(position ?? parent.Position), targetId, ballistaId);
        // A caster spawned this frame has no client object for a few frames, and the proxy drops a cast
        // sent before it: no bar, no omen, and AIs reading the cast never see it (P2 Sanctity II's towers
        // in game, 2026-11-13). Hold it until the object is there.
        if (parent.Proxy is { Exists: false }) pendingCast = (cast, FightClock, 0f);
        else { pendingCast = null; parent.Proxy?.ReceiveActorCast(cast); }

        ActionId = actionId;
        Total = castTime;
        OmenDelay = omenDelay;
        Rotation = castRotation;
        TargetLocation = position;
        TargetId = targetId;
    }

    // Returns the global sequence the targets' EffectResults name; 0 when nothing was sent.
    public uint NativeActionEffect(uint actionId, float animationLock, ushort spellId, byte animationVariation, ActionType actionType, byte flags, float? rotation = null, Vector3? position = null, GameObjectId? animationTargetId = null, IReadOnlyList<ActionEffectTarget>? targets = null, GameObjectId? ballistaId = null, ushort sourceSequence = 0)
    {
        if (parent.Proxy is not { Exists: true } chara) return 0;

        var effectRotation = rotation ?? parent.Rotation;
        var sequence = chara.ReceiveActionEffect(new ActionEffectData(
            actionId, actionType, animationLock, spellId, animationVariation, flags,
            effectRotation, coordinates.ToGlobal(position ?? Vector3.Zero),
            animationTargetId, targets, ballistaId, sourceSequence));

        if (sequence != 0) remainingAnimationLock = animationLock;
        return sequence;
    }

    public void Cancel(CastCancelReason reason, bool presented = true)
    {
        Revision++;
        ActionExecutionId = null;
        pendingCast = null;
        if (presented) parent.ActorControl.CancelCast(ActionId, reason);
    }

    // A cast waiting for its caster's client object: when it was asked for on the fight clock (when there is
    // one), and how long it has waited by frame time otherwise. The clock matters: a cast fired by a scheduled
    // event lands after the clock moved for the frame, and the same frame's Tick must not count that frame.
    private (ActorCastData Cast, float? AskedAt, float Waited)? pendingCast;
    private static float? FightClock => Plugin.Game?.Events.Elapsed;
    // Under this much bar left, a late cast is not worth showing.
    private const float LateCastMinimum = .1f;

    public void Tick(float deltaSeconds)
    {
        if (remainingAnimationLock > 0f)
            remainingAnimationLock = MathF.Max(0f, remainingAnimationLock - deltaSeconds);
        if (pendingCast is not { } pending) return;
        var waited = pending.AskedAt is { } askedAt && FightClock is { } now
            ? MathF.Max(0f, now - askedAt)
            : pending.Waited + deltaSeconds;
        var left = pending.Cast.CastTime - waited;
        if (left < LateCastMinimum) { pendingCast = null; return; }
        if (parent.Proxy is not { Exists: true } proxy) { pendingCast = (pending.Cast, pending.AskedAt, waited); return; }
        // The bar still ends when the sim resolves it.
        pendingCast = null;
        proxy.ReceiveActorCast(pending.Cast with { CastTime = left, OmenDelay = MathF.Max(0f, pending.Cast.OmenDelay - waited) });
    }

    // Between runs of one zone stay the member stays spawned: a bar a source model (not the party's
    // handler) left up, the release lock and a held cast go with the run.
    internal void EndRun()
    {
        remainingAnimationLock = 0f;
        pendingCast = null;
        ActionExecutionId = null;
        if (parent is not SimPlayer && parent.Proxy is { Exists: true, IsCasting: true } chara)
        {
            Revision++;
            parent.ActorControl.CancelCast(chara.CastActionId, CastCancelReason.Silent);
        }
    }

    // Character::Terminate's scheduler teardown crashes on a still-live cast timeline
    // (C0000005 at TimelineGroup.PlayAction), so the cast is called off before the despawn.
    public void Despawn()
    {
        if (parent.Proxy is { IsCasting: true } chara)
            parent.ActorControl.CancelCast(chara.CastActionId, CastCancelReason.Silent);
    }
}
