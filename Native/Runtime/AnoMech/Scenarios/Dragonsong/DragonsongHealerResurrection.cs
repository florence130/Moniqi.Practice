using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    // Dragonsong's required-action path only accepts instant abilities on living targets.
    // Prepare a normal support spell on the same owned job session as the healer's rotation.
    internal (DsrNpcCastPlan Plan, PartyHealerRaise Spell)? PrepareDragonsongRaise(SimWorld world,
        SimPartyNpc source, NpcCombatPreset preset, SimCharacter target, PartyHealerRaise.SwiftWindow? reserved)
    {
        if (!ReferenceEquals(world, game.World) || !DragonsongFight || !EnsureOwner() || IsP1Preparing ||
            PartyHealerRaise.RaiseId(source) == 0 || source.ClassJob != preset.JobId || preset.Profile.Level != 90 ||
            source.ResurrectionActionLocked || source.ManualActionUntil > world.Events.Elapsed ||
            activeModelPlans.Contains(source) || source.Proxy is not { MaxMana: 10000 } || HoldingP3JumpFacing(source) ||
            transport is not { } owner || Model(source, preset) is not { Faulted: false } healer) return null;

        CatchUpNpcModel(source, healer);
        if (healer.Faulted || healer.Snapshot.GetProperty("level").GetInt32() != 90 ||
            !CombatDragonsong90ActionPolicy.SourceCanAct(healer)) return null;
        if (reserved == null && CombatHealerJobs.Find(source.ClassJob) != null)
        {
            if (PartyRecovery.Forecast(world, owner, Scenarios.Dragonsong.DragonsongFight.ForecastRaidwide).Length != 0)
                return null;
            // Only defer to a heal the source can actually cast in range. A
            // distant patient must not block everyone else's resurrection.
            if (world.Party.ActiveMembers().Any(PartyRecovery.Critical) &&
                RecoveryActions(source, healer, PartyRecovery.Injuries(world, 0), RecoveryReason.Injury,
                    false, action => NpcModelActionMetadata(source, action)).Any()) return null;
        }
        var id = PartyHealerRaise.RaiseId(source);
        if (reserved != null && reserved.Spell.Model != healer || NpcModelActionMetadata(source, id) is not { } row ||
            healer.Actions(id).FirstOrDefault(a => a.Ready && a.Resurrection) is not { } raise ||
            PartyHealerRaise.Next(source, target, healer, raise, row.Range, world.Events.Elapsed, reserved != null, true) is not { } action ||
            HoldingP3JumpFacing(source, action.CastSeconds) ||
            PartyHealerRaise.Prepare(world, owner, source, target, healer, raise) is not { } spell) return null;

        // A different healer can have an instant raise even when this seat's Swiftcast is cooling down.
        if (action.Resurrection && action.CastSeconds > 0 && liveJobModels.Any(pair => pair.Key != source &&
            CanQuickRaise(pair.Key, pair.Value))) return null;
        var recipient = action.Resurrection ? target : source;
        if (!BuildModelPlan(source, recipient, healer, action, true, out var plan) || plan == null) return null;
        return (plan, spell);

        bool CanQuickRaise(SimPartyNpc other, CombatJobModelBridge model)
        {
            if (PartyHealerRaise.RaiseId(other) == 0 || !other.IsAlive() || !other.AiEnabled || other.ActionsLocked ||
                !world.Party.IsBotDriven(other) || world.Party.Get(other.Role) != other || other.Casting.IsBusy ||
                other.ManualActionUntil > world.Events.Elapsed || activeModelPlans.Contains(other) || model.Faulted ||
                HoldingP3JumpFacing(other) || !CombatDragonsong90ActionPolicy.SourceCanAct(model)) return false;
            var otherId = PartyHealerRaise.RaiseId(other);
            return NpcModelActionMetadata(other, otherId) is { } metadata &&
                model.Actions(otherId).FirstOrDefault(a => a.Ready && a.Resurrection) is { } skill &&
                PartyHealerRaise.Next(other, target, model, skill, metadata.Range, world.Events.Elapsed, false, false) != null;
        }
    }
}
