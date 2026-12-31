#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    public string? EncounterTargetProfile { get; }
    private double encounterWorldOrigin;
    private void AlignEncounterClock(double now)
    {
        if (EncounterTargetProfile != null) encounterWorldOrigin = now - Snapshot.GetProperty("time").GetDouble();
    }
    private readonly Dictionary<long, ProjectedEncounterWindow[]> encounterProjections = new() { [0] = [] };
    private long encounterProjectionRevision;
    private sealed record ProjectedEncounterWindow(int Target, ushort StatusId, double Start, double End);

    private void ProjectEncounterTargetEffects()
    {
        if (EncounterTargetProfile == null) return;
        var transportWindows = ((ICombatEncounterTargetEffectTransport)transport).ReadEncounterTargetEffects(source, enemies.Values.ToArray());
        if (transportWindows.Count > 16384) throw new InvalidOperationException("Encounter target effect capacity reached.");
        if (transportWindows.Count == 0 && encounterProjections[encounterProjectionRevision].Length == 0) return;
        var projected = transportWindows.Select(w =>
        {
            // Zero denotes this particular model's source. Enemies are numbered from one.
            var number = w.StatusId switch
            {
                3166 when w.Target == source => 0,
                2733 when enemyNumbers.TryGetValue(w.Target, out var enemy) => enemy,
                _ => -1,
            };
            if (number < 0 || w.Target.WorldId != source.WorldId || w.Target.Generation != source.Generation
                || !double.IsFinite(w.Start) || !double.IsFinite(w.End) || w.Start < 0 || w.End <= w.Start)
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
        var factors = input.Factors.Where(f => f.Source is CombatEncounterTargetGrant.FactorSource or CombatEncounterTargetGrant.DamageDownFactor).ToArray();
        if (EncounterTargetProfile == null)
        {
            if (input.EncounterTargetSnapshot != null || factors.Length != 0) throw new InvalidOperationException("Unselected source received an encounter damage factor.");
            return;
        }
        var snapshot = input.EncounterTargetSnapshot;
        if (snapshot?.Profile != EncounterTargetProfile || !encounterProjections.TryGetValue(snapshot.Revision, out var windows))
            throw new InvalidOperationException("Encounter damage lost its original confirmed window revision.");
        Check(2733, input.Target, CombatEncounterTargetGrant.FactorSource, 1.30m);
        Check(3166, 0, CombatEncounterTargetGrant.DamageDownFactor, .50m);

        void Check(ushort status, int target, string name, decimal expected)
        {
            var active = !healing && input.Component != "limit-break" && windows.Any(w => w.StatusId == status && w.Target == target
                && w.Start <= input.SnapshotTime && input.SnapshotTime < w.End);
            if (factors.Count(f => f.Source == name) != (active ? 1 : 0) || factors.Any(f => f.Source == name && f.Factor != expected))
                throw new InvalidOperationException("Encounter damage factor differs from its confirmed snapshot.");
        }
    }
}
