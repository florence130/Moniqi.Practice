using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P2DiamondDust;

namespace AnoMech.Tests;

public sealed class MechanicTeachingTests
{
    private Game game = null!;
    private SimWorld World => game.World;

    [SetUp] public void SetUp()
    {
        FakeGame.Install();
        game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
    }
    [TearDown] public void TearDown() => game.Dispose();
    private void Seat(PartyRole role) => World.SeatParty(new LocalPartyProvider { Solo = true, RoleOverride = role }.Roster(22));

    [Test] public void RaidbossReceivesActualMarkerTargetsOncePerApplicationWithoutTeachingText()
    {
        World.SeatParty(new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(22));
        World.Tick(.016f);
        World.Reseed(101);
        var player = World.Party.Player!;
        var other = World.Party.ActiveMembers().First(member => member != player);
        Assert.That(World.Raidboss.Read(World.Teaching.RunId, 1238), Is.Null);
        World.Raidboss.Request();
        World.Teaching.Explain(0, 12, "lesson", "either", _ => "teaching instructions");
        other.AttachLockonVfx(0x159);
        player.AttachLockonVfx(0x159, "personal instructions");
        var sheet = World.Raidboss.Read(World.Teaching.RunId, 1238)!;
        Assert.That(sheet.lines.Select(line => line.Split('|')[2]), Is.EqualTo(new[] { other.EntityId.ToString("X8"), player.EntityId.ToString("X8") }));
        Assert.That(sheet.lines.All(line => line.StartsWith("27|") && line.Contains("|0159|") && !line.Contains("instructions")), Is.True);
        Assert.That(World.Raidboss.Read(sheet.run, sheet.zone)!.last, Is.EqualTo(sheet.last));
        World.Reseed(102);
        Assert.That(World.Raidboss.Read(World.Teaching.RunId, 1238)!.lines, Is.Empty);
    }

    [Test] public void AllSlashCombinationsShowBothAssignmentsAtTheStrategySpot([Values] PartyRole role)
    {
        Seat(role);
        int combinations = 0;
        for (uint mask = 0; mask < 256; ++mask)
        {
            if (BitOperations.PopCount(mask) != 4) continue;
            World.Events.Clear(); World.Reseed(103 + (int)mask);
            var marked = Enum.GetValues<PartyRole>().Where(r => (mask & (1u << (int)r)) != 0).ToArray();
            var state = new DragonsongP1KnightsState(World.Rng, new() { FirstSlashMarked = marked });
            new DragonsongP1KnightsMoguAi().Run(state, World);
            World.Teaching.Enabled = false;
            World.Events.Advance(38.5f);
            Assert.That(World.Teaching.Read(), Is.Null);
            var cues = World.Teaching.ReadCues();
            var active = cues.items.Single(c => !c.cast && c.from <= cues.seconds && c.until > cues.seconds);
            Assert.That(active.instruction, Does.Contain(marked.Contains(role) ? "你有点名" : "四人分摊"));
            Assert.That(cues.items.Where(c => c.from > cues.seconds).All(c => c.instruction == null), Is.True);
            World.Teaching.Enabled = true;
            foreach (bool first in new[] { true, false })
            {
                if (!first) World.Events.Advance(7.2f);
                var wave = first ? state.FirstSlashMarked : state.SecondSlashMarked;
                int index = wave.ToList().IndexOf(role);
                var frame = World.Teaching.Read()!;
                Assert.That(frame.title, Does.Contain(first ? "第一轮" : "第二轮"));
                Assert.That(frame.instruction, Does.Contain(index >= 0 ? "你有点名" : "四人分摊"));
                Assert.That(frame.hasPoint, Is.True);
                Vector2 expected;
                if (index >= 0)
                {
                    float[] fan = first ? [290, 340, 20, 70] : [110, 160, 200, 250];
                    float angle = fan[index] * MathF.PI / 180;
                    expected = new Vector2(MathF.Sin(angle), -MathF.Cos(angle)) * 8;
                }
                else
                {
                    // The cone group keeps the left-to-right order of its own laser wave.
                    var otherWave = first ? state.SecondSlashMarked : state.FirstSlashMarked;
                    int lane = otherWave.ToList().IndexOf(role);
                    Assert.That(lane, Is.InRange(0, 3));
                    float[] offsets = first ? [1.5f, .5f, -.5f, -1.5f] : [-1.5f, -.5f, .5f, 1.5f];
                    expected = new Vector2(offsets[lane], first ? 6 : -6);
                }
                Assert.That(Vector2.Distance(new(frame.x, frame.z), expected), Is.LessThan(.001f));
            }
            combinations++;
        }
        Assert.That(combinations, Is.EqualTo(70));
    }

    [Test] public void ManualEdenPointRespectsSeatFilterScopeAndRestart()
    {
        Seat(PartyRole.MeleeDpsB);
        World.Teaching.Enabled = true;
        var scope = World.Events.CreateScope();
        var movement = new FruPositioning(World);
        var player = World.Party.Player!;
        Assert.That(World.Party.IsBotDriven(player), Is.False);
        var previous = player.Position;
        scope.Run(() => {
            World.Teaching.Explain(0, 4f, "测试机制", "两种分工", role => role.ToString());
            movement.Move(_ => new Vector3(-6, 0, 3));
            movement.Move(_ => new Vector3(2, 0, 8), role => role.IsTank());
        });
        Assert.That(World.Teaching.Read()!.x, Is.EqualTo(-6));
        Assert.That(player.Position, Is.EqualTo(previous));
        Assert.That(player.MoveDestination, Is.Null);
        scope.Dispose();
        Assert.That(World.Teaching.Read(), Is.Null);
        movement.Move(_ => new Vector3(1, 0, 0));
        World.Reseed(321);
        Assert.That(World.Teaching.Read(), Is.Null);
    }

    [Test] public void DiamondDustMatchesRolledGroupAndKick([Values] bool supports, [Values] bool axe, [Values] PartyRole role)
    {
        Seat(role);
        World.Teaching.Enabled = true;
        var state = new FruP2DiamondDustState(new Rng(32), new() { SupportsMarked = supports, Axe = axe });
        new FruP2DiamondDustAi().Run(state, World);
        World.Events.Tick(15.35f);
        var frame = World.Teaching.Read()!;
        bool marked = state.Marked(role);
        Assert.That(frame.instruction, Does.Contain(marked ? "有冰石" : "无冰石"));
        Assert.That(frame.instruction, Does.Contain(axe ? "远离" : "靠近"));
        Assert.That(frame.hasPoint, Is.True);
        Assert.That(new Vector2(frame.x, frame.z).Length(), Is.EqualTo((axe ? 16 : 0) + (marked ? 3 : 1)).Within(.002f));
    }
}
