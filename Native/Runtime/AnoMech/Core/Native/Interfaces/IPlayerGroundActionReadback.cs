using System.Numerics;

namespace AnoMech.Core.Native.Interfaces;

public interface IPlayerGroundActionReadback
{
    bool TryGetGroundAction(ushort sourceSequence, uint actionId, out Vector3 worldPosition);
}
