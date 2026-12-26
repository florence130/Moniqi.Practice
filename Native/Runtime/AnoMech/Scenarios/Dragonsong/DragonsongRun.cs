using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Map;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using AnoMech.Scenarios.Dragonsong.P4Eyes;
using AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Dragonsong;

public class DragonsongRun : IScenario, IPartyEnmityControl, IEncounterLimitBreak
{
    private readonly string label;
    private readonly IReadOnlyList<IScenario> blocks;
    private int index;
    private int? selectedAi;
    private float blockStarted;
    private float phaseStarted;
    private float? quietSince;
    private bool ended;
    private bool blockRunning;
    private bool transitioning;
    private bool finalVictory;
    private bool openingGaugeStarted;
    internal bool ShowingVictory => !ended && transitioning && !finalVictory && Current.Phase == DragonsongZone.DragonKing && progression is { Defeated: true };
    private SimWorld world = null!;
    private EventScheduler.Scope? blockScope;
    private DragonsongPhaseActors? phaseActors;
    // The starting block's boss HP, kept until the first phase change (EntryHealth).
    private IReadOnlyDictionary<uint, float>? entryHealth;
    private DragonsongProgression? progression;
    private DragonsongLimitBreak? limitBreak;
    public IScenario Current => blocks[index];
    // Only the numerical Holy Meteor window uses the shared ground-targeted
    // limit break handler. Rescue and the final melee LB keep their own gates.
    bool IEncounterLimitBreak.OwnsLimitBreak => !ended && blockRunning && !transitioning &&
        Current is DragonsongP5DeathOfTheHeavensScenario && DragonsongFight.Of(world)?.MeteorStrategy != null;
    LimitBreakAim? IEncounterLimitBreak.AssignedLimitBreak(SimCharacter actor) =>
        DragonsongFight.Of(world)?.MeteorStrategy?.AssignedLimitBreak(world, actor);
    IReadOnlyList<SimEnemy> IEncounterLimitBreak.LimitBreakTargets(SimCharacter actor) =>
        Current is DragonsongP5DeathOfTheHeavensScenario phase ? phase.LivingMeteors() : [];
    uint IEncounterLimitBreak.LimitBreakDamage(uint action, SimEnemy target) => DragonsongLimitBreak.Damage(action);
    float IEncounterLimitBreak.CasterLimitBreakDelay(uint action) => DragonsongLimitBreak.CasterDelay(action);
    // The active block pairs the release with its resolved targets in event order.
    void IEncounterLimitBreak.LimitBreakReleased(ActionReleased release, int level) { }

    private DragonsongTarget[]? targetPins;
    internal DragonsongTargetPlan? Targets { get; private set; }

    internal void ConfigureTargets(DragonsongTarget[]? pins) =>
        targetPins = pins?.Select(pin => pin.Copy()).ToArray();

    void IPartyEnmityControl.SetEnmityHolder(SimEnemy enemy, SimCharacter member)
        => DragonsongFight.Of(world)?.SetHolder(enemy, member);

    // Both scripted tanks get stance weighting. The off tank cannot undo a
    // deliberate swap on the next damage tick. Manual stance, Shirk and Provoke
    // remain independent inputs.
    bool IPartyEnmityControl.CanTakeLead(SimEnemy enemy, SimCharacter member, ThreatChange change) =>
        !(Current.Phase == DragonsongZone.Thordan && enemy.BNpcBaseId == BNpcBaseId.KingThordan ||
          Current.Phase == DragonsongZone.DragonKing && enemy.BNpcBaseId == BNpcBaseId.DragonKingThordan) ||
        change != ThreatChange.Damage && member is ISimPartyMember seat && seat.Role.IsTank();

