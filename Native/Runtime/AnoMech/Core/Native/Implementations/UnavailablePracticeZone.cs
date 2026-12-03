using System;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Native.Implementations;

// No native hooks belong to this zone. The encounter catalog and controls can still load.
internal sealed class UnavailablePracticeZone(string reason, Func<bool> isInInn) : IZoneControl
{
    public string Reason { get; } = reason;
    public bool IsActive => false;
    public bool IsReady(uint territoryId) => false;
    public bool IsReadyForEntry(uint territoryId, bool needsMapEffects) => false;
    public bool IsInInn() => isInInn();
    public uint MaxActionEffectCounter => 0;

    public string StartBlockedReason(out string? settling)
    {
        settling = null;
        return Reason;
    }

    public bool Enter(uint territoryId, Vector3 playerSpawn, bool dutySync = true) => false;
    public bool InjectIncomingPacket(uint sourceEntityId, ushort opcode, ReadOnlySpan<byte> body, string what) => false;
    public void InitializeArenaView(Vector3 worldCenter) => throw new InvalidOperationException(Reason);
    public void ApplyWeather(byte weatherId) => throw new InvalidOperationException(Reason);
    public void SetWeather(byte weatherId, float transition = .5f) => throw new InvalidOperationException(Reason);
    public void EndSpeedBuffs() { }
    public void HoldSendFirewall(bool hold) { }
    public void TickGuard() { }
    public void TickWeather() { }
    public void Revert() { }
    public void Dispose() { }
}
