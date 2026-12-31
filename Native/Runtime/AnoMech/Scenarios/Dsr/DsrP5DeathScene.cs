using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrP5DeathScene : DsrP5HeavensScene
{
    private static readonly (uint Oid, int Action, Vector3 Position, float Facing)[] Originals =
    [
        (0x315D,25557,new(0,0,16),MathF.PI),
        (0x3166,27531,new(0,0,-30),0),
        (0x3156,27533,new(-30,0,0),MathF.PI/2),
        (0x3130,27539,new(30,0,10),-MathF.PI/2)
    ];
    private readonly Dictionary<int, SimEnemy> lightning = [];
    private SimEnemy? ringSource;
    private bool windupSubmitted;
    private float? firstRingAt, diveAt, lightningAt, windupAt, windupReleaseAt;
    private MechanicEvent[] ringEvents = [];

    internal SimEnemy? OriginalBody(uint oid) => Bodies.GetValueOrDefault(oid);

    internal object Capture() => new
    {
        SpawnAt,
        AppearAt,
        FirstRingAt = firstRingAt,
        DiveAt = diveAt,
        LightningAt = lightningAt,
        RetireAt,
        WindupAt = windupAt,
        WindupReleaseAt = windupReleaseAt,
        WindupSubmitted = windupSubmitted,
        Retired,
        Actors = CaptureActors(),
        RingSource = new
        {
            EntityId = ringSource?.EntityId ?? 0,
            Active = ringSource?.IsActive ?? false
        },
        LightningSources = lightning.Select(pair => new { Slot = pair.Key, pair.Value.EntityId, Active = pair.Value.IsActive }).ToArray(),
        NativeBarActions = Bars.Order().ToArray(),
        Sources = CaptureSources()
    };

    protected override bool ReadTiming(DsrEncounter encounter, float start)
    {
        var dive = encounter.Timeline.FirstOrDefault(e => e.Component == "P5TwistingDive");
        var spread = encounter.Timeline.FirstOrDefault(e => e.Component == "P5DeathOfTheHeavensLightningStorm");
        if (ringEvents.Length != 5)
            ringEvents = encounter.Timeline.Where(e => e.Component == "P5DeathOfTheHeavensHeavyImpact")
                .OrderBy(e => e.At).Skip(1).ToArray();
        if (dive == null || spread == null || ringEvents.Length != 5)
            return false;
        SetLifetime(start, start + 8.6f, start + 9.1f);
        firstRingAt = ringEvents[0].At;
        diveAt = dive.At;
        lightningAt = spread.At;
        windupAt = firstRingAt - 5.97f;
        windupReleaseAt = firstRingAt - 1.69f;
        return true;
    }

    protected override void Spawn(DsrEncounter encounter, SimWorld world)
    {
        const string error = "DSR P5 Death carrier allocation failed";
        foreach (var spec in Originals)
            SpawnBody(world, spec.Oid, spec.Position, spec.Facing, "DSR P5 Death original body allocation failed");
        ringSource = SpawnHelper(world, 3641, new(0, 0, 16), error);
        for (var slot = 0; slot < 8; slot++)
            if (SpawnHelper(world, 3632, Vector3.Zero, error) is { } carrier)
                lightning.Add(slot, carrier);
    }

    protected override void UpdateActors(float now)
    {
        foreach (var spec in Originals)
        {
            var timeline = spec.Oid == 0x3156 ? (ushort)7748 : (ushort)7747;
            var actor = ReadyBody(spec.Oid, now, spec.Action, spec.Action == 25557, timeline);
            if (actor == null)
                continue;
            if (spec.Action == 25557)
                StartWindup(actor, now);
            else
                StartBar(actor, spec.Action, diveAt!.Value, now, actor.Rotation);
        }
        if (Available(ringSource))
            StartBar(ringSource, 25558, firstRingAt!.Value, now, ringSource.Rotation);
        else
            CancelNative(ringSource, 25558);
    }

    private void StartWindup(SimEnemy actor, float now)
    {
        if (windupSubmitted || now < windupAt || windupReleaseAt - now <= CastSpec.ActionEffectOffset)
            return;
        CastVisual(actor, 25557, windupReleaseAt!.Value - now - CastSpec.ActionEffectOffset);
        windupSubmitted = true;
    }

    protected override bool InScope(Hazard hazard)
    {
        if (hazard.ActionId is 27531 or 27533 or 27539)
            return ResolvesAt(hazard, diveAt);
        if (hazard.ActionId == 25549)
            return ResolvesAt(hazard, lightningAt);
        var wave = hazard.ActionId - 25558;
        return wave >= 0 && wave < ringEvents.Length && ResolvesAt(hazard, ringEvents[wave].At);
    }

    protected override SimEnemy? SourceFor(Hazard hazard) => hazard.ActionId switch
    {
        25549 => lightning.GetValueOrDefault(hazard.TargetSlot),
        >= 25558 and <= 25562 => ringSource,
        27531 => OriginalBody(0x3166),
        27533 => OriginalBody(0x3156),
        27539 => OriginalBody(0x3130),
        _ => null
    };

    protected override bool UsesGroundTarget(Cue cue) => cue.ActionId != 25549;

    protected override void DespawnActors()
    {
        foreach (var spec in Originals)
        {
            var actor = OriginalBody(spec.Oid);
            CancelNative(actor, spec.Action);
            actor?.CancelCast(CastCancelReason.Silent);
            actor?.Despawn();
        }
        CancelNative(ringSource, 25558);
        ringSource?.Despawn();
        foreach (var actor in lightning.Values)
            actor.Despawn();
    }

    protected override void ResetScene()
    {
        lightning.Clear();
        ringSource = null;
        windupSubmitted = false;
        firstRingAt = diveAt = lightningAt = windupAt = windupReleaseAt = null;
        ringEvents = [];
    }
}
