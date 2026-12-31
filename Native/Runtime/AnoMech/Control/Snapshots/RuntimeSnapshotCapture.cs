#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private bool reportedActiveReadinessLoss;

    public RuntimeSnapshot Capture()
    {
        var active = ObserveIdentity();
        var catalog = duties.Describe(active, out var activeId);
        var retirements = NativePetRetirementState.Capture();
        var zone = Natives.Zone;
        var playingCards = CardRoomActive?.Invoke() == true;
        var entryBlock = playingCards ? "请先在游戏大厅离开斗地主牌室，再进行练习。" :
            retirements.BlockReason ?? (game.Zone == null ? zone.StartBlockedReason(out _) ?? "" : "");
        var ready = WorldReady();
        var mp = Plugin.Multiplayer;
        var actors = Actors();
        var npcs = NpcControlService.For(game);
        var innSets = !Busy && entryBlock.Length == 0 ? InnGearsets() : [];
        var aiBonuses = ReadAiSettings(mp);
        var features = new PracticeFeatures
        {
            PlayingCards = playingCards,
            CountingDown = game.CountingDown,
            HasOpening = game.Opening != null,
            CanAdjustLimitBreak = CanAdjustLimitBreak,
            Raidboss = game.Mode != SessionMode.Peer || game.ActiveScenario is IRoomCombatScenario,
            AiSettings = aiBonuses != null,
        };
        var capabilities = RuntimeCapabilities.Build(features, ReadRoomControls(mp, ready),
            items => AddLocalControls(items, ready, entryBlock.Length == 0, zone is not UnavailablePracticeZone,
                catalog, actors, npcs, innSets.Length != 0));
        ReportReadinessLoss(active, ready);
        var presentation = Plugin.Presentation;
        var scenario = game.ActiveScenario;
        var teaching = game.World.Teaching;
        return new RuntimeSnapshot
        {
            practiceFramework = AnoMech.Cn.CnBuildBinding.VerifiedFramework,
            pluginVersion = typeof(Plugin).Assembly.GetName().Version!.ToString(),
            loggedIn = Plugin.ClientState.IsLoggedIn,
            busy = playingCards || Busy,
            state = PracticeState(zone is UnavailablePracticeZone, retirements.Clear, ready),
            room = startRoom == null || mp == null ? null : CaptureRoom(mp),
            blockReason = entryBlock,
            dutyId = activeId,
            phaseId = phaseIdentity,
            elapsed = EncounterTime(mp),
            briefingEnabled = teaching.BriefEnabled,
            lastRun = game.CaptureLastRun(),
            damageMeter = mp?.PeerMeter?.Copy() ?? game.World.SimEvents.Meter.Capture(game.World.Events.Elapsed),
            playerAlias = presentation?.Alias ?? "",
            jobOutfit = presentation?.Outfit ?? false,
            outfitStatus = presentation?.Status ?? "",
            invincible = mp?.InSession == true ? mp.MySeatProtected : game.GodMode,
            speed = game.EventTimeScale,
            capabilities = capabilities,
            duties = catalog,
            teaching = game.Mode is SessionMode.Local or SessionMode.Host && MechanicTeaching.CanPresent(game) ? teaching.Read() : null,
            raidboss = scenario != null && features.Raidboss ? game.World.Raidboss.Read(teaching.RunId, scenario.Phase.Zone.TerritoryId) : null,
            cues = scenario == null ? null : game.Mode == SessionMode.Peer ? mp?.PeerCues : teaching.ReadCues(),
            teachingEnabled = teaching.Enabled,
            playerAiEnabled = mp?.InSession == true ? mp.DebugBotControlled : combat?.PlayerAiEnabled == true,
            playerAiStatus = PlayerAiStatus(mp),
            casterMobileCast = CombatCastMovement.Enabled,
            automaticMarks = SimParty.AutomaticMarksEnabled,
            practiceOptions = CapturePracticeOptions(),
            partySetup = capabilities.Contains("command.setPartySetup") ? npcs.PartySetup() : null,
            aiBonuses = aiBonuses,
            dancePartnerSeat = npcs.ConfiguredDancePartner,
            npcPresets = npcs.Describe(),
            playerRoleOverride = npcs.PlayerRoleOverride,
            actors = actors.Select(actor => CaptureActor(actor, mp, ready)).ToArray(),
            issues = game.LastRun?.Issues.Select(i => i.ToString() ?? "").TakeLast(64).ToArray() ?? [],
            practiceJob = DescribePracticeJob(innSets, ready, active),
            calibration = calibration?.Capture() ?? new CalibrationSnapshot(),
            combat = combat?.Capture() ?? new CombatSnapshot(),
            limitBreak = CaptureLimitBreak(features.CanAdjustLimitBreak),
            dutyComplete = game.Mode == SessionMode.Peer ? game.World.Victory is { HostConfirmedClear: true } :
                game.World.Victory?.Preview != true && DutyComplete(scenario, game.LastRun?.Status),
        };
    }

    private void ReportReadinessLoss(IControlDuty? active, bool ready)
    {
        if (ready || game.ActiveScenario == null) reportedActiveReadinessLoss = false;
        else if (!reportedActiveReadinessLoss && game.Mode == SessionMode.Local && game.Zone is { } zone &&
            active != null && ZoneControl.Current is { } control)
        {
            reportedActiveReadinessLoss = true;
            control.LogActiveReadinessLoss(zone.TerritoryId);
        }
    }

    private string PracticeState(bool compatibility, bool petsRetired, bool ready)
    {
        if (compatibility) return "compatibility";
        if (game.Zone == null) return ZoneControl.Current?.IsContained == true || !petsRetired ? "stopping" : "offline";
        if (!ready) return "entering";
        if (game.ActiveScenario == null) return "ready";
        return game.Paused ? "paused" : "running";
    }

    private float EncounterTime(MultiplayerManager? mp)
    {
        if (game.ActiveScenario == null) return 0;
        if (game.Mode == SessionMode.Peer) return mp?.PeerEncounterTime ?? game.Events.Elapsed;
        return game.LastRun?.ElapsedSeconds ?? 0;
    }

    private string PlayerAiStatus(MultiplayerManager? mp)
    {
        if (mp?.InSession != true) return combat?.PlayerAiStatus ?? "不可用";
        if (!mp.OwnAiConfirmed) return "同步中";
        return mp.DebugBotControlled ? "已开启" : "已关闭";
    }

    private PracticeOptionsSnapshot CapturePracticeOptions()
    {
        var config = Plugin.Config;
        return new()
        {
            suppressBgm = config?.SuppressBgm ?? false,
            returnAfterVictory = config?.ReturnAfterVictory ?? false,
            mechanicMarks = config?.EnableMechanicResultMarks ?? false,
            tankMitigation = config?.EnableTankMitigation ?? true,
            slidecastWindow = config?.CastInterruptThreshold ?? 0.5f,
            spectatorCamera = config?.SpectatorCamera ?? false,
            spectatorDistance = config?.SpectatorDistance ?? 0f,
            spectatorPitch = config?.SpectatorPitch ?? -0.6f,
            safeMode = config?.SafeMode ?? true,
            openOnInn = config?.OpenSimMenuOnInn ?? true,
            eventLogging = config?.EnableEventLogging ?? false,
            edenFullPractice = duties.Find("fru") is Scenarios.Fru.FruControlDuty { FullPracticeAvailable: true },
            lastSeed = game.Opening?.Parameters.Seed ?? game.LastRun?.ActiveSeed ?? 0,
        };
    }

    private LimitBreakSnapshot CaptureLimitBreak(bool canAdjust)
    {
        var gauge = game.World.Party.LimitBreak;
        var generation = gauge.PassiveGenerationEnabled && !gauge.Locked;
        var observation = gauge.LastObservation;
        const string Reference = "https://www.akhmorning.com/allagan-studies/limit-break/gauge-generation/";
        return new()
        {
            currentUnits = gauge.CurrentUnits,
            barUnits = 10000,
            barCount = Math.Clamp((int)gauge.AvailableBars, 1, 3),
            filledBars = gauge.FilledBars,
            generationEnabled = generation,
            scope = gauge.GenerationScope,
            sourceKind = observation != null ? "observation" : generation ? "reference" : "disabled",
            sourceReference = observation?.SourceReference ?? (generation ? Reference : ""),
            locked = gauge.Locked,
            reserveForPlayer = gauge.BotUsageDisabled,
            canAdjust = canAdjust,
        };
    }
}
