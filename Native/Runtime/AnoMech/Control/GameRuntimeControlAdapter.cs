#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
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
    private readonly DutyRegistry duties;
    private readonly CombatCalibrationControl? calibration;
    private readonly ClientCombatRuntime? combat;
    private readonly PracticeJobOverride practiceJob;
    private Func<bool>? readiness;
    private Action<ControlOutcome>? completed;
    // The console's player AI is on unless the user turned it off (user, 2026-11-13: the player had no
    // AI for mechanics or damage, so an HP-gated boss never fell).
    private bool playerAiChosen;
    private ControlOutcome? result;
    private PracticeJobPreparationCommand? practiceJobCommand;
    private DateTime deadline;
    private object? zoneIdentity, runIdentity, scenarioIdentity;
    private string phaseIdentity = "";
    private bool endedIdentity;
    private object? practiceActionRun;
    private object? practiceCureRun;
    private int practiceCureAttempts;
    private int practiceCureIIRequests;
    public long Revision { get; private set; }

    public GameRuntimeControlAdapter(RuntimeGame game, DutyRegistry duties, CombatCalibrationControl? calibration = null, ClientCombatRuntime? combat = null)
    {
        this.game = game; this.duties = duties; this.calibration = calibration; this.combat = combat;
        practiceJob = new(() => WorldReady() && game.Mode == SessionMode.Local && game.ActiveScenario == null);
    }

    public void Tick()
    {
        calibration?.Tick();
        combat?.Tick();
        ObserveIdentity();
        if (completed == null) return;
        if (practiceJobCommand != null) result = practiceJobCommand.Tick();
        if (result is { Succeeded: false }) Finish(result);
        else if (result != null && (readiness?.Invoke() ?? true)) Finish(result);
        else if (DateTime.UtcNow >= deadline) Finish(new(false, "Completion was not observed before the deadline. Native session ownership is retained; inspect state before continuing."));
    }

    private void ObserveIdentity()
    {
        var phase = duties.Active?.CurrentPhaseId ?? "";
        var ended = game.LastRun?.Ended ?? false;
        if (!ReferenceEquals(zoneIdentity, game.Zone) || !ReferenceEquals(runIdentity, game.LastRun)
            || !ReferenceEquals(scenarioIdentity, game.ActiveScenario) || phaseIdentity != phase || endedIdentity != ended)
        {
            zoneIdentity = game.Zone; runIdentity = game.LastRun; scenarioIdentity = game.ActiveScenario;
            phaseIdentity = phase; endedIdentity = ended; Revision++;
        }
    }

    private void Finish(ControlOutcome outcome)
    {
        var callback = completed;
        completed = null; readiness = null; result = null;
        practiceJobCommand?.Cancel(); practiceJobCommand = null;
        callback?.Invoke(outcome);
    }

    private void Await(Action<ControlOutcome> callback, Func<bool> ready, Action<Action<ControlOutcome>> submit, int timeoutSeconds = 20)
    {
        if (completed != null) throw new InvalidOperationException("Another runtime operation is still executing.");
        completed = callback; readiness = ready; result = null; deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        try { submit(outcome => result = outcome); }
        catch
        {
            completed = null; readiness = null; result = null;
            practiceJobCommand?.Cancel(); practiceJobCommand = null;
            practiceJob.CancelWeaponPreparation();
            throw;
        }
    }

    public void Begin(ControlCommand command, Action<ControlOutcome> callback)
    {
        if (Plugin.Multiplayer.IsConnected) throw new InvalidOperationException("Local control is unavailable in a multiplayer session.");
        if (command.action is ("enter" or "start" or "jump" or "restart") && NativePetRetirementState.Capture().BlockReason is { } retirementBlock)
            throw new InvalidOperationException(retirementBlock);
        var duty = duties.Find(command.dutyId ?? "");
        switch (command.action)
        {
            case "enter":
                RequireAvailable(duty, command.phaseId, false);
                if (duty!.OwnsCurrentSession != true) combat?.CaptureBeforeEntry();
                Await(callback, () => duty!.OwnsCurrentSession && WorldReady(), done => duty!.Enter(done));
                break;
            case "start": case "jump": case "restart":
                RequireAvailable(duty, command.phaseId, command.action != "restart");
                if(practiceJob.OwnsActualMnk100&&practiceJob.ConfirmedMnk100==null)
                    throw new InvalidOperationException("Restore the changed MNK100 context before starting or changing a practice run.");
                if(practiceJob.OwnsActualDsr&&practiceJob.ConfirmedActualDsr==null)
                    throw new InvalidOperationException("Restore the changed actual DSR attributes before starting or changing a practice run.");
                if (!duty!.OwnsCurrentSession || !WorldReady()) throw new InvalidOperationException("Enter this duty and wait for native readiness first.");
                var requiresPlayerCombat = command.dutyId == "dragonsong";
                if (requiresPlayerCombat)
                {
                    if (combat == null) throw new InvalidOperationException("Dragonsong player combat is unavailable.");
                    if (!practiceJob.Active)
                    {
                        if (game.ActiveScenario != null || !PracticeJobInputIdle())
                            throw new InvalidOperationException("Re-enter Dragonsong in ready state before initializing player damage.");
                        (Core.Native.Interfaces.Natives.UserActions as Core.UserActions.UserActions)?.CancelPendingForPracticeJob();
                        practiceJob.ApplyActualDsr(combat.ActualDsrCapture, combat.ConfiguredAttributeParty);
                        Revision++;
                    }
                    combat.PrepareDragonsongRun();
                    if (!playerAiChosen && !combat.PlayerAiEnabled && combat.CanEnablePlayerAi) { combat.ConfigurePlayerAi(true); Revision++; }
                }
                Await(callback, () => duty.OwnsCurrentSession && game.ActiveScenario != null &&
                        (!requiresPlayerCombat || combat!.DragonsongPlayerReady),
                    done => { if (command.action == "start") duty.Start(command.phaseId, command.seed, done);
                        else if (command.action == "jump") duty.Jump(command.phaseId, command.seed, done);
                        else duty.Restart(command.seed, done); });
                break;
            case "leave":
                Await(callback, () => game.Zone == null && ZoneControl.Current?.IsContained != true && NativePetRetirementState.Capture().Clear,
                    done => { game.Leave(); done(new(true, "The original world and transport were restored.")); }, timeoutSeconds: 75);
                break;
            case "setPresentation":
                if (!WorldReady() || game.Mode != SessionMode.Local || Plugin.Presentation is not { } presentation)
                    throw new InvalidOperationException("请先进入本地练习场地。");
                presentation.Configure(command.playerAlias, command.enabled);
                Revision++;
                callback(new(true, presentation.Status));
                break;
            case "setInvincible":
                game.GodMode = command.enabled;
                callback(new(game.GodMode == command.enabled, "Invincibility updated in the client runtime."));
                break;
            case "setSpeed":
                if (!float.IsFinite(command.speed) || command.speed < .1f || command.speed > 3f) throw new ArgumentOutOfRangeException(nameof(command.speed), "Mechanic speed must be between 0.1 and 3.");
                game.EventTimeScale = command.speed;
                callback(new(true, "Mechanic clock speed updated; native animation speed is unchanged."));
                break;
            case "setPlayerAi":
                if (combat == null || command.enabled && (completed != null || !WorldReady()))
                    throw new InvalidOperationException("Wait for the ready local practice arena before enabling player AI.");
                combat.ConfigurePlayerAi(command.enabled);
                playerAiChosen = true;
                Revision++;
                callback(new(true, "Player AI updated for this local practice instance."));
                break;
            case "setNpc": SetNpc(command.npc, callback); break;
            case "setPlayerRole":
                if (completed != null || !WorldReady()) throw new InvalidOperationException("Wait for ready state before selecting the player seat.");
                NpcControlService.For(game).ConfigurePlayerRole(command.role);
                Revision++;
                callback(new(true, "Player seat saved for next Start/Restart; the local player's job is unchanged."));
                break;
            case "setActualDsrAttributes":
            case "setActualDsrPartyAttributes":
                if(completed!=null||!WorldReady()||game.Mode!=SessionMode.Local||game.ActiveScenario!=null||combat?.IsDsrAttributeWorld!=true||!PracticeJobInputIdle())
                    throw new InvalidOperationException("Select actual DSR attributes in the ready local DSR or training world.");
                (Core.Native.Interfaces.Natives.UserActions as Core.UserActions.UserActions)?.CancelPendingForPracticeJob();
                practiceJob.ApplyActualDsr(combat.ActualDsrCapture,command.action=="setActualDsrPartyAttributes"?combat.ConfiguredAttributeParty:null);Revision++;
                callback(new(true,System.Text.Json.JsonSerializer.Serialize(practiceJob.CaptureSnapshot(),ControlJson.Options)));
                break;
            case "setPracticeJob":
                var actual100=command.playerJob==20&&command.playerLevel==100;
                if (completed != null || !WorldReady() || game.Mode != SessionMode.Local || game.ActiveScenario != null ||
                    (command.playerLevel != 90&&!actual100) || command.playerJob != 0 && Core.Combat.CombatJobCatalog.Find((uint)command.playerJob) == null || !PracticeJobInputIdle())
                    throw new InvalidOperationException("Select a reviewed practice90 or actual current-equipment MNK100 profile in the ready local duty.");
                if(actual100)
                {
                    (Core.Native.Interfaces.Natives.UserActions as Core.UserActions.UserActions)?.CancelPendingForPracticeJob();
                    practiceJob.ApplyActualMnk100();Revision++;
                    callback(new(true,System.Text.Json.JsonSerializer.Serialize(practiceJob.CaptureSnapshot(),ControlJson.Options)));
                    break;
                }
                if (command.playerJob != 0 && !practiceJob.CanApply((uint)command.playerJob, command.playerLevel, out var rejection))
                    throw new InvalidOperationException(rejection);
                if (command.playerJob == 0)
                {
                    (Core.Native.Interfaces.Natives.UserActions as Core.UserActions.UserActions)?.CancelPendingForPracticeJob();
                    practiceJob.Restore(); Revision++;
                    callback(new(true, System.Text.Json.JsonSerializer.Serialize(practiceJob.CaptureSnapshot(), ControlJson.Options)));
                    break;
                }
                var preparedWorld = game.World;
                var preparedZone = game.Zone;
                Await(callback, () => true, _ =>
                {
                    practiceJob.BeginWeaponPreparation((uint)command.playerJob, command.playerLevel);
                    practiceJobCommand = new(
                        () => ReferenceEquals(game.World, preparedWorld) && ReferenceEquals(game.Zone, preparedZone) &&
                            WorldReady() && game.Mode == SessionMode.Local && game.ActiveScenario == null && PracticeJobInputIdle(),
                        practiceJob.PollWeaponPreparation,
                        () =>
                        {
                            (Core.Native.Interfaces.Natives.UserActions as Core.UserActions.UserActions)?.CancelPendingForPracticeJob();
                            practiceJob.CommitWeaponPreparation(); Revision++;
                        },
                        practiceJob.CancelWeaponPreparation,
                        () => System.Text.Json.JsonSerializer.Serialize(practiceJob.CaptureSnapshot(), ControlJson.Options));
                }, timeoutSeconds: 7);
                break;
            case "validatePracticeCure":
                callback(new(true, System.Text.Json.JsonSerializer.Serialize(ValidatePracticeCure(), ControlJson.Options)));
                return;
            case "validatePracticeAction":
                callback(new(true, System.Text.Json.JsonSerializer.Serialize(ValidatePracticeAction(), ControlJson.Options)));
                break;
            case "validatePracticeJobInput":
                callback(new(true, System.Text.Json.JsonSerializer.Serialize(ValidatePracticeJobInput(), ControlJson.Options)));
                break;
            case "validatePracticeBarrageBuff":
            case "validatePracticeBarrageShot":
                callback(new(true, System.Text.Json.JsonSerializer.Serialize(ValidatePracticeBarrage(command.action=="validatePracticeBarrageShot"), ControlJson.Options)));
                break;
            case "validatePracticeJobSupport":
                callback(new(true, System.Text.Json.JsonSerializer.Serialize(ValidatePracticeJobSupport(command.playerActionId,command.playerActionTarget), ControlJson.Options)));
                break;
            case "validatePracticeJobGround":
                callback(new(true, System.Text.Json.JsonSerializer.Serialize(ValidatePracticeJobGround(command.playerActionId), ControlJson.Options)));
                break;
            case "validatePracticeAdlo":
                callback(new(true,System.Text.Json.JsonSerializer.Serialize(ValidatePracticeAdloquium(),ControlJson.Options)));
                break;
            case "validateAllJobs":
                if (completed != null || game.Zone != null || combat == null) throw new InvalidOperationException("All-job validation requires idle local runtime.");
                callback(new(true, System.Text.Json.JsonSerializer.Serialize(combat.ValidateAllJobEngines(), ControlJson.Options)));
                break;
            case "armCalibration": case "stopCalibration":
                callback(calibration?.Execute(command.action) ?? new(false, "Calibration is unavailable."));
                break;
            case "refreshCombatProfile":
                callback(combat?.RefreshProfile()??new(false,"Combat profile capture is unavailable."));
                break;
            case "armEncounterIncomingReference":
                if (completed != null || combat?.CanArmEncounterIncomingReference != true)
                    throw new InvalidOperationException("A fresh early unprotected owned P1 run is required for the explicit incoming reference.");
                callback(new(true, System.Text.Json.JsonSerializer.Serialize(combat.ArmEncounterIncomingReference(), ControlJson.Options)));
                break;
            case "configureNextRunNpcAi":
                if (completed != null || combat?.CanConfigureNextRunNpcAi != true)
                    throw new InvalidOperationException("Configure party AI in the ready local world before starting a run.");
                callback(new(true, System.Text.Json.JsonSerializer.Serialize(combat.ConfigureNextRunNpcAi(command.enabled), ControlJson.Options)));
                break;
            case "configureNextRunDirectHits":
                if (completed != null || combat?.CanConfigureNextRunDirectHits != true)
                    throw new InvalidOperationException("Configure direct-hit numerical settlement before starting a run.");
                callback(new(true, System.Text.Json.JsonSerializer.Serialize(combat.ConfigureNextRunDirectHits(command.enabled), ControlJson.Options)));
                break;
            case "validateNpcHealing":
                if (completed != null || combat?.CanValidateNpcHealing != true)
                    throw new InvalidOperationException("The controlled NPC healing validation is unavailable in the current runtime state.");
                var validation = combat.ValidateNpcHealingReference();
                callback(new(true, System.Text.Json.JsonSerializer.Serialize(validation, ControlJson.Options)));
                break;
            case "validateHealerBarrier":
                if(completed!=null||combat?.CanValidateNpcHealing!=true)
                    throw new InvalidOperationException("The controlled healer barrier fixture is unavailable in the current runtime state.");
                callback(new(true,System.Text.Json.JsonSerializer.Serialize(combat.ValidateHealerBarrierReference(),ControlJson.Options)));
                break;
            case "validateNpcDefense":
                if (completed != null || combat?.CanValidateNpcDefense != true)
                    throw new InvalidOperationException("The controlled NPC defense validation is unavailable in the current runtime state.");
                var defenseValidation = combat.ValidateNpcDefenseReference();
                callback(new(true, System.Text.Json.JsonSerializer.Serialize(defenseValidation, ControlJson.Options)));
                break;
            default: throw new InvalidOperationException("Unsupported control command.");
        }
    }

    private static void RequireAvailable(IControlDuty? duty, string phaseId, bool phaseRequired)
    {
        var info = duty?.Describe();
        if (info?.available != true) throw new InvalidOperationException("This duty is not available for execution; inspect its validation status.");
        if (phaseRequired && !info.phases.Any(p => p.id == phaseId && p.available)) throw new InvalidOperationException("The requested phase preset is unavailable.");
    }

    private unsafe bool WorldReady()
    {
        if (game.Zone == null || ZoneControl.Current?.IsContained != true || !game.World.Map.IsInInstance) return false;
        var main = GameMain.Instance();
        return main != null && main->CurrentTerritoryTypeId == game.Zone.TerritoryId
            && main->TransitionTerritoryTypeId == game.Zone.TerritoryId && main->TerritoryLoadState == 2 && main->TerritoryTransitionState == 2;
    }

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
            Await(callback, () => change?.IsObserved == true, done =>
            {
                Revision++;
                change = NpcControlService.For(game).Configure(role, settings.presetId, settings.classJob);
                done(new(true, change.Message));
            });
            return;
        }
        var actor = Actors().SingleOrDefault(a => Id(a) == settings.id && a is SimNpc);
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
            Await(callback, () => actor.EntityId == id && actor.Proxy is { Exists: true } current && Vector3.Distance(current.Position, nativePosition) < .1f,
                done => { actor.SetPosition(position); done(new(true, "NPC scenario-local position observed.")); });
        }
        else if (settings.operation == "rotate")
        {
            if (!float.IsFinite(settings.rotation) || MathF.Abs(settings.rotation) > MathF.PI * 2) throw new ArgumentOutOfRangeException(nameof(settings.rotation));
            var id = actor.EntityId;
            Await(callback, () => actor.EntityId == id && actor.Proxy is { Exists: true } current && MathF.Abs(MathF.IEEERemainder(current.Rotation - settings.rotation, MathF.PI * 2)) < .05f,
                done => { actor.SetRotation(settings.rotation); done(new(true, "NPC world rotation observed.")); });
        }
        else throw new InvalidOperationException("This NPC operation is not implemented. Arbitrary model/HP/target and action changes are unavailable; select a standard opening preset for job and appearance changes.");
    }

    internal static bool DutyComplete(Scenarios.IScenario? scenario, SessionStatus? result) => scenario switch
    {
        Scenarios.Dragonsong.DragonsongRun { FinalVictory: true } => result == SessionStatus.Succeeded,
        Scenarios.Dsr.DsrScenario { Encounter.Cleared: true } => true,
        Scenarios.Fru.Encounter.FruEncounterScenario { CanComplete: true } => result == SessionStatus.Succeeded,
        _ => false,
    };

    public RuntimeSnapshot Capture()
    {
        ObserveIdentity();
        var active = duties.Active;
        var catalog = duties.Describe();
        var retirements = NativePetRetirementState.Capture();
        var entryBlock = retirements.BlockReason ?? (game.Zone == null ? ZoneControl.StartBlockedReason(out _) ?? "" : "");
        if (game.Zone == null && entryBlock.Length == 0 && ZoneControl.Current is { KeepaliveReady: false })
            entryBlock = "等待旅馆内正常在线心跳后再进入本地练习。";
        var capabilities = new List<string> { "command.leave", "command.setInvincible", "command.setSpeed" };
        if (WorldReady() && game.Mode == SessionMode.Local && Plugin.Presentation != null) capabilities.Add("command.setPresentation");
        if (combat?.PlayerAiEnabled == true || completed == null && WorldReady() && combat?.CanEnablePlayerAi == true)
            capabilities.Add("command.setPlayerAi");
        if (calibration != null && Plugin.ClientState.IsLoggedIn && game.Zone == null && ZoneControl.Current?.IsContained != true)
            capabilities.AddRange(["command.armCalibration", "command.stopCalibration"]);
        if (combat != null && Plugin.ClientState.IsLoggedIn && game.Zone == null && ZoneControl.Current?.IsContained != true)
            capabilities.Add("command.refreshCombatProfile");
        if (completed == null && combat?.CanConfigureNextRunNpcAi == true)
            capabilities.Add("command.configureNextRunNpcAi");
        if (completed == null && combat?.CanConfigureNextRunDirectHits == true)
            capabilities.Add("command.configureNextRunDirectHits");
        if(completed==null&&WorldReady()&&game.Mode==SessionMode.Local&&game.ActiveScenario==null&&combat?.IsDsrAttributeWorld==true&&combat.HasActualDsrCapture&&!practiceJob.Active)
            capabilities.AddRange(["command.setActualDsrAttributes","command.setActualDsrPartyAttributes"]);
        if (completed == null && combat?.CanArmEncounterIncomingReference == true)
            capabilities.Add("command.armEncounterIncomingReference");
        if (completed == null && combat?.CanValidateNpcHealing == true)
            capabilities.Add("command.validateNpcHealing");
        if (completed == null && combat?.CanValidateNpcDefense == true)
            capabilities.Add("command.validateNpcDefense");
        if (completed == null && combat?.CanValidateNpcHealing == true)
            capabilities.Add("command.validateHealerBarrier");
        if (CanValidatePracticeAction) capabilities.Add("command.validatePracticeAction");
        if (CanValidatePracticeJobInput) capabilities.Add("command.validatePracticeJobInput");
        if (CanValidateBarrageBuff) capabilities.Add("command.validatePracticeBarrageBuff");
        if (CanValidateBarrageShot) capabilities.Add("command.validatePracticeBarrageShot");
        if (CanValidatePracticeJobSupport) capabilities.Add("command.validatePracticeJobSupport");
        if (PracticeJobProbeContextReady) capabilities.Add("command.validatePracticeJobGround");
        if (CanValidatePracticeCure) capabilities.Add("command.validatePracticeCure");
        if (CanValidatePracticeAdloquium) capabilities.Add("command.validatePracticeAdlo");
        if (completed == null && game.Zone == null && combat != null) capabilities.Add("command.validateAllJobs");
        if (catalog.Any(d => d.available) && entryBlock.Length == 0) capabilities.Add("command.enter");
        if (catalog.Any(d => d.available && d.phases.Any(p => p.available)))
            capabilities.AddRange(["command.start", "command.restart", "command.jump"]);
        if (WorldReady() && Actors().Any(a => a is SimNpc)) capabilities.AddRange(["command.setNpc", "npc.move", "npc.rotate"]);
        if (WorldReady() && Actors().Any(a => a is SimPartyNpc)) capabilities.Add("npc.ai");
        if (WorldReady() && game.Mode == SessionMode.Local && game.ActiveScenario == null)
        {
            if (completed == null) capabilities.Add("command.setPlayerRole");
            if (completed == null) capabilities.Add("command.setPracticeJob");
            if (!capabilities.Contains("command.setNpc")) capabilities.Add("command.setNpc");
            if (NpcControlService.For(game).FixedDpsPractice) capabilities.Add("party.fixedDpsSeats");
            else capabilities.Add("npc.preset");
        }
        return new RuntimeSnapshot
        {
            pluginVersion = typeof(Plugin).Assembly.GetName().Version!.ToString(), loggedIn = Plugin.ClientState.IsLoggedIn, busy = completed != null,
            state = game.Zone == null ? (ZoneControl.Current?.IsContained == true || !retirements.Clear ? "stopping" : "offline") : !WorldReady() ? "entering" : game.ActiveScenario != null ? game.Paused ? "paused" : "running" : "ready",
            blockReason = entryBlock,
            dutyId = active?.Describe().id ?? "", phaseId = active?.CurrentPhaseId ?? "", elapsed = game.ActiveScenario == null ? 0 : game.LastRun?.ElapsedSeconds ?? 0,
            damageMeter = game.World.SimEvents.Meter.Capture(game.World.Events.Elapsed),
            playerAlias = Plugin.Presentation?.Alias ?? "", jobOutfit = Plugin.Presentation?.Outfit ?? false, outfitStatus = Plugin.Presentation?.Status ?? "",
            invincible = game.GodMode, speed = game.EventTimeScale, capabilities = capabilities.ToArray(), duties = catalog,
            playerAiEnabled = combat?.PlayerAiEnabled == true, playerAiStatus = combat?.PlayerAiStatus ?? "不可用",
            npcPresets = NpcControlService.For(game).Describe(),
            playerRoleOverride = NpcControlService.For(game).PlayerRoleOverride,
            actors = Actors().Select(a => { var p = a.Proxy!; var position = game.World.Coordinates.ToLocal(p.Position); return new ActorSnapshot { id = Id(a), name = a is SimEnemy enemy ? enemy.DisplayName : a is SimPartyNpc bot ? bot.DisplayName : Plugin.Presentation?.Alias is { Length: > 0 } name ? name : "Player",
                kind = a is SimPlayer ? "player" : a is SimPartyNpc ? "bot" : "enemy", classJob = p.ClassJob, role = a is ISimPartyMember member ? (int)member.Role : -1,
                x = position.X, y = position.Y, z = position.Z, rotation = p.Rotation, hp = p.Health, maxHp = p.MaxHealth,
                alive = !a.Dead && p.Health > 0, castActionId = p.IsCasting ? p.CastActionId : 0, aiEnabled = a is SimPartyNpc { AiEnabled: true } }; }).ToArray(),
            issues = game.LastRun?.Issues.Select(i => i.ToString() ?? "").TakeLast(64).ToArray() ?? [],
            practiceJob = DescribePracticeJob(),
            calibration = calibration?.Capture() ?? new CalibrationSnapshot(),
            combat = combat?.Capture() ?? new CombatSnapshot(),
            limitBreak = new LimitBreakSnapshot {
                currentUnits = game.World.Party.LimitBreak.CurrentUnits, barUnits = 10000, barCount = 3,
                filledBars = game.World.Party.LimitBreak.FilledBars,
                generationEnabled = game.World.Party.LimitBreak.PassiveGenerationEnabled,
                scope = game.World.Party.LimitBreak.GenerationScope,
                sourceKind = game.World.Party.LimitBreak.LastObservation != null ? "observation" : game.World.Party.LimitBreak.PassiveGenerationEnabled ? "reference" : "disabled",
                sourceReference = game.World.Party.LimitBreak.LastObservation?.SourceReference ?? (game.World.Party.LimitBreak.PassiveGenerationEnabled ? "https://www.akhmorning.com/allagan-studies/limit-break/gauge-generation/" : ""),
            },
            dutyComplete = DutyComplete(game.ActiveScenario, game.LastRun?.Status),
        };
    }

    private PracticeJobSnapshot DescribePracticeJob()
    {
        var ready = completed == null && WorldReady() && game.Mode == SessionMode.Local && game.ActiveScenario == null;
        var options = new List<PracticeJobOption>
        { new() { jobId = 0, level = 90, name = "恢复原职业", available = ready && PracticeJobInputIdle(),
            reason = ready ? "Restore the captured baseline once native input is idle." : "Wait for the ready local duty." } };
        foreach (var identity in Core.Combat.CombatJobCatalog.Jobs)
        {
            var job = checked((int)identity.JobId);
            var available = practiceJob.CanApply((uint)job, 90, out var explanation);
            var name = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ClassJob>().GetRow(identity.JobId).Name.ExtractText();
            options.Add(new() { jobId = job, level = 90, name = name + " 90",
                available = ready && available, reason = explanation });
        }
        var actualAvailable=practiceJob.CanApplyActualMnk100(out var actualReason);
        options.Add(new(){jobId=20,level=100,name="武僧 100（当前装备）",available=ready&&actualAvailable,reason=actualReason});
        return new()
        {
            selectedJob = practiceJob.Active ? practiceJob.SelectedJob : 0, effectiveJob = practiceJob.EffectiveJob, effectiveLevel = practiceJob.EffectiveLevel,
            originalJob = practiceJob.OriginalJob == 0 ? practiceJob.EffectiveJob : practiceJob.OriginalJob,
            originalLevel = practiceJob.OriginalLevel == 0 ? practiceJob.EffectiveLevel : practiceJob.OriginalLevel,
            restorationPending = practiceJob.RestorationPending, state = practiceJob.State, reason = practiceJob.Reason,
            supportedJobs = options.ToArray(),
        };
    }

    private bool CanValidatePracticeAction => completed == null && WorldReady() && game.Mode == SessionMode.Local &&
        game.ActiveScenario is AnoMech.Scenarios.Dsr.DsrScenario && game.LastRun is { Ended: false, Paused: false } &&
        !ReferenceEquals(practiceActionRun, game.LastRun) && practiceJob.ConfirmedProfile is { JobId: 24 or 28 } && Core.Native.Interfaces.Natives.UserActions.Enabled;

    private unsafe bool PracticeJobInputIdle()
    {
        var manager = ActionManager.Instance();
        var native = (FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        return manager != null && native != null && PracticeJobOverride.PendingInputRejection(native->CastInfo.IsCasting,
            manager->ActionQueued, manager->AnimationLock, manager->CastActionId != 0 && manager->CastTimeTotal > manager->CastTimeElapsed,
            manager->AreaTargetingActionId != 0, manager->LastUsedActionSequence, manager->LastHandledActionSequence) == null;
    }

    private bool CanValidatePracticeCure => completed == null && WorldReady() && game.Mode == SessionMode.Local &&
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
