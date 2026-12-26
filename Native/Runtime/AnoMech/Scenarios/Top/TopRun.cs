using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top.P1;
using AnoMech.Scenarios.Top.P2PartySynergy;
using AnoMech.Scenarios.Top.P3;
using AnoMech.Scenarios.Top.P4;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P5Delta;
using AnoMech.Scenarios.Top.P5Omega;
using AnoMech.Scenarios.Top.P5Sigma;
using AnoMech.Scenarios.Top.P6;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top;

internal enum TopCheckpoint { Opening, Intermission, HelloWorld, Monitors, P4, P5, P6, P5Delta, P5Sigma, P5Omega }

internal partial class TopRun(uint? openingHealth = null, TopRoute? route = null, bool startAtPantokrator = false,
    bool startAtTwins = false, TopCheckpoint checkpoint = TopCheckpoint.Opening) : IScenario, ICombatEncounter90, IPartyEnmitySource
{
    internal void FollowRoomPhase(string phase)
    {
        Phase = phase switch
        {
            "P1" => TopZone.P1, "P2" => TopZone.P2, "P3" => TopZone.P3,
            "P4" => TopZone.P4, "P5" => TopZone.P5, "P6" => TopZone.P6, _ => Phase
        };
    }
    internal const uint BeetleHealth = 8_557_964;
    // One observed HP update at 31499 cast start. Only the direct opening uses it.
    internal const uint PantokratorHealth = 3_811_246;
    internal const uint FinalHealth = 11_125_976;
    internal const uint MonitorHealth = 1_876_083;
    internal const uint P4Health = 4_895_429;
    internal TopRoute? Route => route;
    internal TopCheckpoint Checkpoint => checkpoint;
    internal TopP5Practice? P5Practice { get; } = TopP5Practice.For(checkpoint);
    internal TopP5Strategy P5Strategy { get; private set; }

    internal void PrepareP5Strategy(TopP5Strategy strategy)
    {
        if (currentWorld != null) throw new InvalidOperationException("开战后不能更改 P5 打法。");
        P5Strategy = strategy;
    }
    internal bool StartsAtPantokrator => startAtPantokrator;
    internal bool StartsAtTwins => startAtTwins;
    internal bool InTwins => Twins != null;
    public string Name => P5Practice is { } practice ? practice.Name :
        checkpoint == TopCheckpoint.P6 ? "P6 · 宇宙记忆至代码：＊能＊" :
        checkpoint == TopCheckpoint.P5 ? "P5 · 三次代码至盲信" :
        checkpoint == TopCheckpoint.P4 ? "P4 · 八方向波动炮" :
        checkpoint == TopCheckpoint.Monitors ? "探测式波动炮 · 固定小电视" :
        checkpoint == TopCheckpoint.HelloWorld ? "你好，世界" :
        checkpoint == TopCheckpoint.Intermission ? "转场 · 狙击式波动炮" :
        startAtTwins ? "防御程序至宇宙记忆" : route == null ? "循环程序" :
        $"{(startAtPantokrator ? "全能之主" : "循环程序至波动炮")} · {AiStrats[0].Name}";
    public IPhase Phase { get; private set; } = checkpoint == TopCheckpoint.P6 ? TopZone.P6 :
        checkpoint == TopCheckpoint.P5 || TopP5Practice.For(checkpoint) != null ? TopZone.P5 :
        checkpoint == TopCheckpoint.P4 ? TopZone.P4 :
        checkpoint == TopCheckpoint.Intermission ? TopZone.Intermission :
        checkpoint != TopCheckpoint.Opening ? TopZone.P3 :
        startAtTwins ? TopZone.P2 : TopZone.P1;
    public bool IncludesPullCountdown => openingHealth is > 0 && route != null && !startAtPantokrator;
    private EnemySpawnConfig BeetleConfig => new(BNpcBaseId.OmegaBeetle, BNpcNameId.OmegaBeetle, Level,
        Targetable: true, Placement: new(Vector3.Zero, 0), MaxHealth: openingHealth,
        InitialHealth: startAtPantokrator && openingHealth == BeetleHealth ? PantokratorHealth : null);

    private EnemySpawnConfig FinalConfig(uint? initial) =>
        new(BNpcBaseId.OmegaFinal, BNpcNameId.OmegaFinal, Level,
            Placement: new(Vector3.Zero, 0), MaxHealth: openingHealth is > 0
                ? Phase == TopZone.P4 ? P4Health : FinalHealth : null,
            InitialHealth: openingHealth is > 0 ? initial : null);

    IReadOnlyList<EnemySpawnConfig> IScenario.OpeningEnemies(SimWorld world)
    {
        // Staging forces a visible, attackable actor. The intermission only
        // creates Final Omega after the twins' departure has begun.
        if (checkpoint == TopCheckpoint.Intermission) return [];
        var numerical = openingHealth is > 0;
        if (startAtTwins)
        {
            uint? hp = numerical ? TopP2Twins.TwinHealth : null;
            return [TopP2PartySynergyScenario.Twin(true, true, hp), TopP2PartySynergyScenario.Twin(false, true, hp)];
        }
        var config = checkpoint switch
        {
            TopCheckpoint.Opening => BeetleConfig,
            TopCheckpoint.P6 => TopP6.OpeningConfig(numerical),
            TopCheckpoint.P5 or TopCheckpoint.P5Delta or TopCheckpoint.P5Sigma or TopCheckpoint.P5Omega =>
                TopP5.OpeningConfig(numerical, false, P5Practice),
            _ => FinalConfig(checkpoint == TopCheckpoint.Monitors ? MonitorHealth : null)
        };
        return [config with { Targetable = true }];
    }
    public float BgmSecondsAtStart => checkpoint switch
    {
        TopCheckpoint.HelloWorld => TopIntermission.ReturnAt - TopIntermission.MusicAt,
        TopCheckpoint.Monitors => TopIntermission.ReturnAt - TopIntermission.MusicAt + TopMonitors.CastAt,
        _ => startAtPantokrator ? TopPantokrator.Start : -PullAt
    };
    internal float PullAt { get; private set; }
    public IReadOnlyList<IScenarioAi> AiStrats { get; } = checkpoint == TopCheckpoint.P6 ? [new TopP6Ai()] :
        checkpoint == TopCheckpoint.P5Delta ? [new TopP5DeltaAi()] :
        checkpoint == TopCheckpoint.P5Sigma ? [new TopP5SigmaAi()] :
        checkpoint == TopCheckpoint.P5Omega ? [new TopP5OmegaAi()] :
        checkpoint == TopCheckpoint.P5 ? [new TopP5Ai()] :
        checkpoint == TopCheckpoint.P4 ? [new TopP4Ai()] :
        checkpoint == TopCheckpoint.Monitors ? [new TopMonitorsAi()] :
        checkpoint == TopCheckpoint.HelloWorld ? [new TopHelloWorldAi()] :
        checkpoint == TopCheckpoint.Intermission ? [new TopIntermissionAi()] :
        startAtTwins ? [new TopP2PartySynergyMoogleAi()] : route is { } chosen
        ? [new TopPantokratorAi(chosen)] : [new TopP1Ai()];
    private SimWorld? currentWorld;
    private TopEncounterNumbers? numbers;
    private IDutyNumbers? previousNumbers;
    private bool moveParty;
    private bool enraged;
    private float targetWindowEnd = float.MaxValue;
    private float? nextTargetAt;
    private EventScheduler.Scope? phaseEvents;
    private AiManager? p1Movement;
    private TopProgramLoop? loop;
    private TopPantokrator? pantokrator;
    internal TopP1State? State { get; private set; }
    internal SimEnemy? Boss { get; private set; }
    private SimEnemy? departingBeetle;
    internal TopP2Twins? Twins { get; private set; }
    internal TopIntermission? Intermission { get; private set; }
    internal TopHelloWorld? HelloWorld { get; private set; }
    internal TopMonitors? Monitors { get; private set; }
    internal TopP4? P4 { get; private set; }
    internal TopP5? P5 { get; private set; }
    internal TopP6? P6 { get; private set; }
    public bool CanComplete => P5Practice != null ? P5?.PracticeComplete == true :
        openingHealth is not > 0 || P6?.Cleared == true ||
        checkpoint == TopCheckpoint.Opening && !startAtTwins && route == null;
    bool ICombatEncounter90.CombatComplete => P5?.PracticeComplete == true || P6?.Cleared == true;
    CombatJobSync ICombatEncounter90.Sync => openingHealth is > 0
        ? CombatJobSync.Level90Item635V1 : CombatJobSync.Standalone;
    EncounterHealthCap90? ICombatEncounter90.HealthCapOnHit(uint action) =>
        openingHealth is > 0 && (Phase == TopZone.P1 && action == ActionId.Blaster_7B0A ||
            Phase == TopZone.P5 && action == ActionId.BlasterAoe)
            ? new(StatusId.HPPenalty, 1) : null;
    private SimCharacter? Member(SimCharacter source)
    {
        if (currentWorld == null) return null;
        var party = currentWorld.Party;
        if (source is ISimPartyMember seat && ReferenceEquals(party.Get(seat.Role), source)) return source;
        if (source is SimEnemy { IsActive: true, SpawnConfig: { IsHostile: false, PetOwnership: { } pet } } summon &&
            currentWorld.Children.Contains(summon))
            return party.AllMembers().FirstOrDefault(member => member.EntityId == pet.OwnerEntityId);
        return null;
    }

    IReadOnlyList<SimEnemy> ICombatEncounter90.TargetsFor(SimCharacter source)
    {
        if (openingHealth is not > 0 || Member(source) is not { } member) return [];
        if (Twins != null) return Twins.TargetsFor(member);
        if (P6 != null) return P6.Targets();
        return !enraged && Boss is { } boss && CombatAttackTarget.Available(boss) ? [boss] : [];
    }

    IReadOnlyList<SimEnemy> ICombatEncounter90.AreaTargetsFor(SimCharacter source) =>
        openingHealth is > 0 && Twins != null && Member(source) is { } member
            ? Twins.AreaTargetsFor(member) : ((ICombatEncounter90)this).TargetsFor(source);

    float ICombatEncounter90.TargetWindowRemaining(SimEnemy target)
    {
        if (currentWorld == null || enraged || !target.Targetable) return 0;
        if (Twins != null) return Twins.Remaining(target);
        if (P6 != null) return MathF.Max(0, (target == Boss ? TopP6.EnrageAt :
            P6.Meteors.Contains(target) ? TopP6.Detonation : 0) - P6.Elapsed);
        if (target != Boss) return 0;
        return P5?.Remaining() ?? MathF.Max(0, targetWindowEnd - currentWorld.Events.Elapsed);
    }

    float ICombatEncounter90.UntargetableDurationAfterWindow(SimEnemy target)
    {
        if (openingHealth is not > 0 || enraged || !target.Targetable) return 0;
        if (target == Boss && P5Practice == null &&
            P5 is { Elapsed: >= TopP5.BlindFaithAt and < TopP5.CheckAt, BelowBlindFaithThreshold: true })
            return TopP6Transition.TargetableAt;
        if (Twins is { FirstF: { Targetable: false }, Limitless.PassageStarted: true } twins && twins.FirstM == target)
            return TopIntermission.ReturnAt;
        return Twins?.UntargetableDurationAfterWindow(target) ??
            (target == Boss ? P5?.UntargetableDurationAfterWindow() ?? 0 : 0);
    }

    bool ICombatEncounter90.HasSuccessor(SimEnemy target)
    {
        if (openingHealth is not > 0 || enraged || !CombatAttackTarget.Available(target)) return false;
        if (Phase == TopZone.P1) return target == Boss && route != null;
        return Twins is { Limitless: { PassageStarted: true, Enraged: false }, FirstM: { } remaining } twins &&
            target == twins.FirstF && remaining.Health > remaining.HealthFloor;
    }

    float? ICombatEncounter90.TargetReturnsIn
    {
        get
        {
            if (openingHealth is not > 0 || currentWorld == null || enraged || Boss?.Targetable == true) return null;
            if (Twins != null) return Twins.TargetReturnsIn;
            var remaining = nextTargetAt - currentWorld.Events.Elapsed;
            return remaining > 0 ? remaining : P5?.TargetReturnsIn;
        }
    }

    float? ICombatEncounter90.SecondTargetIn(SimCharacter source) => Phase == TopZone.P1
        ? ((ICombatEncounter90)this).NextBurstIn : Twins?.SecondTargetIn(source);
    float ICombatEncounter90.PreferAreaFor(SimCharacter source) =>
        moveParty && Twins is { } twins && currentWorld?.Party.IsBotDriven(source) == true
            ? twins.OpeningCleaveRemaining(source) : 0;

    float ICombatEncounter90.NextImmediateMoveIn(SimCharacter source) =>
        HelloWorld?.NextImmediateMoveIn(source) ??
        (P6?.Movement ?? P5?.Movement ?? P4?.Movement ?? Twins?.Movement ?? p1Movement)
            ?.NextImmediateMoveIn(source) ?? float.MaxValue;

    bool ICombatEncounter90.HoldsPosition(SimCharacter source) =>
        moveParty && (Monitors is { Elapsed: < TopMonitors.FireAt } ||
            Twins is { Elapsed: < TopP2Twins.FirewallActiveAt } ||
            Twins is { Elapsed: >= TopP2Twins.LimitlessAt + 5.3f, Limitless.MemoryResolved: false } ||
            HelloWorld is { Elapsed: >= TopHelloWorldState.Application and < TopHelloWorldState.Application + 97 }) && Member(source) != null &&
        currentWorld?.Party.IsBotDriven(source) == true;

    // A closer already touching its actual target cannot displace a tower
    // or Firewall assignment. Monitor holders must also preserve facing.
    bool ICombatEncounter90.HoldsPosition(SimCharacter source, SimEnemy target) =>
        ((ICombatEncounter90)this).HoldsPosition(source) && (Monitors != null ||
            Vector3.Distance(source.Position, target.Position) > source.HitboxRadius + target.HitboxRadius);

    bool ICombatEncounter90.HoldsFacing(SimCharacter source, float releaseIn) =>
        moveParty && (Monitors?.HoldsFacing(source, releaseIn) == true || P5?.HoldsFacing(source, releaseIn) == true);

    SimCharacter? IPartyEnmitySource.EnmityHolder(SimEnemy enemy)
    {
        if (openingHealth is not > 0 || currentWorld == null) return null;
        if (Twins != null) return Twins.Holder(enemy);
        if (P5 != null) return enemy == Boss ? P5.Holder : null;
        if (P6 != null) return enemy == Boss ? P6.Holder : null;
        return enemy == Boss ? PartyEnmity.Ordered(currentWorld, null).FirstOrDefault().member : null;
    }

    uint? ICombatEncounter90.AssignedAbility(SimCharacter source, SimEnemy target)
    {
        if (!moveParty || target != Boss || currentWorld?.Party.IsBotDriven(source) != true) return null;
        if (P5?.NeedsSwap(source) == true) return TopP5.Provoke;
        return AssignedDebuff(source);
    }

    void ICombatEncounter90.ConfirmAbility(SimCharacter source, SimEnemy target, uint action, uint global)
    {
        if (action != TopP5.Provoke || target != Boss) return;
        P5?.ConfirmProvoke(source, global);
        P6?.Provoke(source, global);
    }

    CombatEquipment90 ICombatEncounter90.Equipment(uint job, IReadOnlyList<uint> party) =>
        CombatGear635.For(job, party);

    public void Run(SimWorld world, int? selectedAi)
    {
        if ((startAtTwins || checkpoint != TopCheckpoint.Opening) && (startAtPantokrator || route != null) ||
            startAtTwins && checkpoint != TopCheckpoint.Opening || startAtPantokrator && route == null)
            throw new InvalidOperationException("全能之主需要选择移动路线。");
        currentWorld = world;
        moveParty = selectedAi != null;
        enraged = false;
        if (openingHealth is > 0)
        {
            previousNumbers = world.Numbers;
            world.Numbers = numbers = new(world, this);
        }
        PullAt = 0;
        if (IncludesPullCountdown && PullCountdown.PlayerInitiated(world))
        {
            var preparation = world.Events.CreateScope();
            PullAt = PullCountdown.Start(world, (delay, action) => world.Events.Add(delay, action));
            nextTargetAt = PullAt;
            if (moveParty)
            {
                p1Movement = new(world);
                preparation.Run(() => TopP1Ai.Prepare(world, p1Movement, PullAt - world.Events.Elapsed));
            }
            void Pull()
            {
                if (preparation.IsCancelled) return;
                preparation.Dispose();
                PullCountdown.Pulled(world);
                PullAt = world.Events.Elapsed;
                nextTargetAt = null;
                StartEncounter(world, selectedAi);
            }
            PullCountdown.OnAttack(world, Pull);
            world.Events.Add(PullAt - world.Events.Elapsed, Pull);
            return;
        }
        StartEncounter(world, selectedAi);
    }

    private void StartEncounter(SimWorld world, int? selectedAi)
    {
        StartGauge(world);
        if (checkpoint == TopCheckpoint.P6)
        {
            BeginP6(world);
            return;
        }
        if (checkpoint == TopCheckpoint.P5 || P5Practice != null)
        {
            BeginP5(world, transition: false);
            return;
        }
        if (checkpoint is TopCheckpoint.HelloWorld or TopCheckpoint.Monitors or TopCheckpoint.P4)
        {
            BeginPhase(world, Phase);
            phaseEvents!.Run(() =>
            {
                TopIntermission.ApplyFloorEffects(world);
                world.Map.AddEffect(0x04000004, 0x01);
                SpawnFinal(world, checkpoint == TopCheckpoint.Monitors ? MonitorHealth : null);
                if (moveParty && checkpoint is TopCheckpoint.HelloWorld or TopCheckpoint.P4)
                    TopMoogleAi.Regroup(world, 4);
                if (checkpoint == TopCheckpoint.P4)
                    BeginP4(world);
                else if (checkpoint == TopCheckpoint.Monitors)
                {
                    Boss?.SetTargetable(true);
                    BeginMonitors(world);
                }
                else BeginHelloWorld(world);
            });
            return;
        }
        if (checkpoint == TopCheckpoint.Intermission)
        {
            BeginIntermission(world, TopTwinDeparture.Checkpoint(world));
            return;
        }
        if (startAtTwins)
        {
            BeginTwins(world, transition: false);
            return;
        }
        world.SetDamageContext(Phase.Name);
        if (route != null)
            targetWindowEnd = world.Events.Elapsed + (startAtPantokrator ? 0 : TopPantokrator.Start) +
                TopPantokrator.Enrage + 5 - CastSpec.ActionEffectOffset;
        State = new(world.Rng);
        Boss = world.SpawnEnemy(BeetleConfig);
        if (Boss == null)
        {
            world.Fail("无法生成欧米茄。", freeze: true);
            return;
        }
        if (openingHealth is > 0) Boss.HealthFloor = 1;
        if (moveParty) p1Movement ??= new(world);
        phaseEvents = world.Events.CreateScope();
        phaseEvents.Run(() =>
        {
            if (startAtPantokrator && moveParty) TopMoogleAi.Regroup(world, 6);
            if (!startAtPantokrator)
            {
                TopAutoAttacks.Schedule(world, () => Boss, ActionId.BeetleAuto, 2.864f, 5.907f, 8.946f, 16.007f, 19.051f);
                loop = new(world, Boss, State);
                loop.Schedule();
                if (p1Movement != null) TopP1Ai.Schedule(State, world, p1Movement);
            }
            if (route == null)
            {
                world.Events.Add(State.Waves[^1].BlasterAt + 2, () => Boss?.SetTargetable(false));
                return;
            }
            world.Events.Add(startAtPantokrator ? 0 : TopPantokrator.Start, () =>
            {
                pantokrator = new(world, Boss, State);
                pantokrator.Schedule(openingHealth is > 0);
                if (selectedAi is { } index && p1Movement != null)
                    ((TopPantokratorAi)AiStrats[index]).Schedule(State, p1Movement);
            });
        });
    }

    internal static SimEnemy? SpawnHelper(SimWorld world) =>
        world.SpawnEnemy(new(BNpcBaseId.OmegaHelper, BNpcNameId.OmegaBeetle, Level: 1,
            EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper));

    public void OnActionResolved(ActionResolved resolved)
    {
        // The P3 and P4 health bars share an actor. A result already queued
        // on the killing frame belongs to the phase that cast it.
        if (resolved.Caster == Boss && (Phase == TopZone.P1 && resolved.Action.ActionId == ActionId.AtomicRay ||
            Phase == TopZone.P3 && resolved.Action.ActionId == ActionId.IonEfflux)) enraged = true;
        Twins?.Limitless?.OnActionResolved(resolved);
        loop?.OnActionResolved(resolved);
        HelloWorld?.OnActionResolved(resolved);
        ObserveGauge(resolved);
        P5?.Forward(active => active.OnActionResolved(resolved));
        P6?.Resolved(resolved);
    }
    public void OnStatusAdded(StatusAdded added) => P5?.Forward(active => active.OnStatusAdded(added));

    public void OnStatusLost(StatusLost lost)
    {
        loop?.OnStatusLost(lost);
        Intermission?.OnStatusLost(lost);
        if (HelloWorld is { } hw) phaseEvents?.Run(() => hw.OnStatusLost(lost));
        P5?.Forward(active => active.OnStatusLost(lost));
        P6?.Lost(lost);
    }

    public void OnTetherEnded(TetherEnded ended)
    {
        if (HelloWorld is { } hw) phaseEvents?.Run(() => hw.OnTetherEnded(ended));
        P5?.Forward(active => active.OnTetherEnded(ended));
    }

    public void Tick(float delta, float elapsed)
    {
        Twins?.Tick();
        Intermission?.Tick();
        HelloWorld?.Tick();
        if (currentWorld != null && currentWorld.Events.Elapsed >= PullAt)
        {
            TickGauge(currentWorld);
            UpdateOffense(currentWorld);
        }
    }

    public void OnDamageApplied(DamageApplied damage)
    {
        if (openingHealth is not > 0 || enraged || currentWorld is not { } world ||
            damage.Target.Actor is not SimEnemy { IsActive: true } enemy ||
            damage.Context != world.DamageContext || damage.Target.EntityId != enemy.EntityId ||
            damage.Target.GameObjectId != enemy.GameObjectId.Id || damage.ActualDelta == 0 ||
            damage.Source is not { } source || source.Actor.EntityId != source.EntityId ||
            source.Actor.GameObjectId.Id != source.GameObjectId || Member(source.Actor) == null)
            return;
        if (P6 != null)
        {
            // SimEvents delivers the confirmed HP write at the end of the
            // world tick, after OnHealthDepleted has started the death animation.
            if (enemy == Boss && enemy is { Dead: true, Health: 0, HealthFloor: 0 } &&
                damage.HealthAfter == 0 && damage.HealthBefore == damage.ActualDelta &&
                P6 is { Opened: true, Cleared: false, Expired: false })
            {
                phaseEvents?.Dispose();
                P6.Victory(startAtPantokrator || startAtTwins || checkpoint != TopCheckpoint.Opening);
            }
            return;
        }
        if (enemy is not { Targetable: true, Health: 1, HealthFloor: 1 } || damage.HealthAfter != 1) return;
        if (Twins != null) { Twins.ReachedFloor(enemy); return; }
        if (Phase == TopZone.P3 && enemy == Boss)
        {
            RebootFinal(world, enemy);
            return;
        }
        if (Phase != TopZone.P1 || route == null || enemy != Boss) return;
        RetireFirstPhase(world, displayFloor: true);
        BeginTwins(world, transition: true);
    }

    private void BeginPhase(SimWorld world, IPhase phase)
    {
        ResetOffense();
        Phase = phase;
        nextTargetAt = null;
        world.SetDamageContext(phase.Name);
        phaseEvents = world.Events.CreateScope();
    }

    private void BeginTwins(SimWorld world, bool transition)
    {
        BeginPhase(world, TopZone.P2);
        Twins = new(world, openingHealth is > 0, moveParty, departure =>
        {
            phaseEvents!.Dispose();
            Twins = null;
            BeginIntermission(world, departure);
        });
        phaseEvents!.Run(() =>
        {
            if (transition && departingBeetle is { } beetle)
            {
                // Keep the confirmed floor visible, then let the 80-frame
                // m0110 exit finish independently of the twins' target window.
                beetle.SetTarget(null);
                world.Events.Add(.09f, () => beetle.PlayActionTimeline(TimelineId.BeetleExit));
                world.Events.Add(.9f, () =>
                {
                    beetle.SetTargetable(false);
                    beetle.SetEnemyListMode(EnemyListMode.Never);
                });
                world.Events.Add(1.16f, () =>
                {
                    world.Map.SetPhaseWeather(TopZone.P2.Weather, false);
                    world.Map.AddEffect(0x00020001, 0x0A);
                    if (!Plugin.Config.SuppressBgm) world.PlayPhaseBgm(BgmId.TopP2);
                });
                world.Events.Add(2.85f, RetireBeetleDisplay);
            }
            Twins.Schedule(transition);
        });
    }

    private void BeginIntermission(SimWorld world, TopTwinDeparture departure)
    {
        BeginPhase(world, checkpoint == TopCheckpoint.Intermission ? TopZone.Intermission : TopZone.P3);
        nextTargetAt = world.Events.Elapsed + TopIntermission.ReturnAt;
        Intermission = new(world, departure);
        phaseEvents!.Run(() =>
        {
            Intermission.Schedule(moveParty);
            world.Events.Add(6.16f, () => SpawnFinal(world, hidden: true));
            world.Events.Add(TopIntermission.MusicAt, () =>
            {
                Phase = TopZone.P3;
                if (!Plugin.Config.SuppressBgm) world.PlayPhaseBgm(BgmId.TopP3);
            });
            world.Events.Add(TopIntermission.AppearanceAt, () =>
            {
                // Five 110-unit ticks were observed between the appearance
                // and the return of the target. Keep the existing gauge.
                SetGaugeRate(world, 110);
                // 31564 lists its caster. On m0515 the 305-frame show track
                // owns the reveal, particles and sound together.
                if (Boss is { } final)
                    final.WhenSpawned(() => final.Cast(new EnemyAction(ActionId.FinalAppearance)
                        { Cast = new() { ListSelf = true } }, final));
            });
            world.Events.Add(TopIntermission.ReturnAt, () => BeginHelloWorld(world));
        });
    }

    private void SpawnFinal(SimWorld world, uint? initial = null, bool hidden = false)
    {
        var config = FinalConfig(initial);
        if (hidden) config = config with
            { Visibility = SpawnVisibility.HiddenUntilShown, EnemyList = EnemyListMode.OnlyWhenVisible };
        Boss = world.SpawnEnemy(config);
        if (Boss == null) { world.Fail("无法生成最终欧米茄。", freeze: true); return; }
        if (openingHealth is > 0) Boss.HealthFloor = 1;
    }

    private void BeginHelloWorld(SimWorld world)
    {
        if (Intermission != null)
        {
            world.Map.SetPhaseWeather(TopZone.P3.Weather, false);
            SetGaugeRate(world, 220);
        }
        Intermission = null;
        if (Boss == null) return;
        Boss.SetEnemyListMode(EnemyListMode.Always);
        Boss.SetTargetable(true);
        targetWindowEnd = world.Events.Elapsed + TopMonitors.CastAt + TopMonitors.EnrageAt;
        HelloWorld = new(world, Boss);
        HelloWorld.Schedule(moveParty);
        // 306.63 s in the reference is the opening of the target window.
        TopAutoAttacks.Schedule(world, () => Boss, ActionId.FinalAuto,
            11.63f, 14.67f, 17.71f, 20.74f, 35.89f, 38.93f, 41.97f, 57.12f, 60.16f, 63.20f,
            78.35f, 81.39f, 84.43f, 96.50f, 99.54f, 102.57f, 105.61f, 108.64f, 119.68f, 122.73f, 125.77f);
        world.Events.Add(119, () =>
        {
            HelloWorld?.Retire(keepRepairs: true);
            HelloWorld = null;
        });
        world.Events.Add(TopMonitors.CastAt, () => BeginMonitors(world));
    }

    private void BeginMonitors(SimWorld world)
    {
        if (Boss == null) return;
        Monitors = new(world, Boss);
        TopAutoAttacks.Schedule(world, () => Boss, ActionId.FinalAuto, 13.05f, 16.09f);
        targetWindowEnd = world.Events.Elapsed + TopMonitors.EnrageAt;
        Monitors.Schedule(moveParty);
        if (openingHealth is > 0) world.Events.Add(TopMonitors.EnrageCastAt, () => Boss?.Cast(TopActions.IonEfflux));
        else world.Events.Add(13, () => Boss?.SetTargetable(false));
    }

    private void RebootFinal(SimWorld world, SimEnemy boss)
    {
        phaseEvents?.Dispose();
        boss.CancelCast(CastCancelReason.Interrupted);
        boss.SetTargetable(false);
        HelloWorld?.Retire(keepRepairs: true);
        HelloWorld = null;
        Monitors?.Retire();
        Monitors = null;
        // Keep the live floor through the transition. A snapshot would skip
        // the observed opening animation on slot 0x14.
        BeginPhase(world, TopZone.P4);
        nextTargetAt = world.Events.Elapsed + TopP4.RebootAt;
        phaseEvents!.Run(() =>
        {
            boss.SetTarget(null);
            world.Events.Add(.09f, () =>
            {
                boss.Cast(new EnemyAction(ActionId.FinalCollapse) { Cast = new() { ListSelf = true } }, boss);
                boss.SetModelState(0x04);
            });
            world.Events.Add(2, () =>
            {
                world.Map.SetPhaseWeather(TopZone.P4.Weather, false);
                world.Map.AddEffect(0x00020001, 0x14);
            });
            world.Events.Add(7.1f, () => world.Map.DirectorUpdate(0x8000001E, 0x2AB));
            world.Events.Add(TopP4.RebootAt, () =>
            {
                if (!boss.BeginNextHealthBar(P4Health))
                {
                    world.Fail("最终欧米茄未能切换至超越界限的体力。", freeze: true);
                    return;
                }
                BeginP4(world);
            });
        });
    }

    private void BeginP4(SimWorld world)
    {
        if (Boss == null) return;
        targetWindowEnd = world.Events.Elapsed + TopP4.CheckAt;
        P4 = new(world, Boss, openingHealth is > 0,
            openingHealth is > 0 ? () => BeginP5(world, transition: true) : null);
        P4.Schedule(moveParty);
    }

    private void BeginP5(SimWorld world, bool transition)
    {
        var previous = Boss;
        phaseEvents?.Dispose();
        P4?.Retire();
        P4 = null;
        // The Blue Screen exit owns the continuous arena and music cues.
        BeginPhase(world, TopZone.P5);
        if (transition) nextTargetAt = world.Events.Elapsed + TopP5.Transition;
        Boss = TopP5.Spawn(world, openingHealth is > 0, transition, P5Practice);
        if (Boss == null)
        {
            previous?.Despawn();
            world.Fail("无法生成潜能量阶段的欧米茄。", freeze: true);
            return;
        }
        P5 = new(world, Boss, openingHealth is > 0, moveParty,
            openingHealth is > 0 && P5Practice == null ? scene => BeginP6(world, scene) : null, P5Practice, P5Strategy);
        phaseEvents!.Run(() => P5.Schedule(previous));
    }

    private void BeginP6(SimWorld world, TopP6Transition? scene = null)
    {
        phaseEvents?.Dispose();
        P5?.Retire();
        P5 = null;
        // The linked scene owns the live floor, weather and music until combat resumes.
        BeginPhase(world, TopZone.P6);
        Boss = scene == null ? TopP6.Spawn(world, openingHealth is > 0) : scene.Boss;
        if (Boss == null || scene is { BossReady: false })
        {
            scene?.Retire();
            Boss?.Despawn();
            Boss = null;
            world.Fail("无法生成最终阶段首领。", freeze: true);
            return;
        }
        nextTargetAt = scene?.OpensAt;
        P6 = new(world, Boss, openingHealth is > 0, moveParty);
        phaseEvents!.Run(() => P6.Schedule(scene));
    }

    private void RetireBeetleDisplay()
    {
        departingBeetle?.Despawn();
        departingBeetle = null;
    }

    private void RetireFirstPhase(SimWorld world, bool displayFloor = false)
    {
        phaseEvents?.Dispose();
        p1Movement = null;
        Boss?.CancelCast(CastCancelReason.Cancelled);
        loop?.Retire();
        pantokrator?.Retire();
        foreach (var member in world.Party.AllMembers())
        {
            member.RemoveStatus(StatusId.Looper);
            for (var i = 0; i < 4; ++i)
            {
                member.RemoveStatus(TopOrdinals.Status(i + 1));
                var wave = new TopMissileWave(i);
                member.RemoveStatus(wave.MissileStatus);
                member.RemoveStatus(wave.CannonStatus);
            }
        }
        if (displayFloor) departingBeetle = Boss;
        else Boss?.Despawn();
        Boss = null;
        loop = null;
        pantokrator = null;
    }

    public void OnRunEnd(SimWorld world)
    {
        ResetOffense();
        phaseEvents?.Dispose();
        RetireBeetleDisplay();
        if (Phase == TopZone.P1 && Boss != null) RetireFirstPhase(world);
        Intermission?.Retire();
        Intermission = null;
        HelloWorld?.Retire();
        HelloWorld = null;
        Monitors?.Retire();
        Monitors = null;
        P4?.Retire();
        P4 = null;
        P5?.Retire();
        P5 = null;
        P6?.Retire();
        P6 = null;
        if (Phase == TopZone.P3 || Phase == TopZone.P4) TopHelloWorld.ClearStatuses(world);
        Boss?.Despawn();
        Boss = null;
        Twins?.Retire();
        Twins = null;
        if (numbers != null && ReferenceEquals(world.Numbers, numbers)) world.Numbers = previousNumbers;
        numbers = null;
        previousNumbers = null;
        supportReleases.Clear();
        nextTargetAt = null;
        p1Movement = null;
        PullAt = 0;
        currentWorld = null;
    }
}

internal sealed class TopP1StackChasesFire() : TopRun(route: TopRoute.StackChasesFire);
internal sealed class TopP1FireChasesStack() : TopRun(route: TopRoute.FireChasesStack);
internal sealed class TopPantokratorStackChasesFire() : TopRun(route: TopRoute.StackChasesFire, startAtPantokrator: true);
internal sealed class TopPantokratorFireChasesStack() : TopRun(route: TopRoute.FireChasesStack, startAtPantokrator: true);
internal sealed class TopTwinsOpening() : TopRun(startAtTwins: true);
internal sealed class TopIntermissionOpening() : TopRun(checkpoint: TopCheckpoint.Intermission);
internal sealed class TopHelloWorldOpening() : TopRun(checkpoint: TopCheckpoint.HelloWorld);
internal sealed class TopMonitorOpening() : TopRun(checkpoint: TopCheckpoint.Monitors);
internal sealed class TopP4Opening() : TopRun(checkpoint: TopCheckpoint.P4);
internal sealed class TopP5Opening() : TopRun(checkpoint: TopCheckpoint.P5);
internal sealed class TopP6Opening() : TopRun(checkpoint: TopCheckpoint.P6);
