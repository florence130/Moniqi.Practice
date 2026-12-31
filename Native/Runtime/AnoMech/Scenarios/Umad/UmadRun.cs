using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Umad.P1Full;
using AnoMech.Scenarios.Umad.P2Full;
using AnoMech.Scenarios.Umad.P3Full;
using AnoMech.Scenarios.Umad.P4Full;
using AnoMech.Scenarios.Umad.P5Full;
using static AnoMech.Scenarios.Umad.UmadConstants;

namespace AnoMech.Scenarios.Umad;

internal interface IUmadStage : IWorldEventListener
{
    IReadOnlyList<SimEnemy> Bosses { get; }
    void Start(SimWorld world, EnemyCastHelpers casters);
    void Tick(float delta, float elapsed);
    void PlanDefense(UmadDefenseAi plan) { }
    void Retire() { }
}

internal interface IUmadTankTarget
{
    PartyRole Lead { get; }
    void SetLead(PartyRole role);
}

// One pull owns the job clocks, damage meter, party and gauge. A phase only owns its mechanics.
internal sealed class UmadRun(int startingStage = 1) : IRoomCombatScenario, ILiveCombatEncounter100, IPartyEnmityControl, IPartyActionListener
{
    private sealed class Movement : IScenarioAi { public string Name => "国服野队 · 阪鈴"; }
    private static readonly IPhase[] Phases = [UmadZone.P1, UmadZone.P2, UmadZone.P3, UmadZone.P4, UmadZone.P5];
    internal const float TwinsIntro = 219.58f - UmadP3FullScenario.PreTargetableDurationSec;
    internal const float TwinsEnrage = 307.95f;
    internal const CombatJobSync Equipment = CombatJobSync.Level100Raid790V1;
    CombatJobSync ICombatEncounter100.GearContract => Equipment;
    internal int StartingStage { get; } = startingStage is >= 1 and <= 5 ? startingStage : throw new ArgumentOutOfRangeException(nameof(startingStage));
    internal int Stage { get; private set; } = startingStage;
    internal string CurrentPhaseName => Phases[Stage - 1].Name;
    internal bool Cleared { get; private set; }
    public string Name => "绝妖星乱舞";
    public byte RequiredLevel => 100;
    public bool AllowsJobOverride => false;
    public bool SupportsMultiplayer => true;
    public bool FreezeOnPartyDeath => false;
    public bool CanComplete => Cleared || failed;
    public IPhase Phase => Phases[StartingStage - 1];
    public float BgmSecondsAtStart => StartingStage switch { 3 => 30.41f, 5 => 20.29f, _ => 0f };
    public IReadOnlyList<IScenarioAi> AiStrats { get; } = [new Movement()];
    public ushort OpeningBgm => 0;
    private IPhase OpeningMusicPhase => StartingStage == 4 ? UmadZone.P3 : Phase;
    void IScenario.PrepareMusic(IBgm music) => music.Prepare(OpeningMusicPhase.Bgm, BgmSecondsAtStart, phase: true);
    public bool IncludesPullCountdown => true;
    public bool PartyPreparation => !started || preparing;
    public bool PartyEngaged => !PartyPreparation && !CanComplete;
    public float? CountdownRemaining => preparing ? pullAt - world.Events.Elapsed : null;
    public SimEnemy? CountdownTarget { get; private set; }
    public bool CanPrecast(SimCharacter source, SimEnemy target, uint action, float castSeconds) =>
        preparing && CanOpen(world, source, target, CountdownTarget, action, castSeconds, pullAt - world.Events.Elapsed);

    internal static bool CanOpen(SimWorld arena, SimCharacter source, SimEnemy target, SimEnemy? opening,
        uint action, float castSeconds, float? remaining) => ReferenceEquals(target, opening) &&
        remaining is > 0 && castSeconds >= remaining && source.IsAlive() && target.IsAlive() &&
        source is ISimPartyMember seat && ReferenceEquals(arena.Party.Get(seat.Role), source) &&
        source.Proxy is { Exists: true } actor && action != 0 &&
        action == CombatCountdown.Level100(actor.ClassJob, actor.Level);
    public IReadOnlyList<SimEnemy> DamageTargets { get; private set; } = [];
    private SimWorld world = null!;
    private EventScheduler.Scope? scope;
    private EnemyCastHelpers helpers = null!;
    private IUmadStage? phase;
    private IDutyNumbers? previousNumbers;
    private UmadNumbers? numbers;
    private readonly UmadDefenseAi defenses = new();
    public PartyDefenseWindow DefenseWindow => PartyEngaged && !finishingTwins && !twinsEnraging
        ? defenses.Current(world.Events.Elapsed) : default;
    private float phaseStart, pullAt;
    private bool preparing;
    private byte music;
    private float musicAt;
    private (Guid Pull, DamageEventContext Context, RoomLiveWindow Window)? mirror;
    private bool started, failed, gaugeStarted, puzzleSolved, finishingTwins, twinsEnraging;

