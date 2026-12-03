#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace AnoMech.Core.Native.Implementations;

public sealed record CalibrationPlayerIdentity(int ProcessId, long ProcessStartUtcTicks, ulong Address, uint EntityId, ushort ObjectIndex, ulong ContentId,
    Guid RuntimeId = default);
public sealed record CalibrationCastResponse(uint SpellId, byte ActionType, uint ActionId, uint GlobalSequence, uint SourceSequence,
    byte TargetCount, byte Flags, ImmutableArray<ulong> TargetIds, ImmutableArray<byte> RawCastInfo);
public sealed record CalibrationEffectSlot(int Slot, uint GlobalSequence, byte TargetIndex, byte ActionType, uint ActionId, ushort SpellId,
    ulong SourceId, bool SourceConfirmed, ulong TargetId, bool TargetConfirmed, ImmutableArray<byte> RawEntry, ImmutableArray<byte> RawEightEffects);
public sealed record CalibrationReadback(DateTimeOffset CapturedAt, CalibrationPlayerIdentity Player, bool NormalOnline,
    uint Health, uint MaxHealth, uint Mana, CalibrationCastResponse Cast, ImmutableArray<CalibrationEffectSlot> Slots,
    CombatStatsSnapshot? Profile, ImmutableDictionary<int, uint> GlobalNumbers, long SessionEpoch = 0);
public sealed record CombatCalibrationSample(Guid ArmId, int Index, CalibrationReadback First, CalibrationReadback Second, int Slot,
    string Interpretation = "New self-targeted Physick response observed in native state; this is not proof of HP delta or a complete combat formula.");
public sealed record CombatCalibrationBaseline(Guid ArmId, CalibrationReadback First, CalibrationReadback Second);
public sealed record CalibrationSamplerStatus(string State, Guid ArmId, DateTimeOffset? ArmedAt, int SampleCount,
    int BaselineSequenceCount, int SkippedCount, string Reason, DateTimeOffset? SamplingStartedAt = null,
    int RequiredSamples = 5, int? RemainingSeconds = null);

public sealed unsafe class CombatCalibrationSampler
{
    private readonly CombatStatsReader stats;
    private readonly CombatCalibrationWindow window;
    private readonly int processId;
    private readonly long processStart;
    private readonly Guid runtimeId = Guid.NewGuid();
    private long sessionEpoch;
    private string sessionReason = "The login or territory session changed.";
    private bool disposed;
    public event Action<CombatCalibrationSample>? SampleCaptured;
    public CalibrationSamplerStatus Status { get { lock (window) return window.Status; } }
    public IReadOnlyList<CombatCalibrationSample> Samples { get { lock (window) return window.Samples; } }
    public CombatCalibrationBaseline? Baseline { get { lock (window) return window.Baseline; } }

    public CombatCalibrationSampler(CombatStatsReader? stats = null, TimeSpan? duration = null)
    {
        this.stats = stats ?? new CombatStatsReader();
        window = new(TimeProvider.System, duration);
        using var process = Process.GetCurrentProcess();
        processId = process.Id; processStart = process.StartTime.ToUniversalTime().Ticks;
    }

    public bool Arm(out string reason)
    {
        lock (window)
        {
            RequireFramework();
            if (disposed) { reason = "The calibration owner was disposed."; return false; }
            if (window.IsActive) { reason = "A calibration window is already waiting or sampling."; return false; }
            if (!TryCopy(true, out var first, out reason) || !TryCopy(true, out var second, out reason)) return false;
            return window.Arm(first!, second!, out reason);
        }
    }

    public void Tick()
    {
        lock (window)
        {
            RequireFramework();
            if (disposed || !window.IsActive) return;
            if (Volatile.Read(ref sessionEpoch) != window.Baseline!.First.SessionEpoch)
            { window.Stop("discarded", Volatile.Read(ref sessionReason)); return; }
            if (!TryCopy(false, out var preview, out var reason)) { window.Stop("unavailable", reason); return; }
            if (!window.ShouldInspect(preview!)) return;
            if (!TryCopy(true, out var first, out reason) || !TryCopy(true, out var second, out reason))
            { window.Skip(preview!.Cast.GlobalSequence, reason); return; }
            var sample = window.Observe(first!, second!);
            if (sample == null) return;
            try { SampleCaptured?.Invoke(sample); }
            catch (Exception error) { DiagnosticLog.Warn("[Calibration] Sample subscriber failed; managed sample retained: " + error); }
        }
    }

    public void Stop(string reason = "Stopped by the owner.")
    { lock (window) { RequireFramework(); window.Stop("stopped", reason); } }

