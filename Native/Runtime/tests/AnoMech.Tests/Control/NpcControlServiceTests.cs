using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class NpcControlServiceTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void RecommendedJobsMatchFirstRunAndSavedJobsTakePriority(bool eden)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        fake.BattleCharas.Player.ClassJob = 22;
        game.ZoneIn(eden ? AnoMech.Scenarios.Fru.FruZone.Instance : AnoMech.Scenarios.Dragonsong.DragonsongZone.Instance, SessionMode.Local);
        fake.Frame(.04f, game.Tick);
        var service = new NpcControlService(game, () => true);
        var preview = service.PartySetup();
        int[] recommended = eden ? [32, 19, 24, 28, 30, 22, 31, 25] : [21, 19, 24, 28, 22, 34, 23, 25];
        int player = eden ? 5 : 4;
        int[] Actual()
        {
            var roster = (eden ? service.CreateEncounterParty() : service.CreateLocalParty(true)).Roster(22);
            Assert.That(roster[player], Is.TypeOf<PlayerSlot>());
            return roster.Select(s => s is BotSlot bot ? (int)bot.Preset.ClassJob : 22).ToArray();
        }
        Assert.That(preview.Select(s => s.job), Is.EqualTo(recommended));
        Assert.That(Actual(), Is.EqualTo(recommended));
        recommended[6] = 38;
        service.SetPartySetup(new() { dutyId = eden ? "fru" : "dragonsong", playerJob = 22, role = player, partyJobs = recommended });
        Assert.That(Actual(), Is.EqualTo(recommended));
        Assert.That(service.PartySetup().Select(s => s.job), Is.EqualTo(recommended));
    }

    [Test]
    public void CapturedDsrPartyUsesTheSameRosterBeforeNativeAttributeActivation()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        game.ZoneIn(AnoMech.Scenarios.Dragonsong.DragonsongZone.Instance, SessionMode.Local);
        fake.Frame(.1f, game.Tick);
        var service = new NpcControlService(game, () => true);
        fake.BattleCharas.Player.ClassJob = 24;
        service.Configure((int)PartyRole.MeleeDpsB, "sam-605");
        var fixedParty = service.CreateLocalParty(selectedDsr90: true).Roster(22);
        Assert.That(fixedParty[4], Is.TypeOf<PlayerSlot>());
        Assert.That(((BotSlot)fixedParty[5]!).Preset.ClassJob, Is.EqualTo(20));
        Assert.That(((BotSlot)service.CreateLocalParty().Roster(24)[5]!).Preset.ClassJob, Is.EqualTo(34));
    }

    [Test]
    public void ChosenJobsFollowDragonsongSeatSwapsAndProtectThePlayer()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        fake.BattleCharas.Player.ClassJob = 34;
        game.ZoneIn(AnoMech.Scenarios.Dragonsong.DragonsongZone.Instance, SessionMode.Local);
        fake.Frame(.04f, game.Tick);
        var service = new NpcControlService(game, () => true);
        service.ConfigurePlayerRole((int)PartyRole.CasterDps);
        var seats = service.PartySetup();
        var jobs = seats.Select(s => s.job).ToArray();
        Assert.That(seats[7].player, Is.True);
        jobs[5] = 35;
        jobs[6] = 38;
        var command = new Moniqi.Control.Protocol.ControlCommand { dutyId = "dragonsong", playerJob = 34, role = 7,
            partyJobs = jobs, dancePartnerSeat = -2 };
        service.SetPartySetup(command);
        var swapped = service.CreateLocalParty(true);
        Assert.That(((BotSlot)swapped.Roster(34)[5]!).Preset.ClassJob, Is.EqualTo(35));
        Assert.That(swapped.Roster(34)[7], Is.TypeOf<PlayerSlot>());
        service.ConfigurePlayerRole(-1);
        var home = service.CreateLocalParty(true);
        Assert.That(home.Roster(34)[5], Is.TypeOf<PlayerSlot>());
        Assert.That(((BotSlot)home.Roster(34)[7]!).Preset.ClassJob, Is.EqualTo(35));
        Assert.That(home.DancePartnerSeat, Is.EqualTo(-2));
    }

    [TestCase(PartyRole.MeleeDpsA)]
    [TestCase(PartyRole.MeleeDpsB)]
    public void EdenSavedMeleeFollowsTheBlackMageSeatSwap(PartyRole seat)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        fake.BattleCharas.Player.ClassJob = 25;
        game.ZoneIn(AnoMech.Scenarios.Fru.FruZone.Instance, SessionMode.Local);
        fake.Frame(.04f, game.Tick);
        var service = NpcControlService.For(game);
        service.ConfigurePlayerRole((int)seat);
        var preview = service.PartySetup();
        Assert.That(preview[(int)seat].player, Is.True);
        Assert.That(preview[(int)seat].choices, Is.EqualTo(new[] { 25 }));
        Assert.That(preview[7].choices, Does.Contain(34));
        Assert.That(preview[7].choices, Does.Not.Contain(25));
        var jobs = preview.Select(s => s.job).ToArray();
        jobs[7] = 34;
        service.SetPartySetup(new() { dutyId = "fru", playerJob = 25, role = (int)seat, partyJobs = jobs });
        Assert.That(((BotSlot)service.CreateEncounterParty().Roster(25)[7]!).Preset.ClassJob, Is.EqualTo(34));
        service.ConfigurePlayerRole(-1);
        var restored = service.CreateEncounterParty().Roster(25);
        Assert.That(restored[7], Is.TypeOf<PlayerSlot>());
        Assert.That(((BotSlot)restored[(int)seat]!).Preset.ClassJob, Is.EqualTo(34));
        Assert.That(service.PartySetup()[(int)seat].job, Is.EqualTo(34));
    }

    private static IEnumerable<TestCaseData> DpsSeats =>
        from job in new byte[] { 20, 22, 30, 34, 39, 41, 23, 31, 38, 25, 27, 35, 42 }
        from seat in new[] { PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps }
        select new TestCaseData(job, seat);

    [TestCaseSource(nameof(DpsSeats))]
    public void FixedDpsPartyKeepsTheSameJobsAcrossSeatsAndRestarts(byte job, PartyRole seat)
    {
        var (fake, game, service) = Ready(); using var owner = game;
        fake.BattleCharas.Player.ClassJob = job;
        var provider = new LocalPartyProvider { FixedDpsParty = true };
        var automatic = provider.Roster(job);
        var chosen = provider with { RoleOverride = seat };
        var roster = service.Wrap(chosen).Roster(job);
        var jobs = roster.Select(slot => slot is PlayerSlot ? job : ((BotSlot)slot!).Preset.ClassJob).ToArray();
        Assert.That(jobs.Take(4), Is.EqualTo(new byte[] { 21, 19, 24, 28 }));
        Assert.That(roster.Count(s => s is PlayerSlot), Is.EqualTo(1));
        Assert.That(roster[(int)seat], Is.TypeOf<PlayerSlot>());
        Assert.That(jobs.Distinct().Count(), Is.EqualTo(8));
        Assert.That(jobs.Skip(4).Select(j => AnoMech.Core.Combat.CombatJobCatalog.Find(j)!.Role),
            Is.EquivalentTo(new[] { "melee", "melee", "ranged", "caster" }));
        Assert.That(roster.OfType<BotSlot>(), Is.EquivalentTo(automatic.OfType<BotSlot>()));
        Assert.That((provider with { RoleOverride = PartyRole.MainTank }).Roster(job), Is.EqualTo(automatic));
        game.World.SeatParty(automatic);
        var player = game.World.Party.Player;
        game.World.SeatParty(roster);
        game.World.SeatParty(service.Wrap(chosen).Roster(job));
        var party = game.World.Party;
        Assert.That(party.Get(seat), Is.SameAs(player));
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            var member = party.GetByJobSeat(role);
            if (automatic[(int)role] is PlayerSlot) Assert.That(member, Is.SameAs(player));
            else Assert.That(((SimPartyNpc)member!).ClassJob, Is.EqualTo(((BotSlot)automatic[(int)role]!).Preset.ClassJob));
        }
        fake.BattleCharas.Player.ClassJob = job == 25 ? (byte)34 : (byte)25;
        game.World.SeatParty(chosen.Roster(fake.BattleCharas.Player.ClassJob));
        Assert.That(party.PlayerRole, Is.EqualTo(seat));
        Assert.That(party.AllMembers().OfType<SimPartyNpc>().Any(bot => bot.ClassJob == fake.BattleCharas.Player.ClassJob), Is.False);
    }

    [TestCase("P1", true)] [TestCase("P1", false)]
    [TestCase("P2", true)] [TestCase("P2", false)]
    public void CrossSeatCasterLeadsTheOpeningPull(string phase, bool localCaster)
    {
        var (fake, game, _) = Ready(); using var owner = game;
        fake.BattleCharas.Player.ClassJob = localCaster ? (byte)25 : (byte)22;
        var seat = localCaster ? PartyRole.MeleeDpsA : PartyRole.CasterDps;
        var provider = new LocalPartyProvider { FixedDpsParty = true, RoleOverride = seat };
        game.World.SeatParty(provider.Roster(fake.BattleCharas.Player.ClassJob));
        fake.Frame(.1f, game.Tick);
        game.World.Numbers = AnoMech.Scenarios.Dragonsong.DragonsongNumbers.For(phase);
        var fight = AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)!;
        var caster = game.World.Party.Get(PartyRole.MeleeDpsA)!;
        Assert.That(caster.Proxy!.ClassJob, Is.EqualTo(25));
        var pulls = 0;
        fight.WaitForOpeningCast(game.World, () => pulls++);
        fight.OpeningCastStarted(game.World, caster, AnoMech.Scenarios.Dragonsong.DragonsongFight.OpeningSpell(25), 3f);
        game.Events.Tick(2.9f);
        Assert.That(pulls, Is.Zero);
        game.Events.Tick(.15f);
        Assert.That(pulls, Is.EqualTo(1));
    }

    [Test]
    public void EveryStandardJobCanBeSelectedInItsRoleAndRetainsAWeaponPreset()
    {
        var (_,game,service)=Ready(); using var owner=game;
        var choices=service.Describe();
        Assert.That(choices,Has.Length.EqualTo(21));
        Assert.That(choices.Select(c=>c.classJob).Distinct().Count(),Is.EqualTo(21));
        Assert.That(choices.Any(c=>c.classJob==36),Is.False);
        foreach(var choice in choices)
        {
            var role=choice.roleFamily switch {"tank"=>0,"healer"=>2,"melee"=>4,"ranged"=>6,_=>7};
            service.Configure(role,choice.id,choice.classJob);
            var roster=service.CreateLocalParty().Roster(28);
            var selected=(BotSlot)roster[role]!;
            Assert.That(selected.Preset.ClassJob,Is.EqualTo(choice.classJob));
            Assert.That(selected.Preset.MainHand,Is.GreaterThan(0),choice.name);
            Assert.That(roster[3],Is.TypeOf<PlayerSlot>());
            Assert.Throws<InvalidOperationException>(()=>service.Configure(role==0?4:0,choice.id));
            Assert.That(((BotSlot)service.CreateLocalParty().Roster(28)[role]!).Preset,Is.EqualTo(selected.Preset));
        }
    }

    [Test]
    public void EmptyRosterReservesOnlyTheExplicitPlayerSeat()
    {
        var (fake, game, service) = Ready(); using var owner = game;
        fake.BattleCharas.Player.ClassJob = 20;
        service.ConfigurePlayerRole((int)PartyRole.MeleeDpsB);
        Assert.That(game.World.Party.AllMembers(), Is.Empty);
        service.Configure((int)PartyRole.MeleeDpsA, "sam-605");
        Assert.Throws<InvalidOperationException>(() => service.Configure((int)PartyRole.MeleeDpsB, "nin-605"));
        var roster = service.CreateLocalParty().Roster(20);
        Assert.That(((BotSlot)roster[(int)PartyRole.MeleeDpsA]!).Preset.ClassJob, Is.EqualTo(34));
        Assert.That(roster[(int)PartyRole.MeleeDpsB], Is.TypeOf<PlayerSlot>());
    }

    [Test]
    public void PlayerSeatPreferenceAppliesOnNextRosterAndNeverConvertsCurrentPlayer()
    {
        var (fake,game,service)=Ready(); using var owner=game;
        Assert.That(service.PlayerRoleOverride,Is.EqualTo(-1));
        Assert.That(service.CreateLocalParty().Roster(28)[3],Is.TypeOf<PlayerSlot>());
        game.World.SeatParty(service.CreateLocalParty().Roster(28));
        var player=game.World.Party.Player;
        for(var seat=0;seat<8;seat++)
        {
            service.ConfigurePlayerRole(seat);
            var roster=service.CreateLocalParty().Roster(28);
            Assert.That(roster.Count(s=>s is PlayerSlot),Is.EqualTo(1));
            Assert.That(roster[seat],Is.TypeOf<PlayerSlot>());
            Assert.That(game.World.Party.Player,Is.SameAs(player));
        }
        service.ConfigurePlayerRole(0);
        Assert.Throws<InvalidOperationException>(()=>service.Configure(0,"pld-af1"));
        Assert.Throws<InvalidOperationException>(()=>service.Configure(3,"whm-af1"));
        service.ConfigurePlayerRole(-1);
        Assert.That(service.CreateLocalParty().Roster(28)[3],Is.TypeOf<PlayerSlot>());
        Assert.Throws<ArgumentOutOfRangeException>(()=>service.ConfigurePlayerRole(8));
        service.ConfigurePlayerRole(0);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),service.CreateLocalParty(),null,0,17));
        fake.Frame(1f/60,game.Tick);
        Assert.That(game.World.Party.Player!.Role,Is.EqualTo(PartyRole.MainTank));
        Assert.That(game.World.Party.AllMembers().Count(m=>m is SimPlayer),Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(()=>service.ConfigurePlayerRole(0));
        Assert.That(fake.BattleCharas.Player.ClassJob,Is.EqualTo(28));
    }
    private static (FakeGame Fake, Game Game, NpcControlService Service) Ready()
    {
        var fake = FakeGame.Install();
        var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 28;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local);
        fake.Frame(1f / 60, game.Tick);
        return (fake, game, new(game, () => true));
    }

    [Test]
    public void OpeningSelectionUsesOneRosterProviderAndPreservesPlayerAndEmptySeats()
    {
        var (fake, game, service) = Ready(); using var owner = game;
        var change = service.Configure(0, "pld-af1");
        Assert.That(change.IsObserved, Is.True);
        Assert.That(change.RequiresNativeReadback, Is.False);
        Assert.That(fake.BattleCharas.Live, Is.Zero);
        var provider = service.Wrap(new LocalPartyProvider());
        var roster = provider.Roster(28);
        Assert.That(roster[0], Is.EqualTo(new BotSlot(PartyPresets.Standard[1])));
        Assert.That(roster[3], Is.TypeOf<PlayerSlot>());
        Assert.That(service.Describe().Single(p => p.id == "pld-af1").selectedRoles, Is.EquivalentTo(new[] { 0, 1 }));
        Assert.That(service.Wrap(new LocalPartyProvider { Solo = true }).Roster(28)[0], Is.Null);
        Assert.That(service.Wrap(new LocalPartyProvider { RoleOverride = PartyRole.MainTank }).Roster(28)[0], Is.TypeOf<PlayerSlot>());
        Assert.That(provider.Roster(28)[0], Is.EqualTo(roster[0]));
    }

    [Test]
    public void RefusedSelectionDoesNotMutateTheOpeningRoster()
    {
        var (_, game, service) = Ready(); using var owner = game;
        Assert.Throws<InvalidOperationException>(() => service.Configure(0, "whm-af1"));
        Assert.Throws<InvalidOperationException>(() => service.Configure(3, "whm-af1"));
        Assert.Throws<InvalidOperationException>(() => service.Configure(0, "pld-af1", 21));
        Assert.Throws<InvalidOperationException>(() => service.Configure(0, "unlisted"));
        Assert.Throws<ArgumentOutOfRangeException>(() => service.Configure(8, "pld-af1"));
        Assert.That(service.Wrap(new LocalPartyProvider()).Roster(28)[0], Is.EqualTo(new BotSlot(PartyPresets.Standard[0])));
    }

    [Test]
    public void ExistingBotIsRegeneratedThroughSpawnRatherThanChangingItsJobField()
    {
        var (fake, game, service) = Ready(); using var owner = game;
        game.World.SeatParty(new LocalPartyProvider().Roster(28));
        var before = (SimPartyNpc)game.World.Party.Get(0)!;
        var kept = (SimPartyNpc)game.World.Party.Get(7)!;
        before.SetPosition(new Vector3(4, 0, 5)); kept.SetPosition(new Vector3(8, 0, 9));
        before.AiEnabled = false;
        var oldSpawnCount = fake.Timeline.Rows.Count(row => row["kind"] == "spawn_doppel");
        var change = service.Configure(0, "pld-af1");
        var after = (SimPartyNpc)game.World.Party.Get(0)!;
        Assert.That(after, Is.Not.SameAs(before));
        Assert.That(before.Proxy, Is.Null);
        Assert.That(after.ClassJob, Is.EqualTo(19));
        Assert.That(after.AiEnabled, Is.False);
        Assert.That(after.Position, Is.EqualTo(new Vector3(4, 0, 5)));
        Assert.That(game.World.Party.Get(7), Is.SameAs(kept));
        Assert.That(kept.Position, Is.EqualTo(new Vector3(8, 0, 9)));
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "spawn_doppel"), Is.EqualTo(oldSpawnCount + 1));
        Assert.That(change.IsObserved, Is.False);
        var native = fake.BattleCharas.ActorAt(after.Proxy!.Slot)!;
        native.HasDrawObject = native.IsDrawObjectVisible = true;
        native.IsModelReady = true;
        Assert.That(change.IsObserved, Is.True);
        game.Leave(); fake.Frame(1f / 60, game.Tick);
        Assert.That(change.IsObserved, Is.False);
    }

    [Test]
    public void PendingSpawnCannotReportCompletionAndOldRunCannotBeReconfigured()
    {
        var (fake, game, service) = Ready(); using var owner = game;
        game.World.SeatParty(new LocalPartyProvider().Roster(28));
        fake.BattleCharas.PacketSpawnFrames = (2, 2);
        var change = service.Configure(0, "pld-af1");
        var bot = (SimPartyNpc)game.World.Party.Get(0)!;
        Assert.That(bot.PacketSpawnPending, Is.True);
        Assert.That(change.IsObserved, Is.False);
        for (int i = 0; i < 3; i++) fake.Frame(1f / 60, game.Tick);
        var native = fake.BattleCharas.ActorAt(bot.Proxy!.Slot)!;
        native.HasDrawObject = native.IsDrawObjectVisible = true;
        native.IsModelReady = true;
        Assert.That(change.IsObserved, Is.True);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), service.Wrap(new LocalPartyProvider()), null, 0, 17));
        fake.Frame(1f / 60, game.Tick);
        Assert.Throws<InvalidOperationException>(() => service.Configure(0, "war-af1"));
        Assert.That(change.IsObserved, Is.False);
    }

    [Test]
    public void OffThreadAndOutsideOwnedStayAreRejected()
    {
        var fake = FakeGame.Install(); using var game = new Game();
        Assert.Throws<InvalidOperationException>(() => new NpcControlService(game, () => false).Configure(0, "pld-af1"));
        Assert.Throws<InvalidOperationException>(() => new NpcControlService(game, () => true).Configure(0, "pld-af1"));
        Assert.Throws<InvalidOperationException>(() => new NpcControlService(game, () => false).ConfigurePlayerRole(0));
        Assert.Throws<InvalidOperationException>(() => new NpcControlService(game, () => true).ConfigurePlayerRole(0));
        var first = NpcControlService.For(game);
        Assert.That(NpcControlService.For(game), Is.SameAs(first));
        Assert.That(fake.BattleCharas.Live, Is.Zero);
    }

    [TestCase(false, false, false)]
    [TestCase(false, true, false)]
    [TestCase(true, false, true)]
    [TestCase(true, true, true)]
    public void CompletionRequiresModelStreamingButDoesNotRequireTheCameraToSeeTheBot(bool loaded, bool visible, bool observed)
    {
        var (fake, game, service) = Ready(); using var owner = game;
        game.World.SeatParty(new LocalPartyProvider().Roster(28));
        var change = service.Configure(0, "pld-af1");
        var bot = (SimPartyNpc)game.World.Party.Get(0)!;
        var native = fake.BattleCharas.ActorAt(bot.Proxy!.Slot)!;
        native.HasDrawObject = true;
        native.IsDrawObjectVisible = visible;
        native.IsModelReady = loaded;
        Assert.That(change.IsObserved, Is.EqualTo(observed));
        Assert.That(native.IsDrawObjectVisible, Is.EqualTo(visible));
        Assert.That(native.IsModelReady, Is.EqualTo(loaded));
        native.HasDrawObject = false;
        Assert.That(change.IsObserved, Is.False);
    }

    [Test]
    public void LoadedOffscreenBotStillRequiresOriginalNameJobSeatAndOwnedStay()
    {
        var (fake, game, service) = Ready(); using var owner = game;
        game.World.SeatParty(new LocalPartyProvider().Roster(28));
        var change = service.Configure(0, "pld-af1");
        var bot = (SimPartyNpc)game.World.Party.Get(0)!;
        var native = fake.BattleCharas.ActorAt(bot.Proxy!.Slot)!;
        native.HasDrawObject = native.IsModelReady = true;
        native.IsDrawObjectVisible = false;
        Assert.That(change.IsObserved, Is.True);
        var expectedName = native.Name;
        native.Name = "wrong actor";
        Assert.That(change.IsObserved, Is.False);
        native.Name = expectedName;
        native.ClassJob = 21;
        Assert.That(change.IsObserved, Is.False);
        native.ClassJob = 19;
        Assert.That(change.IsObserved, Is.True);
        game.World.SeatParty(new LocalPartyProvider().Roster(28));
        Assert.That(change.IsObserved, Is.False);
    }
}
