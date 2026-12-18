using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1PureOfHeart;
using Move = AnoMech.Scenarios.Dragonsong.DragonsongFight.Move;

namespace AnoMech.Tests;

public sealed class DragonsongP1PrisonRecoveryTests
{
    private sealed class PrisonParty(int seed) : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var slots = new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(playerJob).ToArray();
            byte[] jobs = seed == 2411 ? [21, 19, 24, 28, 22, 34, 23, 25] : [21, 37, 24, 40, 22, 41, 31, 35];
            for (var i = 0; i < jobs.Length; i++)
                if (slots[i] is BotSlot) slots[i] = new BotSlot(PartyPresets.Standard[i] with { ClassJob = jobs[i] });
            return slots;
        }
    }

    [TestCase(2411, true)]
    [TestCase(4025, true)]
    [TestCase(2411, false)]
    [TestCase(4025, false)]
    public void PureOfHeartUsesLiveCastAndWoundedParty(int seed, bool support)
    {
        var fake = FakeGame.Install();
        using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 22;
        fake.Timeline.Clock = () => game.Events.Elapsed;
        var scenario = new DragonsongP1PureOfHeartScenario();
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new PrisonParty(seed), 0, 0, seed));
        const float frame = 1f / 60;
        fake.Frame(frame, game.Tick);
        var world = game.World;
        var fight = new DragonsongFight("P1.5", [], []) { SourceOwnsActions = true, SourceOwnsP1Support = support };
        world.Numbers = fight;
        DragonsongFight.Clock(world, world.Events.Elapsed);
        var presses = new List<(Move Move, int Job, float At)>();
        void Until(float at)
        {
            for (var i = 0; world.Events.Elapsed < at && i < 2400; i++)
            {
                fake.Frame(frame, game.Tick);
                var now = world.Events.Elapsed;
                fight.PressDue(world, _ => true, (bot, move, boss, _) =>
                {
                    Assert.That(boss?.Casting.ActionId, Is.EqualTo(25316u));
                    if (move == Move.HealerField && bot.ClassJob == 28 && now < 35.8f) return false;
                    presses.Add((move, bot.ClassJob, now));
                    return true;
                });
            }
            Assert.That(world.Events.Elapsed, Is.GreaterThanOrEqualTo(at));
        }
        Until(3.9f);
        Assert.That(world.Children.OfType<SimEnemy>().Any(e => e.Casting.ActionId == 25316), Is.False);
        Until(4.7f);
        var cast = world.Children.OfType<SimEnemy>().Single(e => e.Casting.ActionId == 25316).Casting;
        Assert.That(cast.IsCasting, Is.True);
        Assert.That(cast.Total, Is.EqualTo(35.2f).Within(.05f));
        Assert.That(cast.Progress * cast.Total, Is.EqualTo(.6f).Within(.1f));
        Assert.That(fight.SoilReserved(world), Is.EqualTo(support && seed == 2411));
        Until(9.6f);
        var whm = world.Party.Get(PartyRole.RegenHealer)!;
        var shield = world.Party.Get(PartyRole.ShieldHealer)!;
        foreach (var member in world.Party.ActiveMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth;
        float? Medica() => fight.NextGroupHealSlot(world, whm, 124, 1.92f, 15f);
        Assert.That(Medica(), Is.Null, "Do not spend MP on a full party.");
        var patient = fake.BattleCharas.ActorAt(shield.Proxy!.Slot)!;
        patient.Health = shield.MaxHealth / 3;
        shield.SetExactShieldDisplay(fight, () => shield.MaxHealth);
        Assert.That(Medica(), Is.Null, "Count already confirmed shields.");
        shield.ClearExactShieldDisplay(fight);
        var gathered = shield.Position;
        shield.SetPosition(whm.Position + new System.Numerics.Vector3(18, 0, 0));
        Assert.That(Medica(), Is.Null, "An out-of-range patient cannot justify the cast.");
        shield.SetPosition(gathered);
        Assert.That(fight.GroupHealApproaching(world, whm, 124), Is.EqualTo(support));
        var early = Medica();
        Assert.That(early.HasValue, Is.EqualTo(support));
        if (early is { } first)
        {
            Assert.That(Medica(), Is.EqualTo(first));
            fight.ConfirmGroupHealSlot(whm, fight.Phase, 124, first);
            Assert.That(Medica(), Is.Null);
        }
        Until(12f);
        Assert.That(Medica().HasValue, Is.EqualTo(support), "A remaining deficit needs another GCD.");
        Until(14.5f);
        Assert.That(Medica(), Is.Null, "Do not cast across the first bait departure.");
        patient.Health = shield.MaxHealth;
        Until(31f);
        foreach (var member in world.Party.ActiveMembers())
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth;
        Assert.That(fight.GroupHealApproaching(world, whm, 133), Is.False);
        foreach (var role in new[] { PartyRole.MeleeDpsA, PartyRole.MeleeDpsB })
        {
            var member = world.Party.Get(role)!;
            fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = member.MaxHealth / 3;
        }
        Assert.That(fight.GroupHealApproaching(world, whm, 133), Is.EqualTo(support));
        var slot = fight.NextGroupHealSlot(world, whm, 133, 1.92f, 20f);
        Assert.That(slot.HasValue, Is.EqualTo(support));
        if (slot is { } at)
        {
            Assert.That(fight.NextGroupHealSlot(world, whm, 133, 1.92f, 20f), Is.EqualTo(at));
            fight.ConfirmGroupHealSlot(whm, fight.Phase, 133, at);
            Assert.That(fight.NextGroupHealSlot(world, whm, 133, 1.92f, 20f), Is.Null);
        }
        Until(33f);
        Assert.That(fight.NextGroupHealSlot(world, whm, 124, 1.92f, 15f).HasValue, Is.EqualTo(support));
        Until(35f);
        Assert.That(fight.NextGroupHealSlot(world, shield, 186, 1.92f, 15f).HasValue, Is.EqualTo(support && seed == 2411));
        Until(37.5f);
        Assert.That(fight.NextGroupHealSlot(world, whm, 124, 1.92f, 15f), Is.Null);
        if (!support) { Assert.That(presses, Is.Empty); return; }
        var feint = presses.Single(p => p.Move == Move.Feint).At;
        Assert.That(feint, Is.EqualTo(seed == 4025 ? 16.4f : 21.7f).Within(.15f));
        Assert.That(feint + 10f, Is.GreaterThan(seed == 4025 ? 24.49f : 29.522f));
        Assert.That(presses.Single(p => p.Move == Move.Addle).At, Is.EqualTo(32.1f).Within(.15f));
        Assert.That(presses.Single(p => p.Move == Move.HealerField).At,
            Is.EqualTo(seed == 2411 ? 35.8f : 26.8f).Within(.15f));
        (Move, int)[] expected = seed == 2411
            ? [(Move.Feint, 34), (Move.Plenary, 24), (Move.Addle, 25), (Move.HealerField, 28)]
            : [(Move.Feint, 41), (Move.Plenary, 24), (Move.Addle, 35), (Move.MagickBarrier, 35),
                (Move.HealerField, 40), (Move.TankParty, 37)];
        Assert.That(presses.Select(p => (p.Move, p.Job)), Is.EquivalentTo(expected));
    }
}
