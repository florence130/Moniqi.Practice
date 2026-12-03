using AnoMech.Scenarios;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P4Eyes;
using AnoMech.Scenarios.Dragonsong.P45Rescue;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP4ProgressionTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongP4EyesScenario Eyes = new();
        internal readonly DragonsongRun Run;
        internal readonly List<bool> Finished = [];

        internal Fixture(bool numbers = true, bool useAi = false)
        {
            Run = new([Eyes, new DragonsongP45RescueScenario()]);
            Fake.BattleCharas.Player.Mana = Fake.BattleCharas.Player.MaxMana = 10000;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numbers });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.RunFinished += Finished.Add;
            Game.ZoneIn(Run.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(Run, new LocalPartyProvider(), useAi ? 0 : null, 0, 2026));
            Frame();
        }

        internal void Frame() => Fake.Frame(.05f, Game.Tick);
        internal void Until(float time)
        {
            for (var i = 0; i < 10000 && Game.Events.Elapsed + .001f < time && !Game.Paused; i++) Frame();
        }
        internal SimEnemy Eye(uint id) => Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == id);
        internal void Kill(uint id, SimCharacter? source) => Eye(id).ApplyDamage(Eye(id).Health, 7, source: source);
        public void Dispose() => Game.Dispose();
    }

    [TestCase(BNpcBaseId.LeftEye)] [TestCase(BNpcBaseId.RightEye)]
    public void RaidwideEyeFocusPutsTheEightSeatsInReachOfTheLowerHealthOriginal(uint focused)
    {
        var previousControl = DebugBotControl.Enabled;
        var previousSeats = PerRole.ForceSeats;
        try
        {
            DebugBotControl.Enabled = true;
            PerRole.ForceSeats = true;
            using var f = new Fixture(useAi: true);
            var fight = DragonsongFight.Of(f.Game.World)!;
            fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
            while (f.Game.Events.Elapsed < 4 && !f.Game.Paused)
            {
                foreach (var actor in f.Game.World.Children.OfType<SimCharacter>().Concat(f.Game.World.Party.AllMembers()))
                    if (actor.Proxy is { } proxy && f.Fake.BattleCharas.ActorAt(proxy.Slot) is { } native)
                    { native.HasDrawObject = true; native.IsModelReady = true; }
                f.Fake.Frame(.01f, f.Game.Tick);
            }
            Assert.That(f.Game.World.Party.ActiveMembers().Count(m => m.HasStatus(2748) && m.HasStatus(2749)), Is.EqualTo(8));
            f.Until(61.6f);
            var eye = f.Eye(focused);
            var other = f.Eye(focused == BNpcBaseId.LeftEye ? BNpcBaseId.RightEye : BNpcBaseId.LeftEye);
            eye.ApplyDamage(eye.Health - Math.Min(eye.Health, other.Health) / 2, 7, source: f.Game.Player);
            f.Until(69.5f);
            foreach (var slot in f.Game.World.Party.ActiveMembers())
            {
                Assert.That(DragonsongPartyCombat.Target(f.Game.World, slot), Is.SameAs(eye), ((ISimPartyMember)slot).Role.ToString());
                if (slot is SimPartyNpc) Assert.That(DragonsongPartyCombat.InMelee(slot, eye), Is.True, ((ISimPartyMember)slot).Role.ToString());
            }
            f.Kill(focused, f.Game.Player);
            f.Until(74f);
            foreach (var slot in f.Game.World.Party.ActiveMembers())
                Assert.That(DragonsongPartyCombat.Target(f.Game.World, slot), Is.SameAs(other), ((ISimPartyMember)slot).Role.ToString());
        }
        finally
        {
            DebugBotControl.Enabled = previousControl;
            PerRole.ForceSeats = previousSeats;
        }
    }

    [TestCase(BNpcBaseId.LeftEye)][TestCase(BNpcBaseId.RightEye)]
    public void BothOriginalEyesMustBeKilledAndTheRescueOpeningRetainsItsFourteenSecondOffset(uint first)
    {
        using var f = new Fixture();
        f.Until(5);
        var second = first == BNpcBaseId.LeftEye ? BNpcBaseId.RightEye : BNpcBaseId.LeftEye;
        Assert.That(f.Eye(first).HealthFloor, Is.Zero);
        Assert.That(f.Eye(second).HealthFloor, Is.Zero);
        f.Kill(first, f.Game.Player);
        f.Until(20);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Eyes));
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Defeated, Is.False);
        f.Kill(second, f.Game.Player);
        f.Frame();
        var killAt = DragonsongFight.Of(f.Game.World)!.Progression!.DefeatedAt;
        f.Until(killAt + 15.9f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Eyes));
        Assert.That(f.Finished, Is.Empty);
        f.Until(killAt + 16.2f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Rescue));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.PlanarPrison), Is.False);
        f.Until(killAt + 19.85f);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.PlanarPrison), Is.True);
    }

    [TestCase(BNpcBaseId.LeftEye)][TestCase(BNpcBaseId.RightEye)][TestCase(0u)]
    public void EveryLivingEyeCastsSteepAndSurvivingItDoesNotEndThePhase(uint killed)
    {
        using var f = new Fixture();
        f.Until(5);
        if (killed != 0) f.Kill(killed, f.Game.Player);
        f.Until(74);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Eyes));
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Failed, Is.False);
        foreach (var id in new[] { BNpcBaseId.LeftEye, BNpcBaseId.RightEye }.Where(id => id != killed))
        {
            var eye = f.Eye(id);
            Assert.That(eye.IsAlive(), Is.True);
            Assert.That(eye.Targetable, Is.True);
            Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Source == eye.EntityId && e.Effect.ActionId == ActionId.SteepInRage), Is.EqualTo(1));
            f.Kill(id, f.Game.Player);
        }
        f.Until(90.3f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Rescue));
    }

    [Test]
    public void ConfirmedRedMechanicFeedbackCanDeliverTheLastEyeKill()
    {
        using var f = new Fixture();
        f.Until(44.5f);
        f.Kill(BNpcBaseId.RightEye, f.Game.Player);
        var red = f.Eye(BNpcBaseId.LeftEye);
        red.ApplyDamage(red.Health - red.MaxHealth / 100, 7, source: f.Game.Player);
        f.Until(46.5f);
        Assert.That(red.Health, Is.Zero);
        var progression = DragonsongFight.Of(f.Game.World)!.Progression!;
        Assert.That(progression.Defeated, Is.True);
        Assert.That(f.Eyes.Resources!.Receipts.Any(r => r.ActionId == ActionId.MirageDiveAoe && r.Applied > 0 && r.State == "clamped"), Is.True);
        f.Until(progression.DefeatedAt + 16.2f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Rescue));
    }

    [TestCase("script")][TestCase("unattributed")][TestCase("helper")][TestCase("clone")][TestCase("old-context")]
    public void AnUnownedOrUnattributedEyeDeathCannotCompleteThePair(string kind)
    {
        using var f = new Fixture();
        f.Until(5);
        f.Kill(BNpcBaseId.RightEye, f.Game.Player);
        f.Frame();
        if (kind == "script") f.Eye(BNpcBaseId.LeftEye).Defeat();
        else if (kind == "unattributed") f.Kill(BNpcBaseId.LeftEye, null);
        else if (kind == "helper")
        {
            var helper = f.Game.World.SpawnEnemy(new(BNpcBaseId.NidhoggDrake))!;
            f.Frame();
            f.Eye(BNpcBaseId.LeftEye).ApplyDamage(uint.MaxValue, ActionId.MirageDiveAoe, source: helper, executionId: Guid.NewGuid());
        }
        else if (kind == "old-context")
        {
            f.Kill(BNpcBaseId.LeftEye, f.Game.Player);
            f.Game.World.SetDamageContext("superseded eye feedback");
        }
        else
        {
            var clone = f.Game.World.SpawnEnemy(new(BNpcBaseId.LeftEye, Targetable: true))!;
            f.Frame();
            clone.ApplyDamage(uint.MaxValue, 7, source: f.Game.Player);
        }
        f.Until(24);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Eyes));
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Defeated, Is.False);
        Assert.That(f.Finished, Is.Empty);
    }

    [Test]
    public void TheEyeJoinPreservesPartyResourcesAndIndependentWorkButResetCancelsIt()
    {
        using var f = new Fixture();
        f.Until(5);
        var player = f.Game.Player!;
        player.AddStatus(1211, 100);
        Assert.That(player.TrySpendMana(1234), Is.True);
        var mana = player.Proxy!.Mana;
        var independent = false;
        f.Game.Events.Add(8, () => independent = true);
        f.Kill(BNpcBaseId.LeftEye, player);
        f.Kill(BNpcBaseId.RightEye, player);
        f.Until(21.3f);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Rescue));
        Assert.That(f.Game.Player, Is.SameAs(player));
        Assert.That(player.Proxy!.Mana, Is.EqualTo(mana));
        Assert.That(player.HasStatus(1211), Is.True);
        Assert.That(independent, Is.True);
        f.Game.Reset();
        f.Until(40);
        Assert.That(f.Game.Events.IsEmpty, Is.True);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>(), Is.Empty);
    }

    [Test]
    public void ResetDuringTheEyeJoinCannotSpawnTheRescueLater()
    {
        using var f = new Fixture();
        f.Until(5);
        f.Kill(BNpcBaseId.LeftEye, f.Game.Player);
        f.Kill(BNpcBaseId.RightEye, f.Game.Player);
        f.Frame();
        f.Game.Reset();
        for (var i = 0; i < 400; i++) f.Frame();
        Assert.That(f.Game.Events.IsEmpty, Is.True);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>(), Is.Empty);
    }

    [Test]
    public void AnEarlierEyeKillCannotAuthorizeAReplacementLife()
    {
        using var f = new Fixture();
        f.Until(5);
        var red = f.Eye(BNpcBaseId.LeftEye);
        f.Kill(BNpcBaseId.LeftEye, f.Game.Player);
        f.Frame();
        red.ClearRunState();
        Assert.That(red.IsAlive(), Is.True);
        f.Kill(BNpcBaseId.RightEye, f.Game.Player);
        f.Frame();
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Defeated, Is.False);
        f.Kill(BNpcBaseId.LeftEye, f.Game.Player);
        f.Until(24);
        Assert.That(DragonsongFight.Of(f.Game.World)!.Progression!.Defeated, Is.False);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Eyes));
    }

    [Test]
    public void NonNumericalEyePracticeKeepsItsExistingTimedScore()
    {
        using var f = new Fixture(numbers: false);
        f.Until(76);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Rescue));
    }
}
