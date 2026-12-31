using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using static AnoMech.Scenarios.Dsr.DsrArena;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

public sealed record DsrEyeDamageObservation(uint TargetEntityId, uint ObservedDamage, string EyeActorKey, bool HealsEye,
    uint ActionId, DamageActorIdentity? DamageSource, Guid? ExecutionId, DamageEventContext Context);

public sealed class DsrScenario : IScenario
{
    public event Action<DsrEyeDamageObservation>? EyeDamageObserved;
    private readonly IPartyCombatResolver? npcCombatResolver;
    private DsrNpcCombat? npcCombat;
    private readonly DsrStart start;
    private readonly Rules.SanctityRouteProfile sanctityProfile;
    private readonly Rules.WrathProfile wrathProfile;
    private readonly Rules.SoulTetherProfile soulProfile;
    private readonly Rules.WrothFlameProfile wrothProfile;
    private readonly Func<bool> protectedPractice;
    private readonly Dictionary<int, (uint EntityId, Rules.Vec2 Position)> observedPositions = new();
    private readonly DsrEnvironmentPresentation environment = new();
    private readonly DsrPhaseEnvironment phaseEnvironment = new();
    private readonly DsrMechanicAi ai = new();
    private readonly List<DsrEyeFeedbackResult> eyeFeedback = new();
    internal IReadOnlyList<DsrEyeFeedbackResult> EyeFeedback => eyeFeedback;
    private SimWorld world = null!;
    private int failureIndex;
    private bool useAi;
    private long observedFrames;
    private float lastFrameDelta;
    private float? minimumFrameDelta, maximumFrameDelta;
    public Rules.DsrEncounter Encounter { get; private set; } = null!;
    internal DsrSceneSet Scenes { get; } = new();
    private readonly DsrActorRoster roster = new();
    private DsrCuePresenter cues = null!;
    private IReadOnlyDictionary<string, SimEnemy> Actors => roster.Actors;

    public object P5FirstTrioSceneSnapshot => Scenes.FirstTrio.Capture();
    public object BossAutoAttackSceneSnapshot => Scenes.BossAutoAttack.Capture();
    public object HyperdimensionalSceneSnapshot => Scenes.Hyperdimensional.Capture();
    public object MornAfahTowerSceneSnapshot => Scenes.MornAfahTower.Capture();
    public object AkhMornTowerSceneSnapshot => Scenes.AkhMornTower.Capture();
    public object CounterGeirskogulSceneSnapshot => Scenes.CounterGeirskogul.Capture(Encounter);
    public object BroadSwingSceneSnapshot => Scenes.BroadSwing.Capture();
    public object PlanarPrisonSceneSnapshot => Scenes.PlanarPrison.Capture();
    public object SkyblindSceneSnapshot => Scenes.Skyblind.Capture();
    public object PureHeartSpearSceneSnapshot => Scenes.PureHeartSpear.Capture();
    public object WrothSourceSceneSnapshot => Scenes.WrothSource.Capture();
    public object SoulTetherSceneSnapshot => Scenes.SoulTether.Capture(Encounter);
    public object P7TransitionSceneSnapshot => Scenes.P7Transition.Capture();
    public object RescuePresentation => Scenes.RescuePresentation.Capture(Actors, FriendlyCombatActors);
    public object EyeSceneSnapshot => Scenes.Eye.Capture();
    public object UltimateEndSceneSnapshot => Scenes.UltimateEnd.Capture();
    public object WardSceneSnapshot => Scenes.Ward.Capture();
    public object HeavyImpactSceneSnapshot => Scenes.HeavyImpact.Capture();
    public object StrengthFinaleSceneSnapshot => Scenes.StrengthFinale.Capture();
    public object SanctityIntroSceneSnapshot => Scenes.SanctityIntro.Capture();
    public object SanctityRouteSceneSnapshot => Scenes.SanctityRoute.Capture();
    public object SanctityGroundSceneSnapshot => Scenes.SanctityGround.Capture();
    public object SanctityCometSceneSnapshot => Scenes.SanctityComet.Capture();
    public object SanctityPuddleSceneSnapshot => Scenes.SanctityPuddle.Capture();
    public object P5OpeningSceneSnapshot => Scenes.P5Opening.Capture();
    public object P5WrathSceneSnapshot => Scenes.P5Wrath.Capture();
    public object P5SalvationSceneSnapshot => Scenes.P5Salvation.Capture();
    public object P5DeathSceneSnapshot => Scenes.P5Death.Capture();
    public object P5FinaleSceneSnapshot => Scenes.P5Finale.Capture();
    public object P6WrothOrbsSnapshot => Scenes.HazardActors.CaptureWroth();

