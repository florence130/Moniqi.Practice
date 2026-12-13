using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;

namespace AnoMech.Tests;

public sealed class DragonsongOpeningOwnershipTests
{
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