    SimCharacter? IPartyEnmitySource.EnmityHolder(SimEnemy enemy)
    {
        if (ended || transitioning || DragonsongFight.Of(world) is not
            { P1Preparing: false, P2Preparing: false, OpeningPrecast: false } fight) return null;
        SimCharacter? assigned;
        if (Current is P1Knights.DragonsongP1KnightsScenario knights)
        {
            assigned = knights.Holder(enemy);
            if (assigned == null) return null;
        }
        else
        {
            if (!DragonsongPhaseActors.Owns(world, enemy)) return null;
            // Use the opening swing assignment until the first Hold tick. Tank() writes the holder.
            assigned = world.Party.Get(enemy.BNpcBaseId is DragonsongConstants.BNpcBaseId.LeftEye or DragonsongConstants.BNpcBaseId.HraesvelgrP6
                ? PartyRole.OffTank : PartyRole.MainTank);
        }
        return fight.ResolveHolder(world, enemy, assigned);
    }
    internal IScenario Opening => blocks[0];

    IReadOnlyList<EnemySpawnConfig> IScenario.OpeningEnemies(SimWorld arena)
    {
        var numerical = this is Multiplayer.RoomDragonsongCombatRun ||
            this is not Multiplayer.RoomDragonsongRun && Plugin.Config.DragonsongRealDamage;
        var fractions = this is DragonsongRunFrom || UseEntryHealth ? EntryHealth(Opening) : null;
        EnemySpawnConfig Boss(uint id, uint name, Vector3 position, float facing)
        {
            var maximum = numerical ? DragonsongNumbers.MaxHealth(id) : null;
            var initial = id == BNpcBaseId.RightEye ? maximum / 2 :
                maximum is { } hp && fractions?.TryGetValue(id, out var fraction) == true
                    ? Math.Max(1u, (uint)(hp * fraction)) : maximum;
            return new(id, name, Level, Targetable: true, Placement: new(position, facing),
                MaxHealth: maximum, InitialHealth: initial);
        }
        if (Opening.Phase == DragonsongZone.Thordan)
            return [Boss(BNpcBaseId.KingThordan, BNpcNameId.KingThordan, Vector3.Zero, MathF.PI)];
        if (Opening.Phase == DragonsongZone.ThordanReturns)
            return [Boss(BNpcBaseId.KingThordanP5, BNpcNameId.KingThordan, Vector3.Zero, 0)];
        return Opening switch
        {
            P1Knights.DragonsongP1KnightsScenario =>
                [Boss(BNpcBaseId.SerAdelphel, BNpcNameId.SerAdelphel, new(-5, 0, 0), MathF.PI),
                 Boss(BNpcBaseId.SerGrinnaux, BNpcNameId.SerGrinnaux, new(5, 0, 0), MathF.PI)],
            P1PureOfHeart.DragonsongPureOfHeartScenarioBase =>
                [Boss(BNpcBaseId.SerCharibert, BNpcNameId.SerCharibert, P1PureOfHeart.DragonsongP1PureOfHeartState.Charibert, MathF.PI / 2)],
            DragonsongP3DiveFromGraceScenario => [Boss(BNpcBaseId.Nidhogg, BNpcNameId.Nidhogg, Vector3.Zero, 0)],
            DragonsongP4EyesScenario =>
                [Boss(BNpcBaseId.LeftEye, BNpcNameId.LeftEye, new(DragonsongP4EyesScenario.EnterOffset, 0, 0), -MathF.PI / 2),
                 Boss(BNpcBaseId.RightEye, BNpcNameId.RightEye, new(-DragonsongP4EyesScenario.EnterOffset, 0, 0), MathF.PI / 2)],
            DragonsongP6ScenarioBase =>
                [Boss(BNpcBaseId.NidhoggP6, BNpcNameId.Nidhogg, DragonsongP6State.Nidhogg, MathF.PI / 2),
                 Boss(BNpcBaseId.HraesvelgrP6, BNpcNameId.Hraesvelgr, DragonsongP6State.Hraesvelgr, -MathF.PI / 2)],
            P7DragonKing.DragonsongP7Scenario => [Boss(BNpcBaseId.DragonKingThordan, BNpcNameId.DragonKingThordan, Vector3.Zero, 0)],
            _ => []
        };
    }

