using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruMeleeRecoveryTests
{
    [TestCase(EdenPhase.Fatebreaker)]
    [TestCase(EdenPhase.Usurper)]
    public void ManualTankClaimSupersedesTheRecordedOpener(EdenPhase phase)
    {
        WithParty(21, false, phase, 385, (game, scenario, advance) =>
        {
            var boss = scenario.DamageTargets.Single();
            scenario.OnPlayerAction(new(PlayerActionStep.Resolved,
                FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 7533, boss.GameObjectId.Id));
            advance(64);
            Assert.That(((IPartyEnmitySource)scenario).EnmityHolder(boss), Is.SameAs(game.Player));
            Assert.That(scenario.YieldRecordedProvoke(boss, game.Events.Elapsed + 20), Is.False);
        });
    }

    [TestCase(EdenPhase.Fatebreaker)]
    [TestCase(EdenPhase.Usurper)]
    public void CountdownStagesMeleeAndBothTanksBeforeDamage(EdenPhase phase)
    {
        WithParty(41, true, phase, 260, (game, scenario, advance) =>
        {
            var boss = scenario.CountdownTarget!;
            Assert.That(scenario.PartyPreparation && !CombatAttackTarget.Available(boss), Is.True);
            var player = game.Player!;
            player.StopMoving();
            player.SetPosition(new Vector3(0, 0, 16));
            advance(2);
            Assert.That(player.MoveDestination, Is.Not.Null);
            Assert.That(Vector3.Distance(player.MoveDestination!.Value, boss.Position),
                Is.LessThan(boss.HitboxRadius + player.HitboxRadius + 3));
            foreach (var seat in new[] { PartyRole.MainTank, PartyRole.OffTank })
            {
                var tank = game.World.Party.Get(seat)!;
                Assert.That(tank.Position.Z, Is.Negative);
                Assert.That(CombatAttackTarget.InRange(tank, boss, 3), Is.True);
            }
        });
    }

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
            Assert.That(goal.X, Is.Negative);
            Assert.That(goal.Z, Is.Positive);
            Assert.That(goal.X, Is.EqualTo(-goal.Z).Within(.01f));
            Assert.That(goal.Length(), Is.InRange(5.99f, 6.76f));
        });
    }

    [Test]
    public void DutyDamageReductionMatchesJobReceiptsAndActualBossHp()
    {
        WithParty(35, true, EdenPhase.Fatebreaker, 385, (game, scenario, advance) =>
        {
            var tank = game.World.Party.Get(PartyRole.MainTank)!;
            var boss = scenario.DamageTargets.Single();
            var numbers = (FruEncounterNumbers)game.World.Numbers!;
            var hits = new List<CombatResolutionResult>();
            FruPartyCombat.Of(game)!.ObserveSettlement = hit =>
            {
                if (hit.TargetEntityId == boss.EntityId && hit.State == "applied" &&
                    hit.AppliedDelta > 0 && hit.CalculationSteps != null) hits.Add(hit);
            };

            void CheckWindow(uint tankDivisor, uint partyDivisor)
            {
                hits.Clear();
                advance(110);
                Assert.That(hits.Any(hit => hit.SourceEntityId == tank.EntityId), Is.True);
                Assert.That(hits.Any(hit => hit.SourceEntityId != tank.EntityId), Is.True);
                foreach (var hit in hits)
                {
                    var divisor = hit.SourceEntityId == tank.EntityId ? tankDivisor : partyDivisor;
                    var steps = hit.CalculationSteps!;
                    Assert.That(hit.NominalAmount, Is.EqualTo(hit.AppliedDelta), $"action {hit.ActionId}");
                    Assert.That(hit.HealthBefore - hit.HealthAfter, Is.EqualTo(hit.AppliedDelta));
                    if (divisor == 1)
                    {
                        Assert.That(steps.ContainsKey("dutyDamageDivisor"), Is.False);
                        continue;
                    }
                    Assert.That(steps["dutyDamageDivisor"], Is.EqualTo(divisor), $"action {hit.ActionId}");
                    Assert.That(hit.NominalAmount, Is.EqualTo(Math.Max(1u, (uint)steps["beforeDutyReduction"] / divisor)));
                }
            }

            tank.AddStatus(FruMortalityStack.Mark, 15f);
            CheckWindow(10, 1);
            numbers.MarkBlizzardShield(boss);
            CheckWindow(100, 10);
            tank.RemoveStatus(FruMortalityStack.Mark);
            numbers.ClearBlizzardShields();
            CheckWindow(1, 1);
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
