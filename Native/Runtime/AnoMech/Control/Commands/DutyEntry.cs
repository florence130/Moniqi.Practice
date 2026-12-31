#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private static IControlDuty RequireAvailable(IControlDuty? duty, string phaseId, bool phaseRequired)
    {
        var info = duty?.Describe();
        if (info?.available != true)
            throw new InvalidOperationException("This duty is not available for execution; inspect its validation status.");
        if (phaseRequired && !info.phases.Any(p => p.id == phaseId && p.available))
            throw new InvalidOperationException("The requested phase preset is unavailable.");
        return duty!;
    }

    private void EnterDuty(ControlCommand command, IControlDuty duty, Action<ControlOutcome> callback)
    {
        if (!duty.OwnsCurrentSession && Natives.Zone.StartBlockedReason(out var settling) is { } blocked && settling == null)
            throw new InvalidOperationException(blocked);
        operations.Begin(callback, () => duty.OwnsCurrentSession && WorldReady(), operation =>
        {
            void Enter() => SubmitEntry(command, duty, operation);
            if (duty.OwnsCurrentSession || !PrepareInnPet(Enter, operation)) Enter();
        }, timeoutSeconds: 30);
    }

    private void SubmitEntry(ControlCommand command, IControlDuty duty, RuntimeOperationSlot.Pending operation)
    {
        if (!duty.OwnsCurrentSession && duty is not (Scenarios.Top.TopControlDuty or Scenarios.Tea.TeaControlDuty or Scenarios.ActionLab.ActionLabDuty))
            combat?.CaptureBeforeEntry();
        duty.Enter(command.phaseId, outcome =>
        {
            if (!operation.TryRespond(outcome)) return;
            if (outcome.Succeeded) entryPreview = (command.dutyId ?? "", command.phaseId);
        });
    }

    private bool PrepareInnPet(Action enter, RuntimeOperationSlot.Pending operation)
    {
        if (game.Zone != null || !Natives.Zone.IsInInn() || Natives.Zone.IsActive ||
            Plugin.ObjectTable.LocalPlayer is not { } player || player.ClassJob.RowId != 27 || player.Level < 2 ||
            RegisteredCarbuncle(player.EntityId)) return false;

        var actor = player.EntityId;
        var territory = Plugin.ClientState.TerritoryType;
        var wait = new SummonerEntryPreparation(DateTime.UtcNow);
        bool Prepare() => wait.Advance(DateTime.UtcNow,
            !Plugin.Multiplayer.IsConnected && game.Zone == null && !Natives.Zone.IsActive &&
            Plugin.ClientState.TerritoryType == territory && Plugin.ObjectTable.LocalPlayer is { } local &&
            local.EntityId == actor && local.ClassJob.RowId == 27,
            () => RegisteredCarbuncle(actor), () => Natives.Zone.StartBlockedReason(out _) == null,
            RequestInnCarbuncle, enter);
        if (!Prepare()) operation.Prepare = Prepare;
        return true;
    }

    private static bool RegisteredCarbuncle(uint owner) =>
        Natives.BattleCharas is ICombatPetCommandContext pets && pets.ReadPetCommandContext(owner).LocalSummonerBuddyListed == true;

    private static unsafe void RequestInnCarbuncle()
    {
        const uint summon = 25798;
        var player = Plugin.ObjectTable.LocalPlayer;
        var actions = ActionManager.Instance();
        if (player == null || actions == null || actions->ActionQueued || player.IsCasting ||
            ActionManager.Addresses.GetActionStatus.Value == 0 || ActionManager.Addresses.UseAction.Value == 0 ||
            actions->GetActionStatus(ActionType.Action, summon, player.GameObjectId) != 0 ||
            !actions->UseAction(ActionType.Action, summon, player.GameObjectId))
            throw new InvalidOperationException("客户端当前无法施放「宝石兽召唤」。请在旅馆完成召唤，再进入练习。");
    }
}
