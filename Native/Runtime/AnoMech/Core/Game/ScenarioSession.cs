using System.Diagnostics;
using AnoMech.Core.Combat;
using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Text;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Core.Game;

public enum SessionMode
{
    // Single player.
    Local,
    // Runs the scenario for a multiplayer lobby.
    Host,
    // Sets the same stage but never runs or ticks the scenario's own logic; the host's packets
    // drive the run.
    Peer,
}

// One scenario run inside an InstanceSession, from Start to the reset, restart or leave that Ends
// it. Owns everything a restart has to redo: seating the party, the scenario's spawns and
// timeline, the run's death/mistake bookkeeping and its music.
public sealed class ScenarioSession
{
    // How long Events has to stay empty before it counts as "reached the end cleanly". Covers a
    // death whose failure check trails a few frames behind the scenario's own last scheduled
    // action.
    private const float MechanicResultSettleSeconds = 1f;
    private const float MistakeMarkCooldownSeconds = 1f;

    // Bardam's Mettle's Success/Failure marks (Checkmark/X): unnamed actions whose AnimationEnd
    // gimmick timeline plays the mark on the target. Every player in the party gets the run's.
    public const uint MechanicSuccessActionId = 9450;
    public const uint MechanicFailureActionId = 9451;

    // The dungeon's invisible helper, which casts both marks at each player.
    public const uint MarkHelperBNpcBase = 0x18D6;
    private const float FreezeDelaySeconds = 5f;
    private static readonly EnemySpawnConfig MarkHelper = new(BNpcBaseId: MarkHelperBNpcBase, Level: 1,
        EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper);

    private readonly SimWorld world;
    private readonly InstanceSession instance;
    private RunScenarioParams run;
    private IReadOnlyList<PartySlot?> roster;

    private float elapsed;
    private float? finishedElapsed;
    private bool resultReported;
    private bool firstDeathShown;
    private bool freezeScheduled;
    private bool forceFreeze;
    private int freezeGeneration;
    // Godmode deaths never set deathOccurred, so this is the only mistake signal spanning both modes.
    private float? lastMistakeElapsed;
    // With mechanicFailed, the source of truth for "did this run fail": a queue running dry says
    // nothing about either.
    private bool deathOccurred;
    private bool mechanicFailed;
    private readonly List<RunIssue> issues = [];
    private SimEnemy? markHelper;
    private float? wipedAt;
    private float? completionAt;
    private PullStatistics? statistics;
    internal event Action<Moniqi.Control.Protocol.LastRunSnapshot>? Settled;

    internal void Settle(bool exited = false)
    {
        if (statistics == null) return;
        // Explicit encounter victory takes precedence over earlier non-terminal mistakes.
        var cleared = world.SimEvents.Meter.Finished || resultReported && !HasFailed;
        var end = wipedAt ?? (resultReported ? completionAt : null) ?? world.Events.Elapsed;
        if (statistics.Finish(cleared, !cleared && (Paused || resultReported && HasFailed), wipedAt.HasValue,
            exited, HasFailed || lastMistakeElapsed != null, end) is { } snapshot)
            Settled?.Invoke(snapshot);
    }

    internal void RecordDeath(PartyRole role, string cause, bool prevented)
    {
        statistics?.Death((int)role, cause, world.Events.Elapsed, prevented);
        // A prevented hit belongs in the review without announcing a death or freezing the run.
        if (prevented) issues.Add(new RunIssue(elapsed, $"练习保护已为队伍第 {(int)role + 1} 位成员挡下致命伤害「{cause}」。"));
    }

    public IScenario Scenario => run.Scenario;
    public SessionMode Mode { get; }
    internal bool IsCombatRoom => Mode is SessionMode.Host or SessionMode.Peer && Scenario is Multiplayer.IRoomCombatScenario;
    public float ElapsedSeconds => elapsed;
    internal float? OpeningCountdownDue { get; set; }
    internal Action? AttackPull { get; set; }
    internal int OpeningSeconds { get; set; } = PullCountdown.Seconds;
    internal bool Interactive { get; set; }
    internal bool ReturnToOpening => Interactive && Paused && !Ended && (wipedAt.HasValue || forceFreeze);
    public int ActiveSeed { get; private set; }

    // Set once the post-first-death freeze timer fires; Game stops ticking the sim while true.
    public bool Paused { get; private set; }

    // Deaths (godmode's too) and failed mechanics, in the order they happened.
    public IReadOnlyList<RunIssue> Issues => issues;
    public bool Ended { get; private set; }

    private bool HasFailed => deathOccurred || mechanicFailed;

    public SessionStatus Status =>
        Paused ? SessionStatus.Frozen
        : HasFailed ? (resultReported ? SessionStatus.CompletedFailed : SessionStatus.Failed)
        : resultReported ? (lastMistakeElapsed is null ? SessionStatus.Succeeded : SessionStatus.CompletedWithMistake)
        : lastMistakeElapsed is null ? SessionStatus.Running
        : SessionStatus.RunningWithMistake;