    // Direct phase entries have a seated party and staged actors but no combat clock yet.
    // Use only known opening geometry. No encounter RNG or damage admission runs here.
    internal void StageCountdown(SimWorld arena)
    {
        foreach (var (role, member) in arena.Party.FilledSlots())
        {
            if (!MeleeApproach.CloseRange(member)) continue;
            System.Numerics.Vector3? point = Opening switch
            {
                DragonsongP3DiveFromGraceScenario => new(0, 0, role == PartyRole.MainTank ? -6.5f : 4f),
                DragonsongP6WyrmsbreathScenario => DragonsongP6MoguAi.WyrmsbreathHoldingSpot(arena.Party.SwapJobSeat(role), true),
                P5WrathOfTheHeavens.DragonsongP5WrathOfTheHeavensScenario => System.Numerics.Vector3.Zero,
                P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardScenario =>
                    P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardMoguAi.OpeningSpot(role, PartyRole.MainTank),
                _ => null
            };
            if (point.HasValue) MeleeApproach.Stage(arena, member, point.Value);
        }
    }
    // The peer receives actors and director updates from the host. Only its presentation cursor advances here.
    internal bool FollowPhase(string phase, SimWorld presentation)
    {
        if (Current.Phase.Name == phase) return false;
        for (var next = index + 1; next < blocks.Count; next++)
            if (blocks[next].Phase.Name == phase)
            {
                SelectBlock(next, presentation);
                return true;
            }
        return false;
    }

    private void SelectBlock(int next, SimWorld presentation)
    {
        var previous = Current.Phase;
        index = next;
        if (previous != Current.Phase) presentation.Waymarks.Prepare(Current.Phase);
    }
    internal bool PreparingThordan => Current.Phase == DragonsongZone.PureOfHeart && index + 1 < blocks.Count &&
        blocks[index + 1] is P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardScenario;
    internal void ConfigureOpeningPrecasts(bool enabled)
    {
        foreach (var opening in blocks.OfType<P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardScenario>()) opening.UsePrecast = enabled;
    }
    internal event Action<IPhase>? PhaseReached;
    internal void EnableOpeningCountdown()
    {
        if (Opening is P1Knights.DragonsongP1KnightsScenario knights) knights.CountdownEnabled = true;
        if (Opening is P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardScenario { FromIntermission: true } thordan)
            thordan.CountdownEnabled = true;
    }
    bool IScenario.IncludesPullCountdown => HasOpeningCountdown;
    private bool HasOpeningCountdown => Opening is P1Knights.DragonsongP1KnightsScenario { CountdownEnabled: true }
        or P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardScenario { CountdownEnabled: true };
    public string Name => $"连续练习 {label} · " + Current.Name;
    public IPhase Phase => Current.Phase;
    public float BgmSecondsAtStart => HasOpeningCountdown ? -PullCountdown.Duration(world) : Opening.BgmSecondsAtStart;
    public bool SupportsSolo => true;
    public IReadOnlyList<IScenarioAi> AiStrats => Current.AiStrats;
    public int BlockIndex => index;
    internal bool FinalVictory => finalVictory;
    public bool FreezeOnPartyDeath => Current.FreezeOnPartyDeath;
    public bool CanComplete => finalVictory || !transitioning && progression is null && index == blocks.Count - 1 && Current.CanComplete;

    // UNVERIFIED native playback clock; the retained HP-zero-to-Chorus cohort bounds this handoff.
    internal const float PhaseTwoInterlude = 6.9f;
    // ACT 19:08:56.481 Nidhogg defeat, 19:09:08.824 both Teleport Eye releases.
    internal const float PhaseThreeInterlude = 12.343f;
    internal const float PhaseFourDeathDelay = 2.05f;
    internal const float RescueOpeningOffset = 14.03f;
    internal const float PhaseFiveTargetableDelay = 10.28f;
    internal const float FinalVictoryDelay = SimEnemy.DefaultCorpseFadeDelay + 2f;

    public DragonsongRun() : this(ScenarioCatalog.Create().Scenarios
        .Where(s => s.Phase.Zone == DragonsongZone.Instance)
        .ToArray()) { }

