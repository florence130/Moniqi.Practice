using System;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruMeleeRecoveryTests
{
    [TestCase(1f, 0, true)]
    [TestCase(7.98f, 0, false)]
    [TestCase(20f, 0, false)]
    [TestCase(22f, 0, true)]
    [TestCase(35f, 0, false)]
    [TestCase(82f, 1, false)]
    [TestCase(82f, 2, true)]
    [TestCase(91f, 2, false)]
    [TestCase(120f, 2, true)]
    [TestCase(140f, 2, false)]
    public void RecoveryRespectsFatebreakerAssignments(float elapsed, int stacks, bool allowed)
        => Assert.That(FruFatebreakerSequence.CanRecoverMelee(elapsed, stacks), Is.EqualTo(allowed));

    [TestCase(27, true)]
    [TestCase(30, true)]
    [TestCase(39, true)]
    [TestCase(39, false)]
    public void LostApproachRetriesOnlyForDrivenMelee(int job, bool assisted)
    {
        WithParty(job, assisted, EdenPhase.Fatebreaker, 425, (game, scenario, advance) =>
        {
            var boss = scenario.DamageTargets.Single();
            var movement = new FruPositioning(game.World);
            foreach (var role in new[] { PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps })
            {
                var member = game.World.Party.Get(role)!;
                member.StopMoving();
                member.SetPosition(new Placement(new Vector3(0, 0, 17), 0));
                movement.RecoverMelee(boss);
                if (role == PartyRole.PhysRangedDps || member is SimPlayer && !assisted)
                {
                    Assert.That(member.MoveDestination, Is.Null);
                    continue;
                }
                Assert.That(member.MoveDestination, Is.Not.Null);
                Assert.That(Vector3.Distance(member.MoveDestination!.Value, boss.Position),
                    Is.LessThan(boss.HitboxRadius + member.HitboxRadius + 3));
                member.StopMoving();
                advance(1);
                Assert.That(member.MoveDestination, Is.Not.Null);
                var assigned = new Vector3(7, 0, 10);
                member.MovePreciselyTo(assigned);
                movement.RecoverMelee(boss);
                Assert.That(member.MoveDestination, Is.EqualTo(assigned));
            }
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public void UsurperOpeningClosesFifteenYalmsOnlyForAssistedViper(bool assisted)
    {
        WithParty(41, assisted, EdenPhase.Usurper, 425, (game, scenario, advance) =>
        {
            var boss = scenario.DamageTargets.Single();
            var player = game.World.Party.AllMembers().OfType<SimPlayer>().Single();
            player.StopMoving();
            player.SetPosition(boss.Position + Vector3.UnitZ * 15);
            Assert.That(CombatAttackTarget.InRange(player, boss, 3f), Is.False);
            advance(1);
            if (!assisted) Assert.That(player.MoveDestination, Is.Null);
            else
            {
                Assert.That(player.MoveDestination, Is.Not.Null);
                Assert.That(Vector3.Distance(player.MoveDestination!.Value, boss.Position),
                    Is.LessThan(boss.HitboxRadius + player.HitboxRadius + 3));
                DebugBotControl.Enabled = false;
                advance(2);
                Assert.That(player.MoveDestination, Is.Null);
            }
        });
    }

    [Test]
    public void FirstCyclonicRestoresDroppedBaitBeforeSnapshot()
    {
        WithParty(27, true, EdenPhase.Fatebreaker, 600, (game, _, advance) =>
        {
            var member = game.World.Party.Get(PartyRole.MeleeDpsA)!;
            member.StopMoving();
            member.SetPosition(Vector3.Zero);
            advance(6);
            Assert.That(member.MoveDestination, Is.Not.Null);
            var goal = member.MoveDestination!.Value;
            Assert.That(goal.X, Is.Positive);
            Assert.That(goal.Z, Is.Positive);
            Assert.That(goal.Length(), Is.InRange(5.99f, 6.76f));
        });
    }

    private static void WithParty(int job, bool assisted, EdenPhase phase, int frames,
        Action<Game, FruEncounterScenario, Action<int>> check)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = (byte)job;
        using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = assisted;
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var scenario = phase == EdenPhase.Fatebreaker ? new FruEncounterScenario() : FruEncounterScenario.FromStage(phase);
            game.StartScenario(scenario.CreateRun(1079));
            void Advance(int count)
            {
                for (int i = 0; i < count; i++) fake.Frame(.04f, game.Tick);
            }
            Advance(frames);
            check(game, scenario, Advance);
        }
        finally { DebugBotControl.Enabled = previous; }
    }
}
