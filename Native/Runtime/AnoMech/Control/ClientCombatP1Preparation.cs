#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private sealed class P1PreparationAttempt(uint action, string sequence, Func<bool> current, Func<bool> confirmed)
    {
        public uint Action { get; } = action;
        public string Sequence { get; set; } = sequence;
        public Func<bool> Current { get; } = current;
        public Func<bool> Confirmed { get; } = confirmed;
        public bool Released { get; set; }
        public bool Failed { get; set; }
        public bool Deployed { get; set; }
        public float ReservedAt { get; init; }
        public CombatPlannedNativeInput? Native { get; set; }
    }

    private readonly Dictionary<SimCharacter, List<P1PreparationAttempt>> p1PreparationAttempts = [];
    private bool IsP1Preparing => Fight.Of(game.World) is
        { SourceOwnsActions: true, SourceOwnsP1Support: true } fight &&
        (fight is { Phase: "P1", P1Preparing: true } or { Phase: "P2", P2Preparing: true });

    internal object P1PreparationSnapshot => new
    {
        Profile = "cn-2026.10.06-dsr90-p1-original-preparation-v2",
        Preparing = IsP1Preparing,
        Actors = p1PreparationAttempts.Select(pair => new
        {
            pair.Key.EntityId,
            Inputs = pair.Value.Select(attempt => new
            {
                attempt.Action, attempt.Sequence, attempt.Released, attempt.Deployed,
                Failed = attempt.Failed || !attempt.Current() || attempt.Native?.Failed == true,
                NativeSequence = attempt.Native?.Sequence,
                NativeState = attempt.Native?.State.ToString(), attempt.ReservedAt,
                CommandConfirmed = attempt.Native?.CommandConfirmed ?? attempt.Confirmed(),
                EffectSettlement = "Opening pets and the party shields are confirmed before the pull"
            }).ToArray()
        }).ToArray()
    };

    private void ClearP1Preparation()
    {
        p1PendingTankHeal = default;
        p1PreparationAttempts.Clear();
    }

    private bool ManualPlayerTimedOut(SimCharacter member) =>
        !RoomCombatHost && member is SimPlayer && !game.World.Party.IsBotDriven(member) &&
        p1PreparationAttempts.Values.SelectMany(a => a).Select(a => (float?)a.ReservedAt).Min() is { } firstAt &&
        game.World.Events.Elapsed - firstAt >= 4f;

    internal bool P1PreparationInputsConfirmed => p1PreparationAttempts.Values.SelectMany(attempts => attempts).All(attempt =>
        !attempt.Failed && attempt.Current() && attempt.Native?.Failed != true &&
        (attempt.Native != null ? attempt.Native.CommandConfirmed : attempt.Released && attempt.Confirmed()));

    private bool P1PreparationEffectsReady(SimWorld world)
    {
        if (!ReferenceEquals(world, game.World) || !IsP1Preparing || transport == null ||
            !DragonsongPlayerReady || playerModelActor != world.Party.Player || playerModel == null) return false;
        var party = world.Party.AllMembers().ToArray();
        if (party.Length != 8 || party.Any(member => member.Dead ||
            ((!RoomCombatHost || world.Party.IsBotDriven(member)) && (member.ActionsLocked || member.Casting.IsBusy)) ||
            member.Proxy is not { Exists: true } || !transport.TryBind(member, out _))) return false;
        var models = new List<(SimCharacter Actor, CombatJobModelBridge Model)>();
        foreach (var member in party)
        {
            // Manual players still receive shields but have no host-owned action plan to wait for.
            if (RoomCombatHost && (!world.Party.IsBotDriven(member) || Plugin.Multiplayer?.RemoteCombatSeat(member) == true)) continue;
            CombatJobModelBridge? model;
            if (member is SimPartyNpc bot)
            {
                if (!bot.AiEnabled || !world.Party.IsBotDriven(bot) || !NpcCombatPresets.TryGet(bot.ClassJob, out var preset) ||
                    preset == null || activeModelPlans.Contains(bot)) return false;
                model = Model(bot, preset);
            }
            else model = ReferenceEquals(member, playerModelActor) ? playerModel : null;
            if (model == null || model.Faulted || model.Snapshot.GetProperty("level").GetInt32() != 90 ||
                !CombatDragonsong90ActionPolicy.SourceCanAct(model) || P6GcdRemaining(model) > .001) return false;
            models.Add((member, model));
        }
        if (!P1PreparationInputsConfirmed || Fight.Of(world) is { Phase: "P1" } &&
            models.Any(pair => pair.Model.Snapshot.GetProperty("job").GetString() == "SMN" &&
                !pair.Model.HasReadyCarbuncle() && !ManualPlayerTimedOut(pair.Actor))) return false;
        var scholars = models.Where(pair => pair.Model.Snapshot.GetProperty("job").GetString() == "SCH").ToArray();
        if (scholars.Length == 0)
        {
            if (RoomCombatHost && party.FirstOrDefault(member => Plugin.Multiplayer?.RemoteCombatSeat(member) == true &&
                    member.Proxy?.ClassJob is 28 or 40 && world.Party.IsBotDriven(member)) is { } remote &&
                transport.TryBind(remote, out var shieldSource))
                return P1PreparationShieldSetReady(world, transport, shieldSource!,
                    remote.Proxy!.ClassJob == 28 ? (ushort)297 : (ushort)2609, ManualPlayerTimedOut);
            var sages = models.Where(pair => pair.Model.Snapshot.GetProperty("job").GetString() == "SGE").ToArray();
            return sages.Length == 1 && P1PreparationShieldSetReady(world, transport, sages[0].Model.SourceActor, 2609, ManualPlayerTimedOut);
        }
        return scholars.Length == 1 && SettleOpeningDeployment(scholars[0].Actor, scholars[0].Model) && scholars[0].Model.Summons.Any(pet => pet.PetRow == 6 && pet.State == "ready") &&
            P1PreparationShieldSetReady(world, transport, scholars[0].Model.SourceActor, skipMember: ManualPlayerTimedOut);
    }

    internal static bool P1PreparationShieldSetReady(SimWorld world, OwnedWorldCombatTransport transport, CombatActorToken source, ushort status = 297, Func<SimCharacter, bool>? skipMember = null)
    {
        var party = world.Party.AllMembers().ToArray();
        return party.Length == 8 && party.All(member => !member.Dead && transport.TryBind(member, out var target) &&
            (skipMember?.Invoke(member) == true || transport.HasConfirmedShield(source, target!, status, 11f)));
    }

    internal static bool OriginalP1PreparationSpell(CombatJobModelAction action)
        => action is { Ready: true, ComboReady: true } && (action.ActionId, action.Key) switch
        {
            (17215, "SUMMON_EOS") or (25798, "SUMMON_CARBUNCLE") or (24290, "EUKRASIA") or
            (24292, "EUKRASIAN_PROGNOSIS") or (185, "ADLOQUIUM") => OriginalP1ReferenceAction(action, true),
            (16542, "RECITATION") or (3585, "DEPLOYMENT_TACTICS") => OriginalP1ReferenceAction(action, false),
            _ => false
        };

    private bool SettleOpeningDeployment(SimCharacter source, CombatJobModelBridge model)
    {
        if (!p1PreparationAttempts.TryGetValue(source, out var attempts) ||
            attempts.SingleOrDefault(a => a.Action == 3585) is not { Failed: false } deploy || !deploy.Current()) return false;
        if (deploy.Deployed) return true;
        deploy.Native?.Refresh();
        if (!(deploy.Native?.CommandConfirmed ?? (deploy.Released && deploy.Confirmed()))) return false;
        var row = source is SimPartyNpc bot ? NpcModelActionMetadata(bot, 3585) : ModelActionMetadata(3585);
        deploy.Deployed = row != null && transport?.DeployOpeningGalvanize(model.SourceActor, row.EffectRange) == true;
        deploy.Failed = !deploy.Deployed;
        if (deploy.Deployed)
            Core.DiagnosticLog.Info($"[OpeningDeployment] {System.Text.Json.JsonSerializer.Serialize(transport!.CaptureExactShields())}");
        return deploy.Deployed;
    }

    private bool P1PreparationPartyCurrent(SimCharacter source, CombatJobActionMetadata metadata)
    {
        if (transport == null || source.Proxy is not { Exists: true } native || !metadata.CanTargetSelf ||
            metadata.CanTargetHostile || !metadata.HasTargetPermissions) return false;
        var party = game.World.Party.AllMembers().ToArray();
        return party.Length == 8 && party.All(member => !member.Dead && member.Proxy is { Exists: true } proxy &&
            transport.TryBind(member, out _) && (metadata.ActionId is not (3585 or 24292) || ManualPlayerTimedOut(member) ||
                float.IsFinite(metadata.EffectRange) && metadata.EffectRange > 0 &&
                Vector3.Distance(native.Position, proxy.Position) <= metadata.EffectRange + member.HitboxRadius));
    }

    private CombatJobModelAction? NextP1Preparation(SimCharacter source, CombatJobModelBridge model,
        Func<uint, CombatJobActionMetadata?> metadata)
    {
        if (!IsP1Preparing || Fight.Of(game.World) is { Phase: "P1", WaitingForOpeningFormation: true } || source.Dead || source.ActionsLocked || source.MoveDestination is { } destination &&
            Vector3.DistanceSquared(source.Position, destination) > .01f || model.Faulted ||
            model.Snapshot.GetProperty("job").GetString() is not ("SCH" or "SMN" or "SGE") || model.Snapshot.GetProperty("level").GetInt32() != 90 ||
            !CombatDragonsong90ActionPolicy.SourceCanAct(model) ||
            game.World.Children.OfType<SimEnemy>().Any(enemy => enemy.IsAlive() && enemy.Targetable && enemy.SpawnConfig.IsHostile)) return null;
        if (p1PreparationAttempts.TryGetValue(source, out var attempts))
        {
            foreach (var attempt in attempts)
            {
                attempt.Native?.Refresh();
                if (attempt.Failed || !attempt.Current() || attempt.Native?.Failed == true ||
                    (attempt.Native != null ? !attempt.Native.CommandConfirmed : !attempt.Released || !attempt.Confirmed())) return null;
            }
        }
        var job = model.Snapshot.GetProperty("job").GetString();
        if (job == "SGE")
        {
            if (game.World.Party.AllMembers().Any(member => member.Proxy?.ClassJob == 28)) return null;
            var next = model.Resource("EUKRASIA") > 0 ? 24292u : 24290u;
            if (attempts?.Any(attempt => attempt.Action == next || attempt.Action == 24292) == true ||
                metadata(next) is not { } sageRow || !P1PreparationPartyCurrent(source, sageRow)) return null;
            return model.Actions(next).FirstOrDefault(action => OriginalP1PreparationSpell(action) &&
                model.Resource("MANA") >= action.ManaCost);
        }
        var pet = model.PersistentSummonRules.SingleOrDefault(rule => rule.Job == job);
        if (pet == null || pet.SuppressedResources.Concat(pet.InputBlockedResources).Any(key => model.Resource(key) > 0)) return null;
        var petReady = job == "SMN" ? model.HasReadyCarbuncle() :
            model.Summons.Any(summon => summon.PetRow == pet.PetRow && summon.State == "ready");
        if (job == "SMN" && (Fight.Of(game.World) is not { Phase: "P1" } || petReady)) return null;
        if (job == "SCH" && SettleOpeningDeployment(source, model)) return null;
        var actionId = !petReady ? pet.InputActionId : attempts?.Any(a => a.Action == 16542) != true ? 16542u :
            attempts.All(a => a.Action != 185) ? 185u : 3585u;
        if (actionId == 185 && model.Resource("RECITATION") <= 0 || actionId == 3585 &&
            (transport == null || !transport.HasConfirmedShield(model.SourceActor, model.SourceActor, 1918, 0) ||
             !transport.HasConfirmedShield(model.SourceActor, model.SourceActor, 297, 0))) return null;
        // MissingPersistentPetSpell owns the single retry after a confirmed
        // cast failed to register. Other opening actions remain one-shot.
        if (attempts?.Any(attempt => attempt.Action == actionId) == true &&
                (petReady || model.Summons is not [{ State: "unsupported" }]) ||
            !petReady && model.MissingPersistentPetSpell()?.ActionId != actionId ||
            metadata(actionId) is not { } row || !P1PreparationPartyCurrent(source, row)) return null;
        return model.Actions(actionId).FirstOrDefault(action => OriginalP1PreparationSpell(action) &&
            model.Resource("MANA") >= action.ManaCost);
    }

    // The defeated Thordan leaves a short targetless interval. Use the original critical
    // Adloquium and its confirmed donor shield before the party takes Final Chorus.
    private bool TryPrepareCriticalDeployment(SimPartyNpc source, CombatJobModelBridge model, float seconds,
        out DsrNpcSupportPlan? support)
    {
        support = null;
        if (seconds <= .2f || seconds > Scenarios.Dragonsong.DragonsongRun.PhaseTwoInterlude || transport == null || source.MoveDestination != null ||
            model.Resource("DISSIPATION") > 0 || model.Resource("EMERGENCY_TACTICS") > 0 ||
            NpcModelActionMetadata(source, 3585) is not { } spread || !P1PreparationPartyCurrent(source, spread) ||
            game.World.Party.AllMembers().Any(member => member != source && member.ConfirmedShieldHp > 0)) return false;
        var deploy = model.Actions(3585).FirstOrDefault(OriginalP1PreparationSpell);
        if (deploy == null) return false;
        var donor = model.SourceActor;
        var criticalShield = transport.HasConfirmedShield(donor, donor, 297, 0) && transport.HasConfirmedShield(donor, donor, 1918, 0);
        var id = criticalShield ? 3585u : model.Resource("RECITATION") > 0 ? 185u : 16542u;
        if (id == 16542 && (seconds < 4.6f || P6GcdRemaining(model) > seconds - 3.8f) || id == 185 && seconds < 3.1f) return false;
        // Recitation can be consumed by Indomitability during the tail of the previous GCD.
        // Only reserve this gap while the crit Adlo still fits and nobody needs urgent healing.
        if (id == 185 && P6GcdRemaining(model) is > 0 and var gcd && seconds >= gcd + 3.1f &&
            game.World.Party.AllMembers().All(member => member.IsAlive() && member.Health > member.MaxHealth / 2))
            return true;
        var action = id == 3585 ? deploy : model.Actions(id).FirstOrDefault(OriginalP1PreparationSpell);
        if (action == null || !BuildModelPlan(source, source, model, action, true, out var cast)) return false;
        if (id == 3585)
        {
            var prepared = modelPlans[cast!];
            modelPlans[cast!] = prepared with { OnResolved = accepted =>
            {
                if (accepted && model.HasConfirmedPlannedInput(prepared.Sequence) && transport.DeployOpeningGalvanize(donor, spread.EffectRange))
                {
                    var label = Fight.Of(game.World)?.Phase == "P2" ? "ThordanInterludeShield" : "CriticalDeployment";
                    Core.DiagnosticLog.Info($"[{label}] {System.Text.Json.JsonSerializer.Serialize(transport.CaptureExactShields())}");
                }
            }};
        }
        support = ModelSupport(cast!);
        return true;
    }

    private P1PreparationAttempt ReserveP1Preparation(SimCharacter source, CombatJobModelBridge model, uint action, string sequence)
    {
        var run = owner;
        var fight = Fight.Of(game.World);
        var generation = fight!.PhaseGeneration;
        var life = ActionActorSnapshot.Capture(source)!;
        var party = game.World.Party.AllMembers().Select(ActionActorSnapshot.Capture).ToArray();
        bool Current() => ReferenceEquals(owner, run) && ReferenceEquals(game.LastRun, run) &&
            game.LastRun is { Ended: false } && ReferenceEquals(Fight.Of(game.World), fight) &&
            fight.PhaseGeneration == generation && life.IsCurrent && !model.Faulted &&
            party.Length == 8 && party.All(member => member is { IsCurrent: true } && game.World.Party.AllMembers().Contains(member.Actor));
        var attempt = new P1PreparationAttempt(action, sequence, Current, () => model.HasConfirmedPlannedInput(sequence)) { ReservedAt = game.World.Events.Elapsed };
        if (!p1PreparationAttempts.TryGetValue(source, out var attempts)) p1PreparationAttempts[source] = attempts = [];
        attempts.Add(attempt);
        return attempt;
    }

    private bool TryPrepareP1Preparation(SimPartyNpc source, CombatJobModelBridge model, out DsrNpcSupportPlan? support)
    {
        support = null;
        var action = NextP1Preparation(source, model, id => NpcModelActionMetadata(source, id));
        if (action == null || !BuildModelPlan(source, source, model, action, true, out var cast)) return false;
        var prepared = modelPlans[cast!];
        var attempt = ReserveP1Preparation(source, model, action.ActionId, prepared.Sequence);
        modelPlans[cast!] = prepared with
        {
            Valid = () => IsP1Preparing && attempt.Current() &&
                NpcModelActionMetadata(source, action.ActionId) is { } row && P1PreparationPartyCurrent(source, row),
            OnResolved = accepted =>
            {
                attempt.Released = accepted;
                attempt.Failed = !accepted;
            }
        };
        support = ModelSupport(cast!);
        return true;
    }

    private unsafe bool TrySubmitPlayerP1Preparation(out (bool Accepted, ushort Before, ushort After)? result)
    {
        result = null;
        if (!PlayerOwnsP1Support || playerModelActor is not { } player || playerModel is not { } model ||
            playerModelJob is not (27 or 28 or 40) || transport == null || player.IsMoving) return false;
        if (ModelAiInput)
        {
            var next = NextP1Preparation(player, model, ModelActionMetadata);
            if (next == null || SubmitModelAiAction(next.ActionId, player, next.CastSeconds) is not { } submittedModel ||
                !playerSourceInputs.TryGetValue(submittedModel.After, out var source)) return false;
            var reserved = ReserveP1Preparation(player, model, next.ActionId, source.Sequence);
            reserved.Released = playerModelCommitted.Contains(source.Sequence);
            result = submittedModel;
            return true;
        }
        var manager = ActionManager.Instance();
        var native = (FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        if (manager == null || native == null) return false;
        if (p1PreparationAttempts.TryGetValue(player, out var attempts) && attempts.LastOrDefault() is { Native: { } previous } last &&
            model.PersistentSummonRules.FirstOrDefault(rule => rule.InputActionId == last.Action) is { } pet &&
            !model.Summons.Any(summon => summon.PetRow == pet.PetRow) && model.Resource(pet.Resource) == 0 &&
            !native->CastInfo.IsCasting && !manager->ActionQueued && manager->AreaTargetingActionId == 0 &&
            previous.CanRetryUnobservedSummon(manager->LastUsedActionSequence, manager->LastHandledActionSequence,
                game.World.Events.Elapsed - last.ReservedAt, pet.Cast))
        {
            Core.DiagnosticLog.Info($"[OpeningSummon] Retrying {last.Action} after native request {previous.Sequence} ended without a source action or pet.");
            attempts.Remove(last);
        }
        var action = NextP1Preparation(player, model, ModelActionMetadata);
        if (action == null || !playerSourceActions.TryGetValue(action.ActionId, out var sourceKey) || action.Key != sourceKey ||
            ActionActorSnapshot.Capture(player) is not { } life) return false;
        if (ActionManager.Addresses.GetActionStatus.Value == 0 ||
            ActionManager.Addresses.UseAction.Value == 0 || ActionManager.Addresses.CanUseActionOnTarget.Value == 0 ||
            ActionManager.Addresses.GetActionInRangeOrLoS.Value == 0) return false;
        var actionId = action.ActionId;
        bool NativeReady() => IsP1Preparing && PlayerOwnsP1Support && life.IsCurrent && !player.IsMoving &&
            Natives.UserActions.Enabled && game.LastRun is { Ended: false, Paused: false } &&
            native->EntityId == life.EntityId && native->GetGameObjectId().Id == life.GameObjectId && native->DrawObject != null &&
            PracticeJobOverride.PendingInputRejection(native->CastInfo.IsCasting, manager->ActionQueued, manager->AnimationLock,
                manager->CastActionId != 0 && manager->CastTimeTotal > manager->CastTimeElapsed,
                manager->AreaTargetingActionId != 0, manager->LastUsedActionSequence, manager->LastHandledActionSequence) == null &&
            CombatDragonsong90ActionPolicy.SourceCanAct(model) &&
            model.Actions(actionId).FirstOrDefault(a => a.Key == sourceKey) is { } live && OriginalP1PreparationSpell(live) &&
            model.Resource("MANA") >= live.ManaCost && ModelActionMetadata(actionId) is { } row && P1PreparationPartyCurrent(player, row) &&
            manager->GetActionStatus(ActionType.Action, actionId, player.GameObjectId.Id) == 0 &&
            ActionManager.CanUseActionOnTarget(actionId, (GameObject*)native) &&
            ActionManager.GetActionInRangeOrLoS(actionId, (GameObject*)native, (GameObject*)native) == 0;
        if (!NativeReady()) return false;
        var attempt = ReserveP1Preparation(player, model, actionId, "");
        CombatPlannedSourceInput? ReadSource(ushort sequence)
            => playerSourceInputs.TryGetValue(sequence, out var input) ? new(input.Action, input.Target, input.Sequence) : null;
        var submitted = CombatPlannedNativeInput.Submit(actionId, player.GameObjectId.Id, null, attempt.Current,
            NativeReady, () => manager->LastUsedActionSequence,
            () => manager->UseAction(ActionType.Action, actionId, player.GameObjectId.Id), ReadSource,
            model.HasConfirmedPlannedInput, () => model.Faulted || playerModelFailure != null);
        attempt.Native = submitted;
        if (submitted == null || submitted.State == CombatPlannedNativeState.NativeRejected)
        {
            p1PreparationAttempts[player].Remove(attempt);
            return false;
        }
        attempt.Sequence = submitted.SourceSequence ?? "";
        attempt.Failed = !submitted.NativeRequestAccepted || submitted.Failed;
        if (submitted.State == CombatPlannedNativeState.Uncertain) playerModelFailure ??= submitted.Failure;
        if (submitted.NativeRequestAccepted && submitted.Sequence != submitted.Before)
            lastPlayerAiRequest = (actionId, player.GameObjectId.Id, submitted.Sequence);
        result = (submitted.NativeRequestAccepted, submitted.Before, submitted.Sequence);
        return true;
    }
}
