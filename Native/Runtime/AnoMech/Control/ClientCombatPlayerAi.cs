#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private Scenarios.Fru.Encounter.FruPartyCombat? EdenParty => Scenarios.Fru.Encounter.FruPartyCombat.Of(game);
    private bool localPlayerAiEnabled;

    public bool PlayerAiEnabled
    {
        get
        {
            if (game.Mode == SessionMode.Local) return localPlayerAiEnabled;
            if (game.Mode == SessionMode.Host)
                return game.ActiveScenario is Multiplayer.IRoomCombatScenario && DebugBotControl.Enabled &&
                    Plugin.Multiplayer is { IsRunning: true, DebugBotControlled: true };
            if (game.Mode == SessionMode.Peer)
                return (Level100RoomPeer || RoomCombatPeer) && PeerDelegated && PeerCombatModelOwned() &&
                    Plugin.Multiplayer is { IsRunning: true, IsConnected: true, IsReconnecting: false, IsHostStale: false,
                        DebugBotControlled: true, OwnAiConfirmed: true } &&
                    (ZoneControl.Current?.IsContained == true || Natives.Zone?.IsActive == true) && !game.Paused;
            return false;
        }
    }
    private bool previousPlayerBotControl;
    private bool ownsPlayerBotControl;
    private CombatAutomaticInput playerAiInput = new();
    private readonly Scenarios.PartyHealerRaise.PlayerRescue playerRescue = new();
    private (uint Action, ulong Target, ushort Sequence)? lastPlayerAiRequest;
    public string PlayerAiStatus => !PlayerAiEnabled ? "已关闭" :
        playerAiInput.Failure ?? playerModelFailure ?? (game.ActiveScenario == null ? "等待开始" :
        game.Paused ? "已暂停" : IsP1Preparing ? "开场准备：仙女与全队护盾" : DragonsongPartyCombat.CeaseFire(game.World) ? "托尔丹投降，停手" :
        game.PartyCombat is LiveCombatParty100 ? "绝妖星 · 自动走位与职业战斗" :
        EdenParty is { DragoonAiActive: true } drg ? drg.DragoonInputs.Failure ?? $"伊甸龙骑 · 已接受 {drg.DragoonInputs.Accepted} 次主控请求" :
        EdenParty is { } party && game.Player is { } alternate && Scenarios.Fru.Encounter.FruPartyCombat.UsesAlternateRotation(alternate)
            ? $"伊甸{CombatJobCatalog.Find(alternate.Proxy.ClassJob)?.Key} · 已接受 {party.AcceptedPlayerRequests} 次主控请求" :
        EdenParty is { } eden ? game.Player is { Proxy: { Exists: true } proxy } seat &&
            !Scenarios.Fru.Encounter.FruRecordedParty.Matches(seat.Role, proxy.ClassJob)
            ? "伊甸走位已开启 · 当前职业无固定队输出记录，请手动释放技能"
            : $"伊甸固定队 · 已接受 {eden.AcceptedPlayerRequests} 次主控请求" :
        game.Zone == Scenarios.Fru.FruZone.Instance ? "伊甸专项练习 · 机制走位" :
        !DragonsongPlayerReady ? "等待玩家战斗模型" : BossModTrainingActive ? $"BossMod 黑魔90木桩 · 原生请求 {playerAiInput.Accepted}" :
        LocalSummonerPetStatus() ?? $"自动走位与基础输出 · 原生请求 {playerAiInput.Accepted}");

    private string? LocalSummonerPetStatus()
    {
        if (playerModelJob != 27 || playerModel == null || playerModelActor != game.Player || game.Player == null ||
            playerModel.Summons is not [{ State: "ready", PetRow: 23, Pawn: { } pet }] ||
            Natives.BattleCharas is not ICombatPetCommandContext reader) return null;
        var context = reader.ReadPetCommandContext(game.Player.EntityId);
        return context.LocalCarbuncleListed == false && context.LookupPet?.EntityId == pet.EntityId
            ? "宝石兽已出现，客户端宠物栏尚未识别它" : null;
    }
    private bool LocalEncounterAi => LocalEncounter90 != null && !SelectedTrainingRun ||
        game.Opening?.Parameters.Scenario is ICombatEncounter90 opening && opening.Sync.IsSynchronized();
    public bool CanEnablePlayerAi => game.Mode == SessionMode.Local && Natives.BattleCharas.LocalPlayer is { Exists: true } &&
        (LocalEncounterAi && (ZoneControl.Current?.IsContained == true || Natives.UserActions is not Core.UserActions.UserActions && Natives.Zone.IsActive) ||
         (game.Zone == DragonsongZone.Instance || game.Zone == Scenarios.Fru.FruZone.Instance || game.Zone == Scenarios.Umad.UmadZone.Instance || BossModTrainingSelected) &&
         ZoneControl.Current?.IsContained == true && game.ActiveScenario == null);

    public void ConfigurePlayerAi(bool enabled)
    {
        if (!Plugin.Framework.IsInFrameworkUpdateThread || enabled && !CanEnablePlayerAi)
            throw new InvalidOperationException("Enable player AI in a ready supported local practice session.");
        if (enabled == PlayerAiEnabled) return;
        ClearPlayerPlannedSupport();
        ClearPlayerP1Support();
        lastPlayerAiRequest = null;
        if (enabled)
        {
            if (!ownsPlayerBotControl) previousPlayerBotControl = DebugBotControl.Enabled;
            ownsPlayerBotControl = true;
            playerAiInput = new();
            localPlayerAiEnabled = true;
            DebugBotControl.Enabled = true;
            if (BossModTrainingSelected) nextRunDirectHits = (game.World, true);
        }
        else
        {
            game.Player?.ClearAiFacing();
            game.Player?.StopMoving();
            DebugBotControl.Enabled = false;
            localPlayerAiEnabled = false;
            playerAiInput = new();
            if (BossModTrainingSelected && game.ActiveScenario == null && nextRunDirectHits?.World == game.World)
                nextRunDirectHits = null;
        }
    }

    private void ResetPlayerAiRunState()
    {
        ClearPlayerPlannedSupport();
        ClearPlayerP1Support();
        playerAiInput = new();
        lastPlayerAiRequest = null;
        submittedInterruptCast = null;
        playerResistedKnockback = null;
        playerSequenceMismatchSince = null;
        playerAiLastAccepted = float.NegativeInfinity;
        playerAiIdleLoggedAt = float.NegativeInfinity;
        playerAiGate = null;
        heldAbilityLoggedAt.Clear();
        lastDiagnosedDragoon = null;
        lastDragoonDiagnosisAt = 0;
    }

    private void ClearPlayerAi()
    {
        ResetPlayerAiRunState();
        if (!ownsPlayerBotControl) return;
        game.Player?.ClearAiFacing();
        game.Player?.StopMoving();
        DebugBotControl.Enabled = previousPlayerBotControl;
        localPlayerAiEnabled = false;
        ownsPlayerBotControl = false;
    }

    internal const uint Aethercharge = 25800;
    internal const uint SummonBahamut = 7427;

    internal static bool CanCancelAutomaticCast(uint action, ulong target, ushort sequence, double remaining, double committedWindow,
        uint requestedAction, ulong requestedTarget, ushort requestedSequence)
        => sequence != 0 && sequence == requestedSequence && action == requestedAction && target == requestedTarget &&
            double.IsFinite(remaining) && remaining > committedWindow;

    private unsafe void ApplyPlayerAiCeaseFire()
    {
        if (!PlayerAiEnabled || !PlayerDragonsong || ModelAiInput || !DragonsongPlayerReady ||
            !DragonsongPartyCombat.CeaseFire(game.World) ||
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is not { } fight ||
            (fight.Progression?.SurrenderedActor ?? fight.RoomSurrendered) is not { } enemy) return;
        var native = (FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        var manager = ActionManager.Instance();
        if (native == null || manager == null || playerModelActor?.EntityId != native->EntityId) return;
        var selected = Plugin.TargetManager.Target?.GameObjectId == enemy.GameObjectId.Id;
        var cancel = native->CastInfo.IsCasting && lastPlayerAiRequest is { } request && request.Target == enemy.GameObjectId.Id &&
            CanCancelAutomaticCast(native->CastInfo.ActionId, native->CastInfo.TargetId.Id, manager->LastUsedActionSequence,
                native->CastInfo.TotalCastTime - native->CastInfo.CurrentCastTime, Plugin.Config.CastInterruptThreshold,
                request.Action, request.Target, request.Sequence);
        var ui = UIState.Instance();
        if ((cancel || !native->CastInfo.IsCasting && selected && Natives.PlayerInput.IsAutoAttacking) &&
            Hotbar.Addresses.CancelCast.Value != 0 && ui != null)
            ui->Hotbar.CancelCast();
        if (selected) Plugin.TargetManager.Target = null;
    }

    private bool ModelAiInput => (RoomCombatPeer || LocalEncounter90 != null) && Natives.UserActions is not Core.UserActions.UserActions;
    private bool PlayerPlanReady => PlayerAiEnabled && PlayerDragonsong &&
        (ModelAiInput ? PeerCombatModelOwned() : DragonsongPlayerReady &&
            ConfirmedPracticeProfile is { Level: 90 } profile && profile.JobId == playerModelJob);

    // The encounter can suggest a travel window. Sprint spends the same local
    // charge as a manual press, and only its confirmed release grants speed.
    internal bool TryPeerNavigationSprint()
    {
        if (!PlayerAiEnabled || !PeerCombatModelOwned() || AwaitingSeatRelease ||
            game.Player is not { Dead: false, ActionsLocked: false, ResurrectionActionLocked: false } player ||
            player.Casting.IsBusy || player.HasStatus(50) || game.World.Party.IsUsingLimitBreak(player) ||
            game.PartyCombat?.HasQueuedPlayerInput == true) return false;
        var model = Level100RoomPeer ? game.PartyCombat?.Model(player) : playerModel;
        if (model is not { Faulted: false } || model.AwaitingInputResponse ||
            !model.Actions(3).Any(a => a.ActionId == 3 && a.Ready)) return false;
        if (Natives.UserActions is not Core.UserActions.UserActions)
            return SubmitPeerAiInput(new(PlayerActionStep.Resolved, ActionType.Action, 3,
                player.GameObjectId.Id, 0, NextPeerSequence()), player);
        return Natives.UserActions.Enabled && SubmitPlayerPartyAbility(3, player, player)?.Accepted == true;
    }

    private (bool Accepted, ushort Before, ushort After)? SubmitModelAiAction(uint id, SimCharacter target,
        double castSeconds, System.Numerics.Vector3? ground = null)
    {
        if (!ModelAiInput || !playerSourceActions.ContainsKey(id) || AwaitingSeatRelease ||
            LocalPlayerInputHooks.CasterField(id)) return null;
        var before = peerAiSequence;
        var sequence = NextPeerSequence();
        var action = new PlayerAction(castSeconds > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
            ActionType.Action, id, ground == null ? target.GameObjectId.Id : CombatPlannedNativeInput.GroundTarget,
            (float)castSeconds, sequence, ground);
        if (!SubmitPeerAiInput(action, target)) return null;
        lastPlayerAiRequest = (id, action.TargetId, sequence);
        return (true, before, sequence);
    }

    private unsafe void TickPlayerAi(float now)
    {
        UpdatePlayerPlannedSupport();
        UpdatePlayerP1Support();
        if (!PlayerAiEnabled || DragonsongPartyCombat.CeaseFire(game.World)) { playerRescue.Clear(); return; }
        if ((!PlayerDragonsong && !BossModTrainingActive && LocalEncounter90 == null) || game.LastRun is not { Ended: false, Paused: false })
        { game.Player?.StopMoving(); playerAiLastAccepted = float.NegativeInfinity; return; }
        if (RoomCombatPeer && AwaitingSeatRelease) return;
        CatchUpPlayerModel();
        if (ModelAiInput)
        {
            var before = playerAiInput.Accepted;
            playerAiInput.Tick(now, !manualQueue.HasPending && playerModelActor is { Dead: false, ActionsLocked: false, ResurrectionActionLocked: false, Proxy.Exists: true }
                && playerModel is { Faulted: false } model && CombatDragonsong90ActionPolicy.SourceCanAct(model), SubmitPlayerAiInput);
            if (LocalEncounter90 != null) ObservePlayerRecovery(now, before, nativeRecast: false);
            return;
        }
        UpdateBossModTrainingWindow();
        var native = (FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        var manager = ActionManager.Instance();
        var previousSequence = manager == null ? (ushort)0 : manager->LastUsedActionSequence;
        var confirmed = manager != null && previousSequence != manager->LastHandledActionSequence && IsCommittedPlayerRequest(previousSequence);
        if (confirmed) playerSequenceMismatchSince = null;
        else HealLostActionAcknowledgement(now, native, manager);
        var ready = DragonsongPlayerReady && ConfirmedPracticeProfile is { Level: 80 or 90 } &&
            playerModelActor is { Dead: false, ActionsLocked: false, Proxy: { Exists: true } } player &&
            native != null && manager != null && native->EntityId == player.EntityId && Natives.UserActions.Enabled &&
            (playerModelJob == 25 && playerModel?.DsrLeyLinesProfile == CombatDsrLeyLinesRules.Profile90
                ? CombatBossModBlm90.NativeInputReady(CombatBossModBlm90.NativeInputProfile90,
                    native->CastInfo.IsCasting, manager->ActionQueued, manager->AnimationLock,
                    manager->CastActionId != 0 && manager->CastTimeTotal > manager->CastTimeElapsed, manager->AreaTargetingActionId != 0)
                : PendingPlayerBattleInput(native->CastInfo.IsCasting, manager->ActionQueued, manager->AnimationLock,
                manager->CastActionId != 0 && manager->CastTimeTotal > manager->CastTimeElapsed,
                manager->AreaTargetingActionId != 0, manager->LastUsedActionSequence, manager->LastHandledActionSequence) == null);
        DiagnoseBossModTrainingGate(ready);
        if (!ready)
            playerAiGate = !DragonsongPlayerReady ? "player model not ready" : ConfirmedPracticeProfile is not { Level: 80 or 90 } ? "practice profile" :
                playerModelActor is not { } a ? "no model actor" : a.Dead ? "dead" : a.ActionsLocked ? "actions locked" :
                a.Proxy is not { Exists: true } ? "no proxy" : native == null || manager == null ? "no native" :
                native->EntityId != a.EntityId ? "native identity" : !Natives.UserActions.Enabled ? "user actions disabled" :
                $"native input pending casting={native->CastInfo.IsCasting} queued={manager->ActionQueued} lock={manager->AnimationLock:F2} " +
                $"cast={manager->CastActionId} area={manager->AreaTargetingActionId} seq={manager->LastUsedActionSequence}/{manager->LastHandledActionSequence}";
        var accepted = playerAiInput.Accepted;
        playerAiInput.Tick(now, ready && !manualQueue.HasPending && playerModel is { Faulted: false, SourceCanAct: true }, SubmitPlayerAiInput);
        if (PlayerDragonsong || LocalEncounter90 != null) ObservePlayerRecovery(now, accepted, nativeRecast: true);
        if (confirmed && accepted != playerAiInput.Accepted)
            Core.DiagnosticLog.Info($"[PlayerAiConfirmedInput] previous={previousSequence} next={manager->LastUsedActionSequence} job={playerModelJob}.");
        DiagnosePlayerAiIdle(now, accepted != playerAiInput.Accepted);
    }

    private void ObservePlayerRecovery(float now, int accepted, bool nativeRecast)
    {
        if (accepted != playerAiInput.Accepted || playerModel is not { Faulted: false } ||
            playerModelClock is { Faulted: true } || playerModelFailure != null) return;
        var at = playerModelClock?.Current ?? ModelWorldTime(playerModel);
        playerAiInput.ObserveRecovery(now, CombatDragonsongP1Offense.GcdRemaining(playerModel) - (now - at));
        if (nativeRecast && BasicPlayerGcdAction(playerModelJob) is > 0 and var basicGcd)
            playerAiInput.ObserveRecovery(now, ReadPlayerGcdRemaining(basicGcd));
    }


    internal bool IsCommittedPlayerRequest(ushort used)
    {
        return used != 0 && lastPlayerAiRequest is { } request && request.Sequence == used &&
            playerModel is { Faulted: false } && playerModelFailure == null && ReferenceEquals(playerModelActor, game.Player) &&
            playerSourceInputs.TryGetValue(used, out var input) &&
            (input.EncounterContext is { } context ? LocalEncounter90 != null && context == game.World.DamageContext :
                Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { SourceOwnsActions: true } fight &&
                input.PhaseGeneration == fight.PhaseGeneration) &&
            input.Action == request.Action && input.Target == request.Target && playerModelCommitted.Contains(input.Sequence);
    }

    internal string? PendingPlayerBattleInput(bool casting, bool queued, float animationLock, bool timedCast,
        bool groundTargeting, ushort used, ushort handled)
    {
        // The local model can commit the input before its projectile arrives. Keep the actual native busy checks.
        if (used != handled && IsCommittedPlayerRequest(used) &&
            CombatAutomaticInput.ControlsReady(casting, queued, animationLock, timedCast, groundTargeting)) return null;
        return PracticeJobOverride.PendingInputRejection(casting, queued, animationLock, timedCast, groundTargeting, used, handled);
    }

    // The player's job model advances with the shared batch (~9 times a second), so its GCD showed as ready up to 0.11 s
    // after it had returned: the player DRG's GCD gap averaged 2.62-2.73 s against the 2.50 s recast, ~0.04 s of it this
    // lag (game run 2026-11-14 21:59). Like the bots' catch-up, a model whose GCD has come back since its last
    // advance is advanced to now before it is asked what to press.
    private void CatchUpPlayerModel()
    {
        if (!PlayerDragonsong && LocalEncounter90 == null || playerModelClock is { Faulted: true } || playerModel is not { Faulted: false } model ||
            playerModelFailure != null) return;
        var now = game.World.Events.Elapsed;
        var at = playerModelClock?.Current ?? ModelWorldTime(model);
        if (CombatJobActionPolicy.InputRecoveryDue(model, now - at)) AdvanceForPlayerInput(now);
    }

    // An action whose acknowledgement never comes (the last press as the boss leaves: Life Surge at log 32 s) leaves the
    // client's used sequence one ahead of the handled one for good, and the pending-input gate then refuses every press:
    // the player DRG pressed nothing for the rest of P2 (seq=21/20 for 60 s, game run 2026-11-14 20:39; 19:24 the same,
    // 9 GCDs). The client's own action timeout does this when the server stays silent: after the sequences differ for
    // 1 s with no cast, queued action or animation lock, the handled counter is brought up to the used one. (It was 2 s;
    // a lost Life Surge acknowledgement, pressed ~0.95 s after the GCD, then delayed the next GCD by ~0.5 s: two 3.0 s
    // gaps in P7. 1 s clears it before that GCD is due.)
    private float? playerSequenceMismatchSince;
    private unsafe void HealLostActionAcknowledgement(float now,
        FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara* native, ActionManager* manager)
    {
        if (native == null || manager == null || native->CastInfo.IsCasting || manager->ActionQueued ||
            !float.IsFinite(manager->AnimationLock) || manager->AnimationLock > 0 ||
            manager->LastUsedActionSequence == manager->LastHandledActionSequence)
        { playerSequenceMismatchSince = null; return; }
        playerSequenceMismatchSince ??= now;
        if (now - playerSequenceMismatchSince < 1f) return;
        Core.DiagnosticLog.Info($"[PlayerAiSequenceHeal] used={manager->LastUsedActionSequence} handled={manager->LastHandledActionSequence} " +
            $"unacknowledged for {now - playerSequenceMismatchSince:F1}s: handled counter realigned.");
        manager->LastHandledActionSequence = manager->LastUsedActionSequence;
        playerSequenceMismatchSince = null;
    }

    // The player DRG landed 9 GCDs in P2 against the bots' 44, pressing nothing from 19:24:43 to 19:26:52 while the
    // boss was hittable for ~60 s, with no log line naming the gate (game run 2026-11-14 19:24). Every 3 s without an
    // accepted press during a live run, log the last gate that returned before UseAction.
    private string? playerAiGate;
    private long nextEdenGateLog;
    private float playerAiLastAccepted = float.NegativeInfinity, playerAiIdleLoggedAt = float.NegativeInfinity;
    private void DiagnosePlayerAiIdle(float now, bool accepted)
    {
        if (accepted || !float.IsFinite(playerAiLastAccepted)) { playerAiLastAccepted = now; playerAiGate = null; return; }
        if (now - playerAiLastAccepted < 3f || now - playerAiIdleLoggedAt < 3f) return;
        playerAiIdleLoggedAt = now;
        var fight = Scenarios.Dragonsong.DragonsongFight.Of(game.World);
        Core.DiagnosticLog.Info($"[PlayerAiIdle] {now - playerAiLastAccepted:F1}s without a press: {playerAiInput.Failure ?? playerAiGate ?? "-"}; " +
            $"phase={fight?.Phase} log={fight?.LogTime(game.World):F1} model={DescribePlayerModel()}.");
    }

    private string DescribePlayerModel()
    {
        if (playerModel == null) return "-";
        var gcd = CombatDragonsongP1Offense.GcdRemaining(playerModel);
        var ready = string.Join(",", playerModel.Actions().Where(a => a.Ready).Select(a => a.Key).Take(12));
        return $"gcd={gcd:F2} chaos={playerModel.Resource("DRG_CHAOS_COMBO_TRACKER")} heavens={playerModel.Resource("DRG_HEAVENS_COMBO_TRACKER")} ready=[{ready}]";
    }

    // The kills' melee each cast one 3-stage Limit Break in P7 (tVrc's Dragoon: Dragonsong Dive at P7 116 s, 380,007 damage,
    // about a third of the P7 shortfall; user, 2026-11-15). The gauge fills on the encounter's passive rate and
    // LimitBreakHandler resolves and damages, but nothing pressed it for the player: once per run, in P7 at the kills' time
    // with the gauge full, the player Dragoon stands still and casts it (the client's own status check gates range).
    internal static readonly bool PlayerLimitBreakEnabled = true;
    private unsafe bool TrySubmitPlayerLimitBreak(out (bool Accepted, ushort Before, ushort After)? input)
    {
        input = null;
        // Dedicated native LB handler owns this action; the ordinary source job clock keeps advancing.
        if (!PlayerLimitBreakEnabled) return false;
        var fight = Scenarios.Dragonsong.DragonsongFight.Of(game.World);
        if (playerModelActor is { } local && (LocalEncounter90 != null || fight is { MeteorStrategy: not null } or { RoomMeteors: not null }))
        {
            if (game.World.Party.IsUsingLimitBreak(local)) return true;
            var assignment = game.World.Party.LimitBreakEncounter?.AssignedLimitBreak(local) ?? fight?.RoomMeteorLimitBreak(game.World, local);
            if (assignment is not { } request) return false;
            if (local.Casting.IsBusy || PlayerMustTravel(local) || AwaitingSeatRelease ||
                playerModel is not { AwaitingInputResponse: false } || game.PartyCombat?.HasQueuedPlayerInput == true) return true;
            if (ModelAiInput)
            {
                game.World.Party.TryAssignedLimitBreak(local, request);
                return true;
            }
            // A guest receives the gauge on its HUD. The host's assignment
            // supplies the tier and the host validates it again on release.
            if (fight?.RoomMeteors == null && game.World.Party.LimitBreak.FilledBars != request.Level) return false;
            var id = Core.UserActions.LimitBreakHandler.ActionId(playerModelJob, request.Level);
            var target = request.Ground.HasValue ? CombatPlannedNativeInput.GroundTarget :
                request.Enemy?.GameObjectId.Id ?? local.GameObjectId.Id;
            var manager = ActionManager.Instance();
            if (id == 0 || manager == null || manager->GetActionStatus(ActionType.Action, id, target) != 0) return true;
            var before = manager->LastUsedActionSequence;
            var point = game.World.Coordinates.ToGlobal(request.Ground.GetValueOrDefault());
            var accepted = request.Ground.HasValue
                ? manager->UseActionLocation(ActionType.Action, id, target, &point)
                : manager->UseAction(ActionType.Action, id, target);
            var after = manager->LastUsedActionSequence;
            if (accepted && before != after) lastPlayerAiRequest = (id, target, after);
            input = (accepted, before, after);
            return true;
        }
        if (ModelAiInput) return false;
        if (playerModelActor is not { } player || playerModel?.Snapshot.GetProperty("level").GetInt32() != 90 ||
            Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.FinalLimitBreakUser(game.World) != player ||
            DragonsongPartyCombat.Target(game.World, player) is not { BNpcBaseId: Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId.DragonKingThordan } enemy) return false;
        var action = Core.UserActions.LimitBreakHandler.ActionId(playerModelJob, 3);
        if (!Core.UserActions.LimitBreakHandler.IsMeleeThree(action)) return false;
        input = SubmitLimitBreak(action, enemy);
        return input.HasValue;
    }

    private unsafe (bool Accepted, ushort Before, ushort After)? SubmitLimitBreak(uint action, SimEnemy enemy)
    {
        var manager = ActionManager.Instance();
        if (action == 0 || manager == null || manager->GetActionStatus(ActionType.Action, action, enemy.GameObjectId.Id) != 0) return null;
        var before = manager->LastUsedActionSequence;
        var accepted = manager->UseAction(ActionType.Action, action, enemy.GameObjectId.Id);
        if (accepted && manager->LastUsedActionSequence != before)
        {
            lastPlayerAiRequest = (action, enemy.GameObjectId.Id, manager->LastUsedActionSequence);
            Core.DiagnosticLog.Info($"[PlayerAiLimitBreak] pressed {action} on {enemy.DisplayName} at {game.World.Events.Elapsed:F1} s.");
        }
        return (accepted, before, manager->LastUsedActionSequence);
    }

    // The player's navigator keeps re-issuing its spot, so MoveDestination stays set after arrival and the policy's
    // movement hold kept High Jump/Dragonfire Dive/Stardiver back for minutes (High Jump 24:47 -> none by 27:16 while
    // the bot jumped every 30s, game run 2026-11-14 17:21). Only a spot still over 0.5y away is travel.
    private bool OwnsSteeredRequest(uint action, ulong target, ushort sequence) => PlayerAiEnabled &&
        lastPlayerAiRequest is { } request && request.Action == action && request.Target == target && request.Sequence == sequence;

    internal static bool PlayerMustTravel(SimCharacter player)
        => player.HasTravelToDestination;

    // The player DRG used High Jump 6 / Stardiver 3 times over P2-P4 against the bot's 14/8, holding High Jump 40s
    // into a P2 window and 97s in P3 (game run 2026-11-14 16:43): log, once per 5s per action, every model-ready
    // oGCD the native client refuses, with the codes NativeReady reads.
    private readonly System.Collections.Generic.Dictionary<uint, float> heldAbilityLoggedAt = [];
    private CombatJobModelBridge? lastDiagnosedDragoon;
    private float lastDragoonDiagnosisAt;
    private unsafe void DiagnoseHeldPlayerAbilities(SimCharacter player, SimEnemy enemy,
        FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara* enemyNative, ActionManager* manager)
    {
        if (playerModel == null || playerModelJob != 22) return;
        var now = game.World.Events.Elapsed;
        if (ReferenceEquals(lastDiagnosedDragoon, playerModel) && now >= lastDragoonDiagnosisAt)
        {
            if (now - lastDragoonDiagnosisAt < 1f) return;
        }
        else heldAbilityLoggedAt.Clear();
        lastDiagnosedDragoon = playerModel;
        lastDragoonDiagnosisAt = now;
        var abilities = playerModel.Snapshot.GetProperty("level").GetInt32() == 90
            ? playerModel.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, CombatJobActionPolicy.Priority("DRG"))
            : playerModel.Actions();
        foreach (var action in abilities)
        {
            if (action.Kind != "ability" || !action.Ready || action.ActionId is not (16478 or 16480 or 3555 or 7399 or 96 or 7400 or 25773 or 3557 or 85))
                continue;
            if (heldAbilityLoggedAt.TryGetValue(action.ActionId, out var at) && now - at < 5f) continue;
            var status = manager->GetActionStatus(ActionType.Action, action.ActionId, enemy.GameObjectId.Id);
            var canUse = ActionManager.CanUseActionOnTarget(action.ActionId, (GameObject*)enemyNative);
            var range = ActionManager.GetActionInRangeOrLoS(action.ActionId, (GameObject*)Plugin.ObjectTable.LocalPlayer!.Address, (GameObject*)enemyNative);
            if (status == 0 && canUse && range == 0) continue;
            heldAbilityLoggedAt[action.ActionId] = now;
            var recast = manager->GetRecastTimeElapsed(ActionType.Action, action.ActionId);
            var total = manager->GetRecastTime(ActionType.Action, action.ActionId);
            Core.DiagnosticLog.Info($"[PlayerAiHeld] {action.Key} {action.ActionId}: model ready, native status={status} canUse={canUse} " +
                $"range={range} recast={recast:F2}/{total:F2} gcd={CombatDragonsongP1Offense.GcdRemaining(playerModel):F2} " +
                $"dist={System.Numerics.Vector3.Distance(player.Position, enemy.Position):F1}.");
        }
    }

    internal static bool DsrMedicineWindow(string phase, uint job, float? time, (float Left, float UntilNext) burst, bool continuousThordan = false, bool lastFinalBurstStarted = false)
    {
        // An opener dose can return during Nidhogg's second raid-buff window. Keep the
        // last Thordan window available to a seat that could not weave the first dose.
        if (continuousThordan && phase == "P2" && job is 20 or 21 or 22 or 23 or 25 or 28)
            return time is >= 3f and <= 11f or >= 164f and <= 174f || job == 25 && time is >= 0f and < 3f;
        if (continuousThordan && job == 35 && phase == "P6" && time is >= 0f and <= 22f) return true;
        if (phase == "P7" && lastFinalBurstStarted) return true;
        if (phase == "P4.5" && CombatJobCatalog.Find(job)?.Role is "melee" or "ranged" or "caster") return false;
        return burst.UntilNext <= 4 || burst.Left >= 12 || phase is "P1" or "P5" && time is >= 0 and <= 8;
    }

    internal static bool HasScholarOpeningChain(SimEnemy target, ulong sourceId) => target.ActiveStatuses.Any(status =>
        status.StatusId == 1221 && status.SourceObject.Id == sourceId && status.RemainingTime > 0);

    internal static bool CanRecoverScholarOpeningMedicine(float? clock, double gcd, bool chainActive)
        => chainActive && clock is >= 11f and <= 30f && (gcd >= 1.2 || gcd <= .05);

    internal static bool NidhoggWhiteMageMedicineWindow(float? time, double gcd) =>
        time is >= 86f and <= 97f && (gcd >= 1.2 || gcd is >= 0 and <= .05);

    internal static bool TwinBlackMageLandingMedicineWindow(float? time) =>
        time > Scenarios.Dragonsong.P6Dragons.DragonsongP6State.PyreticEndAt + .3f &&
        time < Scenarios.Dragonsong.P6Dragons.DragonsongP6State.TouchdownTargetableAt - 1.2f;

    private bool TryUseDsrBurstMedicine(CombatJobModelBridge model, uint job)
    {
        if(Scenarios.Dragonsong.DragonsongFight.Of(game.World) is not{SourceOwnsActions:true} fight||
            model.Snapshot.GetProperty("level").GetInt32()!=90||IsP1Preparing||
            !CombatDragonsong90ActionPolicy.SourceCanAct(model))return false;
        var burst=fight.BurstWindowState(game.World);
        var time=fight.LogTime(game.World);
        var gcd = CombatDragonsongP1Offense.GcdRemaining(model);
        var continuous = fight.SourceOwnsP1Support && game.ActiveScenario is Scenarios.Dragonsong.DragonsongRun;
        var monkOpening = continuous && fight.Phase == "P2" && job == 20 && gcd is >= 0 and <= .05;
        var normal = (gcd >= 1.2 || monkOpening) && DsrMedicineWindow(fight.Phase, job, time, burst, continuous, continuous && fight.InLastFinalBurst(game.World));
        var recovery = continuous && fight.Phase == "P2" && job == 28 && time is >= 11f and <= 30f &&
            CanRecoverScholarOpeningMedicine(time, gcd, game.World.Children.OfType<SimEnemy>().Any(king => king.Targetable && king.IsAlive() &&
                king.BNpcBaseId == Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId.KingThordan && HasScholarOpeningChain(king, model.SourceActor.GameObjectId)));
        var whiteMage = continuous && fight.Phase == "P3" && job == 24 && NidhoggWhiteMageMedicineWindow(time, gcd);
        return (normal || recovery || whiteMage) && model.TryUseDsrMedicine();
    }

    internal static bool DsrDragoonTalonBlocked(bool selected, int level, uint job, uint action)
        => selected && level == 90 && job == 22 && action == 90;

    internal static bool P1DragoonReturnJump(System.Numerics.Vector3 position, System.Numerics.Vector3 destination,
        System.Numerics.Vector3 enemy, float meleeRange, double pullTime, out System.Numerics.Vector3 landing)
    {
        landing=position;
        if (!(pullTime is >= 0 and < 14.5 or >= 70.8 and < 79.7 or >= 89.2 and < 97.1 or >= 104.2 and < 132.5)) return false;
        var delta=new System.Numerics.Vector3(destination.X-position.X,0,destination.Z-position.Z);
        var distance=delta.Length();
        if(!float.IsFinite(distance)||distance<.5f||distance>25||!float.IsFinite(meleeRange)||meleeRange<=0||
            System.Numerics.Vector3.Distance(position,enemy)<=meleeRange)return false;
        landing=position+delta/distance*15;
        return new System.Numerics.Vector2(landing.X,landing.Z).Length()<21 &&
            System.Numerics.Vector3.Distance(landing,enemy)<System.Numerics.Vector3.Distance(position,enemy)-6 &&
            System.Numerics.Vector3.Distance(landing,enemy)<=meleeRange-.3f;
    }

    private unsafe (bool Accepted, ushort Before, ushort After)? TrySubmitPlayerDragoonReturn(SimEnemy enemy)
    {
        if(!PlayerOwnsP1Support || playerModelJob!=22 || playerModelActor is not {} player || playerModel is not {} model ||
            player.MoveDestination is not {} destination || player.PlannedDepartureAt!=null || player.MovementLocked ||
            FixedDragoonPlan(player,model) is not {} plan || !CombatDragonsong90ActionPolicy.SourceCanAct(model) ||
            !P1DragoonReturnJump(player.Position,destination,enemy.Position,3+player.HitboxRadius+enemy.HitboxRadius,
                game.World.Events.Elapsed-plan.Epoch,out var landing))return null;
        var action=model.Actions(94).FirstOrDefault(a=>a.Key=="ELUSIVE_JUMP" && OriginalP1ReferenceAction(a,false));
        var manager=ActionManager.Instance();
        var local=(FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address??0);
        if(action==null||manager==null||local==null||local->EntityId!=player.EntityId||
            local->GetGameObjectId().Id!=player.GameObjectId.Id||local->DrawObject==null||
            ActionManager.Addresses.AutoFaceTargetPosition.Value==0||
            manager->GetActionStatus(ActionType.Action,94,player.GameObjectId.Id)!=0||
            PendingPlayerBattleInput(local->CastInfo.IsCasting,manager->ActionQueued,manager->AnimationLock,
                manager->CastActionId!=0&&manager->CastTimeTotal>manager->CastTimeElapsed,manager->AreaTargetingActionId!=0,
                manager->LastUsedActionSequence,manager->LastHandledActionSequence)!=null)return null;
        var direction=System.Numerics.Vector3.Normalize(landing-player.Position);
        var face=new System.Numerics.Vector3(local->Position.X-direction.X*5,local->Position.Y,local->Position.Z-direction.Z*5);
        manager->AutoFaceTargetPosition(&face);
        var facing=new System.Numerics.Vector3(MathF.Sin(local->Rotation),0,MathF.Cos(local->Rotation));
        if(System.Numerics.Vector3.Dot(facing,-direction)<.995f)return null;
        var before=manager->LastUsedActionSequence;
        var accepted=manager->UseAction(ActionType.Action,94,player.GameObjectId.Id);
        if(accepted&&manager->LastUsedActionSequence!=before)
        {
            lastPlayerAiRequest=(94,player.GameObjectId.Id,manager->LastUsedActionSequence);
            Core.DiagnosticLog.Info($"[PlayerMeleeReturn] ElusiveJump sequence={manager->LastUsedActionSequence} from={player.Position} plannedLanding={landing} target={enemy.EntityId:X}");
        }
        return (accepted,before,manager->LastUsedActionSequence);
    }

    private Guid? submittedInterruptCast;

    private unsafe (bool Accepted, ushort Before, ushort After)? SubmitObservedP1Interrupt()
    {
        if (dragonsongCombat?.ObservedP1Interrupt(game.World, playerModelJob) is not { } interrupt ||
            submittedInterruptCast == interrupt.Execution || interrupt.Knight.Proxy is not { Exists: true } proxy ||
            Plugin.ObjectTable.LocalPlayer is not { } local) return null;
        var manager = ActionManager.Instance();
        if (manager == null || ActionManager.Addresses.UseAction.Value == 0 || ActionManager.Addresses.GetActionStatus.Value == 0 ||
            ActionManager.Addresses.GetActionInRangeOrLoS.Value == 0 || ActionManager.Addresses.CanUseActionOnTarget.Value == 0) return null;
        var target = BattleCharaProxy.PtrAt(proxy.Slot);
        var targetId = interrupt.Knight.GameObjectId.Id;
        if (target == null || target->EntityId != interrupt.Knight.EntityId || target->GetGameObjectId().Id != targetId ||
            target->DrawObject == null || !ActionManager.CanUseActionOnTarget(interrupt.Action, (GameObject*)target) ||
            ActionManager.GetActionInRangeOrLoS(interrupt.Action, (GameObject*)local.Address, (GameObject*)target) != 0 ||
            manager->GetActionStatus(ActionType.Action, interrupt.Action, targetId) != 0) return null;
        var before = manager->LastUsedActionSequence;
        if (!manager->UseAction(ActionType.Action, interrupt.Action, targetId)) return null;
        var after = manager->LastUsedActionSequence;
        if (after != before)
        {
            submittedInterruptCast = interrupt.Execution;
            lastPlayerAiRequest = (interrupt.Action, targetId, after);
        }
        return (true, before, after);
    }

    private unsafe (bool Accepted, ushort Before, ushort After)? SubmitAssignedPartyMove(DragonsongFight fight)
    {
        if (playerModelActor is not { } player || playerModel is not { } model || transport == null ||
            !CombatDragonsong90ActionPolicy.SourceCanAct(model)) return null;
        (bool Accepted, ushort Before, ushort After)? submission = null;
        bool Submit(uint id, SimCharacter recipient, CombatJobModelAction action)
        {
            if (!playerSourceActions.TryGetValue(id, out var key) || key != action.Key || model.Resource("MANA") < action.ManaCost ||
                Natives.Data.Action(id) is not { TargetArea: false } || !transport.TryBind(recipient, out _) ||
                recipient.Proxy is not { Exists: true } proxy) return false;
            if (ModelAiInput)
            {
                submission = SubmitModelAiAction(id, recipient, action.CastSeconds);
                return submission.HasValue;
            }
            var manager = ActionManager.Instance();
            if (Plugin.ObjectTable.LocalPlayer is not { } local || manager == null || ActionManager.Addresses.GetActionStatus.Value == 0 ||
                ActionManager.Addresses.UseAction.Value == 0 || ActionManager.Addresses.CanUseActionOnTarget.Value == 0 ||
                ActionManager.Addresses.GetActionInRangeOrLoS.Value == 0) return false;
            var target = BattleCharaProxy.PtrAt(proxy.Slot);
            var targetId = recipient.GameObjectId.Id;
            if (target == null || target->EntityId != recipient.EntityId || target->GetGameObjectId().Id != targetId ||
                target->DrawObject == null || !ActionManager.CanUseActionOnTarget(id, (GameObject*)target) ||
                ActionManager.GetActionInRangeOrLoS(id, (GameObject*)local.Address, (GameObject*)target) != 0 ||
                manager->GetActionStatus(ActionType.Action, id, targetId) != 0) return false;
            var before = manager->LastUsedActionSequence;
            if (!manager->UseAction(ActionType.Action, id, targetId)) return false;
            var after = manager->LastUsedActionSequence;
            submission = (true, before, after);
            if (after != before) lastPlayerAiRequest = (id, targetId, after);
            return true;
        }
        if (fight.SubmitAssignedMove(game.World, player, intent =>
                playerSourceActions.TryGetValue(intent.ActionId, out var key) && model.Actions(intent.ActionId).FirstOrDefault(a => a.Key == key) is { } action &&
                CombatPlannedNativeInput.IsOriginalInstantAbility(action) && Submit(intent.ActionId, intent.Target, action))) return submission;
        var group = playerModelJob switch { 28 => 186u, 24 => 133u, _ => 0u };
        if (group != 0 && fight.Phase == "P2" && fight.LogTime(game.World) is >= 27f and < 64f &&
            fight.GroupHealApproaching(game.World, player, group) && ModelActionMetadata(group) is { CanTargetSelf: true } metadata &&
            model.Actions(group).FirstOrDefault(a => a.AoeHeal && OriginalP1ReferenceAction(a, true)) is { } heal &&
            UsefulPlannedGroupSpell(player, heal, metadata) &&
            fight.StrengthGroupHealSlot(game.World, player, playerModelJob, group, heal.CastSeconds, metadata.EffectRange) != null)
            Submit(group, player, heal);
        return submission;
    }

    private unsafe (bool Accepted, ushort Before, ushort After)? SubmitPlayerDancePartner()
    {
        const uint action = 16006;
        if (!PlayerDragonsong && LocalEncounter90 == null || playerModelJob != 38 || playerModel is not { CanSelectDancePartner: true } ||
            playerModelActor is not { } dancer ||
            !playerSourceActions.TryGetValue(action, out var key) || key != "CLOSED_POSITION" ||
            SelectDancePartner(dancer, ModelActionMetadata(action)) is not { } partner) return null;
        return SubmitPlayerPartyAbility(action, dancer, partner);
    }

    private static unsafe double? ReadPlayerGcdRemaining(uint weaponskill)
    {
        var manager = ActionManager.Instance();
        if (manager == null || ActionManager.Addresses.GetRecastGroup.Value == 0 ||
            ActionManager.Addresses.GetRecastGroupDetail.Value == 0) return null;
        int group = manager->GetRecastGroup((int)ActionType.Action, weaponskill);
        if (group is < 0 or >= 80) return null;
        var recast = manager->GetRecastGroupDetail(group);
        if (recast == null) return null;
        return recast->IsActive ? Math.Max(0, recast->Total - recast->Elapsed) : 0;
    }

    private unsafe bool SubmitLevel100PlayerField(uint action, SimPlayer player, System.Numerics.Vector3 point, float cast)
    {
        if (!ReferenceEquals(game.Player, player) || player.ActionsLocked || !player.IsAlive() ||
            Plugin.ObjectTable.LocalPlayer is not { Level: 100 } local || local.EntityId != player.EntityId ||
            local.GameObjectId != player.GameObjectId.Id || Natives.Data.Action(action) is not { TargetArea: true } ||
            CombatJobCatalog.Find(local.ClassJob.RowId) is not { } job ||
            !CombatPlannedNativeInput.GroundInRange(local.Position, point,
                (job.Key == "PCT" && action == 34675 && game.PartyCombat?.PlayerGear?.Job == 42 ||
                 job.Key == "BLM" && action is (CombatDsrLeyLinesRules.Action or CombatDsrLeyLinesRules.Retrace) && game.PartyCombat?.PlayerGear?.Job == 25) ? 0 :
                    CombatGroundEffectRules.Embedded.Placement(job.Key, action, 100)?.PlacementRange ?? -1)) return false;
        return SubmitPlayerFieldInput(action, point) is { Accepted: true };
    }

    private unsafe (bool Accepted, ushort Before, ushort After)? SubmitPlayerFieldInput(uint action, System.Numerics.Vector3 point)
    {
        if (ActionManager.Addresses.GetActionStatus.Value == 0 || ActionManager.Addresses.UseActionLocation.Value == 0)
            return null;
        var manager = ActionManager.Instance();
        const ulong target = CombatPlannedNativeInput.GroundTarget;
        if (manager == null || manager->GetActionStatus(ActionType.Action, action, target) != 0) return null;
        var before = manager->LastUsedActionSequence;
        if (!manager->UseActionLocation(ActionType.Action, action, target, &point)) return null;
        var after = manager->LastUsedActionSequence;
        if (before != after) lastPlayerAiRequest = (action, target, after);
        return (true, before, after);
    }

    private unsafe (bool Accepted, ushort Before, ushort After)? SubmitPlayerPartyAbility(uint action, SimCharacter source, SimCharacter partner)
    {
        if (ModelAiInput)
            return playerModel?.Actions(action).FirstOrDefault(a => a.ActionId == action && a.Ready) is { } skill
                ? SubmitModelAiAction(action, partner, skill.CastSeconds) : null;
        if (!source.IsAlive() || source.ActionsLocked || partner.Proxy is not { Exists: true } proxy ||
            Plugin.ObjectTable.LocalPlayer is not { } local || local.EntityId != source.EntityId ||
            ActionManager.Addresses.GetActionStatus.Value == 0 || ActionManager.Addresses.UseAction.Value == 0 ||
            ActionManager.Addresses.CanUseActionOnTarget.Value == 0 || ActionManager.Addresses.GetActionInRangeOrLoS.Value == 0) return null;
        var manager = ActionManager.Instance();
        var target = BattleCharaProxy.PtrAt(proxy.Slot);
        var id = partner.GameObjectId.Id;
        if (manager == null || target == null || target->EntityId != partner.EntityId || target->GetGameObjectId().Id != id ||
            target->DrawObject == null) return null;
        bool level100Hostile = game.PartyCombat != null && partner is SimEnemy;
        if (action == 7549 && level100Hostile && source is SimPlayer player && EdenParty is { DragoonAiActive: true, OwnsPlayerJobState: true } &&
            (!CombatAutomaticInput.ControlsReady(player.Casting.IsBusy, manager->ActionQueued, manager->AnimationLock,
                manager->CastActionId != 0 && manager->CastTimeTotal > manager->CastTimeElapsed, manager->AreaTargetingActionId != 0) ||
             manager->LastUsedActionSequence != manager->LastHandledActionSequence)) return null;
        // Even checking an unavailable attack below can turn the local player towards its target.
        if (!ReferenceEquals(source, partner) && source is SimPlayer { HoldingAiFacing: true }) return null;
        if (level100Hostile && !source.MovementLocked && ActionManager.Addresses.AutoFaceTargetPosition.Value != 0 && !PlayerMustTravel(source))
        {
            System.Numerics.Vector3 position = target->Position;
            manager->AutoFaceTargetPosition(&position);
        }
        var status = manager->GetActionStatus(ActionType.Action, action, id);
        bool allowed = ActionManager.CanUseActionOnTarget(action, (GameObject*)target);
        var range = ActionManager.GetActionInRangeOrLoS(action, (GameObject*)local.Address, (GameObject*)target);
        // A moving ranged attacker can face the enemy between steering updates. Recheck
        // the native range after the turn, and keep the mechanic-facing hold above.
        if (level100Hostile && (source.Proxy?.ClassJob is 23 or 25 or 27 or 31 or 35 or 42 ||
            source is SimPlayer { Proxy.ClassJob: 38, MovementLocked: false, IsForcedMoving: false } &&
            PlayerAiEnabled && game.World.Party.IsBotDriven(source)) && status == 0 && allowed && range != 0 &&
            PlayerMustTravel(source) && ActionManager.Addresses.AutoFaceTargetPosition.Value != 0 &&
            game.PartyCombat?.Metadata(source, action) is { CanTargetHostile: true, EffectiveRange: > 0 } row &&
            CombatAttackTarget.InRange(source, (SimEnemy)partner, row.EffectiveRange))
        {
            System.Numerics.Vector3 position = target->Position;
            manager->AutoFaceTargetPosition(&position);
            range = ActionManager.GetActionInRangeOrLoS(action, (GameObject*)local.Address, (GameObject*)target);
        }
        if (status != 0 || !allowed || range != 0)
        {
            if (level100Hostile && Environment.TickCount64 >= nextEdenGateLog)
            {
                nextEdenGateLog = Environment.TickCount64 + 3000;
                float elapsed = manager->GetRecastTimeElapsed(ActionType.Action, action);
                float total = manager->GetRecastTime(ActionType.Action, action);
                Core.DiagnosticLog.Info($"[EdenPlayerInput] action={action} target={id:X} status={status} allowed={allowed} range={range} " +
                    $"recast={elapsed:F2}/{total:F2} distance={System.Numerics.Vector3.Distance(local.Position, target->Position):F2}");
            }
            return null;
        }
        var before = manager->LastUsedActionSequence;
        if (!manager->UseAction(ActionType.Action, action, id)) return null;
        var after = manager->LastUsedActionSequence;
        if (after != before) lastPlayerAiRequest = (action, id, after);
        return (true, before, after);
    }

    internal static CombatJobModelAction? CheckpointCarbuncle(DragonsongFight? fight, uint job, CombatJobModelBridge model)
        => job == 27 && fight is { SourceOwnsActions: true } && model.Snapshot.GetProperty("level").GetInt32() == 90
            ? model.MissingPersistentPetSpell() : null;

    private static uint BasicPlayerGcdAction(uint job) => job switch
    {
        19 => 9, 20 => 53, 21 => 31, 22 => 75, 23 => 16495, 24 => 25859, 25 => 142, 27 => 3579,
        28 => 25865, 30 => 2240, 31 => 7411, 32 => 3617, 33 => 25871, 34 => 7477, 35 => 7504,
        37 => 16137, 38 => 15989, 39 => 24373, 40 => 24312, 41 => 34606, 42 => 34650, _ => 0,
    };

    private unsafe (bool Accepted, ushort Before, ushort After)? SubmitPlayerAiInput()
    {
        playerAiGate = null;
        if (LocalEncounter90?.CombatComplete == true) { playerAiGate = "encounter complete"; return null; }
        if (IsP1Preparing)
        {
            if (SubmitPlayerDancePartner() is { } partner) return partner;
            TrySubmitPlayerP1Preparation(out var preparation);
            return preparation;
        }
        var opening = Scenarios.Dragonsong.DragonsongFight.Of(game.World);
        var precasting = opening?.OpeningPrecast == true;
        if (precasting && Scenarios.Dragonsong.DragonsongFight.OpeningSpell(playerModelJob) == 0) return null;
        if (playerModelActor is { } jumping && HoldingP3JumpFacing(jumping)) { playerAiGate = "directional jump facing"; return null; }
        if (LocalEncounter90 is { } facingEncounter && playerModelActor is { } steering &&
            (steering.HoldingAiFacing || facingEncounter.HoldsFacing(steering, Core.EnemyActions.CastSpec.ActionEffectOffset)))
        {
            // The numbered player must still press their assigned self resistance while facing out.
            if (playerModel is { RoleResistanceEnabled: true } resistanceModel &&
                CombatJobCatalog.Find(playerModelJob) is { } job &&
                CombatRoleResistance.For(job.Key, resistanceModel.BaseNumericProfile.Level) is { } rule &&
                facingEncounter.SupportFor(steering).Any(request => request.Action == rule.ActionId && request.Recipient == null) &&
                resistanceModel.Actions(rule.ActionId).Any(skill => skill.Ready && skill.ComboReady && skill.CastSeconds == 0))
                return SubmitPlayerPartyAbility(rule.ActionId, steering, steering);
            // Native hostile input can auto-face the target even if it fails.
            playerAiGate = "mechanic facing";
            return null;
        }
        if (!precasting && SubmitObservedP1Interrupt() is { } interrupt) return interrupt;
        if (!precasting && TrySubmitPlayerKnockbackResistance(out var resisted)) return resisted;
        if (!precasting && (LocalEncounter90 != null || RoomCombatPeer || opening is { SourceOwnsActions: true, P2Preparing: false }) &&
            playerModelActor is { } rescuer && playerModel is { } rescueModel &&
            Scenarios.PartyHealerRaise.RaiseId(playerModelJob) != 0 && game.World.Party.AllMembers().Any(m => m.Dead))
        {
            // Finish a reserved instant raise. Before starting a new one, let a
            // healer address a lethal cast or an injured living seat first.
            if (CombatHealerJobs.Find(playerModelJob) != null && !playerRescue.Reserved(game.World, rescuer) &&
                SubmitPlayerRecovery(rescuer, rescueModel, beforeRaise: true) is { } urgent) return urgent;
            if (playerRescue.Select(game.World, rescuer, rescueModel, ModelActionMetadata) is { } rescue &&
                playerSourceActions.TryGetValue(rescue.Action.ActionId, out var rescueKey) && rescueKey == rescue.Action.Key &&
                SubmitPlayerPartyAbility(rescue.Action.ActionId, rescuer, rescue.Target) is { } response)
            {
                if (response.Accepted) playerRescue.Submitted(game.World, rescuer, rescue.Action, rescue.Target);
                return response;
            }
            if (playerRescue.Reserved(game.World, rescuer)) { playerAiGate = "reserved instant raise"; return null; }
        }
        // A delegated seat can join an active plan without ever seeing the
        // preparatory GCD. Restore its missing pet before the next scheduled
        // damage spell consumes every available GCD. Raises and critical HP win.
        if (!precasting && PlayerDragonsong && playerModelJob is 27 or 28 &&
            playerModelActor is { IsForcedMoving: false } summoner && playerModel is { } summonModel &&
            (CombatCastMovement.CanWalkDuringCast(summoner) || !summoner.IsMoving && !PlayerMustTravel(summoner)) &&
            PrepareEncounterPet(summoner, summonModel) is { } missing &&
            SubmitPlayerPartyAbility(missing.ActionId, summoner, summoner) is { } restored) return restored;
        if (!precasting && TrySubmitPlayerP1Support(out var p1Planned)) return p1Planned;
        if (!precasting && TrySubmitPlayerPlannedSupport(out var planned)) return planned;
        if (!precasting && TrySubmitPlayerLimitBreak(out var limitBreak)) return limitBreak;
        if (!precasting && opening is { Phase: not "P1", P2Preparing: false, SourceOwnsActions: true } &&
            SubmitAssignedPartyMove(opening) is { } assigned) return assigned;
        if (!precasting && SubmitPlayerDancePartner() is { } dancePartner) return dancePartner;
        playerAiGate = "planned support";
        if (playerModelActor is not { } player || playerModel == null || transport == null) { playerAiGate = "no player model"; return null; }
        if (!precasting && (LocalEncounter90 != null || opening is { SourceOwnsActions: true } && CombatHealerJobs.Find(playerModelJob) != null) &&
            SubmitPlayerEncounterSupport(player, playerModel) is { } encounterSupport) return encounterSupport;
        if (!precasting && playerModelJob == 33 && AstrologianEyeHeal(player, playerModel, ModelActionMetadata) is { } eyeHeal &&
            playerSourceActions.TryGetValue(eyeHeal.Action.ActionId, out var healKey) && healKey == eyeHeal.Action.Key &&
            SubmitPlayerPartyAbility(eyeHeal.Action.ActionId, player, eyeHeal.Target) is { } eyeRecovery) return eyeRecovery;
        if (game.World.Party.AutoStop.Holding(game.World)) { playerAiGate = "waiting for final burn"; return null; }
        var mobileCast = CombatCastMovement.CanWalkDuringCast(player);
        var castMoving = !mobileCast && player.IsMoving;
        var castTravel = !mobileCast && PlayerMustTravel(player);
        // A checkpoint can start with no hostile target and an empty summon model in any phase.
        if (LocalEncounter90 != null && !castMoving && !castTravel && PrepareEncounterPet(player, playerModel) is { } petSpell &&
            SubmitPlayerPartyAbility(petSpell.ActionId, player, player) is { } summonInput) return summonInput;
        if (playerModelJob == 27 && !castMoving && !castTravel &&
            CheckpointCarbuncle(opening, playerModelJob, playerModel) is { ActionId: 25798 } carbuncle &&
            !HoldingP3JumpFacing(player, (float)carbuncle.CastSeconds) &&
            SubmitPlayerPartyAbility(carbuncle.ActionId, player, player) is { } petInput) return petInput;
        var selectedId = LocalEncounter90 != null && !ModelAiInput ? Plugin.TargetManager.Target?.GameObjectId : null;
        var enemy = LocalEncounter90 is { } encounter ? EncounterAutoTarget(encounter, player, selectedId) :
            BossModTrainingActive ? BossModTrainingTarget() : DragonsongPartyCombat.Target(game.World, player, CombatJobActionPolicy.RequiresMeleeTarget(playerModel));
        if (!precasting && enemy != null && playerModelJob == 24 && HealerThinAir(playerModel) is { } thinAir &&
            playerSourceActions.TryGetValue(thinAir.ActionId, out var thinAirKey) && thinAirKey == thinAir.Key &&
            SubmitPlayerPartyAbility(thinAir.ActionId, player, player) is { } freeSpell) return freeSpell;
        if (!precasting && playerModelJob == 24 && OptionalEncounterLily(player, playerModel, enemy) is { } lily &&
            SubmitPlayerPartyAbility(lily.ActionId, player, player) is { } lilyInput) return lilyInput;
        if (enemy == null && !precasting && TryPrepareBurstMedicine(player, playerModel)) return null;
        if (enemy == null && !precasting &&
            PrepareEncounterReturn(player, playerModel) is { } returnAction &&
            SubmitPlayerPartyAbility(returnAction.ActionId, player, player) is { } returnInput) return returnInput;
        if (enemy == null && !precasting && playerModelJob is 25 or 42 &&
            playerModel.Snapshot.GetProperty("level").GetInt32() == 90 &&
            CombatDragonsong90ActionPolicy.SourceCanAct(playerModel))
        {
            if (playerModelJob == 25)
            {
                uint downtimeId = playerModel.Resource("ASTRAL_FIRE") > 0 ? 149u :
                    playerModel.Resource("UMBRAL_ICE") > 0 && CombatJobActionPolicy.GcdRemaining(playerModel) <= .05 &&
                    (playerModel.Resource("UMBRAL_ICE") < 3 || playerModel.Resource("UMBRAL_HEART") < 3 ||
                     playerModel.Resource("MANA") < 10000 || CombatJobActionPolicy.ResourceRemaining(playerModel, "ENOCHIAN") is > 0 and < 9)
                        ? 16506u : 0u;
                if (downtimeId != 0 && playerModel.Actions(downtimeId).FirstOrDefault(a => a.ActionId == downtimeId && a.Ready) is { } blmIdle &&
                    SubmitPlayerPartyAbility(blmIdle.ActionId, player, player) is { } blmInput) return blmInput;
            }
            else if (!castMoving && !castTravel &&
                CombatJobActionPolicy.PreparePictomancerCanvas(playerModel, _ => false) is { } motif &&
                !HoldingP3JumpFacing(player, (float)motif.CastSeconds) &&
                SubmitPlayerPartyAbility(motif.ActionId, player, player) is { } motifInput) return motifInput;
        }
        var useModel = ModelAiInput;
        if (enemy == null || !transport.TryBind(enemy, out var target) || !useModel &&
            (ActionManager.Addresses.GetActionStatus.Value == 0 || ActionManager.Addresses.GetActionInRangeOrLoS.Value == 0 ||
            ActionManager.Addresses.CanUseActionOnTarget.Value == 0)) { playerAiGate = enemy == null ? "no target" : "target unbound"; return null; }
        var manager = useModel ? null : ActionManager.Instance();
        var enemyNative = useModel || enemy.Proxy == null ? null : BattleCharaProxy.PtrAt(enemy.Proxy.Slot);
        if (!useModel && (manager == null || enemyNative == null || enemyNative->EntityId != enemy.EntityId ||
            enemyNative->GetGameObjectId().Id != enemy.GameObjectId.Id || enemyNative->DrawObject == null))
        { playerAiGate = $"target {enemy.EntityId:X} native missing or undrawn"; return null; }
        if (!useModel && Plugin.TargetManager.Target?.GameObjectId != enemy.GameObjectId.Id &&
            !(selectedId.HasValue && game.World.Children.OfType<SimEnemy>().Any(e =>
                e.GameObjectId.Id == selectedId && CombatAttackTarget.Available(e))) &&
            Plugin.ObjectTable.SearchById(enemy.GameObjectId.Id) is { } selectedTarget && selectedTarget.Address == (nint)enemyNative)
            Plugin.TargetManager.Target = selectedTarget;
        if (LocalEncounter90 is { } encounterWindow)
            playerModel.BossModWindow = EncounterWindow(encounterWindow, player, playerModel, target!,
                mobileCast ? float.MaxValue : castMoving ? 0 : encounterWindow.NextImmediateMoveIn(player), castMoving);
        else if (!BossModTrainingActive && playerModel.Snapshot.GetProperty("level").GetInt32() == 90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { SourceOwnsActions: true } fight)
        {
            var burst = fight.BurstWindowState(game.World);
            playerModel.BossModWindow = new(DowntimeIn: fight.OutputDowntimeIn(game.World,player), Phase: fight.Phase,
                Now: game.World.Events.Elapsed, RaidBuffsLeft: ActiveRaidBuffsLeft(playerModel,target), RaidBuffsIn: burst.UntilNext,
                UntargetableDuration: playerModelJob == 21 ? fight.ThordanUntargetableDuration(game.World) : 0);
        }
        if (!precasting && playerModelJob == 33 && TrySelectAstrologianCard(player, playerModel, ModelActionMetadata,
                out var card, out var cardTarget) && playerSourceActions.TryGetValue(card!.ActionId, out var playKey) &&
            playKey == card.Key && SubmitPlayerPartyAbility(card.ActionId, player, cardTarget!) is { } played) return played;
        if (!precasting && (TryUseEncounterMedicine(playerModel, playerModelJob) ||
            TryUseDsrBurstMedicine(playerModel, playerModelJob))) return null;
        if (TrySubmitPlayerDragoonReturn(enemy) is {} reposition) return reposition;
        if (!useModel && ActionManager.Addresses.AutoFaceTargetPosition.Value != 0)
        {
            var position = new System.Numerics.Vector3(enemyNative->Position.X, enemyNative->Position.Y, enemyNative->Position.Z);
            manager->AutoFaceTargetPosition(&position);
        }
        var p6Area = UsesP6Area(Scenarios.Dragonsong.DragonsongFight.Of(game.World), playerModel.Snapshot.GetProperty("level").GetInt32());
        var currentFight = Scenarios.Dragonsong.DragonsongFight.Of(game.World);
        var sourceLevel = playerModel.Snapshot.GetProperty("level").GetInt32();
        var referenceHealer = !precasting && PlayerOwnsP1Support && UsesP1ReferenceHealer(player, playerModel);
        var recovery = referenceHealer && currentFight?.LogTime(game.World) is { } supportClock
            ? P1RecoveryBeforeImpact(player, playerModel, ModelActionMetadata, supportClock, castMoving) : null;
        bool SelfCircle(CombatJobActionMetadata meta) => LocalEncounter90 != null && meta.IsSelfCenteredCircle &&
            (sourceLevel == 90 || sourceLevel == 80 && meta.ActionId == 16539) ||
            sourceLevel == 90 && DsrSelfCenteredCircle(currentFight, meta);
        SimEnemy? secondaryDotTarget = null;
        SimCharacter? Recipient(CombatJobModelAction action)
        {
            var metadata = ModelActionMetadata(action.ActionId);
            if (secondaryDotTarget != null && action.ActionId is 16532 or 16540) return secondaryDotTarget;
            if (ReferenceEquals(action, recovery) && metadata is { CanTargetSelf: true, EffectRange: > 0 } &&
                action.AoeHeal && (action.CastSeconds == 0 || !castMoving)) return player;
            if(IsPlayerLeyLines(action))return player;
            if (metadata == null || action.Resurrection || action.Dispel || action.VitalState || action.DeathProtection ||
                action.FriendlyLink || action.PetCommandEffectActionId != 0 || action.HealingPotency > 0 && !((LocalEncounter90 != null || PlayerOwnsP1Support || p6Area && P6AreaShape(metadata)) && action.DamagePotency > 0) ||
                action.CastSeconds > 0 && castMoving ||
                Natives.Data.Action(action.ActionId) is { TargetArea: true }) return null;
            var offensive = action.DamagePotency > 0 || action.OverTime.ValueKind == System.Text.Json.JsonValueKind.Array &&
                action.OverTime.EnumerateArray().Any(e => !e.GetProperty("healing").GetBoolean()) ||
                metadata.CanTargetHostile && !metadata.CanTargetSelf && !metadata.CanTargetParty && !metadata.CanTargetAlly;
            if((PlayerOwnsP1Support || p6Area && P6AreaShape(metadata) || SelfCircle(metadata)) && offensive && metadata.Range == 0 && metadata.CanTargetSelf)return player;
            if (offensive && action.DamagePotency > 0 && LocalEncounter90 is { } current)
                return AimEncounterArea(current, player, enemy, metadata);
            return offensive ? enemy : metadata.CanTargetSelf ? player : metadata.CanTargetHostile ? enemy : null;
        }
        var checkEncounterArea = playerModel.Snapshot.GetProperty("level").GetInt32() == 90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { SourceOwnsActions: true, SourceOwnsP1Support: true } areaFight &&
            (areaFight.Phase == "P1" || areaFight.MeteorStrategy != null);
        var p1PositionClock = P1PositionClock(sourceLevel);
        uint RequestedAction(CombatJobModelAction action)
        {
            var id = action.ActionId;
            if (useModel || playerModelJob != 30 || sourceLevel != 90 ||
                currentFight is not { SourceOwnsActions: true } && LocalEncounter90 == null ||
                CombatJobNativeData.ContinuationMudraId(id) is not { } continuation || playerModel.Resource("MUDRA") <= 0 ||
                ActionManager.Addresses.GetAdjustedActionId.Value == 0) return id;
            return manager->GetAdjustedActionId(id) == continuation ? continuation : id;
        }
        bool NativeReady(CombatJobModelAction action)
        {
            if (action.CastSeconds > 0 && HoldingP3JumpFacing(player, (float)action.CastSeconds)) return false;
            if (action.CastSeconds > 0 && LocalEncounter90?.HoldsFacing(player, (float)action.CastSeconds) == true)
                return false;
            if (HoldsP1Displacement(action.ActionId, p1PositionClock)) return false;
            if (DsrDragoonTalonBlocked(PlayerDragonsong, playerModel.Snapshot.GetProperty("level").GetInt32(), playerModelJob, action.ActionId)) return false;
            if (CombatNavigationActions.BlocksTargetedGapCloser(action.ActionId, DragonsongPartyCombat.MeleeOrTank(player),
                    player.Position, player.HitboxRadius, enemy.Position, enemy.HitboxRadius, player.MoveDestination,
                    player.IsForcedMoving || player.MovementLocked || player.HoldingAiFacing || PlayerMustTravel(player) ||
                    LocalEncounter90?.HoldsPosition(player, enemy) == true,
                    AiDepartureAt(player, action.ActionId), game.World.Events.Elapsed)) return false;
            if (CombatNavigationActions.IsTargetedGapCloser(action.ActionId) && playerModel.Snapshot.GetProperty("level").GetInt32() == 90 &&
                Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P6", SourceOwnsActions: true, SourceOwnsP6Healing: true } dragons &&
                dragons.LogTime(game.World) is { } p6Time && Scenarios.Dragonsong.P6Dragons.DragonsongP6MoguAi.JumpDisplacesMechanic(
                    action.ActionId is 96 or 7506 or 16478 or 16480 or 36951 ? action.ActionId : 7506u, p6Time, player.Position, enemy.Position, enemy.HitboxRadius)) return false;
            if (CombatNavigationActions.IsTargetedGapCloser(action.ActionId) &&
                Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true } final &&
                final.LogTime(game.World) is { } clock &&
                (game.ActiveScenario is Scenarios.Dragonsong.DragonsongRun run ? run.Current : game.ActiveScenario)
                    is Scenarios.Dragonsong.P7DragonKing.DragonsongP7Scenario king && king.UnsafeExaflareJump(clock, player, enemy)) return false;
            if(IsPlayerLeyLines(action))return !useModel && PlayerLeyLinesReady(action,out _);
            var recipient = Recipient(action);
            if (checkEncounterArea && action.DamagePotency > 0 && recipient != null &&
                ModelActionMetadata(action.ActionId) is { CastType: 2 or 3 or 4 } shape &&
                (player.IsForcedMoving || EncounterAreaTokens(player, recipient, shape, liveHostileCircle: true).Count == 0)) return false;
            if (action.DamagePotency > 0 && recipient != null && ModelActionMetadata(action.ActionId) is { } p6Shape &&
                (p6Area && P6AreaShape(p6Shape) || SelfCircle(p6Shape)) &&
                (LocalEncounter90 != null
                    ? ManualAreaTokens(game.World, transport!, playerModel, player, recipient, p6Shape,
                        Core.Combat.Player.PlayerTargeting.EffectArea(p6Shape))
                    : EncounterAreaTokens(player, recipient, p6Shape)).Count == 0) return false;
            if (useModel) return recipient != null && playerSourceActions.ContainsKey(action.ActionId) &&
                (recipient == player || CombatDragonsongP1Offense.CanSubmit(action, ModelActionMetadata(action.ActionId),
                    player.Position, player.HitboxRadius, recipient.Position, recipient.HitboxRadius, castMoving));
            var proxy = recipient?.Proxy;
            var native = proxy == null ? null : BattleCharaProxy.PtrAt(proxy.Slot);
            var requestId = RequestedAction(action);
            return native != null && native->EntityId == recipient!.EntityId && native->GetGameObjectId().Id == recipient.GameObjectId.Id &&
                native->DrawObject != null && ActionManager.CanUseActionOnTarget(requestId, (GameObject*)native) &&
                manager->GetActionStatus(ActionType.Action, requestId, recipient.GameObjectId.Id) == 0 &&
                ActionManager.GetActionInRangeOrLoS(requestId, (GameObject*)Plugin.ObjectTable.LocalPlayer!.Address, (GameObject*)native) == 0;
        }
        bool FutureGcd(CombatJobModelAction action)
        {
            if(!enemy.IsAlive()||!enemy.Targetable||enemy.Health<=(game.World.Numbers?.HealthFloor(enemy.BNpcBaseId)??0)||
                (LocalEncounter90?.QuoteDamage(player, enemy) ?? Scenarios.Dragonsong.DragonsongFight.QuoteOutgoingDamage(game.World,player,enemy,CombatDamageCategory.Direct)).State!=CombatDamageAdmissionState.Allowed||
                !CombatDragonsongP1Offense.CanSubmit(action,ModelActionMetadata(action.ActionId),player.Position,player.HitboxRadius,
                    enemy.Position,enemy.HitboxRadius,castMoving))return false;
            if (useModel) return true;
            var native=enemy.Proxy==null?null:BattleCharaProxy.PtrAt(enemy.Proxy.Slot);
            return native!=null&&native->EntityId==enemy.EntityId&&native->GetGameObjectId().Id==enemy.GameObjectId.Id&&native->DrawObject!=null&&
                ActionManager.CanUseActionOnTarget(action.ActionId,(GameObject*)native)&&
                ActionManager.GetActionInRangeOrLoS(action.ActionId,(GameObject*)Plugin.ObjectTable.LocalPlayer!.Address,(GameObject*)native)==0;
        }
        if (!useModel) DiagnoseHeldPlayerAbilities(player, enemy, enemyNative, manager);
        var drgPlan = FixedDragoonPlan(player, playerModel);
        var selected = precasting ? opening!.SelectOpeningSpell(game.World, player, playerModel) : BossModTrainingActive
            ? CombatBossModBlm90.Select(CombatBossModBlm90.Profile90, playerModel, target, ModelActionMetadata, NativeReady, moving: castMoving)
            : drgPlan != null
            ? SelectFixedDragoonOffense(drgPlan, target!, ModelActionMetadata, NativeReady, FutureGcd,
                action => HoldPlayerP1Resource(action), player.IsMoving, PlayerMustTravel(player))
            : referenceHealer ? recovery != null && NativeReady(recovery) ? recovery : P1ReferenceFiller(player, playerModel, NativeReady, castMoving)
            : PlayerOwnsP1Support
            ? CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, playerModel, target!, ModelActionMetadata,
                NativeReady, action => HoldPlayerP1Resource(action)||Scenarios.Dragonsong.DragonsongFight.Of(game.World)!
                    .HoldsP1Axis(game.World,player,playerModel,action),castMoving,!mobileCast && player.MoveDestination!=null,futureGcdAdmission:FutureGcd)
            // P2-P7 used the ability-first generic priority: the player DRG opened with four oGCDs, never took the
            // Vorpal/Heavens' branch (32 Disembowels, 15 Chaotic Springs) and never used Life Surge (game run 2026-11-14 14:14).
            : ContinuousDragoonFight(player, playerModel) is { } drgFight
            ? SelectContinuousDragoonOffense(player, playerModel, drgFight, target!, ModelActionMetadata, NativeReady,
                FutureGcd, player.IsMoving, PlayerMustTravel(player))
            : LocalEncounter90?.Sync.IsLevel80() == true
            ? CombatJobActionPolicy.Select80(playerModel, target!, ModelActionMetadata,
                action => HoldPlayerPlannedResource(action) || !NativeReady(action), castMoving)
            : UsesEncounterWeave(playerModel) || UsesPlayerDragonsongWeave()
            ? CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, playerModel, target!, ModelActionMetadata,
                NativeReady, action => HoldPlayerPlannedResource(action), castMoving, castTravel,
                futureGcdAdmission: FutureGcd, lateStardiver: true, prioritizeThordanDragonActions:
                    Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P2" or "P3" or "P6", SourceOwnsActions: true, SourceOwnsP1Support: true },
                    ordinaryEncounter: LocalEncounter90 != null)
            : CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90, playerModel, target!, ModelActionMetadata,
                action => HoldPlayerPlannedResource(action) || !NativeReady(action), movementRequired: castTravel,
                moving: playerModelJob == 42 && currentFight?.Phase == "P6" ? castMoving || castTravel : null);
        if (p6Area && playerModelJob is 23 or 28 || LocalEncounter90 != null && playerModelJob is 19 or 23 or 25 or 28 or 34)
            selected = P6TwoTargetAction(player, enemy, playerModel, selected, ModelActionMetadata,
                a => HoldPlayerPlannedResource(a) || !NativeReady(a));
        if (LocalEncounter90 != null)
            selected = EncounterAreaGcd(player, enemy, playerModel, selected, ModelActionMetadata,
                a => HoldPlayerPlannedResource(a) || !NativeReady(a));
        if (!precasting && (PlayerOwnsP1Support || drgPlan != null || UsesPlayerDragonsongWeave() || UsesEncounterWeave(playerModel)) && !UsesP1ReferenceHealer(player, playerModel))
            selected = CombatDragonsongP1Offense.SelectUtility(playerModel, selected, ModelActionMetadata,
                NativeReady, action => CombatDragonsongP1Offense.CanSubmit(action, ModelActionMetadata(action.ActionId),
                    player.Position, player.HitboxRadius, enemy.Position, enemy.HitboxRadius, castMoving),
                playerModel.Resource("MANA") < 6000) ?? selected;
        if (!precasting && playerModelJob == 27 && sourceLevel == 90 && currentFight is { SourceOwnsActions: true, Phase: not "P3" } &&
            !castMoving && !castTravel && playerModel.MissingPersistentPetSpell() is { } summon && NativeReady(summon))
            selected = summon;
        if (playerModelJob is 24 or 28 &&
            SecondHealerDot(player, enemy, playerModel, selected, ModelActionMetadata) is { } dot)
        {
            secondaryDotTarget = dot.Target;
            if (NativeReady(dot.Action)) selected = dot.Action;
            else secondaryDotTarget = null;
        }
        if (LocalEncounter90?.AssignedAbility(player, enemy) is { } assignedAbility &&
            playerModel.Actions(assignedAbility).FirstOrDefault(a => a.ActionId == assignedAbility &&
                CombatPlannedNativeInput.IsOriginalInstantAbility(a) && NativeReady(a)) is { } requested)
            selected = requested;
        if (selected == null || !NativeReady(selected))
        {
            playerAiGate = selected == null
                ? $"nothing selected target={enemy.EntityId:X} dist={System.Numerics.Vector3.Distance(player.Position, enemy.Position):F1} moving={player.IsMoving} travel={PlayerMustTravel(player)}"
                : useModel ? $"{selected.Key} {selected.ActionId} not admitted by player model"
                : $"{selected.Key} {selected.ActionId} refused natively status={manager->GetActionStatus(ActionType.Action, RequestedAction(selected), Recipient(selected)?.GameObjectId.Id ?? 0)}";
            return null;
        }
        if(IsPlayerLeyLines(selected))return SubmitPlayerLeyLines(selected);
        var recipient = Recipient(selected)!;
        if (useModel) return SubmitModelAiAction(selected.ActionId, recipient, selected.CastSeconds);
        if (TrySubmitFixedDragoonInput(selected, recipient, NativeReady, out var fixedInput)) return fixedInput;
        var before = manager->LastUsedActionSequence;
        var requestId = RequestedAction(selected);
        var accepted = manager->UseAction(ActionType.Action, requestId, recipient.GameObjectId.Id);
        if (accepted && manager->LastUsedActionSequence != before)
        {
            lastPlayerAiRequest = (requestId, recipient.GameObjectId.Id, manager->LastUsedActionSequence);
            opening?.OpeningCastStarted(game.World, player, selected.ActionId, selected.CastSeconds);
        }
        return (accepted, before, manager->LastUsedActionSequence);
    }
}
