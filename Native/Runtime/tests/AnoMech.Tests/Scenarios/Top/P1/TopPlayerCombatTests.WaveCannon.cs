using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed partial class TopPlayerCombatTests
{
    [Test]
    public void ReaperPartyCoversBothWaveCannonStacks() =>
        CheckWaveCannonCoverage(TopControlDuty.P6);

    [Test, Explicit("Carry the real party cooldowns through Blind Faith and both Wave Cannons.")]
    public void ReaperPartyCarriesP5CooldownsThroughBothWaveCannonStacks() =>
        CheckWaveCannonCoverage(TopControlDuty.P5);

    private static void CheckWaveCannonCoverage(string opening)
    {
        using var session = new Session(39, TopRun.BeetleHealth, opening, countdown: true);
        var game = session.Game;
        var run = session.Run;
        var party = game.World.Party;
        var seats = party.FilledSlots().ToDictionary(s => s.member, s => s.role);
        var hits = new List<EnemyDamageConfirmation>();
        var failures = new List<string>();
        game.PartyMemberKilled += (role, cause, _, _) => failures.Add($"{session.CombatTime:F2} {role} {cause}");
        game.MechanicFailed += issue => failures.Add($"{session.CombatTime:F2} {issue}");
        game.World.EnemyDamageConfirmed += batch =>
        {
            foreach (var hit in batch.Where(h => h.ActionId is ActionId.WaveCannonProtean or ActionId.WaveCannonWildCharge))
            {
                hits.Add(hit);
                TestContext.Progress.WriteLine($"{run.P6!.Elapsed:F2} {hit.ActionId} {seats[hit.Target.Actor]} " +
                    $"raw={hit.BeforeMitigation} absorbed={hit.ShieldAbsorbed} HP={hit.HealthBefore}->{hit.HealthAfter}");
            }
        };
        var reprisal = new List<bool>();
        var margins = new Dictionary<PartyRole, float>();
        for (var frame = 0; frame < 500 * 20 && !game.Paused && failures.Count == 0; ++frame)
        {
            session.Frames(1);
            if (run.P6 is not { Opened: true } phase) continue;
            if (phase.Elapsed >= 132) break;
            if (reprisal.Count == 0 && phase.Elapsed >= 88.7f)
            {
                var boss = run.Boss!;
                reprisal.Add(boss.HasStatusFromAnySource(CombatEnemyAreaMitigation.Status));
                var numbers = game.World.Numbers!;
                var charge = numbers.Hit(TopActions.WaveCannonWildCharge, boss)!.Value;
                foreach (var (member, role) in seats.Where(s => !s.Value.IsTank()))
                {
                    Assert.That(member.HasStatusFromAnySource(1362), Is.True, $"Divine Veil on {role}");
                    var upper = IncomingDamage.UpperEstimate(member, boss, charge, DamageKind.Magic, 88.84f - phase.Elapsed, numbers);
                    margins[role] = member.Health + member.ConfirmedShieldHp - upper;
                }
            }
            if (reprisal.Count == 1 && phase.Elapsed >= 122.35f)
                reprisal.Add(run.Boss!.HasStatusFromAnySource(CombatEnemyAreaMitigation.Status));
        }
        TestContext.Progress.WriteLine("Defenses " + string.Join(" ", session.Runtime.RotationTrace
            .Where(r => r.ActionId is 7535 or 3540 or 43 or 30 or 188 or 16538 or 7405 or 7549 or 7560)
            .Select(r => $"{r.At:F2}/{r.Job}/{r.ActionId}")));
        Assert.That(failures, Is.Empty);
        Assert.That(run.P6?.Elapsed, Is.GreaterThanOrEqualTo(132));
        Assert.That(reprisal, Is.EqualTo(new[] { true, true }));
        Assert.That(margins, Has.Count.EqualTo(6));
        Assert.That(margins.Values, Is.All.Positive, string.Join(", ", margins));
        foreach (var (member, role) in seats)
        {
            var received = hits.Where(h => h.Target.Actor == member).ToArray();
            Assert.That(member.IsAlive(), Is.True, role.ToString());
            if (role.IsTank()) continue; // Hallowed Ground suppresses immune hit receipts.
            Assert.That(received.Select(h => h.ActionId), Is.EqualTo(new[] {
                ActionId.WaveCannonProtean, ActionId.WaveCannonWildCharge,
                ActionId.WaveCannonProtean, ActionId.WaveCannonWildCharge }), role.ToString());
            Assert.That(received.All(h => !h.Protected && h.HealthAfter > 0), Is.True, role.ToString());
            Assert.That(received[1].ShieldAbsorbed, Is.GreaterThanOrEqualTo(party.Get(PartyRole.OffTank)!.MaxHealth / 10));
        }
        Assert.That(session.Runtime.Capture().jobModels.Where(m => !string.IsNullOrEmpty(m.failure)), Is.Empty);
    }
}
