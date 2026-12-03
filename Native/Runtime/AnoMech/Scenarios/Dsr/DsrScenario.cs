using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

public sealed record DsrEyeDamageObservation(uint TargetEntityId, uint ObservedDamage, string EyeActorKey, bool HealsEye,
    uint ActionId, DamageActorIdentity? DamageSource, Guid? ExecutionId, DamageEventContext Context);

public sealed class DsrScenario : IScenario
{
    public event Action<DsrEyeDamageObservation>? EyeDamageObserved;
    private readonly IDsrNpcCombatResolver? npcCombatResolver;
    private DsrNpcCombat? npcCombat;
    private readonly DsrStart start;
    private readonly Rules.SanctityRouteProfile sanctityProfile;
    private readonly Rules.WrathProfile wrathProfile;
    private readonly DsrP5FirstTrioScene firstTrioScene=new();
    public object P5FirstTrioSceneSnapshot=>firstTrioScene.Capture();
    private readonly Func<bool> protectedPractice;
    private readonly Dictionary<string, SimEnemy> actors = new();
    private readonly Dictionary<string, uint> observedHp = new();
    private readonly Dictionary<int, (uint EntityId, Rules.Vec2 Position)> observedPositions = new();
    private readonly DsrCastInstances<SimEnemy> submittedCasts = new();
    private readonly List<SimEnemy> emitters = new();
    private readonly Dictionary<(string Key, uint Oid), SimEnemy> explicitSources = new();
    private readonly DsrPresentation presentation = new();
    private readonly DsrHazardActors hazardActors = new();
    private readonly DsrHyperdimensionalScene hyperdimensionalScene = new();
    private readonly DsrBossAutoAttackScene bossAutoAttackScene = new();
    private readonly Rules.DsrP2Statuses p2Statuses = new();
    public object BossAutoAttackSceneSnapshot => bossAutoAttackScene.Capture();
    public object HyperdimensionalSceneSnapshot => hyperdimensionalScene.Capture();
    private readonly DsrEnvironmentPresentation environment = new();
    private readonly DsrPhaseEnvironment phaseEnvironment = new();
    private readonly DsrRescuePresentation rescuePresentation = new();
    private readonly DsrEyeScene eyeScene = new();
    private readonly DsrSoulTetherScene soulTetherScene=new();
    private readonly DsrCounterGeirskogulScene counterGeirskogulScene=new();
    private readonly DsrAkhMornTowerScene akhMornTowerScene=new();
    private readonly DsrMornAfahTowerScene mornAfahTowerScene=new();
    public object MornAfahTowerSceneSnapshot=>mornAfahTowerScene.Capture();
    public object AkhMornTowerSceneSnapshot=>akhMornTowerScene.Capture();
    public object CounterGeirskogulSceneSnapshot=>counterGeirskogulScene.Capture(Encounter);
    private readonly Rules.SoulTetherProfile soulProfile;
    private readonly Rules.WrothFlameProfile wrothProfile;
    private readonly DsrWrothSourceScene wrothSourceScene=new();
    private readonly DsrBroadSwingScene broadSwingScene=new();
    public object BroadSwingSceneSnapshot=>broadSwingScene.Capture();
    private readonly DsrPlanarPrisonScene planarPrisonScene=new();
    public object PlanarPrisonSceneSnapshot=>planarPrisonScene.Capture();
    private readonly DsrSkyblindScene skyblindScene=new();
    public object SkyblindSceneSnapshot=>skyblindScene.Capture();
    private readonly DsrPureHeartSpearScene pureHeartSpearScene=new();
    public object PureHeartSpearSceneSnapshot=>pureHeartSpearScene.Capture();
    public object WrothSourceSceneSnapshot=>wrothSourceScene.Capture();
    public object SoulTetherSceneSnapshot=>soulTetherScene.Capture(Encounter);
    private readonly DsrP7TransitionScene p7TransitionScene=new();
    public object P7TransitionSceneSnapshot=>p7TransitionScene.Capture();
    private readonly DsrSoulScene soulScene = new();
    private readonly DsrShieldBashTether shieldBashTether = new();
    private readonly DsrUltimateEndScene ultimateEndScene = new();
    private readonly DsrWardScene wardScene = new();
    private readonly DsrHeavyImpactScene heavyImpactScene = new();
    private readonly DsrStrengthFinaleScene strengthFinaleScene = new();
    private readonly DsrSanctityIntroScene sanctityIntroScene = new();
    private readonly DsrSanctityRouteScene sanctityRouteScene = new();
    private readonly DsrSanctityGroundScene sanctityGroundScene = new();
    private readonly DsrSanctityCometScene sanctityCometScene = new();
    private readonly DsrSanctityPuddleScene sanctityPuddleScene = new();
    private readonly DsrP5OpeningScene p5OpeningScene = new();
    private readonly DsrP5WrathScene p5WrathScene = new();
    private readonly DsrP5DeathScene p5DeathScene = new();
    private readonly DsrP5FinaleScene p5FinaleScene = new();
    private readonly DsrMechanicAi ai = new();
    private readonly List<DsrEyeFeedbackResult> eyeFeedback = new();
    internal IReadOnlyList<DsrEyeFeedbackResult> EyeFeedback => eyeFeedback;
    private SimWorld world = null!;
    private int cueIndex;
    private int failureIndex;
    private bool useAi;
    private long observedFrames;
    private float lastFrameDelta;
    private float? minimumFrameDelta, maximumFrameDelta;
    public Rules.DsrEncounter Encounter { get; private set; } = null!;
    public object RescuePresentation => rescuePresentation.Capture(actors, FriendlyCombatActors);
    public object EyeSceneSnapshot => eyeScene.Capture();
    public object UltimateEndSceneSnapshot => ultimateEndScene.Capture();
    public object WardSceneSnapshot => wardScene.Capture();
    public object HeavyImpactSceneSnapshot => heavyImpactScene.Capture();
    public object StrengthFinaleSceneSnapshot => strengthFinaleScene.Capture();
    public object SanctityIntroSceneSnapshot => sanctityIntroScene.Capture();
    public object SanctityRouteSceneSnapshot => sanctityRouteScene.Capture();
    public object SanctityGroundSceneSnapshot => sanctityGroundScene.Capture();
    public object SanctityCometSceneSnapshot => sanctityCometScene.Capture();
    public object SanctityPuddleSceneSnapshot => sanctityPuddleScene.Capture();
    public object P5OpeningSceneSnapshot => p5OpeningScene.Capture();
    public object P5WrathSceneSnapshot => p5WrathScene.Capture();
    private readonly DsrP5SalvationScene p5SalvationScene = new();
    public object P5SalvationSceneSnapshot => p5SalvationScene.Capture();
    public object P5DeathSceneSnapshot => p5DeathScene.Capture();
    public object P5FinaleSceneSnapshot => p5FinaleScene.Capture();
    public object P6WrothOrbsSnapshot=>hazardActors.CaptureWroth();
    public object? ChainSnapshot => Encounter == null ? null : new
    {
        Phase = Encounter.Phase.ToString(), Route=CurrentRouteId,
        Configuration=new{Collection=ProfileSet.ToString(),Sanctity=Encounter.SanctityProfile.ToString(),Soul=Encounter.SoulProfile.ToString(),Wrath=Encounter.WrathProfile.ToString(),Wroth=Encounter.WrothProfile.ToString(),Encounter.SourcePureHeart,Calibrated=false},
        CurrentReferenceSeed = Encounter.Seed, Encounter.Time, Encounter.ProtectedPractice,
        Frames = new { Count = observedFrames, Last = lastFrameDelta, Minimum = minimumFrameDelta, Maximum = maximumFrameDelta },
        AiPlan = ai.Snapshot,
        NavigationHazards = Encounter.Hazards.Where(h => h.ActionId is 25304 or 25308 or 25311 &&
            (!h.Resolved || h.PersistentUntil > Encounter.Time)).Select(h => new
        {
            h.ActionId, Shape = h.Shape.ToString(), Origin = new { h.Origin.X, Z = h.Origin.Y },
            h.Radius, h.Resolved, h.Resolve, h.PersistentFrom, h.PersistentUntil, h.KnockbackDistance, h.TargetSlot
        }).ToArray(),
        Members = Encounter.Party.Select(member => new
        {
            member.Slot, EntityId = observedPositions.TryGetValue(member.Slot, out var observed) ? observed.EntityId : 0,
            member.Alive, member.Pair, member.ChainBearing,
            Position = new { member.Position.X, Z = member.Position.Y },
            PairDistance = member.Pair >= 0 && member.Pair < Encounter.Party.Length
                ? (float?)Rules.Vec2.Distance(member.Position, Encounter.Party[member.Pair].Position) : null,
            Motion = world.Party.Get(member.Slot) is { } actor ? new
            {
                AiEnabled = (actor as SimPartyNpc)?.AiEnabled,
                Destination = actor.MoveDestination is { } point ? new { point.X, point.Y, point.Z } : null,
                actor.MovementLocked, actor.ActionsLocked, actor.AnimationLock,
                actor.ModelDivergence, actor.MaxModelDivergence,
                Cast = new { actor.Casting.ActionId, actor.Casting.IsCasting, actor.Casting.IsBusy, actor.Casting.Progress },
                ActiveStatuses = actor.ActiveStatuses.Select(status => status.StatusId).ToArray()
            } : null
        }).ToArray()
    };
    public CombatDamageAdmissionDecision QuoteOutgoingDamage(SimCharacter source, SimCharacter target, uint action, CombatDamageCategory category)
        => Encounter == null ? CombatDamageAdmissionDecision.Allowed : DsrEyeDamageAdmission.Quote(world, Encounter, actors, source, target, action, category);
    public IReadOnlyList<SimEnemy> FriendlyCombatActors => Encounter?.Phase == Rules.Phase.P4Rescue
        ? actors.Values.Where(actor => actor.IsActive && !actor.SpawnConfig.IsHostile && actor.Targetable &&
            !actor.Dead && actor.Proxy is { Exists: true, Health: > 0 }).ToArray()
        : Array.Empty<SimEnemy>();
    public string CurrentPhaseId => Encounter == null ? start.ToString() : ((DsrStart)Encounter.Phase).ToString();
    public DsrProfileSet ProfileSet { get; }
    public string CurrentRouteId => ProfileSet==DsrProfileSet.PinnedDevelopment ? CurrentPhaseId+":PinnedDevelopment" :
        CurrentPhaseId==nameof(DsrStart.P6Dragons)&&wrothProfile==Rules.WrothFlameProfile.PinnedWrothFlames ? "P6Dragons:PinnedWrothFlames" :
        CurrentPhaseId==nameof(DsrStart.P3Nidhogg)&&soulProfile==Rules.SoulTetherProfile.PinnedSoulTether ? "P3Nidhogg:PinnedSoulTether" :
        CurrentPhaseId==nameof(DsrStart.P2Thordan)&&sanctityProfile==Rules.SanctityRouteProfile.PinnedAsuRoutes ? "P2Thordan:PinnedAsuRoutes" :
        CurrentPhaseId==nameof(DsrStart.P5Thordan)&&wrathProfile==Rules.WrathProfile.PinnedFirstTrio ? "P5Thordan:PinnedFirstTrio" : CurrentPhaseId;
    public string Name => ProfileSet==DsrProfileSet.PinnedDevelopment ? "Continuous DSR · PinnedDevelopment (uncalibrated development)" : "Continuous DSR (uncalibrated development)";
    public IPhase Phase { get; }
    public IReadOnlyList<IScenarioAi> AiStrats => [ai];
    public bool SupportsSolo => true;
    public DsrScenario(DsrStart start, Func<bool>? protectedPractice = null, IDsrNpcCombatResolver? npcCombatResolver = null, Rules.SanctityRouteProfile sanctityProfile = Rules.SanctityRouteProfile.LegacyPractice, Rules.WrathProfile wrathProfile = Rules.WrathProfile.LegacyPractice,Rules.SoulTetherProfile soulProfile=Rules.SoulTetherProfile.LegacyPractice,Rules.WrothFlameProfile wrothProfile=Rules.WrothFlameProfile.LegacyPractice,DsrProfileSet profileSet=DsrProfileSet.Independent)
    {
        if(!Enum.IsDefined(profileSet))throw new ArgumentOutOfRangeException(nameof(profileSet));
        ProfileSet=profileSet;
        if(profileSet==DsrProfileSet.PinnedDevelopment)
        {sanctityProfile=Rules.SanctityRouteProfile.PinnedAsuRoutes;soulProfile=Rules.SoulTetherProfile.PinnedSoulTether;wrathProfile=Rules.WrathProfile.PinnedFirstTrio;wrothProfile=Rules.WrothFlameProfile.PinnedWrothFlames;}
        if(!Enum.IsDefined(wrothProfile))throw new ArgumentOutOfRangeException(nameof(wrothProfile));this.wrothProfile=wrothProfile;
        if(!Enum.IsDefined(soulProfile))throw new ArgumentOutOfRangeException(nameof(soulProfile));this.soulProfile=soulProfile;
        if (!Enum.IsDefined(sanctityProfile)) throw new ArgumentOutOfRangeException(nameof(sanctityProfile));
        if(!Enum.IsDefined(wrathProfile))throw new ArgumentOutOfRangeException(nameof(wrathProfile));
        this.wrathProfile=wrathProfile;
        this.sanctityProfile = sanctityProfile;
        this.npcCombatResolver = npcCombatResolver;
        this.protectedPractice = protectedPractice ?? (() => false); this.start = start;
        Phase = DsrPhaseEnvironment.InitialPhase(start);
    }

