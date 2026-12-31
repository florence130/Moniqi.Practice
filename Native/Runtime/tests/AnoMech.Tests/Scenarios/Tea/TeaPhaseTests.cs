using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Tea;
using AnoMech.Scenarios.Tea.I2TemporalStasis;
using AnoMech.Scenarios.Tea.P3AlexanderPrime;
using Moniqi.Control.Protocol;
using static AnoMech.Core.Game.Party.PartyRole;

namespace AnoMech.Tests;

public class TeaPhaseTests
{
    [Test]
    public void EntryAndRestartKeepTheExactStrategy()
    {
        FakeGame.Install();
        using var game = new Game();
        var duty = new TeaControlDuty(game).Describe();
        var choices = PracticeEntry.Available(duty);
        Assert.That(choices.Select(c => c.Id), Is.EqualTo(new[] {
            TeaControlDuty.P1, TeaControlDuty.P2, TeaControlDuty.P3Na, TeaControlDuty.P3Cn, TeaControlDuty.P4 }));
        Assert.That(PracticeEntry.ForStage(duty.id, "P3"), Is.Null);
        Assert.That(PracticeEntry.ForStage(duty.id, "P3.NA"), Is.SameAs(choices[2]));
        Assert.That(PracticeEntry.ForStage(duty.id, "P3.CN"), Is.SameAs(choices[3]));
        foreach (var choice in choices)
        {
            Assert.That(PracticeEntry.Selected(choices, choice.Id), Is.SameAs(choice));
            Assert.That(PracticeEntry.WithCustomSeed(duty, choice.Id), Is.EqualTo(choice.Id));
        }
        Assert.That(choices[2].Label, Does.Contain("NAUR"));
        Assert.That(choices[3].Label, Does.Contain("鱼子酱"));
        Assert.That(TeaZone.Instance.WaymarkPresets, Has.Count.EqualTo(2));
    }

    [TestCase(0, true)]
    [TestCase(1, true)]
    [TestCase(0, false)]
    [TestCase(1, false)]
    public void MissedDamageDeadlineWipesTheParty(int strategy, bool chaser)
    {
        var result = ScenarioRun.Execute(typeof(TeaP3AlexanderPrimeScenario), strategy, 178, new()
        {
            CreateScenario = () => new TeaP3AlexanderPrimeScenario(numerical: false, beginWithStasis: true),
            Overrides = raw =>
            {
                var choices = (TeaP3AlexanderPrimeStateOverrides)raw;
                choices.CruiseChaserSurvives = chaser;
                choices.AlexanderPrimeSurvives = !chaser;
            }
        });
        var action = chaser ? TeaConstants.ActionId.EternalDarknessP3 : TeaConstants.ActionId.DivineJudgmentEnrage;
        Assert.That(result.Passed, Is.False, Describe(result));
        Assert.That(result.Deaths.Where(d => d.ActionId == action).Select(d => d.Role),
            Is.EquivalentTo(PerRole.All), Describe(result));
    }

    [TestCase(0, 178)]
    [TestCase(0, 271)]
    [TestCase(1, 178)]
    [TestCase(1, 271)]
    public void WholePhase(int strategy, int seed)
    {
        var scenario = new TeaP3AlexanderPrimeScenario(numerical: false, beginWithStasis: true);
        var result = ScenarioRun.Execute(typeof(TeaP3AlexanderPrimeScenario), strategy, seed, new()
        {
            CreateScenario = () => scenario,
        });
        Assert.That(result.Passed, Is.True, Describe(result));
        Assert.That(scenario.StasisState, Is.Not.Null);
        Assert.That(scenario.LastState, Is.Not.Null);
        Assert.That(result.Elapsed, Is.InRange(312, 330));
        Assert.That(result.Warnings.Where(w => w.Contains("threw")), Is.Empty);
    }

    private static string Describe(ScenarioRun result) => $"{result.Failure} {result.Elapsed} {result.ArtifactDirectory} " +
        string.Join(", ", result.Deaths.Select(d => $"{d.Time:F2} {d.Role} {d.ActionId} {d.Cause}")) +
        string.Join(", ", result.Warnings.Take(5));

