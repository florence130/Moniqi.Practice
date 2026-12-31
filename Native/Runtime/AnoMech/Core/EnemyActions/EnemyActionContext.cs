using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Core.EnemyActions;

// One resolve of one cast, shared by its effects in list order. What it decides for each target
// becomes that target's entries in the ActionEffect.
public sealed class EnemyActionContext
{
    // Never removed from, so it enumerates in insertion order.
    private readonly Dictionary<SimCharacter, TargetOutcome> outcomes = [];
    private readonly List<(SimStatus Status, float RevealAt)> hiddenStatuses = [];
    private readonly List<(SimCharacter, ushort)> impactRemovals = [];
    private readonly List<ImpactStatusApplication> impactStatuses = [];

    internal EnemyActionContext(EnemyAction action, SimCharacter caster, SimCharacter? target, Placement origin, SimParty party, float releaseDelay,
        IDutyNumbers? numbers = null, Rng? damageRng = null, SimWorld? world = null)
    {
        World = world;
        this.releaseDelay = releaseDelay;
        Numbers = numbers;
        DamageRng = damageRng ?? Rng.Detached;
        Action = action;
        Caster = caster;
        Target = target;
        Origin = origin;
        Party = party;
    }

    // From this resolve to the ActionEffect: a cast's CastSpec.ActionEffectOffset, 0 for an instant action.
    private readonly float releaseDelay;

    public EnemyAction Action { get; }
    // An enemy, or a party member using an action through SimParty.Act.
    public SimCharacter Caster { get; }
    public SimCharacter? Target { get; }
    public Placement Origin { get; }
    public SimParty Party { get; }
    // The duty's numbers (SimWorld.Numbers), and the stream their variance draws from.
    internal IDutyNumbers? Numbers { get; }
    internal SimWorld? World { get; }
    internal bool ResolvesProtectionAtImpact => Numbers?.ResolvesProtectionAtImpact(Action.ActionId) == true;
    // The helper delivers the hit. Read the original enemy's outgoing debuffs at the same snapshot.
    internal IEnumerable<ushort> OutgoingDebuffs(SimEnemy? owner = null)
    {
        var helperStatuses = Numbers?.EnemyDebuffs(Caster) ?? [];
        owner ??= Action.DamageOwner is { IsCurrent: true, Actor: SimEnemy original } ? original : null;
        return owner == null ? helperStatuses : helperStatuses.Concat(owner.ActiveStatusSnapshot
            .Select(s => s.StatusId).Where(IncomingDamage.IsOutgoingDebuff)).Distinct();
    }
    internal Rng DamageRng { get; }
    // Everyone the area caught, nearest to Origin first.
    public IReadOnlyList<SimCharacter> Hits { get; internal set; } = [];

    // The NPCs the area caught, the caster aside; effects reach them only through OnNpcs.
    public IReadOnlyList<SimEnemy> NpcHits { get; internal set; } = [];
    internal Func<EnemyActionResponseDisposition>? ExternalResponse { get; private set; }
    public void RegisterExternalResponse(Func<EnemyActionResponseDisposition> response)
    {
        if (ExternalResponse != null) throw new InvalidOperationException("An action response already has an owner.");
        ExternalResponse = response ?? throw new ArgumentNullException(nameof(response));
    }

    // Decided now; the character dies to this action after TimingSpec.DamageDelay. The first kill wins.
    public void Kill(SimCharacter who, string? explanation = null, bool piercesTankProtection = false)
    {
        if (who.ResurrectionActionLocked) return;
        var outcome = Outcome(who);
        if (outcome.Killed) return;
        outcome.PiercesTankProtection = Action.PiercesTankProtection || piercesTankProtection;
        if (!outcome.PiercesTankProtection && IncomingDamage.HasSelfProtection(who)) return;
        outcome.Killed = true;
        outcome.Explanation = explanation;
    }

    public bool IsKilled(SimCharacter who) => !who.PracticeProtected && outcomes.TryGetValue(who, out var outcome) && outcome.Killed;