    public void Run(SimWorld world, int? selectedAi)
    {
        firstTrioScene.Clear(); p5SalvationScene.Clear(); p5WrathScene.Clear(); p5DeathScene.Clear(); p5FinaleScene.Clear();p5OpeningScene.Clear();sanctityPuddleScene.Clear();sanctityCometScene.Clear();sanctityGroundScene.Clear();sanctityRouteScene.Clear();sanctityIntroScene.Clear();strengthFinaleScene.Clear();heavyImpactScene.Clear();wardScene.Clear();
        ultimateEndScene.Clear();
        shieldBashTether.Clear();
        soulScene.Clear(world);
        eyeScene.Clear();soulTetherScene.Clear();counterGeirskogulScene.Clear();akhMornTowerScene.Clear();mornAfahTowerScene.Clear();wrothSourceScene.Clear();pureHeartSpearScene.Clear();skyblindScene.Clear();planarPrisonScene.Clear();broadSwingScene.Clear(); p7TransitionScene.Clear();
        rescuePresentation.Clear();
        environment.TryClear(world.Map.AddEffect);
        hazardActors.Clear();
        hyperdimensionalScene.Clear();
        bossAutoAttackScene.Clear();
        p2Statuses.Clear();
        presentation.Clear(world); emitters.Clear(); explicitSources.Clear();
        this.world = world; actors.Clear(); observedHp.Clear(); observedPositions.Clear(); submittedCasts.Clear(); eyeFeedback.Clear(); cueIndex = failureIndex = 0;
        observedFrames = 0; lastFrameDelta = 0; minimumFrameDelta = maximumFrameDelta = null; ai.ClearSnapshot();
        npcCombat = npcCombatResolver is { } resolver ? new DsrNpcCombat(resolver, ObserveSuccessfulAction) : null;
        Encounter = new Rules.DsrEncounter(world.Rng.Next(int.MaxValue), sanctityProfile: sanctityProfile,wrathProfile:wrathProfile,soulProfile:soulProfile,wrothProfile:wrothProfile,sourcePureHeart:ProfileSet==DsrProfileSet.PinnedDevelopment) { TrainingAssist = false, EnableNominalAutoAttacks = false, EnableNominalRescueDamage = false, EnableContactEyeOrbs = true };
        Encounter.SelectPhase((Rules.Phase)start); Encounter.SetPaused(false); useAi = selectedAi.HasValue;
        Encounter.ConfirmedKnockbackImmunity=slot=>world.Party.Get(slot)?.HasConfirmedKnockbackImmunity==true;
        world.SetDamageContext(CurrentPhaseId);
        npcCombatResolver?.ConfigurePartyAtStart(world);
        phaseEnvironment.Begin(world, Encounter.Phase, false);
        world.Party.LimitBreak.ConfigureReferencePassive(world.Party.FilledSlots()
            .Select(slot => new LimitBreakPartyMember(slot.member is SimPartyNpc npc ? npc.ClassJob : slot.member.Proxy?.ClassJob ?? 0, slot.role)));
        SyncActors(); KeepPending();
    }

