using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class FruSomberDanceDamageTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void SameTankTakesBothImpactsWithLivingDeadOrPracticeProtection(bool practice)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 32;
        fake.BattleCharas.Player.Level = 100;
        var hp = CombatGear100.For(32).Hp;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = hp;
        using var game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { EnableTankMitigation = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.GodMode = practice;
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = FruEncounterScenario.FromStage(EdenPhase.Both);
        game.StartScenario(scenario.CreateRun(1079));
        fake.Frame(.08f, game.Tick);
        foreach (var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        FruTestPull.FinishCountdown(fake, game, scenario);
        var knight = game.World.Party.Player!;
        var oracle = game.World.SpawnEnemy(new((uint)EdenActor.JointOracle, Level: 100, Targetable: true,
            MaxHealth: FruEncounterRules.Maximum(EdenActor.JointOracle)))!;
        fake.Frame(.04f, game.Tick);
        if (!practice)
        {
            var input = new PlayerAction(PlayerActionStep.Resolved, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action,
                3638, knight.GameObjectId.Id, SourceSequence: 451);
            var combat = FruPartyCombat.Of(game)!;
            combat.AcceptPlayer(input);
            Assert.That(combat.ReleasePlayer(input), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            Assert.That(knight.FindStatus(810, knight.GameObjectId), Is.Not.Null);
        }
        void Hit(EnemyAction action) => Assert.That(oracle.TryResolveAndReleaseNow(action with
            { Area = action.Area with { AdjustTargets = (_, _) => [knight] } }, knight), Is.True);
        void Frames(int count)
        {
            for (var i = 0; i < count; i++) fake.Frame(.04f, game.Tick);
        }
        // The fake defaults to disabled. Mechanics-only mitigation checks require both switches.
        fake.UserActions.Enabled = true;
        var confirmed = new List<EnemyDamageConfirmation>();
        game.World.EnemyDamageConfirmed += confirmed.AddRange;
        var impacts = new List<(string Id, uint Hp, bool Protected)>();
        fake.BattleCharas.Player.EffectResultReceipt = (_, _, health) =>
        {
            var row = fake.Timeline.Rows.LastOrDefault();
            if (row != null && row["kind"] == "impact" && row["id"] is "40284" or "40285")
                impacts.Add((row["id"], health, knight.PracticeProtected));
        };
        Hit(FruActions.SomberDanceFar);
        Frames(1);
        Assert.That(knight.Health, Is.EqualTo(hp));
        Frames(39);
        Assert.That(knight.Health, Is.EqualTo(practice ? hp : 1u));
        Assert.That(knight.FindStatus(810, knight.GameObjectId), Is.Null);
        Assert.That(knight.FindStatus(811, knight.GameObjectId) != null, Is.EqualTo(!practice));
        // Retail 40284 and 40285 releases at 664132 and 667429 ms.
        Frames(42);
        fake.Frame(.017f, game.Tick);
        Assert.That(knight.HasStatus(FruConstants.StatusId.PhysicalVulnerabilityUp), Is.True);
        // One in-combat recovery tick between releases restores 1% of maximum HP.
        var nearHp = practice ? hp : 1u + hp / 100;
        Assert.That(knight.Health, Is.EqualTo(nearHp));
        Assert.That(knight.FindStatus(811, knight.GameObjectId) != null, Is.EqualTo(!practice));
        Hit(FruActions.SomberDanceNear);
        Frames(40);
        Assert.That(knight.IsAlive(), Is.True);
        Assert.That(knight.Health, Is.EqualTo(practice ? hp : 1u));
        Assert.That(knight.FindStatus(811, knight.GameObjectId) != null, Is.EqualTo(!practice));
        var floor = practice ? hp : 1u;
        Assert.That(impacts, Is.EqualTo(new[] { ("40284", floor, practice), ("40285", floor, practice) }));
        var hits = confirmed.Where(r => r.ActionId is 40284 or 40285).ToArray();
        if (practice) Assert.That(hits, Is.Empty, "Practice protection bypasses HP settlement.");
        else
        {
            Assert.That(hits.Select(r => (r.ActionId, r.HealthBefore, r.HealthAfter)),
                Is.EqualTo(new[] { (40284u, hp, 1u), (40285u, nearHp, 1u) }));
            Assert.That(hits.All(r => r.Source.Actor == oracle && r.Target.Actor == knight && !r.Protected), Is.True);
            Assert.That(hits[0].NominalHealthDamage, Is.GreaterThanOrEqualTo(hp));
            // 40285 has a lethal vulnerability rule, no independent retail damage column.
            Assert.That(hits[1].NominalHealthDamage, Is.EqualTo(nearHp));
        }
        foreach (var kind in new[] { "ability", "impact" })
            Assert.That(fake.Timeline.Rows.Where(r => r["kind"] == kind && r["id"] is "40284" or "40285")
                .Select(r => r["id"]), Is.EqualTo(new[] { "40284", "40285" }));
    }
}
