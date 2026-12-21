using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Fru.P2DiamondDust;
using static AnoMech.Scenarios.Fru.P2DiamondDust.FruP2DiamondDustState;

namespace AnoMech.Tests;

public sealed class FruIntermissionDiamondTests
{
    [Test]
    public void DiamondKeepsBothPartiesOppositeThroughTheSameTurn(
        [Range(0, 3)] int offset, [Values] bool stillness, [Values] bool axe)
    {
        int first = (axe ? 2 : 0) + (stillness ? 0 : 1);
        int start = first == 0 ? 0 : first + 4;
        int degrees = offset switch { 0 => 180, 1 => -135, 2 => 90, _ => 135 };
        int mirror = (start + offset + (axe ? 0 : 4)) % 8;
        int drops = 0, arrivals = 0;
        var run = ScenarioRun.Execute(typeof(FruP2DiamondDustScenario), 0, 1079, new()
        {
            PlayerRole = (PartyRole)(2 * offset + (stillness ? 0 : 1)),
            BeforeScenario = w => w.Party.Player!.PlanSteeredArrival = true,
            Overrides = o =>
            {
                var options = (FruP2DiamondDustStateOverrides)o;
                options.FirstIcicle = first;
                options.MirrorOctant = mirror;
                options.GazeOctant = (mirror + 3) % 8;
                options.Axe = axe;
                options.SupportsMarked = axe != stillness;
                options.Stillness = stillness;
            },
            Probe = p =>
            {
                if (drops < HolyWaves && p.Crossed(HolyAt(drops) - .35f))
                {
                    var one = p.Member(PartyRole.RegenHealer)!.Position;
                    var two = p.Member(PartyRole.ShieldHealer)!.Position;
                    Assert.That(Vector3.Distance(one, -two), Is.LessThan(1f), $"drop {drops + 1}");
                    float angle = ((MathF.Atan2(one.X, -one.Z) * 180 / MathF.PI - start * 45 + 540) % 360) - 180;
                    if (drops == 0 && offset != 0) Assert.That(angle, Is.EqualTo(0).Within(2));
                    else Assert.That(angle * Math.Sign(degrees), Is.GreaterThan(18 * drops));
                    drops++;
                }
                if (p.Crossed(39.9f))
                    foreach (var role in Enum.GetValues<PartyRole>())
                    {
                        var target = Point(start + degrees / 45 + ((int)role % 2) * 4, 17);
                        Assert.That(Vector3.Distance(p.Member(role)!.Position, target), Is.LessThan(.5f), role.ToString());
                        arrivals++;
                    }
            }
        });
        Assert.That(run.Passed, run.ToString);
        Assert.That((drops, arrivals), Is.EqualTo((4, 8)));
    }
}
