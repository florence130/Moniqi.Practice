using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru.P2LightRampant;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public sealed class FruIntermissionRampantTests
{
    private sealed class RampantProbe : IScenario
    {
        private readonly FruP2LightRampantScenario block = new();
        public string Name => block.Name;
        public IPhase Phase => block.Phase;
        public bool FreezeOnPartyDeath => false;
        public IReadOnlyList<IScenarioAi> AiStrats => block.AiStrats;
        internal readonly List<ActionResolved> Fans = [];
        public void Run(SimWorld world, int? ai) => block.Run(world, ai);
        public void OnTetherEnded(TetherEnded e) => block.OnTetherEnded(e);
        public void OnStatusAdded(StatusAdded e) => block.OnStatusAdded(e);
        public void OnActionResolved(ActionResolved e)
        {
            if (e.Action.ActionId == ActionId.HouseOfLight) Fans.Add(e);
            block.OnActionResolved(e);
        }
        public void Tick(float delta, float elapsed) => block.Tick(delta, elapsed);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void BanishUsesSupportCardinalsForPairsAndReturnsToEightClocks(bool pairs)
    {
        int checkedSeats = 0;
        var run = ScenarioRun.Execute(typeof(FruP2LightRampantScenario), 0, 1079, new()
        {
            PlayerRole = PartyRole.CasterDps,
            BeforeScenario = w => w.Party.Player!.PlanSteeredArrival = true,
            Overrides = o => ((FruP2LightRampantStateOverrides)o).Pairs = pairs,
            Probe = p =>
            {
                if (p.Crossed(8.7f))
                    foreach (var member in p.World.Party.ActiveMembers())
                        Assert.That(member.Position.Length(), Is.EqualTo(5).Within(.2f));
                bool banish = p.Crossed(37.05f);
                if (!banish && !p.Crossed(45.85f)) return;
                int[] clocks = banish && pairs ? [0, 2, 6, 4, 6, 4, 0, 2] : [0, 2, 6, 4, 5, 3, 7, 1];
                foreach (var role in Enum.GetValues<PartyRole>())
                {
                    float angle = clocks[(int)role] * MathF.PI / 4;
                    var expected = new Vector3(MathF.Sin(angle), 0, -MathF.Cos(angle));
                    var actual = Vector3.Normalize(p.Member(role)!.Position);
                    Assert.That(Vector3.Dot(actual, expected), Is.GreaterThan(.99f), role.ToString());
                    checkedSeats++;
                }
            }
        });
        Assert.That(run.Passed, run.ToString);
        Assert.That(checkedSeats, Is.EqualTo(16));
    }

    [Test]
    public void HouseOfLightReassignsTheEighthFanAfterADeath()
    {
        var probe = new RampantProbe();
        var run = ScenarioRun.Execute(typeof(RampantProbe), 0, 1079, new()
        {
            CreateScenario = () => probe, PlayerRole = PartyRole.MainTank,
            WriteArtifactsOnFailure = false, StopAt = 47.5f,
            Probe = p =>
            {
                if (p.Crossed(45.65f)) p.Member(PartyRole.CasterDps)!.Die(0, "test casualty before House of Light");
            }
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        Assert.That(probe.Fans, Has.Count.EqualTo(8), run.ToString);
        Assert.That(probe.Fans.All(f => f.Hits.Count == 1), Is.True);
        Assert.That(probe.Fans.SelectMany(f => f.Hits).Distinct().Count(), Is.EqualTo(7));
    }

    [Test]
    public void AThreePersonCenterTowerTriggersInescapableIllumination()
    {
        var run = ScenarioRun.Execute(typeof(FruP2LightRampantScenario), 0, 1079, new()
        {
            StopAt = 37, WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (!p.Crossed(33.72f)) return;
                var inside = p.World.Party.ActiveMembers().OfType<SimPartyNpc>()
                    .First(m => m.Position.Length() < FruP2LightRampantState.TowerRadius);
                inside.StopMoving();
                inside.SetPosition(new Vector3(7, 0, 0));
            }
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        Assert.That(run.Deaths.Any(d => d.ActionId == ActionId.InescapableIllumination), Is.True, run.ToString);
    }
}