    private void KeepPending()
    {
        if (!Encounter.Cleared) world.Events.Add(0.5f, KeepPending);
    }

    public void Tick(float delta, float elapsed)
    {
        observedFrames++; lastFrameDelta = delta;
        if (float.IsFinite(delta) && delta > 0)
        { minimumFrameDelta = MathF.Min(minimumFrameDelta ?? delta, delta); maximumFrameDelta = MathF.Max(maximumFrameDelta ?? delta, delta); }
        Encounter.ProtectedPractice = protectedPractice();
        for (int slot = 0; slot < 8; slot++)
        {
            var native = world.Party.Get(slot);
            if (native == null) continue;
            Encounter.Party[slot].Facing = native.Rotation;
            Encounter.Party[slot].Alive = native.Proxy is { Health: > 0 };
            Encounter.Party[slot].ObservedDamageReduction = native.ActiveStatuses.Any(status =>
                Mitigation.ByStatusId.TryGetValue(status.StatusId, out var effect) && effect.Damage > 0);
            var position = new Rules.Vec2(native.Position.X, native.Position.Z);
            var entityId = native.EntityId;
            Rules.Vec2? previous = observedPositions.TryGetValue(slot, out var observed) && observed.EntityId == entityId ? observed.Position : null;
            Encounter.ObservePlayerPosition(slot, position, previous);
            observedPositions[slot] = (entityId, position);
        }
        rescuePresentation.Update();
        world.Party.LimitBreak.AdvanceReferencePassive(elapsed, !Encounter.Paused && !Encounter.Failed && !Encounter.Cleared);
        strengthFinaleScene.ObserveStrengthSources(Encounter);
        ObserveActorHealth();
        soulTetherScene.Observe(Encounter);counterGeirskogulScene.Observe(Encounter);pureHeartSpearScene.Observe(Encounter);skyblindScene.Observe(Encounter);
        Encounter.Advance(delta);
        var eyePlan = DsrEnvironmentPresentation.Plan(Encounter);
        if (eyePlan == null || Encounter.Time >= eyePlan.ResolveAt)
            environment.TryClear(world.Map.AddEffect);
        else environment.TryShow(Encounter, world.Map.AddEffect);
        for (int slot = 0; slot < 8; slot++)
        {
            var native = world.Party.Get(slot);
            if (native == null || Encounter.ProtectedPractice) continue;
            var displacement = Position(Encounter.Party[slot].Position) - native.Position;
            displacement.Y = 0;
            if (displacement.LengthSquared() > .01f)
                native.Push(MathF.Atan2(displacement.X, displacement.Z), displacement.Length(), .5f);
        }
        SyncActors(); p7TransitionScene.Update(Encounter,world); eyeScene.Update(Encounter, world, actors); soulScene.Update(Encounter, world); shieldBashTether.Update(Encounter, world, actors); ultimateEndScene.Update(Encounter, world, actors); wardScene.Update(Encounter, world, actors); heavyImpactScene.Update(Encounter,world,wardScene); strengthFinaleScene.Update(Encounter,world,wardScene,actors); sanctityIntroScene.Update(Encounter,world,actors); sanctityRouteScene.Update(Encounter,sanctityIntroScene); sanctityGroundScene.Update(Encounter,world,sanctityIntroScene); sanctityCometScene.Update(Encounter,world); sanctityPuddleScene.Update(Encounter,world); p5OpeningScene.Update(Encounter,world,actors); p5WrathScene.Update(Encounter,world); firstTrioScene.Update(Encounter,world); p5DeathScene.Update(Encounter,world); p5SalvationScene.Update(Encounter,world,p5DeathScene); p5FinaleScene.Update(Encounter,world); hazardActors.Update(Encounter, world);soulTetherScene.Update(Encounter,world,actors,hazardActors);counterGeirskogulScene.Update(Encounter,hazardActors);akhMornTowerScene.Update(Encounter,hazardActors);mornAfahTowerScene.Update(Encounter,hazardActors);wrothSourceScene.Update(Encounter,world);pureHeartSpearScene.Update(Encounter,world);skyblindScene.Update(Encounter,world);planarPrisonScene.Update(Encounter,world,actors);broadSwingScene.Update(Encounter,world,actors); hyperdimensionalScene.Update(Encounter, world); if (Encounter.SourcePureHeart && Encounter.Phase == Rules.Phase.P1Knights) presentation.Update(Encounter, world, actors); PresentHazardCasts(); PresentCues(); if (!Encounter.SourcePureHeart || Encounter.Phase != Rules.Phase.P1Knights) presentation.Update(Encounter, world, actors);
        bossAutoAttackScene.Update(Encounter, world, actors);
        if (useAi) ai.Update(Encounter, world, npcCombat?.CombatGoals, npcCombatResolver?.OwnsRequiredActions == true);
        if (useAi) npcCombat?.Update(Encounter, world, actors);
        while (failureIndex < Encounter.Failures.Count)
            { var failure = Encounter.Failures[failureIndex++]; if (failure.Slot >= 0 && !Encounter.ProtectedPractice) world.Party.Get(failure.Slot)?.Die(0, failure.Reason); world.Fail(failure.Reason, freeze: !Encounter.ProtectedPractice); }
        if (Encounter.PhaseComplete && Encounter.Phase == Rules.Phase.P4Eyes)
        {
            soulScene.Clear(world);
            foreach (var member in Encounter.Party)
            { Encounter.ObserveStatus(member.Slot, 2748, 0, 0); Encounter.ObserveStatus(member.Slot, 2749, 0, 0); }
        }
        if (Encounter.PhaseComplete && Encounter.ContinuePhasePreservingParty())
        {
            ultimateEndScene.Clear();
            wardScene.Clear();
            firstTrioScene.Clear(); p5SalvationScene.Clear(); p5WrathScene.Clear(); p5DeathScene.Clear(); p5FinaleScene.Clear();p5OpeningScene.Clear();sanctityPuddleScene.Clear();sanctityCometScene.Clear();sanctityGroundScene.Clear();sanctityRouteScene.Clear();sanctityIntroScene.Clear();strengthFinaleScene.Clear();heavyImpactScene.Clear();
            shieldBashTether.Clear();
            soulScene.Clear(world);
            eyeScene.Clear();soulTetherScene.Clear();counterGeirskogulScene.Clear();akhMornTowerScene.Clear();mornAfahTowerScene.Clear();wrothSourceScene.Clear();pureHeartSpearScene.Clear();skyblindScene.Clear();planarPrisonScene.Clear();broadSwingScene.Clear(); p7TransitionScene.Clear();
            environment.TryClear(world.Map.AddEffect);
            presentation.Clear(world);
            hazardActors.Clear();
            hyperdimensionalScene.Clear();
            bossAutoAttackScene.Clear();
            p2Statuses.Clear();
            foreach (var actor in actors.Values.Concat(emitters))
                if (!rescuePresentation.Owns(actor)) { actor.CancelCast(CastCancelReason.Silent); actor.Despawn(); }
            emitters.Clear();
            explicitSources.Clear();
            actors.Clear(); observedHp.Clear(); submittedCasts.Clear(); cueIndex = failureIndex = 0;
            world.SetDamageContext(CurrentPhaseId);
            phaseEnvironment.Begin(world, Encounter.Phase, true);
            SyncActors();
        }
    }
    public void OnRunEnd(SimWorld world)
    {
        firstTrioScene.Clear(); p5SalvationScene.Clear(); p5WrathScene.Clear(); p5DeathScene.Clear(); p5FinaleScene.Clear();p5OpeningScene.Clear();sanctityPuddleScene.Clear();sanctityCometScene.Clear();sanctityGroundScene.Clear();sanctityRouteScene.Clear();sanctityIntroScene.Clear();strengthFinaleScene.Clear();heavyImpactScene.Clear();
        wardScene.Clear();
        ultimateEndScene.Clear();
        shieldBashTether.Clear();
        soulScene.Clear(world);
        eyeScene.Clear();soulTetherScene.Clear();counterGeirskogulScene.Clear();akhMornTowerScene.Clear();mornAfahTowerScene.Clear();wrothSourceScene.Clear();pureHeartSpearScene.Clear();skyblindScene.Clear();planarPrisonScene.Clear();broadSwingScene.Clear(); p7TransitionScene.Clear();
        rescuePresentation.Clear();
        hazardActors.Clear();
        hyperdimensionalScene.Clear();
        bossAutoAttackScene.Clear();
        p2Statuses.Clear();
        world.SetDamageContext("");
        phaseEnvironment.End(world);
        environment.TryClear(world.Map.AddEffect);
    }

