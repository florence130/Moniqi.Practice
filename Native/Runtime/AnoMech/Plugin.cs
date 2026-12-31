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

    private LocalPracticeCommands? localControl;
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
                var cleanup = new CleanupSteps();
                StopPracticeRuntime(cleanup);
                runtimeControl!.ReportCompatibilityFailure(practiceUnavailable);
                cleanup.ReportFailures(LogCleanupFailure);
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
        Game = new Game { ManualPulls = true, PreparingCombatEngine = () => PracticeEngines?.Preparing == true };
        // Warm during entry, not on every plugin reload in the inn. A retry
        // interpreter is useful only while this practice instance is open.
        Game.InstanceEntered += (_, _) => PracticeEngines?.Start();
        Game.InstanceExited += () => PracticeEngines?.DiscardPending();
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
        {
            var inbox = new ExternalControl(PluginInterface.GetPluginConfigDirectory(), process.Id,
                process.StartTime.ToUniversalTime().Ticks, record => DiagnosticLog.Info(JsonSerializer.Serialize(record)));
            localControl = new(inbox, Game, Multiplayer, Runs, () => LocalPracticeObservation.Serialize(Runs, combatRuntime));
        }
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
            var cleanup = new CleanupSteps();
            DetachPluginHandlers(cleanup);
            StopPracticeRuntime(cleanup);
            cleanup.Run(windowSystem.RemoveAllWindows);
            cleanup.Release(BridgeWindow);
            cleanup.Release(legacyControlPipe);
            cleanup.Release(controlPipe);
            cleanup.Release(runtimeControl);
            cleanup.ReportFailures(LogCleanupFailure);
        }
    }

    private static void LogCleanupFailure(Exception error) => Log.Error(error, "Plugin cleanup failed.");

    private void DetachPluginHandlers(CleanupSteps cleanup)
    {
        cleanup.Run(() => Framework.Update -= InitializePractice);
        cleanup.Run(Core.Game.PullCountdown.Stop);
        cleanup.Run(() => PluginInterface.UiBuilder.Draw -= MechanicTeachingOverlay.Draw);
        if (BridgeWindow != null) cleanup.Run(() => PluginInterface.UiBuilder.Draw -= BridgeWindow.DrawActionLab);
        cleanup.Run(() => PluginInterface.UiBuilder.Draw -= windowSystem.Draw);
        cleanup.Run(() => PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi);
        cleanup.Run(() => PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi);
        foreach (var command in registeredCommands) cleanup.Run(() => CommandManager.RemoveHandler(command), command);
        registeredCommands.Clear();
    }

    private void StopPracticeRuntime(CleanupSteps cleanup)
    {
        if (!practiceStarted) return;
        practiceStarted = false;
        DetachPracticeHandlers(cleanup);
        cleanup.Release(Cards);
        Cards = null;
        cleanup.Release(Presentation);
        Presentation = null;
        cleanup.Release(calibrationControl);
        cleanup.Release(combatRuntime);
        cleanup.Release(PracticeEngines);
        PracticeEngines = null;
        cleanup.Run(TimelineDebug.Shutdown);
        cleanup.Release(Multiplayer);
        cleanup.Release(Game);
        cleanup.Run(Natives.Dispose);
        cleanup.Release(LogManager);
        cleanup.Release(FailureBanner);
#if DEBUG
        cleanup.Release(DamageDebugWindow);
#endif
        // ZoneControl can be constructed before GameNatives.Install publishes its interface.
        cleanup.Release(ZoneControl.Current);
        cleanup.Run(DiagnosticLog.Shutdown);
    }

    private void DetachPracticeHandlers(CleanupSteps cleanup)
    {
        cleanup.Run(() => Framework.Update -= OnFrameworkUpdate);
        cleanup.Run(() => ClientState.TerritoryChanged -= OnTerritoryChanged);
        cleanup.Run(() => ClientState.Logout -= OnLogout);
        cleanup.Run(() => DutyState.DutyStarted -= OnDutyStarted);
        cleanup.Run(() => DutyState.DutyWiped -= OnDutyWiped);
        cleanup.Run(() => DutyState.DutyCompleted -= OnDutyCompleted);
        if (FailureBanner != null) cleanup.Run(() => windowSystem.RemoveWindow(FailureBanner));
#if DEBUG
        if (DamageDebugWindow != null) cleanup.Run(() => windowSystem.RemoveWindow(DamageDebugWindow));
#endif
    }

    private const float MaxSimFrame = .25f;
    private readonly PracticeFrameTiming frameTiming = new();

    private unsafe void OnFrameworkUpdate(IFramework framework)
    {
        // The native animation clock keeps sub-millisecond precision across long pulls.
        var fw = CSFramework.Instance();
        if (fw == null) return;
        var delta = fw->FrameDeltaTime;
        var start = Stopwatch.GetTimestamp();
        EmbeddedJobEngine.Timing.BeginFrame();
        if (!TickNative(delta)) return;
        var game = Stopwatch.GetTimestamp();
        TickSimulation(SimulationStep(delta));
        var afterGame = Stopwatch.GetTimestamp();
        TickRoomAndUi(delta);
        var control = Stopwatch.GetTimestamp();
        TickControl();
        frameTiming.Record(Game, delta, new(start, game, afterGame, control, Stopwatch.GetTimestamp()));
    }

    private bool TickNative(float delta)
    {
        // Zone observation guards every other stage, including paused and faulted simulations.
        try { Natives.Tick(delta); }
        catch (Exception error)
        {
            ReportFault(PracticeFault.Native, error);
            runtimeControl?.ObservationLost(error, PracticeFault.Native);
            return false;
        }
        try { localControl?.Tick(DateTimeOffset.UtcNow, Cards?.Busy == true); }
        catch (Exception error) { ReportFault(PracticeFault.Control, error); }
        try { Runs.Tick(); }
        catch (Exception error) { ReportFault(PracticeFault.Run, error); }
        return true;
    }

    private float SimulationStep(float delta)
    {
        if (delta <= MaxSimFrame || Game.Mode != SessionMode.Local || Game.ActiveScenario == null || Game.Paused)
            return delta;
        // Compensate countdown first. Holding only the discarded time keeps music aligned.
        var step = PullCountdown.FrameStep(Game, delta, MaxSimFrame);
        if (step >= delta) return delta;
        try { Game.World.HoldBgm(delta - step); }
        catch (Exception error) { ReportFault(PracticeFault.Music, error); }
        DiagnosticLog.Info($"[PracticeFrame] Held a {delta:F2}s frame to {step:F2}s of fight time.");
        return step;
    }

    private void TickSimulation(float simDelta)
    {
        try { Presentation?.Tick(); }
        catch (Exception e) { ReportFault(PracticeFault.Presentation, e); }
        try { BridgeWindow.DispatchLabInput(); }
        catch (Exception e) { ReportFault(PracticeFault.Panel, e); }
        try { Game.Tick(simDelta); }
        catch (Exception e) { ReportFault(PracticeFault.Simulation, e); }
    }

    private void TickRoomAndUi(float delta)
    {
        try { Cards?.Tick(delta); }
        catch (Exception e) { Log.Error(e, "Card room update failed."); }
        try { if (Cards?.Busy != true) SpectatorCamera.Tick(); }
        catch (Exception e) { ReportFault(PracticeFault.Camera, e); }
#if DEBUG
        try { DamageDebugWindow.Instance?.Tick(delta); }
        catch (Exception e) { DiagnosticLog.Warn($"[Plugin] DamageDebugWindow.Tick threw: {e}"); }
#endif
        try { Multiplayer.Tick(delta); }
        catch (Exception e) { ReportFault(PracticeFault.Multiplayer, e); }
        try { Core.Game.PullCountdown.Tick(); }
        catch (Exception e) { ReportFault(PracticeFault.Countdown, e); }
    }

    private void TickControl()
    {
        try
        {
            runtimeControl?.Tick();
            BridgeWindow.Tick();
            frameTiming.ObserveSnapshot(runtimeControl);
        }
        catch (Exception error) { ReportFault(PracticeFault.Control, error); }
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
