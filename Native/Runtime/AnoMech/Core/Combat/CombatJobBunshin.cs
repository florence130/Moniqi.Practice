#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private sealed class BunshinTarget(CombatActorToken token, int number)
    {
        public readonly CombatActorToken Token = token;
        public readonly int Number = number;
        public readonly Guid Execution = Guid.NewGuid();
        public bool Retired;
    }

    private sealed record BunshinApplication(BunshinTarget[] Targets, CombatBunshinAction Rule, double SourceTime)
    {
        public bool Attempted;
    }

    private sealed record BunshinImpact(BunshinTarget Target, CombatActorState Actor, CombatDamageAdmissionQuote Admission,
        CombatHitResult? Hit, ActionEffectTarget Entry);
    private readonly Dictionary<string, BunshinApplication> bunshinApplications = [];

    private IDisposable? bunshinImpactView;
    private void PresentBunshinImpacts(List<BunshinImpact> impacts)
    {
        if (!ManualTargeting || transport is not OwnedWorldCombatTransport native) return;
        try
        {
            bunshinImpactView?.Dispose();
            bunshinImpactView = native.ShowBunshinImpact(source, impacts.Where(i => i.Hit != null)
                .Select(i => i.Actor.Position + System.Numerics.Vector3.UnitY).ToArray());
        }
        catch (Exception error) { SummonReason = "Bunshin hit cue unavailable: " + error.Message; }
    }

    private void CaptureBunshinInput(CombatJobModelAction skill, string origin, IReadOnlyList<CombatActorToken> targets, bool healing)
    {
        if (BunshinProfileId == null || Resource("BUNSHIN") <= 0 || CombatBunshinSettlement.Action(skill.Key) is not { } rule) return;
        if (healing || targets.Count is < 1 or > 16 || !rule.Area && targets.Count != 1 || skill.ActionId != rule.ParentAction)
            throw new InvalidOperationException("Bunshin requires its original hostile weapon input.");
        var roster = targets.Select(t => new BunshinTarget(t, enemyNumbers[t])).ToArray();
        bunshinApplications.Add(origin, new(roster, rule, snapshot.GetProperty("time").GetDouble()));
        foreach (var target in roster)
            ((ICombatSourceLifeObserver)transport).RegisterSourceLifeObserver(target.Token, target, () => target.Retired = true);
    }

    private void RetireBunshin(BunshinApplication plan)
    {
        foreach (var target in plan.Targets)
        {
            target.Retired = true;
            ((ICombatSourceLifeObserver)transport).UnregisterSourceLifeObserver(target.Token, target);
        }
    }

    private void RetireBunshinApplications(string? origin = null)
    {
        if (origin == null) { bunshinImpactView?.Dispose(); bunshinImpactView = null; }
        foreach (var pair in bunshinApplications)
            if (origin == null || pair.Key == origin) RetireBunshin(pair.Value);
    }

    private CombatHitInput[] BunshinInputs(JsonElement potency, JsonElement tag, BunshinApplication plan)
    {
        var inputs = potency.GetProperty("numericTargets").EnumerateArray().Select(CombatHitInput.Read).ToArray();
        var numbers = plan.Targets.Select(t => t.Number);
        var calculation = tag.GetProperty("snapshotTime").GetDouble();
        var application = potency.GetProperty("applicationTime").GetDouble();
        if (potency.GetProperty("sourceTime").GetDouble() != plan.SourceTime || potency.GetProperty("snapshotTime").GetDouble() != calculation ||
            Math.Abs(calculation - plan.SourceTime - CombatBunshinSettlement.CalculationDelaySeconds) > 1e-7 ||
            Math.Abs(application - calculation - plan.Rule.ApplicationDelaySeconds) > 1e-7 ||
            !inputs.Select(i => i.Target).SequenceEqual(numbers) ||
            !potency.GetProperty("targets").EnumerateArray().Select(t => t.GetInt32()).SequenceEqual(numbers) ||
            !potency.GetProperty("perTarget").EnumerateArray().Select(t => t.GetProperty("target").GetInt32()).SequenceEqual(numbers))
            throw new InvalidOperationException("Bunshin lost its original timing or ordered target roster.");
        foreach (var input in inputs)
        {
            if (input.Profile != NumericProfileId || input.SourceTime != plan.SourceTime || input.SnapshotTime != calculation ||
                input.ApplicationTime != application || !MatchesAttributeFrame(input) || input.Pet?.ActionId != plan.Rule.PetAction)
                throw new InvalidOperationException("Bunshin numerical snapshot differs from its retained application.");
            ValidateEncounterTargetSnapshot(input, false);
        }
        return inputs;
    }

    private List<BunshinImpact> BunshinImpacts(BunshinApplication plan, CombatActorState owner, JsonElement potency, CombatHitInput[] inputs, CombatAiBonus bonus)
    {
        var action = metadata(plan.Rule.PetAction);
        var parent = metadata(plan.Rule.ParentAction);
        // The embedded catalog omits shadow rows. The reviewed pair shares its attack type.
        var attackType = action?.AttackType ?? parent?.AttackType ?? (byte)0;
        if (action != null && action.ActionId != plan.Rule.PetAction || attackType is < 1 or > 6 || parent == null ||
            parent.ActionId != plan.Rule.ParentAction || !float.IsFinite(parent.EffectiveRange) || parent.EffectiveRange < 0 ||
            plan.Rule.Area && !parent.IsSelfCenteredCircle)
            throw new InvalidOperationException("Bunshin requires a valid attack type and original weapon range metadata.");
        var numeric = NumericProfileAt(potency, out var primaryPercent);
        var impacts = new List<BunshinImpact>(inputs.Length);
        var area = plan.Rule.Area ? Player.PlayerTargeting.EffectArea(parent) : default;
        bool InRange(CombatActorState target) => plan.Rule.Area
            ? area.Hits(owner.Position, owner.Rotation, owner.Position, target.Position, target.HitboxRadius, owner.HitboxRadius)
            : System.Numerics.Vector3.Distance(owner.Position, target.Position) <= parent.EffectiveRange + owner.HitboxRadius + target.HitboxRadius;
        var attributes = hitSettlement!.Timeline?.At(inputs[0].SnapshotTime).Attributes;
        // Presets use the same calibrated critical and direct hit values as their weapon swings.
        if (hitSettlement.PresetAutoAttributes is { } equipment)
            attributes = equipment with { HitAttributes = hitSettlement.ExpectedAutoHitAttributes(equipment) };
        for (var i = 0; i < inputs.Length; i++)
        {
            var original = plan.Targets[i];
            if (original.Retired || enemies.GetValueOrDefault(original.Number) != original.Token ||
                !transport.TryRead(original.Token, out var target, out _) || target is not { Alive: true, Targetable: true } ||
                target.LocalPlayer || target.Hostile == owner.Hostile || !InRange(target))
            {
                CancelledTargets++;
                continue;
            }
            var admission = CombatDamageAdmission.Quote(transport, source, original.Token, plan.Rule.PetAction, CombatDamageCategory.Pet);
            CombatHitResult? hit = null;
            if (admission.Decision.State == CombatDamageAdmissionState.Allowed)
            {
                var input = inputs[i];
                var rolls = hitSettlement.BunshinRoll!();
                hit = attributes != null
                    ? CombatBunshinSettlement.Damage(BunshinProfileId!, numeric, attributes,
                        input, rolls, MedicineAt(input), primaryPercent)
                    : CombatBunshinSettlement.RecordedDamage(BunshinProfileId!, numeric, hitSettlement.Weapon100,
                        input, rolls, MedicineAt(input), primaryPercent);
                hit = bonus.Apply(admission.Decision.Adjust(hit));
            }
            // The owner emits the shadow hit. A second combo marker would replace the player's weaponskill.
            var effects = hit == null ? CombatBlockedDamage.Effects(admission, marker: false).ToArray() : new[] {
                WithHitFlags(ActionEffectEntry.Damage(target.PracticeProtected ? 0 : hit.Amount, attackType), hit) };
            impacts.Add(new(original, target, admission, hit, new(new GameObjectId { Id = original.Token.GameObjectId }, effects)));
        }
        return impacts;
    }

    private uint ConfirmBunshinImpact(BunshinImpact impact, uint sequence, byte index)
    {
        var (target, actor, admission, hit, _) = impact;
        if (target.Retired || !transport.TryRead(source, out var owner, out _) || owner is not { Alive: true } || owner.LocalPlayer != localPlayer ||
            !transport.TryRead(target.Token, out var before, out _) || before is not { Alive: true, Targetable: true } || before.Health != actor.Health ||
            !CombatDamageAdmission.Current(transport, admission))
            throw new InvalidOperationException("Bunshin target or admission changed during response emission.");
        var delta = hit == null ? 0 : CombatDamageAdmission.Apply(transport, admission, hit.Amount, target.Execution);
        var expected = hit == null ? 0 : actor.BoundedDamage(hit.Amount);
        var health = actor.Health - expected;
        if (delta != expected || !transport.TryRead(target.Token, out var after, out _) || after?.Health != health)
            throw new InvalidOperationException("Bunshin HP application differs from its bounded delta.");
        transport.Confirm(target.Token, sequence, index, health);
        if (!transport.TryRead(target.Token, out after, out _) || after?.Health != health)
            throw new InvalidOperationException("Bunshin HP confirmation was not readable.");
        return delta;
    }

    private void ReportBunshinImpact(BunshinImpact impact, uint sequence, uint delta)
    {
        var (target, actor, admission, hit, _) = impact;
        if (hit == null)
        {
            ReportBlockedDamage(admission, target.Execution, sequence, actor.Health);
            return;
        }
        var receipt = new CombatResolutionResult(target.Execution, "applied", "Independent Bunshin reference hit. Rendered pawn unvalidated.",
            hit.Amount, delta, actor.Health, actor.Health - delta, sequence, true, ActionId: admission.ActionId, SourceEntityId: source.EntityId,
            TargetEntityId: target.Token.EntityId, NativeEmitterEntityId: source.EntityId);
        completed(WithHitEvidence(receipt, hit, false));
    }

    private bool ApplyBunshin(JsonElement emitted)
    {
        var potency = emitted.GetProperty("args")[0];
        var tag = potency.GetProperty("bunshin");
        var origin = Origin(emitted);
        if (BunshinProfileId == null || origin == null || !bunshinApplications.TryGetValue(origin, out var plan) ||
            tag.GetProperty("profile").GetString() != BunshinProfileId || tag.GetProperty("origin").GetString() != origin ||
            tag.GetProperty("instance").GetString() != "bunshin:" + origin || tag.GetProperty("target").GetInt32() != plan.Targets[0].Number ||
            tag.GetProperty("parentAction").GetUInt32() != plan.Rule.ParentAction || tag.GetProperty("actionId").GetUInt32() != plan.Rule.PetAction ||
            potency.GetProperty("skill").GetString() != plan.Rule.Key || potency.GetProperty("actionId").GetUInt32() != plan.Rule.PetAction ||
            potency.GetProperty("base").GetDecimal() != plan.Rule.Potency || tag.GetProperty("sourceTime").GetDouble() != plan.SourceTime)
            throw new InvalidOperationException("Bunshin lost its original action and target identity.");
        if (plan.Attempted) return false;
        plan.Attempted = true;
        var current = plan.Targets[0];
        uint sequence = 0;
        var started = false;
        try
        {
            if (cancelledInputs.Contains(origin) || plan.Targets.All(t => t.Retired)) { CancelledTargets += plan.Targets.Length; return false; }
            if (!transport.IsFrameworkThread || !transport.Ready || !transport.TryRead(source, out var actor, out _) ||
                actor is not { Alive: true } || actor.LocalPlayer != localPlayer)
                throw new InvalidOperationException("Bunshin source ownership is unavailable.");
            var inputs = BunshinInputs(potency, tag, plan);
            var impacts = BunshinImpacts(plan, actor, potency, inputs, BonusForInput(origin));
            if (impacts.Count == 0) return false;
            var entries = impacts.Select(i => i.Entry).ToArray();
            // A single owner emission carries independently rolled, ordered shadow effects.
            started = true;
            sequence = transport.Emit(source, new(plan.Rule.PetAction, ActionType.Action, 0, checked((ushort)plan.Rule.PetAction), 0, 0,
                actor.Rotation, actor.Position, AnimationTarget: plan.Rule.Area ? new GameObjectId { Id = source.GameObjectId } : entries[0].Id,
                Targets: entries, SourceSequence: 0));
            if (sequence == 0) throw new InvalidOperationException("Bunshin response was not emitted.");
            var landed = impacts.Any(i => i.Hit != null);
            for (byte i = 0; i < impacts.Count; i++)
            {
                current = impacts[i].Target;
                var delta = ConfirmBunshinImpact(impacts[i], sequence, i);
                if (i == impacts.Count - 1)
                {
                    // Confirm one grant after all HP writes. Keep the original identity even if the first victim retired.
                    var confirmation = dispatch(new { op = "confirmedBunshin", id, profile = BunshinProfileId, origin, instance = "bunshin:" + origin,
                        target = plan.Targets[0].Number, snapshotTime = inputs[0].SnapshotTime, applicationTime = inputs[0].ApplicationTime,
                        receipt = plan.Targets[0].Execution.ToString("N"), landed });
                    ReadState(confirmation.GetProperty("state"));
                }
                ReportBunshinImpact(impacts[i], sequence, delta);
            }
            if (landed) PresentBunshinImpacts(impacts);
            return landed;
        }
        catch (Exception error)
        {
            completed(new(current.Execution, started ? "partial" : "failed", "Bunshin stopped without replay: " + error.Message, GlobalSequence: sequence,
                ResponseEmissionStarted: started, FormulaRevision: CombatBunshinSettlement.Revision, ActionId: plan.Rule.PetAction,
                SourceEntityId: source.EntityId, TargetEntityId: current.Token.EntityId));
            throw;
        }
        finally { RetireBunshin(plan); }
    }
}
