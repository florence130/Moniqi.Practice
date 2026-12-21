using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1PureOfHeart;
using static AnoMech.Scenarios.Dragonsong.P1PureOfHeart.DragonsongP1PureOfHeartState;

namespace AnoMech.Tests;

public sealed class DragonsongP1PrisonGatherTests
{
    [TestCase(true, 186u, true)]
    [TestCase(false, 186u, false)]
    [TestCase(true, 25865u, false)]
    public void PrisonGatherPreservesOnlyThePlannedSuccor(bool support, uint action, bool finish)
    {
        var released = 0;
        var interrupted = 0;
        var origin = Vector3.Zero;
        var gathered = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP1PureOfHeartScenario), 0, 2411, new()
        {
            PlayerRole = PartyRole.MeleeDpsA,
            BeforeScenario = world => world.Numbers = new DragonsongFight("P1.5", [], [])
                { SourceOwnsActions = true, SourceOwnsP1Support = support },
            StopAt = 8.1f,
            Probe = probe =>
            {
                var scholar = probe.Member(PartyRole.ShieldHealer)!;
                if (probe.Crossed(5.02f))
                {
                    origin = scholar.Position;
                    probe.World.Party.Act(scholar, new EnemyAction(action)
                    {
                        Cast = new() { CastSecondsOverride = 1.92f },
                        CompleteSourceCastAtBarEnd = true,
                        OnCastMoved = () => interrupted++,
                        PrepareExternalResponse = ctx => ctx.RegisterExternalResponse(() =>
                        {
                            released++;
                            return EnemyActionResponseDisposition.Owned;
                        }),
                    }, scholar);
                }
                if (probe.Crossed(6.3f))
                    Assert.That(Vector3.Distance(scholar.Position, origin) < .1f, Is.EqualTo(finish));
                if (probe.Crossed(8f))
                {
                    var waiting = support ? Charibert - Vector3.UnitZ * 3.5f : PrisonCenter;
                    gathered = Vector3.Distance(scholar.Position, waiting) < .75f;
                }
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        Assert.That((released, interrupted), Is.EqualTo(finish ? (1, 0) : (0, 1)));
        Assert.That(gathered, Is.True);
    }
}