    [Test]
    public void CnCaviarRoute([Range(0, 7)] int spot, [Values] bool reflected)
    {
        var scenario = new TeaP3AlexanderPrimeScenario(numerical: false, beginWithStasis: true);
        var frames = new Dictionary<float, Dictionary<PartyRole, Vector3>>();
        var contacts = new Dictionary<int, (int Stacks, float Distance, Vector3 Position)>();
        const float opening = 24.8f;
        float[] checkpoints = [16.5f, opening + 48.9f, opening + 60.2f, opening + 79.8f, opening + 85.1f,
            opening + 141.8f, opening + 146.4f, opening + 150.65f, opening + 154.9f, opening + 165.5f,
            opening + 42.8f, opening + 89.35f, opening + 132.74f, opening + 140.6f, opening + 144.3f,
            opening + 149.95f, opening + 159.8f];
        var result = ScenarioRun.Execute(typeof(TeaP3AlexanderPrimeScenario), 1, 391 + spot + (reflected ? 8 : 0), new()
        {
            CreateScenario = () => scenario,
            PlayerRole = (PartyRole)spot,
            Overrides = raw =>
            {
                var choices = (TeaP3AlexanderPrimeStateOverrides)raw;
                choices.SacramentSpot = spot;
                choices.AlexanderPrimeNorth = reflected;
                choices.BruteJusticeNorthWest = (spot & 1) == 1 ^ reflected;
                choices.PuddlesMirrored = (spot & 2) == 2 ^ reflected;
                foreach (var role in PerRole.All) choices.Number[role] = ((int)role + spot) % 8 + 1;
            },
            Probe = probe =>
            {
                foreach (var at in checkpoints)
                    if (probe.Crossed(at)) frames.Add(at, PerRole.All.ToDictionary(r => r, r => probe.Member(r)!.Position));
                if (scenario.LastState is not { } current || contacts.Count == 4 || scenario.Elapsed < 42) return;
                for (var k = 0; k < current.OrbHolders.Count; k++)
                {
                    if (contacts.ContainsKey(k) || !scenario.OrbPopped(k)) continue;
                    var orb = current.Objects.Plasmaspheres[k]!;
                    var holder = probe.Member(current.OrbHolders[k])!;
                    contacts.Add(k, (orb.FindStatus(TeaConstants.StatusId.DamageDown)?.Stacks ?? 0,
                        Vector3.Distance(holder.Position, orb.Position), orb.Position));
                }
            }
        });
        var description = Describe(result);
        Assert.That(result.Passed, Is.True, description);
        Assert.That(frames.Count, Is.EqualTo(checkpoints.Length), description);
        var stasis = scenario.StasisState!;
        var state = scenario.LastState!;
        var north = state.AlexanderPrimeNorth ? -1 : 1;
        var odd = state.BruteJusticeNorthWest ? -1 : 1;
        Vector3 At(int check, PartyRole role) => frames[checkpoints[check]][role];
        Vector3 Number(int check, int number) => At(check, state.Numbers[number - 1]);
        Assert.That(state.SacramentSpot, Is.EqualTo(spot));
        Assert.That(state.AlexanderPrimeNorth, Is.EqualTo(reflected));
        Assert.That(contacts, Has.Count.EqualTo(4));
        foreach (var (index, contact) in contacts)
        {
            var start = At(10, state.OrbHolders[index]);
            Assert.That(start.Z * north, Is.GreaterThan(11));
            Assert.That(start.X * (index < 2 ? 1 : -1), Is.GreaterThan(11));
            Assert.That(contact.Stacks, Is.GreaterThanOrEqualTo(3), $"orb {index} at {contact.Position}");
            Assert.That(contact.Distance, Is.LessThan(1.3f), $"orb {index} intercepted away from its tethered player");
            Assert.That(contact.Position.Length(), Is.GreaterThan(16));
            Assert.That(contacts.Where(p => p.Key != index).All(p => Vector3.Distance(contact.Position, p.Value.Position) >= 12), Is.True);
        }
        foreach (var role in PerRole.All)
        {
            var freeze = At(0, role);
            var group = role.IsDps() ? 1 : -1;
            switch (stasis.Debuffs[role])
            {
                case StasisDebuff.None:
                case StasisDebuff.HouseArrest:
                    Assert.That(freeze.X * (stasis.Debuffs[role] == StasisDebuff.None ? -1 : 1), Is.GreaterThan(4));
                    Assert.That(freeze.Z * group, Is.Positive);
                    break;
                case StasisDebuff.AggravatedAssault:
                    Assert.That(freeze.X * (stasis.BruteJusticeEast ? 1 : -1), Is.GreaterThan(17));
                    break;
                case StasisDebuff.RestrainingOrder:
                    Assert.That(freeze.X * group, Is.GreaterThan(12));
                    break;
            }
            if (state.CrystalHolders.Contains(role)) Assert.That(At(1, role).Z * north, Is.LessThan(-5));
            Assert.That(state.NumberOf(role), Is.EqualTo(((int)role + spot) % 8 + 1));
            Assert.That(At(5, role).X * (state.NumberOf(role) % 2 == 1 ? odd : -odd), Is.Positive);
            Assert.That(At(11, role).X, role == OffTank ? Is.GreaterThan(17) : Is.LessThan(4));
            Assert.That(At(12, role).X * odd, Is.GreaterThan(12));
            Assert.That(At(12, role).Z, Is.LessThan(-12));
            Assert.That(At(16, role).Length(), Is.LessThan(2));
        }
        Assert.That(At(2, MainTank).X, Is.LessThan(-16));
        Assert.That(At(2, OffTank).Z * north, Is.LessThan(-6));
        Assert.That(PerRole.All.Where(r => !r.IsTank()).All(r => At(2, r).X < -11 && At(2, r).Z * north > 11), Is.True);
        Assert.That(Vector3.Distance(At(3, MainTank), At(3, state.SharedSentence)), Is.LessThan(3));
        Assert.That(Vector3.Distance(At(3, MainTank), At(3, state.RestrainingOrderDps)), Is.GreaterThan(30));
        Assert.That(At(4, RegenHealer).Z, Is.Negative);
        Assert.That(At(4, ShieldHealer).Z, Is.Positive);
        Assert.That(At(4, state.RestrainingOrderDps).X, Is.LessThan(-2));
        Assert.That(At(4, OffTank).X, Is.GreaterThan(16));
        Assert.That(Number(5, 1).Z, Is.LessThan(-8));
        Assert.That(Number(5, 4).Z, Is.GreaterThan(11));
        Assert.That(Number(13, 1).Length(), Is.InRange(12f, 14f));
        Assert.That(Number(13, 4).Length(), Is.InRange(17f, 18f));
        Assert.That(Number(5, 1).Length(), Is.GreaterThan(18));
        Assert.That(Number(5, 4).Length(), Is.LessThan(18));
        Assert.That(Number(14, 4).Length(), Is.GreaterThan(18.5f));
        foreach (var number in new[] { 1, 2, 3, 4 })
            Assert.That(MathF.Abs(Number(15, number).X), Is.GreaterThan(17));
        foreach (var (check, first) in new[] { (6, 5), (7, 7), (8, 1) })
        {
            Assert.That(Number(check, first).X * odd, Is.GreaterThan(10));
            Assert.That(Number(check, first + 1).X * odd, Is.LessThan(-10));
            Assert.That(Number(check, first).Z * Number(check, first + 1).Z, Is.Negative);
            var radius = check == 6 ? 8 : check == 7 ? 6 : 3;
            foreach (var pool in TeaP3AlexanderPrimeScenario.WormholeSpots(state.PuddlesMirrored))
            {
                var inside = Enumerable.Range(1, 8).Where(n => Vector3.Distance(Number(check, n), pool) <= radius).ToArray();
                Assert.That(inside, Is.EqualTo(new[] { pool.X * odd > 0 ? first : first + 1 }), $"pool {pool}, wave {check - 5}");
            }
        }
        var marked = state.Enumerations.Order().ToArray();
        foreach (var role in new[] { MainTank, OffTank, marked[0] }) Assert.That(At(9, role).Z, Is.GreaterThan(4));
        foreach (var role in new[] { RegenHealer, ShieldHealer, marked[1] }) Assert.That(At(9, role).Z, Is.LessThan(-4));
        var free = TeaP3AlexanderPrimeState.Dps.Except(marked).ToArray();
        Assert.That(At(9, free[0]).X, Is.LessThan(-4));
        Assert.That(At(9, free[1]).X, Is.GreaterThan(4));
    }

