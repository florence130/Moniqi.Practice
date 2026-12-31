#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private sealed record MultiCenterInput(CombatMultiCenterHealingRule Rule, string Instance,
        ImmutableArray<CombatActorToken> Targets, CombatActorToken? Partner)
    {
        internal uint ParentGlobal { get; set; }
        internal Guid? ParentExecution { get; set; }
        internal HashSet<int> Completed { get; } = [];
    }

    private sealed record MultiCenterDelivery(MultiCenterInput Input, int Center, HashSet<CombatActorToken> Allowed);
    private readonly List<CombatMultiCenterHealingRule> multiCenterRules = [];
    private readonly Dictionary<string, MultiCenterInput> multiCenterInputs = [];
    public int AppliedHealingCenters { get; private set; }
    public string? MultiCenterHealingReason { get; private set; }
    public IReadOnlyList<CombatMultiCenterHealingRule> MultiCenterHealingRules => multiCenterRules;

    private void InitializeMultiCenterHealing()
    {
        var catalog = new CombatMultiCenterHealingRules(dispatch(new { op = "multiCenterHealingCatalog" }));
        multiCenterRules.AddRange(catalog.Rules.Where(r => r.Job == job && profile.Level >= r.MinimumLevel));
    }

    public CombatMultiCenterHealingRule? FindMultiCenterHealingRule(uint actionId)
    {
        foreach (var rule in multiCenterRules)
            if (rule.ActionId == actionId) return rule;
        return null;
    }

    private object? PrepareMultiCenterHealing(CombatJobModelAction action, string origin, bool healing,
        IReadOnlyList<CombatActorToken> requested, IReadOnlyList<CombatActorToken> friends, CombatJobActionMetadata native)
    {
        var rule = FindMultiCenterHealingRule(action.ActionId);
        if (rule == null) return null;
        if (!healing || native is not { HasTargetPermissions: true, CanTargetSelf: true, Range: 0, CastType: 2 } ||
            native.EffectRange != rule.Radius || transport is not ICombatHealingPayloadTransport modifiers ||
            transport is not ICombatPeriodicTransport || !OwnsCenterRoster(requested, friends))
            throw new InvalidOperationException("Multi-center healing requires its actual self ability, exact owned party roster and reviewed native circle; no target fallback");
        var input = new MultiCenterInput(rule, Guid.NewGuid().ToString("N"), friends.ToImmutableArray(), partnerBinding?.RecipientFor(origin));
        multiCenterInputs.Add(origin, input);
        var recipients = input.Targets.Select(target =>
        {
            var values = modifiers.ReadHealingPayloadModifiers(target);
            return new { target = target.InstanceId.ToString("N"), krasis = values.Krasis, autophysis = values.Autophysis };
        }).ToArray();
        return new { instance = input.Instance, recipients };
    }

    private bool OwnsCenterRoster(IReadOnlyList<CombatActorToken> requested, IReadOnlyList<CombatActorToken> friends) =>
        friends.Count is >= 1 and <= 8 && friends.Distinct().Count() == friends.Count && friends.Contains(source) &&
        requested.All(friends.Contains) && friends.All(t => friendlyParty.Contains(t) && transport.TryRead(t, out var actor, out _) &&
            actor is { PartyMember: true, Hostile: false });

    private MultiCenterDelivery? MultiCenterDeliveryAt(JsonElement potency)
    {
        var tag = potency.GetProperty("multiCenter");
        var origin = OriginOf(potency);
        var center = tag.GetProperty("center").GetInt32();
        if (origin == null || !multiCenterInputs.TryGetValue(origin, out var input) || center is < 0 or > 1 ||
            !tag.GetProperty("profile").ValueEquals(CombatMultiCenterHealingRules.Profile) ||
            !tag.GetProperty("instance").ValueEquals(input.Instance) || potency.GetProperty("actionId").GetUInt32() != input.Rule.ActionId ||
            !tag.GetProperty("targets").EnumerateArray().Select(t => t.GetString()).SequenceEqual(input.Targets.Select(t => t.InstanceId.ToString("N"))))
            throw new InvalidOperationException("Multi-center source event lost its frozen input/recipient identity");
        if (input.Completed.Contains(center)) return null;
        var actor = center == 0 ? source : ConfirmedPartnerCenter(input, origin);
        if (actor == null) return null;
        if (!transport.TryRead(actor, out var emitter, out _) || emitter is not { Alive: true, PartyMember: true, Hostile: false })
        {
            MultiCenterHealingReason = "The original healing center is no longer alive and owned.";
            return null;
        }
        var allowed = input.Targets.Where(t => friendlyParty.Contains(t) && transport.TryRead(t, out var member, out _) &&
            member is { Alive: true, PartyMember: true, Hostile: false } &&
            Vector3.Distance(emitter.Position, member.Position) <= input.Rule.Radius + member.HitboxRadius).ToHashSet();
        return new(input, center, allowed);
    }

    private CombatActorToken? ConfirmedPartnerCenter(MultiCenterInput input, string origin)
    {
        if (input.ParentGlobal == 0 || input.ParentExecution == null)
            throw new InvalidOperationException("A secondary healing center cannot precede its confirmed original response");
        if (input.Partner is { } partner && partnerBinding?.RecipientFor(origin) == partner &&
            transport is ICombatDancePartnerTransport link && link.ConfirmedDancePartnerCurrent(source, partner)) return partner;
        MultiCenterHealingReason = "The original partner center is absent, replaced, dead or its native link is unconfirmed; original source center is retained.";
        return null;
    }

    private void CompleteHealingCenter(MultiCenterDelivery center, uint global, Guid execution)
    {
        if (center.Center == 0)
        {
            center.Input.ParentGlobal = global;
            center.Input.ParentExecution = execution;
        }
        if (center.Input.Completed.Add(center.Center)) AppliedHealingCenters++;
        MultiCenterHealingReason = "Original source-clock dual-center healing; secondary HP/floating uses no guessed helper or ability replay. Numerical scaling and partner timeline remain reference/unverified.";
    }

    private bool ApplySecondaryHealingCenter(MultiCenterDelivery center, IReadOnlyList<SettlementTarget> targets, uint action)
    {
        if (transport is not ICombatPeriodicTransport ticks)
            throw new InvalidOperationException("Secondary healing requires the existing HP/floating channel");
        foreach (var item in targets) ConfirmSecondaryHealing(center.Input, item, action, ticks);
        CompleteHealingCenter(center, 0, Guid.Empty);
        return true;
    }

    private void ConfirmSecondaryHealing(MultiCenterInput input, in SettlementTarget item, uint action, ICombatPeriodicTransport ticks)
    {
        var target = item.Actor.Token;
        var changed = false;
        try
        {
            if (!transport.TryRead(target, out var before, out _) || before is not { Alive: true } ||
                before.Health != item.Actor.Health || before.MaxHealth != item.Actor.MaxHealth)
                throw new InvalidOperationException("Secondary recipient changed before its exact HP update");
            var delta = transport.ApplyHealing(target, item.Amount);
            changed = true;
            var applied = CombatHealthChange.Verify(transport, item.Actor, item.Amount, delta, true,
                "Secondary center native HP confirmation differs from its actual recipient");
            ticks.PresentPeriodicTick(target, item.Amount, true);
            var receipt = new CombatResolutionResult(item.Execution, "applied",
                "Source-owned secondary center HP/floating confirmed without a second ability response", item.Amount,
                applied.Delta, item.Actor.Health, applied.Health, FormulaRevision: CombatMultiCenterHealingRules.Profile,
                Calibration: "source-healing-reference-unvalidated", ActionId: action, SourceEntityId: source.EntityId,
                TargetEntityId: target.EntityId, CalculationSteps: item.ReferenceSteps,
                ParentExecutionId: input.ParentExecution, ParentGlobalSequence: input.ParentGlobal);
            ConfirmHealingFeedback(receipt, target);
            completed(receipt);
        }
        catch (Exception error)
        {
            completed(new(item.Execution, changed ? "partial" : "failed", "Secondary center stopped without replay: " + error.Message,
                FormulaRevision: CombatMultiCenterHealingRules.Profile, ActionId: action, SourceEntityId: source.EntityId,
                TargetEntityId: target.EntityId, ParentExecutionId: input.ParentExecution, ParentGlobalSequence: input.ParentGlobal));
            throw;
        }
    }
}
