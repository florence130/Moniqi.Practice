using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

[Category("InstalledClientIntegration")]
public sealed class DelegatedManualTests
{
    private Lumina.GameData? sheets;
    private object? previousDataManager;
    [SetUp]
    public void InstallNativeSheets()
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) Assert.Ignore("Installed CN sheets required for cast and weapon ranges.");
        sheets = new(path!, new Lumina.LuminaOptions { DefaultExcelLanguage = Lumina.Data.Language.ChineseSimplified });
        previousDataManager = typeof(Plugin).GetProperty(nameof(Plugin.DataManager), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null);
        DalamudServices.Install(nameof(Plugin.DataManager), new DragonsongSourcePlannedActionsTests.InstalledActionSheet(sheets));
    }
    [TearDown]
    public void RestoreNativeSheets()
    {
        if (sheets == null) return;
        typeof(Plugin).GetProperty(nameof(Plugin.DataManager), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.SetValue(null, previousDataManager);
        sheets.Dispose(); sheets = null;
    }

    [Test]
    public void DelegatedManualNinjaUsesTheSameSignSequence()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        AnoMech.Control.ClientCombatRuntime? runtime = null;
        var accepted = new List<uint>();
        static void Press(TestClient c, uint id, ushort seq) => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved,
            ActionType.Action, id, id == 2271 ? c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Targetable && e.Proxy != null).GameObjectId.Id
                : c.Game.Player!.GameObjectId.Id, SourceSequence: seq));
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.MeleeDpsA, true)], roomDuty: duty, immortal: true,
            configure: c =>
            {
                c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); };
                if (!c.IsHost) return;
                runtime = new(c.Game);
                c.Multiplayer.AssistedDragonsongInput = (seat, message, target) =>
                {
                    if (!runtime.ActForAssistedSeat(seat, message, target)) return false;
                    accepted.Add(message.ActionId);
                    return true;
                };
            }, inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 30), inputs: [
                (23, 0, c => ((SimPartyNpc)c.Game.World.Party.Get(PartyRole.MeleeDpsA)!).ManualActionUntil = 30),
                (23.25, 1, c => Press(c, 18806, 11)),
                (24, 1, c => Press(c, 2259, 12)),
                (24.75, 1, c => Press(c, 18806, 13)),
                (25.5, 1, c => Press(c, 18807, 14)),
                (26.25, 1, c => Press(c, 2271, 15)), (26.4, 1, c => Press(c, 2271, 15)),
                (28, 0, c => { runtime!.Dispose(); c.Game.Reset(); })]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(accepted, Is.EqualTo(new uint[] { 2259, 18806, 18807, 2271 }), string.Join("\n", run.Host.Log.Warnings.TakeLast(10)));
    }

    [TestCase(40, 24284u, true)]
    [TestCase(33, 3594u, true)]
    [TestCase(40, 24312u, false)]
    public void DelegatedManualDragonsongButtonUsesSeatModel(int job, uint action, bool healing)
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        AnoMech.Control.ClientCombatRuntime? runtime = null;
        uint before = 0, after = 0;
        int delivered = 0, results = 0, saved = 0; string[]? ready = null;
        var accepted = new List<PlayerActionStep>();
        SimCharacter Target(TestClient c) => healing ? c.Game.World.Party.Get(PartyRole.MainTank)! :
            c.Game.World.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Targetable && e.Proxy != null);
        void Press(TestClient c, PlayerActionStep step, ushort seq) => c.Fake.UserActions.Act(new(step, ActionType.Action,
            action, Target(c).GameObjectId.Id, step == PlayerActionStep.CastStarted ? 1.5f : 0, seq));
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.ShieldHealer, true)], roomDuty: duty, immortal: true,
            configure: c =>
            {
                c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); };
                if (!c.IsHost) return;
                runtime = new(c.Game);
                c.Multiplayer.AssistedDragonsongInput = (seat, message, target) =>
                {
                    delivered++;
                    if (!runtime.ActForAssistedSeat(seat, message, target)) return false;
                    accepted.Add(message.Step);
                    return true;
                };
            }, inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : job), inputs: [
                (23.9, 0, c => {
                    if (healing) c.Fake.BattleCharas.Player.Health = c.Game.Player!.MaxHealth / 2;
                    before = Target(c).Health;
                }),
                (24, 1, c => Press(c, PlayerActionStep.CastStarted, 13)),
                (25.55, 1, c => Press(c, PlayerActionStep.Resolved, 13)),
                (25.60, 1, c => Press(c, PlayerActionStep.Resolved, 13)),
                (25.65, 1, c => Press(c, PlayerActionStep.CastStarted, 14)),
                (26.7, 0, c => {
                    ((SimPartyNpc)c.Game.World.Party.Get(PartyRole.ShieldHealer)!).ManualActionUntil = 30;
                    runtime!.Tick();
                }),
                (27, 0, c => after = Target(c).Health),
                (26.98, 0, c => {
                    results = c.Multiplayer.ReceivedSeatChoices;
                    var models = (Dictionary<SimPartyNpc, CombatJobModelBridge>)runtime!.GetType().GetField("liveJobModels",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(runtime)!;
                    var model = models.Single(pair => pair.Key.Role == PartyRole.ShieldHealer).Value;
                    ready = model.SeatCandidates?.Invoke(model.Snapshot);
                    var order = CombatJobActionPolicy.Priority(job == 40 ? "SGE" : "AST").ToArray();
                    var actual = model.RotationActions(CombatJobModelBridge.PriorityQuery90, order);
                    saved = model.RemoteRowsSaved;
                    var reference = model.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, order);
                    Assert.That(actual.Where(a => a.Ready).Select(a => a.Key), Is.EquivalentTo(reference.Where(a => a.Ready).Select(a => a.Key)));
                }),
                (28, 0, c => { runtime!.Dispose(); c.Game.Reset(); })]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(delivered, Is.EqualTo(4));
        Assert.That(run.Relay.Rejected, Is.Empty);
        Assert.That(results, Is.Positive, string.Join("\n", run.Peers.Prepend(run.Host).SelectMany(c => c.Log.Warnings).TakeLast(12)));
        Assert.That(ready, Is.Not.Null.And.Not.Empty);
        // Sage can have all four offensive skills available in this opening.
        if (job == 33) Assert.That(saved, Is.Positive);
        Assert.That(accepted, Is.EqualTo(new[] { PlayerActionStep.CastStarted, PlayerActionStep.Resolved }), string.Join("\n", run.Host.Log.Warnings.TakeLast(10)));
        Assert.That(healing ? after > before : after < before, Is.True, $"{action}: {before} -> {after}");
    }

}