    internal RoomLiveWindow RoomWindow(Func<uint, long> generation)
    {
        RoomBossRef Boss(int i)
        {
            var actor = preparing && i == 0 ? CountdownTarget : DamageTargets.Count > i ? DamageTargets[i] : null;
            return actor is { IsActive: true, PacketSpawnPending: false, PacketSpawnFailed: false }
                ? new(actor.EntityId, generation(actor.EntityId)) : default;
        }
        var tank = TankLimitBreak;
        return new(Boss(0), Boss(1), music, musicAt, Cleared, (phase as UmadP3FullScenario)?.NextAccretionHeal ?? 0,
            preparing, tank?.Role ?? default, tank?.At ?? 0, DefenseWindow);
    }

    internal void FollowWindow(SimWorld arena, Guid pull, RoomLiveWindow window)
    {
        var stage = Array.FindIndex(Phases, p => p.Name == arena.DamageContext.Phase) + 1;
        if (started || stage < StartingStage || !window.Defense.Valid || !float.IsFinite(window.MusicAt) || !float.IsFinite(window.NextHealing) ||
            !float.IsFinite(window.TankAt) || window.TankAt < 0 || window.TankAt > 0 && (stage != 3 || !window.TankSeat.IsTank()) ||
            window.Music is not (0 or 1 or 2 or 3 or 5) || window.Cleared && (stage != 5 || window.Music != 5) ||
            window.Preparing != (window.Music == 0) || window.Preparing && stage != StartingStage) return;
        var previous = mirror?.Pull == pull ? mirror.Value.Window.Music : (byte)0;
        if (previous != 0 && (window.Music == 0 || stage < Stage || Cleared && !window.Cleared)) return;
        mirror = (pull, arena.DamageContext, window);
        Stage = stage;
        if (window.Cleared && !Cleared) arena.SimEvents.Meter.Finish();
        Cleared = window.Cleared;
        if (arena.Victory != null || window.Music == 0 || window.Music == previous || Plugin.Config.SuppressBgm) return;
        ResumeMusic(arena);
    }

    internal void ResumeMusic(SimWorld arena)
    {
        var frame = Mirror(arena);
        var index = frame?.Music ?? music;
        if (index == 0 || index > Phases.Length || arena.Victory != null) return;
        arena.PlayPhaseBgm(Phases[index - 1].Bgm,
            Math.Clamp(arena.Events.Elapsed - (frame?.MusicAt ?? musicAt), 0f, 1800f));
    }

    internal RoomLiveWindow? Mirror(SimWorld arena) => mirror is { } active &&
        active.Pull == Plugin.Multiplayer?.Session.PullId && active.Context == arena.DamageContext ? active.Window : null;

    public (PartyRole Role, float At)? TankLimitBreak => phase is UmadP3FullScenario twins && !finishingTwins && !twinsEnraging
        ? (twins.TankLbRole, phaseStart + UmadP3FullScenario.TankLbOffset) : null;
    public uint Raidwide(uint cast) => UmadNumbers.Raidwide(cast);
    SimCharacter? IPartyEnmitySource.EnmityHolder(SimEnemy enemy) =>
        PartyEngaged && phase is IUmadTankTarget tank && DamageTargets.Contains(enemy)
            ? world.Party.Get(tank.Lead) : null;

    bool IPartyEnmityControl.CanTakeLead(SimEnemy enemy, SimCharacter member, ThreatChange change) =>
        member is ISimPartyMember seat && seat.Role.IsTank() &&
        (change == ThreatChange.Shirk || !world.Party.IsBotDriven(member));

    void IPartyEnmityControl.SetEnmityHolder(SimEnemy enemy, SimCharacter member)
    {
        if (phase is IUmadTankTarget tank && DamageTargets.Contains(enemy) &&
            member is ISimPartyMember seat && seat.Role.IsTank() && member.IsAlive())
            tank.SetLead(seat.Role);
    }