    public void InvalidateSession(string reason)
    { Volatile.Write(ref sessionReason, reason); Interlocked.Increment(ref sessionEpoch); }

    public void DiscardOwner()
    {
        lock (window)
        {
            disposed = true;
            if (window.IsActive) window.Stop("discarded", "The calibration runtime owner was disposed; a new explicit Arm is required.");
        }
    }

    private static void RequireFramework()
    {
        if (!Plugin.Framework.IsInFrameworkUpdateThread) throw new InvalidOperationException("Calibration requires the Framework thread.");
    }

    private bool TryCopy(bool includeProfile, out CalibrationReadback? copy, out string reason)
    {
        var epoch = Volatile.Read(ref sessionEpoch);
        copy = null; reason = "";
        if (!Plugin.ClientState.IsLoggedIn || ZoneControl.Current?.IsContained == true || Plugin.Game.Zone != null)
        { reason = "Calibration requires normal online state outside a local simulation/containment."; return false; }
        var local = Plugin.ObjectTable.LocalPlayer;
        if (local == null || local.Address == 0) { reason = "Local player is unavailable."; return false; }
        var player = (BattleChara*)local.Address;
        var entity = player->EntityId;
        if (entity is 0 or 0xE0000000) { reason = "A real local-player entity identity is required."; return false; }
        try
        {
            var cast = player->CastInfo;
            if (cast.ResponseTargetCount > 32) { reason = "Response target count exceeds the pinned bound."; return false; }
            var targets = ImmutableArray.CreateBuilder<ulong>(cast.ResponseTargetCount);
            for (var i = 0; i < cast.ResponseTargetCount; i++) targets.Add(cast.ResponseTargetIds[i].Id);
            var castCopy = new CalibrationCastResponse(cast.ResponseSpellId, (byte)cast.ResponseActionType, cast.ResponseActionId,
                cast.ResponseGlobalSequence, cast.ResponseSourceSequence, cast.ResponseTargetCount, cast.ResponseFlags, targets.MoveToImmutable(),
                ImmutableArray.CreateRange(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref cast, 1)).ToArray()));
            var entries = player->ActionEffectHandler.IncomingEffects;
            if (entries.Length != 32) { reason = "The pinned incoming-effect bound changed."; return false; }
            var slots = ImmutableArray.CreateBuilder<CalibrationEffectSlot>(32);
            for (var i = 0; i < 32; i++)
            {
                var entry = entries[i]; var effects = entry.Effects;
                slots.Add(new(i, entry.GlobalSequence, entry.TargetIndex, entry.ActionType, entry.ActionId, entry.SpellId,
                    entry.Source.Id, entry.SourceConfirmed, entry.Target.Id, entry.TargetConfirmed,
                    ImmutableArray.CreateRange(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref entry, 1)).ToArray()),
                    ImmutableArray.CreateRange(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref effects, 1)).ToArray())));
            }
            CombatStatsSnapshot? profile = null;
            var globals = ImmutableDictionary<int, uint>.Empty;
            if (includeProfile)
            {
                if (!stats.TryRead(out profile, out reason) || profile == null) return false;
                if (!stats.TryReadGlobalNumber(68, out var number68, out reason) || !stats.TryReadGlobalNumber(72, out var number72, out reason)) return false;
                globals = globals.Add(68, number68).Add(72, number72);
            }
            var content = includeProfile ? profile!.ContentId : 0;
            copy = new(DateTimeOffset.UtcNow, new(processId, processStart, (ulong)local.Address, entity, player->ObjectIndex, content, runtimeId), true,
                player->Health, player->MaxHealth, player->Mana, castCopy, slots.MoveToImmutable(), profile, globals, epoch);
            if (Plugin.ObjectTable.LocalPlayer?.Address != local.Address || player->EntityId != entity
                || epoch != Volatile.Read(ref sessionEpoch)
                || (includeProfile && (profile!.EntityId != entity || profile.ClassJobId != player->ClassJob || profile.EffectiveLevel != player->Level)))
            { copy = null; reason = "Player identity/profile changed during the copy."; return false; }
            return true;
        }
        catch (Exception error) { reason = "Native readback was skipped: " + error.GetType().Name; return false; }
    }
}

