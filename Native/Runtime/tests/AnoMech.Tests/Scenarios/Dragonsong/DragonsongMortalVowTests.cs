using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using System.Numerics;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P6Dragons.DragonsongP6State;

namespace AnoMech.Tests;

public class DragonsongMortalVowTests
{
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void HandoffUsesThePeopleWithinFiveYalmsEvenWhenThePlannedReceiverMisses(bool extra, bool immune)
    {
        var opening = new DragonsongP6WyrmsbreathScenario();
        var observed = false;
        var run = ScenarioRun.Execute(opening.GetType(), 0, 2026, new()
        {
            CreateScenario = () => opening,
            PlayerRole = MainTank,
            Overrides = o => ((DragonsongP6StateOverrides)o).VowFirst = MeleeDpsA,
            StopAt = 62.4f, WriteArtifactsOnFailure = !immune,
            Takeovers = [new(61.5f, new(extra ? 4 : 6, 0)), new(61.6f, new(1, 0), Bot: ShieldHealer)],
            Probe = p =>
            {
                if (immune && p.Crossed(61.65f)) p.Member(ShieldHealer)!.AddStatus(StatusId.MortalAtonement, 20f);
                if (!p.Crossed(62.1f)) return;
                Assert.That(opening.CurrentState.Vows.DarkEnraged, Is.EqualTo(immune && !extra));
                var tank = p.Member(MainTank)!;
                var healer = p.Member(ShieldHealer)!;
                var gotVow = new[] { tank, healer }.Where(m => DragonsongP6Vows.VowOn(m) != null).ToArray();
                Assert.That(gotVow, Has.Length.EqualTo(immune && !extra ? 0 : 1));
                if (immune) Assert.That(gotVow, Does.Not.Contain(healer));
                if (!extra) Assert.That(gotVow, Does.Not.Contain(tank));
                foreach (var m in new[] { tank, healer })
                    Assert.That(m.HasStatus(StatusId.Suppuration), Is.EqualTo(extra && !gotVow.Contains(m)));
                Assert.That(p.Member(MeleeDpsA)!.HasStatus(StatusId.MortalAtonement), Is.True);
                observed = true;
            }
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        Assert.That(observed, Is.True, run.ToString);
        Assert.That(run.Deaths, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void InitialSplashStaysOnTheMarkedDpsAndRequiresARealRelease(bool suppress)
    {
        var opening = new DragonsongP6WyrmsbreathScenario();
        var observed = false;
        var run = ScenarioRun.Execute(opening.GetType(), 0, 2026, new()
        {
            CreateScenario = () => opening,
            PlayerRole = ShieldHealer,
            Overrides = o => ((DragonsongP6StateOverrides)o).VowFirst = MeleeDpsA,
            StopAt = 29.1f,
            Probe = p =>
            {
                if (p.Crossed(27.7f))
                {
                    var healer = p.Member(ShieldHealer)!;
                    healer.StopMoving();
                    healer.SetPosition(p.Member(MeleeDpsA)!.Position + Vector3.UnitX);
                    if (suppress)
                    {
                        var boss = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.NidhoggP6);
                        ((FakeBattleChara)boss.Proxy!).ActionEffectReceiptOverride = e =>
                            e.ActionId == ActionId.MortalVowApply ? 0u : null;
                    }
                }
                if (!p.Crossed(28.95f)) return;
                Assert.That(DragonsongP6Vows.VowOn(p.Member(MeleeDpsA)!) != null, Is.EqualTo(!suppress));
                Assert.That(DragonsongP6Vows.VowOn(p.Member(ShieldHealer)!), Is.Null);
                Assert.That(p.Member(ShieldHealer)!.HasStatus(StatusId.Suppuration), Is.EqualTo(!suppress));
                Assert.That(opening.CurrentState.Vows.DarkEnraged, Is.False);
                observed = true;
            },
        });
        Assert.That(run.Passed && observed, Is.True, run.ToString);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DeathDetonatesAtTheHoldersLastPositionAndOnlyAMissBreaksTheVow(bool receive)
    {
        var opening = new DragonsongP6WyrmsbreathScenario();
        var observed = false;
        var run = ScenarioRun.Execute(opening.GetType(), 0, 2026, new()
        {
            CreateScenario = () => opening, StopAt = 30.5f, WriteArtifactsOnFailure = false,
            Overrides = o => ((DragonsongP6StateOverrides)o).VowFirst = MeleeDpsA,
            Probe = p =>
            {
                if (p.Crossed(29.5f))
                {
                    var holder = p.Member(MeleeDpsA)!;
                    holder.SetPosition(new Vector3(0, 0, 17));
                    if (receive) p.Member(CasterDps)!.SetPosition(holder.Position + Vector3.UnitX);
                    holder.ApplyDamage(uint.MaxValue, 7);
                }
                if (!p.Crossed(30.2f)) return;
                Assert.That(DragonsongP6Vows.VowOn(p.Member(CasterDps)!) != null, Is.EqualTo(receive));
                observed = true;
            },
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        Assert.That(run.Deaths.Select(d => d.Role), Is.EqualTo(new[] { MeleeDpsA }));
        Assert.That(observed, Is.True);
        Assert.That(opening.CurrentState.Vows.DarkEnraged, Is.EqualTo(!receive));
    }

    [Test]
    public void PeriodicDamageKeepsTheOriginalReleaseThroughBothBlockChangesAndStopsOnDefeat()
    {
        var opening = new DragonsongP6WyrmsbreathScenario();
        ((DragonsongP6StateOverrides)opening.SettingsOverrides).VowFirst = MeleeDpsA;
        var scenario = new DragonsongRun([opening, new DragonsongP6WrothFlamesScenario(), new DragonsongP6TouchdownScenario()]);
        var receipts = new List<EnemyDamageConfirmation>();
        float? departure = null;
        var checkedBefore = false;
        var checkedAfter = false;
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, 2026, new()
        {
            CreateScenario = () => scenario, StopAt = NidhoggFallsAt + DescentLead + 4f,
            BeforeScenario = world =>
            {
                world.Numbers = DragonsongNumbers.For("P6");
                DragonsongFight.Of(world)!.SourceOwnsActions = true;
                world.PrepareEnemyDamageAbsorption = (_, amount) => new(Math.Min(1u, amount), () => true, _ => true, _ => { }, _ => Assert.Fail());
                world.EnemyDamageConfirmed += hits => receipts.AddRange(hits.Where(h =>
                    h.ActionId is ActionId.MortalVowApply or ActionId.MortalVowPass));
            },
            Probe = p =>
            {
                if (scenario.Current is not DragonsongP6TouchdownScenario touchdown) return;
                departure ??= p.Time + NidhoggFallsAt - touchdown.Offset;
                if (!p.Crossed(departure.Value - .1f) && !p.Crossed(departure.Value + .1f)) return;
                var dark = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.NidhoggP6);
                var holders = p.World.Party.ActiveMembers().Where(m => DragonsongP6Vows.VowOn(m) != null).ToArray();
                if (p.Time < departure)
                {
                    Assert.That(dark.Targetable, Is.True);
                    Assert.That(holders, Is.EqualTo(new[] { p.Member(MeleeDpsA) }));
                    checkedBefore = true;
                }
                else
                {
                    Assert.That(dark.Targetable, Is.False);
                    Assert.That(holders, Is.Empty);
                    Assert.That(p.World.Party.ActiveMembers().Any(m => m.HasStatus(StatusId.MortalAtonement)), Is.False);
                    checkedAfter = true;
                }
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedBefore && checkedAfter, Is.True);
        var applications = receipts.Where(r => r.PeriodicApplication == null).ToArray();
        var ticks = receipts.Where(r => r.PeriodicApplication != null).ToArray();
        Assert.That(applications, Has.Length.EqualTo(5));
        Assert.That(ticks.Length, Is.InRange(46, 50));
        Assert.That(ticks.Select(t => t.ExecutionId).Distinct().Count(), Is.EqualTo(ticks.Length));
        foreach (var t in ticks)
        {
            var origin = applications.Single(a => a.ExecutionId == t.PeriodicApplication);
            Assert.That(t.Source, Is.EqualTo(origin.Source));
            Assert.That(t.Target, Is.EqualTo(origin.Target));
            Assert.That(t.GlobalSequence, Is.EqualTo(origin.GlobalSequence));
            Assert.That(t.HealthBefore - t.HealthAfter, Is.EqualTo(1));
            Assert.That(t.WorldTime, Is.LessThan(departure!.Value));
        }
        foreach (var i in new[] { 1, 2 })
            Assert.That(ticks.Where(t => t.PeriodicApplication == applications[i].ExecutionId)
                .Select(t => t.Context.Generation).Distinct().Count(), Is.EqualTo(2), $"pass {i}");
    }

    [TestCase(MeleeDpsA, MeleeDpsB, MeleeDpsA)]
    [TestCase(MeleeDpsB, MeleeDpsA, MeleeDpsB)]
    [TestCase(PhysRangedDps, MeleeDpsA, MeleeDpsB)]
    [TestCase(CasterDps, MeleeDpsA, MeleeDpsB)]
    public void EachBlockPassesToOnePartnerAndShowsTheNextVow(PartyRole first, PartyRole third, PartyRole fourth)
    {
        PartyRole[] chain = [first, MainTank, OffTank, third, fourth];
        Verify(typeof(DragonsongP6WyrmsbreathScenario), -DescentLead, 0, 0);
        Verify(typeof(DragonsongP6WrothFlamesScenario), 62, 1, 1);
        Verify(typeof(DragonsongP6TouchdownScenario), 107, 2, 3);

        void Verify(Type scenario, float offset, int start, int end)
        {
            var passed = 0;
            var run = ScenarioRun.Execute(scenario, 0, 2026, new()
            {
                Overrides = settings => ((DragonsongP6StateOverrides)settings).VowFirst = first,
                StopAt = PassAt[end] - offset + .6f,
                Probe = p =>
                {
                    void CheckHolder(int step)
                    {
                        var holders = Enum.GetValues<PartyRole>().Where(role => DragonsongP6Vows.VowOn(p.Member(role)!) != null);
                        Assert.That(holders, Is.EqualTo(new[] { chain[step] }), $"Vow step {step}");
                        Assert.That(DragonsongP6Vows.VowOn(p.Member(chain[step])!)!.Stacks, Is.EqualTo(0xFFA1));
                    }

                    if (p.Crossed(start == 0 ? VowApplyAt - offset + .2f : .3f)) CheckHolder(start);
                    for (var i = start; i <= end; i++)
                    {
                        if (!p.Crossed(PassAt[i] - offset + .2f)) continue;
                        CheckHolder(i + 1);
                        var meet = i == 3 ? new Vector3(0, 0, -19.5f) : Vector3.Zero;
                        foreach (var role in new[] { chain[i], chain[i + 1] })
                            Assert.That(Vector3.Distance(p.Member(role)!.Position, meet), Is.LessThan(1f), $"Pass {i + 1}, {role}");
                        Assert.That(p.Member(chain[i])!.HasStatus(StatusId.MortalAtonement), Is.True);
                        Assert.That(p.Member(chain[i + 1])!.HasStatus(StatusId.MortalAtonement), Is.False);
                        passed++;
                    }
                }
            });
            Assert.That(run.Passed, Is.True, run.ToString);
            Assert.That(passed, Is.EqualTo(end - start + 1));
            var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
            var packets = effects.Where(e => e.Effect.ActionId == ActionId.MortalVowPass).ToArray();
            Assert.That(packets, Has.Length.EqualTo(passed));
            foreach (var packet in packets) Assert.That(packet.Effect.Targets, Has.Count.EqualTo(1));
        }
    }

    [TestCase(MeleeDpsA, MeleeDpsB, MeleeDpsA)]
    [TestCase(MeleeDpsB, MeleeDpsA, MeleeDpsB)]
    [TestCase(PhysRangedDps, MeleeDpsA, MeleeDpsB)]
    [TestCase(CasterDps, MeleeDpsA, MeleeDpsB)]
    public void ContinuousPullCarriesActualVowAcrossBothBlockBoundaries(PartyRole first, PartyRole third, PartyRole fourth)
    {
        var opening = new DragonsongP6WyrmsbreathScenario();
        ((DragonsongP6StateOverrides)opening.SettingsOverrides).VowFirst = first;
        var scenario = new DragonsongRun([opening, new DragonsongP6WrothFlamesScenario(), new DragonsongP6TouchdownScenario()]);
        PartyRole[] expected = [first, MainTank, OffTank, third, fourth];
        var seen = new List<PartyRole>();
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, 2026, new()
        {
            CreateScenario = () => scenario,
            StopAt = PassAt[^1] + DescentLead + 3,
            Probe = p =>
            {
                if (seen.Count >= expected.Length || !p.Crossed((seen.Count == 0 ? VowApplyAt : PassAt[seen.Count - 1]) + DescentLead + 2f)) return;
                var holder = Enum.GetValues<PartyRole>().Single(role => DragonsongP6Vows.VowOn(p.Member(role)!) != null);
                Assert.That(holder, Is.EqualTo(expected[seen.Count]));
                seen.Add(holder);
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(seen, Is.EqualTo(expected));
        Assert.That(((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Count(e => e.Effect.ActionId == ActionId.MortalVowPass), Is.EqualTo(4));
    }
}