    public void OnPlayerAction(PlayerAction action)
    {
        if (started && world.Party.Player is { } local) OnMemberAction(local, action);
    }

    public void OnMemberAction(SimCharacter actor, PlayerAction action)
    {
        if (action is not { Step: PlayerActionStep.Resolved, ActionId: 7533 } || !PartyEngaged ||
            phase is not IUmadTankTarget tank || actor is not ISimPartyMember seat || !seat.Role.IsTank() ||
            !ReferenceEquals(world.Party.Get(seat.Role), actor) || !actor.IsAlive() ||
            DamageTargets.FirstOrDefault(e => e.GameObjectId.Id == action.TargetId && e.IsAlive() && e.Targetable) is not { } boss)
            return;
        world.SimEvents.Threat.Provoke(boss, actor);
        tank.SetLead(seat.Role);
    }
    public bool NeedsFullHealth => Stage == 3 && UmadNumbers.WhiteHolePending(DamageTargets);
    public bool HoldInput(SimCharacter actor) => UmadNumbers.HoldInput(actor);
    public int ReceivedHealingPercent(SimCharacter target) => UmadNumbers.HealingPercent(target);
    public (bool Ordered, SimCharacter? Target) RecoveryOrder =>
        UmadNumbers.RecoveryOrder(world, Stage, (phase as UmadP3FullScenario)?.NextAccretionHeal ?? 0);
    public bool RouteReserved(SimCharacter actor) => Stage switch
    {
        1 => world.Events.Elapsed - phaseStart >= 6f,
        2 => world.Events.Elapsed - phaseStart >= 6f,
        3 => world.Events.Elapsed - phaseStart >= UmadP3FullScenario.PreTargetableDurationSec + 4f,
        4 => world.Events.Elapsed - phaseStart >= 5f,
        5 => world.Events.Elapsed - phaseStart >= (Stage == StartingStage ? 0 : UmadP5FullScenario.PreTargetableDurationSec) + 6f,
        _ => true
    };

    public IReadOnlyList<EnemySpawnConfig> OpeningEnemies(SimWorld arena) =>
        StartingStage == 3 ? [] : [BossConfig(StartingStage)];

    internal static EnemySpawnConfig BossConfig(int stage, bool hidden = false)
    {
        var (id, layout, hp) = stage switch
        {
            1 => (BNpcBaseId.KefkaP3, BNpcLayoutId.KefkaP3, UmadNumbers.P1Health),
            2 => (BNpcBaseId.GodKefka, BNpcLayoutId.GodKefka, UmadNumbers.P2Health),
            4 => (BNpcBaseId.Kefka, BNpcLayoutId.KefkaP4, UmadNumbers.P4Health),
            5 => (BNpcBaseId.KefkaP5, BNpcLayoutId.KefkaP5, UmadNumbers.P5Health),
            _ => throw new ArgumentOutOfRangeException(nameof(stage))
        };
        return new(id, BNpcNameId.Kefka, Level: 100, Targetable: !hidden,
            Visibility: hidden ? SpawnVisibility.HiddenUntilShown : SpawnVisibility.Visible,
            Placement: new Placement(Vector3.Zero, -MathF.PI), LayoutId: layout, MaxHealth: hp);
    }

    public bool CanApplyPartyDamage(SimWorld arena, SimCharacter source, SimEnemy target, uint actionId, DamageEventContext context) =>
        PartyEngaged && ReferenceEquals(world, arena) && arena.DamageContext == context &&
        DamageTargets.Contains(target) && CanHit(arena, source, target);

    internal static bool CanHit(SimWorld arena, SimCharacter source, SimEnemy target)
    {
        if (!CombatAttackTarget.Available(target)) return false;
        if (source is SimEnemy { SpawnConfig.PetOwnership: { } pet })
            source = arena.Party.AllMembers().FirstOrDefault(m => m.EntityId == pet.OwnerEntityId) ?? source;
        if (source is not ISimPartyMember seat || !ReferenceEquals(arena.Party.Get(seat.Role), source)) return false;
        return (!target.HasStatus(StatusId.EpicVillain) || source.HasStatus(StatusId.EpicHero)) &&
               (!target.HasStatus(StatusId.FatedVillain) || source.HasStatus(StatusId.FatedHero));
    }

