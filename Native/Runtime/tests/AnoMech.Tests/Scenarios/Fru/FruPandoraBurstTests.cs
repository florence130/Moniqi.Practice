using System.Collections.Generic;
using System.Linq;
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

public sealed class FruPandoraBurstTests
{
    private sealed class Arena : IScenario, IFruPartyCombatEncounter
    {
        public string Name => "Joint kill margin";
        public IPhase Phase => FruZone.P4;
        public bool CanComplete => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public EdenPhase CombatPhase { get; set; } = EdenPhase.Both;
        public IReadOnlyList<SimEnemy> DamageTargets { get; private set; } = [];

        public void Run(SimWorld world, int? selectedAi)
        {
            world.SetDamageContext("joint-burst-test");
            SimEnemy Spawn(EdenActor actor, uint name) => world.SpawnEnemy(new((uint)actor, NameId: name,
                Level: 100, Targetable: true, MaxHealth: FruEncounterRules.Maximum(actor)))!;
            DamageTargets = [Spawn(EdenActor.JointUsurper, FruConstants.BNpcNameId.Usurper), Spawn(EdenActor.JointOracle, FruConstants.BNpcNameId.Oracle)];
        }

        public bool CanApplyPartyDamage(SimWorld world, SimCharacter source, SimEnemy target, uint actionId, DamageEventContext context) =>
            context == world.DamageContext && DamageTargets.Contains(target) && world.Party.AllMembers().Contains(source);
    }

    [Test]
    public void SharedReservationRechecksBothHealthBarsTimeAndLivePhase()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var arena = new Arena();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new(arena, FruRecordedParty.Create(23), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var party = FruPartyCombat.Of(game)!;
        var first = arena.DamageTargets[0];
        var second = arena.DamageTargets[1];
        game.Events.Advance(154.7f);
        first.ApplyDamage(first.Health - 2_053_057u, 25859);
        Assert.That(party.ReserveForPandora, Is.False);
        second.ApplyDamage(second.Health - 1_980_125u, 25859);
        Assert.That(party.ReserveForPandora, Is.True);
        game.Events.Advance(3f);
        Assert.That(party.ReserveForPandora, Is.False);
        first.ApplyDamage(500_000, 25859);
        second.ApplyDamage(500_000, 25859);
        Assert.That(party.ReserveForPandora, Is.True);
        arena.CombatPhase = EdenPhase.Pandora;
        Assert.That(party.ReserveForPandora, Is.False);
    }

    // Pull 2411 at Presence, Raging Strikes, Battle Voice, Radiant Finale and Barrage.
    [TestCase(154.766f, 2053057, 1980125)]
    [TestCase(156.965f, 1727973, 1649406)]
    [TestCase(157.683f, 1725910, 1547214)]
    [TestCase(158.698f, 1605524, 1525182)]
    [TestCase(160.156f, 1317692, 1337340)]
    public void ClosingWeavesHaveMarginOnEitherTargetOrder(float elapsed, int first, int second)
    {
        Assert.That(FruPartyCombat.JointKillMargin(elapsed, (uint)first, (uint)second), Is.True);
        Assert.That(FruPartyCombat.JointKillMargin(elapsed, (uint)second, (uint)first), Is.True);
    }

    [TestCase(139f, 100000, 100000)]
    [TestCase(155f, 2300000, 500000)]
    [TestCase(155f, 2100000, 2100000)]
    [TestCase(170f, 420000, 100000)]
    [TestCase(174f, 1, 1)]
    public void UnsafeTotalOrSlowerOriginalReleasesBurst(float elapsed, int first, int second) =>
        Assert.That(FruPartyCombat.JointKillMargin(elapsed, (uint)first, (uint)second), Is.False);

    [TestCase(101, true)]
    [TestCase(118, true)]
    [TestCase(25785, true)]
    [TestCase(107, true)]
    [TestCase(3559, false)]
    [TestCase(3560, false)]
    [TestCase(16495, false)]
    [TestCase(7407, false)]
    [TestCase(7405, false)]
    [TestCase(36977, false)]
    public void OnlyReserveBardBurstStarters(int id, bool held) =>
        Assert.That(FruPartyCombat.PandoraBardBurst((uint)id), Is.EqualTo(held));

    [Test]
    public void BardAndPresenceHaveThreeChainWindowsWithRealTwoMinuteRecasts()
    {
        var windows = FruPartyCombat.PandoraChainWindows();
        Assert.That(windows, Is.EqualTo(new[] { 5.302f, 126.503f, 247.195f }).Within(.001f));
        float ready = 0;
        foreach (float chain in windows)
        {
            Assert.That(FruPartyCombat.PandoraWeaveOpen(windows, chain - 4), Is.False);
            var start = chain - 2.5f;
            Assert.That(start, Is.GreaterThanOrEqualTo(ready));
            Assert.That(FruPartyCombat.PandoraWeaveOpen(windows, start), Is.True);
            Assert.That(FruPartyCombat.PandoraWeaveOpen(windows, chain + 3), Is.True);
            ready = start + 120;
        }
        Assert.That(ready - 120 + 20, Is.LessThan(272.75f));
    }

    [TestCase(31.3f)]
    [TestCase(33.57f)]
    [TestCase(151.5f)]
    [TestCase(254.9f)]
    public void LateCooldownDoesNotWaitForTheFollowingChain(float elapsed) =>
        Assert.That(FruPartyCombat.PandoraWeaveOpen(FruPartyCombat.PandoraChainWindows(), elapsed), Is.True);
}
