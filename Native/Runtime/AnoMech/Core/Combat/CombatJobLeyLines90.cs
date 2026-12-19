#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private sealed class LeyLinesInput(string origin, string instance, Vector3 position)
    {
        internal readonly string Origin = origin, Instance = instance;
        internal readonly Vector3 Position = position;
        internal bool Inside = true, Retired, Applied;
    }
    private readonly Dictionary<string, LeyLinesInput> leyLineInputs = [];
    private readonly Dictionary<string, (LeyLinesInput Field, Vector3 Position)> pendingRetraces = [];
    internal bool AwayFromOwnLeyLines => DsrLeyLinesProfile == CombatDsrLeyLinesRules.Profile100 &&
        leyLineInputs.Values.Any(f => f.Applied && !f.Retired && !f.Inside);
    public string? DsrLeyLinesProfile { get; private set; }
    public object? DsrLeyLinesSnapshot => DsrLeyLinesProfile != null && transport is ICombatLeyLinesTransport native
        ? leyLineInputs.Values.Select(f => native.LeyLinesSnapshot(source, f.Instance)).ToArray() : null;
    internal bool IsSelectedLeyLines(CombatJobModelAction action, CombatJobActionMetadata? actionMetadata) =>
        DsrLeyLinesProfile != null && (action.Key == "LEY_LINES" && action.ActionId == CombatDsrLeyLinesRules.Action ||
        DsrLeyLinesProfile == CombatDsrLeyLinesRules.Profile100 && action.Key == "RETRACE" && action.ActionId == CombatDsrLeyLinesRules.Retrace) &&
        action.Kind == "ability" && action.CastSeconds == 0 && action.DamagePotency == 0 && action.HealingPotency == 0 &&
        CombatDsrLeyLinesRules.Metadata(actionMetadata, action.ActionId);

    private void ConfigureDsrLeyLines(string? selected, string selectedJob, int level, CombatHitSettlementContext? numeric,
        ICombatResolutionTransport native, CombatJobNativeData? data)
    {
        if (selected == null) return;
        CombatDsrLeyLinesRules.Validate(selected, selectedJob, level);
        if (numeric?.ProfileId != (level == 90 ? CombatHitSettlement.Level90 : CombatHitSettlement.Level100) || native is not ICombatLeyLinesTransport ||
            native is not ICombatJobStateTransport || !CombatDsrLeyLinesRules.Metadata(data?.Action(CombatDsrLeyLinesRules.Action)))
            throw new InvalidOperationException("Selected Ley Lines requires matching numeric profile, metadata and owned ground transport.");
        DsrLeyLinesProfile = selected;
    }

    private object? PrepareDsrLeyLinesInput(CombatJobModelAction action, string sequence, IReadOnlyList<CombatActorToken> targets,
        bool healing, Vector3? position, ushort nativeSequence, CombatJobActionMetadata native)
    {
        if (DsrLeyLinesProfile == null || action.Key != "LEY_LINES" && !(DsrLeyLinesProfile == CombatDsrLeyLinesRules.Profile100 && action.Key == "RETRACE")) return null;
        if (!IsSelectedLeyLines(action, native) || !healing || targets.Count != 1 || targets[0] != source || position is not { } point)
            throw new InvalidOperationException("Ley Lines requires its actual ground-self input, not invented actor target permissions.");
        var queuedGround = pendingManual.GetValueOrDefault(sequence)?.Origin.QueuedGround;
        if (action.ActionId == CombatDsrLeyLinesRules.Retrace)
        {
            var existing = leyLineInputs.Values.SingleOrDefault(f => f.Applied && !f.Retired);
            var ground = (ICombatLeyLinesTransport)transport;
            if (existing == null || !ground.LeyLinesGeometry(source, existing.Instance, out _) ||
                !ground.ValidLeyLinesGround(source, action.ActionId, point, nativeSequence, localPlayer, queuedGround))
                throw new InvalidOperationException("Retrace requires the current owned field and accepted ground position.");
            pendingRetraces.Add(sequence, (existing, point));
            return new { instance = existing.Instance, origin = existing.Origin };
        }
        var field = new LeyLinesInput(sequence, Guid.NewGuid().ToString("N"), point);
        var fields = (ICombatLeyLinesTransport)transport;
        if (!fields.PrepareLeyLines(source, field.Instance, point, nativeSequence, localPlayer, queuedGround))
            throw new InvalidOperationException("Ley Lines input did not match its current owned source and accepted native ground location/sequence.");
        if (!fields.LeyLinesGeometry(source, field.Instance, out field.Inside))
        {
            fields.RetireLeyLines(source, field.Instance);
            throw new InvalidOperationException("The accepted Ley Lines field is no longer current.");
        }
        leyLineInputs.Add(sequence, field);
        return new { instance = field.Instance, inside = field.Inside };
    }
    private Vector3 DsrLeyLinesReleasePosition(string sequence, Vector3 fallback) =>
        pendingRetraces.TryGetValue(sequence, out var move) ? move.Position :
        leyLineInputs.TryGetValue(sequence, out var field) ? field.Position : fallback;
    private bool OwnsDsrLeyLinesResource(JsonElement resource) => DsrLeyLinesProfile != null && resource.GetProperty("key").GetString() == "LEY_LINES";

    private void ConfirmDsrLeyLinesInput(string sequence)
    {
        if (pendingRetraces.Remove(sequence, out var move))
        {
            if (!move.Field.Retired && nativeInputGlobals.GetValueOrDefault(sequence) != 0 &&
                ((ICombatLeyLinesTransport)transport).MoveLeyLines(source, move.Field.Instance, move.Position))
                SynchronizeDsrLeyLinesGeometry();
            return;
        }
        if (!leyLineInputs.TryGetValue(sequence, out var field)) return;
        if (field.Retired || !nativeInputGlobals.TryGetValue(sequence, out var receipt) || receipt == 0)
            throw new InvalidOperationException("Ley Lines cannot confirm without its original nonzero native ground response.");
        var result = dispatch(new { op = "confirmDsrLeyLines", id, origin = sequence, instance = field.Instance, receipt });
        snapshot = result.GetProperty("state").Clone();
    }

    private void SynchronizeDsrLeyLinesGeometry()
    {
        if (DsrLeyLinesProfile == null || disposed || transport is not ICombatLeyLinesTransport native) return;
        foreach (var field in leyLineInputs.Values.Where(f => !f.Retired).ToArray())
        {
            if (Faulted || SourceDeathStateReason != null || !native.LeyLinesGeometry(source, field.Instance, out var inside))
            { RetireDsrLeyLinesInput(field.Origin); continue; }
            if (inside == field.Inside) continue;
            field.Inside = inside;
            var result = dispatch(new { op = "geometryDsrLeyLines", id, origin = field.Origin, instance = field.Instance, inside });
            snapshot = result.GetProperty("state").Clone();
        }
    }
    private void SynchronizeDsrLeyLinesStatuses()
    {
        if (DsrLeyLinesProfile == null || disposed || Faulted || SourceDeathStateReason != null ||
            transport is not ICombatLeyLinesTransport native || !snapshot.TryGetProperty("dsrLeyLines", out var state) || state.ValueKind != JsonValueKind.Object) return;
        try { ApplyDsrLeyLinesStatuses(native, state); }
        catch (Exception error)
        {
            Faulted = true; Failure = error.Message;
            ClearDsrLeyLines(); throw;
        }
    }
    private void ApplyDsrLeyLinesStatuses(ICombatLeyLinesTransport native, JsonElement state)
    {
        var origin = state.GetProperty("origin").GetString()!;
        if (!leyLineInputs.TryGetValue(origin, out var field) || field.Retired) return;
        if (state.GetProperty("retired").GetBoolean() || state.GetProperty("applied").GetBoolean() && state.GetProperty("remaining").GetDouble() <= 0)
        { RetireDsrLeyLinesInput(origin); return; }
        if (!state.GetProperty("applied").GetBoolean() || field.Applied || !confirmedInputs.Contains(origin) || pendingInputs.Contains(origin) || cancelledInputs.Contains(origin)) return;
        if (state.GetProperty("instance").GetString() != field.Instance || !nativeInputGlobals.TryGetValue(origin, out var receipt) ||
            receipt == 0 || state.GetProperty("receipt").GetUInt32() != receipt || state.GetProperty("grant") is not { ValueKind: JsonValueKind.Object } grant ||
            grant.GetProperty("sequence").GetString() != origin || grant.GetProperty("actionId").GetUInt32() != CombatDsrLeyLinesRules.Action)
            throw new InvalidOperationException("Ley Lines source application changed its original ground receipt or grant.");
        var original = new CombatJobConfirmedGrant(origin, CombatDsrLeyLinesRules.Action, CombatDsrLeyLinesRules.FieldStatus,
            1, state.GetProperty("remaining").GetDouble(), grant.GetProperty("revision").GetInt64(), "self", [source], "LEY_LINES", profile.Level, DsrLeyLinesProfile);
        if (!native.ApplyLeyLines(source, field.Instance, original, receipt))
        { RetireDsrLeyLinesInput(origin); throw new InvalidOperationException("Ley Lines provider/haste status failed owned native confirmation."); }
        field.Applied = true;
    }
    private void RetireDsrLeyLinesInput(string sequence)
    {
        pendingRetraces.Remove(sequence);
        if (!leyLineInputs.TryGetValue(sequence, out var field) || field.Retired) return;
        field.Retired = true;
        if (transport is ICombatLeyLinesTransport native) native.RetireLeyLines(source, field.Instance);
        if (sequences.TryGetValue(sequence, out var accepted) && accepted.Accepted)
        {
            var result = dispatch(new { op = "retireDsrLeyLines", id, origin = sequence, instance = field.Instance });
            snapshot = result.GetProperty("state").Clone();
        }
    }
    private void ClearDsrLeyLines()
    {
        pendingRetraces.Clear();
        foreach (var field in leyLineInputs.Values.ToArray()) RetireDsrLeyLinesInput(field.Origin);
    }
}
