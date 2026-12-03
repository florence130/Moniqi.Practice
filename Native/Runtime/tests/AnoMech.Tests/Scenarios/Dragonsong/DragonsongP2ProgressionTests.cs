using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP2ProgressionTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongRun Run;
        internal readonly List<bool> Finished = [];

        internal Fixture(bool full = false, bool numbers = true, bool precast = false)
        {
            Fake.BattleCharas.Player.Mana = Fake.BattleCharas.Player.MaxMana = 10000;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numbers });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            Run = full ? new DragonsongRun(ScenarioCatalog.Create().Scenarios
                .Where(s => s.Phase.Zone == DragonsongZone.Instance)
                .SkipWhile(s => s.Phase != DragonsongZone.Thordan).ToArray())
                : new DragonsongRun([new DragonsongP2UltimateEndScenario(), new DragonsongP3DiveFromGraceScenario()]);
            Game.RunFinished += Finished.Add;
            Game.ZoneIn(Run.Phase.Zone, SessionMode.Local);
            if (precast) Run.ConfigureOpeningPrecasts(true);
            Game.StartScenario(new(Run, new LocalPartyProvider(), precast ? 0 : null, 0, 2026));
            Frame();
        }

        internal void Frame() => Fake.Frame(.05f, Game.Tick);
        internal void Until(float time)
        {
            for (var i = 0; i < 20000 && Game.Events.Elapsed + .001f < time && !Game.Paused; i++) Frame();
        }
        internal SimEnemy Boss => Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.KingThordan);
        internal uint Kill() => Boss.ApplyDamage(Boss.Health, 7, source: Game.Player);
        public void Dispose() => Game.Dispose();
    }

    [Test]
    public void DragonsongP2OpeningStagesTanksAndMeleeBeforeTheCasterReleasesThePull()
    {
        using var f = new Fixture(full: true, precast: true);
        var world = f.Game.World;
        var fight = DragonsongFight.Of(world)!;
        fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
        var roles = new[] { PartyRole.MainTank, PartyRole.OffTank, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB };
        foreach (var member in world.Party.AllMembers()) member.SetPosition(new System.Numerics.Vector3(0,0,18));
        f.Until(1);
        Assert.That(fight.OpeningPrecast, Is.True);
        var bots = roles.Select(world.Party.Get).OfType<SimPartyNpc>().ToArray();
        Assert.That(bots.Length, Is.GreaterThanOrEqualTo(3));
        Assert.That(bots.All(bot => bot.Position.Z < 18f || bot.MoveDestination.HasValue), Is.True);
        Assert.That(world.Party.Get(PartyRole.CasterDps)!.MoveDestination, Is.Null);
        Assert.That(f.Boss.Health, Is.EqualTo(f.Boss.MaxHealth));
    }

    [TestCase(2f)]
    [TestCase(28f)]
    public void ActualDamageEndsThePhaseAtItsKillTimeAndCancelsTheRemainingMechanics(float killAt)
    {
        using var f = new Fixture();
        f.Until(killAt);
        var boss = f.Boss;
        var life = boss.LifeRevision;
        Assert.That(boss.HealthFloor, Is.Zero);
        Assert.That(f.Kill(), Is.GreaterThan(0));
        f.Frame();
        var retiredAt = f.Game.Events.Elapsed;
        var oldReleases = f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId is ActionId.UltimateEndAoe or ActionId.BroadSwingAoe);
        Assert.That(boss.LifeRevision, Is.EqualTo(life + 1));
        Assert.That(f.Run.CanComplete, Is.False);
        f.Until(retiredAt + 6.5f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Thordan));
        Assert.That(f.Finished, Is.Empty);
        f.Until(retiredAt + 7.2f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Nidhogg));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId is ActionId.UltimateEndAoe or ActionId.BroadSwingAoe), Is.EqualTo(oldReleases));
    }

    [Test]
    public void AnEarlyKillInTheActualFullRunSkipsUnstartedPhaseTwoBlocks()
    {
        using var f = new Fixture(full: true);
        f.Until(2);
        Assert.That(f.Kill(), Is.GreaterThan(0));
        f.Until(9.5f);
        Assert.That(f.Run.Current, Is.TypeOf<DragonsongP3DiveFromGraceScenario>());
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.UltimateEndAoe), Is.False);
        Assert.That(f.Game.Events.Elapsed, Is.GreaterThan(9));
    }

    [Test]
    public void ASlowKillGetsBothSwingsAndDoesNotLoseThordanAtTheOldDefeatTimestamp()
    {
        using var f = new Fixture();
        var boss = f.Boss;
        f.Until(40.5f);
        Assert.Multiple(() =>
        {
            Assert.That(boss.Dead, Is.False);
            Assert.That(boss.Health, Is.EqualTo(boss.MaxHealth));
            Assert.That(f.Run.BlockIndex, Is.Zero);
            Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId is ActionId.BroadSwingRightLeft or ActionId.BroadSwingLeftRight), Is.EqualTo(2));
            Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == ActionId.BroadSwingAoe), Is.EqualTo(6));
            Assert.That(f.Finished, Is.Empty);
        });
    }

    [Test]
    public void EnrageFailureComesFromTheActualReleaseAndCannotBecomeACleanQueueCompletion()
    {
        using var f = new Fixture();
        var failures = new List<(string Reason, bool Freeze)>();
        f.Game.World.Failed += (reason, freeze) => failures.Add((reason, freeze));
        f.Until(47);
        Assert.That(f.Game.Paused, Is.False);
        f.Game.GodMode = false;
        f.Until(50);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.AethericBurstP2), Is.True);
        Assert.That(failures.Any(failure => failure.Freeze && failure.Reason.Contains("Aetheric Burst")), Is.True);
        Assert.That(f.Game.Paused, Is.False);
        Assert.That(f.Finished, Is.Empty);
        f.Until(54);
        Assert.That(f.Game.Paused, Is.True);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Thordan));
        Assert.That(f.Finished, Is.Empty);
    }

    [Test]
    public void AKillDuringTheEnrageBarCancelsItsPendingRelease()
    {
        using var f = new Fixture();
        f.Until(44);
        Assert.That(f.Boss.Casting.ActionId, Is.EqualTo(ActionId.AethericBurstP2));
        Assert.That(f.Kill(), Is.GreaterThan(0));
        f.Until(52);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Nidhogg));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.AethericBurstP2), Is.False);
        Assert.That(f.Game.Paused, Is.False);
    }

    [Test]
    public void ScriptedDeathIsNotEvidenceOfAPartyKill()
    {
        using var f = new Fixture();
        f.Boss.Defeat();
        f.Until(12);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Thordan));
        Assert.That(f.Finished, Is.Empty);
        Assert.That(f.Run.CanComplete, Is.False);
    }

    [Test]
    public void DamageFromAnOldContextCannotEndTheCurrentPhase()
    {
        using var f = new Fixture();
        Assert.That(f.Kill(), Is.GreaterThan(0));
        f.Game.World.SetDamageContext("superseded receipt");
        f.Until(12);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Thordan));
        Assert.That(f.Finished, Is.Empty);
    }

    [Test]
    public void ResourceTimersPlayerIdentityManaAndStatusesSurviveTheKillAndHandoff()
    {
        using var f = new Fixture();
        var player = f.Game.Player!;
        var entity = player.EntityId;
        Assert.That(player.TrySpendMana(1234), Is.True);
        var mana = player.Proxy!.Mana;
        player.AddStatus(1211, 100);
        var timerAt = 0f;
        f.Game.Events.Add(8, () => timerAt = f.Game.Events.Elapsed);
        f.Game.Events.Add(100, () => { });
        f.Kill();
        f.Until(9);
        Assert.Multiple(() =>
        {
            Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Nidhogg));
            Assert.That(f.Game.Player, Is.SameAs(player));
            Assert.That(player.EntityId, Is.EqualTo(entity));
            Assert.That(player.Proxy!.Mana, Is.EqualTo(mana));
            Assert.That(player.HasStatus(1211), Is.True);
            Assert.That(timerAt, Is.InRange(8, 8.2f));
        });
    }

    [Test]
    public void ResetDuringTheInterludeRetiresAllDelayedLayoutAndPhaseWork()
    {
        using var f = new Fixture();
        f.Kill();
        f.Frame();
        f.Game.Reset();
        f.Frame();
        for (var i = 0; i < 200; i++) f.Frame();
        Assert.That(f.Game.Events.IsEmpty, Is.True);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>(), Is.Empty);
        Assert.That(f.Run.BlockIndex, Is.Zero);
    }

    [Test]
    public void PracticeWithoutRealNumbersKeepsItsIndependentTimedBlocks()
    {
        using var f = new Fixture(numbers: false);
        f.Until(43);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Nidhogg));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.AethericBurstP2), Is.False);
    }
}