    public object? ChainSnapshot => Encounter == null ? null : new
    {
        Phase = Encounter.Phase.ToString(), Route = CurrentRouteId,
        Configuration = new
        {
            Collection = ProfileSet.ToString(),
            Sanctity = Encounter.SanctityProfile.ToString(),
            Soul = Encounter.SoulProfile.ToString(),
            Wrath = Encounter.WrathProfile.ToString(),
            Wroth = Encounter.WrothProfile.ToString(),
            Encounter.SourcePureHeart,
            Calibrated = false
        },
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
        => Encounter == null ? CombatDamageAdmissionDecision.Allowed : DsrEyeDamageAdmission.Quote(world, Encounter, Actors, source, target, action, category);
    public IReadOnlyList<SimEnemy> FriendlyCombatActors => Encounter?.Phase == Rules.Phase.P4Rescue
        ? Actors.Values.Where(actor => actor.IsActive && !actor.SpawnConfig.IsHostile && actor.Targetable &&
            !actor.Dead && actor.Proxy is { Exists: true, Health: > 0 }).ToArray()
        : Array.Empty<SimEnemy>();
    public string CurrentPhaseId => Encounter == null ? start.ToString() : ((DsrStart)Encounter.Phase).ToString();
    public DsrProfileSet ProfileSet { get; }
    public string CurrentRouteId => ProfileSet == DsrProfileSet.PinnedDevelopment
        ? CurrentPhaseId + ":PinnedDevelopment"
        : CurrentPhaseId switch
        {
            nameof(DsrStart.P6Dragons) when wrothProfile == Rules.WrothFlameProfile.PinnedWrothFlames => "P6Dragons:PinnedWrothFlames",
            nameof(DsrStart.P3Nidhogg) when soulProfile == Rules.SoulTetherProfile.PinnedSoulTether => "P3Nidhogg:PinnedSoulTether",
            nameof(DsrStart.P2Thordan) when sanctityProfile == Rules.SanctityRouteProfile.PinnedAsuRoutes => "P2Thordan:PinnedAsuRoutes",
            nameof(DsrStart.P5Thordan) when wrathProfile == Rules.WrathProfile.PinnedFirstTrio => "P5Thordan:PinnedFirstTrio",
            var phase => phase
        };
    public string Name => ProfileSet == DsrProfileSet.PinnedDevelopment
        ? "Continuous DSR · PinnedDevelopment (uncalibrated development)"
        : "Continuous DSR (uncalibrated development)";
    public IPhase Phase { get; }
    public IReadOnlyList<IScenarioAi> AiStrats => [ai];
    public bool SupportsSolo => true;

