namespace AnoMech.Scenarios.Dsr.Rules;

public sealed partial class DsrEncounter
{
    private void SnapshotSourceMercy()
    {
        if (!SourcePureHeart || Phase != Phase.P2Thordan) return;
        foreach (var hazard in Hazards)
        {
            if (hazard.ActionId != 25545 || hazard.Resolved || !hazard.FollowFacing || Time < hazard.Resolve - 1.5f) continue;
            hazard.Facing = Vec2.Angle(Party[hazard.TargetSlot].Position - hazard.Origin);
            hazard.FollowFacing = false;
        }
    }
}