    internal DragonsongRun(IReadOnlyList<IScenario> sequence) : this("P1–P7", sequence) { }

    protected DragonsongRun(string label, IReadOnlyList<IScenario> sequence, bool fullThordanOpening = false)
    {
        this.label = label;
        blocks = sequence;
        if (fullThordanOpening || sequence.Any(s => s.Phase == DragonsongZone.PureOfHeart))
            foreach (var opening in sequence.OfType<P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardScenario>())
                opening.FromIntermission = true;
    }

    protected bool UseEntryHealth { get; init; }

    public void Run(SimWorld world, int? ai)
    {
        if (blockRunning) RetireBlock();
        blockScope?.Dispose();
        ReleasePhaseState();
        this.world = world;
        if (!DragonsongTargeting.TryCreate(targetPins, out var targets, out var error,
                group => world.Rng.Fork("dsr-targets-" + group).Next))
            throw new InvalidOperationException(error);
        Targets = targets;
        index = 0;
        selectedAi = ai;
        entryHealth = (this is DragonsongRunFrom || UseEntryHealth) ? EntryHealth(blocks[0]) : null;
        ended = false;
        transitioning = false;
        finalVictory = false;
        quietSince = null;
        openingGaugeStarted = false;
        phaseStarted = world.Events.Elapsed - Current.BgmSecondsAtStart;
        limitBreak = DragonsongFight.Of(world) != null ? new DragonsongLimitBreak(world) : null;
        Begin();
    }

    // A console run (DragonsongRunFrom) that starts inside a phase meets its boss with the HP it has there in the three FFLogs kills
    // (Sources/DSR/FFLogs, medians at the block's phase time), not a fresh one: from Sanctity II a full-HP
    // Thordan reached the P2 enrage (game run 2026-11-13). Fractions of max HP.
    private static IReadOnlyDictionary<uint, float>? EntryHealth(IScenario first) => first switch
    {
        // Strength of the Ward opens 5.6s into P2 (8.6s - IntroLead); the kills had Thordan at 7.244M, 7.180M,
        // 7.151M of 7.439M then. Starting full lost the raid that much before the bots' cold opener.
        P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardScenario { FromIntermission: false } => new Dictionary<uint, float> { [DragonsongConstants.BNpcBaseId.KingThordan] = .965f },
        P2SanctityOfTheWard.DragonsongP2SanctityOfTheWardScenario => new Dictionary<uint, float> { [DragonsongConstants.BNpcBaseId.KingThordan] = .406f },
        P2SanctityMeteors.DragonsongP2SanctityMeteorsScenario => new Dictionary<uint, float> { [DragonsongConstants.BNpcBaseId.KingThordan] = .353f },
        DragonsongP5DeathOfTheHeavensScenario => new Dictionary<uint, float> { [DragonsongConstants.BNpcBaseId.KingThordanP5] = .308f },
        DragonsongP6WrothFlamesScenario => new Dictionary<uint, float> { [DragonsongConstants.BNpcBaseId.NidhoggP6] = .624f, [DragonsongConstants.BNpcBaseId.HraesvelgrP6] = .458f },
        DragonsongP6TouchdownScenario => new Dictionary<uint, float> { [DragonsongConstants.BNpcBaseId.NidhoggP6] = .295f, [DragonsongConstants.BNpcBaseId.HraesvelgrP6] = .301f },
        _ => null,
    };

    private int NextPhaseIndex()
    {
        var next = index + 1;
        while (next < blocks.Count && blocks[next].Phase == Current.Phase) next++;
        return next;
    }

