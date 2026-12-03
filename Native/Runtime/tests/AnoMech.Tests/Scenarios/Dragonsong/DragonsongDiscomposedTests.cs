using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongDiscomposedTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DragonsongP2UltimateEndScenario Scenario = new();
        internal readonly DragonsongRun Run;
        internal float? ReleasedAt;

        internal Fixture(bool numbers = true, bool independent = false)
        {
            Fake.BattleCharas.Player.Mana = Fake.BattleCharas.Player.MaxMana = 10000;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = numbers });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Run = new DragonsongRun([Scenario, new DragonsongP3DiveFromGraceScenario()]);
            Game.ZoneIn(Run.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(independent ? Scenario : Run, new LocalPartyProvider(), null, 0, 2026));
            Frame();
        }

        internal void Frame()
        {
            Fake.Frame(.05f, Game.Tick);
            if (ReleasedAt == null && Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.UltimateEndAoe)) ReleasedAt = Game.Events.Elapsed;
        }
        internal void Until(float time) { for (var i = 0; i < 20000 && Game.Events.Elapsed + .001f < time && !Game.Paused; i++) Frame(); }
        internal SimEnemy Boss => Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.KingThordan);
        internal SimEnemy Caster
        {
            get
            {
                var source = Fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == ActionId.UltimateEndAoe).Source;
                return Game.World.Children.OfType<SimEnemy>().Single(e => e.Proxy?.EntityId == source);
            }
        }
        public void Dispose() => Game.Dispose();
    }

    [Test]
    public void DiscomposedComesAfterTheActualUltimateEndReleaseAndConfirmsNativeStatus()
    {
        using var f = new Fixture();
        f.Until(17);
        Assert.That(f.ReleasedAt, Is.Not.Null);
        var target = f.Boss;
        f.Until(f.ReleasedAt!.Value + 3.45f);
        Assert.That(target.HasStatus(2733), Is.False);
        f.Until(f.ReleasedAt.Value + 3.65f);
        Assert.That(target.HasStatus(2733), Is.True);
        var native = ((ICombatStatusReadback)target.Proxy!).ReadCombatStatuses()!.Single(s => s.StatusId == 2733);
        Assert.That(native.RemainingTime, Is.Zero);
        Assert.That(DragonsongFight.Of(f.Game.World)!.EncounterTargetEffects(target), Has.Count.EqualTo(1));
    }

    [TestCase("cancel")]
    [TestCase("caster-death")]
    [TestCase("caster-revive")]
    [TestCase("target-death")]
    [TestCase("target-revive")]
    [TestCase("context")]
    [TestCase("end")]
    public void RetiredUltimateEndCannotGrantDiscomposed(string retirement)
    {
        using var f = new Fixture(); f.Until(17);
        var target = f.Boss;
        if (retirement == "cancel") f.Caster.Casting.Cancel(CastCancelReason.Silent);
        else if (retirement.StartsWith("caster")) { var caster = f.Caster; caster.Defeat(); if (retirement.EndsWith("revive")) caster.ClearRunState(); }
        else if (retirement.StartsWith("target")) { target.Defeat(); if (retirement.EndsWith("revive")) target.ClearRunState(); }
        else if (retirement == "context") f.Game.World.SetDamageContext("replacement");
        else f.Scenario.OnRunEnd(f.Game.World);
        f.Until(21);
        Assert.That(target.HasStatus(2733), Is.False);
    }

    [Test]
    public void ZeroNativeReleaseReceiptCannotAuthorizeDiscomposed()
    {
        using var f = new Fixture(); f.Until(2);
        foreach (var actor in f.Game.World.Children.OfType<SimEnemy>())
            f.Fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ActionEffectReceipt = (effect, sequence) => effect.ActionId == ActionId.UltimateEndAoe ? 0 : sequence;
        f.Until(21);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.UltimateEndAoe), Is.True);
        Assert.That(f.Boss.HasStatus(2733), Is.False);
    }

    [Test]
    public void APartyKillBeforeTheGrantRetiresTheOldTargetAndCallback()
    {
        using var f = new Fixture(); f.Until(17); var target = f.Boss;
        Assert.That(target.ApplyDamage(target.Health, 75, source: f.Game.Player), Is.GreaterThan(0));
        f.Until(25);
        Assert.That(target.HasStatus(2733), Is.False);
        Assert.That(f.Run.Phase, Is.SameAs(DragonsongZone.Nidhogg));
    }

    [Test]
    public void ResetAndRestartCannotTransferAPendingGrantToTheNextRun()
    {
        using var f = new Fixture(); f.Until(17); var old = f.Boss;
        f.Game.Reset(); f.Frame();
        f.Game.StartScenario(new(f.Run, new LocalPartyProvider(), null, 0, 2027));
        for (var i = 0; i < 100; i++) f.Frame();
        Assert.That(old.IsActive, Is.False);
        Assert.That(f.Boss, Is.Not.SameAs(old));
        Assert.That(f.Boss.HasStatus(2733), Is.False);
    }

    [TestCase(false, false)]
    [TestCase(true, true)]
    public void UnselectedPracticeRetainsItsExistingStatusBehavior(bool numbers, bool independent)
    {
        using var f = new Fixture(numbers, independent); f.Until(21);
        Assert.That(f.Boss.HasStatus(2733), Is.False);
    }
}
