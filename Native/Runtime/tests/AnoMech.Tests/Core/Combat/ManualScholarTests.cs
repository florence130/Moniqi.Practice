using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class ManualScholarTests
{
    [TestCase(90, false)]
    [TestCase(90, true)]
    [TestCase(100, false)]
    [TestCase(100, true)]
    public void InnEosMustMatchBeforeASeparatePracticeFairyCanSpawn(int level, bool lateRegistration)
    {
        using var p = new ManualJobPractice(level, 28);
        var owner = p.Player.EntityId;
        var original = p.Game.World.SpawnEnemy(new EnemySpawnConfig(1008, NameId: 408, Level: 90,
            EnemyList: EnemyListMode.Never, IsHostile: false, ModelCharaId: 407, PetOwnership: new(owner, 6)))!;
        p.Wait(.3);
        var registry = p.Fake.BattleCharas;
        var identity = registry.ReadOwnedPets(owner)!.Single();
        var registration = new CombatPetCommandContext(owner, identity, true, identity.EntityId, 6, 2, 5, "inn");
        registry.PetContext = lateRegistration ? registration with { BuddyEntityId = 0u } : registration;
        if (lateRegistration)
        {
            p.Press(17215, p.Dummy, 6);
            Assert.That(p.Model.Summons.Single().State, Is.EqualTo("unsupported"));
            Assert.That(p.Model.LocalCommandPet, Is.Null);
            Assert.That(registry.ReadOwnedPets(owner), Is.EqualTo(new[] { identity }));
            registry.PetContext = registration;
        }
        p.Press(17215, p.Dummy, 3);
        var fairy = p.Model.LocalCommandPet;
        Assert.That(fairy?.EntryEos, Is.EqualTo(identity), p.Model.SummonReason);
        Assert.That(fairy!.Pawn, Is.Not.Null);
        Assert.That(fairy.Pawn!.EntityId, Is.Not.EqualTo(original.EntityId));
        Assert.That(registry.ReadOwnedPets(owner), Has.Count.EqualTo(2));
        p.Model.Dispose();
        // Drain native despawns without ticking the retired job through PartyCombat.
        for (var i = 0; i < 6; ++i) p.Fake.Frame(.05f, p.Game.World.Tick);
        Assert.That(registry.ReadOwnedPets(owner), Is.EqualTo(new[] { identity }));
        Assert.That(original.Proxy!.Exists, Is.True);
    }

    private static SimCharacter Prepare(ManualJobPractice p, bool summon = false)
    {
        foreach (var bot in p.Game.World.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
        var tank = p.Game.World.Party.Get(PartyRole.MainTank)!;
        var targetModel = p.Fake.BattleCharas.Find(tank.EntityId)!;
        targetModel.HasDrawObject = targetModel.IsModelReady = true;
        p.Fake.BattleCharas.Player.IsModelReady = true;
        tank.SetPosition(p.Player.Position);
        if (summon) p.Press(17215, p.Dummy, 3);
        p.Press(25865, p.Dummy, 3);
        p.Press(166, p.Player);
        Assert.That(p.Model.Resource("AETHERFLOW"), Is.EqualTo(3));
        return tank;
    }

    [Test, Combinatorial]
    public void AetherflowHealsTheSelectedBot([Values(90, 100)] int level, [Values(189u, 7434u)] uint action)
    {
        using var p = new ManualJobPractice(level, 28, solo: false);
        var tank = Prepare(p);
        tank.ApplyDamage(tank.Health * 3 / 5, 7);
        var rows = p.Press(action, tank, 2);
        Assert.That(p.Model.Resource("AETHERFLOW"), Is.EqualTo(2));
        var heals = rows.Where(r => r.ActionId == action && r.SourceEntityId == p.Player.EntityId && r.AppliedDelta > 0);
        Assert.That(heals.Select(h => h.TargetEntityId), Is.EqualTo(new[] { tank.EntityId }),
            $"{p.Model.ConditionalHealingReason} / {string.Join(", ", rows.Select(r => $"{r.ActionId} {r.State} {r.Reason}"))}");
    }

    [TestCase(90)]
    [TestCase(100)]
    public void ExcogitationWaitsUntilTheSelectedBotDropsBelowHalf(int level)
    {
        using var p = new ManualJobPractice(level, 28, solo: false);
        var tank = Prepare(p);
        p.Press(7434, tank);
        Assert.That(tank.FindStatus(1220, p.Player.GameObjectId), Is.Not.Null);
        p.Hit(tank, tank.Health / 4);
        p.Wait(.4);
        Assert.That(p.Runtime.Results.Any(r => r.ActionId == 7434 && r.AppliedDelta > 0), Is.False);
        var hit = p.Hit(tank, tank.MaxHealth / 3, 791);
        p.Wait(2);
        var heals = p.Runtime.Results.Where(r => r.ActionId == 7434 && r.AppliedDelta > 0);
        Assert.That(heals.Select(r => r.TargetEntityId), Is.EqualTo(new[] { tank.EntityId }), p.Model.ConditionalHealingReason);
        Assert.That(tank.Health, Is.GreaterThan(hit.HealthAfter));
        Assert.That(tank.FindStatus(1220, p.Player.GameObjectId), Is.Null);
    }

    private static SimCharacter ChargeFairy(ManualJobPractice practice)
    {
        var tank = Prepare(practice, summon: true);
        for (var i = 0; i < 3; ++i) practice.Press(167, practice.Dummy);
        Assert.That(practice.Model.Resource("FAERIE_GAUGE"), Is.EqualTo(30));
        return tank;
    }

    [Test, Combinatorial]
    public void PactFollowsTheSelectedLifeAndClearsItsBeam([Values(90, 100)] int level,
        [Values("cancel", "death")] string stop)
    {
        using var p = new ManualJobPractice(level, 28, solo: false);
        var tank = ChargeFairy(p);
        tank.ApplyDamage(40000, 7);
        var rows = p.Press(7437, tank, 4.1);
        var beam = p.Model.FeyUnionBeam;
        Assert.That(beam?.B, Is.SameAs(tank), p.Model.PetCommandReason);
        var fairy = beam!.A!;
        Assert.That(fairy.Proxy!.GetTetherId(0), Is.EqualTo(59));
        Assert.That(rows.Any(r => r.ActionId == 7438 && r.TargetEntityId == tank.EntityId && r.AppliedDelta > 0), Is.True);
        switch (stop)
        {
            case "cancel":
                p.Press(7437, tank, 1, replacement: 7869);
                break;
            case "death":
                Assert.That(tank.Die(0, "Fey Union recipient life test"), Is.True);
                tank.ReviveFromLimitBreak();
                break;
        }
        p.Wait(.5);
        Assert.That(p.Model.Faulted, Is.False, p.Model.Failure);
        Assert.That(beam.IsActive, Is.False);
        Assert.That(fairy.Proxy.GetTetherId(0), Is.Zero);
        Assert.That(p.Model.FeyUnionBeam, Is.Null);
        Assert.That(p.Model.Resource("FEY_UNION"), Is.Zero);
        var ticks = p.Runtime.Results.Count(r => r.ActionId == 7438 && r.AppliedDelta > 0);
        tank.SetPosition(p.Player.Position);
        p.Wait(3.5);
        Assert.That(p.Runtime.Results.Count(r => r.ActionId == 7438 && r.AppliedDelta > 0), Is.EqualTo(ticks));
    }

    [TestCase(90)]
    [TestCase(100)]
    public void UnionHoldsTheFairyUntilDissolveThenResumesFollow(int level)
    {
        using var p = new ManualJobPractice(level, 28, solo: false);
        var tank = ChargeFairy(p);
        p.Press(7437, tank, 1.5);
        var fairy = p.Model.FeyUnionBeam!.A!;
        var start = fairy.Position;
        p.Player.SetPosition(start + System.Numerics.Vector3.UnitX * 12);
        p.Wait(2);
        Assert.That(fairy.Position, Is.EqualTo(start));
        p.Press(7437, tank, 2, replacement: 7869);
        Assert.That(fairy.Position, Is.Not.EqualTo(start));
    }

    [TestCase(90)]
    [TestCase(100)]
    public void UnionResumesOnTheSameLifeAfterRangeLossAndEndsAtGaugeExhaustion(int level)
    {
        using var p = new ManualJobPractice(level, 28, solo: false);
        var tank = ChargeFairy(p);
        tank.ApplyDamage(40000, 7);
        p.Press(7437, tank, 1.5);
        var beam = p.Model.FeyUnionBeam!;
        Assert.That(beam?.B, Is.SameAs(tank));
        var fairy = beam!.A!;
        var gauge = p.Model.Resource("FAERIE_GAUGE");
        int Ticks() => p.Runtime.Results.Count(r => r.ActionId == 7438 && r.AppliedDelta > 0 && r.TargetEntityId == tank.EntityId);
        var before = Ticks();
        tank.SetPosition(fairy.Position + System.Numerics.Vector3.UnitX * 35);
        p.Wait(3.1);
        Assert.That(beam.IsActive, Is.False);
        Assert.That(p.Model.FeyUnionRecipient, Is.Null);
        Assert.That(fairy.Proxy!.GetTetherId(0), Is.Zero);
        Assert.That(Ticks(), Is.EqualTo(before));
        Assert.That(p.Model.Resource("FAERIE_GAUGE"), Is.LessThan(gauge));
        Assert.That(p.Model.Resource("FEY_UNION"), Is.GreaterThan(0));
        tank.SetPosition(fairy.Position + System.Numerics.Vector3.UnitX * 29);
        p.Wait(.2);
        Assert.That(p.Model.FeyUnionBeam?.B, Is.SameAs(tank));
        Assert.That(fairy.Proxy.GetTetherId(0), Is.EqualTo(59));
        p.Wait(3.1);
        Assert.That(Ticks(), Is.GreaterThan(before));
        p.Wait(5);
        Assert.That(p.Model.Resource("FAERIE_GAUGE"), Is.Zero);
        Assert.That(p.Model.FeyUnionBeam, Is.Null);
        Assert.That(fairy.Proxy.GetTetherId(0), Is.Zero);
        Assert.That(p.Model.Faulted, Is.False, p.Model.Failure);
    }

    [TestCase(90)]
    [TestCase(100)]
    public void UnionNeverReplacesAnEncounterTetherOrSuppressesItsHealing(int level)
    {
        using var p = new ManualJobPractice(level, 28, solo: false);
        var tank = ChargeFairy(p);
        tank.ApplyDamage(40000, 7);
        p.Press(7437, tank, 1.5);
        var fairy = p.Model.FeyUnionBeam!.A!;
        var mechanic = p.Game.World.Tether(fairy, p.Player, 12);
        p.Wait(3.2);
        Assert.That(fairy.Proxy!.GetTetherId(0), Is.EqualTo(12));
        Assert.That(p.Model.FeyUnionRecipient?.Token.EntityId, Is.EqualTo(tank.EntityId));
        Assert.That(p.Model.FeyUnionBeam, Is.Null);
        Assert.That(p.Runtime.Results.Any(r => r.ActionId == 7438 && r.TargetEntityId == tank.EntityId && r.AppliedDelta > 0), Is.True);
        var target = p.Fake.BattleCharas.Find(tank.EntityId)!;
        target.IsModelReady = false;
        mechanic.Despawn();
        p.Wait(.2);
        Assert.That(p.Model.FeyUnionBeam, Is.Null);
        Assert.That(fairy.Proxy.GetTetherId(0), Is.Zero);
        target.IsModelReady = true;
        p.Wait(.05);
        var nativeFairy = p.Fake.BattleCharas.Find(fairy.EntityId)!;
        Assert.That(nativeFairy.Tethers.Remove(0), Is.True);
        p.Wait(.2);
        Assert.That(p.Model.FeyUnionBeam?.B, Is.SameAs(tank));
        Assert.That(fairy.Proxy.GetTetherId(0), Is.EqualTo(59));
    }

    [TestCase(90)]
    [TestCase(100)]
    public void PactOnEnemyHealsOwnerAndSeraphEndsUnion(int level)
    {
        using var p = new ManualJobPractice(level, 28, solo: false);
        ChargeFairy(p);
        p.Player.ApplyDamage(40000, 7);
        var rows = p.Press(7437, p.Dummy, 4.1);
        Assert.That(rows.Any(r => r.ActionId == 7438 && r.TargetEntityId == p.Player.EntityId && r.AppliedDelta > 0),
            Is.True, p.Model.PetCommandReason);
        Assert.That(p.Model.SelectManualAction(7437, allowQueue: false)?.ActionId, Is.EqualTo(7869));
        var beam = p.Model.FeyUnionBeam;
        Assert.That(beam?.B, Is.SameAs(p.Player));
        Assert.That(beam!.A!.Proxy!.GetTetherId(0), Is.EqualTo(59));
        p.Press(16545, p.Dummy, 3);
        Assert.That(beam.IsActive, Is.False);
        Assert.That(p.Model.Resource("FEY_UNION"), Is.Zero);
        Assert.That(p.Model.SelectManualAction(7869, allowQueue: false), Is.Null);
        Assert.That(p.Model.LocalCommandPet?.PetRow, Is.EqualTo(15));
        p.Wait(22);
        Assert.That(p.Model.SelectManualAction(7437, allowQueue: false)?.ActionId, Is.EqualTo(7437));
    }
}
