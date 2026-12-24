using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P45Rescue;

namespace AnoMech.Tests;

public sealed partial class DragonsongRotationTraceTests
{
    private sealed class RescueRoster : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint job)
        {
            var slots = new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(job).ToArray();
            slots[(int)PartyRole.MeleeDpsB] = new BotSlot(AllJobPartyPresets.All.Single(p => p.Id == "sam-605").Member);
            return slots;
        }
    }

    // Seven source models and one moving DRG seat. The offline host has no native
    // player ActionManager. The party must defeat the spear without player damage.
    [TestCase(20261115, 30)]
    [TestCase(137, 20)]
    public void HealerDecisionKeepsHaurchefantAliveThroughAllShockwaves(int seed, int fps)
    {
        var fake = FakeGame.Install();
        fake.UserActions.Enabled = true;
        var player = fake.BattleCharas.Player;
        player.ClassJob = 22;
        player.Level = 90;
        player.Health = player.MaxHealth = 69011;
        player.Mana = player.MaxMana = 10000;
        using var game = new Game { GodMode = false };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        var opening = ScenarioCatalog.Create().Scenarios.First(s => s.Phase.Zone == DragonsongZone.Instance && s.Phase.Name == "P4.5");
        var run = new DragonsongRunFrom(opening);
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        fake.Frame(.05f, game.Tick);
        // PrepareDragonsongRun selects numerical settlement after native profile confirmation.
        // The headless player has no practice override. Queue the same one-run choice here.
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var runtimeType = typeof(ClientCombatRuntime);
        runtimeType.GetField("nextRunDirectHits", fields)!.SetValue(runtime, (game.World, true));
        game.StartScenario(new(run, new RescueRoster(), 0, 0, seed));
        var rescue = (DragonsongP45RescueScenario)run.Current;
        var tickModels = runtimeType.GetMethod("TickModels", fields)!.CreateDelegate<Action<double>>(runtime);
        var tickFairies = runtimeType.GetMethod("TickEncounterFairies", fields)!.CreateDelegate<Action<float>>(runtime);
        var advanced = runtimeType.GetField("modelsAdvancedThisFrame", fields)!;
        DragonsongPartyCombat combat = null!;
        CombatPeriodicResolutionService periodic = null!;
        var botControl = DebugBotControl.Enabled;
        var forceSeats = PerRole.ForceSeats;
        var failures = new List<string>();
        var waves = new List<uint>();
        var pure = new List<uint>();
        var heals = new HashSet<CombatResolutionResult>();
        SimCharacter? ally = null;
        uint allyId = 0, allyMax = 0;
        game.PartyMemberKilled += (role, cause, _, _) => failures.Add($"{role} {cause}");
        game.MechanicFailed += issue => failures.Add($"{issue}");
        game.World.EnemyDamageConfirmed += hits =>
        {
            foreach (var hit in hits.Where(h => h.Target.Actor == ally))
            {
                if (hit.ActionId == DragonsongConstants.ActionId.Shockwave) waves.Add(hit.HealthAfter);
                if (hit.ActionId == DragonsongConstants.ActionId.PureOfHeart) pure.Add(hit.HealthAfter);
            }
        };
        try
        {
            DebugBotControl.Enabled = PerRole.ForceSeats = true;
            for (var i = 0; i < 70 * fps && !game.Paused && !rescue.RescueComplete; ++i)
            {
                fake.Frame(1f / fps, game.Tick);
                foreach (var actor in game.World.Children.OfType<SimCharacter>().Concat(game.World.Party.AllMembers()))
                    if (actor.Proxy is { } proxy && fake.BattleCharas.ActorAt(proxy.Slot) is { } native)
                        native.HasDrawObject = native.IsModelReady = true;
                if (i == 0)
                {
                    runtime.Tick();
                    var fight = DragonsongFight.Of(game.World)!;
                    fight.SourceOwnsActions = fight.SourceOwnsP1Support = fight.SourceOwnsP6Healing = true;
                    fight.BenchmarkPlayer = game.Player;
                    combat = (DragonsongPartyCombat)runtimeType.GetField("dragonsongCombat", fields)!.GetValue(runtime)!;
                    periodic = (CombatPeriodicResolutionService)runtimeType.GetField("periodic", fields)!.GetValue(runtime)!;
                }
                else
                {
                    // Keep the selected NPC plan while omitting the unavailable native player input.
                    var now = game.World.Events.Elapsed;
                    tickModels(now);
                    tickFairies(now);
                    periodic.Tick(now);
                    combat.Update(game.World, !(bool)advanced.GetValue(runtime)!);
                }
                if (i == fps)
                {
                    Assert.That(game.World.Party.Get(PartyRole.MainTank)!.MaxHealth, Is.EqualTo(98427u));
                    Assert.That(game.World.Party.Get(PartyRole.RegenHealer)!.MaxHealth, Is.EqualTo(62077u));
                }
                if (ally == null && DragonsongFight.Of(game.World)?.RescueRecipient is { IsCurrent: true } recipient)
                {
                    ally = recipient.Actor;
                    allyId = ally.EntityId;
                    allyMax = ally.MaxHealth;
                }
                foreach (var result in runtime.Results)
                    if (result.ActionId == 140 && result.State == "applied") heals.Add(result);
            }
        }
        finally
        {
            DebugBotControl.Enabled = botControl;
            PerRole.ForceSeats = forceSeats;
        }
        Assert.That(failures, Is.Empty);
        Assert.That(ally, Is.Not.Null);
        Assert.That(heals, Has.Count.EqualTo(1));
        var bene = heals.Single();
        Assert.That(bene.TargetEntityId, Is.EqualTo(allyId));
        Assert.That(bene.HealthBefore, Is.LessThan(bene.HealthAfter));
        Assert.That(bene.HealthAfter, Is.EqualTo(allyMax));
        Assert.That(pure, Has.Count.EqualTo(1).And.All.Positive);
        Assert.That(waves, Has.Count.EqualTo(27).And.All.Positive);
        Assert.That(rescue.RescueComplete, Is.True, "The actual spear must die before Pierce.");
        foreach (var job in new uint[] { 24, 28 })
            Assert.That(runtime.RotationTrace.Any(a => a.Job == job && a.At >= 44.21f && a.Gcd && !a.Healing),
                Is.True, $"Job {job} did not resume attacking during Pierce.");
    }
}
