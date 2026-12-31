#nullable enable
using AnoMech.Core.Combat;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private CombatJobModelBridge CreateStandaloneModel(CombatModelHost host, string id, CombatActorToken token,
        CombatJobIdentity identity, NpcCombatPreset preset, CombatNumericProfile numeric, string stream,
        bool localPlayer, CombatEquipment90? actual = null, CombatMnk100Context? monk = null)
    {
        var equipped = actual == null ? null : CombatSyncedJob.Equipped90(actual, preset.Action.Formula, enableMedicine: false);
        var attributes = equipped?.Attributes ?? (monk is { Stats: var stats }
            ? CombatModelSource.HitAttributes(stats)
            : new CombatHitAttributes(preset.CriticalHit, preset.DirectHit, numeric.Determination, preset.SkillSpeed, preset.SpellSpeed));
        var actor = new CombatModelSource(id, identity.Key, token, numeric, preset.Action.Formula)
        {
            Binding = localPlayer ? CombatSeatBinding.LocalPlayer : CombatSeatBinding.Automatic,
            Native = liveJobData,
            Stats = CombatModelSource.Attributes(attributes with { Determination = numeric.Determination }),
            Weapon = equipped?.Weapon ?? monk?.AutoAttack ?? CombatAutoAttackProfiles.Find(identity.JobId),
            Monk = monk,
            Settlement = equipped?.Settlement(channel => CombatStream(stream, channel)) ?? StandaloneHits(numeric, attributes, stream)
        };
        var leyLines = directHitsEnabled && (!localPlayer || BossModTrainingRun);
        var rules = StandaloneProfiles(identity, numeric.Level) with
        {
            AutoApplication = equipped == null ? null : CombatJobModelBridge.AutoApplication90,
            LeyLines = DsrLeyLinesProfileFor(identity.Key, numeric.Level, leyLines)
        };
        return new(host, actor, rules);
    }

    private CombatModelProfiles StandaloneProfiles(CombatJobIdentity job, int level)
    {
        if (level != 90 || !SelectedTrainingRun && LocalEncounter90 == null &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) == null) return new();
        return new()
        {
            Resistance = CombatRoleResistance.For(job.Key, level) != null ? CombatRoleResistance.Profile90 : null,
            EnemyMitigation = CombatEnemyAreaMitigation.Supports(job.Key, level) ? CombatEnemyAreaMitigation.Profile90 : null,
            PartyDefense = CombatEncounterPartyDefense.ProfileFor(job.JobId, level)
        };
    }
}
