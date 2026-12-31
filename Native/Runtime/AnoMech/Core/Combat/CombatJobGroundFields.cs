#nullable enable
using System;using System.Collections.Generic;using System.Linq;using System.Numerics;using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed partial class CombatJobModelBridge
{
    private readonly Dictionary<(string Instance,CombatActorToken Target,ushort Status),double> fieldStatuses=[];
    private object[]? FieldTargets(string sequence)
    {
        // This input has passed native target validation and has not moved its owner yet.
        if (ManualSelfField(sequence) is { } field) pendingGroundPlacements.Add(sequence, field);
        if(!pendingGroundPlacements.TryGetValue(sequence,out var p)||p.Rule.Kind!="periodic")return null;
        return p.Recipients.Select(t=>(object)new{token=t.InstanceId.ToString("N"),inside=InField(p,t)}).ToArray();
    }
    private bool InField(GroundPlacement p,CombatActorToken target)=>
        friendlyParty.Contains(target) && transport.TryRead(target, out var actor, out _) && actor is { Alive: true, Hostile: false } &&
        (target == source || actor.PartyMember) && Vector3.Distance(p.Position, actor.Position) <= p.Rule.HealingRadius + actor.HitboxRadius;
    private void SynchronizeFieldGeometry()
    {
        foreach (var placement in pendingGroundPlacements.Values) ProjectFieldGeometry(placement);
        foreach (var placement in groundPlacements.Values) ProjectFieldGeometry(placement);
    }

    private void ProjectFieldGeometry(GroundPlacement placement)
    {
        if (placement.Rule.Kind != "periodic") return;
        int mask = 0;
        for (int i = 0; i < placement.Recipients.Length; i++)
            if (InField(placement, placement.Recipients[i])) mask |= 1 << i;
        if (mask == placement.LastInsideMask) return;
        var result = dispatch(new { op = "fieldGeometry", id, instance = placement.Instance, inside = RecipientIndices(mask) });
        if (result.GetProperty("updated").GetBoolean()) placement.LastInsideMask = mask;
    }

    // The engine uses one-based positions in the immutable party selected by the original input.
    private static int[] RecipientIndices(int mask)
    {
        if (mask == 0) return [];
        var indices = new int[BitOperations.PopCount((uint)mask)];
        int next = 0;
        for (var i = 1; mask != 0; i++, mask >>>= 1)
            if ((mask & 1) != 0) indices[next++] = i;
        return indices;
    }

    private bool ApplyFieldApplication(JsonElement emitted)
    {
        var potency=emitted.GetProperty("args")[0];var origin=Origin(emitted)!;
        if(!pendingGroundPlacements.TryGetValue(origin,out var p)||p.Rule.Kind!="periodic")return false;
        var field=potency.GetProperty("groundField");
        if(field.GetProperty("instance").GetString()!=p.Instance||field.GetProperty("resource").GetString()!=p.Rule.Resource||potency.GetProperty("actionId").GetUInt32()!=p.Rule.PlacementAction)throw new InvalidOperationException("Ground field application lost its original placement identity.");
        return ReleaseStatusInput(origin,p.Rule.PlacementAction,source);
    }
    private void RetireGroundField(GroundPlacement p)
    {
        dispatch(new{op="retireField",id,instance=p.Instance});
        if (transport is not ICombatGroundFieldTransport statuses) return;
        foreach (var key in fieldStatuses.Keys.Where(k => k.Instance == p.Instance).ToArray())
        {
            try { statuses.RemoveGroundFieldStatus(source, key.Target, key.Status); }
            catch (InvalidOperationException error) when (disposed)
            {
                // A disappearing recipient can lose readback during teardown.
                // Continue releasing the other recipients, pet and job state.
                DiagnosticLog.Warn($"[GroundField] Cleanup of status {key.Status} was unconfirmed. {error.Message}");
            }
            fieldStatuses.Remove(key);
        }
    }
    private JsonElement FieldState(GroundPlacement p)
    {
        if (!snapshot.TryGetProperty("groundFields", out var fields)) return default;
        foreach (var state in fields.EnumerateArray())
        {
            if (!state.GetProperty("instance").ValueEquals(p.Instance)) continue;
            if (!state.GetProperty("origin").ValueEquals(p.Origin) || !state.GetProperty("resource").ValueEquals(p.Rule.Resource))
                throw new InvalidOperationException("Ground field changed its input identity.");
            if (state.GetProperty("applied").GetBoolean() && !state.GetProperty("retired").GetBoolean()) return state;
        }
        return default;
    }

    private void SynchronizeFieldStatuses()
    {
        if (groundPlacements.Count == 0 && fieldStatuses.Count == 0) return;
        var statuses = transport as ICombatGroundFieldTransport;
        var wanted = new HashSet<(string Instance, CombatActorToken Target, ushort Status)>();
        var now = snapshot.GetProperty("time").GetDouble();
        foreach (var p in groundPlacements.Values.Where(p => p.Rule.Kind == "periodic").ToArray())
        {
            var state = FieldState(p);
            if (state.ValueKind != JsonValueKind.Object || !GroundOwnerCurrent(p)) { RetirePlacement(p); continue; }
            // Soil's mitigation can outlive its zone. Never extend the visual to the last buff's expiry.
            var expired = state.GetProperty("remaining").GetDouble() <= 0;
            if (expired) { p.Presentation?.Dispose(); p.Presentation = null; }
            var lingering = false;
            foreach (var row in state.GetProperty("recipients").EnumerateArray())
            {
                var index = row.GetProperty("index").GetInt32() - 1;
                if (index < 0 || index >= p.Recipients.Length || !row.GetProperty("token").ValueEquals(p.Recipients[index].InstanceId.ToString("N")))
                    throw new InvalidOperationException("Ground field status recipient changed its frozen identity.");
                var target = p.Recipients[index];
                var remaining = row.GetProperty("remaining").GetDouble();
                if (row.GetProperty("value").GetDecimal() <= 0 || remaining <= 0 || !double.IsFinite(remaining)) continue;
                lingering = true;
                if (statuses == null || profile.Level < p.Rule.StatusMinimumLevel || !friendlyParty.Contains(target) ||
                    !transport.TryRead(target, out var receiver, out _) || receiver is not { Alive: true, Hostile: false } ||
                    target != source && !receiver.PartyMember) continue;
                var key = (p.Instance, target, p.Rule.RecipientStatus);
                wanted.Add(key);
                var end = now + remaining;
                if (fieldStatuses.TryGetValue(key, out var previous) && Math.Abs(previous - end) <= .2 &&
                    statuses.PeriodicStatusState(source, target, key.Item3) == CombatPeriodicStatusState.Active) continue;
                if (!statuses.CanAttachGroundFieldStatus(source, target, key.Item3, out var reason)) { GroundEffectReason = reason; continue; }
                if (!statuses.AddGroundFieldStatus(source, target, key.Item3, (float)remaining))
                    throw new InvalidOperationException("Ground field recipient status failed its ownership check.");
                fieldStatuses[key] = end;
            }
            if (expired && !lingering) RetirePlacement(p);
        }
        foreach (var key in fieldStatuses.Keys.Where(k => !wanted.Contains(k)).ToArray())
        {
            statuses?.RemoveGroundFieldStatus(source, key.Target, key.Status);
            fieldStatuses.Remove(key);
        }
    }

    private void ClearGroundFields()
    {
        foreach (var p in groundPlacements.Values) p.Presentation?.Dispose();
        lastBell = null;
        pendingStarView = null;
        ClearDetonation();
        stellarPlayback?.Dispose();
        stellarPlayback = null;
        foreach (var p in pendingGroundPlacements.Values.Where(p => p.Rule.Kind == "periodic")) RetireGroundField(p);
        pendingGroundPlacements.Clear();
        foreach (var p in groundPlacements.Values.ToArray()) RetirePlacement(p);
    }
}