    private void ObserveActorHealth()
    {
        foreach (var (key, actor) in actors)
        {
            var proxy = actor.Proxy;
            if (proxy is not { Exists: true, MaxHealth: > 0 }) continue;
            if (key == "Haurchefant" || !observedHp.TryGetValue(key, out uint previous) || proxy.Health < previous)
                Encounter.ObserveBossHealth(key, proxy.Health, proxy.MaxHealth);
            if (!actor.Targetable && key != "Haurchefant") continue;
            observedHp[key] = proxy.Health;
        }
    }

    private void SyncActors()
    {
        foreach (var source in Encounter.Actors)
        {
            if(Encounter.Phase==Rules.Phase.P7DragonKing&&source.Key=="BossP7"&&Encounter.Time<DsrP7TransitionScene.DragonKingAt)continue;
            if (!actors.TryGetValue(source.Key, out var actor))
            {
                if (Natives.Data.BNpcBase(source.OID) == null) { world.Fail($"DSR BNpcBase {source.OID} is unavailable", true); continue; }
                var observedMaxHealth = DsrBossHealth.MaxHealth(Encounter.Phase, source.Key);
                if (observedMaxHealth != null && !Encounter.CoverageGaps.Contains(DsrBossHealth.CoverageGap))
                    Encounter.CoverageGaps.Add(DsrBossHealth.CoverageGap);
                actor = world.SpawnEnemy(new EnemySpawnConfig(source.OID, NameId: DsrActorSources.NameId(source.OID), Level: 90, Targetable: source.Targetable,
                    EnemyList: source.Key == "Haurchefant" ? EnemyListMode.Never : EnemyListMode.Always,
                    Placement: new Placement(Position(source.Position), source.Facing), IsHostile: source.Key != "Haurchefant", MaxHealth: observedMaxHealth,
                    InitialHealth: DsrBossHealth.InitialHealth(Encounter.Phase, source.Key)));
                if (actor == null) { world.Fail($"DSR actor allocation failed: {source.Key}", true); continue; }
                actors.Add(source.Key, actor);
            }
            actor.SetTargetable(source.Targetable);
            actor.SetTarget(source.TargetSlot is >= 0 and < 8 ? world.Party.Get(source.TargetSlot) : null, follow: false);
            if (source.Key == "SerGrinnaux" && Encounter.SourceGrinnauxRelocating) continue;
            if (Encounter.Cues.Skip(cueIndex).Any(cue => cue.Kind == "ActorPlacement" && cue.ActorKey == source.Key))
                actor.SetPosition(new Placement(Position(source.Position), source.Facing));
            else if (Vector3.DistanceSquared(actor.Position, Position(source.Position)) > 0.01f) actor.MoveTo(Position(source.Position));
        }
    }

