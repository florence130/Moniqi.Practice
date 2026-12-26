using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Game.Party;

// The party's faked limit break gauge. Solo in the inn the real gauge is empty, so Set sends the
// local player the gauge's ActorControlSelf, for display only: the real values are saved once and
// sent back when the party despawns. The client gates presses on it; the request packet is eaten
// by the firewall.
public sealed class LimitBreakGauge
{
    private const ushort UnitsPerBar = 10000;
    private byte bars = 3;
    private ushort unitsPerTick = 220;
    private bool restartTickAfterSpend;

    private readonly Func<ActorControl?> player;
    private ushort units;
    private LimitBreakBars? saved;

    internal LimitBreakGauge(Func<ActorControl?> player) => this.player = player;

    public int FilledBars => units / UnitsPerBar;
    public ushort CurrentUnits => units;
    public byte AvailableBars => bars;
    public bool Locked { get; private set; }
    public bool BotUsageDisabled { get; private set; }
    private ushort? pendingManualUnits;
    private byte? pendingManualBars;
    public Guid ObservationEpoch { get; private set; } = Guid.NewGuid();
    public long Revision { get; private set; }
    private long passiveRevisions;
    internal long CastRevision => Revision - passiveRevisions;
    public bool PassiveGenerationEnabled { get; private set; }
    public string GenerationScope { get; private set; } = "Disabled: no reference policy or observed gauge stream configured.";
    private double lastReferenceClock, referenceRemainder;

    public bool ConfigureReferencePassive(IEnumerable<LimitBreakPartyMember> roster)
    {
        bars = 3;
        unitsPerTick = 220;
        restartTickAfterSpend = false;
        return ConfigureRoster(roster);
    }

    internal bool ConfigureEncounterPassive(IEnumerable<LimitBreakPartyMember> roster, byte availableBars, ushort tickUnits, double clock)
    {
        if (!double.IsFinite(clock) || clock < lastReferenceClock ||
            (availableBars, tickUnits) is not ((2, 140) or (3, 110) or (3, 220)))
            throw new ArgumentOutOfRangeException(nameof(availableBars));
        AdvanceReferencePassive(clock, true);
        var requiredBars = Locked || pendingManualBars.HasValue
            ? (byte)Math.Clamp(Math.Max((int)availableBars, Math.Max((int)(pendingManualBars ?? 0), (units + UnitsPerBar - 1) / UnitsPerBar)), 1, 3)
            : availableBars;
        bars = requiredBars;
        unitsPerTick = tickUnits;
        restartTickAfterSpend = true;
        units = (ushort)Math.Min(units, bars * UnitsPerBar);
        var enabled = ConfigureRoster(roster);
        GenerationScope = enabled
            ? $"Selected encounter: unique-job 8-party, {bars} bars, +{unitsPerTick} units / 3 encounter seconds; active gains and initial server tick offset uncalibrated."
            : GenerationScope;
        saved ??= Natives.LimitBreak.Read();
        Revision++;
        player()?.SetLimitBreakGauge(bars, units, UnitsPerBar);
        return enabled;
    }

    private bool ConfigureRoster(IEnumerable<LimitBreakPartyMember> roster)
    {
        var members = roster.ToArray();
        PassiveGenerationEnabled = members.Length == 8 && members.All(MatchesJobFamily) && members.Select(m => m.JobId).Distinct().Count() == 8
            && members.Count(m => m.Role is PartyRole.MainTank or PartyRole.OffTank) == 2
            && members.Count(m => m.Role is PartyRole.RegenHealer or PartyRole.ShieldHealer) == 2
            && members.Count(m => m.Role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB or PartyRole.PhysRangedDps or PartyRole.CasterDps) == 4;
        GenerationScope = PassiveGenerationEnabled ? "Reference only: standard unique-job 8-party, 3 bars, +220 units / 3 encounter seconds; CN tick offset and phase resets uncalibrated."
            : "Disabled: reference policy only supports 2 tanks, 2 healers, 4 DPS and eight distinct jobs.";
        return PassiveGenerationEnabled;
    }

    private static bool MatchesJobFamily(LimitBreakPartyMember member)
    {
        var action = Natives.Data.ClassJob(member.JobId)?.LimitBreak1 ?? 0;
        var tank = Natives.Data.ClassJob(21)?.LimitBreak1 ?? 0;
        var healer = Natives.Data.ClassJob(24)?.LimitBreak1 ?? 0;
        if (action == 0 || tank == 0 || healer == 0) return false;
        return member.Role switch
        {
            PartyRole.MainTank or PartyRole.OffTank => action == tank,
            PartyRole.RegenHealer or PartyRole.ShieldHealer => action == healer,
            _ => action != tank && action != healer,
        };
    }

