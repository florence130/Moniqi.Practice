using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using AnoMech.Cn;
using AnoMech.Control;
using AnoMech.Scenarios.Ucob.P5Exaflares;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Implementations.Interop;
using AnoMech.Core.Native.Implementations.Pointers;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Multiplayer;
using AnoMech.Windows;
using Dalamud.Game.Command;
using Dalamud.Game.DutyState;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using CSFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace AnoMech;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] internal static IPartyList PartyList { get; private set; } = null!;
    [PluginService] internal static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] internal static ISigScanner SigScanner { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider GameInterop { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IToastGui ToastGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IDutyState DutyState { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;

    private const string CommandName = "/moniqi";
    private const string LegacyCommandName = "/anomech";
    private const string CommandAlias = "/ano";
    private bool commandsRegistered;
    private readonly bool compatibilityOnly;

    internal static Configuration Config { get; private set; } = null!;
    internal static Game Game { get; private set; } = null!;
    internal static PracticeLoop Practice { get; private set; } = null!;
    internal static MultiplayerManager Multiplayer { get; private set; } = null!;
    internal RunController Runs { get; private set; } = null!;

    private readonly WindowSystem windowSystem = new("Moniqi");

    // Plugin-lifetime singletons, static like the PluginServices above so sim code reaches them
    // without a Plugin reference.
    internal static LogManager LogManager { get; private set; } = null!;
    private ClientBridgeWindow BridgeWindow { get; init; } = null!;
    private FailureBanner? FailureBanner { get; init; }
#if DEBUG
    private DamageDebugWindow DamageDebugWindow { get; init; }
#endif

    [PluginService] internal static INamePlateGui NamePlates { get; private set; } = null!;
    internal static PracticePresentation? Presentation { get; private set; }

    private ExternalControl? localControl;
    private ControlRuntime? runtimeControl;
    private ControlPipeServer? controlPipe;
    private ClientCombatRuntime? combatRuntime;
    private CombatCalibrationControl? calibrationControl;
    private DateTimeOffset nextControlPoll;

    public Plugin()
    {
        var stage = "游戏或卫月版本";
        try
        {
            CnBuildBinding.VerifyCurrentProcess();
            stage = "国服心跳配置";
            ZoneControl.VerifyClientCompatibility();
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or InvalidDataException or System.Collections.Generic.KeyNotFoundException)
        {
            compatibilityOnly = true;
            Log.Warning($"[Moniqi] Practice unavailable during {stage}: {error.Message}");
            runtimeControl = new ControlRuntime($"{stage}尚未通过 Moniqi 兼容检查。{CnClientRelease.DescribeCompatibilityFailure(error.Message)}");
            try { controlPipe = new ControlPipeServer(runtimeControl); }
            catch { runtimeControl.Dispose(); throw; }
            return;
        }
        // First, so every subsequent construction step's own logging is captured from the start.
        DiagnosticLog.Initialize();
        try
        {
            Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
            AnoMech.Core.SimObjects.DebugBotControl.Enabled = Config.BotControlsPlayer;

            LogManager = new LogManager();
            if (Config.EnableEventLogging) LogManager.Open();

            GameNatives.Install();
            Game = new Game();
            Presentation = new PracticePresentation(Game);
            Practice = new PracticeLoop(Game);
            Multiplayer = new MultiplayerManager();
            Runs = new RunController(Game, Multiplayer);
            using (var process = Process.GetCurrentProcess())
                localControl = new ExternalControl(PluginInterface.GetPluginConfigDirectory(), process.Id,
                    process.StartTime.ToUniversalTime().Ticks, record => DiagnosticLog.Info(JsonSerializer.Serialize(record)));
            if (Config.EnableUserActions) Natives.UserActions.Enable();
            BridgeWindow = new ClientBridgeWindow(() => runtimeControl);
            windowSystem.AddWindow(BridgeWindow);
            FailureBanner = new FailureBanner();
            windowSystem.AddWindow(FailureBanner);
#if DEBUG
            DamageDebugWindow = new DamageDebugWindow(this);
            windowSystem.AddWindow(DamageDebugWindow);
#endif

            if (Config.OpenSimMenuOnInn && ZoneControl.IsInInn())
                BridgeWindow.IsOpen = true;

            CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
            {
                HelpMessage = "Open Moniqi client connector. Use the Unity console for practice controls. Subcommands: leave, numbers on|off"
            });
            CommandManager.AddHandler(CommandAlias, new CommandInfo(OnCommand)
            {
                HelpMessage = "Alias for /moniqi"
            });
            CommandManager.AddHandler(LegacyCommandName, new CommandInfo(OnCommand) { HelpMessage = "Alias for /moniqi" });
            commandsRegistered = true;

            PluginInterface.UiBuilder.Draw += windowSystem.Draw;
            Framework.Update += OnFrameworkUpdate;

            PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
            PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
            ClientState.TerritoryChanged += OnTerritoryChanged;
            ClientState.Logout += OnLogout;
            DutyState.DutyStarted += OnDutyStarted;
            DutyState.DutyWiped += OnDutyWiped;
            DutyState.DutyCompleted += OnDutyCompleted;

            // Initialize Pointers
            EventObjectManagerPointers.Initialize();
            GameMainPointers.Initialize();
            ModelContainerPointers.Initialize();
            PacketDispatcherPointers.Initialize();
            ResolvedStringPointers.Initialize();

            var controlledDuties = new DutyRegistry();
            combatRuntime = new ClientCombatRuntime(Game);
            calibrationControl = new CombatCalibrationControl(PluginInterface.GetPluginConfigDirectory());
            controlledDuties.Register(new AnoMech.Scenarios.Dragonsong.DragonsongControlDuty(Game));
            controlledDuties.Register(new AnoMech.Scenarios.Fru.FruControlDuty(Game));
            controlledDuties.Register(new AnoMech.Scenarios.Uwu.UwuControlDuty(Game));
            controlledDuties.Register(new AnoMech.Scenarios.Training.TrainingControlDuty(Game));
            runtimeControl = new ControlRuntime(new GameRuntimeControlAdapter(Game, controlledDuties,
                calibrationControl, combatRuntime), () => Framework.IsInFrameworkUpdateThread, TimeSpan.FromMilliseconds(100));
            controlPipe = new ControlPipeServer(runtimeControl);

            Log.Information($"===A cool log message from {PluginInterface.Manifest.Name}===");
            // The diagnostic log's own header is written before any hook exists, so it alone
            // doesn't prove a load succeeded.
            DiagnosticLog.Info("[Plugin] constructed OK -- all hooks and pointers initialized.");
        }
        catch (Exception)
        {
            // Dalamud never disposes an instance whose constructor threw; the log writer's open
            // handle would then block every later load from rotating the active log.
            Log.Warning("[Plugin] Load failed during construction -- tearing down partial state.");
            try
            {
                Dispose();
            }
            catch (Exception teardown)
            {
                Log.Warning($"[Plugin] Partial teardown after failed load threw: {teardown.Message}");
            }
            throw;
        }
    }

    // Null-tolerant throughout: the constructor's failure path calls this on a half-built
    // instance, where anything past the throwing step was never assigned.
    public void Dispose()
    {
        if (compatibilityOnly)
        {
            try { controlPipe?.Dispose(); }
            finally { runtimeControl?.Dispose(); }
            return;
        }
        try
        {
            DisposeSubsystems();
        }
        finally
        {
            // Dalamud disposes this plugin's hooks once Dispose returns or throws, so a run must be
            // stopped or lifted by then even when a step above threw. A no-op after a clean Game.Dispose.
            ZoneControl.Current?.Dispose();
        }

        // Last, so it captures every other subsystem's teardown logging before the DLL unloads.
        DiagnosticLog.Shutdown();
    }

    private void DisposeSubsystems()
    {
        Presentation?.Dispose();
        Presentation = null;
        controlPipe?.Dispose();
        runtimeControl?.Dispose();
        calibrationControl?.Dispose();
        combatRuntime?.Dispose();
        PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        Framework.Update -= OnFrameworkUpdate;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        ClientState.TerritoryChanged -= OnTerritoryChanged;
        ClientState.Logout -= OnLogout;
        DutyState.DutyStarted -= OnDutyStarted;
        DutyState.DutyWiped -= OnDutyWiped;
        DutyState.DutyCompleted -= OnDutyCompleted;

        windowSystem.RemoveAllWindows();

        TimelineDebug.Shutdown();
        Multiplayer?.Dispose();
        Game?.Dispose();
        Natives.Dispose();
        LogManager?.Dispose();
        BridgeWindow?.Dispose();
        FailureBanner?.Dispose();
#if DEBUG
        DamageDebugWindow?.Dispose();
#endif

        if (commandsRegistered)
        {
            CommandManager.RemoveHandler(CommandName);
            CommandManager.RemoveHandler(CommandAlias);
            CommandManager.RemoveHandler(LegacyCommandName);
        }
    }

    private unsafe void OnFrameworkUpdate(IFramework framework)
    {
        // FrameDeltaTime, not framework.UpdateDelta: UpdateDelta is wall-clock
        // truncated to whole ms, so summing it drifts. FrameDeltaTime is the
        // full-precision delta the game ticks its own animations with.
        var fw = CSFramework.Instance();
        if (fw == null) return;
        var timingStart = System.Diagnostics.Stopwatch.GetTimestamp();
        // First: the zone guard must run when Game.Tick is paused or throwing.
        Natives.Tick(fw->FrameDeltaTime);
        PollLocalControl();
        // Both ticks reach code driven by whatever a relay sent; neither may take the frame
        // pump down.
        try { Runs.Tick(); }
        catch (Exception e) { DiagnosticLog.Warn($"[Plugin] Runs.Tick threw: {e}"); }
        var timingGame = System.Diagnostics.Stopwatch.GetTimestamp();
        // A stalled frame (a block's start loads 1.5-3s) would fire every overdue event at once and start the
        // follow-ups late, skewing mechanics against each other: P2 Sanctity II's storms resolved before the stake
        // and wiped the party (2026-11-13). A local fight steps at most MaxSimFrame; the music is held back with it.
        var simDelta = fw->FrameDeltaTime;
        if (simDelta > MaxSimFrame && Game.Mode == SessionMode.Local && Game.ActiveScenario != null && !Game.Paused)
        {
            try { Game.World.HoldBgm(simDelta - MaxSimFrame); }
            catch (Exception e) { DiagnosticLog.Warn($"[Plugin] HoldBgm threw: {e}"); }
            DiagnosticLog.Info($"[PracticeFrame] Held a {simDelta:F2}s frame to {MaxSimFrame:F2}s of fight time.");
            simDelta = MaxSimFrame;
        }
        try { Presentation?.Tick(); }
        catch (Exception e) { DiagnosticLog.Warn($"[Presentation] {e.Message}"); }
        try { Game.Tick(simDelta); }
        catch (Exception e) { DiagnosticLog.Warn($"[Plugin] Game.Tick threw: {e}"); }
        try { SpectatorCamera.Tick(); }
        catch (Exception e) { DiagnosticLog.Warn($"[Plugin] SpectatorCamera.Tick threw: {e}"); }
#if DEBUG
        try { DamageDebugWindow.Instance?.Tick(fw->FrameDeltaTime); }
        catch (Exception e) { DiagnosticLog.Warn($"[Plugin] DamageDebugWindow.Tick threw: {e}"); }
#endif
        try
        {
            Multiplayer.Tick(fw->FrameDeltaTime);
        }
        catch (Exception e) { DiagnosticLog.Warn($"[Plugin] Multiplayer.Tick threw: {e}"); }
        var timingControl = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            runtimeControl?.Tick();
            if (runtimeControl != null && runtimeControl.SnapshotsCaptured != observedControlSnapshots)
            {
                observedControlSnapshots = runtimeControl.SnapshotsCaptured;
                var now = Environment.TickCount64;
                if (runtimeControl.LastSnapshotMilliseconds >= 16 && now >= nextSnapshotTimingReport)
                {
                    nextSnapshotTimingReport = now + 5000;
                    DiagnosticLog.Warn($"[ControlSnapshot] Capture and copy took {runtimeControl.LastSnapshotMilliseconds:F2}ms.");
                }
            }
        }
        catch (Exception e) { DiagnosticLog.Warn($"[Plugin] Client control tick threw: {e}"); }
        if (Game.ActiveScenario != null)
        {
            timingFrames++;
            timingSeconds += fw->FrameDeltaTime;
            timingMaxFrame = Math.Max(timingMaxFrame, fw->FrameDeltaTime);
            timingNativeMs += System.Diagnostics.Stopwatch.GetElapsedTime(timingStart, timingGame).TotalMilliseconds;
            timingGameMs += System.Diagnostics.Stopwatch.GetElapsedTime(timingGame, timingControl).TotalMilliseconds;
            var controlFrameMs = System.Diagnostics.Stopwatch.GetElapsedTime(timingControl).TotalMilliseconds;
            timingControlMs += controlFrameMs;
            timingWorstControlMs = Math.Max(timingWorstControlMs, controlFrameMs);
            if (Environment.TickCount64 >= nextFrameTimingReport)
            {
                nextFrameTimingReport = Environment.TickCount64 + 1000;
                DiagnosticLog.Info($"[PracticeFrame] frames={timingFrames} seconds={timingSeconds:F3} maxFrame={timingMaxFrame:F3} nativeMs={timingNativeMs:F2} gameMs={timingGameMs:F2} controlMs={timingControlMs:F2} worstControlMs={timingWorstControlMs:F2}; engine {AnoMech.Control.EmbeddedJobEngine.Timing.Drain()}.");
                timingWorstControlMs = 0;
                timingFrames = 0;
                timingSeconds = timingMaxFrame = 0;
                timingNativeMs = timingGameMs = timingControlMs = 0;
            }
        }
        else
        {
            timingFrames = 0;
            timingSeconds = timingMaxFrame = 0;
            timingNativeMs = timingGameMs = timingControlMs = 0;
        }
    }

    private long observedControlSnapshots, nextSnapshotTimingReport;
    // The most fight time one frame may advance (a 4 fps frame); see OnFrameworkUpdate.
    private const float MaxSimFrame = .25f;
    private long nextFrameTimingReport;
    private int timingFrames;
    private double timingSeconds, timingMaxFrame, timingNativeMs, timingGameMs, timingControlMs, timingWorstControlMs;

    private static object CaptureCombatStats()
    {
        var reader = new CombatStatsReader();
        var supported = reader.TryRead(out var stats, out var reason);
        var equipmentSupported = new CombatEquipmentReader().TryRead(out var equipment, out var equipmentReason);
        var profileSupported = new CombatProfileReader().TryRead(out var profile, out var profileReason);
        uint? Global(int index) => reader.TryReadGlobalNumber(index, out var value, out _) ? value : null;
        return new { Supported = supported, Reason = reason, Snapshot = stats, Gnum68 = Global(68), Gnum72 = Global(72),
            Equipment = new { Supported = equipmentSupported, Reason = equipmentReason, Snapshot = equipment },
            NumericProfiles = new { Supported = profileSupported, Reason = profileReason, Snapshot = profile } };
    }

    private static object CaptureNativeOwnedActors()
    {
        var actors=Game.World.Children.OfType<Core.SimObjects.SimCharacter>()
            .Concat(Game.World.Party.AllMembers()).Where(actor=>actor.IsActive&&actor.Proxy!=null).Distinct().ToArray();
        return new { Count=actors.Length, Limit=128, Actors=actors.Take(128).Select(actor=>new
        {
            actor.EntityId, Kind=actor.GetType().Name, actor.Proxy!.ClassJob,
            actor.Health,actor.MaxHealth,TargetableStatus=actor.Proxy.TargetableStatus,ModelReady=actor.Proxy.IsModelReady,
            LocalPosition=new{actor.Position.X,actor.Position.Y,actor.Position.Z},
            WorldPosition=new{actor.Proxy.Position.X,actor.Proxy.Position.Y,actor.Proxy.Position.Z},
            NativeDraw=actor.Proxy.DescribeDrawState(),NativeTimeline=actor.Proxy.DescribeActionTimeline(),
            NativePetIdentity=actor is Core.SimObjects.SimEnemy { SpawnConfig.PetOwnership: not null } && actor.Proxy is Core.Native.Interfaces.ICombatPetReadback pet ? pet.ReadPetIdentity() : null,
            NativeTetherId=actor.Proxy.Exists?(ushort?)actor.Proxy.GetTetherId(0):null,
            NativeModelSlots=actor is Core.SimObjects.SimEnemy{BNpcBaseId:0x333D}?actor.Proxy.DescribeModelSlots():null
        }).ToArray() };
    }

    private void PollLocalControl()
    {
        var now = DateTimeOffset.UtcNow;
        if (localControl == null || now < nextControlPoll) return;
        nextControlPoll = now.AddMilliseconds(100);
        var accepted = localControl.Poll(now, busy: false);
        if (accepted == null) return;
        try
        {
            localControl.Begin(accepted);
            var scenario = Game.Catalog.Scenarios.OfType<UcobP5ExaflaresScenario>().Single();
            switch (accepted.Action)
            {
                case PracticeControlAction.Observe:
                    var localPlayer = ObjectTable.LocalPlayer;
                    localControl.Complete(accepted, true, JsonSerializer.Serialize(new
                    {
                        Build = typeof(Plugin).Assembly.GetName().Version!.ToString(), GameVersion = CnClientRelease.Current.GameVersion,
                        Status = Game.Zone == null && !NativePetRetirementState.Capture().Clear ? "Stopping" : Game.Status.ToString(), Zone = Game.Zone?.Name,
                        Scenario = Game.ActiveScenario?.Name, Game.Paused,
                        Dsr = Game.ActiveScenario is AnoMech.Scenarios.Dsr.DsrScenario activeDsr ? new
                        {
                            activeDsr.CurrentPhaseId, DamageContext = Game.World.DamageContext,
                            EyeFeedback = activeDsr.EyeFeedback.ToArray(),
                            EyeScene = activeDsr.EyeSceneSnapshot,
                            UltimateEndScene = activeDsr.UltimateEndSceneSnapshot,
                            WardScene = activeDsr.WardSceneSnapshot,
                            HeavyImpactScene = activeDsr.HeavyImpactSceneSnapshot,
                            StrengthFinaleScene = activeDsr.StrengthFinaleSceneSnapshot,
                            SanctityIntroScene = activeDsr.SanctityIntroSceneSnapshot,
                            SanctityRouteScene = activeDsr.SanctityRouteSceneSnapshot,
                            SanctityGroundScene = activeDsr.SanctityGroundSceneSnapshot,
                            SanctityCometScene = activeDsr.SanctityCometSceneSnapshot,
                            SanctityPuddleScene = activeDsr.SanctityPuddleSceneSnapshot,
                            P5OpeningScene = activeDsr.P5OpeningSceneSnapshot,
                            P5WrathScene = activeDsr.P5WrathSceneSnapshot,
                            P5FirstTrioScene = activeDsr.P5FirstTrioSceneSnapshot,
                            P5DeathScene = activeDsr.P5DeathSceneSnapshot,
                            P5FinaleScene = activeDsr.P5FinaleSceneSnapshot,
                            P5SalvationScene = activeDsr.P5SalvationSceneSnapshot,
                            P6WrothOrbs = activeDsr.P6WrothOrbsSnapshot,
                            WrothSourceScene = activeDsr.WrothSourceSceneSnapshot,
                            PureHeartSpearScene = activeDsr.PureHeartSpearSceneSnapshot,
                            SkyblindScene = activeDsr.SkyblindSceneSnapshot,
                            PlanarPrisonScene = activeDsr.PlanarPrisonSceneSnapshot,
                            P7TransitionScene = activeDsr.P7TransitionSceneSnapshot,
                            SoulTetherScene = activeDsr.SoulTetherSceneSnapshot,
                            CounterGeirskogulScene = activeDsr.CounterGeirskogulSceneSnapshot,
                            AkhMornTowerScene = activeDsr.AkhMornTowerSceneSnapshot,
                            MornAfahTowerScene = activeDsr.MornAfahTowerSceneSnapshot,
                            Chains = activeDsr.ChainSnapshot,
                            RescuePresentation = activeDsr.RescuePresentation
                        } : null,
                        WaitingOn = Runs.StartWaitingOn,
                        ClientTerritory = ClientState.TerritoryType,
                        NativeTerritory = ZoneControl.Current?.ObservedNativeTerritory,
                        SceneLoad = SceneLoadObservation.Capture(),
                        Player = new
                        {
                            Natives.BattleCharas.LocalPlayer.EntityId,
                            X = Natives.BattleCharas.LocalPlayer.Position.X,
                            Y = Natives.BattleCharas.LocalPlayer.Position.Y,
                            Z = Natives.BattleCharas.LocalPlayer.Position.Z,
                            Natives.BattleCharas.LocalPlayer.Rotation,
                            Natives.BattleCharas.LocalPlayer.Health,
                            Natives.BattleCharas.LocalPlayer.MaxHealth,
                            Cast = localPlayer == null ? null : new
                            {
                                localPlayer.IsCasting, localPlayer.CastActionId,
                                localPlayer.CurrentCastTime, localPlayer.TotalCastTime,
                                Conditions = ZoneControl.ObserveCastConditions(),
                            },
                            ShieldPercent = (Natives.BattleCharas.LocalPlayer as ICombatShieldReadback)?.ReadCombatShieldPercent(),
                        },
                        CombatStats = CaptureCombatStats(),
                        LimitBreak = new { SimulatedUnits = Game.World.Party.LimitBreak.CurrentUnits,
                            NativeClientDisplay = Natives.LimitBreak.Read(), Scope = "Local client gauge display, not a server generation observation." },
                        CombatSettlement = combatRuntime?.Snapshot,
                        PracticeJob = PracticeJobOverride.Current?.CaptureSnapshot(),
                        PetRetirement = NativePetRetirementState.Capture(),
                        PetCommandContext = (Natives.BattleCharas as Core.Native.Interfaces.ICombatPetCommandContext)?.ReadPetCommandContext(Natives.BattleCharas.LocalPlayer.EntityId),
                        BgmPlayback = (Natives.Bgm as Bgm)?.CapturePlaybackState(),
                        OwnedActors = CaptureNativeOwnedActors(),
                        OwnedEventObjects = Core.Native.Implementations.Interop.EventObjectReadback.Capture(
                            Game.World.Children.OfType<Core.SimObjects.SimEventObject>()
                                .Where(actor => actor.IsActive && actor.EntityId != 0)
                                .ToDictionary(actor => actor.EntityId, actor => actor.EObjRowId)),
                        NativeCamera = NativeCameraReadback.Capture(),
                        PracticeCamera = ZoneControl.Current?.CameraSnapshot,
                        IntendedUse = DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(ClientState.TerritoryType)?.TerritoryIntendedUse.RowId,
                        IsContained = ZoneControl.Current?.IsContained ?? false,
                        KeepaliveReady = ZoneControl.Current?.KeepaliveReady ?? false,
                        KeepaliveRevoked = ZoneControl.Current?.KeepaliveRevoked ?? false,
                        StartBlockedReason = ZoneControl.StartBlockedReason(out _),
                    }));
                    break;
                case PracticeControlAction.Enter:
                    if (Multiplayer.IsConnected) throw new InvalidOperationException("Local control cannot enter while multiplayer is connected.");
                    Game.ZoneIn(scenario.Phase.Zone, SessionMode.Local,
                        refusal => localControl.Complete(accepted, refusal == null, refusal ?? "Entered the Exaflares zone; scenario has not started."));
                    break;
                case PracticeControlAction.Run:
                    if (Game.Zone != scenario.Phase.Zone || Game.Mode != SessionMode.Local)
                        throw new InvalidOperationException("Enter the Exaflares zone first; run does not enter automatically.");
                    var selection = new ScenarioSelection(scenario, 0, 0, 1, null);
                    if (Runs.StartRefusal(selection, solo: false) is { } refusal)
                        throw new InvalidOperationException(refusal);
                    Runs.Start(selection, solo: false);
                    localControl.Complete(accepted, true, "Run request submitted to RunController. Observe to confirm current state.");
                    break;
                case PracticeControlAction.Reset:
                    Runs.Reset();
                    localControl.Complete(accepted, true, "Reset request submitted to RunController. Observe to confirm current state.");
                    break;
                case PracticeControlAction.Leave:
                    Runs.Leave();
                    localControl.Complete(accepted, true, "Leave request submitted to RunController. Observe to confirm current state.");
                    break;
                default:
                    throw new InvalidOperationException("Unsupported local command.");
            }
        }
        catch (Exception e) { localControl.Complete(accepted, false, e.Message); }
    }

    private void OnTerritoryChanged(uint territory)
    {
        ZoneControl.NoteTerritoryChanged(territory);
        var row = DataManager.GetExcelSheet<TerritoryType>()?.GetRowOrDefault(territory);
        var isInn = row?.TerritoryIntendedUse.RowId == 2; // TerritoryIntendedUse.Inn
        if (!isInn)
        {
            var name = row?.PlaceName.ValueNullable?.Name.ExtractText() ?? string.Empty;
            LogManager.LogEnterInstance(territory, name);
        }

        if (!isInn)
        {
            BridgeWindow.IsOpen = false;
            return;
        }
        if (Config.OpenSimMenuOnInn)
            BridgeWindow.IsOpen = true;
    }

    private void OnLogout(int type, int code) => ZoneControl.NoteLogout(type, code);

    private void OnDutyStarted(IDutyStateEventArgs args)
        => LogManager.LogCombatStart(args.TerritoryType.RowId);

    private void OnDutyWiped(IDutyStateEventArgs args)
        => LogManager.LogCombatEnd(args.TerritoryType.RowId, wipe: true);

    private void OnDutyCompleted(IDutyStateEventArgs args)
        => LogManager.LogCombatEnd(args.TerritoryType.RowId, wipe: false);

    private void OnCommand(string command, string args) => Framework.Run(() => ExecuteCommand(command, args));

    private void ExecuteCommand(string command, string args)
    {
        switch (args.Trim())
        {
            case "leave":
                Runs.Leave();
                break;
            // Dragonsong's FFLogs numbers and the bots' fight (Sources/DSR-SIM-PLAN.md); read at the
            // next phase start.
            case "numbers on" or "numbers off":
                Config.DragonsongRealDamage = args.Trim() == "numbers on";
                Config.Save();
                ChatGui.Print($"[AnoMech] 龙诗数值与队友战斗：{(Config.DragonsongRealDamage ? "开（下次开始生效）" : "关")}");
                break;
            default:
                BridgeWindow.Toggle();
                break;
        }
    }

    public void ToggleConfigUi() => BridgeWindow?.Toggle();
    public void ToggleMainUi() => BridgeWindow?.Toggle();

    public void OpenSettings()
    {
        if (BridgeWindow == null) return;
        BridgeWindow.IsOpen = true;
        BridgeWindow.BringToFront();
    }
}
