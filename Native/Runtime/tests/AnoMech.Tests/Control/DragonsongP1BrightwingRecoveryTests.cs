using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Dragonsong;
using ActionType = FFXIVClientStructs.FFXIV.Client.Game.ActionType;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase(1)]
    [TestCase(3)]
    [TestCase(3, true)]
    public void PureOfHeartDepartureTopsOffEvenSmallDeficits(int count, bool intoOpening = false)
    {
        StartPrisonRecovery(41f);
        if (intoOpening)
        {
            DragonsongNumbers.For("P2", DragonsongFight.Of(game.World));
            SetP6Clock(1f);
        }
        var patients = game.World.Party.ActiveMembers().Where(m => m != source).Take(count).ToArray();
        foreach (var patient in patients) fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health -= 1000;
        var plan = PrepareP6Support();
        Assert.That(plan, Is.Not.Null, bridge.Failure);
        if (count == 1) Assert.That(plan!.Target, Is.SameAs(patients[0]));
        else Assert.That(plan!.Cast.ActionId, Is.AnyOf(124u, 16534u));
        Assert.That(BeginP6Support(plan!), Is.True);
        AdvanceP6Pet(plan!.Cast.CastSeconds);
        Assert.That(ReleaseP6Support(plan), Is.True);
        AdvanceP6Pet(1);
        foreach (var patient in patients) Assert.That(patient.Health, Is.EqualTo(patient.MaxHealth));
        if (intoOpening)
        {
            var fight = DragonsongFight.Of(game.World)!;
            Assert.That(fight.NeedsTransitionRecovery(game.World), Is.False);
            fake.BattleCharas.ActorAt(patients[0].Proxy!.Slot)!.Health -= 1000;
            Assert.That(fight.NeedsTransitionRecovery(game.World), Is.False);
        }
    }

    [Test]
    public void PureOfHeartPrioritizesLethalHitOverLowerHpRatio()
    {
        StartPrisonRecovery(35f);
        var party = game.World.Party;
        var tank = party.Get(PartyRole.OffTank)!;
        var caster = party.Get(PartyRole.CasterDps)!;
        fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health = tank.MaxHealth * 8 / 10;
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.Health = caster.MaxHealth * 92 / 100;
        boss.Casting.NativeCast(DragonsongConstants.ActionId.PureOfHeart, ActionType.Action, 0, 4f, false);
        var plan = PrepareP6Support();
        Assert.That(plan?.Target, Is.SameAs(caster), $"action={plan?.Cast.ActionId} {bridge.Failure}");
        Assert.That(BeginP6Support(plan!), Is.True);
        AdvanceP6Pet(plan!.Cast.CastSeconds);
        Assert.That(ReleaseP6Support(plan), Is.True);
        AdvanceP6Pet(1);
        Assert.That(caster.Health, Is.EqualTo(caster.MaxHealth));
    }

    private void StartPrisonRecovery(float time)
    {
        Start("WHM", sourceRole: PartyRole.RegenHealer, scenarioOverride: new DragonsongPlannedActionsTests.Probe(
            DragonsongZone.PureOfHeart, bossBaseId: DragonsongConstants.BNpcBaseId.SerCharibert));
        var world = game.World;
        world.Numbers = DragonsongNumbers.For("P1.5");
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        SetP6Clock(time);
        foreach (var member in world.Party.ActiveMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth;
    }

    [Test]
    public void Brightwing4025RecoversBothBaitPairsWithRealMedicaBeforeDeparture()
    {
        Start("WHM", sourceRole: PartyRole.RegenHealer, scenarioOverride: new DragonsongPlannedActionsTests.Probe(
            DragonsongZone.PureOfHeart, bossBaseId: DragonsongConstants.BNpcBaseId.SerCharibert));
        var world = game.World;
        world.Numbers = DragonsongNumbers.For("P1.5");
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        SetP6Clock(9.6f);
        boss.Casting.NativeCast(DragonsongConstants.ActionId.PureOfHeart, ActionType.Action, 0, 31.7f, false);

        // v0846cn/dsr-full-a, last Shake It Off tick through the first cone. Both lilies were spent.
        (PartyRole Role, uint Hp, uint MaxHp, uint ObservedHit)[] baits =
        [
            (PartyRole.RegenHealer, 49897, 62077, 57383),
            (PartyRole.ShieldHealer, 47753, 62077, 58018),
            (PartyRole.CasterDps, 49248, 62077, 59271),
            (PartyRole.PhysRangedDps, 56385, 68225, 56920),
        ];
        foreach (var member in world.Party.ActiveMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth;
        foreach (var (role, hp, maxHp, hit) in baits)
        {
            var proxy = fake.BattleCharas.ActorAt(world.Party.Get(role)!.Proxy!.Slot)!;
            proxy.MaxHealth = maxHp;
            proxy.Health = hp;
            Assert.That(hp, Is.LessThan(hit));
        }
        for (var gcd = 0; gcd < 2; gcd++)
        {
            var medica = PrepareP6Support();
            Assert.That(medica?.Cast.ActionId, Is.EqualTo(124u), bridge.Failure);
            Assert.That(BeginP6Support(medica!), Is.True);
            AdvanceP6Pet(medica!.Cast.CastSeconds);
            Assert.That(ReleaseP6Support(medica), Is.True);
            AdvanceP6Pet(1);
        }
        Assert.That(fight.LogTime(world), Is.LessThan(16f));
        var wing = DragonsongNumbers.Unmitigated("P1.5", DragonsongConstants.ActionId.Brightwing)!.Value;
        foreach (var bait in baits)
        {
            var member = world.Party.Get(bait.Role)!;
            var scale = ((IDutyNumbers)fight).HpScale(member);
            var highRoll = wing.LostFor(member) * ((1f + IncomingDamage.Variance) * scale);
            if (bait.Role == PartyRole.RegenHealer)
                Assert.That(MathF.Round(highRoll), Is.GreaterThan(member.MaxHealth));
            var covered = (uint)MathF.Round(highRoll * (1f - Mitigation.ByStatusId[1195].Magic));
            Assert.That(member.Health, Is.GreaterThan(bait.ObservedHit), bait.Role.ToString());
            Assert.That(member.Health, Is.GreaterThan(covered), bait.Role.ToString());
        }
        Assert.That(fight.GroupHealApproaching(world, source, 124), Is.False);
    }
}