internal sealed class CombatCalibrationWindow(TimeProvider time, TimeSpan? duration = null)
{
    private readonly TimeSpan maximumDuration = duration is { TotalSeconds: >= 1 and <= 600 } requested ? requested : TimeSpan.FromSeconds(90);
    private readonly HashSet<uint> baseline = [];
    private readonly HashSet<uint> seen = [];
    private readonly HashSet<string> baselineSignatures = new(StringComparer.Ordinal);
    private readonly List<CombatCalibrationSample> samples = [];
    private CalibrationPlayerIdentity? player;
    private string profileKey = "", globalKey = "";
    private long started;
    private CalibrationSamplerStatus status = new("idle", Guid.Empty, null, 0, 0, 0, "Explicit Arm is required.");
    public bool IsActive => status.State is "waiting-first-action" or "sampling";
    public CalibrationSamplerStatus Status => status with
    { RemainingSeconds = status.State == "sampling" ? Math.Max(0, (int)Math.Ceiling((maximumDuration - time.GetElapsedTime(started)).TotalSeconds)) : null };
    public IReadOnlyList<CombatCalibrationSample> Samples => samples.ToImmutableArray();
    public CombatCalibrationBaseline? Baseline { get; private set; }
    private static string ProfileKey(CombatStatsSnapshot? profile) => profile == null ? "" : JsonSerializer.Serialize(profile with { CapturedAt = default });
    private static string GlobalsKey(ImmutableDictionary<int, uint> globals) => string.Join(";", globals.OrderBy(p => p.Key).Select(p => p.Key + ":" + p.Value));
    private static string Signature(CalibrationEffectSlot slot) => Convert.ToHexString(slot.RawEntry.AsSpan());
    private static bool SameIdentity(CalibrationPlayerIdentity left, CalibrationPlayerIdentity right, bool includeContent)
        => left.ProcessId == right.ProcessId && left.ProcessStartUtcTicks == right.ProcessStartUtcTicks && left.Address == right.Address
            && left.EntityId == right.EntityId && left.ObjectIndex == right.ObjectIndex && left.RuntimeId == right.RuntimeId
            && (!includeContent || left.ContentId == right.ContentId);
    private static bool Valid(CalibrationReadback frame) => frame.NormalOnline && frame.Player.EntityId is not (0 or 0xE0000000)
        && frame.Player.Address != 0 && frame.Slots.Length == 32 && frame.Slots.Select((s, i) => (s, i)).All(p => p.s.Slot == p.i && p.s.RawEntry.Length == 120 && p.s.RawEightEffects.Length == 64)
        && frame.Cast.TargetCount <= 32 && frame.Cast.TargetIds.Length == frame.Cast.TargetCount && frame.Cast.RawCastInfo.Length == 368;
    private static bool SameCast(CalibrationCastResponse first, CalibrationCastResponse second)
        => first.SpellId == second.SpellId && first.ActionType == second.ActionType && first.ActionId == second.ActionId
            && first.GlobalSequence == second.GlobalSequence && first.SourceSequence == second.SourceSequence
            && first.TargetCount == second.TargetCount && first.Flags == second.Flags && first.TargetIds.AsSpan().SequenceEqual(second.TargetIds.AsSpan())
            && first.RawCastInfo.AsSpan().SequenceEqual(second.RawCastInfo.AsSpan());
    private static bool SameSlot(CalibrationEffectSlot first, CalibrationEffectSlot second)
        => first.Slot == second.Slot && first.GlobalSequence == second.GlobalSequence && first.TargetIndex == second.TargetIndex
            && first.ActionType == second.ActionType && first.ActionId == second.ActionId && first.SpellId == second.SpellId
            && first.SourceId == second.SourceId && first.SourceConfirmed == second.SourceConfirmed && first.TargetId == second.TargetId && first.TargetConfirmed == second.TargetConfirmed
            && first.RawEntry.AsSpan().SequenceEqual(second.RawEntry.AsSpan()) && first.RawEightEffects.AsSpan().SequenceEqual(second.RawEightEffects.AsSpan());
    private static bool SamePair(CalibrationReadback first, CalibrationReadback second, bool profiles)
        => Valid(first) && Valid(second) && SameIdentity(first.Player, second.Player, profiles) && first.SessionEpoch == second.SessionEpoch
            && SameCast(first.Cast, second.Cast)
            && first.Slots.Zip(second.Slots).All(pair => SameSlot(pair.First, pair.Second))
            && first.Health == second.Health && first.MaxHealth == second.MaxHealth && first.Mana == second.Mana
            && (!profiles || first.Profile != null && first.Profile.EntityId == first.Player.EntityId && first.Profile.ContentId == first.Player.ContentId
                && second.Profile != null && second.Profile.EntityId == second.Player.EntityId && second.Profile.ContentId == second.Player.ContentId
                && ProfileKey(first.Profile) == ProfileKey(second.Profile) && GlobalsKey(first.GlobalNumbers) == GlobalsKey(second.GlobalNumbers));

