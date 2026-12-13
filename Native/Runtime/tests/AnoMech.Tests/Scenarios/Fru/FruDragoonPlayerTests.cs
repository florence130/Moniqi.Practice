using AnoMech.Core.Combat.Player.Kits;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruDragoonPlayerTests
{
    [Test]
    public void JointFeintSlotsRetainTheRecordedCasterTimesAndOriginalOracle()
    {
        var actions = FruPartyProfile.Instance.Inputs(EdenPhase.Both).Where(input => input.Action == 7549)
            .Select(input => (input.Seat, input.TimeMs, input.Target));
        Assert.That(actions, Is.EqualTo(new[] { (PartyRole.MeleeDpsA, 69915, (int)EdenActor.JointOracle),
            (PartyRole.MeleeDpsB, 90405, (int)EdenActor.JointOracle) }));
    }

    [Test]
    public void ChaoticSpringUsesSnapshottedBuffsAndIndependentTickRolls()
    {
        var plain = FruDragoonPlayer.SpringSnapshot(1, 1, 0);
        var buffed = FruDragoonPlayer.SpringSnapshot(1, 1.1, .1);
        var normal = new AnoMech.Core.Combat.CombatHitRolls(.99m, .99m, 1m);
        Assert.That(FruDragoonPlayer.SpringDamage(plain, normal), Is.GreaterThan(0));
        Assert.That(FruDragoonPlayer.SpringDamage(buffed, normal), Is.GreaterThan(FruDragoonPlayer.SpringDamage(plain, normal)));
        Assert.That(FruDragoonPlayer.SpringDamage(plain, new(0, 0, 1m)), Is.GreaterThan(FruDragoonPlayer.SpringDamage(plain, normal)));
    }

    [Test]
    public void ContinuousPartyTimelineKeepsTwoMinuteDiveAtTheUsurperRaidBuffs()
    {
        var profile = FruPartyProfile.Instance;
        var phase = EdenPhase.Fatebreaker;
        var uptime = profile.TargetableWindows(phase);
        var bursts = profile.PartyBurstWindows(phase, profile.Inputs(phase), seat =>
            seat == PartyRole.MeleeDpsB ? (byte)22 : FruRecordedParty.JobFor(seat));
        var buffs = bursts.Select(t => new CombatCooldownPlanner.Window(t, t + 20)).ToArray();
        var uses = new List<double>();
        for (double ready = 4; ready < 350;)
        {
            var plan = CombatCooldownPlanner.Solve(ready, 120, uptime[^1].End, .8, 0, uptime, buffs, .25);
            uses.Add(plan.First);
            ready = plan.First + 120;
        }
        Assert.That(uses, Has.Count.EqualTo(3));
        Assert.That(uses[0], Is.InRange(4.8, 8.0));
        Assert.That(uses[1], Is.InRange(124.8, 130.0));
        Assert.That(uses[2] - profile.RecordedPhaseInterval(phase, EdenPhase.Usurper) / 1000d, Is.InRange(82.9, 90.0));
    }

    [Test]
    public void HealerKeepsRecordedHealWithinOneDecisionFrameWithoutDroppingThePrecedingGlare()
    {
        var glare = new CombatJobModelAction("GLARE_III", 25859, true, 1.49f, 2.49f, 400, default);
        var heal = new FruPartyProfile.Input(12690, PartyRole.RegenHealer, 16534, 0, 0);
        Assert.That(FruPartyCombat.FitsBeforeHealerAssignment(glare, heal, 10250, true), Is.True);
        Assert.That(FruPartyCombat.FitsBeforeHealerAssignment(glare, heal, 10500, true), Is.False);
        Assert.That(FruPartyCombat.FitsBeforeHealerAssignment(glare, heal, 11700, false), Is.False);
    }

    [Test]
    public void BothBranchesUseTheLevel100KitThroughDrakesbane()
    {
        var kit = new DragoonKit();
        uint previous = FruDragoonPlayer.Weaponskill(0, false, 0);
        Assert.That(previous, Is.EqualTo(75));
        foreach (var expected in new uint[] { 36955, 25772, 3556, 36952, 16479, 36954, 25771, 3554, 36952 })
        {
            uint next = FruDragoonPlayer.Weaponskill(previous, previous == 36952, previous == 16479 ? 18 : 0);
            var skill = kit.Find(next, 100)!;
            Assert.That(next, Is.EqualTo(expected));
            Assert.That(skill.ComboStarter || skill.ComboFrom.Contains(previous), Is.True);
            previous = next;
        }
        Assert.That(FruDragoonPlayer.Supports(22, 100), Is.True);
        Assert.That(FruDragoonPlayer.Supports(22, 90), Is.False);
        Assert.That(FruDragoonPlayer.Supports(35, 100), Is.False);
    }
}