    // Generic LoadType 0 timelines are shared by both clients. Model-relative show/hide
    // rows belong to the actor's skeleton and must never be registered as global keys.
    public void RunInstanceEvents(SimWorld arena)
    {
        if (!started)
        {
            mirror = null;
            Stage = StartingStage;
            Cleared = failed = false;
        }
        if (StartingStage <= 4)
            Natives.TimelinePreload.Preload([
                (6090, "mon_sp/gimmick/z3oa_boss_gimmick03"),
                (7530, "mon_sp/gimmick/n4g1_boss_gimmick06"),
                (5823, "mon_sp/gimmick/e3d3_boss_gimmick01")], "Umad.ThunderFire");
        arena.Events.Add(.25f, () => Natives.TimelinePreload.Preload([
            (10690, "mon_sp/gimmick/z5r2_boss2_gimmick02"),
            (10692, "mon_sp/gimmick/z5r2_boss2_gimmick04"),
            (1378, "mon_sp/gimmick/monster_hanyou_hitclip_nomi_saisoku")], "Umad.Flood"));
    }

    public void Run(SimWorld owner, int? selectedAi)
    {
        world = owner;
        started = true;
        Stage = StartingStage;
        music = 0;
        musicAt = 0;
        CountdownTarget = null;
        DamageTargets = [];
        mirror = null;
        Cleared = failed = gaugeStarted = finishingTwins = twinsEnraging = false;
        puzzleSolved = true;
        previousNumbers = world.Numbers;
        world.Numbers = numbers = new UmadNumbers(world);
        world.EnemyDamageConfirmed += RecordTankHits;
        helpers = new EnemyCastHelpers(world, BNpcBaseId.KefkaHelper, 37);
        world.SetDamageContext(Phase.Name);
        preparing = PullCountdown.PlayerInitiated(world);
        if (!preparing) { StartEncounter(); return; }
        if (StartingStage != 3) CountdownTarget = world.StagedEnemy(BossConfig(StartingStage).BNpcBaseId);
        var preparation = world.Events.CreateScope();
        scope = preparation;
        void Schedule(float delay, Action cue) => preparation.Run(() => world.Events.Add(delay, cue));
        pullAt = PullCountdown.Start(world, Schedule);
        void Pull()
        {
            if (!preparing || preparation.IsCancelled) return;
            preparing = false;
            PullCountdown.Pulled(world);
            StartEncounter();
            world.Announce("战斗开始！");
        }
        PullCountdown.OnAttack(world, Pull);
        Schedule(pullAt - world.Events.Elapsed, Pull);
    }

    private void StartEncounter()
    {
        CountdownTarget = null;
        StartGauge();
        Begin(StartingStage);
        Music(OpeningMusicPhase, BgmSecondsAtStart);
    }

    private void StartGauge()
    {
        if (gaugeStarted) return;
        var seats = world.Party.FilledSlots().Select(s => new LimitBreakPartyMember(s.member is SimPartyNpc bot
            ? bot.ClassJob : s.member.Proxy?.ClassJob ?? 0, s.role)).ToArray();
        if (seats.Length != 8 || seats.Any(s => s.JobId == 0)) return;
        var gauge = world.Party.LimitBreak;
        // Seed a selected checkpoint once. No refill when the continuous run changes stage.
        // P2 includes the gauge earned by the 209.38s of P1, before the P3 tank LB check.
        gauge.Set(StartingStage switch { 2 => 69 * 220 / 10000f, 3 or 4 => 3f, _ => 0f });
        gauge.ConfigureEncounterPassive(seats, 3, 220, world.Events.Elapsed);
        gaugeStarted = true;
    }

