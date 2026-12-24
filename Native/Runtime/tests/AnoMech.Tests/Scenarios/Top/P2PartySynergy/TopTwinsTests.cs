using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P1;
using AnoMech.Scenarios.Top.P2PartySynergy;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopTwinsTests
{
    private static ScenarioRun Numerical(TopRun run, Action<ScenarioProbe> probe, float stop, int seed = 635) =>
        ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
        {
            CreateScenario = () => run, PlayerRole = MeleeDpsA, Probe = probe, StopAt = stop,
            WriteArtifactsOnFailure = false
        });

    [TestCase(24f)]
    [TestCase(82f)]
    [TestCase(126f)]
    public void FirstPhaseEndsAtTheConfirmedFloorEvenDuringAtomicRay(float at)
    {
        var run = new TopRun(TopRun.BeetleHealth, TopRoute.StackChasesFire);
        var checks = 0;
        var old = new List<ISimObject>();
        var result = Numerical(run, probe =>
        {
            if (probe.Crossed(at))
            {
                var boss = run.Boss!;
                var actor = probe.Member(MeleeDpsA)!;
                var current = probe.World.DamageContext;
                var hit = new DamageApplied(null, 75, new(actor, actor.EntityId, actor.GameObjectId.Id),
                    new(boss, boss.EntityId, boss.GameObjectId.Id), boss.Health, 1, boss.Health - 1, [], current);
                run.OnDamageApplied(hit);
                Assert.That(run.InTwins, Is.False, "A claimed hit without an HP change cannot end P1.");
                old.AddRange(probe.World.Children.Where(c => c is SimTower or SimTether or SimEventObject ||
                    c is SimEnemy enemy && (enemy == boss || enemy.BNpcBaseId == BNpcBaseId.OmegaHelper)));
                Assert.That(boss.ApplyDamage(uint.MaxValue, 75, source: actor), Is.EqualTo(TopRun.BeetleHealth - 1));
                run.OnDamageApplied(hit with { Context = current with { Generation = current.Generation - 1 } });
                run.OnDamageApplied(hit with { Target = hit.Target with { EntityId = 0 } });
                Assert.That(run.InTwins, Is.False, "A stale damage identity cannot end P1.");
                ++checks;
            }
            if (probe.Crossed(at + .2f))
            {
                Assert.That(run.Boss, Is.Null);
                Assert.That(run.InTwins, Is.True);
                Assert.That(probe.World.DamageContext.Phase, Is.EqualTo("P2"));
                Assert.That(old, Is.Not.Empty);
                var lastFrame = old.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.OmegaBeetle);
                Assert.That(lastFrame.IsActive, Is.True);
                Assert.That(lastFrame.Health, Is.EqualTo(1));
                Assert.That(CombatAttackTarget.Available(lastFrame), Is.False);
                Assert.That(((ICombatEncounter90)run).TargetsFor(probe.Member(MeleeDpsA)!), Is.Empty);
                Assert.That(old.Where(c => c != lastFrame).All(c => !c.IsActive), Is.True);
                foreach (var member in probe.World.Party.AllMembers())
                {
                    Assert.That(member.HasStatus(StatusId.Looper), Is.False);
                    for (var i = 0; i < 4; ++i)
                    {
                        Assert.That(member.HasStatus(TopOrdinals.Status(i + 1)), Is.False);
                        Assert.That(member.HasStatus(new TopMissileWave(i).MissileStatus), Is.False);
                        Assert.That(member.HasStatus(new TopMissileWave(i).CannonStatus), Is.False);
                    }
                }
                ++checks;
            }
            if (probe.Crossed(at + 1.6f))
            {
                var rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
                var beetle = old.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.OmegaBeetle);
                Assert.That(beetle.IsActive && !beetle.Targetable, Is.True);
                Assert.That(rows.Count(r => r["kind"] == "ac" && r["id"] == "0x197" &&
                    r["actor"] == beetle.EntityId.ToString("X8") && r["p"] == SimTimeline.Params(TimelineId.BeetleExit)), Is.EqualTo(1));
                Assert.That(rows.Any(r => r["kind"] == "map_effect" && r["id"] == "10" &&
                    r["detail"].EndsWith("flags=0x20001")), Is.True);
                foreach (var twin in new[] { run.Twins!.FirstM!, run.Twins.FirstF! })
                {
                    Assert.That(twin.SpawnConfig.Visibility, Is.EqualTo(SpawnVisibility.HiddenUntilShown));
                    Assert.That(twin.Proxy!.IsDrawObjectVisible && !twin.Targetable, Is.True);
                }
                ++checks;
            }
            if (probe.Crossed(at + 4))
            {
                Assert.That(old.All(c => !c.IsActive), Is.True);
                Assert.That(run.Twins!.FirstM, Is.EqualTo(probe.World.Children.OfType<SimEnemy>()
                    .Single(actor => actor.IsActive && actor.BNpcBaseId == BNpcBaseId.OmegaM)));
                Assert.That(((ICombatEncounter90)run).TargetsFor(probe.Member(MeleeDpsA)!), Has.Count.EqualTo(2));
                ++checks;
            }
        }, at + 18);
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(result.Warnings.Any(w => w.Contains("threw")), Is.False, result.ToString());
        Assert.That(checks, Is.EqualTo(4), result.ToString());
    }

    [Test]
    public void UnfinishedFirstPhaseWipesAndDoesNotOpenTwins()
    {
        var run = new TopRun(TopRun.BeetleHealth, TopRoute.FireChasesStack);
        var result = Numerical(run, _ => { }, 132);
        Assert.That(result.Deaths.Select(d => d.ActionId), Has.Exactly(8).EqualTo(ActionId.AtomicRay), result.ToString());
        Assert.That(run.InTwins, Is.False);
    }

    [Test]
    public void FirewallSharesOnePhysicalSnapshotAndBothFormsRetainDamageThroughSynergy()
    {
        var run = new TopRun(TopRun.BeetleHealth, startAtTwins: true);
        var encounter = (ICombatEncounter90)run;
        SimEnemy? m = null, f = null;
        var checks = 0;
        CombatDamageAdmissionDecision? initialPermit = null;
        var result = Numerical(run, probe =>
        {
            var twins = run.Twins!;
            var actor = probe.Member(PhysRangedDps)!;
            if (probe.Crossed(2))
            {
                (m, f) = (twins.FirstM!, twins.FirstF!);
                Assert.That(m!.MaxHealth, Is.EqualTo(TopP2Twins.TwinHealth));
                Assert.That(f!.MaxHealth, Is.EqualTo(TopP2Twins.TwinHealth));
                Assert.That(encounter.TargetsFor(actor), Is.Empty);
                Assert.That(encounter.TargetReturnsIn, Is.EqualTo(1.4f).Within(.1f));
                ++checks;
            }
            if (probe.Crossed(5))
            {
                Assert.That(encounter.TargetsFor(actor), Is.EqualTo(new[] { m, f }));
                foreach (var (role, member) in probe.World.Party.FilledSlots())
                {
                    var west = role is MainTank or RegenHealer or ShieldHealer or PhysRangedDps;
                    Assert.That(encounter.PreferredTarget(member), Is.SameAs(west ? m : f), role.ToString());
                    Assert.That(encounter.PreferAreaFor(member), Is.GreaterThan(0));
                }
                Assert.That(encounter.TargetReturnsIn, Is.Null);
                initialPermit = encounter.QuoteDamage(actor, f!);
                Assert.That(m!.ApplyDamage(15000, 75, source: actor), Is.EqualTo(15000));
                Assert.That(f!.ApplyDamage(27000, 75, source: actor), Is.EqualTo(27000));
                ++checks;
            }
            if (probe.Crossed(8))
            {
                Assert.That(encounter.TargetsFor(actor), Is.EqualTo(new[] { m, f }));
                Assert.That(actor.FindStatus(StatusId.PacketFilterF)?.Hidden, Is.True);
                ++checks;
            }
            if (probe.Crossed(8.6f))
            {
                Assert.That(probe.World.Party.AllMembers().Count(p => p.HasStatus(StatusId.PacketFilterM)), Is.EqualTo(4));
                Assert.That(probe.World.Party.AllMembers().Count(p => p.HasStatus(StatusId.PacketFilterF)), Is.EqualTo(4));
                foreach (var p in probe.World.Party.AllMembers())
                {
                    var left = p.Position.X < 0;
                    Assert.That(p.HasStatus(StatusId.PacketFilterM), Is.EqualTo(!left));
                    Assert.That(p.HasStatus(StatusId.PacketFilterF), Is.EqualTo(left));
                    Assert.That(encounter.TargetsFor(p), Is.EqualTo(new[] { left ? m : f }));
                    Assert.That(encounter.AreaTargetsFor(p), Is.EqualTo(left ? new[] { m, f } : new[] { f, m }));
                    Assert.That(encounter.PreferAreaFor(p), Is.Zero);
                    Assert.That(encounter.QuoteDamage(p, (left ? f : m)!).State, Is.EqualTo(CombatDamageAdmissionState.Denied));
                }
                Assert.That(twins.Holder(m!), Is.SameAs(probe.Member(MainTank)));
                Assert.That(twins.Holder(f!), Is.SameAs(probe.Member(OffTank)));
                ++checks;
            }
            if (probe.Crossed(38))
            {
                Assert.That(encounter.TargetsFor(actor), Is.Empty);
                Assert.That(twins.Synergy.LastState, Is.Not.Null);
                Assert.That(encounter.TargetReturnsIn, Is.EqualTo(25.82f).Within(.1f));
                Assert.That(probe.World.Children.OfType<SimTether>().Count(t => t.TetherId == TetherId.Glitch), Is.EqualTo(4));
                ++checks;
            }
            if (probe.Crossed(67))
            {
                Assert.That(twins.FirstM, Is.SameAs(m));
                Assert.That(twins.FirstF, Is.SameAs(f));
                Assert.That(encounter.TargetReturnsIn, Is.Null);
                Assert.That(m!.Health, Is.EqualTo(TopP2Twins.TwinHealth - 15000));
                Assert.That(f!.Health, Is.EqualTo(TopP2Twins.TwinHealth - 27000));
                Assert.That(m.HasStatus(StatusId.OmegaF) && f.HasStatus(StatusId.OmegaM_D7E), Is.True);
                Assert.That(encounter.QuoteDamage(actor, f), Is.Not.EqualTo(initialPermit));
                foreach (var p in probe.World.Party.AllMembers())
                    Assert.That(encounter.TargetsFor(p), Is.EqualTo(new[] { p.HasStatus(StatusId.PacketFilterM) ? m : f }));
                ++checks;
            }
        }, 71);
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(checks, Is.EqualTo(6), result.ToString());
    }

    [Test]
    public void SwappingTwoPlayersBeforeFirewallChangesTheirFilterEvenIfTheirJobsDoNotChange()
    {
        var run = new TopRun(TopRun.BeetleHealth, startAtTwins: true);
        var checkedFilters = false;
        var result = Numerical(run, probe =>
        {
            var a = probe.Member(PhysRangedDps)!;
            var b = probe.Member(MeleeDpsB)!;
            if (probe.Crossed(6.9f))
            {
                Assert.That(a.Position.X, Is.LessThan(0));
                Assert.That(b.Position.X, Is.GreaterThan(0));
                a.SetPosition(new Vector3(4, 0, 2));
                b.SetPosition(new Vector3(-4, 0, 2));
            }
            if (!probe.Crossed(9)) return;
            Assert.That(((ICombatEncounter90)run).PreferredTarget(a), Is.SameAs(run.Twins!.FirstF));
            Assert.That(((ICombatEncounter90)run).PreferredTarget(b), Is.SameAs(run.Twins.FirstM));
            checkedFilters = true;
        }, 10);
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(checkedFilters, Is.True);
    }
}