    private void PresentHazardCasts()
    {
        var ownedCasts = Encounter.Hazards.Where(h => h.ActionId is 27966 or 27967 && !h.IsWildCharge && !h.Resolved &&
                !h.NativeCastAlreadyPresented && actors.ContainsKey(h.ActorKey))
            .Select(h => (Hazard: h, Actor: actors[h.ActorKey]));
        foreach (var (hazard, actor) in hazardActors.PendingCasts().Concat(ownedCasts))
        {
            var remaining = hazard.Resolve - Encounter.Time;
            var duration = Natives.Data.Action((uint)hazard.ActionId)?.CastSeconds ?? 0;
            if (duration <= 0 || remaining > duration || remaining <= CastSpec.ActionEffectOffset) continue;
            var cue = new Rules.Cue { ActionId = hazard.ActionId, Kind = "CastStart", ActorKey = hazard.ActorKey,
                Position = hazard.Origin, TargetSlot = hazard.TargetSlot, HasFacing = true, Facing = hazard.Facing,
                AssociatedHazard = hazard };
            actor.TurnTo(hazard.Facing);
            actor.Cast(PresentedAction(cue, remaining - CastSpec.ActionEffectOffset) with
                { Timing = new() { ResolveSnapshotOffset = CastSpec.ActionEffectOffset } },
                Encounter.Phase == Rules.Phase.P2Thordan && hazard.ActionId == 25545 ? actor : Target(cue));
            hazard.NativeCastAlreadyPresented = true;
        }
    }

