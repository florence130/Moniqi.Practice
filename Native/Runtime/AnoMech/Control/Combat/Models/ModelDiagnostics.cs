#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    // Capture values on the game thread. A diagnostic response may be serialized after
    // this session has ended, so the serializer must never dereference a live model.
    private abstract class ModelDiagnostics(CombatJobModelBridge model)
    {
        public int AppliedBarriers { get; } = model.AppliedBarriers;
        public int RejectedBarriers { get; } = model.RejectedBarriers;
        public string? BarrierReason { get; } = model.BarrierReason;
        public string? LayeredBarrierReason { get; } = model.LayeredBarrierReason;
        public int ConfirmedShieldBreaks { get; } = model.ConfirmedShieldBreaks;
        public int ShieldResourceCallbacks { get; } = model.ShieldResourceCallbacks;
        public string? ShieldFeedbackReason { get; } = model.ShieldFeedbackReason;
        public bool Faulted { get; } = model.Faulted;
        public string? Failure { get; } = model.Failure;
        public int DeniedDamageTargets { get; } = model.DeniedDamageTargets;
        public int UnresolvedDamageTargets { get; } = model.UnresolvedDamageTargets;
        public string? DamageAdmissionReason { get; } = model.DamageAdmissionReason;
        public IReadOnlyList<CombatJobFriendlyLinkState> FriendlyLinks { get; } = model.FriendlyLinks;
        public string? FriendlyLinkReason { get; } = model.FriendlyLinkReason;
        public string? HealingPayloadReason { get; } = model.HealingPayloadReason;
        public string? DispelReason { get; } = model.DispelReason;
        public int AppliedDispels { get; } = model.AppliedDispels;
        public string? VitalReason { get; } = model.VitalReason;
        public int AppliedVitalTransitions { get; } = model.AppliedVitalTransitions;
        public string? DeathProtectionReason { get; } = model.DeathProtectionReason;
        public int AppliedDeathRecoveries { get; } = model.AppliedDeathRecoveries;
        public string? ResurrectionReason { get; } = model.ResurrectionReason;
        public int AppliedResurrections { get; } = model.AppliedResurrections;
        public string? SourceDeathStateReason { get; } = model.SourceDeathStateReason;
        public string? CompositeHealingReason { get; } = model.CompositeHealingReason;
        public int AppliedHitRecoveries { get; } = model.AppliedHitRecoveries;
        public string? HitRecoveryReason { get; } = model.HitRecoveryReason;
        public int AppliedDependentRecoveries { get; } = model.AppliedDependentRecoveries;
        public string? DependentRecoveryReason { get; } = model.DependentRecoveryReason;
        public string? LinkedRecoveryReason { get; } = model.LinkedRecoveryReason;
        public int AppliedLinkedRecoveries { get; } = model.AppliedLinkedRecoveries;
        public string? AuraHealingReason { get; } = model.AuraHealingReason;
        public JsonElement ActiveAuras { get; } = model.ActiveAuras;
        public string? WeaponHitRecoveryReason { get; } = model.WeaponHitRecoveryReason;
        public int AppliedWeaponHitRecoveries { get; } = model.AppliedWeaponHitRecoveries;
        public IReadOnlyList<CombatSummonView> Summons { get; } = model.Summons;
        public string? SummonReason { get; } = model.SummonReason;
        public string? PetCommandReason { get; } = model.PetCommandReason;
        public int PendingSummonEvents { get; } = model.PendingSummonEvents;
        public string? TankStatusProfile { get; } = model.TankStatusProfile;
        public string? DsrHealerSupportProfile { get; } = model.DsrHealerSupportProfile;
        public string? DsrHealerSupportReason { get; } = model.DsrHealerSupportReason;
        public object? DsrTemperanceSnapshot { get; } = model.DsrTemperanceSnapshot;
        public JsonElement State { get; } = model.Snapshot;
    }

    private sealed class NpcDiagnostics(SimPartyNpc source, CombatJobModelBridge model) : ModelDiagnostics(model)
    {
        public uint EntityId { get; } = source.EntityId;
        public byte ClassJob { get; } = source.ClassJob;
        public object WeaponContext { get; } = CaptureNpcWeaponContext(source);
        public int AppliedEvents { get; } = model.AppliedEvents;
        public int DeferredAutoAttacks { get; } = model.DeferredAutoAttacks;
        public int CancelledTargets { get; } = model.CancelledTargets;
        public int LateCancellationConfirmations { get; } = model.LateCancellationConfirmations;
    }

    private sealed record InputDiagnostics(ushort SourceSequence, uint Action, ulong Target, string Sequence, uint RecipientEntityId);

    private sealed class PlayerDiagnostics(ClientCombatRuntime owner, CombatJobModelBridge model) : ModelDiagnostics(model)
    {
        // The lower-case spelling is part of the existing control response.
        public uint playerModelJob { get; } = owner.playerModelJob;
        public CombatPlayerModelClock? InputClock { get; } = owner.playerModelClock;
        public InputDiagnostics[] Inputs { get; } = owner.playerSourceInputs.TakeLast(32).Select(static pair =>
            new InputDiagnostics(pair.Key, pair.Value.Action, pair.Value.Target, pair.Value.Sequence, pair.Value.Recipient.EntityId)).ToArray();
        public string? InputFailure { get; } = owner.playerModelFailure;
        public object? InputFailureContext { get; } = owner.playerInputFailureContext;
        public string? GaugeFailure { get; } = owner.playerGaugeFailure;
        public string? RecastFailure { get; } = owner.playerRecastFailure;
        public string? RecastStatus { get; } = owner.playerRecastStatus;
        public object[] Confirmations { get; } = owner.playerSourceConfirmations.ToArray();
    }

    private object JobModelSnapshot
    {
        get
        {
            var fight = Fight.Of(game.World);
            return new
            {
                CombatJobModelBridge.Revision,
                Actors = liveJobModels.Select(static pair => new NpcDiagnostics(pair.Key, pair.Value)).ToArray(),
                Player = playerModel == null ? null : new PlayerDiagnostics(this, playerModel),
                P1Preparation = P1PreparationSnapshot,
                FixedDragoon = FixedDragoonPlanSnapshot,
                P1Support = fight?.P1SupportSnapshot,
                PlayerP1Support = PlayerP1SupportSnapshot,
                P6Support = fight?.P6SupportSnapshot,
                P6Clock = fight?.LogClockSnapshot,
                PlayerPlannedSupport = PlayerPlannedSupportSnapshot,
                PartyEffects = new
                {
                    Failure = partyBuffFailure,
                    Reason = transport?.PartyEffectReason,
                    RetainedWindows = partyBuffs?.RetainedWindows,
                    Revision = partyBuffs?.Revision
                },
                PartyResources = new
                {
                    Failure = partyResourceFailure,
                    Observed = partyResourceObserved,
                    partyResources.RetainedWindows,
                    partyResources.Pending
                },
                PendingSummonRetirements = transport?.PendingSummonRetirements,
                ShieldFeedback = ShieldFeedbackSnapshot,
                Scope = "21 source job sessions and shared native execution; complete mechanism coverage is recorded separately."
            };
        }
    }
}