    // The largest hit is the one shown.
    public void ShowDamage(SimCharacter who, uint amount, DamageKind kind)
    {
        if (who.PracticeProtected || who.ResurrectionActionLocked) amount = 0;
        var outcome = Outcome(who);
        if (outcome.Damage is not { } shown || amount > shown.Amount) outcome.Damage = (amount, kind);
    }

    // Decided now; moves the character after `delay` (null = TimingSpec.DamageDelay), unless it died
    // meanwhile. knockbackRow goes into the ActionEffect; null for a push with no Knockback sheet
    // row. The first push wins.
    public void Knockback(SimCharacter who, float distance, float speed, float? delay = null, uint? knockbackRow = null,KnockbackResistance resistance=KnockbackResistance.Unreviewed)
    {
        if (who.ResurrectionActionLocked) return;
        if(resistance==KnockbackResistance.Resistible&&who.HasConfirmedKnockbackImmunity)return;
        var row = knockbackRow is { } id ? Natives.Data.Knockback(id) : null;
        var from = row switch
        {
            { AwayFromTarget: true } when Target is not null => Target.Position,
            // Pushed along the caster's facing: away from a point right behind the pushed one.
            { Direction: 3 } => who.Position - new System.Numerics.Vector3(System.MathF.Sin(Caster.Rotation), 0f, System.MathF.Cos(Caster.Rotation)),
            _ => Caster.Position,
        };
        Outcome(who).Push ??= new Push(from, distance, speed, delay, knockbackRow);
    }

    public void Attract(SimCharacter who, ushort maxDistance, byte speed, byte minRemainingDistance)
    {
        // No practice-protection exit: a pull places the character into the mechanic (SimCharacter.Force).
        Outcome(who).Attraction ??= new(Caster.Position, maxDistance, speed, minRemainingDistance);
    }

    // HP taken at TimingSpec.DamageDelay, unless the character died meanwhile; adds up over the
    // action's hits. Kills when it empties the HP (SimCharacter.ApplyDamage).
    public void TakeHealth(SimCharacter who, uint amount, DamageKind? kind = null, bool requireOriginalRelease = false)
    {
        if (who.PracticeProtected || who.ResurrectionActionLocked || amount == 0) return;
        var outcome = Outcome(who);
        outcome.HealthDamageKind = outcome.HealthDamage == 0 ? kind : outcome.HealthDamageKind == kind ? kind : null;
        outcome.HealthDamage += amount;
        outcome.RequireOriginalRelease |= requireOriginalRelease;
    }

    internal void ReduceToOne(SimCharacter who)
    {
        if (who.Health <= 1 || who.PracticeProtected || who.ResurrectionActionLocked) return;
        TakeHealth(who, who.Health - 1, DamageKind.Unique, requireOriginalRelease: true);
        Outcome(who).LeaveOneAtImpact = true;
    }

    // Shown as a dodge, for one who escaped the action, e.g. by facing a gaze correctly.
    public void Dodge(SimCharacter who) => Outcome(who).Dodged = true;
    public void MarkHit(SimCharacter who) => Outcome(who).VisualHit = true;

    // Applied now, so effects after this one see it, and shown to the client, from the caster, with
    // the ActionEffect. delayToEffectResult: shown only with the EffectResult at TimingSpec.DamageDelay.
    // Either way the full duration runs from when it shows. entryParam goes in the ActionEffect's gain entry.
    public void AddStatus(SimCharacter who, ushort statusId, float duration = 0f, int stacks = 1, bool delayToEffectResult = false,
        byte entryParam = 0)
    {
        var revealAt = delayToEffectResult ? MathF.Max(Action.Timing.DamageDelay, releaseDelay) : releaseDelay;
        var delay = duration > 0f ? revealAt : 0f;
        if (who.AddStatus(statusId, duration + delay, stacks, overrideStacks: false, sourceObject: default, broadcastAddEvent: false, hidden: revealAt > 0f,
                appliedBy: (Action, Caster)) is not { Slot: >= 0 } status) return;
        status.ShownAsFrom(Caster);
        Outcome(who).StatusGains.Add((statusId, entryParam));
        if (status.Hidden) hiddenStatuses.Add((status, revealAt));
    }