    private void Begin(int next)
    {
        RetireStage();
        Stage = next;
        finishingTwins = twinsEnraging = false;
        var arena = Phases[next - 1];
        var chained = next != StartingStage;
        phaseStart = world.Events.Elapsed;
        if (chained) world.SetDamageContext(arena.Name);
        scope = world.Events.CreateScope();
        scope.OwnMechanicObjects();
        phase = next switch
        {
            1 => new UmadP1FullScenario(), 2 => new UmadP2FullScenario(),
            3 => new UmadP3FullScenario(), 4 => new UmadP4FullScenario(),
            5 => new UmadP5FullScenario(chained), _ => throw new ArgumentOutOfRangeException(nameof(next))
        };
        scope.Run(() =>
        {
            if (chained && next != 4)
            {
                if (next == 5)
                {
                    At(9.70f, () => Music(arena));
                    At(22.95f, () => ApplyArena(arena));
                }
                else
                {
                    ApplyArena(arena);
                    arena.Run(world);
                    if (next == 2) Music(arena);
                }
            }
            phase.Start(world, helpers);
            defenses.Reset(phaseStart);
            phase.PlanDefense(defenses);
            DamageTargets = phase.Bosses;
            if (DamageTargets.Count != (next == 3 ? 2 : 1))
            {
                Fail($"绝妖星 P{next} 首领未能入场，请重试。");
                return;
            }
            switch (next)
            {
                case 1:
                    At(198.68f, () =>
                    {
                        puzzleSolved = ((UmadP1FullScenario)phase).PuzzleSolved;
                        CheckThreshold(15);
                    });
                    At(209.38f, () => Begin(2));
                    break;
                case 2:
                    At(172.80f, () =>
                    {
                        if (DamageTargets[0].Health != 1) Fail("绝妖星 P2 狂暴，未能将凯夫卡打至 1 HP。");
                        else if (!puzzleSolved) Fail("绝妖星 P1 三次神像的解谜未完成，无法进入双神阶段。");
                    });
                    At(TwinsIntro - 30.41f, () => Music(UmadZone.P3));
                    At(TwinsIntro, () => Begin(3));
                    break;
                case 3:
                    At(UmadP3FullScenario.PreTargetableDurationSec + TwinsEnrage, StartTwinsEnrage);
                    break;
                case 4:
                    At(132.57f, () => CheckThreshold(25));
                    At(133.57f, () => Begin(5));
                    break;
                case 5:
                    At(FinalEnrage, () =>
                    {
                        if (!DamageTargets[0].Dead) Fail("绝妖星 P5 狂暴，未能在最终读条结束前击败凯夫卡。");
                    });
                    break;
            }
        });
    }

    private static bool Below(SimEnemy boss, uint percent) =>
        boss.MaxHealth != 0 && boss.Health * 100UL < boss.MaxHealth * (ulong)percent;

    private void UpdateOffenseWindow()
    {
        var stop = world.Party.AutoStop;
        if (!CombatAutoStop.Enabled || DamageTargets is not [var boss]) { stop.Clear(); return; }
        if (Stage == 1 && Below(boss, 15) || Stage == 2 && boss.Health == 1 || Stage == 4 && Below(boss, 25))
            stop.UntilPhaseCheck(world, boss);
        else if (Stage == 5)
            stop.Update(world, boss, phaseStart + FinalEnrage - world.Events.Elapsed);
        else stop.Clear();
    }

    private float FinalEnrage => (StartingStage == 5 ? 0f : UmadP5FullScenario.PreTargetableDurationSec) + 219.96f;

    private void CheckThreshold(uint percent)
    {
        var boss = DamageTargets[0];
        boss.SetTargetable(false);
        if (!Below(boss, percent))
            Fail($"绝妖星 P{Stage} 狂暴，凯夫卡的剩余体力需要低于 {percent}%。");
    }

    private void ApplyArena(IPhase arena)
    {
        if (arena.Weather is { } weather) world.Map.SetWeather(weather, 0f);
        world.Map.SetEffectSnapshot(InstanceSession.ArenaMapEffects(arena), zoneIn: false);
    }

    private void Music(IPhase arena, float secondsIn = 0f)
    {
        music = (byte)(Array.IndexOf(Phases, arena) + 1);
        musicAt = world.Events.Elapsed - secondsIn;
        if (!Plugin.Config.SuppressBgm) world.PlayPhaseBgm(arena.Bgm, secondsIn);
    }

    private void At(float delay, Action callback) => scope?.Run(() => world.Events.Add(delay, callback));

    private void StartTwinsEnrage()
    {
        if (twinsEnraging || finishingTwins || phase is not UmadP3FullScenario twins) return;
        twinsEnraging = true;
        twins.StripDecisiveBattle();
        foreach (var enemy in DamageTargets)
        {
            if (!enemy.IsAlive()) continue;
            bool chaos = enemy.BNpcBaseId == BNpcBaseId.ChaosP3;
            enemy.Cast(chaos ? ActionId.BowelsOfAgony : ActionId.ExdeathEnrageMeteor);
            At(chaos ? 5f : 10f, () =>
            {
                if (enemy.IsAlive()) Fail("绝妖星 P3 双神狂暴。");
            });
        }
    }