    private void Begin()
    {
        if (DragonsongFight.Of(world) is { } fight)
        {
            phaseActors ??= new DragonsongPhaseActors(world, fight, entryHealth);
            fight.PhaseActors = phaseActors;
            var nextPhase = NextPhaseIndex();
            if (progression is null && Current.Phase == DragonsongZone.Thordan && nextPhase < blocks.Count
                && blocks[nextPhase] is DragonsongP3DiveFromGraceScenario
                && blocks.Skip(index).Take(nextPhase - index).Any(block => block is DragonsongP2UltimateEndScenario))
            {
                progression = new DragonsongProgression(world, fight, phaseActors);
                fight.Progression = progression;
            }
            if (progression is null && Current is DragonsongP3DiveFromGraceScenario && nextPhase < blocks.Count
                && blocks[nextPhase] is DragonsongP4EyesScenario)
            {
                progression = new DragonsongProgression(world, fight, phaseActors);
                fight.Progression = progression;
            }
            if (progression is null && Current is DragonsongP4EyesScenario eyes && nextPhase < blocks.Count
                && blocks[nextPhase] is P45Rescue.DragonsongP45RescueScenario)
            {
                progression = new DragonsongProgression(world, fight, phaseActors,
                    damage => eyes.Resources?.ConsumeDefeat(damage) == true);
                fight.Progression = progression;
            }
            if (progression is null && Current.Phase == DragonsongZone.ThordanReturns && nextPhase < blocks.Count
                && blocks[nextPhase] is DragonsongP6WyrmsbreathScenario)
            {
                progression = new DragonsongProgression(world, fight, phaseActors);
                fight.Progression = progression;
            }
            if (progression is null && Current is P7DragonKing.DragonsongP7Scenario)
            {
                progression = new DragonsongProgression(world, fight, phaseActors);
                fight.Progression = progression;
            }
            if (progression is null && Current.Phase == DragonsongZone.Dragons && nextPhase < blocks.Count
                && blocks[nextPhase] is P7DragonKing.DragonsongP7Scenario)
            {
                progression = new DragonsongProgression(world, fight, phaseActors);
                fight.Progression = progression;
            }
        }
        blockStarted = world.Events.Elapsed;
        world.SetDamageContext(Current.DisplayName(), Current.Phase.Name);
        blockScope = world.Events.CreateScope();
        blockRunning = true;
        blockScope.Run(() =>
        {
            limitBreak?.Enter(Current.Phase, Current is DragonsongP5DeathOfTheHeavensScenario);
            Current.Run(world, selectedAi);
            Current.RunInstanceEvents(world);
        });
    }

    public void Tick(float delta, float elapsed)
    {
        if (ended) return;
        if (Current is P1Knights.DragonsongP1KnightsScenario opening)
        {
            if (opening.PreparationPending && opening.CountdownEnabled && selectedAi == 0 &&
                DragonsongFight.Of(world) is { SourceOwnsActions: true })
                P1Knights.DragonsongP1KnightsMoguAi.StageCountdown(world);
            if (opening.PreparationPending || opening.PreparationFailed) return;
            if (opening.StartedAt is { } pulled && pulled > blockStarted)
            {
                blockStarted = pulled;
                phaseStarted = pulled - Current.BgmSecondsAtStart;
            }
        }
        if (Current is P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardScenario thordanOpening)
        {
            thordanOpening.StageOpening(selectedAi);
            if (thordanOpening.CountdownEnabled && thordanOpening.PulledAt == null) return;
            if (DragonsongFight.Of(world) is { OpeningPrecast: true } or { P2Preparing: true }) return;
            if (thordanOpening.PulledAt is { } at && at > blockStarted) { blockStarted = at; phaseStarted = at - Current.BgmSecondsAtStart; }
        }
        if (index == 0 && HasOpeningCountdown && !openingGaugeStarted)
        {
            world.Party.LimitBreak.AdvanceReferencePassive(world.Events.Elapsed, false);
            openingGaugeStarted = true;
        }
        limitBreak?.Tick();
        if (transitioning) return;
        if (progression is { Surrendered: true })
        {
            StartPhaseFiveTransition();
            return;
        }
        if (progression is { Defeated: true } && Current.Phase != DragonsongZone.Dragons)
        {
            if (Current.Phase == DragonsongZone.DragonKing) StartFinalVictory();
            else if (Current.Phase == DragonsongZone.Nidhogg) StartPhaseThreeTransition();
            else if (Current.Phase == DragonsongZone.Eyes) StartPhaseFourTransition();
            else StartPhaseTwoTransition();
            return;
        }
        blockScope?.Run(() => Current.Tick(delta, world.Events.Elapsed - blockStarted));
        if (!Current.CanComplete || progression is { Failed: true } || blockScope?.IsEmpty == false
            || world.Children.OfType<SimEnemy>().Any(e => e.IsActive && e.AnimationLock))
        { quietSince = null; return; }
        if (Current is not P45Rescue.DragonsongP45RescueScenario { RescueComplete: true })
        {
            quietSince ??= world.Events.Elapsed;
            if (world.Events.Elapsed - quietSince < .2f) return;
        }
        if (index == blocks.Count - 1) return;
        var next = blocks[index + 1];
        if (next.Phase != Current.Phase && progression is not null
            && !(Current is DragonsongP6TouchdownScenario && progression.Defeated)) return;
        if (next.Phase == Current.Phase && world.Events.Elapsed < phaseStarted + next.BgmSecondsAtStart) return;
        MoveTo(index + 1);
    }

