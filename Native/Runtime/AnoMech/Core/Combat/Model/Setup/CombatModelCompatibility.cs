#nullable enable
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    // Compatibility entry for existing 1.0.6 callers. Production factories use the typed overload.
    public CombatJobModelBridge(
        Func<object, JsonElement> dispatch, ICombatResolutionTransport transport,
        Func<uint, CombatJobActionMetadata?> metadata, Action<CombatResolutionResult> completed,
        string id, string job,
        CombatActorToken source, CombatNumericProfile profile,
        DirectFormula damageFormula, object? stats = null,
        CombatJobNativeData? nativeData = null, bool localPlayer = false,
        CombatAutoAttackProfile? autoAttack = null, CombatMnk100Context? mnk100 = null,
        CombatHitSettlementContext? hitSettlement = null, string? autoApplicationProfile = null,
        string? enemyAreaMitigationProfile = null, string? roleResistanceProfile = null,
        string? encounterTargetProfile = null, double? encounterWorldOrigin = null,
        Func<long>? sourceRevision = null, string? encounterPartyDefenseProfile = null,
        string? tankStatusProfile = null, string? dsrHealerSupportProfile = null,
        string? dsrLeyLinesProfile = null, string? dsrShakeProfile = null,
        string? dsrPetBarrierProfile = null, bool selectedDsrCaster = false,
        string? edenSheltronProfile = null, string? bardProfile = null,
        string? jobRotationProfile = null, bool remotePlayer90 = false,
        bool remotePlayer100 = false, bool prepareNpc = false)
        : this(new CombatModelHost(dispatch, transport, metadata, completed, sourceRevision),
            new CombatModelSource(id, job, source, profile, damageFormula)
            {
                Stats = stats,
                Native = nativeData,
                Weapon = autoAttack,
                Monk = mnk100,
                Settlement = hitSettlement,
                Binding = ResolveBinding(profile.Level, localPlayer, remotePlayer90, remotePlayer100, prepareNpc)
            },
            new CombatModelProfiles
            {
                AutoApplication = autoApplicationProfile,
                EnemyMitigation = enemyAreaMitigationProfile,
                Resistance = roleResistanceProfile,
                TargetEffects = encounterTargetProfile,
                WorldOrigin = encounterWorldOrigin,
                PartyDefense = encounterPartyDefenseProfile,
                TankStatus = tankStatusProfile,
                HealerSupport = dsrHealerSupportProfile,
                LeyLines = dsrLeyLinesProfile,
                Shake = dsrShakeProfile,
                PetBarrier = dsrPetBarrierProfile,
                SelectedJob90 = selectedDsrCaster,
                Sheltron = edenSheltronProfile,
                Bard = bardProfile,
                Rotation = jobRotationProfile
            })
    {
    }

    private static CombatSeatBinding ResolveBinding(int level, bool localPlayer, bool remotePlayer90,
        bool remotePlayer100, bool prepareNpc)
    {
        // Legacy callers supplied two independent flags. A mismatched level never grants manual input.
        if (prepareNpc && (remotePlayer90 || remotePlayer100))
            throw new InvalidOperationException("Only unclaimed NPCs may defer source binding.");
        var remote = level == 90 && remotePlayer90 || level == 100 && remotePlayer100;
        return CombatModelSource.ResolveBinding(localPlayer, remote, prepareNpc);
    }
}
