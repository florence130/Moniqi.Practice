using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal ICombatEncounter90? RaiseEncounter90 =>
        (game.Mode == Core.Game.SessionMode.Local || RoomCombatHost) && game.Opening == null &&
        game.CombatSession is { Ended: false, Paused: false } run && ReferenceEquals(owner, run) &&
        LocalEncounter90 is { CombatComplete: false } encounter && (encounter.Sync.IsLevel90() || encounter.Sync.IsLevel80()) &&
        transport is { Ready: true } current && current.JobSync == encounter.Sync ? encounter : null;

    // A scheduled top-up alone does not signal danger. Keep barriers, mitigation and
    // other assignments ahead of a new raise. Forecast and critical checks still apply.
    internal static bool PlannedSupportBeforeRaise(CombatJobSync sync, int priority, uint action) =>
        !sync.IsLevel90() || priority < 3 || action is not (124 or 133 or 140 or 16534 or 3583);

    // A raise uses the same owned spell session as the rotation, including its dead-target admission.

    internal (PartyCastPlan Plan, PartyHealerRaise Spell)? PreparePartyRaise90(SimWorld world,
        SimPartyNpc source, NpcCombatPreset preset, SimCharacter target, PartyHealerRaise.SwiftWindow? reserved)
    {
        var encounter = RaiseEncounter90;
        if (!ReferenceEquals(world, game.World) || encounter == null && !DragonsongFight || !EnsureOwner() || IsP1Preparing ||
            Plugin.Multiplayer?.RemoteCombatSeat(source) == true || !source.AiEnabled || !world.Party.IsBotDriven(source) ||
            PartyHealerRaise.RaiseId(source) == 0 || source.ClassJob != preset.JobId ||
            source.ResurrectionActionLocked || source.ManualActionUntil > world.Events.Elapsed ||
            activeModelPlans.ContainsKey(source) || source.Proxy is not { MaxMana: 10000 } || HoldingP3JumpFacing(source) ||
            transport is not { } owner || GetOrCreateNpcModel(source, preset) is not { Faulted: false } healer) return null;

        CatchUpNpcModel(source, healer);
        // NpcCombatPresets supplies the baseline formula even for synced Lv.80 seats.
        // Validate the actual spell model against its owned equipment contract.
        var expectedLevel = encounter?.Sync.SynchronizedLevel() ?? 90;
        if (healer.Faulted || healer.BaseNumericProfile.Level != expectedLevel ||
            healer.Snapshot.GetProperty("level").GetInt32() != expectedLevel ||
            !healer.SourceCanAct) return null;
        if (reserved == null && CombatHealerJobs.Find(source.ClassJob) != null)
        {
            if (encounter != null && EncounterSupportActions(source, healer, action => NpcModelActionMetadata(source, action))
                    .Any(support => PlannedSupportBeforeRaise(encounter.Sync, PartyRecovery.Priority, support.Action.ActionId)) ||
                (encounter == null ? PartyRecovery.Forecast(world, owner, Scenarios.Dragonsong.DragonsongFight.ForecastRaidwide)
                    : PartyRecovery.Forecast(world, owner, encounter.ForecastRaidwide, encounter)).Length != 0)
                return null;
            // Only defer to a heal the source can actually cast in range. A
            // distant patient must not block everyone else's resurrection.
            if (world.Party.ActiveMembers().Any(PartyRecovery.Critical) &&
                RecoveryActions(source, healer, PartyRecovery.Injuries(world, 0), RecoveryReason.Injury,
                    false, action => NpcModelActionMetadata(source, action)).Any()) return null;
        }
        var id = PartyHealerRaise.RaiseId(source);
        if (reserved != null && (reserved.Spell.Model != healer || reserved.Spell.Target != target || !reserved.Current(world)) || NpcModelActionMetadata(source, id) is not { } row ||
            healer.Actions(id).FirstOrDefault(a => a.Ready && a.Resurrection) is not { } raise ||
            PartyHealerRaise.Next(source, target, healer, raise, row.Range, world.Events.Elapsed, reserved != null, true) is not { } action ||
            HoldingP3JumpFacing(source, action.CastSeconds) || encounter?.HoldsFacing(source, action.CastSeconds) == true ||
            action.CastSeconds > 0 && encounter?.NextImmediateMoveIn(source) < action.CastSeconds ||
            PartyHealerRaise.Prepare(world, owner, source, target, healer, raise) is not { } spell) return null;

        // A different healer can have an instant raise even when this seat's Swiftcast is cooling down.
        if (action.Resurrection && action.CastSeconds > 0 && liveJobModels.Any(pair => pair.Key != source &&
            CanQuickRaise(pair.Key, pair.Value))) return null;
        var recipient = action.Resurrection ? target : source;
        if (!BuildModelPlan(source, recipient, healer, action, true, out var plan) || plan == null) return null;
        return (plan, spell);

        bool CanQuickRaise(SimPartyNpc other, CombatJobModelBridge model)
        {
            if (Plugin.Multiplayer?.RemoteCombatSeat(other) == true || PartyHealerRaise.RaiseId(other) == 0 || !other.IsAlive() || !other.AiEnabled || other.ActionsLocked ||
                !world.Party.IsBotDriven(other) || world.Party.Get(other.Role) != other || other.Casting.IsBusy ||
                other.ManualActionUntil > world.Events.Elapsed || activeModelPlans.ContainsKey(other) || model.Faulted ||
                HoldingP3JumpFacing(other) || !model.SourceCanAct) return false;
            var otherId = PartyHealerRaise.RaiseId(other);
            return NpcModelActionMetadata(other, otherId) is { } metadata &&
                model.Actions(otherId).FirstOrDefault(a => a.Ready && a.Resurrection) is { } skill &&
                PartyHealerRaise.Next(other, target, model, skill, metadata.Range, world.Events.Elapsed, false, false) != null;
        }
    }
}
