using System;
using System.Diagnostics;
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
using Moniqi.Control.Protocol;
using CSFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace AnoMech;

public sealed class Plugin : IDalamudPlugin
{
    internal static EmbeddedJobEngine.Preparation? PracticeEngines { get; private set; }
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
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IToastGui ToastGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IDutyState DutyState { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;

    private const string CommandName = "/tataruhelper";
    private const string LegacyCommandName = "/anomech";
    private const string CommandAlias = "/ano";
    private readonly System.Collections.Generic.List<string> registeredCommands = new();
    private readonly object lifetime = new();
    private bool disposed;
    private bool practiceStarted;
    private string? practiceUnavailable = "正在初始化练习功能。";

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
    private FailureBanner? FailureBanner { get; set; }
#if DEBUG
    private DamageDebugWindow? DamageDebugWindow { get; set; }
#endif

    [PluginService] internal static INamePlateGui NamePlates { get; private set; } = null!;
    internal static PracticePresentation? Presentation { get; private set; }

    private ExternalControl? localControl;
    private ControlRuntime? runtimeControl;
    internal DiagnosticSnapshot? LastFault => runtimeControl?.LastFault;
    internal void ReportFault(PracticeFault fault, Exception? error = null)
    {
        if (runtimeControl?.RecordFault(fault, error) == true)
            DiagnosticLog.Warn(error == null ? fault.Summary : $"{fault.Summary} {error}");
    }
    private ControlPipeServer? controlPipe;
    private ControlPipeServer? legacyControlPipe;
    private ClientCombatRuntime? combatRuntime;
    internal GameRuntimeControlAdapter? Controls { get; private set; }
    internal Starlit.Stage.CardRoomController? Cards { get; private set; }
    private CombatCalibrationControl? calibrationControl;
    private DateTimeOffset nextControlPoll;

    public Plugin()
    {
        try
        {
            Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
            runtimeControl = new ControlRuntime(() => Framework.IsInFrameworkUpdateThread, TimeSpan.FromMilliseconds(100));
            controlPipe = new ControlPipeServer(runtimeControl, Moniqi.Control.Protocol.ControlContract.ProcessPipe(Environment.ProcessId));
            legacyControlPipe = new ControlPipeServer(runtimeControl, optionalLegacyEndpoint: true);
            BridgeWindow = new ClientBridgeWindow(() => practiceUnavailable, this);
            windowSystem.AddWindow(BridgeWindow);
            windowSystem.AddWindow(BridgeWindow.CreateAdventureWindow());
            if (!RegisterCommand(CommandName, "打开塔塔露帮手的练习控制台。"))
                throw new InvalidOperationException("/tataruhelper 已被占用。");
            RegisterCommand("/moniqi", "兼容命令，等同于 /tataruhelper。");
            RegisterCommand(CommandAlias, "兼容命令，等同于 /tataruhelper。");
            RegisterCommand(LegacyCommandName, "兼容命令，等同于 /tataruhelper。");
            PluginInterface.UiBuilder.Draw += windowSystem.Draw;
            PluginInterface.UiBuilder.Draw += MechanicTeachingOverlay.Draw;
            PluginInterface.UiBuilder.Draw += BridgeWindow.DrawActionLab;
            PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
            PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
            Framework.Update += InitializePractice;
        }
        catch (Exception error)
        {
            Log.Error($"[Plugin] Load failed during construction {PracticeFault.Load.Summary} {error}");
            Dispose();
            throw;
        }
    }

    private bool RegisterCommand(string command, string help)
    {
        if (!CommandManager.AddHandler(command, new CommandInfo(OnCommand) { HelpMessage = help })) return false;
        registeredCommands.Add(command);
        return true;
    }

    private void InitializePractice(IFramework framework)
    {
        lock (lifetime)
        {
            Framework.Update -= InitializePractice;
            if (disposed) return;
            try
            {
                practiceStarted = true;
                StartPracticeRuntime();
                practiceUnavailable = (Natives.Zone as UnavailablePracticeZone)?.Reason;
                if (practiceUnavailable != null)
                {
                    ReportFault(PracticeFault.Compatibility);
                    practiceUnavailable = PracticeFault.Compatibility.WithDetail(practiceUnavailable);
                }
                else if (CnBuildBinding.VerifiedFramework == "soil")
                {
                    try
                    {
                        Cards = new(this);
                        if (!RegisterCommand("/ddz", "在旅馆进入斗地主牌室。/ddz help 查看操作，/ddz leave 离场。"))
                            DiagnosticLog.Warn("[GameHall] /ddz is taken. Use /tataruhelper ddz.");
                    }
                    catch (Exception error) { Log.Error(error, "Unable to initialize the card room."); }
                }
            }
            catch (Exception error)
            {
                var fault = CnBuildBinding.FailureOf(error) switch
                {
                    CnBuildBinding.Mismatch.Game => PracticeFault.GameBuild,
                    CnBuildBinding.Mismatch.Framework => PracticeFault.FrameworkBuild,
                    CnBuildBinding.Mismatch.Structs => PracticeFault.StructsBuild,
                    CnBuildBinding.Mismatch.Plugin => PracticeFault.PluginTarget,
                    CnBuildBinding.Mismatch.Dependency => PracticeFault.FrameworkDependency,
                    CnBuildBinding.Mismatch.Version => PracticeFault.FrameworkVersion,
                    _ => PracticeFault.Initialize,
                };
                runtimeControl!.RecordFault(fault, error);
                practiceUnavailable = fault.WithDetail(CnClientRelease.DescribeCompatibilityFailure(error.Message));
                Log.Warning($"[Moniqi] {fault.Summary} {error}");
                try { StopPracticeRuntime(); }
                finally { runtimeControl!.ReportCompatibilityFailure(practiceUnavailable); }
            }
        }
    }

    private void StartPracticeRuntime()
    {
        DiagnosticLog.Initialize();
        AnoMech.Core.SimObjects.DebugBotControl.Enabled = Config.BotControlsPlayer;

        LogManager = new LogManager();
        if (Config.EnableEventLogging) LogManager.Open();

        GameNatives.Install();
        PracticeEngines = new();
        _ = PracticeEngines.Start();
        Game = new Game { ManualPulls = true, PreparingCombatEngine = () => PracticeEngines?.Preparing == true };
        Game.OpeningPrepared += () => PracticeEngines?.Start();
        Game.OpeningPrepared += ShowPracticeControls;
        Game.InstanceEntered += (_, _) => ShowPracticeControls();
        Game.ResetRequested += Core.Game.PullCountdown.Stop;
        Game.InstanceExited += Core.Game.PullCountdown.Stop;
        Presentation = new PracticePresentation(Game);
        Practice = new PracticeLoop(Game);
        Multiplayer = new MultiplayerManager();
        Runs = new RunController(Game, Multiplayer);
        using (var process = Process.GetCurrentProcess())
            localControl = new ExternalControl(PluginInterface.GetPluginConfigDirectory(), process.Id,
                process.StartTime.ToUniversalTime().Ticks, record => DiagnosticLog.Info(JsonSerializer.Serialize(record)));
        if (Config.EnableUserActions) Natives.UserActions.Enable();
        FailureBanner = new FailureBanner();
        windowSystem.AddWindow(FailureBanner);
#if DEBUG
        DamageDebugWindow = new DamageDebugWindow(this);
        windowSystem.AddWindow(DamageDebugWindow);
#endif

        if (Config.OpenSimMenuOnInn && ZoneControl.IsInInn())
            BridgeWindow.IsOpen = true;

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

        var controlledDuties = DutyRegistry.Local(Game);
        combatRuntime = new ClientCombatRuntime(Game);
        Multiplayer.AssistedDragonsongInput = combatRuntime.ActForAssistedSeat;
        calibrationControl = new CombatCalibrationControl(PluginInterface.GetPluginConfigDirectory());
        DiagnosticLog.Info("[Plugin] constructed OK -- all hooks and pointers initialized.");
        Framework.Update += OnFrameworkUpdate;
        Controls = new GameRuntimeControlAdapter(Game, controlledDuties, calibrationControl, combatRuntime, MainWindow.StartDesktopScenario, Runs.Reset)
        {
            CardRoomActive = () => Cards?.Busy == true
        };
        runtimeControl!.Attach(Controls);
    }

    public void Dispose()
    {
        lock (lifetime)
        {
            if (disposed) return;
            disposed = true;
            Framework.Update -= InitializePractice;
            Core.Game.PullCountdown.Stop();
            PluginInterface.UiBuilder.Draw -= MechanicTeachingOverlay.Draw;
            if (BridgeWindow != null) PluginInterface.UiBuilder.Draw -= BridgeWindow.DrawActionLab;
            PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
            PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
            PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
            foreach (var command in registeredCommands) CommandManager.RemoveHandler(command);
            try { StopPracticeRuntime(); }
            finally
            {
                windowSystem.RemoveAllWindows();
                BridgeWindow?.Dispose();
                try { try { legacyControlPipe?.Dispose(); } finally { controlPipe?.Dispose(); } }
                finally { runtimeControl?.Dispose(); }
            }
        }
    }

    private void StopPracticeRuntime()
    {
        if (!practiceStarted) return;
        practiceStarted = false;
        Framework.Update -= OnFrameworkUpdate;
        ClientState.TerritoryChanged -= OnTerritoryChanged;
        ClientState.Logout -= OnLogout;
        DutyState.DutyStarted -= OnDutyStarted;
        DutyState.DutyWiped -= OnDutyWiped;
        DutyState.DutyCompleted -= OnDutyCompleted;
        try
        {
            if (FailureBanner != null) windowSystem.RemoveWindow(FailureBanner);
#if DEBUG
            if (DamageDebugWindow != null) windowSystem.RemoveWindow(DamageDebugWindow);
#endif
            try { Cards?.Dispose(); }
            catch (Exception error) { Log.Error(error, "Card room cleanup failed."); }
            Cards = null;
            Presentation?.Dispose();
            Presentation = null;
            calibrationControl?.Dispose();
            combatRuntime?.Dispose();
            PracticeEngines?.Dispose();
            PracticeEngines = null;
            TimelineDebug.Shutdown();
            Multiplayer?.Dispose();
            Game?.Dispose();
            Natives.Dispose();
            LogManager?.Dispose();
            FailureBanner?.Dispose();
#if DEBUG
            DamageDebugWindow?.Dispose();
#endif
        }
        finally
        {
            try { ZoneControl.Current?.Dispose(); }
            finally { DiagnosticLog.Shutdown(); }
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
        EmbeddedJobEngine.Timing.BeginFrame();
        // First: the zone guard must run when Game.Tick is paused or throwing.
        try { Natives.Tick(fw->FrameDeltaTime); }
        catch (Exception e)
        {
            ReportFault(PracticeFault.Native, e);
            runtimeControl?.ObservationLost(e, PracticeFault.Native);
            return;
        }
        PollLocalControl();
        // Both ticks reach code driven by whatever a relay sent; neither may take the frame
        // pump down.
        try { Runs.Tick(); }
        catch (Exception e) { ReportFault(PracticeFault.Run, e); }
        var timingGame = System.Diagnostics.Stopwatch.GetTimestamp();
        // A stalled frame (a block's start loads 1.5-3s) would fire every overdue event at once and start the
        // follow-ups late, skewing mechanics against each other: P2 Sanctity II's storms resolved before the stake
        // and wiped the party (2026-11-13). Only hold music for time dropped after countdown compensation.
        var simDelta = fw->FrameDeltaTime;
        if (simDelta > MaxSimFrame && Game.Mode == SessionMode.Local && Game.ActiveScenario != null && !Game.Paused)
        {
            var step = Core.Game.PullCountdown.FrameStep(Game, simDelta, MaxSimFrame);
            if (step < simDelta)
            {
                try { Game.World.HoldBgm(simDelta - step); }
                catch (Exception e) { ReportFault(PracticeFault.Music, e); }
                DiagnosticLog.Info($"[PracticeFrame] Held a {simDelta:F2}s frame to {step:F2}s of fight time.");
                simDelta = step;
            }
        }
        try { Presentation?.Tick(); }
        catch (Exception e) { ReportFault(PracticeFault.Presentation, e); }
        try { BridgeWindow.DispatchLabInput(); }
        catch (Exception e) { ReportFault(PracticeFault.Panel, e); }
        try { Game.Tick(simDelta); }
        catch (Exception e) { ReportFault(PracticeFault.Simulation, e); }
        var timingAfterGame = Stopwatch.GetTimestamp();
        try { Cards?.Tick(fw->FrameDeltaTime); }
        catch (Exception e) { Log.Error(e, "Card room update failed."); }
        try { if (Cards?.Busy != true) SpectatorCamera.Tick(); }
        catch (Exception e) { ReportFault(PracticeFault.Camera, e); }
#if DEBUG
        try { DamageDebugWindow.Instance?.Tick(fw->FrameDeltaTime); }
        catch (Exception e) { DiagnosticLog.Warn($"[Plugin] DamageDebugWindow.Tick threw: {e}"); }
#endif
        try
        {
            Multiplayer.Tick(fw->FrameDeltaTime);
        }
        catch (Exception e) { ReportFault(PracticeFault.Multiplayer, e); }
        try { Core.Game.PullCountdown.Tick(); }
        catch (Exception e) { ReportFault(PracticeFault.Countdown, e); }
        var timingControl = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            runtimeControl?.Tick();
            BridgeWindow.Tick();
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
        catch (Exception e) { ReportFault(PracticeFault.Control, e); }
        var timingEnd = Stopwatch.GetTimestamp();
        if (Game.CombatSession is { Ended: false } session &&
            Stopwatch.GetElapsedTime(timingStart, timingEnd).TotalMilliseconds >= 25)
        {
            var elapsed = Game.Events.Elapsed;
            var remaining = Game.Opening is { } opening ? opening.Remaining :
                (session.OpeningCountdownDue ?? 0) - elapsed;
            var nearPull = remaining is >= -1f and <= .25f && Game.Opening == null;
            var now = Environment.TickCount64;
            // Reserve a separate sample for the pull, even after a slow countdown frame.
            if (now >= (nearPull ? nextPullTimingReport : nextSlowTimingReport))
            {
                if (nearPull) nextPullTimingReport = now + 1000;
                else nextSlowTimingReport = now + 2000;
                var stage = nearPull ? "pull" : remaining > 0 ? "countdown" : Game.Opening != null ? "waiting" : "run";
                DiagnosticLog.Warn($"[PracticeSlowFrame] mode={Game.Mode} stage={stage} elapsed={elapsed:F3} remaining={remaining:F3} " +
                    $"totalMs={Stopwatch.GetElapsedTime(timingStart, timingEnd).TotalMilliseconds:F2} " +
                    $"nativeMs={Stopwatch.GetElapsedTime(timingStart, timingGame).TotalMilliseconds:F2} " +
                    $"gameMs={Stopwatch.GetElapsedTime(timingGame, timingAfterGame).TotalMilliseconds:F2} " +
                    $"roomAndUiMs={Stopwatch.GetElapsedTime(timingAfterGame, timingControl).TotalMilliseconds:F2} " +
                    $"controlMs={Stopwatch.GetElapsedTime(timingControl, timingEnd).TotalMilliseconds:F2} " +
                    $"engineMs={EmbeddedJobEngine.Timing.FrameMs:F2} created={EmbeddedJobEngine.Timing.FrameCreates} reused={EmbeddedJobEngine.Timing.FrameReused}");
            }
        }
        if (Game.ActiveScenario != null)
        {
            timingFrames++;
            timingSeconds += fw->FrameDeltaTime;
            timingMaxFrame = Math.Max(timingMaxFrame, fw->FrameDeltaTime);
            timingNativeMs += System.Diagnostics.Stopwatch.GetElapsedTime(timingStart, timingGame).TotalMilliseconds;
            timingGameMs += System.Diagnostics.Stopwatch.GetElapsedTime(timingGame, timingControl).TotalMilliseconds;
            var controlFrameMs = System.Diagnostics.Stopwatch.GetElapsedTime(timingControl, timingEnd).TotalMilliseconds;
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
    private long nextSlowTimingReport, nextPullTimingReport;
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
        var accepted = localControl.Poll(now, busy: Cards?.Busy == true);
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
                        Status = Game.Zone != null && !Game.ZoneReady ? "Entering" :
                            Game.Zone == null && !NativePetRetirementState.Capture().Clear ? "Stopping" : Game.Status.ToString(), Zone = Game.Zone?.Name,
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
                        StartBlockedReason = Natives.Zone.StartBlockedReason(out _),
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
            if (Game?.Zone == null) BridgeWindow.IsOpen = false;
            return;
        }
        if (Config.OpenSimMenuOnInn)
            BridgeWindow.IsOpen = true;
    }

    private void OnLogout(int type, int code)
    {
        ZoneControl.NoteLogout(type, code);
        BridgeWindow.ClearOnLogout();
        Cards?.Logout();
        if (Multiplayer?.InSession == true) Multiplayer.LeaveSession();
    }

    private void OnDutyStarted(IDutyStateEventArgs args)
        => LogManager.LogCombatStart(args.TerritoryType.RowId);

    private void OnDutyWiped(IDutyStateEventArgs args)
        => LogManager.LogCombatEnd(args.TerritoryType.RowId, wipe: true);

    private void OnDutyCompleted(IDutyStateEventArgs args)
        => LogManager.LogCombatEnd(args.TerritoryType.RowId, wipe: false);

    private void OnCommand(string command, string args) => Framework.Run(() => ExecuteCommand(command, args));

    private void ExecuteCommand(string command, string args)
    {
        if (disposed) return;
        args = args.Trim();
        if (command == "/ddz" || args == "ddz" || args.StartsWith("ddz ", StringComparison.Ordinal))
        {
            if (Cards == null) ChatGui.Print("[塔塔露帮手] 请使用带有游戏大厅的橙月版本。");
            else Cards.Enqueue(command == "/ddz" ? args : args[3..]);
            return;
        }
        switch (args.Trim())
        {
            case "light" or "heavy" or "step" or "comet" or "blade":
                BridgeWindow.LabCommand(args.Trim());
                break;
            case "rooms":
                if (Game?.Zone != null || Cards?.Busy == true)
                    ChatGui.Print("[塔塔露帮手] 请先返回旅馆，再打开联机房间。");
                else BridgeWindow.OpenRooms();
                break;
            case "leave":
                if (practiceUnavailable is { } reason) ChatGui.Print($"[塔塔露帮手] {reason}");
                else if (Cards?.Busy == true) Cards.Enqueue("leave");
                else Runs.Leave();
                break;
            // Dragonsong's FFLogs numbers and the bots' fight (Sources/DSR-SIM-PLAN.md); read at the
            // next phase start.
            case "numbers on" or "numbers off":
                Config.DragonsongRealDamage = args.Trim() == "numbers on";
                Config.Save();
                DiagnosticLog.Info($"龙诗数值与队友战斗：{(Config.DragonsongRealDamage ? "开（下次开始生效）" : "关")}");
                break;
            default:
                BridgeWindow.Toggle();
                break;
        }
    }

    private void ShowPracticeControls() => BridgeWindow.IsOpen = Cards?.Busy != true;

    public void ToggleConfigUi() => BridgeWindow?.Toggle();
    public void ToggleMainUi() => BridgeWindow?.Toggle();

    internal bool TryUseQuickMedicine(out string reason)
    {
        if (combatRuntime == null)
        {
            reason = "战斗模型还没有初始化。";
            return false;
        }
        return combatRuntime.TryUseQuickMedicine(out reason);
    }

    public void OpenSettings()
    {
        if (BridgeWindow == null) return;
        BridgeWindow.IsOpen = true;
        BridgeWindow.BringToFront();
    }
}
