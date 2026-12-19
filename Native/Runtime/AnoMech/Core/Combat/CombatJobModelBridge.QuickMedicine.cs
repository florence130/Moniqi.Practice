using System;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // The palette's potion button uses the model's own effective medicine item, so a level-90
    // duty does not try to consume a level-100 item (and does not depend on bag contents).
    internal uint QuickMedicineItem => hitSettlement?.Medicine?.ItemId ??
        hitSettlement?.Timeline?.At(snapshot.GetProperty("time").GetDouble()).Medicine?.ItemId ?? 0;
    internal double MedicineCooldown => SecondsToNextCharge("cd_TINCTURE");

    private bool PresentMedicine(string sequence)
    {
        // Use the item's action sheet row for the visual response only. No combo marker,
        // live item request, stat write or second status grant. The source owns the delay.
        const ushort action = CombatMedicineProfile.PresentationActionId;
        try
        {
            if (!transport.TryRead(source, out var actor, out _) || actor is not { Alive: true })
                throw new InvalidOperationException("Medicine lost its source before release.");
            var self = new GameObjectId { Id = source.GameObjectId };
            var global = EmitInputEffect(sequence, source, new(action, ActionType.Action, 0, action, 0, 0,
                actor.Rotation, actor.Position, AnimationTarget: self, Targets: [new(self)]));
            if (global == 0) throw new InvalidOperationException("Medicine release was not emitted.");
            transport.Confirm(source, global, 0, actor.Health);
            ConfirmNativeInput(sequence);
            return true;
        }
        catch (Exception error)
        {
            Faulted = true;
            Failure = error.Message;
            return false;
        }
    }

    internal bool TryUseQuickMedicine(out string reason)
    {
        Guard();
        var item = QuickMedicineItem;
        if (item == 0)
        {
            reason = "当前模型没有可用的爆发药。";
            return false;
        }
        if (!TryUseMedicineItem(item))
        {
            reason = "爆发药冷却中，或当前状态不能使用。";
            return false;
        }
        reason = "";
        return true;
    }
}
