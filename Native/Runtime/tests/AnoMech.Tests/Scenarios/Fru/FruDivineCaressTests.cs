using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruDivineCaressTests
{
    [Test]
    public void BurnishedGloryTicksUseTheConfirmedStatusAndTriggerThePlacedWhiteMageBell()
    {
        using var pull = FruOfflineParty.Start(1079);
        var game = Plugin.Game;
        var healer = game.World.Party.Get(PartyRole.RegenHealer)!;
        var damage = new List<AnoMech.Core.EnemyActions.EnemyDamageConfirmation>();
        var pulses = new List<(float Time, uint Healed)>();
        game.World.EnemyDamageConfirmed += batch => damage.AddRange(batch.Where(hit => hit.ActionId == 40170 && hit.Target.Actor == healer));
        FruPartyCombat.Of(game)!.ObserveSettlement = heal =>
        {
            if (heal.ActionId == 25863 && heal.AppliedDelta > 0) pulses.Add((game.Events.Elapsed, heal.AppliedDelta));
        };
        pull.Advance(155 * 25 - pull.Frame);
        var direct = damage.Last(hit => !hit.PeriodicApplication.HasValue);
        var ticks = damage.Where(hit => hit.PeriodicApplication == direct.ExecutionId).ToArray();
        Assert.That(ticks, Has.Length.EqualTo(5));
        Assert.That(ticks.Select(hit => hit.ExecutionId).Distinct().Count(), Is.EqualTo(5));
        Assert.That(ticks.All(hit => hit.GlobalSequence == direct.GlobalSequence && hit.TargetIndex == direct.TargetIndex), Is.True);
        var damaging = ticks.Where(hit => hit.HealthAfter < hit.HealthBefore && hit.WorldTime >= 141).ToArray();
        Assert.That(damaging, Is.Not.Empty);
        Assert.That(damaging.Any(tick => pulses.Any(pulse => pulse.Time >= tick.WorldTime && pulse.Time - tick.WorldTime < .25)), Is.True,
            "An actual HP loss after placement must produce an original ground heal before natural expiry.");
    }

    [Test]
    public void EarlyBreakNeedsConfirmationAndDispelDoesNotGrantAnAura()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        game.StartScenario(new FruEncounterScenario().CreateRun(1079));
        fake.Frame(.04f, game.Tick);
        var transport = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true) { JobSync = CombatJobSync.Level100Item735V1 };
        var healer = game.World.Party.Get(PartyRole.RegenHealer)!;
        var target = game.World.Party.Get(PartyRole.ShieldHealer)!;
        var other = game.World.Party.Get(PartyRole.MeleeDpsA)!;
        Assert.That(transport.TryBind(healer, out var source), Is.True);
        Assert.That(transport.TryBind(target, out var member), Is.True);
        List<SimCharacter> healed = [];
        Assert.That(transport.BeginDivineCaress(source!, 90, 30, 10000, (actor, _) => healed.Add(actor)), Is.False);
        Assert.That(transport.BeginDivineCaress(source!, 100, 30, 10000, (actor, _) => healed.Add(actor)), Is.True);
        Assert.That(transport.TryPrepareShield(member!, 10000, 4000, out var partial, out var reason), Is.True, reason);
        var first = Guid.NewGuid();
        Assert.That(transport.ConsumeShield(first, partial!, out reason), Is.True, reason);
        transport.ConfirmShieldConsumption(first, partial!);
        Assert.That(healed, Is.Empty);
        Assert.That(target.ConfirmedShieldHp, Is.EqualTo(6000));
        Assert.That(transport.TryPrepareShield(member!, 6000, 7000, out var rest, out reason), Is.True, reason);
        var second = Guid.NewGuid();
        Assert.That(transport.ConsumeShield(second, rest!, out reason), Is.True, reason);
        Assert.That(healed, Is.Empty);
        transport.ConfirmShieldConsumption(second, rest!);
        transport.ConfirmShieldConsumption(second, rest!);
        Assert.That(healed, Is.EqualTo(new[] { target }));
        other.RemoveStatus(3903, healer.GameObjectId);
        for (int i = 0; i < 265; i++) fake.Frame(.04f, game.Tick);
        Assert.That(healed.Count(a => a == target), Is.EqualTo(1));
        Assert.That(healed, Does.Not.Contain(other));
        Assert.That(healed, Does.Contain(healer), "An intact shield expires individually");
        transport.ClearExactShields();
    }

    [Test]
    public void FixedPartySurvivesTheFirstBleedWithAnActualShieldAndFollowup()
    {
        using var party = FruOfflineParty.Start(1079);
        System.Text.Json.JsonElement[] Members() => party.Capture().World.GetProperty("party").EnumerateArray().Select(row => row.GetProperty("actor")).ToArray();
        bool Has(System.Text.Json.JsonElement actor, int id) => actor.GetProperty("statuses").EnumerateArray().Any(s => s.GetProperty("StatusId").GetInt32() == id);
        party.Advance(2500 - party.Frame); // 100s on the world clock, before the hit.
        Assert.That(Members().All(m => Has(m, 3903) && m.GetProperty("ConfirmedShieldHp").GetUInt32() > 0), Is.True);
        // Passage applies at 100.56 on this seed, after the 100.0 checkpoint.
        party.Advance(2525 - party.Frame);
        Assert.That(Members().Count(m => Has(m, 1176)), Is.EqualTo(7));
        party.Advance(2610 - party.Frame);
        Assert.That(Members().Count(m => Has(m, 3904)), Is.GreaterThanOrEqualTo(5));
        var scholar = Plugin.Game.World.Party.Get(PartyRole.ShieldHealer)!;
        List<CombatResolutionResult> received = [];
        FruPartyCombat.Of(Plugin.Game)!.ObserveSettlement = hit =>
        {
            if (hit.ActionId == 37011 && hit.TargetEntityId == scholar.EntityId) received.Add(hit);
        };
        party.Advance(2990 - party.Frame); // All five bleed ticks have landed.
        Assert.That(received.Count, Is.EqualTo(5));
        Assert.That(received.All(hit => hit.NominalAmount > 8000), Is.True);
        Assert.That(received.Sum(hit => (long)hit.AppliedDelta), Is.GreaterThan(20000));
        Assert.That(Members().All(m => !m.GetProperty("Dead").GetBoolean()), Is.True);
        party.Advance(3040 - party.Frame);
        Assert.That(received.Count, Is.EqualTo(5), "The source timer must not add a second set of late ticks.");
    }
}
