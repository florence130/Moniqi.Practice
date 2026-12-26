using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    // Drawing the practice panel may only read an existing seat. Never create or advance a job here.
    internal double QuickMedicineCooldown => game.Player is not { } player ? 0 :
        playerModel is { Faulted: false } model && ReferenceEquals(playerModelActor, player) ? model.MedicineCooldown :
        game.PartyCombat?.ExistingPlayerModel(player) is { Faulted: false } partyModel ? partyModel.MedicineCooldown : 0;

    internal uint QuickMedicineItem => game.Player is not { } player ? 0 :
        playerModel is { Faulted: false } model && ReferenceEquals(playerModelActor, player) ? model.QuickMedicineItem :
        game.PartyCombat?.PlayerGear is { } gear && gear.Job == player.Proxy.ClassJob ? gear.MedicineItem : 0;

    // Used by the Dalamud palette. It enters the same model-owned TINCTURE input as a native
    // Item press; practice medicine is model-owned and does not read or consume bag items.
    internal bool TryUseQuickMedicine(out string reason)
    {
        if (PlayerAiEnabled || PeerDelegated || Plugin.Multiplayer is { InSession: true, DebugBotControlled: true })
        {
            reason = "AI 托管中，由 AI 管理爆发药。";
            return false;
        }
        var player = game.Player;
        if (player == null)
        {
            reason = "还没有进入练习。";
            return false;
        }
        if (game.Paused || game.LastRun is not { Ended: false } || !player.IsAlive() || player.ActionsLocked)
        {
            reason = "当前无法使用爆发药。";
            return false;
        }
        if (playerModel is { Faulted: false } model && ReferenceEquals(playerModelActor, player))
            return model.TryUseQuickMedicine(out reason);
        if (game.PartyCombat is { } party)
        {
            var item = QuickMedicineItem;
            if (item == 0)
            {
                reason = "当前职业没有配置 100 级练习爆发药。";
                return false;
            }
            var action = new PlayerAction(PlayerActionStep.Resolved, ActionType.Item, item,
                player.GameObjectId.Id, 0, 0);
            if (party.AcceptMedicineItem(action))
            {
                reason = "";
                return true;
            }
        }
        reason = "爆发药冷却中，或当前没有可用的本地战斗模型。";
        return false;
    }
}
