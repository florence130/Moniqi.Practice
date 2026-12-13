using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public class CombatPositionalTests
{
    private sealed class JobPartyProvider(uint job) : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob) => PartyPresets.Standard.Select((preset, index) => (PartySlot?)new BotSlot(index == 0 ? preset with { ClassJob = (byte)job } : preset)).ToArray();
    }

    [Test]
    public void ChaoticSpringDealsTheSameComboDamageFromEverySideWithoutTrueNorth()
    {
        using var engine = new EmbeddedJobEngine();
        var data = CombatJobNativeData.LoadEmbedded();
        var identity = CombatJobCatalog.Find(22)!;
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 25;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local, _ => { });
        fake.Frame(1f / 60, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new JobPartyProvider(identity.JobId), null, 0, 7), _ => { });
        fake.Frame(1f / 60, game.Tick);
        var owned = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        var actor = (SimPartyNpc)game.World.Party.Get(0)!;
        var enemy = game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile && e.Targetable && !e.Dead);
        owned.TryBind(actor, out var source);
        owned.TryBind(enemy, out var target);
        NpcCombatPresets.TryGet(identity.JobId, out var preset);
        CombatJobActionMetadata? Metadata(uint action) => data.Action(action) is { } row ? row with { Range = 100, AttackType = row.AttackType is >= 1 and <= 6 ? row.AttackType : (byte)1 } : null;
        CombatResolutionResult Spring(string id, float x, float z)
        {
            var applied = new List<CombatResolutionResult>();
            using var model = new CombatJobModelBridge(engine.Dispatch, owned, Metadata, applied.Add, id, identity.Key, source!, preset!.Profile,
                preset.Action.Formula, new { skillSpeed = preset.SkillSpeed, spellSpeed = preset.SpellSpeed, criticalHit = preset.CriticalHit, directHit = preset.DirectHit, determination = preset.Profile.Determination },
                data, autoAttack: CombatAutoAttackProfiles.Find(identity.JobId));
            Assert.That(model.Actions().Any(a => a.Key == "TRUE_NORTH"), Is.True);
            Assert.That((model.Resource("REAR_POSITIONAL"), model.Resource("FLANK_POSITIONAL")), Is.EqualTo((1m, 1m)));
            enemy.SetRotation(0);
            actor.SetPosition(enemy.Position + new System.Numerics.Vector3(x, 0, z));
            Assert.That(model.Resource("TRUE_NORTH"), Is.Zero);
            foreach (var key in new[] { "TRUE_THRUST", "DISEMBOWEL", "CHAOTIC_SPRING" })
            {
                Assert.That(model.Press(key, id + key, [target!], false, true), Is.True, key);
                model.CompleteInput(id + key);
                model.Advance(2.5);
            }
            model.Advance(2);
            // The direct hit; its damage over time ticks under the same action later.
            var hit = applied.First(r => r.State == "applied" && r.AppliedDelta > 0 && r.ActionId == 25772);
            TestContext.Out.WriteLine($"{id}: {hit.NominalAmount} {string.Join(", ", (hit.CalculationSteps ?? new Dictionary<string, decimal>()).Select(s => s.Key + "=" + s.Value))}");
            return hit;
        }
        var rear = Spring("rear", 0, -2).NominalAmount;
        Assert.That(Spring("flank", 2, 0).NominalAmount, Is.EqualTo(rear));
        Assert.That(Spring("front", 0, 2).NominalAmount, Is.EqualTo(rear));
    }
}