    private void StartFinalVictory()
    {
        world.SimEvents.Meter.Finish();
        var killedAt = progression!.DefeatedAt;
        transitioning = true;
        RetireBlock();
        CleanupActors();
        blockScope = world.Events.CreateScope();
        blockScope.Run(() =>
        {
            void At(float afterKill, Action cue) => world.Events.Add(MathF.Max(0f, killedAt + afterKill - world.Events.Elapsed), cue);
            At(SimEnemy.DefaultCorpseFadeDelay, () => { if (!Plugin.Config.SuppressBgm) world.FadeOutBgm(2f); });
            At(FinalVictoryDelay, FinishVictory);
        });
    }

    internal void FinishVictory()
    {
        if (!ShowingVictory) return;
        blockScope?.Dispose();
        finalVictory = true;
        world.Map.SetPhaseWeather(DragonsongZone.DragonKing.Weather, false);
        DutyVictory.Present(world, DragonsongZone.Instance.TerritoryId, Opening is not P1Knights.DragonsongP1KnightsScenario);
    }

    private void StartPhaseTwoTransition()
    {
        transitioning = true;
        RetireBlock();
        CleanupActors();
        if (!Plugin.Config.SuppressBgm) world.FadeOutBgm(2.5f);
        var next = NextPhaseIndex();
        blockScope = world.Events.CreateScope();
        blockScope.Run(() =>
        {
            world.Events.Add(PhaseTwoInterlude - 3.6f, () => DragonsongZone.Narrate(world, DragonsongConstants.BattleTalkLine.P3Narration));
            world.Events.Add(PhaseTwoInterlude - 1.7f, () =>
            {
                world.Map.DirectorUpdate(DragonsongZone.LayoutUpdate, 0, DragonsongP2UltimateEndState.P3Layout);
                world.Map.SetPhaseWeather(DragonsongConstants.PhaseEnvironment.NidhoggWeather, false);
            });
            world.Events.Add(PhaseTwoInterlude, () => MoveTo(next));
        });
    }

    private void StartPhaseThreeTransition()
    {
        var actor = progression!.DefeatedActor;
        var nextAt = progression.DefeatedAt + PhaseThreeInterlude;
        transitioning = true;
        if (actor != null)
            DragonsongZone.Talk(world, actor, DragonsongConstants.BattleTalkLine.HumanThought, DragonsongConstants.BNpcNameId.Nidhogg);
        RetireBlock();
        CleanupActors();
        if (!Plugin.Config.SuppressBgm) world.FadeOutBgm(3f);
        actor?.PlayActionTimeline(DragonsongP3DiveFromGraceScenario.NidhoggLeaves);
        var next = NextPhaseIndex();
        blockScope = world.Events.CreateScope();
        blockScope.Run(() => world.Events.Add(MathF.Max(0, nextAt - world.Events.Elapsed), () => MoveTo(next)));
    }

