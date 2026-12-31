using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;
using Moniqi.Control.Protocol;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru.Encounter;

// A single local ScenarioSession owns the roster, random streams, world and HP for the pull.
internal sealed partial class FruEncounterScenario : IScenario, IPartyActionListener, IPartyEnmityControl, IFruCombatTimeline, IFruPandoraWingEnmity, AnoMech.Multiplayer.IRoomCombatScenario
{
    public byte RequiredLevel => 100;
    public bool AllowsJobOverride => false;
    internal const string StrategyName = "国服野队（双竖排 / 正六芒星顺 30° / 人群车头 / 翻花绳 17Y / 无脑塔近一奶左远右）";
    private sealed class DefaultMovement : IScenarioAi { public string Name => StrategyName; }
    private FruEncounterNumbers? numbers;
    private bool gaugeStarted;
    private IDutyNumbers? previousNumbers;
    private SimWorld world = null!;
    private DragonsongTarget[]? targetPins;
    internal DragonsongTargetPlan? Targets { get; private set; }
    internal void ConfigureTargets(DragonsongTarget[]? pins) => targetPins = pins?.Select(pin => pin.Copy()).ToArray();

    private void RollTargets(SimWorld current)
    {
        if (!FruTargeting.TryCreate(targetPins, out var targets, out var error,
                group => current.Rng.Fork("fru-targets-" + group).Next))
            throw new InvalidOperationException(error);
        Targets = targets;
    }
    private FruEncounterRules rules = null!;
    private FruMechanicActors? stageActors;
    private EventScheduler.Scope? transition;
    private IWorldEventListener? sequence;
    private FruDamageReceipts? receipts;
    private SimCharacter? tank;
    private SimEnemy? defeatedPandora, arrivingOracle;
    public SimEnemy? CountdownTarget { get; private set; }
    private float pullAt;
    public float? CountdownRemaining => PartyPreparation && pullAt > 0 ? pullAt - world.Events.Elapsed : null;

    public bool AcceptEntranceEnemy(SimEnemy enemy)
    {
        if (StartingPhase != EdenPhase.Fatebreaker || enemy.BNpcBaseId != (uint)EdenActor.Fatebreaker) return false;
        CountdownTarget = enemy;
        return true;
    }

    public bool CanPrecast(SimCharacter source, SimEnemy target, uint action, float castSeconds) =>
        AllowsPrecast(this, world, source, target, action, castSeconds);

    internal static bool AllowsPrecast(IFruCombatTimeline arena, SimWorld world, SimCharacter source, SimEnemy target, uint action, float castSeconds) =>
        arena.PartyPreparation && ReferenceEquals(target, arena.CountdownTarget) &&
        arena.CountdownRemaining is > 0 and var remaining && castSeconds >= remaining &&
        source.IsAlive() && target.IsAlive() && world.Party.AllMembers().Contains(source) &&
        ((source.Proxy?.ClassJob, action) is (24, 25859) or (28, 25865) or (35, 25856) ||
         action != 0 && source.Proxy is { } proxy && action == CombatCountdown.Level100(proxy.ClassJob, proxy.Level));
    private readonly HashSet<Guid> acceptedProvokes = [];
    private readonly HashSet<uint> acceptedProvokePackets = [];
    private int? selectedAi;
    private bool changing, terminal;
    private float entered;
    private float junctionAt;

    internal FruEncounterScenario() : this(EdenPhase.Fatebreaker) { }
    private FruEncounterScenario(EdenPhase startingPhase) => StartingPhase = CombatPhase = startingPhase;

