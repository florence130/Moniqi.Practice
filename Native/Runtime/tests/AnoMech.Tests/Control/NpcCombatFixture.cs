using AnoMech.Core.Combat;

namespace AnoMech.Tests;

internal static class NpcCombatFixture
{
    internal static NpcCombatPreset Preset(uint job) =>
        NpcCombatPresets.TryGet(job, out var preset) && preset != null
            ? preset : throw new AssertionException($"Missing NPC preset for job {job}.");
}
