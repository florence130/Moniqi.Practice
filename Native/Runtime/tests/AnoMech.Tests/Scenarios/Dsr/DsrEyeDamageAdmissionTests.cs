using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrEyeDamageAdmissionTests
{
    [Test, Combinatorial]
    public void OriginalEyeUsesActualAttackerStatusWithProtectionParity(
        [Values(false, true)] bool protectedPractice, [Values(false, true)] bool player,
        [Values(0x3141u, 0x3142u)] uint eyeOid,
        [Values(CombatDamageCategory.Direct, CombatDamageCategory.AutoAttack, CombatDamageCategory.Ground)] CombatDamageCategory category)
    {
        using var f = new Fixture(protectedPractice);
        var source = player ? f.Game.World.Party.Player! : f.Game.World.Party.Get(0)!;
        var target = f.Eye(eyeOid); ushort required = eyeOid == 0x3141 ? (ushort)2749 : (ushort)2748;
        var before = f.Fake.Timeline.Rows.Count;
        var denied = f.Scenario.QuoteOutgoingDamage(source, target, 7, category);
        Assert.That(denied.State, Is.EqualTo(CombatDamageAdmissionState.Denied));
        Assert.That(denied.PermitInstance, Is.Null);
        Assert.That(denied.PolicyKey, Does.Contain(f.Game.World.DamageContext.RunEpoch.ToString("N")));
        Assert.That(denied.PolicyKey, Does.EndWith(eyeOid == 0x3141 ? "LeftEyeP4" : "RightEyeP4"));
        Assert.That(f.Fake.Timeline.Rows.Count, Is.EqualTo(before), "A permission quote must not emit damage or native acknowledgement.");
        source.AddStatus(required == 2748 ? (ushort)2749 : (ushort)2748, 20);
        Assert.That(f.Scenario.QuoteOutgoingDamage(source, target, 7, category).State, Is.EqualTo(CombatDamageAdmissionState.Denied));
        var permit = source.AddStatus(required, 20)!;
        var allowed = f.Scenario.QuoteOutgoingDamage(source, target, 7, category);
        Assert.That(allowed.State, Is.EqualTo(CombatDamageAdmissionState.Allowed));
        Assert.That(allowed.PermitInstance, Is.SameAs(permit));
        Assert.That(allowed.PermitRevision, Is.EqualTo(permit.Revision));
        Assert.That(allowed.PolicyKey, Is.EqualTo(denied.PolicyKey));
        Assert.That(target.Health, Is.EqualTo(target.MaxHealth * (eyeOid == 0x3142 ? .5 : 1)), "The policy itself cannot change native HP.");
    }

    [Test, Combinatorial]
    public void PeriodicPermissionsRemainExplicitlyUnresolvedWithOrWithoutTheBuff(
        [Values(0x3141u, 0x3142u)] uint eyeOid, [Values(false, true)] bool buff,
        [Values(CombatDamageCategory.PeriodicApplication, CombatDamageCategory.PeriodicTick, CombatDamageCategory.Pet)] CombatDamageCategory category)
    {
        using var f = new Fixture(true);
        var source = f.Game.World.Party.Get(0)!;
        var permit = buff ? source.AddStatus(eyeOid == 0x3141 ? (ushort)2749 : (ushort)2748, 20) : null;
        var quote = f.Scenario.QuoteOutgoingDamage(source, f.Eye(eyeOid), 7, category);
        Assert.That(quote.State, Is.EqualTo(CombatDamageAdmissionState.Unresolved));
        Assert.That(quote.PermitInstance, Is.SameAs(permit));
        Assert.That(quote.Reason, Does.Contain(category == CombatDamageCategory.Pet ? "cannot inherit" : "snapshot-versus-tick"));
    }

    [Test]
    public void RuleFlagsSameOidStandInsAndUnrelatedNpcSourcesCannotSubstituteForTheActualContract()
    {
        using var f = new Fixture(true);
        var source = f.Game.World.Party.Get(0)!; var eye = f.Eye(0x3141);
        f.Scenario.Encounter.ObserveStatus(0, 2749, 1, 20);
        Assert.That(f.Scenario.QuoteOutgoingDamage(source, eye, 7, CombatDamageCategory.Direct).State, Is.EqualTo(CombatDamageAdmissionState.Denied));
        var other = f.Game.World.SpawnEnemy(new EnemySpawnConfig(0x3141, Level: 90))!;
        Assert.That(f.Scenario.QuoteOutgoingDamage(source, other, 7, CombatDamageCategory.Direct), Is.SameAs(CombatDamageAdmissionDecision.Allowed));
        Assert.That(f.Scenario.QuoteOutgoingDamage(other, eye, 7, CombatDamageCategory.Direct), Is.SameAs(CombatDamageAdmissionDecision.Allowed),
            "Nonparty encounter/orb feedback is outside outgoing party-soul restrictions.");
        eye.Despawn();
        Assert.That(f.Scenario.QuoteOutgoingDamage(source, eye, 7, CombatDamageCategory.Direct), Is.SameAs(CombatDamageAdmissionDecision.Allowed));
        var notRunning = new DsrScenario(DsrStart.P4Eyes);
        Assert.That(notRunning.QuoteOutgoingDamage(source, other, 7, CombatDamageCategory.Direct), Is.SameAs(CombatDamageAdmissionDecision.Allowed));
    }

    [TestCase("refresh")] [TestCase("remove")] [TestCase("replace")] [TestCase("expire")] [TestCase("generation")]
    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("transition")]
    public void SharedQuoteBecomesStaleWhenItsActualPermitOrStageChanges(string change)
    {
        using var f = new Fixture(true);
        if (change == "transition") while (f.Scenario.Encounter.Time < 18) f.Frame();
        var source = f.Game.World.Party.Get(0)!; var eye = f.Eye(0x3141);
        var permit = source.AddStatus(2749, 20)!;
        var transport = new OwnedWorldCombatTransport(f.Game.World, Guid.NewGuid(), () => 1, () => true, () => true)
        {
            DamageAdmissionPolicy = (attacker, target, action, category) => f.Game.ActiveScenario is DsrScenario current
                ? current.QuoteOutgoingDamage(attacker, target, action, category) : CombatDamageAdmissionDecision.Allowed
        };
        Assert.That(transport.TryBind(source, out var sourceToken) && transport.TryBind(eye, out _), Is.True);
        transport.TryBind(eye, out var targetToken);
        var quote = transport.QuoteDamage(sourceToken!, targetToken!, 7, CombatDamageCategory.Direct);
        Assert.That(quote.Decision.PermitInstance, Is.SameAs(permit));
        Assert.That(transport.DamageQuoteCurrent(quote), Is.True);
        if (change == "refresh") permit.Reapply(20, 0);
        else if (change == "expire") permit.Tick(21);
        else if (change is "remove" or "replace")
        {
            source.RemoveStatus(2749);
            if (change == "replace") source.AddStatus(2749, 20);
        }
        else if (change == "generation") f.Game.World.SetDamageContext("P4Eyes");
        else if (change == "leave") { f.Game.Leave(); f.Frame(); }
        else if (change == "transition")
        {
            foreach (var original in f.Game.World.Children.OfType<SimEnemy>().Where(actor => actor.BNpcBaseId is 0x3141 or 0x3142).ToArray())
                original.ApplyDamage(original.Health, 7, "both original eyes complete");
            f.Frame(); f.Frame();
            Assert.That(f.Scenario.CurrentPhaseId, Is.EqualTo(nameof(DsrStart.P4Rescue)));
        }
        else { f.Game.StartScenario(new(new DsrScenario(change == "restart" ? DsrStart.P4Eyes : DsrStart.P3Nidhogg), new LocalPartyProvider(), null, 0, 8)); f.Frame(); }
        Assert.That(transport.DamageQuoteCurrent(quote), Is.False);
        Assert.Throws<InvalidOperationException>(() => transport.ApplyAdmittedDamage(quote, 100, Guid.NewGuid()));
        if (change is not ("jump" or "restart" or "leave" or "transition"))
        {
            var fresh = transport.QuoteDamage(sourceToken!, targetToken!, 7, CombatDamageCategory.Direct);
            Assert.That(fresh.Decision, Is.Not.EqualTo(quote.Decision));
            Assert.That(transport.DamageQuoteCurrent(fresh), Is.True);
        }
    }

    private sealed class Fixture : IDisposable
    {
        internal FakeGame Fake { get; } = FakeGame.Install();
        internal Game Game { get; } = new();
        internal DsrScenario Scenario { get; }
        internal Fixture(bool protectedPractice)
        {
            Game.GodMode = protectedPractice;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.BattleCharas.Player.ClassJob = 24;
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
            Scenario = new DsrScenario(DsrStart.P4Eyes, () => protectedPractice);
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        }
        internal void Frame() => Fake.Frame(.025f, Game.Tick);
        internal SimEnemy Eye(uint oid) => Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == oid);
        public void Dispose() => Game.Dispose();
    }
}