    public DsrScenario(DsrStart start, Func<bool>? protectedPractice = null, IPartyCombatResolver? npcCombatResolver = null,
        Rules.SanctityRouteProfile sanctityProfile = Rules.SanctityRouteProfile.LegacyPractice,
        Rules.WrathProfile wrathProfile = Rules.WrathProfile.LegacyPractice,
        Rules.SoulTetherProfile soulProfile = Rules.SoulTetherProfile.LegacyPractice,
        Rules.WrothFlameProfile wrothProfile = Rules.WrothFlameProfile.LegacyPractice,
        DsrProfileSet profileSet = DsrProfileSet.Independent)
    {
        if (!Enum.IsDefined(profileSet)) throw new ArgumentOutOfRangeException(nameof(profileSet));
        ProfileSet = profileSet;
        if (profileSet == DsrProfileSet.PinnedDevelopment)
        {
            sanctityProfile = Rules.SanctityRouteProfile.PinnedAsuRoutes;
            soulProfile = Rules.SoulTetherProfile.PinnedSoulTether;
            wrathProfile = Rules.WrathProfile.PinnedFirstTrio;
            wrothProfile = Rules.WrothFlameProfile.PinnedWrothFlames;
        }
        if (!Enum.IsDefined(wrothProfile)) throw new ArgumentOutOfRangeException(nameof(wrothProfile));
        if (!Enum.IsDefined(soulProfile)) throw new ArgumentOutOfRangeException(nameof(soulProfile));
        if (!Enum.IsDefined(sanctityProfile)) throw new ArgumentOutOfRangeException(nameof(sanctityProfile));
        if (!Enum.IsDefined(wrathProfile)) throw new ArgumentOutOfRangeException(nameof(wrathProfile));
        this.wrothProfile = wrothProfile;
        this.soulProfile = soulProfile;
        this.wrathProfile = wrathProfile;
        this.sanctityProfile = sanctityProfile;
        this.npcCombatResolver = npcCombatResolver;
        this.protectedPractice = protectedPractice ?? (() => false);
        this.start = start;
        Phase = DsrPhaseEnvironment.InitialPhase(start);
    }

    public void Run(SimWorld world, int? selectedAi)
    {
        ResetPhase(world, continuing: false);
        this.world = world;
        observedPositions.Clear();
        eyeFeedback.Clear();
        observedFrames = 0;
        lastFrameDelta = 0;
        minimumFrameDelta = maximumFrameDelta = null;
        ai.ClearSnapshot();
        useAi = selectedAi.HasValue;
        npcCombat = npcCombatResolver is { } resolver ? new DsrNpcCombat(resolver, ObserveSuccessfulAction) : null;
        Encounter = new Rules.DsrEncounter(world.Rng.Next(int.MaxValue), sanctityProfile: sanctityProfile,
            wrathProfile: wrathProfile, soulProfile: soulProfile, wrothProfile: wrothProfile,
            sourcePureHeart: ProfileSet == DsrProfileSet.PinnedDevelopment)
        {
            TrainingAssist = false,
            EnableNominalAutoAttacks = false,
            EnableNominalRescueDamage = false,
            EnableContactEyeOrbs = true
        };
        Encounter.SelectPhase((Rules.Phase)start);
        Encounter.SetPaused(false);
        Encounter.JobProtection = slot => world.Party.Get(slot) is { } actor && IncomingDamage.HasSelfProtection(actor);
        Encounter.ConfirmedKnockbackImmunity = slot => world.Party.Get(slot)?.HasConfirmedKnockbackImmunity == true;
        cues = new DsrCuePresenter(Encounter, world, Scenes, roster, PrepareIncoming, RecordEyeFeedback);
        world.SetDamageContext(CurrentPhaseId);
        npcCombatResolver?.ConfigurePartyAtStart(world);
        phaseEnvironment.Begin(world, Encounter.Phase, false);
        world.Party.LimitBreak.ConfigureReferencePassive(world.Party.FilledSlots()
            .Select(slot => new LimitBreakPartyMember(slot.member is SimPartyNpc npc ? npc.ClassJob : slot.member.Proxy?.ClassJob ?? 0, slot.role)));
        roster.Sync(Encounter, world, cues.NextCue);
        KeepPending();
    }

    private void KeepPending()
    {
        if (!Encounter.Cleared) world.Events.Add(0.5f, KeepPending);
    }

