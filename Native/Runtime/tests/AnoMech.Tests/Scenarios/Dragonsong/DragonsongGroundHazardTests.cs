using System.Globalization;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;
using AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongGroundHazardTests
{
    private static void FixWrath(object raw) =>
        DragonsongP5WrathOfTheHeavensScenarioTests.Fixed((DragonsongP5WrathOfTheHeavensStateOverrides)raw);

    [TestCase(EObjId.Fire, ActionId.HeavensStakeAoe, StatusId.Burns, 1, .7f, 2.25f)]
    [TestCase(EObjId.Ice, ActionId.HiemalStormAoe, StatusId.Frostbite, 1, .7f, 2.25f)]
    [TestCase(EObjId.LiquidHeaven, ActionId.LiquidHeaven, StatusId.Burns, 1, 1.1f, 3.5f)]
    [TestCase(EObjId.LiquidHeaven, ActionId.LiquidHeaven, StatusId.Burns, 2, 1.1f, 2.5f)]
    [TestCase(EObjId.LiquidHeaven, ActionId.LiquidHeaven, StatusId.Burns, 3, 1.1f, 2.5f)]
    [TestCase(EObjId.LiquidHeaven, ActionId.LiquidHeaven, StatusId.Burns, 4, 1.1f, 2.5f)]
    [TestCase(EObjId.LiquidHeaven, ActionId.LiquidHeaven, StatusId.Burns, 5, 1.1f, 2.5f)]
    public void VisualAndContactHaveIndependentClocksFromEachRelease(uint model, uint action, ushort status, int drop,
        float visualDelay, float contactDelay)
    {
        var liquid = model == EObjId.LiquidHeaven;
        var index = drop - 1;
        var expected = liquid ? DragonsongP5WrathOfTheHeavensScenario.IntroLead + DragonsongP5WrathOfTheHeavensState.LiquidHeavenAt[index]
            : model == EObjId.Fire ? DragonsongP2SanctityMeteorsState.StakeAt : DragonsongP2SanctityMeteorsState.StormAt;
        float? contact = null;
        var run = ScenarioRun.Execute(liquid ? typeof(DragonsongP5WrathOfTheHeavensScenario) : typeof(DragonsongP2SanctityMeteorsScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.MeleeDpsB, StopAt = expected + contactDelay + .12f,
            Overrides = liquid ? FixWrath : null,
            Probe = p =>
            {
                var player = p.Member(PartyRole.MeleeDpsB)!;
                if (p.Crossed(expected + .55f))
                {
                    var centers = p.World.Children.OfType<SimEventObject>().Where(o => o.IsActive && o.EObjRowId == model)
                        .Select(o => o.Position).ToArray();
                    var point = centers[index];
                    if (index > 0) point += Vector3.Normalize(point - centers[index - 1]) * 1.5f;
                    Assert.That(centers.Take(index).All(at => Vector3.Distance(at, point) > 6), Is.True);
                    DebugBotControl.Enabled = false;
                    player.StopMoving();
                    player.SetPosition(point);
                }
                if (player.HasStatus(status)) contact ??= p.Time;
            },
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        var rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
        var releases = rows.Where(r => r["kind"] == "ability" && r["id"] == action.ToString()).ToArray();
        var released = float.Parse(releases[index]["t"], CultureInfo.InvariantCulture);
        var pool = rows.Where(r => r["kind"] == "eobj_spawn" && r["id"] == model.ToString()).ElementAt(index);
        // Wrath recycles the earlier twister slots for Liquid Heaven.
        var visual = rows.SkipWhile(r => r != pool).First(r => r["kind"] == "ac" &&
            r["actor"] == pool["actor"] && r["id"] == "0x199" && r["p"] == "0x1");
        var activated = float.Parse(visual["t"], CultureInfo.InvariantCulture);
        Assert.That(released, Is.EqualTo(expected).Within(.06f));
        Assert.That(activated - released, Is.EqualTo(visualDelay).Within(2 * ScenarioRun.FrameSeconds));
        Assert.That(contact - released, Is.EqualTo(contactDelay).Within(2 * ScenarioRun.FrameSeconds), run.ToString);
        Assert.That(releases.Length, Is.EqualTo(liquid ? DragonsongP5WrathOfTheHeavensState.LiquidHeavenAt.Count(t =>
            t + DragonsongP5WrathOfTheHeavensScenario.IntroLead <= run.Elapsed) : 4));
        TestContext.Out.WriteLine($"Model {model}, drop {drop}, release {released:F3}, visual +{activated-released:F3}, contact +{contact-released:F3}.");
    }

    [Test]
    public void LeavingTheFirstLiquidPoolAfterTheSecondDropAvoidsBurns()
    {
        var start = DragonsongP5WrathOfTheHeavensScenario.IntroLead + DragonsongP5WrathOfTheHeavensState.LiquidHeavenAt[0];
        var escaped = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP5WrathOfTheHeavensScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.MeleeDpsB, StopAt = start + 4f, Overrides = FixWrath,
            Probe = p =>
            {
                var player = p.Member(PartyRole.MeleeDpsB)!;
                if (p.Crossed(start + 1.5f))
                {
                    DebugBotControl.Enabled = false;
                    player.StopMoving();
                    player.SetPosition(p.World.Children.OfType<SimEventObject>().First(o => o.IsActive && o.EObjRowId == EObjId.LiquidHeaven).Position);
                }
                if (p.Crossed(start + 3.4f))
                {
                    player.SetPosition(new Vector3(0, 0, -9));
                    escaped = true;
                }
                Assert.That(player.HasStatus(StatusId.Burns), Is.False);
            }
        });
        Assert.That(run.Passed && escaped, Is.True, run.ToString);
    }

    [Test]
    public void UnconfirmedLiquidDropsLeaveNoPools()
    {
        var lead = DragonsongP5WrathOfTheHeavensScenario.IntroLead;
        var checkedDrops = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP5WrathOfTheHeavensScenario), 0, 2026, new()
        {
            StopAt = lead + 53f, Overrides = FixWrath,
            Probe = p =>
            {
                if (p.Crossed(lead + 46f))
                {
                    var dragon = p.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.Vedrfolnir);
                    ((FakeBattleChara)dragon.Proxy!).ActionEffectReceiptOverride = e => e.ActionId == ActionId.LiquidHeaven ? 0u : null;
                }
                if (!p.Crossed(lead + 52.9f)) return;
                Assert.That(p.World.Children.OfType<SimEventObject>().Any(o => o.IsActive && o.EObjRowId == EObjId.LiquidHeaven), Is.False);
                checkedDrops = true;
            }
        });
        Assert.That(run.Passed && checkedDrops, Is.True, run.ToString);
    }
}