    public bool Arm(CalibrationReadback first, CalibrationReadback second, out string reason)
    {
        reason = "";
        if (IsActive) { reason = "Already waiting or sampling."; return false; }
        if (!SamePair(first, second, true) || first.Profile == null || !first.GlobalNumbers.ContainsKey(68) || !first.GlobalNumbers.ContainsKey(72))
        { reason = "A stable normal-online identity/profile/global baseline is required."; return false; }
        baseline.Clear(); seen.Clear(); baselineSignatures.Clear(); samples.Clear();
        foreach (var frame in new[] { first, second })
        {
            foreach (var slot in frame.Slots)
            { if (slot.GlobalSequence != 0) baseline.Add(slot.GlobalSequence); baselineSignatures.Add(Signature(slot)); }
            if (frame.Cast.GlobalSequence != 0) baseline.Add(frame.Cast.GlobalSequence);
        }
        player = first.Player; profileKey = ProfileKey(first.Profile); globalKey = GlobalsKey(first.GlobalNumbers);
        status = new("waiting-first-action", Guid.NewGuid(), time.GetUtcNow(), 0, baseline.Count, 0,
            "Waiting for the first new stable self-targeted Action 190 response; the sampling countdown has not started.");
        Baseline = new(status.ArmId, first, second);
        reason = status.Reason; return true;
    }

    private bool Check(CalibrationReadback frame, bool content)
    {
        if (!IsActive) return false;
        if (status.State == "sampling" && time.GetElapsedTime(started) >= maximumDuration) { Stop("expired", "The bounded sampling window expired after the first valid response."); return false; }
        if (frame.SessionEpoch != Baseline!.First.SessionEpoch)
        { Stop("discarded", "The login or territory session changed; a new explicit Arm is required."); return false; }
        if (!Valid(frame) || player == null || !SameIdentity(player, frame.Player, content))
        { Stop("unavailable", "Normal-online player identity or readback bounds changed."); return false; }
        return true;
    }
    private CalibrationEffectSlot? Candidate(CalibrationReadback frame) => frame.Slots.FirstOrDefault(slot =>
        slot.GlobalSequence != 0 && !baseline.Contains(slot.GlobalSequence) && !seen.Contains(slot.GlobalSequence) && !baselineSignatures.Contains(Signature(slot))
        && slot.ActionId == 190 && slot.ActionType == (byte)ActionType.Action
        && slot.SourceId == frame.Player.EntityId && slot.TargetId == frame.Player.EntityId
        && frame.Cast.ActionId == 190 && frame.Cast.ActionType == (byte)ActionType.Action && frame.Cast.GlobalSequence == slot.GlobalSequence
        && frame.Cast.TargetCount == 1 && slot.TargetIndex < frame.Cast.TargetCount && frame.Cast.TargetIds[slot.TargetIndex] == frame.Player.EntityId);

    public bool ShouldInspect(CalibrationReadback frame) => Check(frame, false) && Candidate(frame) != null;
    public CombatCalibrationSample? Observe(CalibrationReadback first, CalibrationReadback second)
    {
        if (!Check(first, true) || !Check(second, true)) return null;
        var candidate = Candidate(first);
        if (candidate == null) return null;
        seen.Add(candidate.GlobalSequence);
        if (!SamePair(first, second, true))
        { NoteSkip("Response/profile/global copies changed between independent reads."); return null; }
        if (first.Profile == null || ProfileKey(first.Profile) != profileKey || GlobalsKey(first.GlobalNumbers) != globalKey)
        { Stop("discarded", "Profile or macro globals no longer match the armed baseline; a new explicit Arm is required."); return null; }
        var repeated = second.Slots[candidate.Slot];
        if (repeated.GlobalSequence != candidate.GlobalSequence || second.Cast.GlobalSequence != candidate.GlobalSequence)
        { NoteSkip("The response sequence changed between copies."); return null; }
        var sample = new CombatCalibrationSample(status.ArmId, samples.Count, first, second, candidate.Slot);
        if (status.State == "waiting-first-action")
        {
            started = time.GetTimestamp();
            status = status with { State = "sampling", SamplingStartedAt = time.GetUtcNow() };
        }
        samples.Add(sample); status = status with { SampleCount = samples.Count, Reason = "A new matching response was retained as two independent managed copies." };
        if (samples.Count == status.RequiredSamples) Stop("complete", "Five valid self-targeted Physick responses were retained; sampling completed automatically.");
        return sample;
    }
    public void Skip(uint sequence, string reason) { if (sequence != 0) seen.Add(sequence); NoteSkip(reason); }
    private void NoteSkip(string reason) => status = status with { SkippedCount = status.SkippedCount + 1, Reason = reason };
    public void Stop(string state, string reason) => status = status with { State = state, Reason = reason };
}