    public void Tick(float delta, float elapsed)
    {
        if (!started || CanComplete) return;
        helpers.PrepareFrame();
        if (!PartyEngaged || phase == null) return;
        StartGauge();
        if (gaugeStarted) world.Party.LimitBreak.AdvanceReferencePassive(world.Events.Elapsed, true);
        if (finishingTwins) return;
        UpdateOffenseWindow();
        scope?.Run(() => phase.Tick(delta, world.Events.Elapsed - phaseStart));
        if (Stage == 3 && !finishingTwins && DamageTargets.Count == 2 && (DamageTargets[0].Dead || DamageTargets[1].Dead))
        {
            if (!DamageTargets[0].Dead || !DamageTargets[1].Dead) scope?.Run(StartTwinsEnrage);
            else
            {
                finishingTwins = true;
                scope?.CancelPending();
                helpers.Reset();
                StopStageMovement();
                var twins = (UmadP3FullScenario)phase;
                twins.Retire();
                twins.Depart();
                At(4.46f, () => Begin(4));
            }
        }
        else if (Stage == 5 && DamageTargets is [{ Dead: true }])
        {
            Cleared = true;
            world.SimEvents.Meter.Finish();
            StopStageMovement();
            helpers.Reset();
            var ending = (UmadP5FullScenario)phase;
            scope?.CancelPending();
            At(SimEnemy.DefaultCorpseFadeDelay + SimEnemy.CorpseFadeDuration, () =>
            {
                ending.RestoreArena();
                RetireStage();
                DutyVictory.Present(world, UmadZone.Instance.TerritoryId, StartingStage != 1);
            });
        }
    }

    public void OnActionResolved(ActionResolved action)
    {
        if (PartyEngaged && !finishingTwins) scope?.Run(() => phase?.OnActionResolved(action));
    }
    public void OnDamageApplied(DamageApplied damage)
    {
        if (PartyEngaged && damage.Context == world.DamageContext && damage.Target.Actor is ISimPartyMember)
            phase?.OnDamageApplied(damage);
    }

    private void RecordTankHits(IReadOnlyList<EnemyDamageConfirmation> hits)
    {
        foreach (var hit in hits)
        {
            if (hit.Context != world.DamageContext || hit.Target.Actor is not ISimPartyMember seat ||
                !seat.Role.IsTank() || hit.ActionId is not (ActionId.ViciousDestruction1 or ActionId.ViciousDestruction2 or
                ActionId.Overdrive or ActionId.UltimateEmbrace or ActionId.WingsOfDestructionDoubleHit or
                ActionId.ThunderIII_Resolve or ActionId.MagicStrikeTank or ActionId.OrchestraFlare or
                ActionId.ChaoticFlare or ActionId.FlareSpread or ActionId.ChaoticHoly)) continue;
            DiagnosticLog.Info($"[Umad] P{Stage} {seat.Role} action={hit.ActionId} kind={hit.Kind} " +
                $"beforeMit={hit.BeforeMitigation?.ToString() ?? "n/a"} absorbed={hit.ShieldAbsorbed?.ToString() ?? "n/a"} " +
                $"hp={hit.HealthBefore}->{hit.HealthAfter}/{hit.MaxHealth} protected={hit.Protected}");
        }
    }
    public void OnStatusLost(StatusLost lost)
    {
        if (PartyEngaged && !finishingTwins) scope?.Run(() => phase?.OnStatusLost(lost));
    }

    private void Fail(string reason)
    {
        if (CanComplete) return;
        failed = true;
        scope?.CancelPending();
        world.Fail(reason, freeze: true);
    }

    private void StopStageMovement()
    {
        foreach (var member in world.Party.AllMembers())
        {
            member.PlannedDepartureAt = null;
            if (world.Party.IsBotDriven(member)) member.StopMoving();
        }
    }

    private void RetireStage()
    {
        scope?.Dispose();
        world.Party.AutoStop.Clear();
        if (phase != null)
        {
            if (phase is not UmadP3FullScenario || !finishingTwins) phase.Retire();
            StopStageMovement();
        }
        helpers?.Reset();
        scope = null;
        phase = null;
        DamageTargets = [];
        world.Obstacles.Clear();
    }

    public void OnRunEnd(SimWorld owner)
    {
        mirror = null;
        if (!started || !ReferenceEquals(world, owner)) return;
        owner.EnemyDamageConfirmed -= RecordTankHits;
        started = preparing = false;
        CountdownTarget = null;
        RetireStage();
        helpers?.Dispose();
        if (ReferenceEquals(owner.Numbers, numbers)) owner.Numbers = previousNumbers;
        previousNumbers = numbers = null;
    }
}