    // Taken off at TimingSpec.DamageDelay, unless the character died meanwhile.
    public void RemoveStatusAtImpact(SimCharacter who, ushort statusId) => impactRemovals.Add((who, statusId));

    internal void AddImpactStatus(SimCharacter who, ushort statusId, float duration, ushort param = 1)
    {
        if (statusId == 0 || param == 0 || !float.IsFinite(duration) || duration <= 0 || duration > 3600)
            throw new ArgumentOutOfRangeException(nameof(duration));
        if (IsKilled(who) || ActionActorSnapshot.Capture(who) is not { } recipient) return;
        var outcome = Outcome(who);
        if (outcome.StatusGains.Exists(gain => gain.StatusId == statusId))
            throw new InvalidOperationException("One release cannot attach the same impact status twice to one recipient.");
        outcome.StatusGains.Add((statusId, 0));
        impactStatuses.Add(new(recipient, statusId, duration, param));
    }

    internal sealed record ImpactStatusApplication(ActionActorSnapshot Recipient, ushort StatusId, float Duration, ushort Param);
    internal IReadOnlyList<ImpactStatusApplication> ImpactStatuses => impactStatuses;
    internal IReadOnlyCollection<TargetOutcome> Outcomes => outcomes.Values;

    // Scripted HP amounts (mechanic failure and fixed NPC damage) bypass tank protection.
    internal void TakeConfirmedHealth(SimWorld world, SimCharacter who, uint amount, DamageKind kind)
        => TakeConfirmedHealth(world, who, amount, kind, 0, admitTankProtection: false);

    internal void TakeConfirmedHealth(SimWorld world, SimCharacter who, uint amount, DamageKind kind,
        uint beforePartyDefense, bool admitTankProtection = true, uint? beforeMitigation = null)
    {
        var outcome = Outcome(who);
        if (outcome.ConfirmedDamage != null || outcome.HealthDamage != 0 || outcome.Killed)
            throw new InvalidOperationException("One recipient cannot combine confirmed and default health settlement.");
        outcome.ConfirmedDamage = new(world, Caster, who, amount, kind, admitTankProtection && ResolvesProtectionAtImpact,
            beforePartyDefense, admitTankProtection) { BeforeMitigation = beforeMitigation, PiercesShields = Action.PiercesShields };
        outcome.Damage = (amount, kind);
    }
    internal IReadOnlyList<(SimStatus Status, float RevealAt)> HiddenStatuses => hiddenStatuses;
    internal IReadOnlyList<(SimCharacter Who, ushort StatusId)> ImpactRemovals => impactRemovals;

    private TargetOutcome Outcome(SimCharacter who)
    {
        if (outcomes.TryGetValue(who, out var outcome)) return outcome;
        outcome = new TargetOutcome(who);
        outcomes.Add(who, outcome);
        return outcome;
    }

    internal sealed class TargetOutcome(SimCharacter target)
    {
        public SimCharacter Target { get; } = target;
        public long Life { get; } = target.LifeRevision;
        public long? KillingImpactLife { get; set; }
        public bool CanShowImpact => Target.LifeRevision == Life ||
            Target.Dead && Target.LifeRevision == KillingImpactLife;
        public (uint Amount, DamageKind Kind)? Damage { get; set; }
        public uint HealthDamage { get; set; }
        public bool RequireOriginalRelease { get; set; }
        public bool LeaveOneAtImpact { get; set; }
        public DamageKind? HealthDamageKind { get; set; }
        internal ConfirmedEnemyDamage? ConfirmedDamage { get; set; }
        public bool Killed { get; set; }
        public bool PiercesTankProtection { get; set; }
        public bool Dodged { get; set; }
        public bool VisualHit { get; set; }
        public string? Explanation { get; set; }
        public Push? Push { get; set; }
        public Attraction? Attraction { get; set; }
        public List<(ushort StatusId, byte EntryParam)> StatusGains { get; } = [];
    }

    internal sealed record Push(System.Numerics.Vector3 From, float Distance, float Speed, float? Delay, uint? KnockbackRow);
    internal sealed record Attraction(System.Numerics.Vector3 Center, ushort MaxDistance, byte Speed, byte MinRemainingDistance);
}