    private void PresentCues()
    {
        while (cueIndex < Encounter.Cues.Count)
        {
            var cue = Encounter.Cues[cueIndex++];
            if (Encounter.SourcePureHeart && cue.Kind is "GrinnauxTeleport" or "GrinnauxSecondSlash")
            {
                if (Encounter.Time >= cue.ReleaseAt) continue;
                if (actors.GetValueOrDefault("SerGrinnaux") is { IsActive: true, Dead: false, Health: > 0,
                        BNpcBaseId: 0x313A, Proxy: { Exists: true } } grinnaux)
                    grinnaux.TryResolveAndReleaseNow(new EnemyAction((uint)cue.ActionId) { Cast = new() { FaceTarget = false } },
                        cue.Kind == "GrinnauxTeleport" ? (CastTarget)Position(cue.Position) : grinnaux);
                continue;
            }
            if (Encounter.SourcePureHeart && cue.Kind is "ThordanDeparture" or "ThordanWalkIn")
            {
                if (Encounter.Time >= cue.ReleaseAt) continue;
                if (actors.GetValueOrDefault("BossP2") is { IsActive: true, Dead: false, Health: > 0,
                        BNpcBaseId: 0x313C, Proxy: { Exists: true } } thordan)
                    thordan.TryResolveAndReleaseNow(new EnemyAction((uint)cue.ActionId) { Cast = new() { FaceTarget = false } },
                        Position(cue.Position));
                continue;
            }
            if (cue.Kind == "ActorStatus")
            {
                if (cue.ActorStatusId != 0 && actors.TryGetValue(cue.ActorKey ?? "", out var statusActor) &&
                    statusActor is { IsActive: true, Dead: false, Health: > 0 } && statusActor.BNpcBaseId == cue.SourceActorOID)
                    statusActor.AddStatus(cue.ActorStatusId, stacks: cue.ActorStatusParam, overrideStacks: true);
                continue;
            }
            if (cue.Kind == "ActionTimeline")
            {
                if (cue.TimelineId != 0 && actors.TryGetValue(cue.ActorKey ?? "", out var timelineActor) && timelineActor.IsActive)
                    timelineActor.PlayActionTimeline(cue.TimelineId);
                continue;
            }
            if (cue.Kind == "RetirePracticeActor")
            {
                if (actors.Remove(cue.ActorKey ?? "", out var retired))
                {
                    emitters.Add(retired);
                    world.Events.Add(.4f, retired.Despawn);
                }
                continue;
            }
            if (cue.Kind == "CastCancel")
            {
                if (actors.TryGetValue(cue.ActorKey ?? "", out var cancelled)) cancelled.CancelCast(CastCancelReason.Interrupted);
                foreach (var emitter in submittedCasts.Cancel(cue.ActorKey ?? "")) emitter.CancelCast(CastCancelReason.Interrupted);
                continue;
            }
            if (cue.Kind == "Rescue" && cue.ActionId == 25367)
            {
                if (actors.TryGetValue("Haurchefant", out var rescued)) rescuePresentation.Play(rescued);
                continue;
            }
            if (cue.Kind == "Surrender" && cue.ActionId == 26215)
            {
                if (actors.TryGetValue("BossP5", out var surrendered) && surrendered.IsActive && !surrendered.Dead)
                    surrendered.Cast(new EnemyAction(26215) { Effects = [new DsrVisualHitEffect(() => [surrendered])] }, surrendered);
                continue;
            }
            if (cue.ActionId == 26971 && cue.Kind == "CastEnd" && !Encounter.ProtectedPractice &&
                actors.TryGetValue("Haurchefant", out var haurchefant) && haurchefant.IsActive)
                haurchefant.ApplyDamage(haurchefant.Health, 26971, "圣枪贯穿：明确处决");
            if (hyperdimensionalScene.Present(cue, Encounter, PresentedAction(cue, 0))) continue;
            if (hazardActors.PresentMercy(cue, Encounter, world, PresentedAction(cue, 0))) continue;
            if(broadSwingScene.Present(cue,Encounter,world,PresentedAction(cue,0)))continue;
            if(planarPrisonScene.Present(cue,Encounter,world,PresentedAction(cue,0)))continue;
            if(skyblindScene.Present(cue,Encounter,world,PresentedAction(cue,0)))continue;
            if(pureHeartSpearScene.Present(cue,Encounter,world,PresentedAction(cue,0)))continue;
            if(wrothSourceScene.Present(cue,world,PresentedAction(cue,0)))continue;
            if(mornAfahTowerScene.Present(cue,world,PresentedAction(cue,0)))continue;
            if(akhMornTowerScene.Present(cue,world,PresentedAction(cue,0)))continue;
            if(counterGeirskogulScene.Present(cue,Encounter,world,PresentedAction(cue,0)))continue;
            if(soulTetherScene.Present(cue,Encounter,world,PresentedAction(cue,0)))continue;
            if(cue.Kind=="HolyChainFailure"&&p5FinaleScene.PresentHolyChain(cue,world,PresentedAction(cue,0)))continue;
            if(firstTrioScene.PresentLightning(cue,Encounter,world,p5WrathScene))continue;
            if (cue.NativeCastAlreadyPresented || submittedCasts.Complete(cue)) continue;
            if (cue.ActionId is 26821 or 26822 && (soulScene.Source(cue.SourceActorOID) == null ||
                cue.ActionId == 26822 && soulScene.Actor("Alphinaud") == null)) continue;
            if (cue.ActionId <= 0 || Natives.Data.Action((uint)cue.ActionId) == null) continue;
            sanctityPuddleScene.Observe(cue,Encounter,world);
            if(sanctityCometScene.TryPrepare(cue,Encounter,world,PresentedAction(cue,0),HitTargets(cue).ToArray()))continue;
            var p7TransitionOwned=p7TransitionScene.TrySource(cue,Encounter,out var p7TransitionSource);
            var firstOwned=firstTrioScene.TrySource(cue,Encounter,world,out var firstSource);
            var wrothOrbOwned=hazardActors.TryWrothSource(cue,out var wrothOrbSource);
            var p5FinaleOwned=p5FinaleScene.TrySource(cue,out var p5FinaleSource);
            var deathOwned=p5DeathScene.TrySource(cue,out var deathSource);
            var wrathOwned=p5WrathScene.TrySource(cue,out var wrathSource);
            var wardOwned=wardScene.TrySource(cue,out var wardSource);
            var impactOwned=heavyImpactScene.TrySource(cue,out var impactSource);
            var finaleOwned=strengthFinaleScene.TrySource(cue,world,out var finaleSource);
            var sanctityOwned=sanctityRouteScene.TrySource(cue,world,out var sanctitySource);
            var sanctityGroundOwned=sanctityGroundScene.TrySource(cue,out var sanctityGroundSource);
            if((p7TransitionOwned||wrothOrbOwned||firstOwned||p5FinaleOwned||deathOwned||wrathOwned||wardOwned||impactOwned||finaleOwned||sanctityOwned||sanctityGroundOwned)&&p7TransitionSource==null&&wrothOrbSource==null&&firstSource==null&&p5FinaleSource==null&&deathSource==null&&wrathSource==null&&wardSource==null&&impactSource==null&&finaleSource==null&&sanctitySource==null&&sanctityGroundSource==null)continue;
            var actor = p7TransitionSource ?? wrothOrbSource ?? firstSource ?? p5FinaleSource ?? deathSource ?? wrathSource ?? wardSource ?? impactSource ?? finaleSource ?? sanctitySource ?? sanctityGroundSource ?? hazardActors.Source(cue) ?? actors.GetValueOrDefault(cue.ActorKey ?? "");
            if (cue.SourceActorOID != 0 && actor?.BNpcBaseId != cue.SourceActorOID)
            {
                actor = eyeScene.Source(cue.SourceActorOID) ?? soulScene.Source(cue.SourceActorOID) ?? explicitSources.GetValueOrDefault((cue.ActorKey ?? "", cue.SourceActorOID));
                if (actor is { IsActive: false }) actor = null;
            }
            if (actor == null)
            {
                var oid = cue.SourceActorOID != 0 ? cue.SourceActorOID : DsrActorSources.Oid(cue.ActorKey);
                if (oid == 0) { var gap = $"Missing native source: {cue.ActorKey} / {cue.ActionId}"; if (!Encounter.CoverageGaps.Contains(gap)) Encounter.CoverageGaps.Add(gap); continue; }
                actor = world.SpawnEnemy(new EnemySpawnConfig(oid, NameId: DsrActorSources.NameId(oid), Level: 90,
                    Visibility: oid == 0x233C ? SpawnVisibility.InvisibleHelper : SpawnVisibility.Visible, EnemyList: EnemyListMode.Never,
                    Placement: new Placement(Position(cue.Position), cue.HasFacing ? cue.Facing : 0)));
                if (actor == null) { world.Fail("DSR helper allocation failed", true); continue; }
                emitters.Add(actor);
                if (cue.SourceActorOID != 0) explicitSources[(cue.ActorKey ?? "", cue.SourceActorOID)] = actor;
                var helper = actor;
                world.Events.Add(Math.Max(10, cue.Duration + 5), helper.Despawn);
            }
            if (cue.Kind == "CastCancel") { actor.CancelCast(CastCancelReason.Interrupted); continue; }
            if (cue.HasFacing) actor.TurnTo(cue.Facing);
            if (cue.Kind == "CastStart")
            {
                submittedCasts.Begin(cue, actor);
                actor.Cast(PresentedAction(cue, cue.Duration), Target(cue));
                if (cue.ActionId is 25543 or 27974 || cue.AssociatedHazard is { IsWildCharge: true } ||
                    Encounter.Phase == Rules.Phase.P1Knights && cue.ActionId is (25306 or 25307 or 25308 or 25309))
                {
                    cue.NativeCastAlreadyPresented = true;
                    if (cue.AssociatedHazard != null) cue.AssociatedHazard.NativeCastAlreadyPresented = true;
                }
            }
            else if (cue.Kind is "CastEnd" or "Resolve" or "Raidwide" or "AutoAttack")
            {
                actor.Cast(PresentedAction(cue, 0), Encounter.Phase == Rules.Phase.P1Knights && cue.ActionId is (25299 or 25303 or 25582) ? actor : Target(cue));
                firstTrioScene.AfterPresented(cue,Encounter,world);
                if(finaleOwned)strengthFinaleScene.OnPresented(cue,actor,world);
                if(sanctityOwned)sanctityRouteScene.OnPresented(cue,actor);
            }
        }
    }
    private CastTarget Target(Rules.Cue cue)
    {
        if (IsSourceSelfVisual(cue))
            return actors.GetValueOrDefault(cue.ActorKey ?? "");
        return Encounter.Phase==Rules.Phase.P7DragonKing&&p7TransitionScene.TryDestination(cue,out var p7Destination) ? p7Destination : firstTrioScene.TryDestination(cue,out var firstDestination) ? firstDestination : p5FinaleScene.TryDestination(cue,out var p5FinaleDestination) ? p5FinaleDestination : p5DeathScene.TryDestination(cue,out var deathDestination) ? deathDestination : p5WrathScene.TryDestination(cue,out var wrathDestination) ? wrathDestination : sanctityRouteScene.TryDestination(cue,out var destination) ? destination : Encounter.Phase == Rules.Phase.P2Thordan && cue.ActionId == 25299 ? Position(cue.Position) : cue.ActionId == 26822 ? soulScene.Actor("Alphinaud") : cue.TargetSlot >= 0 ? world.Party.Get(cue.TargetSlot) : Position(cue.Position);
    }
    private bool IsSourceSelfVisual(Rules.Cue cue) => Encounter.SourcePureHeart &&
        (Encounter.Phase == Rules.Phase.P1Knights && cue.ActionId == 25302 ||
         Encounter.Phase == Rules.Phase.P2Thordan && cue.ActionId == 25552);
    private EnemyAction PresentedAction(Rules.Cue cue, float castSeconds) => new((uint)cue.ActionId)
    {
        Cast = new() { CastSecondsOverride = cue.ActionId == 27544 || Encounter.Phase == Rules.Phase.P2Thordan && cue.ActionId is (25299 or 25570 or 25571) ? null : castSeconds, FaceTarget = !cue.HasFacing },
        Timing = new() { ResolveSnapshotOffset = Encounter.Phase == Rules.Phase.P1Knights && cue.Kind == "CastStart" &&
            cue.ActionId is (25306 or 25307 or 25308 or 25309) ? CastSpec.ActionEffectOffset : 0 },
        Area = new() { AdjustTargets = (_, _) => HitTargets(cue).ToArray() },
        Effects = Effects(cue),
        PrepareExternalResponse = context =>
        {
            (npcCombatResolver as IDsrEncounterIncomingResolver)?.PrepareEncounterIncoming(this, cue, context);
            p2Statuses.Prepare(ProfileSet, Encounter, cue, context);
        }
    };
    private IEnumerable<SimCharacter> HitTargets(Rules.Cue cue)
    {
        if (IsSourceSelfVisual(cue))
            return actors.GetValueOrDefault(cue.ActorKey ?? "") is { IsActive: true, Dead: false } selfVisual
                ? [selfVisual] : [];
        return DsrVisualHitEffect.HitSlots(Encounter, cue).Select(world.Party.Get).OfType<SimCharacter>()
            .Where(actor => cue.ActionId is not (26821 or 26822) || actor is { IsActive: true, Dead: false, Health: > 0 })
            .Concat(cue.Kind == "CastStart" && cue.ActionId is (26814 or 26819) &&
                actors.GetValueOrDefault(cue.ActorKey ?? "") is { IsActive: true, Dead: false, Proxy: { Exists: true, Health: > 0 } } self
                ? new SimCharacter[] { self } : Array.Empty<SimCharacter>())
            .Concat((cue.ResolvedActorKeys??Array.Empty<string>()).Select(key=>actors.GetValueOrDefault(key) ?? soulScene.Actor(key))
                .OfType<SimEnemy>().Where(actor=>actor.IsActive&&!actor.SpawnConfig.IsHostile&&!actor.Dead&&actor.Proxy is {Exists:true,Health:>0}))
            .Distinct();
    }
    private IReadOnlyList<IEnemyActionEffect> Effects(Rules.Cue cue)
    {
        var visual = new DsrVisualHitEffect(() => HitTargets(cue));
        if (Encounter.Phase == Rules.Phase.P4Eyes && cue.ActionId is 26821 or 26822)
            return [visual, EnemyActionEffects.ApplyStatus((ushort)(cue.ActionId == 26821 ? 2748 : 2749), Rules.SoulRules.Duration)];
        if (Encounter.Phase != Rules.Phase.P4Eyes || cue.ActionId is not (26815 or 26817 or 26820)) return [visual];
        if (!Encounter.CoverageGaps.Contains(DsrEyeFeedbackEffect.CoverageGap))
            Encounter.CoverageGaps.Add(DsrEyeFeedbackEffect.CoverageGap);
        return [visual, new DsrEyeFeedbackEffect(world, world.DamageContext,
            () => actors.GetValueOrDefault("LeftEyeP4"), result =>
            {
                if (eyeFeedback.Count == 64) eyeFeedback.RemoveAt(0);
                eyeFeedback.Add(result);
            })];
    }
    public void OnDamageApplied(DamageApplied damage)
    {
        if (Encounter == null || Encounter.Phase != Rules.Phase.P4Eyes || damage.Context != world.DamageContext ||
            damage.Context.Phase != CurrentPhaseId || damage.ActualDelta == 0 ||
            !world.Party.AllMembers().Any(member => ReferenceEquals(member, damage.Target.Actor)) ||
            damage.Target.Actor.Proxy is not { Exists: true } proxy || proxy.EntityId != damage.Target.EntityId ||
            proxy.GameObjectId.Id != damage.Target.GameObjectId) return;
        var red = damage.TargetStatuses.Contains((ushort)2775);
        var blue = damage.TargetStatuses.Contains((ushort)2776);
        if (red != blue)
            EyeDamageObserved?.Invoke(new(damage.Target.EntityId, damage.ActualDelta, red ? "LeftEyeP4" : "RightEyeP4", blue,
                damage.ActionId, damage.Source, damage.ExecutionId, damage.Context));
    }

