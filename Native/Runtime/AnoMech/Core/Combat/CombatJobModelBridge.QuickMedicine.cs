namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // The palette's potion button uses the model's own effective medicine item, so a level-90
    // duty does not try to consume a level-100 item (and does not depend on bag contents).
    internal uint QuickMedicineItem => hitSettlement?.Medicine?.ItemId ??
        hitSettlement?.Timeline?.At(snapshot.GetProperty("time").GetDouble()).Medicine?.ItemId ?? 0;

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
