using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top;

namespace AnoMech.Tests;

public sealed partial class TopPlayerCombatTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void Level90NpcRaiseHonorsTheCurrentDeathAndDecline(bool declined)
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.StackChasesFire,
            countdown: true, delegatePlayer: false);
        Plugin.Config.AiHealingPriority = 3;
        var party = session.Game.World.Party;
        var corpse = (AnoMech.Core.SimObjects.SimPartyNpc)party.Get(PartyRole.CasterDps)!;
        var injured = party.Get(PartyRole.MeleeDpsB)!;
        injured.ApplyDamage(injured.Health / 5, 7);
        corpse.OnKilled(false);
        var life = corpse.LifeRevision;
        if (declined) corpse.DeclinedAutoRaiseLife = life;
        for (var i = 0; i < 160 && corpse.ConfirmedResurrectionLife == null; ++i) session.Frames(1);
        Assert.That(session.CombatTime, Is.GreaterThan(0));
        if (declined)
        {
            Assert.That(corpse.LifeRevision, Is.EqualTo(life));
            Assert.That(corpse.ResurrectionPending, Is.False);
            Assert.That(corpse.ConfirmedResurrectionLife, Is.Null);
        }
        else Assert.That(corpse.ConfirmedResurrectionLife, Is.EqualTo(life + 1));
    }

    [Test]
    public void MechanicsOnlyTopDoesNotAuthorizeNpcRaise()
    {
        using var session = new Session(health: null, opening: TopControlDuty.StackChasesFire);
        Assert.That(((ICombatEncounter90)session.Run).Sync, Is.EqualTo(CombatJobSync.Standalone));
        Assert.That(session.Runtime.RaiseEncounter90, Is.Null);
    }

    [Test]
    public void ScholarSpendsTheOpeningStacksAndStillCoversBothMechanics()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.StackChasesFire, countdown: true);
        var party = session.Game.World.Party;
        var scholar = party.Get(PartyRole.ShieldHealer)!;
        var whiteMage = party.Get(PartyRole.RegenHealer)!;
        var hits = new Dictionary<Guid, CombatResolutionResult>();
        var deaths = new List<PartyRole>();
        session.Game.PartyMemberKilled += (role, _, _, _) => deaths.Add(role);
        for (var i = 0; i < 2100 && !session.Game.Paused; i += 4)
        {
            session.Frames(4);
            foreach (var hit in session.Runtime.Results)
                if ((hit.SourceEntityId == scholar.EntityId || hit.SourceEntityId == whiteMage.EntityId) && hit.HealthAfter < hit.HealthBefore)
                    hits.TryAdd(hit.ExecutionId, hit);
        }
        var actions = session.Runtime.RotationTrace.Where(r => r.Actor == scholar.EntityId).Select(r => r.Key).ToArray();
        var drains = hits.Values.Count(h => h.SourceEntityId == scholar.EntityId && h.ActionId == 167);
        TestContext.Out.WriteLine($"Through {session.CombatTime:F1}s, Scholar dealt {hits.Values.Where(h => h.SourceEntityId == scholar.EntityId).Sum(h => h.AppliedDelta)} " +
            $"and White Mage dealt {hits.Values.Where(h => h.SourceEntityId == whiteMage.EntityId).Sum(h => h.AppliedDelta)}. Energy Drains landed {drains} times.");
        Assert.That(session.CombatTime, Is.InRange(105, 105.5));
        Assert.That(deaths, Is.Empty);
        Assert.That(actions, Does.Contain("DISSIPATION"));
        Assert.That(actions, Does.Contain("AETHERFLOW"));
        Assert.That(actions.TakeWhile(key => key != "AETHERFLOW").Count(key => key == "ENERGY_DRAIN"), Is.EqualTo(3));
        Assert.That(drains, Is.GreaterThanOrEqualTo(5));
        Assert.That(actions, Does.Contain("WHISPERING_DAWN"));
        Assert.That(actions, Does.Contain("SACRED_SOIL"));
        Assert.That(actions, Does.Contain("INDOMITABILITY"));
    }

    [TestCase(22)]
    [TestCase(24)]
    public void CriticallyWoundedTeammateReceivesDirectHealingDuringLoopDowntime(byte playerJob)
    {
        using var session = new Session(job: playerJob, health: TopRun.BeetleHealth, opening: TopControlDuty.StackChasesFire, countdown: true);
        var party = session.Game.World.Party;
        var patient = party.Get(PartyRole.CasterDps)!;
        var healers = playerJob == 24 ? new[] { session.Game.Player!.EntityId } :
            new[] { party.Get(PartyRole.RegenHealer)!.EntityId, party.Get(PartyRole.ShieldHealer)!.EntityId };
        session.Frames(1080);
        Assert.That(session.CombatTime, Is.InRange(54, 54.5));
        Assert.That(patient.Health, Is.GreaterThan(patient.MaxHealth / 8));
        patient.ApplyDamage(patient.Health - patient.MaxHealth / 8, 7);
        var before = patient.Health;
        var canWait = ((ICombatEncounter90)session.Run).RecoveryCanWait(patient);
        var previous = session.Runtime.Results.Select(r => r.ExecutionId).ToHashSet();
        var received = new HashSet<uint>();
        for (var i = 0; i < 93; ++i)
        {
            session.Frames(1);
            foreach (var hit in session.Runtime.Results.Where(h => healers.Contains(h.SourceEntityId) &&
                h.TargetEntityId == patient.EntityId && h.HealthAfter > h.HealthBefore && !previous.Contains(h.ExecutionId)))
                received.Add(hit.ActionId);
        }
        Assert.That(canWait, Is.False);
        Assert.That(received.Any(id => id is 140 or 3570 or 16531 or 135 or 120 or 189 or 185 or 190 or 7434), Is.True,
            $"{before} -> {patient.Health} ({string.Join(',', received)})");
    }
}
