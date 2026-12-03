#nullable enable
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Native.Implementations;

internal sealed unsafe partial class BattleCharaProxy:ICombatMnk100IncomingReadback
{
    public CombatMnk100Context? ReadActualMnk100Incoming() => Slot<0&&Ptr!=null&&
        PracticeJobOverride.Current?.ConfirmedMnk100 is{} context&&context.Stats.EntityId==Ptr->EntityId?context:null;
}
