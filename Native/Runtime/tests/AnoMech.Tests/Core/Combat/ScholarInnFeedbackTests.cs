using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed unsafe class ScholarInnFeedbackTests
{
    [TestCase(90, false, (byte)7, false)]
    [TestCase(100, false, (byte)7, false)]
    [TestCase(100, true, (byte)7, false)]
    [TestCase(100, false, (byte)7, true)]
    [TestCase(90, false, (byte)6, false)]
    [TestCase(100, false, (byte)6, false)]
    [TestCase(90, true, (byte)6, false)]
    [TestCase(100, true, (byte)6, false)]
    public void InnCensusAndBuddySurviveAnEmptyLookupButRejectConflicts(int level, bool conflict, byte row, bool mismatchedRow)
    {
        using var p = new ManualJobPractice(level, 28);
        var owner = p.Player.EntityId;
        var original = p.Game.World.SpawnEnemy(new EnemySpawnConfig(row == 6 ? 1008u : 1009u, Level: 90,
            EnemyList: EnemyListMode.Never, IsHostile: false, ModelCharaId: row == 6 ? 407u : 408u, PetOwnership: new(owner, row)))!;
        p.Wait(.3);
        var registry = p.Fake.BattleCharas;
        var entry = registry.ReadOwnedPets(owner)!.Single();
        registry.PetContext = new(owner, conflict ? entry with { EntityId = entry.EntityId + 10 } : null,
            true, entry.EntityId, mismatchedRow ? (byte)6 : row, 2, 5, "inn");
        Assert.That(p.Model.MissingFairyFor(16545), Is.True);
        p.Press(17215, p.Dummy, 6);
        if (conflict || mismatchedRow)
        {
            Assert.That(p.Model.LocalCommandPet, Is.Null);
            Assert.That(registry.ReadOwnedPets(owner), Is.EqualTo(new[] { entry }));
            return;
        }
        var fairy = p.Model.LocalCommandPet!;
        Assert.That(fairy?.EntryEos, Is.EqualTo(entry), p.Model.SummonReason);
        var pawn = registry.ReadOwnedPets(owner)!.Single(x => x != entry);
        var member = new Buddy.BuddyMember { EntityId = entry.EntityId, DataId = row, CurrentHealth = 8, MaxHealth = 9, Synced = 1 };
        byte order = 4, stance = 6;
        try
        {
            for (var pass = 0; pass < 2; ++pass)
            {
                SourceJobGaugeMirror.SyncCommandBuddyPetBuffer(&member, ref order, ref stance, owner, 28, pawn, 70, 100, fairy!.ReadyCommandPet);
                Assert.That(member.EntityId, Is.EqualTo(pawn.EntityId));
                SourceJobGaugeMirror.RestoreSummonerBuddyPetBuffer(&member, ref order, ref stance, null);
                Assert.That((member.EntityId, member.DataId, member.CurrentHealth, member.MaxHealth, member.Synced, order, stance),
                    Is.EqualTo((entry.EntityId, row, 8u, 9u, (byte)1, (byte)4, (byte)6)));
            }
        }
        finally { SourceJobGaugeMirror.RestoreSummonerBuddyPetBuffer(&member, ref order, ref stance, null); }
        Assert.That(original.Proxy!.Exists, Is.True);
    }
}