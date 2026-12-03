#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    public string? EncounterTargetProfile { get; }
    private readonly double encounterWorldOrigin;
    private readonly Dictionary<long, ProjectedEncounterWindow[]> encounterProjections = new() { [0] = [] };
    private long encounterProjectionRevision;
    private sealed record ProjectedEncounterWindow(int Target, ushort StatusId, double Start, double End);

    private void ProjectEncounterTargetEffects()
    {
        if (EncounterTargetProfile == null) return;
        var transportWindows = ((ICombatEncounterTargetEffectTransport)transport).ReadEncounterTargetEffects(source, enemies.Values.ToArray());
        if (transportWindows.Count > 16384) throw new InvalidOperationException("Encounter target effect capacity reached.");
        var projected = transportWindows.Select(w =>
        {
            if (!enemyNumbers.TryGetValue(w.Target, out var number) || w.Target.WorldId != source.WorldId || w.Target.Generation != source.Generation
                || w.StatusId != 2733 || !double.IsFinite(w.Start) || !double.IsFinite(w.End) || w.Start < 0 || w.End <= w.Start)
                throw new InvalidOperationException("Encounter target window lost its admitted target identity or world clock.");
            return new ProjectedEncounterWindow(number, w.StatusId, w.Start - encounterWorldOrigin, w.End - encounterWorldOrigin);
        }).OrderBy(w => w.Target).ThenBy(w => w.Start).ThenBy(w => w.End).ToArray();
        if (encounterProjections[encounterProjectionRevision].SequenceEqual(projected)) return;
        if (encounterProjections.Count >= 16384) throw new InvalidOperationException("Encounter snapshot retention capacity reached.");
        var result = dispatch(new { op = "encounterTargetEffects", id, windows = projected.Select(w => new { target = w.Target, statusId = w.StatusId, start = w.Start, end = w.End }).ToArray() });
        var revision = result.GetProperty("revision").GetInt64();
        if (!result.GetProperty("accepted").GetBoolean() || revision != encounterProjectionRevision + 1 || !encounterProjections.TryAdd(revision, projected))
            throw new InvalidOperationException("Encounter snapshot revision changed during projection.");
        encounterProjectionRevision = revision;
    }

    private void ValidateEncounterTargetSnapshot(CombatHitInput input, bool healing)
    {
        var factors = input.Factors.Where(f => f.Source == CombatEncounterTargetGrant.FactorSource).ToArray();
        if (EncounterTargetProfile == null)
        {
            if (input.EncounterTargetSnapshot != null || factors.Length != 0) throw new InvalidOperationException("Unselected source received an encounter damage factor.");
            return;
        }
        var snapshot = input.EncounterTargetSnapshot;
        if (snapshot?.Profile != EncounterTargetProfile || !encounterProjections.TryGetValue(snapshot.Revision, out var windows))
            throw new InvalidOperationException("Encounter damage lost its original confirmed window revision.");
        var active = !healing && input.Component != "limit-break" && windows.Any(w => w.Target == input.Target && w.Start <= input.SnapshotTime && input.SnapshotTime < w.End);
        if (factors.Length != (active ? 1 : 0) || factors.Any(f => f.Factor != 1.30m))
            throw new InvalidOperationException("Encounter damage factor differs from its confirmed target snapshot.");
    }
}