    // Raised once, when the timeline ran dry and stayed so with the run not failed. clean: no
    // mistake marked either.
    public event Action<bool>? Finished;
    public event Action<string>? MechanicFailed;

    internal ScenarioSession(SimWorld world, InstanceSession instance, RunScenarioParams run, IReadOnlyList<PartySlot?> roster)
    {
        this.world = world;
        this.instance = instance;
        this.run = run;
        this.roster = roster;
        Mode = instance.Mode;
    }

    // Null, with why, when the run can't start in `instance`. Touches nothing, so a refused restart
    // leaves the current run playing.
    public static ScenarioSession? Create(SimWorld world, InstanceSession instance, RunScenarioParams run, out string? refusal,
        ScenarioSession? prepared = null)
    {
        refusal = Refusal(instance, run, out var roster);
        if (refusal == null && prepared != null && prepared.instance == instance && prepared.Scenario == run.Scenario)
        {
            // The room can finalize its roster at Start. Keep the seated player's job owner.
            prepared.run = run;
            prepared.roster = roster!;
            return prepared;
        }
        if (refusal is null) return new ScenarioSession(world, instance, run, roster!);
        Plugin.Log.Warning($"ScenarioSession: refusing to start {run.Scenario.Name} -- {refusal}.");
        return null;
    }

    private static string? Refusal(InstanceSession instance, RunScenarioParams run, out IReadOnlyList<PartySlot?>? roster)
    {
        roster = null;
        var scenario = run.Scenario;
        if (!instance.IsLoaded || instance.Zone != scenario.Phase.Zone) return $"not in {scenario.Phase.Zone.Name}";
        // A deferred start may land in a state the click didn't see.
        if (Natives.Zone.StartBlockedReason(out _) is { } blocked) return blocked;

        // Per-player settings the fight can't produce together. Empty for a peer and for solo,
        // so only a host's own setup is refused here; this is the funnel every entry point
        // (both windows, /ano start) passes through.
        if (scenario.SettingsConflicts is { Count: > 0 } conflicts)
        {
            foreach (var conflict in conflicts)
                Plugin.Log.Warning($"ScenarioSession: {scenario.Name} settings conflict -- {conflict}");
            return "impossible scenario settings";
        }

        var player = Natives.BattleCharas.LocalPlayer;
        if (!player.Exists) return "no local player";

        roster = run.Party.Roster(player.ClassJob);
        if (instance.Mode != SessionMode.Peer && roster.Any(slot => slot is null))
        {
            if (!scenario.SupportsSolo) return $"{scenario.Name} does not support Solo mode";
            if (run.SelectedAi is not null) return "a strat needs a full party";
        }
        return null;
    }

