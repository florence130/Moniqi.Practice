using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;

namespace AnoMech.Tests;

public sealed class DragonsongP6PlumeTankSeatTests
{
    private sealed class TankParty(byte main, byte off) : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var slots = new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(playerJob).ToArray();
            slots[0] = new BotSlot(PartyPresets.Standard[0] with { ClassJob = main });
            slots[1] = new BotSlot(PartyPresets.Standard[1] with { ClassJob = off });
            return slots;
        }
    }

    private Game game = null!;
    private FakeGame fake = null!;
    private DragonsongFight fight = null!;
    private SimCharacter whm = null!;
    private void Start(IPartyProvider party, byte playerJob, bool continuous)
    {
        fake = FakeGame.Install();
        game = new Game { GodMode = true };
        fake.BattleCharas.Player.ClassJob = playerJob;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var block = new DragonsongP6TouchdownScenario();
        game.ZoneIn(block.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(continuous ? new DragonsongRun([block]) : block, party, 0, 0, 1));
        fake.Frame(.05f, game.Tick);
        fight = DragonsongFight.Of(game.World)!;
        fight.SourceOwnsActions = fight.SourceOwnsP6Healing = true;
        foreach (var actor in game.World.Party.AllMembers()) actor.SetPosition(Vector3.Zero);
        whm = game.World.Party.Get(PartyRole.RegenHealer)!;
    }

    [TearDown] public void Stop() => game?.Dispose();

    private IReadOnlyList<DragonsongFight.P6SupportEntry> At(float time)
    {
        DragonsongFight.Clock(game.World, time);
        game.Events.Tick(0);
        return fight.PlannedP6Support(game.World, whm, out _);
    }

    private DragonsongFight.P6SupportEntry Check(float time, string key, uint action, PartyRole seat, uint job)
    {
        var entry = At(time).Single(e => e.Step.Key == key);
        var tank = game.World.Party.Get(seat)!;
        Assert.That(entry.Action, Is.EqualTo(action));
        Assert.That(entry.RecipientJob, Is.EqualTo(job));
        Assert.That(entry.Recipient!.Actor, Is.SameAs(tank));
        var metadata = CombatJobNativeData.LoadEmbedded().Action(action)!;
        Assert.That(fight.TryP6SupportTarget(game.World, whm, entry, metadata, out var target), Is.True);
        Assert.That(target, Is.SameAs(tank));
        return entry;
    }

    [TestCase(19, 32, 3636u, 7393u)]
    [TestCase(32, 21, 44u, 25751u)]
    [TestCase(21, 37, 16148u, 25758u)]
    [TestCase(21, 19, 22u, 25746u)]
    public void PlumeDefenseBelongsToTheBaitingTank(int main, int off, uint defense, uint shortAction)
    {
        Start(new TankParty((byte)main, (byte)off), 22, false);
        var tank = game.World.Party.Get(PartyRole.OffTank)!;
        void CheckSelf(float at, string key, uint action)
        {
            At(at);
            var entry = fight.PlannedP6Support(game.World, tank, out _).Single(e => e.Step.Key == key);
            Assert.That(entry.Action, Is.EqualTo(action));
            Assert.That(entry.Recipient!.Actor, Is.SameAs(tank));
        }
        CheckSelf(42f, "plume1-pld-rampart", 7531);
        CheckSelf(49f, "plume1-pld-holy-sheltron", shortAction);
        CheckSelf(115f, "plume2-pld-bulwark", defense);
        CheckSelf(117.5f, "plume2-pld-holy-sheltron", shortAction);
    }

    [Test]
    public void BothPlumesFollowTankSeats([Values(19, 21, 32, 37)] int main, [Values(19, 21, 32, 37)] int off)
    {
        Start(new TankParty((byte)main, (byte)off), 22, false);
        Check(40.5f, "plume1-pld-benison", 7432, PartyRole.OffTank, (uint)off);
        Check(46f, "plume1-war-aquaveil", 25861, PartyRole.MainTank, (uint)main);
        Check(109f, "plume2-pld-benison", 7432, PartyRole.OffTank, (uint)off);
        Check(112f, "plume2-war-benison", 7432, PartyRole.MainTank, (uint)main);
        Check(114f, "plume2-war-aquaveil", 25861, PartyRole.MainTank, (uint)main);
    }

    [TestCase(32)] [TestCase(37)]
    public void DefaultPlayerTankKeepsFrozenRecipientUntilJobChanges(int job)
    {
        Start(new LocalPartyProvider(), (byte)job, true);
        var entry = Check(46f, "plume1-war-aquaveil", 25861, PartyRole.MainTank, (uint)job);
        Assert.That(entry.Recipient!.Actor, Is.SameAs(game.World.Party.Player));
        var ticket = fight.ReserveP6Support(game.World, entry, 0);
        Assert.That(ticket, Is.Not.Null);
        Assert.That(ticket!.Current(), Is.True);
        fake.BattleCharas.Player.ClassJob = 21;
        Assert.That(ticket.Current(), Is.False);
        Assert.That(entry.Recipient.Actor, Is.SameAs(game.World.Party.Player));
    }

    [Test]
    public void InvalidMainSeatCannotBorrowWarriorFromOffTank()
    {
        Start(new TankParty(22, 21), 22, false);
        Check(40.5f, "plume1-pld-benison", 7432, PartyRole.OffTank, 21);
        Assert.That(At(46f).Any(e => e.Step.Key == "plume1-war-aquaveil"), Is.False);
    }
}
