#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Multiplayer;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using Moniqi.Control.Protocol;
using RuntimeGame = AnoMech.Core.Game.Game;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter : IRuntimeControlAdapter
{
    private readonly RuntimeGame game;
    private readonly PracticeActJournal actJournal;
    private readonly DutyRegistry duties;
    private readonly CombatCalibrationControl? calibration;
    private readonly ClientCombatRuntime? combat;
    private readonly Action<string, DragonsongTarget[]?>? startRoom;
    private readonly Action? stopRoom;
    private static readonly string[] RoomIds = ProjectRoomDuty.ListedDuties.Select(duty => duty.Id).ToArray();
    private static readonly string[] RoomTitles = ProjectRoomDuty.ListedDuties.Select(duty => duty.Title).ToArray();
    internal bool AtPracticeInn => Plugin.ClientState.IsLoggedIn && game.Zone == null && Natives.Zone.IsInInn() && !Natives.Zone.IsActive;
    internal bool CanManageRooms => startRoom != null && (Plugin.Multiplayer.InSession ? Plugin.ClientState.IsLoggedIn : AtPracticeInn);
    private bool CanSetLocalAiBonuses => Plugin.Config != null && Plugin.Multiplayer?.InSession != true &&
        (game.Zone == null || game.Mode == SessionMode.Local && WorldReady() && NpcControlService.For(game).SupportsPartySetup);
    private readonly PracticeJobOverride practiceJob;
    private readonly LocalVictoryReturn victoryReturn = new();
    private readonly RuntimeOperationSlot operations = new();
    private bool playerAiRequested = true;
    private Action? waitingRoomJob;
    private object? zoneIdentity, runIdentity, scenarioIdentity;
    private string phaseIdentity = "";
    private bool endedIdentity;
    private object? practiceActionRun;
    private object? practiceCureRun;
    private int practiceCureAttempts;
    private int practiceCureIIRequests;
    public long Revision { get; private set; }
    internal Func<bool>? CardRoomActive { get; init; }
    internal bool CanVisitCardRoom => !Busy && !practiceJob.RestorationPending;

    public GameRuntimeControlAdapter(RuntimeGame game, DutyRegistry duties, CombatCalibrationControl? calibration = null, ClientCombatRuntime? combat = null, Action<string, DragonsongTarget[]?>? startRoom = null, Action? stopRoom = null)
    {
        this.startRoom = startRoom;
        this.stopRoom = stopRoom;
        this.game = game; this.duties = duties; this.calibration = calibration; this.combat = combat;
        actJournal = game.World.SimEvents.Meter.Act;
        game.RequestAttackPull = () => BeginFromPanel(new ControlCommand { action = "pull" }, result =>
        {
            if (!result.Succeeded) Core.DiagnosticLog.Warn($"[Practice] Attack pull refused: {result.Message}");
        });
        practiceJob = new(() => WorldReady() && game.ActiveScenario == null && (game.Mode == SessionMode.Local || PreparingRoomJob()));
        game.RunRetired += RetireTrainingEquipment;
        game.OpeningPrepared += RememberRetryEquipment;
        if (duties.Find("tea") is Scenarios.Tea.TeaControlDuty)
        {
            game.RunRetired += RetireTeaEquipment;
            game.InstanceExited += () => teaJob = null;
        }
        if (duties.Find("top") is Scenarios.Top.TopControlDuty { Numerical: true })
        {
            game.RunRetired += RetireTopEquipment;
            game.InstanceExited += () => topJob = null;
        }
        if (startRoom != null) Plugin.Multiplayer.PrepareCombatJob = PrepareRoomJob;
    }

    public void Tick()
    {
        calibration?.Tick();
        waitingRoomJob?.Invoke();
        PrepareRetryEquipment();
        combat?.Tick();
        ObserveIdentity();
        var run = game.ActiveScenario == null ? null : game.LastRun;
        var victory = run?.Status == SessionStatus.Succeeded && DutyComplete(game.ActiveScenario, run.Status);
        if (victoryReturn.Due(run, game.Mode, victory && Plugin.Config.ReturnAfterVictory, victory && game.EncounterScenePlaying?.Invoke() == true,
                Busy, Environment.TickCount64))
            game.Leave();
        operations.Tick();
    }

    private IControlDuty? ObserveIdentity()
    {
        if (game.Zone == null) entryPreview = null;
        var active = duties.Active;
        var phase = active?.CurrentPhaseId ?? "";
        var ended = game.LastRun?.Ended ?? false;
        if (!ReferenceEquals(zoneIdentity, game.Zone) || !ReferenceEquals(runIdentity, game.LastRun)
            || !ReferenceEquals(scenarioIdentity, game.ActiveScenario ?? game.Opening?.Parameters.Scenario) || phaseIdentity != phase || endedIdentity != ended)
        {
            zoneIdentity = game.Zone; runIdentity = game.LastRun; scenarioIdentity = game.ActiveScenario ?? game.Opening?.Parameters.Scenario;
            phaseIdentity = phase; endedIdentity = ended; Revision++;
        }
        return active;
    }

    private bool WorldReady() => game.ZoneReady;
    internal bool CanAdjustLimitBreak => Plugin.Multiplayer is { InSession: true } room
        ? room.CanAdjustLimitBreak : WorldReady() && game.Mode == SessionMode.Local;

    // Lobby names can be real character names. Only export the practice seat for remote actors.
    private SimCharacter[] Actors() => game.World.Party.AllMembers().Concat(game.World.Children.OfType<SimCharacter>())
        .Where(a => a.Proxy is { Exists: true }).Distinct().Take(128).ToArray();
    private static string Id(SimCharacter actor) => "actor:" + actor.EntityId.ToString("X8");
    private void SetNpc(NpcSettings? settings, Action<ControlOutcome> callback)
    {
        if (settings == null || !WorldReady()) throw new InvalidOperationException("An owned NPC and a ready local duty are required.");
        if (settings.operation is "preset" or "job")
        {
            var role = settings.role;
            if (!string.IsNullOrEmpty(settings.id))
            {
                var member = Actors().SingleOrDefault(a => Id(a) == settings.id) as SimPartyNpc
                    ?? throw new InvalidOperationException("The selected party bot is no longer owned by this run.");
                if (role >= 0 && role != (int)member.Role) throw new InvalidOperationException("The requested seat does not match the selected party bot.");
                role = (int)member.Role;
            }
            NpcPresetChange? change = null;
            operations.Begin(callback, () => change?.IsObserved == true, operation =>
            {
                Revision++;
                change = NpcControlService.For(game).Configure(role, settings.presetId, settings.classJob);
                operation.Respond(new(true, change.Message));
            });
            return;
        }
        var actor = Actors().SingleOrDefault(a => Id(a) == settings.id && a is SimNpc and not SimNetworkPuppet);
        if (actor?.Proxy is not { Exists: true } proxy) throw new InvalidOperationException("The NPC is no longer owned by the current run.");
        if (settings.operation == "ai")
        {
            if (actor is not SimPartyNpc bot) throw new InvalidOperationException("Only a party bot has a controllable AI setting.");
            bot.AiEnabled = settings.enabled;
            bot.StopMoving();
            callback(new(bot.AiEnabled == settings.enabled, "Party bot AI setting applied; forced mechanic motion remains active."));
            return;
        }
        if (actor is SimPartyNpc { AiEnabled: true }) throw new InvalidOperationException("Disable this bot's AI before manually moving or rotating it.");
        if (settings.operation == "move")
        {
            var position = new Vector3(settings.x, settings.y, settings.z);
            if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z)
                || MathF.Abs(position.X) > 10000 || MathF.Abs(position.Y) > 10000 || MathF.Abs(position.Z) > 10000)
                throw new ArgumentOutOfRangeException(nameof(settings), "Invalid scenario-local position.");
            var id = actor.EntityId;
            var nativePosition = game.World.Coordinates.ToGlobal(position);
            operations.Begin(callback, () => actor.EntityId == id && actor.Proxy is { Exists: true } current && Vector3.Distance(current.Position, nativePosition) < .1f,
                operation => { actor.SetPosition(position); operation.Respond(new(true, "NPC scenario-local position observed.")); });
        }
        else if (settings.operation == "rotate")
        {
            if (!float.IsFinite(settings.rotation) || MathF.Abs(settings.rotation) > MathF.PI * 2) throw new ArgumentOutOfRangeException(nameof(settings.rotation));
            var id = actor.EntityId;
            operations.Begin(callback, () => actor.EntityId == id && actor.Proxy is { Exists: true } current && MathF.Abs(MathF.IEEERemainder(current.Rotation - settings.rotation, MathF.PI * 2)) < .05f,
                operation => { actor.SetRotation(settings.rotation); operation.Respond(new(true, "NPC world rotation observed.")); });
        }
        else throw new InvalidOperationException("This NPC operation is not implemented. Arbitrary model/HP/target and action changes are unavailable; select a standard opening preset for job and appearance changes.");
    }

    internal static bool DutyComplete(Scenarios.IScenario? scenario, SessionStatus? result) => scenario switch
    {
        Scenarios.Dragonsong.DragonsongRun { FinalVictory: true } => result == SessionStatus.Succeeded,
        Scenarios.Dsr.DsrScenario { Encounter.Cleared: true } => true,
        Scenarios.Fru.Encounter.FruEncounterScenario { CanComplete: true } => result == SessionStatus.Succeeded,
        Scenarios.Umad.UmadRun { StartingStage: 1, Cleared: true } => result == SessionStatus.Succeeded,
        Scenarios.Top.TopRun { P6.Cleared: true } => result == SessionStatus.Succeeded,
        Scenarios.ActionLab.ActionLabScenario { CanComplete: true } => result is SessionStatus.Succeeded or SessionStatus.CompletedWithMistake,
        _ => false,
    };

    internal bool RoomLobbyReady(MultiplayerManager mp) => CanManageRooms && ConnectedLobby(mp);

    private static bool ConnectedLobby(MultiplayerManager mp) => !mp.PreparingRoomMapping && mp.SessionCode != null && mp.IsConnected &&
        (mp.IsHost || mp.EverHeardFromHost) && !mp.LobbyLocked;

    internal static string RoomDetail(MultiplayerManager mp) => mp.ConnectionError ?? mp.SessionEndReason ??
        (mp.InSession && !mp.IsHost && mp.Session.Names.ContainsKey(mp.Session.HostId) && mp.IsVersionMismatched(mp.Session.HostId)
            ? "与房主的插件构建不匹配。请全队用同一份安装包更新并重启游戏。"
            : mp.StartCheckFailureReason ?? mp.StartWaitingOn ?? mp.LanSyncDetail ?? mp.RunEndReason ?? "");

    public void RequestRaidbossEvents() => game.World.Raidboss.Request();
    public PracticeActPage? ReadActHits(string? pull, int next) => actJournal.Read(pull, next);

    internal static RoomMemberSnapshot[] CaptureRoomRoster(MultiplayerSession session, Guid self, Func<Guid, bool> disconnected)
        => session.Names.Select(pair => new RoomMemberSnapshot
        {
            alias = RoomAlias.FromPeer(pair.Value), host = pair.Key == session.HostId, self = pair.Key == self,
            job = session.JobOf(pair.Key), seat = (int?)session.RoleOf(pair.Key) ?? -1,
            ai = session.DebugBots.Contains(pair.Key), disconnected = disconnected(pair.Key)
        }).ToArray();

    private sealed record InnGearset(int Slot, byte Job, short ItemLevel, string JobName);

    private unsafe InnGearset[] InnGearsets()
    {
        if (game.Zone != null || practiceJob.Active || Plugin.Multiplayer?.InSession == true ||
            Plugin.ClientState?.IsLoggedIn != true || Plugin.ObjectTable?.LocalPlayer == null || !Natives.Zone.IsInInn() || Natives.Zone.IsActive)
            return [];
        var module = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureGearsetModule.Instance();
        if (module == null) return [];
        var jobs = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>();
        var sets = new List<InnGearset>();
        for (int i = 0; i < module->Entries.Length; i++)
        {
            ref var entry = ref module->Entries[i];
            if (entry.Id != i || !entry.Flags.HasFlag(FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureGearsetModule.GearsetFlag.Exists) ||
                Core.Combat.CombatJobCatalog.Find(entry.ClassJob) == null) continue;
            var job = jobs.GetRow(entry.ClassJob);
            if (Plugin.PlayerState.GetClassJobLevel(job) == 100)
                sets.Add(new(i, entry.ClassJob, entry.ItemLevel, job.Name.ExtractText()));
        }
        var equipped = module->CurrentGearsetIndex;
        return sets.GroupBy(s => s.Job).Select(g => g.OrderByDescending(s => s.Slot == equipped)
            .ThenByDescending(s => s.ItemLevel).ThenBy(s => s.Slot).First()).OrderBy(s => s.Job).ToArray();
    }

    private unsafe void EquipPracticeGearset(ControlCommand command, Action<ControlOutcome> callback)
    {
        if (Busy || command.playerLevel != 100 || Natives.Zone.StartBlockedReason(out _) != null ||
            InnGearsets().FirstOrDefault(s => s.Job == command.playerJob) is not { } set)
            throw new InvalidOperationException("请在旅馆就绪后选择已保存的 100 级职业套装。");
        var character = Plugin.PlayerState.ContentId;
        bool Equipped()
        {
            var module = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureGearsetModule.Instance();
            return character == Plugin.PlayerState.ContentId && Plugin.ObjectTable.LocalPlayer is { Level: 100 } player &&
                player.ClassJob.RowId == set.Job && module != null && module->CurrentGearsetIndex == set.Slot;
        }
        if (Equipped()) { callback(new(true, $"已装备套装 {set.Slot + 1}")); return; }
        operations.Begin(callback, Equipped, operation =>
        {
            var module = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureGearsetModule.Instance();
            if (module == null || module->EquipGearset(set.Slot) < 0) operation.Respond(new(false, "游戏未能装备所选套装。"));
            else operation.Respond(new(true, $"已装备 {set.JobName} 100 · 套装 {set.Slot + 1}"));
        }, timeoutSeconds: 8);
    }

    private int EquippedLevel100Job()
    {
        if (game.Zone != Scenarios.Fru.FruZone.Instance && game.Zone != Scenarios.Umad.UmadZone.Instance) return 0;
        var job = practiceJob.Active ? practiceJob.OriginalJob : practiceJob.EffectiveJob;
        var level = practiceJob.Active ? practiceJob.OriginalLevel : practiceJob.EffectiveLevel;
        return CombatGear100.Find((uint)job, level) != null ? job : 0;
    }

    private bool CanValidatePracticeAction => !Busy && WorldReady() && game.Mode == SessionMode.Local &&
        game.ActiveScenario is AnoMech.Scenarios.Dsr.DsrScenario && game.LastRun is { Ended: false, Paused: false } &&
        !ReferenceEquals(practiceActionRun, game.LastRun) && practiceJob.ConfirmedProfile is { JobId: 24 or 28 } && Core.Native.Interfaces.Natives.UserActions.Enabled;

    private unsafe bool PracticeJobInputIdle()
    {
        combat?.RecoverRetiredInput();
        var manager = ActionManager.Instance();
        var native = (FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        return manager != null && native != null && PracticeJobOverride.PendingInputRejection(native->CastInfo.IsCasting,
            manager->ActionQueued, manager->AnimationLock, manager->CastActionId != 0 && manager->CastTimeTotal > manager->CastTimeElapsed,
            manager->AreaTargetingActionId != 0, manager->LastUsedActionSequence, manager->LastHandledActionSequence) == null;
    }

    private bool CanValidatePracticeCure => !Busy && WorldReady() && game.Mode == SessionMode.Local &&
        game.ActiveScenario is AnoMech.Scenarios.Dsr.DsrScenario && game.LastRun is { Ended: false, Paused: false } &&
        practiceJob.ConfirmedProfile is { JobId: 24, Level: 90 } && Core.Native.Interfaces.Natives.UserActions.Enabled &&
        (!ReferenceEquals(practiceCureRun, game.LastRun) ||
            (practiceCureIIRequests == 0 && (practiceCureAttempts < 24 || PracticeFreecureSeconds() > 0)) ||
            (practiceCureIIRequests == 1 && PracticeFreecureSeconds() <= 0));

    private static unsafe float PracticeFreecureSeconds()
    {
        var player = (FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        if (player != null)
            foreach (var status in player->StatusManager.Status)
                if (status.StatusId == 155 && status.RemainingTime > 0) return status.RemainingTime;
        return 0;
    }

    private unsafe object ValidatePracticeCure()
    {
        if (!CanValidatePracticeCure || game.Player?.Proxy is not { } proxy || !PracticeJobInputIdle())
            throw new InvalidOperationException("The bounded Cure/Freecure probe requires idle owned WHM90 in running local DSR; it permits at most24 Cure requests, one naturally proc-gated CureII and one normal CureII after consumption.");
        var manager = ActionManager.Instance();
        var native = (FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        if (manager == null || native == null || native->EntityId != proxy.EntityId ||
            ActionManager.Addresses.GetActionStatus.Value == 0 || ActionManager.Addresses.GetActionCost.Value == 0)
            throw new InvalidOperationException("The native input/cost query routes or owned player are unavailable.");
        if (!ReferenceEquals(practiceCureRun, game.LastRun))
        {
            practiceCureRun = game.LastRun; practiceCureAttempts = 0; practiceCureIIRequests = 0;
        }
        var freecureBefore = PracticeFreecureSeconds();
        var action = practiceCureIIRequests == 1 || freecureBefore > 0 ? 135u : 120u;
        var stage = action == 120 ? "cure" : practiceCureIIRequests == 0 ? "freecure-cureII" : "normal-cureII";
        var gate = manager->GetActionStatus(ActionType.Action, action, proxy.GameObjectId.Id);
        var baseline = ActionManager.GetActionCost(ActionType.Action, action, 1, 0, 0, 0);
        var contextual = ActionManager.GetActionCost(ActionType.Action, action, 1, 0, 1, 0);
        if (gate != 0)
            throw new InvalidOperationException("The native gate refused the bounded input; action=" + action + "; status=" + gate + "; currentMP=" + native->Mana + "; contextualCost=" + contextual);
        var before = manager->LastUsedActionSequence;
        var mpBefore = native->Mana;
        if (action == 135) ++practiceCureIIRequests; else ++practiceCureAttempts;
        var used = manager->UseAction(ActionType.Action, action, proxy.GameObjectId.Id);
        return new { Source = "Bounded native Cure/Freecure input probe; no forced status, random result, MP write or arbitrary action ID",
            ActionId = action, ProbeStage = stage, CureAttempt = practiceCureAttempts, MaxCureAttempts = 24, NativeGateStatus = gate,
            NativeRequestAccepted = used, SequenceBefore = before, SequenceAfter = manager->LastUsedActionSequence,
            MpBefore = mpBefore, MpImmediateAfter = native->Mana, NativeBaselineCost = baseline, NativeContextualCost = contextual,
            FreecureSecondsBefore = freecureBefore, FreecureSecondsImmediateAfter = PracticeFreecureSeconds(),
            CastStarted = native->CastInfo.IsCasting, CastActionId = native->CastInfo.ActionId, CastSeconds = native->CastInfo.TotalCastTime,
            SourceEntityId = proxy.EntityId, TargetId = proxy.GameObjectId.Id,
            Scope = "Raw current native queries and actual bounded input; final response, MP spending and proc consumption require independent resolved telemetry. No full-skill acceptance." };
    }

    private unsafe object ValidatePracticeAction()
    {
        if (!CanValidatePracticeAction || practiceJob.ConfirmedProfile is not { } selected || game.Player?.Proxy is not { } proxy)
            throw new InvalidOperationException("The fixed player-action validation requires an owned active practice job and running local DSR.");
        var manager = ActionManager.Instance();
        var native = (FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        var action = selected.JobId == 24 ? 135u : 190u;
        if (manager == null || native == null || native->EntityId != proxy.EntityId || manager->ActionQueued || native->CastInfo.IsCasting ||
            manager->AnimationLock > 0 || ActionManager.Addresses.GetActionStatus.Value == 0)
            throw new InvalidOperationException("The native action manager must be idle and match the owned player.");
        var status = manager->GetActionStatus(ActionType.Action, action, proxy.GameObjectId.Id);
        if (status != 0) throw new InvalidOperationException("The native action gate refused the fixed basic heal; raw status=" + status);
        var before = manager->LastUsedActionSequence;
        practiceActionRun = game.LastRun;
        var used = manager->UseAction(ActionType.Action, action, proxy.GameObjectId.Id);
        var after = manager->LastUsedActionSequence;
        if (!used) throw new InvalidOperationException("The native action request was refused after reservation; it will not replay in this run.");
        return new { Source = "Explicit one-shot practice-job basic-heal input validation", JobId = selected.JobId, Level = selected.Level,
            ActionId = action, NativeGateStatus = status, NativeRequestAccepted = used, SequenceBefore = before, SequenceAfter = after,
            CastStarted = native->CastInfo.IsCasting, CastActionId = native->CastInfo.ActionId, CastSeconds = native->CastInfo.TotalCastTime,
            SourceEntityId = proxy.EntityId, TargetId = proxy.GameObjectId.Id,
            Scope = "An actual native input request; final cast completion and owned response require independent observation. No skill-unlock gate was bypassed." };
    }
}
