using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong.P6Dragons;

namespace AnoMech.Tests;

public sealed class DragonsongP6GatherTests
{
    [TestCase(0,false)][TestCase(0,true)][TestCase(1,false)]
    [TestCase(1,true)][TestCase(2,false)][TestCase(2,true)]
    public void WrothPartyGathersWithTravelMarginBeforeTheFirstAkhMornAndClearsEveryOrbLayout(int layout,bool tail)
    {
        var checkedGather=false;
        var run=ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario),0,2026,new()
        {
            PlayerRole=PartyRole.MeleeDpsB,
            Overrides=value=>
            {
                var settings=(DragonsongP6StateOverrides)value;
                settings.OrbLayout=layout;settings.Tail1=tail;
                settings.AkhMornTarget=PartyRole.MeleeDpsB;
            },
            Probe=probe=>
            {
                if(!probe.Crossed(11))return;
                checkedGather=true;
                var positions=Enum.GetValues<PartyRole>().Select(role=>probe.Member(role)!.Position).ToArray();
                Assert.That(positions.Max(p=>MathF.Abs(p.X)),Is.GreaterThanOrEqualTo(18));
                var centre=positions.Aggregate(Vector3.Zero,(sum,p)=>sum+p)/positions.Length;
                Assert.That(positions.Max(p=>Vector3.Distance(p,centre)),Is.LessThan(1),
                    "The party needs time already gathered before the native player and first impact settle.");
            }
        });
        Assert.That(checkedGather,Is.True);
        Assert.That(run.Passed,Is.True,run.ToString);
    }
}