    private void StartPhaseFourTransition()
    {
        var deathAt = progression!.DefeatedAt + PhaseFourDeathDelay;
        transitioning = true;
        RetireBlock();
        var next = NextPhaseIndex();
        blockScope = world.Events.CreateScope();
        blockScope.Run(() =>
        {
            world.Events.Add(MathF.Max(0, deathAt + 5.8f - world.Events.Elapsed),
                () => { if (!Plugin.Config.SuppressBgm) world.FadeOutBgm(2.5f); });
            world.Events.Add(MathF.Max(0, deathAt + 6.03f - world.Events.Elapsed), () =>
            {
                CleanupActors();
                world.PlaceGroundVfx(1285, System.Numerics.Vector3.Zero);
            });
            world.Events.Add(MathF.Max(0, deathAt + 6.7f - world.Events.Elapsed),
                () => DragonsongZone.Narrate(world, DragonsongConstants.BattleTalkLine.MiracleNarration, 6f));
            world.Events.Add(MathF.Max(0, deathAt + RescueOpeningOffset - world.Events.Elapsed), () => MoveTo(next));
        });
    }

    private void StartPhaseFiveTransition()
    {
        var actor = progression!.SurrenderedActor;
        var untargetableAt = progression.SurrenderedAt + DragonsongP5DeathOfTheHeavensState.UntargetableAfterDefeat;
        var targetableAt = untargetableAt + PhaseFiveTargetableDelay;
        transitioning = true;
        actor?.CancelCast(CastCancelReason.Cancelled);
        RetireBlock();
        CleanupActors();
        var next = NextPhaseIndex();
        blockScope = world.Events.CreateScope();
        blockScope.Run(() =>
        {
            DragonsongActions.Surrender(actor);
            // UNVERIFIED: the yield line's exact offset from the HP-triggered animation.
            world.Yell(actor, DragonsongConstants.NpcYellId.IYield);
            void At(float time, Action action) => world.Events.Add(MathF.Max(0, time - world.Events.Elapsed), action);
            At(untargetableAt, () => actor?.SetTargetable(false));
            At(untargetableAt + 1.56f, () => world.Yell(actor, DragonsongConstants.NpcYellId.Naive));
            At(untargetableAt + DragonsongP5DeathOfTheHeavensState.WarpOutAfter, () =>
            {
                DragonsongChoreography.Stage.Hide(actor);
                if (!Plugin.Config.SuppressBgm) world.FadeOutBgm(2.5f);
            });
            At(untargetableAt + 10.6f - 5.45f,
                () => DragonsongZone.Narrate(world, DragonsongConstants.BattleTalkLine.P6Narration));
            At(untargetableAt + 10.6f - 4.8f, () =>
            {
                world.Map.DirectorUpdate(DragonsongZone.LayoutUpdate, 1, 0x2D);
                world.Map.SetPhaseWeather(DragonsongZone.Dragons.Weather, false);
            });
            At(targetableAt - DragonsongP6State.DescentLead, () => MoveTo(next));
        });
    }

    private void RetireBlock()
    {
        if (blockRunning)
        {
            blockScope?.Run(() => Current.OnRunEnd(world));
            blockRunning = false;
        }
        blockScope?.Dispose();
    }

    private void CleanupActors()
    {
        foreach (var child in world.Children.ToArray())
        {
            if (child is SimBgm or SimWaymarks) continue;
            if (child is SimEnemy enemy)
            {
                if (phaseActors?.Contains(enemy) == true) continue;
                // The source job owns pet lifetime, replacement and native retirement across blocks.
                if (enemy.SpawnConfig is { IsHostile: false, PetOwnership: { } pet } &&
                    world.Party.AllMembers().Any(member => member.EntityId == pet.OwnerEntityId)) continue;
            }
            child.Despawn();
        }
        world.Obstacles.Clear();
    }