    public void Start()
    {
        var started = Stopwatch.GetTimestamp();
#if DEBUG
        // Here rather than in scenario.Run (which peers skip).
        DiagnosticLog.Clear();
#endif
        // The run's clock starts at 0, as EventScheduler.FromRunStart's offsets assume: a stay's
        // first run follows no End to have cleared it.
        if (!Interactive) world.Events.Clear();
        world.SimEvents.Meter.Reset();
        var phase = Scenario.Phase;
        world.SimEvents.Meter.BeginPhase(phase.Name);
        var zone = phase.Zone;
        world.Waymarks.Prepare(phase, run.SelectedWaymark);
        // Before ApplyParty: the spawn ring draws from the run's party-spawn stream.
        var seed = run.Seed ?? Random.Shared.Next();
        ActiveSeed = seed;
        world.Reseed(seed);
        if (Scenario is Multiplayer.IRoomCombatScenario) world.Raidboss.RoomMode = Mode;
        // The new run cleared the log. Already drawn opening actors will not
        // receive another spawn packet when the scenario adopts them.
        if (Interactive && world.Raidboss.Enabled)
            foreach (var enemy in world.Children.OfType<SimEnemy>())
                if (enemy.IsOpeningTarget && enemy.IsActive && !enemy.PacketSpawnPending)
                {
                    world.Raidboss.SceneActor(enemy, true);
                    world.Raidboss.PositionAndModel(enemy, enemy.SpawnConfig.ModelState);
                }
        world.Failed += OnMechanicFailed;
        Plugin.Log.Info($"Game: {Scenario.Name} seed {seed}");
        world.Party.ActionLevelCap = run.Party.ActionLevelCap;
        world.Party.DancePartnerSeat = run.Party.DancePartnerSeat;
        world.ApplyParty(roster);
        var seated = Stopwatch.GetTimestamp();
        // ApplyParty's combat packet cannot reach a replacement whose native slot is still empty.
        if (Mode is SessionMode.Local or SessionMode.Host && Scenario is ICombatEncounter100)
            foreach (var member in world.Party.AllMembers())
                if (member is SimPartyNpc { PacketSpawnPending: true } pending)
                    pending.EnterCombatOnSpawn = true;
        if (Mode != SessionMode.Peer || Scenario is Multiplayer.IRoomCombatScenario)
        {
            if (Mode != SessionMode.Peer) statistics = new(world.Teaching.RunId, zone.Name, phase.Name);
            var jobs = new int[8];
            var self = -1;
            for (var i = 0; i < 8; i++)
            {
                var actor = world.Party.Get(i);
                var job = actor switch
                {
                    SimNetworkPuppet puppet => puppet.ClassJob,
                    SimPartyNpc bot => bot.ClassJob,
                    _ => actor?.Proxy?.ClassJob ?? 0
                };
                statistics?.Seat(i, job, actor is SimPlayer);
                jobs[i] = job;
                if (actor is SimPlayer) self = i;
            }
            world.SimEvents.Meter.Act.Start((int)zone.TerritoryId, jobs, self,
                Scenario is Multiplayer.IRoomCombatScenario ? Mode : SessionMode.Local);
            world.SimEvents.Meter.Pull = statistics;
        }
        instance.ApplyPhase(phase);
        var ready = Stopwatch.GetTimestamp();
        if (!zone.UsesScenarioDirectorInitialization) Natives.Director.Commence();
        // zone.Run also creates the arena boundary PlacePlayer's out-of-arena check reads, so that
        // check no-ops for a peer.
        if (Mode != SessionMode.Peer)
        {
            // Log-and-rethrow, so the exception reaches our own log too.
            world.SimEvents.Listener = Scenario;
            try
            {
                zone.Run(world);
                phase.Run(world);
                instance.HandOffEntranceEnemy(Scenario);
                Scenario.Run(world, run.SelectedAi);
            }
            catch (Exception e)
            {
                DiagnosticLog.Warn($"[ScenarioSession.Start] zone/phase/scenario.Run threw -- scenario load aborted here: {e}");
                throw;
            }
            if (Plugin.Config.EnableMechanicResultMarks) markHelper = world.SpawnEnemy(MarkHelper);
        }
        // Both host and peer: RunInstanceEvents carries no RNG/AI/damage-check dependency.
        Scenario.RunInstanceEvents(world);
        var scripted = Stopwatch.GetTimestamp();
        instance.PlacePlayer();
        if (Mode == SessionMode.Local && zone.FaceArenaOnFirstStart)
            Natives.Zone.InitializeArenaView(world.Coordinates.ToGlobal(System.Numerics.Vector3.Zero));
        Natives.UserActions.OnScenarioStart(Interactive);
        var placed = Stopwatch.GetTimestamp();
        StartMusic();
        var submitted = Stopwatch.GetTimestamp();
        if (Stopwatch.GetElapsedTime(started, submitted).TotalMilliseconds >= 12)
        {
            static double Ms(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;
            DiagnosticLog.Warn($"[PracticeStart] mode={Mode} interactive={Interactive} seatMs={Ms(started, seated):F2} " +
                $"phaseMs={Ms(seated, ready):F2} scenarioMs={Ms(ready, scripted):F2} placeMs={Ms(scripted, placed):F2} musicMs={Ms(placed, submitted):F2}");
        }
        DiagnosticLog.Info($"Starting {Scenario.FullName()} ({Mode})");
    }

    public void Tick(float deltaSeconds)
    {
        if (Mode == SessionMode.Peer) return;
        elapsed += deltaSeconds;
        Scenario.Tick(deltaSeconds, elapsed);
        UpdateMechanicResult(deltaSeconds);
    }

    // Infers a clean run from Events running dry and staying empty, rather than needing each
    // scenario to report its own completion.
    private void UpdateMechanicResult(float deltaSeconds)
    {
        if (resultReported || Interactive && freezeScheduled) return;
        if (!Scenario.CanComplete || !world.Events.IsEmpty)
        {
            completionAt = null;
            finishedElapsed = null;
            return;
        }
        completionAt ??= world.Events.Elapsed;
        finishedElapsed = (finishedElapsed ?? 0f) + deltaSeconds;
        if (finishedElapsed < MechanicResultSettleSeconds) return;
        resultReported = true;
        Settle();
        if (HasFailed)
        {
            PrintFailureSummary();
            return;
        }
        var clean = lastMistakeElapsed is null;
        if (clean) PlayMark(MechanicSuccessActionId);
        world.SimEvents.Meter.Finish();
        Finished?.Invoke(clean);
    }

    // A death reported in this run, godmode or not: the first one's overlay, and the mistake mark.
    public void OnDeathReported(string message)
    {
        issues.Add(new RunIssue(elapsed, message));
        if (!firstDeathShown)
        {
            firstDeathShown = true;
            Plugin.ToastGui.ShowError(message);
        }
        MarkMistake();
    }

    private void OnMechanicFailed(string reason, bool freeze)
    {
        mechanicFailed = true;
        statistics?.Failed(reason, freeze && !Plugin.Game.GodMode, world.Events.Elapsed);
        issues.Add(new RunIssue(elapsed, reason));
        DiagnosticLog.Warn($"[ScenarioSession] Mechanic failed at t={elapsed:F2}: {reason}");
        Plugin.ChatGui.Print(new XivChatEntry { Type = XivChatType.SystemMessage, Message = $"[副本练习室] 机制失败：{reason}" });
        MarkMistake();
        MechanicFailed?.Invoke(reason);
        if (freeze) ScheduleFreeze(force: true);
    }

    private void MarkMistake()
    {
        if (lastMistakeElapsed is { } last && elapsed - last <= MistakeMarkCooldownSeconds) return;
        lastMistakeElapsed = elapsed;
        PlayMark(MechanicFailureActionId);
    }

    private void PrintFailureSummary()
    {
        var lines = string.Join("　", issues.Select(i => $"{i.Time:F1} 秒　{i.Description}"));
        Plugin.ChatGui.Print(new XivChatEntry { Type = XivChatType.SystemMessage, Message = $"[副本练习室] 练习失败。{lines}" });
    }

    private void PlayMark(uint actionId)
    {
        if (Plugin.Config.EnableMechanicResultMarks && markHelper is { IsActive: true } helper)
            foreach (var player in world.Party.Players()) helper.Cast(actionId, player, animationLock: 0f);
    }

    // A recoverable death keeps interactive pulls alive. Terminal mechanics and
    // full wipes still settle after the existing failure presentation window.
    public void OnKilled()
    {
        if ((Interactive || Scenario is ICombatEncounter100 ||
             Mode != SessionMode.Local && Scenario is Multiplayer.IRoomCombatScenario) && world.Party.IsAlive) return;
        deathOccurred = true;
        if (!world.Party.IsAlive) wipedAt = world.Events.Elapsed;
        if (!Scenario.FreezeOnPartyDeath && world.Party.AllMembers().Any(m => m.IsAlive())) return;
        ScheduleFreeze();
    }

    private void ScheduleFreeze(bool force = false)
    {
        if (Plugin.Game.GodMode) return;
        forceFreeze |= force;
        if (freezeScheduled) return;
        freezeScheduled = true;
        var generation = ++freezeGeneration;
#if DEBUG
        AnoMech.Windows.DamageDebugWindow.Instance?.Freeze();
#endif
        // Run-owned: retiring a mechanic must not delete the timer while leaving its latch set.
        world.Events.AddUnowned(FreezeDelaySeconds, () =>
        {
            if (Ended || Plugin.Game.GodMode || generation != freezeGeneration) return;
            if (!forceFreeze && (Interactive || !Scenario.FreezeOnPartyDeath) && world.Party.IsAlive)
            {
                wipedAt = null;
                if (Interactive) deathOccurred = false;
                freezeScheduled = false;
                return;
            }
            Paused = true;
            Settle();
            PrintFailureSummary();
        });
    }

    internal void ResumeProtectedPractice()
    {
        statistics?.Resume();
        wipedAt = null;
        Paused = false;
        freezeScheduled = false;
        forceFreeze = false;
        freezeGeneration++;
    }

    public void End() => End(releaseWorld: true);

    internal void RetireForUnload() => End(releaseWorld: false);

    private void End(bool releaseWorld)
    {
        if (Ended) return;
        Settle();
        world.SimEvents.Meter.Pull = null;
        Ended = true;
        AttackPull = null;
        world.Party.ActionLevelCap = null;
        world.Party.DancePartnerSeat = -1;
        world.SimEvents.Meter.Finish();
        world.Failed -= OnMechanicFailed;
        try { Scenario.OnRunEnd(world); }
        catch (Exception e) { DiagnosticLog.Warn($"[ScenarioSession.End] scenario cleanup failed: {e}"); }
        world.Events.Clear();
        if (releaseWorld) world.EndRun(Interactive);
#if DEBUG
        AnoMech.Windows.DamageDebugWindow.Instance?.ResetFreeze();
#endif
    }

    private void StartMusic()
    {
        DiagnosticLog.Info($"[Bgm] Suppress scenario BGM: {(Plugin.Config.SuppressBgm ? "on" : "off")}.");
        if (!Plugin.Config.SuppressBgm && Scenario.OpeningBgm != 0)
            world.PlayBgm(Scenario.OpeningBgm, Scenario.BgmSecondsAtStart);
    }

}

public sealed record RunIssue(float Time, string Description);