    [Test]
    public void EveryJobGetsItsOwnVersionedGearAndNoStandaloneOverride()
    {
        Assert.That(CombatJobCatalog.Jobs.Count, Is.EqualTo(21));
        foreach (var job in CombatJobCatalog.Jobs)
        {
            uint[] roster = [21, 19, 24, 28, 20, 23, 25, job.JobId];
            var gear = CombatGear475.For(job.JobId, roster);
            Assert.That(gear.Sync, Is.EqualTo(CombatJobSync.Level80Item475V1));
            Assert.That(gear.Attributes.Level, Is.EqualTo(80));
            Assert.That(gear.Attributes.ItemLevel, Is.EqualTo(475));
            Assert.That(gear.Practice.JobId, Is.EqualTo((uint)job.JobId));
            Assert.That(gear.Practice.Level, Is.EqualTo(80));
            Assert.That(gear.Attributes.PartyBonusPercent, Is.EqualTo(5));
            Assert.That(CombatGear475.For(job.JobId, [job.JobId]).Attributes.PartyBonusPercent, Is.EqualTo(0));
            var preset = CombatSyncedJob.Preset80(job, roster, true);
            Assert.That(preset.Numeric.Level, Is.EqualTo(80));
            Assert.That(preset.Numeric.WeaponDamage, Is.EqualTo(100));
        }
        Assert.That(((ICombatEncounter90)new TeaP3AlexanderPrimeScenario()).Sync, Is.EqualTo(CombatJobSync.Standalone));
        Assert.That(((ICombatEncounter90)new TeaP3AlexanderPrimeScenario(true)).Sync, Is.EqualTo(CombatJobSync.Level80Item475V1));
    }
}
