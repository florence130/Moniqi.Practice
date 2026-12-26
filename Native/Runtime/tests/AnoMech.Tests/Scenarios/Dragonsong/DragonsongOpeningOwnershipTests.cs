using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;

namespace AnoMech.Tests;

public sealed class DragonsongOpeningOwnershipTests
{
    [Test]
    public void SoloCountdownProtectsTheOpeningFromTheFirstFrame(
        [Values] bool checkpoint, [Values] bool assisted, [Values(5, 15, 30)] int seconds)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 34;
        fake.BattleCharas.Player.Level = 90;
        using var game = new Game { ManualPulls = true };
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Game), game);
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = assisted;
            var later = new DragonsongP2StrengthOfTheWardScenario();
            DragonsongRun run = checkpoint ? new DragonsongThordanCheckpoint() :
                new DragonsongRun([new DragonsongP1KnightsScenario(), later]);
            run.EnableOpeningCountdown();
            var party = new LocalPartyProvider { FixedDpsParty = true, RoleOverride = PartyRole.MeleeDpsA };
            game.RunStarting += (p, local) =>
            {
                var preparation = ClientCombatRuntime.ConfigureDragonsongEntry(game.World, p.Scenario, local, assisted);
                if (!assisted) return;
                // Model a shield that has not reached all eight members yet.
                if (preparation is DragonsongP1KnightsScenario knights)
                    knights.ConfigurePreparation(_ => false, prepareFormation: true, precast: true);
                if (preparation is DragonsongP2StrengthOfTheWardScenario thordan)
                    thordan.PrepareFreshParty = _ => false;
            };
            var starts = new List<float>();
            game.World.Announced += message => { if (message == "开战！") starts.Add(game.Events.Elapsed); };
            void Frame() => fake.Frame(.05f, game.Tick);
            game.ZoneIn(run.Phase.Zone, SessionMode.Local);
            Frame();
            game.SelectPractice(() => new(run, party, 0, 0, 105892), error => Assert.That(error, Is.Null));
            Frame();
            Frame();
            var bosses = game.World.Children.OfType<SimEnemy>().Where(e => e.IsOpeningTarget && e.Targetable).ToArray();
            Assert.That(bosses, Has.Length.EqualTo(checkpoint ? 1 : 2));
            Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null), seconds), Is.True);
            var fight = DragonsongFight.Of(game.World)!;
            Assert.That(game.World.Party.IsBotDriven(game.Player!), Is.EqualTo(assisted));
            Assert.That(game.LastRun!.OpeningCountdownDue, Is.EqualTo(seconds));
            Assert.That(fight.OpeningPrecast, Is.True);
            Assert.That(fight.P1Preparing || fight.P2Preparing, Is.False);
            var tank = game.World.Party.Get(PartyRole.MainTank)!;
            var caster = game.World.Party.Get(PartyRole.CasterDps)!;
            for (int i = 0; i < seconds * 20 + 5; ++i)
            {
                if (game.Events.Elapsed < seconds)
                {
                    foreach (var boss in bosses)
                    {
                        Assert.That(DragonsongFight.QuoteOutgoingDamage(game.World, tank, boss, CombatDamageCategory.AutoAttack, 7).State,
                            Is.EqualTo(CombatDamageAdmissionState.Denied), $"Auto-attack at {game.Events.Elapsed:F3}s");
                        Assert.That(DragonsongFight.QuoteOutgoingDamage(game.World, caster, boss, CombatDamageCategory.Direct, 152).State,
                            Is.EqualTo(CombatDamageAdmissionState.Denied));
                        Assert.That(boss.Health, Is.EqualTo(boss.MaxHealth));
                    }
                }
                Frame();
            }
            Assert.That(starts, Has.Count.EqualTo(1));
            Assert.That(starts[0], Is.InRange(seconds - .001f, seconds + .11f));
            Assert.That(fight.OpeningPrecast || fight.P1Preparing || fight.P2Preparing, Is.False);
            Assert.That(DragonsongFight.QuoteOutgoingDamage(game.World, tank, bosses[0], CombatDamageCategory.AutoAttack, 7).State,
                Is.EqualTo(CombatDamageAdmissionState.Allowed));
            if (checkpoint) Assert.That(fight.SoilReserved(game.World), Is.EqualTo(assisted));
            else Assert.That(later.UsePrecast, Is.EqualTo(assisted));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [Test]
    public void ScriptedCheckpointKeepsItsPreparation()
    {
        FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        var run = new DragonsongThordanCheckpoint();
        run.EnableOpeningCountdown();
        Assert.That(ClientCombatRuntime.ConfigureDragonsongEntry(game.World, run, true, true), Is.SameAs(run.Opening));
        Assert.That(((DragonsongP2StrengthOfTheWardScenario)run.Opening).UsePrecast, Is.True);
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void D2OpeningKeepsFormationAndWaitsForPreparationAcrossFirstCombatTick(bool checkpoint, bool assisted)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 41;
        using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Game), game);
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = assisted;
            DragonsongRun run = checkpoint ? new DragonsongThordanCheckpoint() : new DragonsongRun();
            var ready = false;
            game.RunStarting += (_, _) =>
            {
                if (!assisted) return;
                if (run.Opening is DragonsongP1KnightsScenario knights)
                    knights.ConfigurePreparation(_ => ready, prepareFormation: true);
                else if (run.Opening is DragonsongP2StrengthOfTheWardScenario thordan)
                {
                    thordan.UsePrecast = true;
                    thordan.PrepareFreshParty = _ => ready;
                }
            };
            game.ZoneIn(run.Phase.Zone, SessionMode.Local);
            game.StartScenario(new(run, new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsB }, 0, 0, 19085704));
            void Frames(int count) { for (var i = 0; i < count; i++) fake.Frame(.05f, game.Tick); }
            Frames(2);
            var fight = DragonsongFight.Of(game.World)!;
            fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
            Frames(80);
            Assert.That(game.World.Party.AllMembers().OfType<SimPartyNpc>().Select(bot => (int)bot.ClassJob),
                Is.EquivalentTo(new[] { 21, 19, 24, 28, 22, 23, 25 }));
            bool BossPresent() => game.World.Children.OfType<SimEnemy>().Any(e => e.Targetable && e.SpawnConfig.IsHostile);
            if (assisted)
            {
                Assert.That(BossPresent(), Is.False);
                var staged = game.World.Children.OfType<SimEnemy>().Where(e => e.SpawnConfig.IsHostile).ToArray();
                Assert.That(staged, Has.Length.EqualTo(checkpoint ? 1 : 2));
                Assert.That(staged.All(e => e.SpawnConfig.Visibility == SpawnVisibility.Visible && !e.SpawnConfig.Engaged), Is.True);
                if (!checkpoint)
                {
                    Assert.That(fight.WaitingForOpeningFormation, Is.False);
                    Assert.That(Vector3.Distance(game.World.Party.Get(PartyRole.ShieldHealer)!.Position, new(0, 0, 2.5f)), Is.LessThan(.11f));
                }
                ready = true;
                Frames(3);
                foreach (var boss in staged)
                {
                    Assert.That(boss.Targetable, Is.True);
                    Assert.That(game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == boss.BNpcBaseId), Is.SameAs(boss));
                }
                if (checkpoint)
                {
                    Assert.That(fight.P2Preparing, Is.False);
                    Assert.That(fight.OpeningPrecast, Is.True);
                    var caster = game.World.Party.Get(PartyRole.CasterDps)!;
                    fight.OpeningCastStarted(game.World, caster, DragonsongFight.OpeningSpell(25), 3f);
                    Frames(63);
                    Assert.That(((DragonsongP2StrengthOfTheWardScenario)run.Opening).PulledAt, Is.Not.Null);
                }
            }
            Assert.That(BossPresent(), Is.True);
            Assert.That(game.Paused, Is.False);
        }
        finally { DebugBotControl.Enabled = previous; }
    }
}
