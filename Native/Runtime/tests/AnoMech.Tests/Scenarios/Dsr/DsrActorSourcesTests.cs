using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrActorSourcesTests
{
    [TestCase(0x3139u, 3634u)] [TestCase(0x313Au, 3639u)] [TestCase(0x313Bu, 3642u)]
    [TestCase(0x313Cu, 3632u)] [TestCase(0x313Du, 3458u)]
    [TestCase(0x3141u, 11317u)] [TestCase(0x3142u, 11318u)]
    [TestCase(0x333Du, 1455u)] [TestCase(0x2E22u, 11320u)]
    [TestCase(0x3143u, 3632u)] [TestCase(0x3144u, 3458u)]
    [TestCase(0x3145u, 4954u)] [TestCase(0x3148u, 11319u)] [TestCase(0x3660u, 4386u)]
    public void PrincipalActorsUseTheirExactNamedLink(uint oid, uint nameId)
        => Assert.That(DsrActorSources.NameId(oid), Is.EqualTo(nameId));

    [TestCase(0u)] [TestCase(0xFFFFFFFFu)] [TestCase(0x233Cu)]
    [TestCase(0x34FBu)] [TestCase(0x3502u)] [TestCase(0x1EA1A1u)]
    public void UnknownAmbiguousEmptyAndEventObjectNamesStayUnassigned(uint oid)
        => Assert.That(DsrActorSources.NameId(oid), Is.Zero);

    [TestCase(DsrStart.P1Knights, 0x3139u, 3634u)]
    [TestCase(DsrStart.P4Eyes, 0x3141u, 11317u)]
    [TestCase(DsrStart.P7DragonKing, 0x3148u, 11319u)]
    public void NativeActorSpawnConfigurationCarriesTheNameId(DsrStart start, uint oid, uint nameId)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 28;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local);
        fake.Frame(1f / 60, game.Tick);
        game.StartScenario(new(new DsrScenario(start), new LocalPartyProvider(), null, 0, 19));
        fake.Frame(1f / 60, game.Tick);
        if(start==DsrStart.P7DragonKing)
        {
            Assert.That(game.World.Children.OfType<SimEnemy>().Any(enemy=>enemy.BNpcBaseId==oid),Is.False);
            for(var frame=0;frame<3200&&((DsrScenario)game.ActiveScenario!).Encounter.Time<52.2f;frame++)fake.Frame(1f/60,game.Tick);
        }
        var actor = game.World.Children.OfType<SimEnemy>().Single(enemy => enemy.BNpcBaseId == oid);
        Assert.That(actor.SpawnConfig.NameId, Is.EqualTo(nameId));
        Assert.That(actor.DisplayName, Is.Not.EqualTo($"BNpc {oid:X}"));
    }
}
