using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruUsurperBurstTests
{
    private sealed class Arena : IScenario, IFruPartyCombatEncounter
    {
        public string Name => "Absolute Zero resource reservation";
        public IPhase Phase => FruZone.P2;
        public bool CanComplete => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public EdenPhase CombatPhase { get; set; } = EdenPhase.Usurper;
        public SimEnemy Boss = null!;
        public bool Hidden;
        public IReadOnlyList<SimEnemy> DamageTargets => Hidden ? [] : [Boss];
        public void Run(SimWorld world, int? selectedAi)
        {
            world.SetDamageContext("usurper-burst-test");
            Boss = world.SpawnEnemy(new((uint)EdenActor.Usurper, NameId: 9707, Level: 100, Targetable: true,
                MaxHealth: FruEncounterRules.Maximum(EdenActor.Usurper)))!;
        }
        public bool CanApplyPartyDamage(SimWorld world, SimCharacter source, SimEnemy target, uint actionId, DamageEventContext context) =>
            !Hidden && context == world.DamageContext && ReferenceEquals(target, Boss) && world.Party.AllMembers().Contains(source);
    }

    [Test]
    public void OneHpCrossingWithoutCastHoldsThroughDisappearanceAndReleasesAtIceEntry()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var arena = new Arena();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(arena, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var party = FruPartyCombat.Of(game)!;
        var boss = arena.Boss;
        uint lastPassingHp = (boss.MaxHealth - 1) / 5;
        boss.ApplyDamage(boss.Health - lastPassingHp - 1, 25859);
        Assert.That(party.HoldUsurperBurst, Is.False);
        boss.ApplyDamage(1, 25859);
        Assert.That(party.HoldUsurperBurst, Is.True);
        Assert.That(party.KeepUsurperAssignment(new(0, PartyRole.MainTank, 0, 0, 0, 1234)), Is.False);
        arena.Hidden = true;
        Assert.That(party.HoldUsurperBurst, Is.True);
        arena.CombatPhase = EdenPhase.Ice;
        Assert.That(party.HoldUsurperBurst, Is.False);
    }

    [TestCase(7533, true)]
    [TestCase(7535, true)]
    [TestCase(7549, true)]
    [TestCase(7560, true)]
    [TestCase(4241, true)]
    [TestCase(16012, true)]
    [TestCase(16471, true)]
    [TestCase(16531, true)]
    [TestCase(37010, true)]
    [TestCase(37013, true)]
    [TestCase(4243, false)]
    [TestCase(136, false)]
    [TestCase(16472, false)]
    [TestCase(25755, false)]
    [TestCase(15998, false)]
    [TestCase(16011, false)]
    [TestCase(24394, false)]
    [TestCase(7520, false)]
    public void RecordedSupportIncludesEnemyDebuffsButExcludesSelfBuffsAndDamageLb(int action, bool keep) =>
        Assert.That(FruPartyCombat.UsurperSupport((uint)action), Is.EqualTo(keep));

    [TestCase("HARD_SLASH", null, true)]
    [TestCase("GLARE_III", null, true)]
    [TestCase("JOLT_III", null, true)]
    [TestCase("BURST_SHOT", null, true)]
    [TestCase("TRUE_THRUST", "RAIDEN_THRUST", true)]
    [TestCase("CASCADE", "SABER_DANCE", false)]
    [TestCase("JOLT_III", "SCORCH", false)]
    [TestCase("XENOGLOSSY", null, false)]
    [TestCase("FELL_CLEAVE", null, false)]
    [TestCase("SUMMON_SOLAR_BAHAMUT", null, false)]
    public void ResolvedAttackMustBeAnOrdinaryGcd(string key, string? replacement, bool allowed)
    {
        var action = new CombatJobModelAction(key, 1, true, 0, 2.5f, 0, default, ResolvedKey: replacement);
        Assert.That(FruPartyCombat.UsurperBasic(action), Is.EqualTo(allowed));
        Assert.That(FruPartyCombat.UsurperBasic(action with { Kind = "ability" }), Is.False);
    }
}
