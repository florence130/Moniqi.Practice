#nullable enable
using System;
using System.Numerics;

namespace AnoMech.Core.Combat;

internal enum CombatPlannedNativeState { NativeRejected, NativeRequestAccepted, CommandConfirmed, Invalidated, Uncertain }
internal sealed record CombatPlannedSourceInput(uint Action, ulong Target, string Sequence, Vector3? GroundPosition = null);

internal sealed class CombatPlannedNativeInput
{
    internal const ulong GroundTarget = 0xE0000000;
    private readonly Func<bool> current, faulted;
    private readonly Func<ushort, CombatPlannedSourceInput?> readSourceInput;
    private readonly Func<string, bool> confirmed;
    public uint Action { get; }
    public ulong Target { get; }
    public Vector3? GroundPosition { get; }
    public ushort Before { get; }
    public ushort Sequence { get; }
    public bool NativeRequestAccepted { get; }
    public string? SourceSequence { get; private set; }
    public string? Failure { get; private set; }
    public CombatPlannedNativeState State { get; private set; }
    public bool CommandConfirmed { get { Refresh(); return State == CombatPlannedNativeState.CommandConfirmed; } }
    public bool Failed { get { Refresh(); return State is CombatPlannedNativeState.Invalidated or CombatPlannedNativeState.Uncertain; } }

    private CombatPlannedNativeInput(uint action, ulong target, Vector3? point, ushort before, ushort after, bool accepted,
        Func<bool> current, Func<ushort, CombatPlannedSourceInput?> readSourceInput, Func<string, bool> confirmed, Func<bool> faulted)
    {
        Action = action; Target = target; GroundPosition = point; Before = before; Sequence = after; NativeRequestAccepted = accepted;
        this.current = current; this.readSourceInput = readSourceInput; this.confirmed = confirmed; this.faulted = faulted;
        State = accepted ? CombatPlannedNativeState.NativeRequestAccepted : CombatPlannedNativeState.NativeRejected;
        if (accepted != (before != after) || accepted && after == 0)
        { State = CombatPlannedNativeState.Uncertain; Failure = "Native input acceptance has no unique nonzero source sequence."; }
    }

    internal static CombatPlannedNativeInput? Submit(uint action, ulong target, Vector3? point,
        Func<bool> current, Func<bool> nativeReady, Func<ushort> sequence, Func<bool> send,
        Func<ushort, CombatPlannedSourceInput?> readSourceInput, Func<string, bool> confirmed, Func<bool> faulted)
    {
        if (!current() || !nativeReady()) return null;
        var before = sequence();
        if (!current()) return null;
        var accepted = send();
        return new(action, target, point, before, sequence(), accepted, current, readSourceInput, confirmed, faulted);
    }

    public void Refresh()
    {
        if (State is CombatPlannedNativeState.NativeRejected or CombatPlannedNativeState.Invalidated or CombatPlannedNativeState.Uncertain) return;
        if (!current() || faulted())
        { State = CombatPlannedNativeState.Invalidated; Failure = "The selected source, run, life, context, or source model is no longer current."; return; }
        var input = readSourceInput(Sequence);
        if (input == null) return;
        if (input.Action != Action || input.Target != Target || string.IsNullOrEmpty(input.Sequence) ||
            SourceSequence != null && SourceSequence != input.Sequence ||
            SourceSequence == null && GroundPosition != null && input.GroundPosition != GroundPosition)
        { State = CombatPlannedNativeState.Uncertain; Failure = "The native sequence mapped to a different source action, target, or input."; return; }
        SourceSequence ??= input.Sequence;
        if (confirmed(SourceSequence)) State = CombatPlannedNativeState.CommandConfirmed;
        else if (State == CombatPlannedNativeState.CommandConfirmed)
        { State = CombatPlannedNativeState.Invalidated; Failure = "The original source input confirmation was cancelled."; }
    }

    internal bool CanRetryUnobservedSummon(ushort used, ushort handled, double elapsed, double castSeconds)
    {
        Refresh();
        return Action is 17215 or 25798 && State == CombatPlannedNativeState.NativeRequestAccepted && SourceSequence == null &&
            used == Sequence && handled == Sequence && elapsed >= castSeconds + 1 && castSeconds > 0;
    }

    internal static bool IsOriginalInstantAbility(CombatJobModelAction action)
        => action is { Ready: true, ComboReady: true, Kind: "ability", CastSeconds: 0 } &&
            action.CooldownKey != "cd_GCD" && action.SecondaryCooldownKey != "cd_GCD";

    internal static bool IsPlannedAction(CombatJobModelAction action, string job, bool preparationGcd)
    {
        if (!preparationGcd) return IsOriginalInstantAbility(action);
        var pet = CombatPersistentPetRules.Embedded.Find(job, action.ActionId, 90);
        return pet != null && action is { Ready: true, ComboReady: true, Kind: "spell" } && action.Key == pet.InputKey &&
            float.IsFinite(action.CastSeconds) && action.CastSeconds >= 0 &&
            (action.CooldownKey == "cd_GCD" || action.SecondaryCooldownKey == "cd_GCD");
    }

    internal static bool GroundInRange(Vector3 source, Vector3 point, float range)
        => float.IsFinite(source.X) && float.IsFinite(source.Y) && float.IsFinite(source.Z) &&
            float.IsFinite(point.X) && float.IsFinite(point.Y) && float.IsFinite(point.Z) &&
            float.IsFinite(range) && range >= 0 && Vector3.Distance(source, point) <= range;
}
