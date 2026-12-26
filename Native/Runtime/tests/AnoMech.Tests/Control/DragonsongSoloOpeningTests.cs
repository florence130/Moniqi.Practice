using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase(5)]
    [TestCase(15)]
    [TestCase(30)]
    public void ThordanSoloCountdownLetsFireIIIStartButKeepsFullHpUntilPull(int seconds)
    {
        var sqpack = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!Directory.Exists(sqpack)) Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK for the installed CN action sheet.");
        fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 34;
        fake.BattleCharas.Player.Level = 90;
        fake.BattleCharas.Player.MaxMana = fake.BattleCharas.Player.Mana = 10000;
        game = new Game { ManualPulls = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        InstallActionSheet(sqpack!);
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            var run = new DragonsongThordanCheckpoint();
            run.EnableOpeningCountdown();
            var party = new LocalPartyProvider { FixedDpsParty = true, RoleOverride = PartyRole.MeleeDpsA };
            game.RunStarting += (p, local) =>
            {
                if (ClientCombatRuntime.ConfigureDragonsongEntry(game.World, p.Scenario, local, true)
                    is DragonsongP2StrengthOfTheWardScenario opening) opening.PrepareFreshParty = _ => false;
            };
            void Frame() => fake.Frame(.05f, game.Tick);
            game.ZoneIn(run.Phase.Zone, SessionMode.Local);
            Frame();
            game.SelectPractice(() => new(run, party, 0, 0, 105892), error => Assert.That(error, Is.Null));
            Frame();
            Frame();
            Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null), seconds), Is.True);
            var fight = DragonsongFight.Of(game.World)!;
            fight.SourceOwnsActions = fight.SourceOwnsP1Support = true;
            var opening = (DragonsongP2StrengthOfTheWardScenario)run.Opening;
            boss = game.World.Children.OfType<SimEnemy>().Single(e => e.IsOpeningTarget);
            var fullHp = boss.MaxHealth;
            var jobs = game.World.Party.AllMembers().Select(m => (uint)m.Proxy!.ClassJob).ToArray();
            Assert.That(game.World.Party.Get(PartyRole.MeleeDpsA), Is.SameAs(game.Player));
            Assert.That(jobs, Is.EquivalentTo(new uint[] { 21, 19, 24, 28, 34, 22, 23, 25 }));
            owned = new(game.World, Guid.NewGuid(), () => 1, () => true, () => game.LastRun is { Ended: false, Paused: false })
            {
                JobSync = CombatJobSync.Level90Item605V1,
                DamageAdmissionPolicy = (src, tgt, action, category) =>
                    DragonsongFight.QuoteOutgoingDamage(game.World, src, tgt, category, action),
                EncounterTargetEffectPolicy = fight.EncounterTargetEffects
            };
            runtime = new(game);
            typeof(ClientCombatRuntime).GetField("owner", Private)!.SetValue(runtime, game.LastRun);
            typeof(ClientCombatRuntime).GetField("transport", Private)!.SetValue(runtime, owned);
            typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
            var route = new P1ScenarioResolver(runtime);
            combat = new(route, ordinaryDecisionBudget: 1);
            typeof(ClientCombatRuntime).GetField("dragonsongCombat", Private)!.SetValue(runtime, combat);
            foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
            {
                Assert.That(NpcCombatPresets.TryGet(bot.ClassJob, out var preset), Is.True);
                var native = fake.BattleCharas.ActorAt(bot.Proxy!.Slot)!;
                native.Mana = native.MaxMana = 10000;
                native.Health = native.MaxHealth = CombatConfiguredPartyAttributes.ComposeNpc(preset!, jobs).MaxHealth;
                Assert.That(typeof(ClientCombatRuntime).GetMethod("Model", Private)!.Invoke(runtime, [bot, preset]), Is.Not.Null);
            }
            var tick = typeof(ClientCombatRuntime).GetMethod("TickModels", Private)!;
            float? firstHit = null;
            for (int frame = 0; frame < (seconds + 2) * 20; ++frame)
            {
                Frame();
                tick.Invoke(runtime, [(double)game.Events.Elapsed]);
                combat.Update(game.World);
                if (boss.Health < fullHp) firstHit ??= game.Events.Elapsed;
                if (opening.PulledAt == null) Assert.That(boss.Health, Is.EqualTo(fullHp), $"HP at {game.Events.Elapsed:F3}s");
            }
            var casts = route.Admissions.Where(a => a.World < seconds && a.Job == 25 && a.Action == 152).ToArray();
            Assert.That(casts, Has.Length.EqualTo(1));
            Assert.That(casts[0].World + casts[0].Cast, Is.GreaterThanOrEqualTo(seconds));
            Assert.That(opening.PulledAt, Is.InRange((float)seconds, seconds + .11f));
            Assert.That(firstHit, Is.GreaterThanOrEqualTo(opening.PulledAt));
            Assert.That(boss.Health, Is.LessThan(fullHp));
            Assert.That(Models().Values.Any(m => m.Faulted), Is.False);
            TestContext.Out.WriteLine($"Fire III {casts[0].World:F3}s, pull {opening.PulledAt:F3}s, first HP loss {firstHit:F3}s, starting HP {fullHp}.");
        }
        finally
        {
            DebugBotControl.Enabled = previous;
            if (runtime != null)
                foreach (var model in Models().Values) model.Dispose();
        }
    }
}