    public void Tick(float delta, float elapsed)
    {
        ObserveParty(delta);
        Scenes.RescuePresentation.Update();
        world.Party.LimitBreak.AdvanceReferencePassive(elapsed, !Encounter.Paused && !Encounter.Failed && !Encounter.Cleared);
        Scenes.StrengthFinale.ObserveStrengthSources(Encounter);
        roster.ObserveHealth(Encounter);
        Scenes.ObserveSources(Encounter);
        Encounter.Advance(delta);
        UpdateEnvironment();
        PresentFrame();
        if (useAi)
        {
            ai.Update(Encounter, world, npcCombat?.CombatGoals, npcCombatResolver?.OwnsRequiredActions == true);
            npcCombat?.Update(Encounter, world, Actors);
        }
        ReportFailures();
        if (Encounter.PhaseComplete) FinishPhase();
    }

    private void ObserveParty(float delta)
    {
        observedFrames++;
        lastFrameDelta = delta;
        if (float.IsFinite(delta) && delta > 0)
        {
            minimumFrameDelta = MathF.Min(minimumFrameDelta ?? delta, delta);
            maximumFrameDelta = MathF.Max(maximumFrameDelta ?? delta, delta);
        }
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
    }

    private void UpdateEnvironment()
    {
        var eyePlan = DsrEnvironmentPresentation.Plan(Encounter);
        if (eyePlan == null || Encounter.Time >= eyePlan.ResolveAt)
            environment.TryClear(world.Map.AddEffect);
        else environment.TryShow(Encounter, world.Map.AddEffect);

        for (int slot = 0; slot < 8; slot++)
        {
            var native = world.Party.Get(slot);
            if (native == null) continue;
            var displacement = Position(Encounter.Party[slot].Position) - native.Position;
            displacement.Y = 0;
            if (displacement.LengthSquared() > .01f)
                native.Push(MathF.Atan2(displacement.X, displacement.Z), displacement.Length(), .5f);
        }
    }

    private void PresentFrame()
    {
        roster.Sync(Encounter, world, cues.NextCue);
        Scenes.Update(Encounter, world, Actors);
        var placeBeforeCues = Encounter.SourcePureHeart && Encounter.Phase == Rules.Phase.P1Knights;
        if (placeBeforeCues) Scenes.Presentation.Update(Encounter, world, Actors);
        cues.Present();
        if (!placeBeforeCues) Scenes.Presentation.Update(Encounter, world, Actors);
        Scenes.BossAutoAttack.Update(Encounter, world, Actors);
    }

    private void ReportFailures()
    {
        while (failureIndex < Encounter.Failures.Count)
        {
            var failure = Encounter.Failures[failureIndex++];
            if (failure.Slot >= 0 && !Encounter.ProtectedPractice)
                world.Party.Get(failure.Slot)?.Die(0, failure.Reason);
            world.Fail(failure.Reason, freeze: !Encounter.ProtectedPractice);
        }
    }

    private void FinishPhase()
    {
        if (Encounter.Phase == Rules.Phase.P4Eyes)
        {
            Scenes.Soul.Clear(world);
            foreach (var member in Encounter.Party)
            {
                Encounter.ObserveStatus(member.Slot, 2748, 0, 0);
                Encounter.ObserveStatus(member.Slot, 2749, 0, 0);
            }
        }
        if (!Encounter.ContinuePhasePreservingParty()) return;
        ResetPhase(world, continuing: true);
        world.SetDamageContext(CurrentPhaseId);
        phaseEnvironment.Begin(world, Encounter.Phase, true);
        roster.Sync(Encounter, world, cues.NextCue);
    }

    private void ResetPhase(SimWorld world, bool continuing)
    {
        var cleanup = new CleanupSteps();
        Scenes.Clear(cleanup, world, continuing);
        cleanup.Run(() => environment.TryClear(world.Map.AddEffect));
        if (continuing) cleanup.Run(() => Scenes.Presentation.Clear(world));
        Scenes.ClearEffects(cleanup);
        if (!continuing) cleanup.Run(() => Scenes.Presentation.Clear(world));
        roster.Reset(cleanup, continuing ? Scenes.RescuePresentation : null);
        cues?.Reset();
        failureIndex = 0;
        cleanup.ThrowIfFailed();
    }

