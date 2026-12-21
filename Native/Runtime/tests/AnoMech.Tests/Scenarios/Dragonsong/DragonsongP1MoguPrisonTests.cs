using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1PureOfHeart;
using AnoMech.Scenarios.Dragonsong.P45Rescue;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P1PureOfHeart.DragonsongP1PureOfHeartState;

namespace AnoMech.Tests;

public sealed class DragonsongP1MoguPrisonTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void ADelayedSkyblindExpiresAtTheDropBeforeTheBaitRunsBack(bool rescue)
    {
        var first = rescue ? 19.5f : 19.458f;
        var checks = 0;
        var type = rescue ? typeof(DragonsongP45RescueScenario) : typeof(DragonsongP1PureOfHeartScenario);
        var run = ScenarioRun.Execute(type, 0, 2026, new()
        {
            PlayerRole = RegenHealer, StopAt = first + 9.5f,
            Probe = p =>
            {
                var healer = p.Member(RegenHealer)!;
                if (p.Crossed(first + 4f))
                {
                    var debuff = healer.FindStatus(StatusId.Skyblind)!;
                    healer.AddStatus(StatusId.Skyblind, 2.6f, sourceObject: debuff.SourceObject);
                    checks++;
                }
                if (p.Crossed(first + 6.35f))
                {
                    Assert.That(healer.HasStatus(StatusId.Skyblind), Is.True);
                    Assert.That(healer.Position.X, Is.LessThan(PrisonCenter.X - 6));
                    Assert.That(healer.MoveDestination, Is.Null);
                    checks++;
                }
                if (!p.Crossed(first + 8.9f)) return;
                Assert.That(healer.HasStatus(StatusId.Skyblind), Is.False);
                Assert.That(Vector3.Distance(healer.Position, PrisonCenter), Is.LessThan(.3f));
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(3));
    }

    [TestCase(false, false, false)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(true, true, false)]
    [TestCase(false, false, true)]
    [TestCase(true, false, true)]
    public void BothPrisonsAlternateSidesAndDropEachPairTogether(bool rescue, bool owned, bool custom)
    {
        PartyRole[][] pairs = [[RegenHealer, ShieldHealer], [PhysRangedDps, CasterDps], [MeleeDpsA, MeleeDpsB], [MainTank, OffTank]];
        IScenario scenario = rescue ? new DragonsongP45RescueScenario() : new DragonsongP1PureOfHeartScenario();
        if (custom)
        {
            pairs = [[MainTank, CasterDps], [RegenHealer, MeleeDpsB], [OffTank, ShieldHealer], [MeleeDpsA, PhysRangedDps]];
            var duty = new DragonsongRun([scenario]);
            duty.ConfigureTargets(pairs.SelectMany((pair, index) => pair.Select(r => new Moniqi.Control.Protocol.DragonsongTarget
                { mechanic = rescue ? "p45.wing" : "p15.wing", seat = (int)r, choice = (index + 1).ToString() })).ToArray());
            scenario = duty;
        }
        var checkedWaves = 0;
        var nextSimulatedHeal = 22f;
        var run = ScenarioRun.Execute(scenario.GetType(), 0, 2026, new()
        {
            CreateScenario = () => scenario, PlayerRole = CasterDps, StopAt = 43.4f,
            BeforeScenario = world =>
            {
                if (owned) world.Numbers = new DragonsongFight(rescue ? "P4.5" : "P1.5", [], [])
                    { SourceOwnsActions = true, SourceOwnsP1Support = true };
            },
            Probe = p =>
            {
                if (rescue && owned && p.Crossed(nextSimulatedHeal))
                {
                    var ally = DragonsongFight.Of(p.World)!.RescueRecipient!.Actor;
                    Assert.That(ally.HasStatus(2977), Is.True);
                    ally.ApplyHealing(25000);
                    nextSimulatedHeal += 3f;
                }
                for (var wave = 0; wave < 4; wave++)
                {
                    var at = 19.5f + 5 * wave;
                    var sign = wave % 2 == 0 ? -1 : 1;
                    if (p.Crossed(at - .2f))
                    {
                        var nearest = Enum.GetValues<PartyRole>().OrderBy(r => Vector3.Distance(p.Member(r)!.Position, Charibert)).Take(2);
                        Assert.That(nearest, Is.EquivalentTo(pairs[wave]), $"Wave {wave + 1}");
                        var pair = pairs[wave].Select(r => p.Member(r)!.Position - Charibert).ToArray();
                        Assert.That(pair.Select(v => v.X * sign), Is.All.GreaterThan(1f), $"Wave {wave + 1} side");
                        Assert.That(pair[0].Z, Is.GreaterThan(0));
                        Assert.That(pair[1].Z, Is.LessThan(0));
                        checkedWaves++;
                    }
                    if (!p.Crossed(at + 6.2f)) continue;
                    var pools = p.World.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.Casting.IsCasting &&
                        e.Casting.ActionId == ActionId.Skyblind).Select(e => e.Position - PrisonCenter).ToArray();
                    Assert.That(pools, Has.Length.EqualTo(2), $"Wave {wave + 1} pools");
                    Assert.That(Vector3.Distance(pools[0], pools[1]), Is.LessThan(.6f));
                    Assert.That(pools[0].X * sign, Is.GreaterThan(3.5f));
                    Assert.That(pools[0].Z, wave < 2 ? Is.LessThan(0) : Is.GreaterThan(3.5f));
                    Assert.That(pools[0].Length(), Is.LessThan(PrisonRadius));
                    checkedWaves++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedWaves, Is.EqualTo(8));
    }
}