    public void AdvanceReferencePassive(double elapsedSeconds, bool encounterActive)
    {
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds < lastReferenceClock) return;
        var delta = elapsedSeconds - lastReferenceClock;
        lastReferenceClock = elapsedSeconds;
        if (encounterActive && elapsedSeconds > 0.5)
        {
            pendingManualUnits = null;
            pendingManualBars = null;
        }
        if (!PassiveGenerationEnabled || !encounterActive || Locked) return;
        referenceRemainder += delta;
        var ticks = Math.Floor(referenceRemainder / 3);
        referenceRemainder -= ticks * 3;
        if (ticks > 0) AddReferenceUnits((uint)Math.Min(bars * UnitsPerBar, ticks * unitsPerTick));
    }

    internal void CreditEdenActiveGain(bool singleTargetHeal = false)
    {
        if (!Locked && PassiveGenerationEnabled && restartTickAfterSpend && bars == 3 && unitsPerTick == 220)
            AddReferenceUnits(singleTargetHeal ? 600u : 300u);
    }

    // Active gains use the encounter's existing gauge and cast revision.
    // An observed stream, a manual lock or an unsupported roster takes precedence.
    internal void CreditEncounterGain(ushort units)
    {
        if (!Locked && PassiveGenerationEnabled && restartTickAfterSpend && bars == 3 && unitsPerTick is 110 or 220)
            AddReferenceUnits(units);
    }

    internal void CreditDragonsongP5Mechanic(bool doomCleanse)
    {
        if (!Locked && PassiveGenerationEnabled && restartTickAfterSpend && bars == 3 && unitsPerTick == 220)
            AddReferenceUnits(doomCleanse ? 1875u : 2500u);
    }

    internal void CreditDragonsongAlternativeEnd()
    {
        if (!Locked && PassiveGenerationEnabled && restartTickAfterSpend && bars == 3 && unitsPerTick == 220)
            AddReferenceUnits(1800u);
    }

    private void AddReferenceUnits(uint amount)
    {
        if (Locked) return;
        var next = (ushort)Math.Min((uint)(bars * UnitsPerBar), units + amount);
        if (next == units) return;
        saved ??= Natives.LimitBreak.Read();
        units = next;
        passiveRevisions++;
        Revision++;
        player()?.SetLimitBreakGauge(bars, units, UnitsPerBar);
    }

    public LimitBreakObservation? LastObservation { get; private set; }
    private readonly HashSet<string> observedEvents = new(StringComparer.Ordinal);
    private long lastObservedMilliseconds = -1;

    public bool TryApplyObservation(LimitBreakObservation observation, out string reason)
    {
        reason = "Observation rejected: stale run/revision, invalid units/provenance, duplicate or reversed time.";
        if (observation.Epoch != ObservationEpoch || observation.ExpectedRevision != Revision
            || observation.TimestampMilliseconds < 0 || observation.TimestampMilliseconds < lastObservedMilliseconds
            || observation.BarCount != bars || observation.UnitsPerBar != UnitsPerBar || observation.CurrentUnits > bars * UnitsPerBar
            || string.IsNullOrWhiteSpace(observation.SourceReference) || string.IsNullOrWhiteSpace(observation.EventReference)
            || observation.SourceSha256 is not { Length: 64 } || observation.SourceSha256.Any(c => !char.IsAsciiHexDigit(c))) return false;
        var identity = observation.SourceSha256.ToUpperInvariant() + ":" + observation.EventReference;
        if (!observedEvents.Add(identity)) return false;
        saved ??= Natives.LimitBreak.Read();
        units = observation.CurrentUnits;
        lastObservedMilliseconds = observation.TimestampMilliseconds;
        LastObservation = observation;
        PassiveGenerationEnabled = false;
        GenerationScope = "Explicit observed gauge stream; passive reference disabled to avoid double generation.";
        Revision++;
        player()?.SetLimitBreakGauge(bars, units, UnitsPerBar);
        reason = "Applied explicit gauge observation; no generation formula inferred.";
        return true;
    }

    public void Set(float bars)
    {
        if (!float.IsFinite(bars)) throw new ArgumentOutOfRangeException(nameof(bars));
        if (Locked)
        {
            units = (ushort)Math.Min(units, this.bars * UnitsPerBar);
            saved ??= Natives.LimitBreak.Read();
            player()?.SetLimitBreakGauge(this.bars, units, UnitsPerBar);
            return;
        }
        if (pendingManualUnits is { } manual)
        {
            pendingManualUnits = null;
            pendingManualBars = null;
            if (manual > this.bars * UnitsPerBar)
                this.bars = (byte)Math.Clamp((manual + UnitsPerBar - 1) / UnitsPerBar, 1, 3);
            Revision++;
            units = (ushort)Math.Min(manual, this.bars * UnitsPerBar);
            saved ??= Natives.LimitBreak.Read();
            player()?.SetLimitBreakGauge(this.bars, units, UnitsPerBar);
            return;
        }
        Revision++;
        units = (ushort)(Math.Clamp(bars, 0f, this.bars) * UnitsPerBar);
        saved ??= Natives.LimitBreak.Read();
        player()?.SetLimitBreakGauge(this.bars, units, UnitsPerBar);
    }

    public void SetManual(float filledBars)
    {
        if (!float.IsFinite(filledBars)) throw new ArgumentOutOfRangeException(nameof(filledBars));
        var clamped = Math.Clamp(filledBars, 0f, 3f);
        SetManualUnits((int)Math.Round(clamped * UnitsPerBar));
    }

    public void SetManualUnits(int targetUnits)
    {
        var clampedUnits = (ushort)Math.Clamp(targetUnits, 0, 3 * UnitsPerBar);
        var neededBars = (byte)Math.Clamp((clampedUnits + UnitsPerBar - 1) / UnitsPerBar, 1, 3);
        if (bars < 1) bars = 3;
        if (neededBars > bars) bars = neededBars;
        units = (ushort)Math.Min(clampedUnits, bars * UnitsPerBar);
        if (lastReferenceClock <= 0.5)
        {
            pendingManualUnits = units;
            pendingManualBars = bars;
        }
        saved ??= Natives.LimitBreak.Read();
        Revision++;
        player()?.SetLimitBreakGauge(bars, units, UnitsPerBar);
    }

    public void SetLocked(bool locked)
    {
        Locked = locked;
        if (locked && lastReferenceClock <= 0.5)
        {
            pendingManualUnits = units;
            pendingManualBars = bars;
        }
    }

    public void SetBotUsageDisabled(bool disabled) => BotUsageDisabled = disabled;

    internal void ApplyControl(int? targetUnits, bool? locked, bool? reserve)
    {
        if (targetUnits.HasValue) SetManualUnits(targetUnits.Value);
        if (locked.HasValue) SetLocked(locked.Value);
        if (reserve.HasValue) SetBotUsageDisabled(reserve.Value);
    }

    internal void FollowHost(byte available, ushort current, bool locked, bool reserve)
    {
        if (available is < 1 or > 3 || current > available * UnitsPerBar) return;
        Locked = locked;
        BotUsageDisabled = reserve;
        pendingManualUnits = pendingManualBars = null;
        PassiveGenerationEnabled = false;
        GenerationScope = "Room host";
        if (bars == available && units == current) return;
        saved ??= Natives.LimitBreak.Read();
        bars = available;
        units = current;
        Revision++;
        player()?.SetLimitBreakGauge(bars, units, UnitsPerBar);
    }

    internal void Spend()
    {
        pendingManualUnits = null;
        pendingManualBars = null;
        Revision++;
        if (restartTickAfterSpend) referenceRemainder = 0;
        if (!Locked) units = 0;
        player()?.SetLimitBreakGauge(bars, units, UnitsPerBar);
    }

    internal void Restore()
    {
        Revision++;
        ObservationEpoch = Guid.NewGuid();
        observedEvents.Clear();
        PassiveGenerationEnabled = false;
        GenerationScope = "Disabled: run ended; new run requires explicit configuration.";
        lastReferenceClock = referenceRemainder = 0;
        lastObservedMilliseconds = -1;
        LastObservation = null;
        Locked = false;
        BotUsageDisabled = false;
        pendingManualUnits = null;
        pendingManualBars = null;
        units = 0;
        bars = 3;
        unitsPerTick = 220;
        restartTickAfterSpend = false;
        if (saved is not { } s) return;
        saved = null;
        player()?.SetLimitBreakGauge(s.BarCount, s.CurrentUnits, s.BarUnits);
    }
}

public sealed record LimitBreakObservation(Guid Epoch, long ExpectedRevision, long TimestampMilliseconds,
    byte BarCount, ushort UnitsPerBar, ushort CurrentUnits, string SourceReference, string SourceSha256, string EventReference);

public sealed record LimitBreakPartyMember(uint JobId, PartyRole Role);

