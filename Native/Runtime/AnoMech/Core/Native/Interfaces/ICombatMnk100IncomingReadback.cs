#nullable enable
using AnoMech.Core.Combat;

namespace AnoMech.Core.Native.Interfaces;

public interface ICombatMnk100IncomingReadback
{
    CombatMnk100Context? ReadActualMnk100Incoming();
}
