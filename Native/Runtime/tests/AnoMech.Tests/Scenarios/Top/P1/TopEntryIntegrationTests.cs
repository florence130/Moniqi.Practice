using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Windows;
using Dalamud.Plugin.Services;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed class TopEntryIntegrationTests
{
    [Test]
    public void EquipmentPreviewAndSeatingIgnoreAnIncompatiblePreferenceAfterAJobChange()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(TopZone.Instance, SessionMode.Local);
        for (var frame = 0; frame < 4; ++frame) fake.Frame(.05f, game.Tick);
        var npcs = new NpcControlService(game, () => true);
        npcs.ConfigurePlayerRole((int)PartyRole.CasterDps);
        var preview = npcs.CreateLocalParty();
        foreach (var identity in CombatJobCatalog.Jobs)
        {
            var job = identity.JobId;
            var slots = preview.Roster(job);
            var dps = LocalPartyProvider.IsPracticeDps(job);
            var seat = dps ? PartyRole.CasterDps : PartyPresets.SkipRoleForJob(job);
            Assert.That(slots[(int)seat], Is.TypeOf<PlayerSlot>(), identity.Key);
            fake.BattleCharas.Player.ClassJob = (byte)job;
            Assert.That(npcs.PlayerRoleOverride, Is.EqualTo(dps ? (int)seat : -1), identity.Key);
            Assert.That(npcs.CreateLocalParty().Roster(job), Is.EqualTo(slots), identity.Key);
            var jobs = npcs.PartySetup().Select(s => s.job).ToArray();
            Assert.That(jobs.Distinct().Count(), Is.EqualTo(8), identity.Key);
            Assert.That(jobs[(int)seat], Is.EqualTo(job), identity.Key);
            Assert.That(jobs.Count(j => LocalPartyProvider.IsPracticeDps((uint)j)), Is.EqualTo(4), identity.Key);
        }
        fake.BattleCharas.Player.ClassJob = 21;
        npcs.ConfigurePlayerRole((int)PartyRole.OffTank);
        Assert.That(npcs.PartySetup()[(int)PartyRole.OffTank].player, Is.True);
        Assert.That(npcs.CreateLocalParty().Roster(24)[(int)PartyRole.RegenHealer], Is.TypeOf<PlayerSlot>());
        fake.BattleCharas.Player.ClassJob = 24;
        Assert.That(npcs.PlayerRoleOverride, Is.EqualTo(-1));
        Assert.That(npcs.PartySetup()[(int)PartyRole.RegenHealer].player, Is.True);

        var saved = npcs.Configure((int)PartyRole.PhysRangedDps, "", 31);
        Assert.That(saved.IsObserved, Is.True);
        Assert.That(npcs.Describe().Single(p => p.classJob == 31).selectedRoles,
            Is.EqualTo(new[] { (int)PartyRole.PhysRangedDps }));
        Assert.That(npcs.PartySetup()[(int)PartyRole.PhysRangedDps].job, Is.EqualTo(31));
        var next = (BotSlot)npcs.CreateLocalParty().Roster(24)[(int)PartyRole.PhysRangedDps]!;
        Assert.That(next.Preset.ClassJob, Is.EqualTo(31));
    }

    [Test]
    public void PluginRegistryPanelAndDesktopUseTheSameOpeningsAndRetryRecipe()
    {
        using var scope = new TestClient.RoomScope();
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 90;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 150000;
        fake.BattleCharas.Player.MaxMana = fake.BattleCharas.Player.Mana = 10000;
        using var game = new Game { ManualPulls = true };
        using var room = new MultiplayerManager();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Multiplayer), room);
        DalamudServices.Install(nameof(Plugin.ObjectTable), DispatchProxy.Create<IObjectTable, DalamudServices.NullService>());
        var registry = DutyRegistry.Local(game);
        using var runtime = new ClientCombatRuntime(game);
        var controls = new GameRuntimeControlAdapter(game, registry, combat: runtime);
        void Frames(int count)
        {
            for (var i = 0; i < count; i++) fake.Frame(.05f, delta => { game.Tick(delta); controls.Tick(); });
        }
        ControlOutcome? response = null;
        void Command(string action, string phase = "", int seed = 635, bool panel = false)
        {
            response = null;
            var request = new ControlCommand { action = action, dutyId = "top", phaseId = phase, seed = seed };
            if (panel) controls.BeginFromPanel(request, outcome => response = outcome);
            else controls.Begin(request, outcome => response = outcome);
            Frames(5);
            if (action != "pull") Assert.That(response?.Succeeded, Is.True, response?.Message ?? action);
        }

        var info = registry.Describe().Single(d => d.id == "top");
        Assert.That(info.name, Is.EqualTo("欧米茄绝境验证战"));
        var entries = PracticeEntry.Available(info);
        Assert.That(entries.Select(e => e.Id), Is.EqualTo(info.phases.Select(p => p.id)).And.Unique);
        Assert.That(entries.Select(e => e.Id), Is.EquivalentTo(new[]
        {
            TopControlDuty.Opening, TopControlDuty.StackChasesFire, TopControlDuty.FireChasesStack,
            TopControlDuty.PantokratorStack, TopControlDuty.PantokratorFire, TopControlDuty.Twins,
            TopControlDuty.Intermission, TopControlDuty.HelloWorld, TopControlDuty.Monitors, TopControlDuty.P4,
            TopControlDuty.P5, "TopRun.P5.Delta", "TopRun.P5.Sigma", "TopRun.P5.Omega", TopControlDuty.P6
        }));
        Assert.That(entries.All(e => !e.Label.Contains("伊甸") && !e.Label.Contains("龙诗")), Is.True);
        Assert.That(info.phases.Count(p => p.name.Contains("分摊追火")), Is.EqualTo(2));
        Assert.That(info.phases.Count(p => p.name.Contains("火追分摊")), Is.EqualTo(2));
        Assert.That(info.phases.Single(p => p.id == TopControlDuty.P5).strategy,
            Does.Contain("近禁 1").And.Contain("远禁 2").And.Contain("Standard"));
        Assert.That(info.phases.Single(p => p.id == TopControlDuty.P6).strategy,
            Does.Contain("MT 与 D3").And.Contain("莫古力"));
        Command("enter", TopControlDuty.PantokratorFire);
        Assert.That(controls.SelectedDuty()?.id, Is.EqualTo("top"));
        var preview = PracticeEntry.Selected(entries, controls.EntryPreview("top"));
        Assert.That(ClientBridgeWindow.EntryToConfirm(game, preview)?.Id, Is.EqualTo(TopControlDuty.PantokratorFire));
        Assert.That(runtime.Capture().profileScope, Does.Contain("635").And.Not.Contain("605"));
        Assert.That(game.CanPull, Is.False);
        Assert.Throws<InvalidOperationException>(() => Command("start", "TopRun.Unknown"));
        Assert.Throws<InvalidOperationException>(() => controls.Begin(
            new() { action = "setPracticeJob", playerLevel = 100, playerJob = 20 }, _ => Assert.Fail()));
        void LoadingArena() => fake.Zone.DelayLoad = true;
        game.OpeningPrepared += LoadingArena;
        response = null;
        controls.BeginFromPanel(new() { action = "start", dutyId = "top", phaseId = TopControlDuty.PantokratorFire, seed = 635 },
            outcome => response = outcome);
        Frames(5);
        Assert.That(game.Opening, Is.Not.Null);
        Assert.That(response, Is.Null, "A staged opening must not confirm equipment while the arena is still loading.");
        Assert.That(runtime.OwnsJobState, Is.False);
        game.OpeningPrepared -= LoadingArena;
        fake.Zone.DelayLoad = false;
        Frames(5);
        Assert.That(response?.Succeeded, Is.True, response?.Message);
        Assert.That(controls.LocalAi, Is.True);
        Assert.That(game.CanPull, Is.True);
        Assert.That(controls.SelectedPhase, Is.EqualTo(TopControlDuty.PantokratorFire));
        Command("pull", panel: true);
        Frames(290);
        Assert.That(game.ActiveScenario, Is.Null);
        Frames(8);
        Assert.That(response?.Succeeded, Is.True, response?.Message);
        var first = (TopRun)game.ActiveScenario!;
        Assert.That(first.Boss!.MaxHealth, Is.EqualTo(TopRun.BeetleHealth));
        Assert.That(first.Boss.Health, Is.LessThanOrEqualTo(TopRun.PantokratorHealth));
        Assert.That(first.Boss.Health, Is.GreaterThan(3_000_000));
        Assert.That(runtime.RoomPlayerModel, Is.Not.Null);
        first.Boss.ApplyDamage(uint.MaxValue, 75, source: game.Player);
        Frames(4);
        Assert.That(controls.SelectedPhase, Is.EqualTo(TopControlDuty.Twins));
        Assert.That(GameRuntimeControlAdapter.DutyComplete(first, SessionStatus.Succeeded), Is.False);
        uint? restoredMaximum = null;
        game.RunRetired += ended =>
        {
            if (ended.Scenario == first) restoredMaximum = fake.BattleCharas.Player.MaxHealth;
        };
        var previousModel = runtime.RoomPlayerModel;
        Command("returnToOpening", panel: true);
        Assert.That(game.Opening!.Parameters.Seed, Is.EqualTo(635));
        Assert.That(controls.SelectedPhase, Is.EqualTo(TopControlDuty.PantokratorFire));
        Assert.That(game.Opening.Parameters.Scenario, Is.Not.SameAs(first));
        Assert.That(restoredMaximum, Is.EqualTo(150000));
        Assert.That(runtime.RoomPlayerModel, Is.Not.Null.And.Not.SameAs(previousModel));
        Assert.That(fake.BattleCharas.Player.MaxHealth, Is.EqualTo(
            ((TopControlDuty)registry.Active!).PracticeEquipment(22)!.Practice.MaxHealth));
        Command("setPlayerAi");
        Command("jump", TopControlDuty.Twins, 889);
        Assert.That(game.Opening!.Parameters.Seed, Is.EqualTo(889));
        Assert.That(controls.LocalAi, Is.False, "Changing phase must respect manual control.");
        Command("restart", seed: 410);
        Assert.That(controls.SelectedPhase, Is.EqualTo(TopControlDuty.Twins));
        Assert.That(game.Opening!.Parameters.Seed, Is.EqualTo(410));
        var prepared = (TopRun)game.Opening.Parameters.Scenario;
        Assert.That(prepared.P5Strategy, Is.EqualTo(TopP5Strategy.Standard));
        Assert.That(controls.SelectTopP5Strategy(TopP5Strategy.Mlm), Is.True);
        Assert.That(Plugin.Config.TopP5Mlm, Is.True);
        Assert.That(game.Opening.Parameters.Scenario, Is.SameAs(prepared));
        Assert.That(game.Opening.Parameters.Seed, Is.EqualTo(410));
        Assert.That(prepared.P5Strategy, Is.EqualTo(TopP5Strategy.Mlm));
        foreach (var practice in TopP5Practice.All)
        {
            Assert.That(entries.Single(e => e.Id == practice.Id).Label, Does.Contain(practice.Name));
            Command("jump", practice.Id, panel: true);
            Assert.That(controls.SelectedPhase, Is.EqualTo(practice.Id));
            Assert.That(((TopRun)game.Opening!.Parameters.Scenario).P5Strategy, Is.EqualTo(TopP5Strategy.Mlm));
            Command("pull", panel: true);
            Assert.That(controls.SelectTopP5Strategy(TopP5Strategy.Standard), Is.False);
            Frames(303);
            Assert.That(controls.SelectedPhase, Is.EqualTo(practice.Id));
            var selected = (TopRun)game.ActiveScenario!;
            Assert.That(selected.P5Strategy, Is.EqualTo(TopP5Strategy.Mlm));
            Assert.That(controls.SelectTopP5Strategy(TopP5Strategy.Standard), Is.False);
            Assert.That(selected.P5Practice, Is.SameAs(practice));
            Assert.That(selected.P5?.Active, Is.Not.Null);
            Assert.That(selected.CanComplete, Is.False);
            Assert.That(controls.LocalAi, Is.False);
            Command("restart", seed: 876);
            Assert.That(controls.SelectedPhase, Is.EqualTo(practice.Id));
            Assert.That(game.Opening!.Parameters.Seed, Is.EqualTo(876));
            Assert.That(game.Opening.Parameters.Scenario, Is.Not.SameAs(selected));
            Assert.That(((TopRun)game.Opening.Parameters.Scenario).P5Strategy, Is.EqualTo(TopP5Strategy.Mlm));
            Assert.That(game.World.Party.AllMembers().Any(m => m.HasStatus(TopConstants.StatusId.QuickeningDynamis)), Is.False);
        }
        Assert.That(controls.SelectTopP5Strategy(TopP5Strategy.Standard), Is.True);
        Assert.That(Plugin.Config.TopP5Mlm, Is.False);
        Command("jump", TopControlDuty.P5, panel: true);
        Assert.That(((TopRun)game.Opening!.Parameters.Scenario).P5Strategy, Is.EqualTo(TopP5Strategy.Standard));
        Command("leave");
        Assert.That(fake.BattleCharas.Player.MaxHealth, Is.EqualTo(150000));
        Assert.That(controls.SelectTopP5Strategy(TopP5Strategy.Mlm), Is.False);
        Assert.That(registry.Active, Is.Null);
        Assert.That(game.ActiveScenario, Is.Null);
        Assert.That(runtime.OwnsJobState, Is.False);
    }

    [Test]
    public void EveryJobGetsTheSelectedPartyAndAChangedRosterInvalidatesTheOldGear()
    {
        var fake = FakeGame.Install();
        using var game = new Game { ManualPulls = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var duty = new TopControlDuty(game, TopRun.BeetleHealth);
        duty.Enter("", result => Assert.That(result.Succeeded, Is.True, result.Message));
        for (int i = 0; i < 4; i++) fake.Frame(.05f, game.Tick);
        var npcs = NpcControlService.For(game);
        foreach (var identity in CombatJobCatalog.Jobs)
        {
            var job = identity.JobId;
            var expected = duty.PracticeEquipment(job)!;
            fake.BattleCharas.Player.ClassJob = (byte)job;
            var shown = npcs.PartySetup();
            Assert.That(shown.Count(s => s.player && s.job == job), Is.EqualTo(1));
            Assert.That(expected.ConfiguredPartyJobs, Is.EqualTo(shown.Select(s => (uint)s.job)), identity.Key);
            Assert.That(TopControlDuty.Matches(expected, job, TopControlDuty.PartyJobs(game, job)), Is.True);
            Assert.That(TopControlDuty.Matches(expected, job, TopControlDuty.PartyJobs(game, job).Reverse().ToArray()), Is.False);
        }
        fake.BattleCharas.Player.ClassJob = 22;
        var original = duty.PracticeEquipment(22)!;
        var seats = npcs.PartySetup();
        var jobs = seats.Select(s => s.job).ToArray();
        jobs[(int)PartyRole.PhysRangedDps] = 38;
        npcs.SetPartySetup(new() { dutyId = "top", playerJob = 22, role = Array.FindIndex(seats, s => s.player),
            partyJobs = jobs, dancePartnerSeat = 4 });
        Assert.That(npcs.ConfiguredDancePartner, Is.EqualTo(4));
        Assert.That(TopControlDuty.Matches(original, 22, TopControlDuty.PartyJobs(game, 22)), Is.False);
        Assert.That(duty.PracticeEquipment(22)!.ConfiguredPartyJobs, Is.EqualTo(jobs));
        Assert.That(FormationRecommendation.ForDuty("top")!.Describe(j => j.ToString()), Does.Not.Contain("实测"));
        game.Leave();
        for (var i = 0; i < 4; i++) fake.Frame(.05f, game.Tick);
        var dragon = new AnoMech.Scenarios.Dragonsong.DragonsongControlDuty(game, null);
        dragon.Enter(result => Assert.That(result.Succeeded, Is.True, result.Message));
        for (var i = 0; i < 4; i++) fake.Frame(.05f, game.Tick);
        Assert.That(npcs.ConfiguredDancePartner, Is.EqualTo(-1));
        Assert.That(npcs.PartySetup()[(int)PartyRole.PhysRangedDps].job, Is.EqualTo(23));
    }
}
