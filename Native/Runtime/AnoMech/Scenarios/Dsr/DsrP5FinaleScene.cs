using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;
using static AnoMech.Scenarios.Dsr.DsrArena;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrP5FinaleScene : DsrP5HeavensScene
{
    private readonly Dictionary<(int Action, int Slot), SimEnemy> carriers = [];
    private readonly Dictionary<int, SimEnemy> chainCarriers = [];
    private readonly HashSet<Cue> chainAttempts = [];
    private readonly List<object> chainDeliveries = [];
    private bool meteorScheduled;
    private float? gazeCastAt, gazeAt, knockbackAt, fireAt, meteorAt;

    internal object Capture() => new
    {
        SpawnAt,
        AppearAt,
        GazeCastAt = gazeCastAt,
        GazeAt = gazeAt,
        KnockbackAt = knockbackAt,
        HeavensflameAt = fireAt,
        MeteorAt = meteorAt,
        RetireAt,
        Retired,
        MeteorScheduled = meteorScheduled,
        NativeBarActions = Bars.Order().ToArray(),
        Actors = CaptureActors(),
        Carriers = carriers.Select(p => new { ActionId = p.Key.Action, Slot = p.Key.Slot, p.Value.EntityId, Active = p.Value.IsActive }).ToArray(),
        HolyChainCarriers = chainCarriers.Select(p => new { Slot = p.Key, p.Value.EntityId, Active = p.Value.IsActive }).ToArray(),
        HolyChainAttempts = chainDeliveries.ToArray(),
        Sources = CaptureSources()
    };

    protected override bool ReadTiming(DsrEncounter encounter, float start)
    {
        var events = encounter.Timeline;
        gazeCastAt = events.FirstOrDefault(e => e.ActionId == 25552 && e.Kind == "CastStart")?.At;
        gazeAt = events.FirstOrDefault(e => e.Component == "P5DeathOfTheHeavensGaze" && e.Name == "Gaze")?.At;
        knockbackAt = events.FirstOrDefault(e => e.Component == "P5DeathOfTheHeavensHeavensflame" && e.Name == "Knockback")?.At;
        fireAt = events.FirstOrDefault(e => e.Component == "P5DeathOfTheHeavensHeavensflame" && e.Name == "Playstation resolve")?.At;
        meteorAt = events.FirstOrDefault(e => e.Component == "P5DeathOfTheHeavensMeteorCircle")?.At;
        if (gazeCastAt == null || gazeAt == null || knockbackAt == null || fireAt == null || meteorAt == null)
            return false;
        var spawn = start + 27.5f;
        SetLifetime(start, spawn, spawn + .1f);
        return true;
    }

    protected override void Spawn(DsrEncounter encounter, SimWorld world)
    {
        var bearing = MathF.Atan2(0f, -16f);
        SpawnKnight(world, 0x313B, bearing + MathF.PI / 2);
        SpawnKnight(world, 0x315F, bearing + MathF.PI);
        SpawnBody(world, 0x313A, Vector3.Zero, 0, "DSR P5 final knight allocation failed");
        for (var slot = 0; slot < 8; slot++)
            SpawnCarrier(world, 25311, slot, 3642, Vector3.Zero);
        SpawnCarrier(world, 25553, -1, 3632, Vector3.Zero);
        SpawnCarrier(world, 25554, -1, 3632, Position(encounter.GazeEyePosition));
        for (var slot = 0; slot < 8; slot++)
            if (SpawnHelper(world, 3632, Vector3.Zero, "DSR P5 Holy Chain carrier allocation failed") is { } actor)
                chainCarriers.Add(slot, actor);
    }

    private void SpawnKnight(SimWorld world, uint oid, float angle)
    {
        var point = new Vector3(9 * MathF.Sin(angle), 0, -9 * MathF.Cos(angle));
        SpawnBody(world, oid, point, MathF.Atan2(-point.X, -point.Z), "DSR P5 final knight allocation failed");
    }

    private void SpawnCarrier(SimWorld world, int action, int slot, uint name, Vector3 point)
    {
        if (SpawnHelper(world, name, point, "DSR P5 final carrier allocation failed") is { } actor)
            carriers.Add((action, slot), actor);
    }

    protected override void UpdateActors(float now)
    {
        if (ReadyBody(0x313B, now, 25310, false) is { } gaze)
            UpdateGaze(gaze, now);
        if (ReadyBody(0x315F, now, 27543, true) is { } meteor)
            StartMeteor(meteor, now);
        if (ReadyBody(0x313A, now, 25308, false) is { } knockback)
            StartBar(knockback, 25308, knockbackAt!.Value, now);
    }

    private void UpdateGaze(SimEnemy actor, float now)
    {
        var seconds = Natives.Data.Action(25310)?.CastSeconds ?? 0;
        var remaining = gazeCastAt!.Value + seconds - now - CastSpec.ActionEffectOffset;
        if (!Bars.Contains(25310) && seconds > 0 && now >= gazeCastAt && remaining > 0)
            SubmitBar(actor, 25310, remaining);
        if (now >= fireAt)
            CancelNative(actor, 25310);
    }

    private void StartMeteor(SimEnemy actor, float now)
    {
        if (meteorScheduled)
            return;
        var seconds = Natives.Data.Action(27543)?.CastSeconds ?? 0;
        var remaining = meteorAt!.Value - now - CastSpec.ActionEffectOffset;
        if (seconds <= 0 || now < meteorAt - seconds || remaining <= 0)
            return;
        CastVisual(actor, 27543, remaining);
        meteorScheduled = true;
        Bars.Add(27543);
    }

    protected override bool InScope(Hazard hazard) => hazard.ActionId switch
    {
        25308 => ResolvesAt(hazard, knockbackAt),
        25311 => ResolvesAt(hazard, fireAt),
        25553 or 25554 => ResolvesAt(hazard, gazeAt),
        _ => false
    };

    protected override SimEnemy? SourceFor(Hazard hazard) => hazard.ActionId switch
    {
        25308 => Bodies.GetValueOrDefault(0x313Au),
        25311 => carriers.GetValueOrDefault((hazard.ActionId, hazard.TargetSlot)),
        _ => carriers.GetValueOrDefault((hazard.ActionId, -1))
    };

    protected override bool UsesGroundTarget(Cue cue) => cue.Kind == "Resolve" && cue.ActionId != 25311;

    internal bool PresentHolyChain(Cue cue, SimWorld world, EnemyAction action)
    {
        if (cue.Kind != "HolyChainFailure" || cue.ActionId != 25312)
            return false;
        if (!chainAttempts.Add(cue))
            return true;
        var source = chainCarriers.GetValueOrDefault(cue.TargetSlot);
        var target = world.Party.Get(cue.TargetSlot);
        var ready = !Retired && fireAt != null && RetireAt != null && cue.At >= fireAt && cue.At < RetireAt && cue.SourceActorOID == 0x233C &&
            action.ActionId == 25312 && Natives.Data.Action(25312) is { CastSeconds: 0 } &&
            cue.ResolvedHitSlots is { Length: 1 } hits && hits[0] == cue.TargetSlot &&
            source is { BNpcBaseId: 0x233C, IsActive: true, Dead: false, Health: > 0, Proxy: { Exists: true } } && target is { IsActive: true, Dead: false, Health: > 0, Proxy: { Exists: true } };
        var submitted = false;
        try
        {
            if (!ready)
                return true;
            source!.SetPosition(new Placement(Position(cue.Position), 0));
            source.Cast(action with
            {
                Cast = new()
                {
                    FaceTarget = false
                },
                Area = new()
                {
                    AdjustTargets = (_, _) => [target!]
                },
                Effects = [new DsrVisualHitEffect(() => [target!])]
            }, source);
            submitted = true;
            return true;
        }
        finally
        {
            chainDeliveries.Add(new
            {
                cue.Sequence,
                cue.At,
                cue.TargetSlot,
                SourceEntityAtAttempt = source?.EntityId ?? 0,
                TargetEntityAtAttempt = target?.EntityId ?? 0,
                Submitted = submitted,
                UnreadyAtOriginalFailure = !ready
            });
        }
    }

    protected override void DespawnActors()
    {
        CancelNative(Bodies.GetValueOrDefault(0x313Bu), 25310);
        CancelNative(Bodies.GetValueOrDefault(0x313Au), 25308);
        var meteor = Bodies.GetValueOrDefault(0x315Fu);
        CancelNative(meteor, 27543);
        meteor?.CancelCast(CastCancelReason.Silent);
        foreach (var actor in Bodies.Values)
            actor.Despawn();
        foreach (var actor in carriers.Values)
            actor.Despawn();
        foreach (var actor in chainCarriers.Values)
            actor.Despawn();
    }

    protected override void ResetScene()
    {
        carriers.Clear();
        chainCarriers.Clear();
        chainAttempts.Clear();
        chainDeliveries.Clear();
        meteorScheduled = false;
        gazeCastAt = gazeAt = knockbackAt = fireAt = meteorAt = null;
    }
}