    // The defeated joint originals leave several actionable seconds before 40232 applies 2408.
    public bool JointVictoryBeforeStun => CombatPhase == EdenPhase.Both && !changing && rules.BothDefeated &&
        rules.DarkCrystalsDestroyed == 0 && rules.Health(new(EdenActor.Fragment)) > 0;
    public (double TargetableFor, double HiddenFor)? NextIntermission(SimEnemy enemy) => sequence switch
    {
        FruFatebreakerSequence fatebreaker => fatebreaker.NextIntermission(enemy),
        FruUsurperSequence usurper => usurper.NextIntermission(enemy),
        _ => null
    };
    public double? TargetableFor(SimEnemy enemy) => NextIntermission(enemy)?.TargetableFor;
    public float? TimeUntilSecondOriginal => (sequence as FruJointSequence)?.TimeUntilSecondOriginal;
    public double? TimeUntilSingleOriginalReturn => sequence switch
    {
        FruFatebreakerSequence fatebreaker => fatebreaker.TimeUntilReturn,
        FruUsurperSequence usurper => usurper.TimeUntilReturn,
        _ => null
    };
    public double? TimeUntilOriginalsReturn => (sequence as FruJointSequence)?.TimeUntilOriginalsReturn;
    public float? TimeUntilTowerBlastburn => (sequence as FruFatebreakerSequence)?.TimeUntilTowerBlastburn;
    public float? TimeUntilPandoraRelease => (sequence as FruPandoraSequence)?.TimeUntilFinalRelease;
    internal FruIceSequence? ActiveRays => sequence is FruIceSequence { RaysPending: true } ice ? ice : null;
    public bool PreparingJunction => CombatPhase == EdenPhase.Ice && PreparingEntry(EdenPhase.Oracle) &&
        junctionAt - world.Events.Elapsed is > 0 and <= 5;
    internal bool PreparingEntry(EdenPhase next) => changing && rules.Phase == next;
    public EdenPhase StartingPhase { get; }
    internal static FruEncounterScenario FromStage(EdenPhase stage) => stage switch
    {
        EdenPhase.Usurper or EdenPhase.Ice or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora => new(stage),
        _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "Select a development entry from P2 to P5.")
    };

    public string Name => StartingPhase == EdenPhase.Fatebreaker ? "Futures Rewritten (Ultimate)" : $"Futures Rewritten ({StartingPhase} practice)";
    public IPhase Phase => FruZone.Opening;
    bool IScenario.IncludesPullCountdown => true;
    void IScenario.PrepareMusic(IBgm music)
    {
        var track = ((IScenario)this).PreparationPhase.Bgm;
        music.Prepare(track == 0 ? BgmId.Fatebreaker : track,
            StartingPhase == EdenPhase.Pandora ? FruJointSequence.PandoraBgmOffset : 0f, phase: true);
    }
    IPhase IScenario.PreparationPhase => StartingPhase switch
    {
        EdenPhase.Usurper or EdenPhase.Ice => FruZone.P2,
        EdenPhase.Oracle => FruZone.P3,
        EdenPhase.Both => FruZone.P4,
        EdenPhase.Pandora => FruZone.P5,
        _ => FruZone.Opening
    };
    public bool FreezeOnPartyDeath => false;
    public bool PartyPreparation { get; private set; }
    public bool CanComplete => terminal && defeatedPandora == null && CombatPhase == EdenPhase.Clear;
    public IReadOnlyList<IScenarioAi> AiStrats { get; } = [new DefaultMovement()];
    public EdenPhase CombatPhase { get; private set; }
    internal event Action<EdenPhase>? PhaseEntered;
    public bool SaveForPandora => sequence is FruJointSequence { SaveForPandora: true };
    public bool NeedsJointEnrageBurst => sequence is FruJointSequence { NeedsEnrageBurst: true };
    public IReadOnlyList<SimEnemy> DamageTargets => receipts?.DamageTargets ?? [];
    public bool CanApplyPartyDamage(SimWorld currentWorld, SimCharacter source, SimEnemy target, uint actionId, DamageEventContext acceptedContext)
        => receipts?.CanApplyPartyDamage(currentWorld, source, target, actionId, acceptedContext) == true;

    internal RunScenarioParams CreateRun(int seed, byte rangedJob = 38) => new(this, FruRecordedParty.Create(rangedJob), 0, 0, seed);

    public void Run(SimWorld worldParam, int? ai)
    {
        world = worldParam;
        RollTargets(world);
        selectedAi = ai;
        rules = new(StartingPhase);
        tank = null;
        manualProvokes.Clear();
        defeatedPandora = null;
        terminal = changing = gaugeStarted = false;
        previousNumbers = world.Numbers;
        world.Numbers = numbers = new(world);
        transition = world.Events.CreateScope();
        receipts = null;
        CombatPhase = StartingPhase;
        entered = world.Events.Elapsed;
        PartyPreparation = true;
        pullAt = 0;
        if (StartingPhase == EdenPhase.Oracle && !world.HasStagedEnemy((uint)EdenActor.Oracle))
        {
            ApplyArena(FruZone.P2);
            world.SetDamageContext("Eden Oracle practice preparation");
            AnnouncePull("暗之巫女即将登场，请在转场期间做好准备。");
            At(FruPartyProfile.OraclePreparationMs / 1000f - PullCountdown.Duration(world), StartPullCountdown);
            At(FruPartyProfile.OraclePracticeLeadMs / 1000f, () => BeginOracleTransition(null));
            return;
        }
        switch (StartingPhase)
        {
            case EdenPhase.Usurper or EdenPhase.Ice: ApplyArena(FruZone.P2); break;
            case EdenPhase.Oracle: ApplyArena(FruZone.P3); break;
            case EdenPhase.Both: ApplyArena(FruZone.P4); break;
            case EdenPhase.Pandora: ApplyArena(FruZone.P5); break;
        }
        PreparePullTarget();
        StartPullCountdown();
    }

    IReadOnlyList<EnemySpawnConfig> IScenario.OpeningEnemies(SimWorld arena) =>
        StartingPhase == EdenPhase.Ice ? [FruIceSequence.UsurperConfig] :
        OpeningConfig(arena) is { } config ? [config] : [];

    private EnemySpawnConfig? OpeningConfig(SimWorld arena) => StartingPhase switch
    {
        EdenPhase.Fatebreaker => FruZone.FatebreakerEntrance,
        EdenPhase.Usurper => BossConfig(EdenActor.Usurper, BNpcNameId.Usurper, LayoutId.UsurperP2, null, false),
        EdenPhase.Oracle => BossConfig(EdenActor.Oracle, BNpcNameId.Oracle, LayoutId.OracleP3, Appearance.Oracle, false),
        EdenPhase.Both => FruJointSequence.OpeningConfig(arena, false),
        EdenPhase.Pandora => BossConfig(EdenActor.Pandora, BNpcNameId.Pandora, LayoutId.PandoraP5, null, false),
        _ => null
    };

    private void PreparePullTarget()
    {
        world.SetDamageContext(StartingPhase.ToString());
        stageActors = new(world);
        if (CountdownTarget is { } entrance) stageActors.Adopt(entrance);
        else if (OpeningConfig(world) is { } config) CountdownTarget = stageActors.Spawn(config);
        if (CountdownTarget != null) CountdownTarget.HealthFloor = uint.MaxValue;
    }

    private void StartPullCountdown()
    {
        pullAt = PullCountdown.Start(world, At);
        if (StartingPhase == EdenPhase.Fatebreaker && selectedAi != null) At(1, () =>
        {
            if (PartyPreparation) new FruPositioning(world).PrepareFatebreaker(pullAt);
        });
        if (StartingPhase == EdenPhase.Ice && selectedAi != null) At(1, () => FruIceSequence.StageFrost(world, pullAt));
        void Pull()
        {
            if (!PartyPreparation) return;
            PullCountdown.Pulled(world);
            pullAt = world.Events.Elapsed;
            PartyPreparation = false;
            if (StartingPhase != EdenPhase.Fatebreaker && CountdownTarget is { } opening)
            {
                opening.HealthFloor = 0;
                opening.ActorControl.SetWeaponDrawn(true);
                opening.ActorControl.SetInCombat(true);
                opening.SetTarget(Aggro(), follow: false);
            }
            Begin(StartingPhase);
            CountdownTarget = null;
            world.Announce("战斗开始！");
            if (StartingPhase == EdenPhase.Fatebreaker && selectedAi != null) At(.22f, () => new FruPositioning(world).ApproachFatebreaker());
        }
        PullCountdown.OnAttack(world, () => transition?.Run(Pull));
        At(pullAt - world.Events.Elapsed, Pull);
    }

    private void AnnouncePull(string message)
    {
        world.Announce(message);
        Plugin.ToastGui.ShowNormal(message);
    }

    SimCharacter? IFruPandoraWingEnmity.CurrentEnmityTarget => Aggro();

    SimCharacter? IPartyEnmitySource.EnmityHolder(SimEnemy enemy)
    {
        if (PartyPreparation || terminal || CombatPhase == EdenPhase.Ice || !DamageTargets.Contains(enemy)) return null;
        return sequence is FruJointSequence joint ? joint.Holder(enemy) : Aggro();
    }

    private SimCharacter? Aggro() => tank is { } current && current.IsAlive() ? current :
        world.Party.Get(PartyRole.MainTank) is { } mt && mt.IsAlive() ? mt :
        world.Party.Get(PartyRole.OffTank) is { } st && st.IsAlive() ? st : world.Party.ActiveMembers().FirstOrDefault();

    public void OnPlayerAction(PlayerAction action)
    {
        if (world?.Party.Player is { } player) OnMemberAction(player, action);
    }

    private readonly Dictionary<SimEnemy, float> manualProvokes = [];

    internal bool YieldRecordedProvoke(SimEnemy boss, float plannedAt)
    {
        if (!manualProvokes.TryGetValue(boss, out var manual) ||
            ((IPartyEnmitySource)this).EnmityHolder(boss) is not { } holder || world.Party.IsBotDriven(holder)) return false;
        // The first recorded claims at +0.851/+0.940 are openers. A human who
        // has already pulled takes precedence even when that input is still ahead.
        var opening = CombatPhase is EdenPhase.Fatebreaker or EdenPhase.Usurper && plannedAt <= entered + 1f;
        return opening || manual >= plannedAt || boss.IsCasting;
    }

    public void OnMemberAction(SimCharacter caster, PlayerAction action)
    {
        if (action.Step == PlayerActionStep.Resolved && action.ActionId == 7533 &&
            DamageTargets.FirstOrDefault(e => e.GameObjectId.Id == action.TargetId) is { } target &&
            caster.IsAlive())
        {
            if (!world.Party.IsBotDriven(caster)) manualProvokes[target] = world.Events.Elapsed;
            Provoke(target, caster);
        }
    }

    // Called by the recorded driver after its original 7533 response receives a global sequence.
    internal bool OnNpcProvokeReleased(ActionActorSnapshot? source, ActionActorSnapshot? target, DamageEventContext context,
        Guid execution, uint global)
    {
        if (global == 0 || execution == Guid.Empty || source is not { IsCurrent: true, Actor: SimPartyNpc npc } ||
            target is not { IsCurrent: true, Actor: SimEnemy boss } || !npc.Role.IsTank() ||
            !CanApplyPartyDamage(world, npc, boss, 7533, context) ||
            acceptedProvokes.Contains(execution) || acceptedProvokePackets.Contains(global)) return false;
        acceptedProvokes.Add(execution);
        acceptedProvokePackets.Add(global);
        Provoke(boss, npc);
        return true;
    }

    private void Provoke(SimEnemy target, SimCharacter source)
    {
        world.SimEvents.Threat.Provoke(target, source);
        SetHolder(target, source);
    }

    void IPartyEnmityControl.SetEnmityHolder(SimEnemy target, SimCharacter source) => SetHolder(target, source);

    private void SetHolder(SimEnemy target, SimCharacter source)
    {
        if (sequence is FruJointSequence joint) joint.Provoke(target, source);
        else
        {
            tank = source;
            target.SetTarget(source, follow: false);
        }
    }

    public void OnActionResolved(ActionResolved e) { sequence?.OnActionResolved(e); }
    public void OnActionReleased(ActionReleased e)
    {
        sequence?.OnActionReleased(e);
        ObserveResult();
    }
    public void OnDamageApplied(DamageApplied e) { sequence?.OnDamageApplied(e); ObserveResult(); }
    public void OnStatusAdded(StatusAdded e) => sequence?.OnStatusAdded(e);
    public void OnStatusLost(StatusLost e) => sequence?.OnStatusLost(e);
    public void OnTetherEnded(TetherEnded e) => sequence?.OnTetherEnded(e);

    public void Tick(float delta, float elapsed)
    {
        if (world is null) return;
        if (terminal)
        {
            // The original owns its normal death animation, fade and despawn. No retail cue delay is known.
            if (defeatedPandora is { IsActive: false })
            {
                defeatedPandora = null;
                RetireStage();
                world.Map.SetEffectSnapshot(FruZone.Instance.DutyInitData.MapEffectSnapshot.ToArray(), zoneIn: false);
                world.Map.SetWeather(WeatherId.Victory, 0.8f);
                DutyVictory.Present(world, FruZone.Instance.TerritoryId, CombatPhase != EdenPhase.Clear);
            }
            return;
        }
        if (PartyPreparation && selectedAi != null && CountdownTarget is { IsActive: true } stagedBoss &&
            StartingPhase is EdenPhase.Fatebreaker or EdenPhase.Usurper or EdenPhase.Both or EdenPhase.Pandora)
            FruPositioning.StageOpening(world, stagedBoss, StartingPhase);
        if (!gaugeStarted && !PartyPreparation) StartGauge();
        if (gaugeStarted) world.Party.LimitBreak.AdvanceReferencePassive(world.Events.Elapsed, !changing && !PartyPreparation);
        if (!world.Party.ActiveMembers().Any()) { rules.Wipe(0); Finish(); return; }
        if (CombatAutoStop.Enabled && !PartyPreparation && !changing && DamageTargets is [var boss])
        {
            if (sequence is FruFatebreakerSequence or FruPandoraSequence)
            {
                var (at, action) = sequence is FruPandoraSequence
                    ? (FruPandoraSequence.EnrageCastAt, 40328u) : (FruFatebreakerSequence.EnrageCastAt, 40128u);
                var duration = Natives.Data.Action(action)?.CastSeconds ?? 0;
                world.Party.AutoStop.Update(world, boss, entered + at + duration - world.Events.Elapsed);
            }
            else if (sequence is FruOracleSequence && boss.BNpcBaseId == (uint)EdenActor.Oracle &&
                    FruEncounterRules.PassesMemorysEnd(boss.Health) ||
                sequence is FruUsurperSequence && boss.BNpcBaseId == (uint)EdenActor.Usurper &&
                    FruEncounterRules.MeetsAbsoluteZeroCheck(boss.Health))
                world.Party.AutoStop.UntilPhaseCheck(world, boss);
            else world.Party.AutoStop.Clear();
        }
        else world.Party.AutoStop.Clear();
        switch (sequence)
        {
            case FruFatebreakerSequence p1: p1.TrackTank(world.Events.Elapsed - entered, Aggro()); break;
            case FruUsurperSequence p2: p2.Tick(delta); break;
            case FruIceSequence ice: ice.Tick(); break;
            case FruOracleSequence p3:
                p3.AfterDamageDispatch();
                ObserveResult();
                break;
            case FruJointSequence p4: p4.Tick(delta); break;
            case FruPandoraSequence p5: p5.Tick(delta, world.Events.Elapsed - entered); break;
        }
    }

    private void ObserveResult()
    {
        if (world is null || rules is null || changing || terminal || rules.Phase == CombatPhase) return;
        changing = true;
        receipts = null;
        if (rules.Phase == EdenPhase.Clear) { Finish(); return; }
        if (rules.Phase == EdenPhase.Wipe)
        {
            // Keep the successful ActionEffect's impact alive before stopping the failed run.
            float delay = rules.FailureAction == 40259 ? 4.3f : 1.4f;
            At(delay, Finish);
            return;
        }
        var next = rules.Phase;
        switch (next)
        {
            case EdenPhase.Usurper when sequence is FruFatebreakerSequence opening:
                opening.Dispose();
                sequence = null;
                world.Map.AddEffect(MapEffect.P2PlatformReveal, MapEffect.P2Platform);
                world.Map.SetWeather(WeatherId.Usurper, 2.5f);
                const float untilUsurper = 4.2f;
                stageActors!.At(untilUsurper - SimEnemy.CorpseFadeDuration, opening.Original.ActorControl.FadeCorpse);
                At(untilUsurper, () => Begin(next));
                break;
            case EdenPhase.Ice:
                // Start its relative clock on the successful raidwide release. Its impact is due before Frost.
                float zeroRelease = world.Events.Elapsed;
                At(.24f, () => Begin(next, world.Events.Elapsed - zeroRelease));
                break;
            case EdenPhase.Oracle when sequence is FruIceSequence ice:
                var speakers = ice.TakeJunctionActors();
                RetireStage();
                BeginOracleTransition(speakers);
                break;
            case EdenPhase.Both when sequence is FruOracleSequence oracle:
                At(oracle.JointEntryAt - world.Events.Elapsed, () => Begin(next));
                break;
            case EdenPhase.Pandora when sequence is FruJointSequence joint:
                NotifyRoomCue("BothFusion");
                joint.StageFusion(() => NotifyRoomCue("PandoraBgm"));
                At(.35f, () => { foreach (var member in world.Party.ActiveMembers()) StartFusionMove(member, DrivesFusionPlayer(member)); });
                At(2.9f, () => { foreach (var member in world.Party.ActiveMembers()) FinishFusionMove(member, DrivesFusionPlayer(member)); });
                At(FruJointSequence.PandoraCombatAt, () => Begin(next));
                break;
        }
    }

    private static readonly Vector3 FusionDestination = new(0, 0, 14);

    internal bool DrivesFusionPlayer(SimCharacter member) => member is SimPlayer &&
        Plugin.Game is { Mode: SessionMode.Local, PartyCombat: FruPartyCombat { RequestPlayerInput: not null } } game &&
        game.World == world && DebugBotControl.Enabled && world.Party.IsBotDriven(member);

    internal static void StartFusionMove(SimCharacter member, bool automaticPlayer)
    {
        // Fusion has no ActionEffect to move the client. Attract clears navigation and holds
        // player input, while NPCs already simulate the pull themselves.
        member.ApplyAttract(FusionDestination, 10f);
        if (!automaticPlayer) return;
        var delta = FusionDestination - member.Position;
        float distance = new Vector2(delta.X, delta.Z).Length();
        if (distance > .2f) member.Push(MathF.Atan2(delta.X, delta.Z), distance, MathF.Min(distance / 10f, 2.4f));
    }

    internal static void FinishFusionMove(SimCharacter member, bool automaticPlayer)
    {
        if (automaticPlayer && Vector3.DistanceSquared(member.Position, FusionDestination) <= .2f * .2f) return;
        member.SetPosition(FusionDestination);
    }

    internal static void NotifyRoomCue(string cuePhase)
    {
        if (Plugin.Multiplayer is { InSession: true, IsHost: true } mp)
        {
            mp.Session.RoomPhase = cuePhase;
            mp.BroadcastLobbyState();
        }
    }

    private void BeginOracleTransition((SimEnemy Gaia, SimEnemy Usurper)? speakers)
    {
        junctionAt = world.Events.Elapsed + 13.34f;
        stageActors = new(world);
        var helper = stageActors.Helper(new(Vector3.Zero, 0), BNpcNameId.Usurper);
        if (!Plugin.Config.SuppressBgm) world.FadeOutBgm(2.0f);
        NotifyRoomCue("IceJunction");
        if (speakers is { } carried)
        {
            stageActors.Adopt(carried.Gaia);
            stageActors.Adopt(carried.Usurper);
        }
        var gaia = speakers?.Gaia ?? FruIceSequence.SpawnGaia(stageActors);
        var usurper = speakers?.Usurper ?? FruIceSequence.SpawnUsurper(stageActors);
        var actors = stageActors;
        var arrival = arrivingOracle = actors.Entrance(BossConfig(EdenActor.Oracle, BNpcNameId.Oracle,
            LayoutId.OracleP3, Appearance.Oracle, false));
        void Talk(SimEnemy actor, uint name, uint line) => FruZone.BattleTalk(world, line, name, actor);
        At(.5f, () => { Talk(gaia, GaiaBattleTalk, 23); gaia.MovePreciselyTo(new Vector3(0, 0, 4), 2); });
        At(9.3f, () => { usurper.Face(gaia); Talk(usurper, BNpcNameId.Usurper, 24); });
        // The first effect of d1041/hide/002 is at frame 110. The paired d1049/show/003
        // reveals at frames 330–360 and stays on the same entity through the P3 opener.
        const float jointAt = 13.34f - 110f / 30f;
        At(jointAt, () => actors.PlayTracks(1.3f, (gaia, TimelineId.GaiaJunctionHide), (arrival, TimelineId.OracleJunctionShow)));
        At(13.3f, () => Talk(gaia, GaiaBattleTalk, 25));
        At(13.34f, () =>
        {
            helper.Cast(new EnemyAction(40226) { Effects = [EnemyActionEffects.Damage()] });
            usurper.PlayActionTimeline(TimelineId.UsurperHide);
            FruZone.PlayMusic(world, BgmId.Oracle);
            NotifyRoomCue("Oracle");
        });
        At(15.5f, usurper.Despawn);
        At(jointAt + 15.05f, gaia.Despawn);
        At(22.6f, () =>
        {
            world.Map.AddEffect(MapEffect.P2PlatformHide, MapEffect.P2Platform);
            world.Map.SetWeather(WeatherId.VoidBlackout, .75f);
        });
        At(24.4f, () =>
        {
            world.Map.SetWeather(WeatherId.Oracle, 1.8f);
            world.Map.AddEffect(MapEffect.OracleStageReveal, MapEffect.OracleStage);
            world.Map.AddEffect(MapEffect.OracleFloorReveal, MapEffect.OracleFloor);
        });
        var duration = FruPartyProfile.OracleTransitionMs / 1000f;
        if (PartyPreparation)
        {
            At(duration - 6f, () =>
            {
                world.SetDamageContext(EdenPhase.Oracle.ToString());
                CountdownTarget = arrival;
                FruMechanicActors.Open(arrival, engage: false);
            });
        }
        else At(duration, () => Begin(EdenPhase.Oracle));
    }

    private void At(float delay, Action callback) => transition?.Run(() => world.Events.Add(delay, callback));

    private void StartGauge()
    {
        if (gaugeStarted) return;
        var roster = world.Party.FilledSlots().Select(slot => new LimitBreakPartyMember(
            slot.member is SimPartyNpc bot ? bot.ClassJob : slot.member.Proxy?.ClassJob ?? 0, slot.role)).ToArray();
        // In a direct start, the local client can still be creating the party models.
        if (roster.Length != 8 || roster.Any(member => member.JobId == 0)) return;
        var gauge = world.Party.LimitBreak;
        gauge.ConfigureEncounterPassive(roster, 3, 220, entered);
        // Last original update before each standalone entry, 6MaK/6. A full pull earns and carries its gauge.
        gauge.Set(StartingPhase switch { EdenPhase.Usurper => 1.256f, EdenPhase.Oracle => 3f,
            EdenPhase.Both => .566f, EdenPhase.Pandora => 2.51f, _ => 0f });
        gaugeStarted = true;
    }

    private void Begin(EdenPhase phase, float sinceZeroRelease = 0f)
    {
        var previousOracleZ = phase == EdenPhase.Both && sequence is FruOracleSequence departing ? departing.DepartureZ : null;
        var arrivingUsurper = phase == EdenPhase.Both && sequence is FruOracleSequence former ? former.TakeUsurper() : null;
        var carriedOracle = phase == EdenPhase.Oracle && CountdownTarget == null &&
            arrivingOracle is { IsActive: true, PacketSpawnFailed: false } active ? active : null;
        if (carriedOracle != null) stageActors!.Release(carriedOracle);
        var arrivingPandora = phase == EdenPhase.Pandora && sequence is FruJointSequence joint ? joint.TakePandora() : null;
        var frozenOriginal = phase == EdenPhase.Ice && sequence is FruUsurperSequence p2 ? p2.Original : null;
        if (frozenOriginal != null) stageActors!.Release(frozenOriginal);
        if (CountdownTarget == null) RetireStage();
        acceptedProvokes.Clear();
        acceptedProvokePackets.Clear();
        CombatPhase = phase;
        changing = false;
        if (CountdownTarget == null) world.SetDamageContext(phase.ToString());
        entered = world.Events.Elapsed;
        stageActors ??= new(world);
        StartGauge();
        switch (phase)
        {
            case EdenPhase.Fatebreaker:
                FruZone.PlayMusic(world, BgmId.Fatebreaker);
                // The recorded Scholar pulls with Broil. Subsequent swings follow released Provokes.
                tank = world.Party.Get(PartyRole.ShieldHealer);
                var openingBoss = CountdownTarget ?? Boss(EdenActor.Fatebreaker, 9707);
                openingBoss.HealthFloor = 0;
                openingBoss.ActorControl.SetWeaponDrawn(true);
                openingBoss.ActorControl.SetInCombat(true);
                openingBoss.SetTarget(tank, follow: false);
                numbers!.BindFatebreaker(openingBoss);
                var breaker = new FruFatebreakerSequence(world, openingBoss, rules, Aggro, selectedAi != null);
                sequence = breaker; receipts = breaker.Receipts;
                break;
            case EdenPhase.Usurper:
                if (StartingPhase != EdenPhase.Usurper) world.Map.SetWeather(WeatherId.Usurper, 0f);
                FruZone.PlayMusic(world, BgmId.Usurper);
                var usurperBoss = CountdownTarget ?? Boss(EdenActor.Usurper, BNpcNameId.Usurper, LayoutId.UsurperP2);
                if (CountdownTarget == null && StartingPhase != EdenPhase.Usurper)
                    usurperBoss.WhenSpawned(() => usurperBoss.PlayActionTimeline(TimelineId.UsurperShow));
                var usurper = new FruUsurperSequence(world, usurperBoss, rules, Aggro, selectedAi);
                sequence = usurper; receipts = usurper.Receipts;
                break;
            case EdenPhase.Ice:
                var ice = new FruIceSequence(world, rules, selectedAi != null, sinceZeroRelease, freshUsurper: StartingPhase is EdenPhase.Ice or EdenPhase.Usurper,
                    original: frozenOriginal);
                sequence = ice; receipts = ice.Receipts;
                break;
            case EdenPhase.Oracle:
                if (CountdownTarget == null && carriedOracle == null) ApplyArena(FruZone.P3);
                if (StartingPhase == EdenPhase.Oracle && arrivingOracle == null) FruZone.PlayMusic(world, BgmId.Oracle);
                var oracleBoss = carriedOracle ?? CountdownTarget ?? Boss(EdenActor.Oracle, BNpcNameId.Oracle, LayoutId.OracleP3, Appearance.Oracle);
                if (carriedOracle != null)
                {
                    stageActors.Adopt(carriedOracle);
                    FruMechanicActors.Open(carriedOracle, engage: true);
                    carriedOracle.SetTarget(Aggro(), follow: false);
                }
                else if (CountdownTarget == null) stageActors.PlayTracks(.7f, (oracleBoss, TimelineId.OracleShow));
                arrivingOracle = null;
                stageActors.At(.1f, () => FruZone.BattleTalk(world, 26, BNpcNameId.Oracle, oracleBoss));
                stageActors.At(6.1f, () => FruZone.BattleTalk(world, 27, BNpcNameId.Oracle, oracleBoss));
                var oracle = new FruOracleSequence(world, oracleBoss, rules, Aggro, selectedAi);
                sequence = oracle; receipts = oracle.Receipts;
                break;
            case EdenPhase.Both:
                if (StartingPhase != EdenPhase.Both)
                {
                    ApplyArena(FruZone.P4);
                    world.Map.AddEffect(MapEffect.FragmentReveal, MapEffect.FragmentOfFate);
                }
                FruZone.PlayMusic(world, BgmId.OracleAndUsurper);
                if (CountdownTarget != null) stageActors.Release(CountdownTarget);
                if (arrivingUsurper != null) FruMechanicActors.Open(arrivingUsurper, engage: true);
                var both = new FruJointSequence(world, rules, selectedAi, arrivingUsurper ?? CountdownTarget, previousOracleZ);
                sequence = both; receipts = both.Receipts;
                break;
            case EdenPhase.Pandora:
                if (arrivingPandora == null && StartingPhase != EdenPhase.Pandora) ApplyArena(FruZone.P5);
                if (arrivingPandora == null && !Plugin.Config.SuppressBgm) world.PlayPhaseBgm(BgmId.Pandora, FruJointSequence.PandoraBgmOffset);
                tank = null;
                var finalBoss = arrivingPandora ?? CountdownTarget ?? Boss(EdenActor.Pandora, BNpcNameId.Pandora, LayoutId.PandoraP5);
                if (arrivingPandora != null)
                {
                    stageActors.Adopt(finalBoss);
                    FruMechanicActors.Open(finalBoss, engage: true);
                    finalBoss.SetTarget(Aggro(), follow: false);
                }
                var pandora = new FruPandoraSequence(world, finalBoss, rules, selectedAi, () => tank);
                sequence = pandora; receipts = pandora.Receipts;
                if (selectedAi.HasValue)
                {
                    if (StartingPhase == EdenPhase.Pandora) stageActors.At(.22f, () => new FruPositioning(world).EngagePandora());
                    else new FruPositioning(world).EngagePandora();
                }
                break;
        }
        PhaseEntered?.Invoke(phase);
    }

    private static EnemySpawnConfig BossConfig(EdenActor actor, uint name, uint layout, NpcAppearance? appearance, bool engaged) =>
        new((uint)actor, NameId: name, Level: 100, Targetable: true, Engaged: engaged, LayoutId: layout, Appearance: appearance,
            MaxHealth: FruEncounterRules.Maximum(actor), Placement: new(Vector3.Zero, 0));

    private SimEnemy Boss(EdenActor actor, uint name, uint layout = 0, NpcAppearance? appearance = null, bool engaged = true)
    {
        var boss = stageActors!.Spawn(BossConfig(actor, name, layout, appearance, engaged));
        if (engaged) boss.SetTarget(Aggro(), follow: false);
        return boss;
    }

    private void ApplyArena(IPhase phase)
    {
        if (phase.Weather is { } weather) world.Map.SetWeather(weather, 0f);
        // Replace the previous arena layers just as a direct mechanic entry does.
        var states = FruZone.Instance.DutyInitData.MapEffectSnapshot.ToArray();
        foreach (var (slot, state) in phase.ArenaMapEffectOverrides) states[slot] = state;
        world.Map.SetEffectSnapshot(states, zoneIn: false);
    }

    private void Finish()
    {
        if (terminal) return;
        terminal = true;
        PartyPreparation = false;
        CombatPhase = rules.Phase == EdenPhase.Clear && StartingPhase != EdenPhase.Fatebreaker
            ? EdenPhase.StagePracticeComplete : rules.Phase;
        transition?.Dispose();
        if (sequence is FruPandoraSequence { DefeatedBoss: { } original } && rules.Phase == EdenPhase.Clear)
        {
            defeatedPandora = original;
            transition = world.Events.CreateScope();
            At(SimEnemy.DefaultCorpseFadeDelay, () =>
            {
                if (ReferenceEquals(defeatedPandora, original) && original.IsActive && !Plugin.Config.SuppressBgm)
                    world.FadeOutBgm(SimEnemy.CorpseFadeDuration);
            });
            receipts = null;
            world.SetDamageContext(CombatPhase.ToString(), EdenPhase.Pandora.ToString());
            world.SimEvents.Meter.Finish();
            return;
        }
        RetireStage();
        world.SetDamageContext(CombatPhase.ToString());
        if (CombatPhase == EdenPhase.Wipe) world.Fail(rules.FailureAction == 0 ? "小队全灭。" : $"首领狂暴（{rules.FailureAction}）。", freeze: true);
    }

    private void RetireStage()
    {
        receipts = null;
        (sequence as IDisposable)?.Dispose();
        sequence = null;
        stageActors?.Dispose();
        stageActors = null;
        arrivingOracle = null;
        CountdownTarget = null;
    }

    public void OnRunEnd(SimWorld owner)
    {
        defeatedPandora = null;
        terminal = false;
        PartyPreparation = false;
        transition?.Dispose();
        RetireStage();
        if (ReferenceEquals(owner.Numbers, numbers)) owner.Numbers = previousNumbers;
    }
}
