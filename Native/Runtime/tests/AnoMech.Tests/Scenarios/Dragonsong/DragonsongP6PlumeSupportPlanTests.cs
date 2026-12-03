using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;

namespace AnoMech.Tests;

public sealed class DragonsongP6PlumeSupportPlanTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private DragonsongFight fight = null!;
    private SimPartyNpc Whm => game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(m => m.ClassJob == 24);
    private SimPartyNpc Pld => game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(m => m.ClassJob == 19);
    private SimPartyNpc War => game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(m => m.ClassJob == 21);
    private void Start(bool continuous = false, bool selected = true, bool wroth = false, int seed = 1)
    {
        fake = FakeGame.Install();
        game = new Game { GodMode = true };
        fake.BattleCharas.Player.ClassJob = 22;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        DragonsongP6ScenarioBase block = wroth ? new DragonsongP6WrothFlamesScenario() : new DragonsongP6TouchdownScenario();
        game.ZoneIn(block.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(continuous ? new DragonsongRun([block]) : block,
            new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }, 0, 0, seed));
        fake.Frame(.05f, game.Tick);
        fight = DragonsongFight.Of(game.World)!;
        fight.SourceOwnsActions = true; fight.SourceOwnsP6Healing = selected;
        foreach (var member in game.World.Party.AllMembers()) member.SetPosition(Vector3.Zero);
    }
    [TearDown] public void Stop() => game?.Dispose();
    private void Clock(float time) { DragonsongFight.Clock(game.World, time); game.Events.Tick(0); }
    private DragonsongFight.P6SupportEntry Entry(SimCharacter owner, float time, string key)
    { Clock(time); return fight.PlannedP6Support(game.World, owner, out _).Single(e => e.Step.Key == key); }
    private static CombatJobActionMetadata Metadata(uint id) => CombatJobNativeData.LoadEmbedded().Action(id)!;

    [TestCase(false)] [TestCase(true)]
    public void WrothRotatesBothTankCooldownsAfterTheFirstPlume(bool continuous)
    {
        Start(continuous, wroth: true);
        var veil = Entry(Pld, 71f, "wroth-tank-party");
        var reprisal = Entry(War, 73f, "wroth-reprisal");
        Assert.That(veil.Action, Is.EqualTo(3540));
        Assert.That(reprisal.Action, Is.EqualTo(7535));
        Assert.That(fight.PlannedP6Support(game.World, Pld, out _).Any(e => e.Step.Key == "wroth-reprisal"), Is.False);
    }

    [TestCase(false)] [TestCase(true)]
    public void PlumePlanStartsAtTheCurrentBlockAndReservesLaterTankCooldowns(bool continuous)
    {
        Start(continuous);
        Clock(107);
        Assert.That(fight.PlannedP6Support(game.World, Whm, out _), Is.Empty);
        var rows = JsonSerializer.SerializeToElement(fight.P6SupportSnapshot).GetProperty("Entries").EnumerateArray().ToArray();
        Assert.That(rows.Where(e => e.GetProperty("Key").GetString()!.StartsWith("plume2-")).Count(), Is.EqualTo(6));
        Assert.That(rows.Where(e => e.GetProperty("Key").GetString()!.StartsWith("plume2-")).Any(e =>
            e.GetProperty("Action").GetUInt32() is 17 or 44 or 7531 or 30 or 43), Is.False,
            "Plume cannot consume the later Major/Rampart or dual-dive immunity reservation");
        Assert.That(rows.Single(e => e.GetProperty("Key").GetString() == "whm-bell").GetProperty("State").GetString(), Is.EqualTo("Missed"));
        Assert.That(Entry(Pld, 115, "plume2-pld-bulwark").Action, Is.EqualTo(22));
        Assert.That(Entry(War, 117.5f, "plume2-war-bloodwhetting").Action, Is.EqualTo(25751));
        Assert.That(fight.P6NextPlannedHit(game.World), Is.EqualTo(119.16f + DragonsongActions.HallowedPlume.Timing.DamageDelay - 117.5f).Within(.001));
    }

    [TestCase(false, 19u, "plume2-pld-benison", 109f)]
    [TestCase(true, 19u, "plume2-pld-benison", 109f)]
    [TestCase(false, 21u, "plume2-war-aquaveil", 114f)]
    [TestCase(true, 21u, "plume2-war-aquaveil", 114f)]
    public void TargetedSupportKeepsTheActualTankRatherThanTheHealer(bool continuous, uint job, string key, float at)
    {
        Start(continuous);
        var expected = job == 19 ? Pld : War;
        expected.AiEnabled = false; // A recipient does not have to be AI controlled.
        var entry = Entry(Whm, at, key);
        Assert.That(entry.Recipient!.Actor, Is.SameAs(expected));
        Assert.That(fight.TryP6SupportTarget(game.World, Whm, entry, Metadata(entry.Action), out var target), Is.True);
        Assert.That(target, Is.SameAs(expected));
        Assert.That(target, Is.Not.SameAs(Whm));
    }

    [TestCase("range")] [TestCase("death")] [TestCase("phase")] [TestCase("context")]
    public void SubmittedSupportCannotRetargetAfterRecipientOrContextChanges(string failure)
    {
        Start();
        var entry = Entry(Whm, 109, "plume2-pld-benison");
        var metadata = Metadata(entry.Action);
        bool Valid() => fight.TryP6SupportTarget(game.World, Whm, entry, metadata, out var target) && ReferenceEquals(target, Pld);
        var ticket = fight.ReserveP6Support(game.World, entry, 0, Valid);
        Assert.That(ticket, Is.Not.Null);
        if (failure == "range") { Whm.SetPosition(new Vector3(-20, 0, 0)); Pld.SetPosition(new Vector3(20, 0, 0)); }
        if (failure == "death") { game.GodMode = false; Pld.Die(27945); Assert.That(Pld.Dead, Is.True); }
        if (failure == "phase") game.World.Numbers = DragonsongNumbers.For("P6", fight);
        if (failure == "context") game.World.SetDamageContext("new-block");
        Assert.That(ticket!.Current(), Is.False);
        fight.ResolveP6Support(game.World, ticket, false, () => false, () => false);
        Assert.That(entry.State, Is.EqualTo(DragonsongFight.P6SupportState.Missed));
        Assert.That(entry.Recipient!.Actor, Is.SameAs(Pld));
        Assert.That(entry.ConfirmedAt, Is.Null);
    }

    [Test]
    public void EarlyPldShieldWindowEndsBeforeTheActualFortyYardSplit()
    {
        Start();
        var shield = Entry(Whm, 109, "plume2-pld-benison");
        Assert.That(shield.Step.Until, Is.LessThan(DragonsongP6State.Wings2CastAt + .2f));
        Assert.That(shield.Step.From + .8f + 15f, Is.GreaterThan(DragonsongP6State.Wings2At));
        Whm.SetPosition(new Vector3(-20, 0, 2)); Pld.SetPosition(new Vector3(20, 0, 2));
        Assert.That(fight.TryP6SupportTarget(game.World, Whm, shield, Metadata(shield.Action), out _), Is.False);
        Assert.That(shield.State, Is.EqualTo(DragonsongFight.P6SupportState.Planned), "An out-of-range attempt never counts as a command receipt");
        Clock(110.6f); fight.PlannedP6Support(game.World, Whm, out _);
        Assert.That(shield.State, Is.EqualTo(DragonsongFight.P6SupportState.Missed));
    }

    [TestCase(false)] [TestCase(true)]
    public void UnselectedOrUnownedPlanCannotSubmitTargetedPlumeSupport(bool unowned)
    {
        Start(selected: unowned);
        if (unowned) fight.SourceOwnsActions = false;
        Clock(109);
        Assert.That(fight.PlannedP6Support(game.World, Whm, out _), Is.Empty);
    }

    [TestCase(1)] [TestCase(7)] [TestCase(42)]
    public void EarlierBellUsesTheActualPublishedPathAndSurvivesAllFourImpactTimes(int seed)
    {
        Start(wroth: true, seed: seed);
        Whm.SetPosition(new Vector3(-12, 0, 0));
        var bell = Entry(Whm, 64.2f, "whm-bell");
        Assert.That(bell.Step.From, Is.EqualTo(63.8f));
        Assert.That(bell.Step.From + 20f, Is.GreaterThan(DragonsongFight.P6AkhMornImpacts().Last() + 1f));
        var rule = CombatGroundEffectRules.Embedded.Placement("WHM", 25862, 90)!;
        Assert.That(fight.CurrentP6SupportPath(game.World).Count, Is.EqualTo(4));
        Assert.That(fight.TryP6GroundPosition(game.World, Whm, rule, out var point), Is.True);
        Assert.That(Vector3.Distance(Whm.Proxy!.Position, point), Is.LessThanOrEqualTo(rule.PlacementRange));
        Assert.That(fight.CurrentP6SupportPath(game.World).All(p => Vector3.Distance(game.World.Coordinates.ToGlobal(p), point) + 2 <= rule.HealingRadius), Is.True);
    }
}
