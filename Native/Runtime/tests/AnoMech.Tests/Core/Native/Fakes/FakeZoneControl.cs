using System.Numerics;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

// Starts in the inn; Enter loads at once and puts the player at the spawn, Revert puts them back.
internal sealed class FakeZoneControl(FakeCharacter player, SimTimeline timeline) : IZoneControl
{
    public NativeRestoreDeferral? PetRestoreGate {get;set;}
    private Vector3 innPosition;
    private float innRotation;
    private bool cameraInitialized;
    public int ArenaViewRequests { get; private set; }
    public int ArenaViewInitializations { get; private set; }
    public Vector3? ArenaViewCenter { get; private set; }

    private uint? loadedTerritory;
    public bool IsActive => loadedTerritory.HasValue;
    public bool DelayLoad { get; set; }
    public string? EntryBlock { get; set; }
    public string? Settling { get; set; }
    public Action? EndingSpeedBuffs { get; set; }
    public bool DirectorReady { get; set; } = true;
    public bool MapEffectsReady { get; set; } = true;
    public bool IsReadyForEntry(uint territoryId, bool needsMapEffects) =>
        IsReady(territoryId) && DirectorReady && (!needsMapEffects || MapEffectsReady);
    public bool IsReady(uint territoryId) => !DelayLoad && loadedTerritory == territoryId;

    public bool IsInInn() => !IsActive;

    public string? StartBlockedReason(out string? settling)
    {
        settling = Settling;
        if (EntryBlock != null) return EntryBlock;
        return PetRestoreGate == null ? null : NativePetRetirementState.Capture().BlockReason;
    }

    public void EndSpeedBuffs() => EndingSpeedBuffs?.Invoke();

    public bool Enter(uint territoryId, Vector3 playerSpawn, bool dutySync = true)
    {
        innPosition = player.Position;
        innRotation = player.Rotation;
        player.Position = playerSpawn;
        loadedTerritory = territoryId;
        cameraInitialized = false;
        return true;
    }

    public void InitializeArenaView(Vector3 worldCenter)
    {
        ArenaViewRequests++;
        if (!IsActive || cameraInitialized) return;
        cameraInitialized = true; ArenaViewInitializations++; ArenaViewCenter = worldCenter;
    }

    public void Revert()
    {
        if(PetRestoreGate!=null){PetRestoreGate.Request(RevertNow);return;}
        RevertNow();
    }
    private void RevertNow()
    {
        if (!IsActive) return;
        player.Position = innPosition;
        player.Rotation = innRotation;
        loadedTerritory = null;
    }

    public void ApplyWeather(byte weatherId) => timeline.Add("weather", id: weatherId.ToString(), name: "Weather", detail: "apply");
    public void SetWeather(byte weatherId, float transition = 0.5f)
        => timeline.Add("weather", id: weatherId.ToString(), name: "Weather", detail: $"transition={SimTimeline.F(transition, "F1")}");
    public void TickWeather() { }
    public void TickGuard() => PetRestoreGate?.Tick();
    public bool InjectIncomingPacket(uint sourceEntityId, ushort opcode, ReadOnlySpan<byte> body, string what) => false;
    public void HoldSendFirewall(bool hold) { }
    public uint MaxActionEffectCounter => 0;

    public void Dispose() { }
}