    public void OnRunEnd(SimWorld world)
    {
        var cleanup = new CleanupSteps();
        Scenes.Clear(cleanup, world, continuing: false);
        Scenes.ClearEffects(cleanup);
        cleanup.Run(() => world.SetDamageContext(""));
        cleanup.Run(() => phaseEnvironment.End(world));
        cleanup.Run(() => environment.TryClear(world.Map.AddEffect));
        cleanup.ThrowIfFailed();
    }

    private void PrepareIncoming(Rules.Cue cue, EnemyActionContext context)
    {
        (npcCombatResolver as IDsrEncounterIncomingResolver)?.PrepareEncounterIncoming(this, cue, context);
        Scenes.P2Statuses.Prepare(ProfileSet, Encounter, cue, context);
    }

    private void RecordEyeFeedback(DsrEyeFeedbackResult result)
    {
        if (eyeFeedback.Count == 64) eyeFeedback.RemoveAt(0);
        eyeFeedback.Add(result);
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
        if (npcCombatResolver?.OwnsRequiredActions != true && action.ActionId is 7538 or 7551 && Actors.TryGetValue("SerAdelphel", out var knight) && knight.GameObjectId == action.TargetId)
            Encounter.Interrupt(slot);
        if (action.ActionId is 199 or 4240 or 4241 or 17105 && slot < 2)
            Encounter.TankLimitBreak(slot);
    }
    public void OnStatusAdded(StatusAdded added)
    {
        if (Encounter is not { } encounter || !TracksStatus(encounter, added.StatusId)) return;
        var slot = PartySlot(added.Holder);
        if (slot >= 0 && added.Holder.FindStatus(added.StatusId) is { } status)
            encounter.ObserveStatus(slot, added.StatusId, added.Stacks, status.RemainingTime);
    }

    public void OnStatusLost(StatusLost lost)
    {
        if (Encounter is not { } encounter || !TracksStatus(encounter, lost.StatusId)) return;
        var slot = PartySlot(lost.Holder);
        if (slot >= 0) encounter.ObserveStatus(slot, lost.StatusId, 0, 0);
    }

    private static bool TracksStatus(Rules.DsrEncounter encounter, uint status) => encounter.Phase switch
    {
        Rules.Phase.P2Thordan => encounter.SourcePureHeart && status == Rules.DsrP2Statuses.SlashingResistanceDown,
        Rules.Phase.P4Eyes => status is 2748 or 2749,
        _ => false,
    };

    private int PartySlot(SimCharacter member)
    {
        for (var index = 0; index < 8; index++)
            if (ReferenceEquals(world.Party.Get(index), member)) return index;
        return -1;
    }

    public void ObserveSuccessfulAction(SimCharacter source, SimCharacter target, uint actionId)
    {
        if (actionId is not (7533 or 7538 or 7551) || Encounter == null || source is not { IsActive: true, Dead: false, Proxy.Exists: true, Health: > 0 } ||
            target is not SimEnemy { IsActive: true, Targetable: true, SpawnConfig.IsHostile: true, Proxy.Exists: true, Health: > 0 }) return;
        var slot = PartySlot(source);
        var key = Actors.FirstOrDefault(pair => ReferenceEquals(pair.Value, target)).Key;
        if (slot < 0 || key == null) return;
        if (actionId == 7533 && slot < 2 && source.Proxy.ClassJob is 19 or 21 or 32 or 37) Encounter.Provoke(slot, key);
        else if (key == "SerAdelphel" && (actionId == 7538 && source.Proxy.ClassJob is 19 or 21 or 32 or 37 ||
            actionId == 7551 && source.Proxy.ClassJob is 23 or 31 or 38)) Encounter.Interrupt(slot);
    }
}