    private void MoveTo(int nextIndex)
    {
        var previous = Current;
        var oldPhase = previous.Phase;
        RetireBlock();
        if (oldPhase != blocks[nextIndex].Phase) ReleasePhaseState();
        CleanupActors();
        SelectBlock(nextIndex, world);
        if (previous is DragonsongP6ScenarioBase a && Current is DragonsongP6ScenarioBase b)
            b.ContinuedState = a.CurrentState;
        if (oldPhase != Current.Phase)
        {
            world.Map.CancelPendingDirectorUpdates();
            world.Map.SetPhaseWeather(Current.Phase.Weather, false);
            Current.Phase.Run(world);
            phaseStarted = world.Events.Elapsed - Current.BgmSecondsAtStart;
            if (!Plugin.Config.SuppressBgm) world.PlayBgm(Current.Phase.Bgm, Current.BgmSecondsAtStart);
        }
        else if (MathF.Abs(world.Events.Elapsed - phaseStarted - Current.BgmSecondsAtStart) > .25f)
        {
            phaseStarted = world.Events.Elapsed - Current.BgmSecondsAtStart;
            // Adjust the mechanic clock after a late handoff. P2 keeps the same live audio stream.
            if (Current.Phase != DragonsongZone.Thordan && !Plugin.Config.SuppressBgm)
                world.PlayBgm(Current.Phase.Bgm, Current.BgmSecondsAtStart);
        }
        quietSince = null;
        transitioning = false;
        world.Announce("连续练习：" + Current.DisplayName());
        Begin();
        if (oldPhase != Current.Phase) PhaseReached?.Invoke(Current.Phase);
    }

    public void OnRunEnd(SimWorld world)
    {
        if (ended) return;
        ended = true;
        limitBreak = null;
        RetireBlock();
        ReleasePhaseState();
        transitioning = false;
        index = 0;
        finalVictory = false;
    }

    private void ReleasePhaseState()
    {
        progression?.Retire();
        progression = null;
        phaseActors?.Clear();
        phaseActors = null;
        entryHealth = null;
    }

    private void InBlock(Action action)
    {
        if (!ended && blockRunning && !transitioning) blockScope?.Run(action);
    }

    public void OnActionResolved(ActionResolved e) => InBlock(() => Current.OnActionResolved(e));
    public void OnActionReleased(ActionReleased e)
    {
        InBlock(() => { Current.OnActionReleased(e); limitBreak?.Observe(e); });
        progression?.Observe(e);
    }
    public void OnDamageApplied(DamageApplied e)
    {
        InBlock(() => Current.OnDamageApplied(e));
        progression?.Observe(e);
    }
    public void OnStatusAdded(StatusAdded e) => InBlock(() => Current.OnStatusAdded(e));
    public void OnStatusLost(StatusLost e) => InBlock(() => Current.OnStatusLost(e));
    public void OnTetherEnded(TetherEnded e) => InBlock(() => Current.OnTetherEnded(e));
    public void OnPlayerAction(PlayerAction e) => InBlock(() => Current.OnPlayerAction(e));
}

// A fresh pull at the legal Thordan checkpoint. Subsequent blocks share this run and party.
public sealed class DragonsongThordanCheckpoint() : DragonsongRun("P2开场–P7", ScenarioCatalog.Create().Scenarios
    .Where(s => s.Phase.Zone == DragonsongZone.Instance).SkipWhile(s => s.Phase != DragonsongZone.Thordan).ToArray(),
    fullThordanOpening: true);

public sealed class DragonsongP5Run() : DragonsongRun("P4.5–P5", ScenarioCatalog.Create().Scenarios
    .Where(s => s.Phase == DragonsongZone.Rescue || s.Phase == DragonsongZone.ThordanReturns).ToArray());

// A phase started on its own from the console runs on to P7 as part of the fight, so each boss falls
// at its HP gate (when the party kills it), never at the block's clock (user, 2026-11-13: "boss到点直接就
// 死亡了，即便没有被击杀或到达血量点"). Starts at `first`'s block in a fresh catalogue.
public sealed class DragonsongRunFrom : DragonsongRun
{
    public DragonsongRunFrom(IScenario first) : base($"{first.Phase.Name}–P7", From(first)) { }

    internal static IReadOnlyList<IScenario> From(IScenario first) => ScenarioCatalog.Create().Scenarios
        .Where(s => s.Phase.Zone == DragonsongZone.Instance)
        .SkipWhile(s => s.GetType() != first.GetType())
        .ToArray();
}
