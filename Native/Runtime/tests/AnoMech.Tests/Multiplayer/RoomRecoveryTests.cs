using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class RoomRecoveryTests
{
    [Test]
    public void PriorityIsMonotonicAndNeverLowersAnEncounterDeadline()
    {
        Assert.That(Enumerable.Range(0, 5).Select(tier => PartyRecovery.Threshold(tier, .70m)),
            Is.EqualTo(new[] { .70m, .75m, .82m, .89m, .95m }));
        Assert.That(Enumerable.Range(0, 5).All(tier => PartyRecovery.Threshold(tier, .97m) == .97m), Is.True);
        Assert.That(new uint[] { 24, 28, 33, 40 }.Select(job => PartyHealerRaise.RaiseId(job)),
            Is.EqualTo(new uint[] { 125, 173, 3603, 24287 }));
    }

    private const PartyRole Patient = PartyRole.OffTank;

    [Test]
    public void AnIdleRaiseIsReassignedWithoutCrossingPullsOrLives()
    {
        var turn = new MultiplayerManager.RaiseTurn();
        var pull = Guid.NewGuid();
        var one = new RoomRaiseAssignment(PartyRole.RegenHealer, 0, Patient, 1);
        var two = new RoomRaiseAssignment(PartyRole.ShieldHealer, 0, Patient, 1);
        Assert.That(turn.Choose(pull, Patient, 1, 10, true, [one, two]), Is.Null);
        Assert.That(turn.Choose(pull, Patient, 1, 14, true, [one, two]), Is.EqualTo(one));
        Assert.That(turn.Choose(pull, Patient, 1, 16, true, [one, two]), Is.EqualTo(one));
        Assert.That(turn.Choose(pull, Patient, 1, 19, true, [one, two]), Is.EqualTo(two));
        Assert.That(turn.Choose(pull, Patient, 1, 24, true, [one, two]), Is.Null);
        Assert.That(turn.Choose(pull, Patient, 1, 25, false, [two]), Is.EqualTo(two));
        Assert.That(turn.Choose(pull, Patient, 1, 26, false, [one]), Is.EqualTo(one));
        Assert.That(turn.Choose(pull, Patient, 3, 27, true, [one with { Death = 3 }]), Is.Null);
        Assert.That(turn.Choose(Guid.NewGuid(), Patient, 1, 40, true, [one]), Is.Null);
    }

    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(false, true, true)]
    [TestCase(true, true, true)]
    [TestCase(false, false, false, 3)]
    [TestCase(true, false, false, 3)]
    [TestCase(false, true, true, 3)]
    [TestCase(true, true, true, 3)]
    public void AutomaticHealerTreatsThenOffersOneResurrectionToAHumanGuest(bool eden, bool guestHealer,
        bool simultaneous = false, int priority = 4)
    {
        var duty = ProjectRoomDuty.All.Single(d => d.Id == (eden ? "fru.full" : "dragonsong.combat90"));
        var peers = new List<PlayerSeat> { new(Patient, false) };
        if (guestHealer) peers.Add(new(PartyRole.RegenHealer, true));
        static SimCharacter Body(TestClient c) => c.Game.World.Party.Get(Patient)!;
        var inputs = new List<(double At, int Client, Action<TestClient> Input)>();
        long death = 0;
        uint injury = 0, secondInjury = 0;
        double? recoveredAt = null;
        for (int i = 0; i <= peers.Count; ++i)
        {
            for (int tick = 1; tick < 398; tick++) inputs.Add((tick * .1, i, c => c.Multiplayer.PeerCombatRuntime!.Tick()));
            inputs.Add((39.9, i, c => c.Multiplayer.PeerCombatRuntime!.Dispose()));
        }
        inputs.Add((19.05, 0, c =>
        {
            var target = Body(c);
            Assert.That(c.Multiplayer.IsRemoteRecipient(target), Is.True);
            if (guestHealer)
                foreach (var bot in c.Game.World.Party.ActiveMembers().OfType<SimPartyNpc>()
                    .Where(b => b.Role != PartyRole.RegenHealer && PartyHealerRaise.RaiseId(b) != 0))
                    bot.AiEnabled = false;
            using var exposure = c.ExposeToHit(target);
            var enemy = c.Game.World.Children.OfType<SimEnemy>().First(b => b.IsAlive() && b.Targetable);
            Assert.That(target.ApplyDamage(target.Health * 8 / 10, 40000, source: enemy), Is.Positive);
            injury = target.Health;
        }));
        inputs.Add((25.05, 0, c =>
        {
            var target = Body(c);
            var actions = c.Fake.BattleCharas.ActionEffects.Where(e =>
                e.Effect.Targets?.Any(t => t.Id.Id == target.GameObjectId.Id) == true).Select(e => e.Effect.ActionId).ToArray();
            var trace = string.Join(",", actions) + "\n" + string.Join("\n", c.Log.Warnings.TakeLast(6));
            Assert.That(target.Health, Is.GreaterThan(injury), trace);
            if (guestHealer)
                Assert.That(c.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>()
                    .Any(m => m.Results.Any(r => r.Healing && r.AppliedDelta > 0)), Is.True, trace);
            using var exposure = c.ExposeToHit(target);
            if (simultaneous)
            {
                var tank = c.Game.Player!;
                using var tankExposure = c.ExposeToHit(tank);
                var enemy = c.Game.World.Children.OfType<SimEnemy>().First(b => b.IsAlive() && b.Targetable);
                var hit = tank.Health * 8 / 10;
                var impact = c.Game.World.PrepareEnemyDamageAbsorption?.Invoke(tank, tank.ConfirmedShieldHp + hit);
                var execution = Guid.NewGuid();
                Assert.That(impact, Is.Not.Null);
                Assert.That(impact!.IsCurrent(), Is.True);
                Assert.That(impact.Commit(execution), Is.True);
                Assert.That(tank.ApplyDamage(impact.HealthDamage, 40000, source: enemy, executionId: execution), Is.EqualTo(hit));
                impact.Confirm(execution);
                Assert.That(PartyRecovery.Critical(tank), Is.True);
                secondInjury = tank.Health;
            }
            Assert.That(c.Game.Kill((ISimPartyMember)target, "room recovery"), Is.True);
            death = target.LifeRevision;
        }));
        if (simultaneous)
            for (int tick = 251; tick < 350; ++tick)
            {
                var at = tick * .1;
                inputs.Add((at, 0, c =>
                {
                    if (c.Game.Player!.Health > secondInjury) recoveredAt ??= at;
                }));
            }
        inputs.Add((35.05, 1, c =>
        {
            var offers = c.StreamTaken.Select(t => t.Message).OfType<ResurrectionOfferMessage>()
                .Where(m => m.Role == Patient && m.Seconds > 0).ToList();
            Assert.That(offers, Has.Count.EqualTo(1));
            if (simultaneous)
            {
                var offerAt = c.StreamTaken.First(t => t.Message == offers[0]).At;
                Assert.That(recoveredAt, Is.Not.Null.And.LessThanOrEqualTo(offerAt + .1),
                    "The only automated healer must stabilize the surviving tank before the raise offer.");
            }
            Assert.That(Body(c).Dead, Is.True);
            Assert.That(c.Multiplayer.DecideLocalResurrection(offers[0].Id, true), Is.True);
        }));
        for (int i = 0; i <= peers.Count; ++i)
            inputs.Add((39.65, i, c =>
            {
                Assert.That(Body(c).IsAlive(), Is.True);
                Assert.That(Body(c).LifeRevision, Is.EqualTo(death + 1));
                Assert.That(Body(c).Health, Is.Positive);
            }));
        inputs.Add((40, 0, c => c.Game.Reset()));
        static byte Job(TestClient c) => c.Seat switch { PartyRole.RegenHealer => 24, Patient => 21, _ => 19 };
        var sheets = eden ? null : new DelegatedManualTests();
        try
        {
            sheets?.InstallNativeSheets();
            var run = MultiplayerRun.Play(duty.Create().GetType(), 0, 2026, new(PartyRole.MainTank, false),
                peers, roomDuty: duty, immortal: true, publishDuty: true, timeout: 45, inputs: inputs, configure: c =>
                {
                    c.Config.AiHealingPriority = c.IsHost ? priority : 0;
                    c.Fake.BattleCharas.Player.ClassJob = Job(c);
                    c.Fake.BattleCharas.Player.MaxMana = c.Fake.BattleCharas.Player.Mana = 10000;
                    if (eden) c.Fake.BattleCharas.Player.Level = 100;
                    c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                    c.Do(() =>
                    {
                        var runtime = new ClientCombatRuntime(c.Game);
                        if (c.IsHost) c.Multiplayer.AssistedDragonsongInput = runtime.ActForAssistedSeat;
                    });
                }, inLobby: eden ? null : c => c.Multiplayer.SelectRoomJob(Job(c)));
            var trace = string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Lines)
                .Where(l => l.Contains("Resurrection") || l.Contains("WARN")).TakeLast(12));
            Assert.That(run.Failure, Is.Null, trace);
            Assert.That(run.InputsLeft, Is.Zero, trace);
            Assert.That(run.Relay.Rejected, Is.Empty);
        }
        finally { sheets?.RestoreNativeSheets(); }
    }
}