    public void OnPlayerAction(PlayerAction action)
    {
        if (Encounter == null || action.Step != PlayerActionStep.Resolved || action.ActionType != FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action) return;
        var slot = (int)world.Party.PlayerRole;
        if (npcCombatResolver?.OwnsRequiredActions != true && action.ActionId is 7538 or 7551 && actors.TryGetValue("SerAdelphel", out var knight) && knight.GameObjectId == action.TargetId)
            Encounter.Interrupt(slot);
        if (action.ActionId is 199 or 4240 or 4241 or 17105 && slot < 2)
            Encounter.TankLimitBreak(slot);
    }
    public void OnStatusAdded(StatusAdded added)
    {
        var p2Status = Encounter?.SourcePureHeart == true && Encounter.Phase == Rules.Phase.P2Thordan &&
            added.StatusId == Rules.DsrP2Statuses.SlashingResistanceDown;
        if (!p2Status && (Encounter?.Phase != Rules.Phase.P4Eyes || added.StatusId is not (2748 or 2749))) return;
        var slot = Enumerable.Range(0, 8).FirstOrDefault(index => ReferenceEquals(world.Party.Get(index), added.Holder), -1);
        if (slot >= 0 && added.Holder.FindStatus(added.StatusId) is { } status)
            Encounter.ObserveStatus(slot, added.StatusId, added.Stacks, status.RemainingTime);
    }
    public void OnStatusLost(StatusLost lost)
    {
        var p2Status = Encounter?.SourcePureHeart == true && Encounter.Phase == Rules.Phase.P2Thordan &&
            lost.StatusId == Rules.DsrP2Statuses.SlashingResistanceDown;
        if (!p2Status && (Encounter?.Phase != Rules.Phase.P4Eyes || lost.StatusId is not (2748 or 2749))) return;
        var slot = Enumerable.Range(0, 8).FirstOrDefault(index => ReferenceEquals(world.Party.Get(index), lost.Holder), -1);
        if (slot >= 0) Encounter.ObserveStatus(slot, lost.StatusId, 0, 0);
    }
    public void ObserveSuccessfulAction(SimCharacter source, SimCharacter target, uint actionId)
    {
        if (actionId is not (7533 or 7538 or 7551) || Encounter == null || source is not { IsActive: true, Dead: false, Proxy.Exists: true, Health: > 0 } ||
            target is not SimEnemy { IsActive: true, Targetable: true, SpawnConfig.IsHostile: true, Proxy.Exists: true, Health: > 0 }) return;
        var slot = Enumerable.Range(0, 8).FirstOrDefault(index => ReferenceEquals(world.Party.Get(index), source), -1);
        var key = actors.FirstOrDefault(pair => ReferenceEquals(pair.Value, target)).Key;
        if (slot < 0 || key == null) return;
        if (actionId == 7533 && slot < 2 && source.Proxy.ClassJob is 19 or 21 or 32 or 37) Encounter.Provoke(slot, key);
        else if (key == "SerAdelphel" && (actionId == 7538 && source.Proxy.ClassJob is 19 or 21 or 32 or 37 ||
            actionId == 7551 && source.Proxy.ClassJob is 23 or 31 or 38)) Encounter.Interrupt(slot);
    }
    private static Vector3 Position(Rules.Vec2 position) => new(position.X, 0, position.Y);
}






