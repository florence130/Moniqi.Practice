using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensState;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;

// Death of the Heavens on the FFLogs P5 timeline with BossMod's P5DeathOfTheHeavens rules (see the
// state): Deathstorm's four Dooms, Heavy Impact's circle and four 6y rings, Lightning Storm on
// everyone, the spear/dive/Cauterize lines, twisters where everyone stood, Wings of Salvation's four
// 4y cleanses (a Doom ends on whoever passes through one), the playstation: Faith Unmoving's 16y
// knockback from the centre, the Dragon's Gaze from the eye (on one cleanse) and King Thordan,
// Heavensflame's 10y on everyone and the Holy Chains, then Holy Meteor.
// UNVERIFIED: the cleanses' layout (13y out at ±45° and ±90° of a rolled side; the logs' helper
// positions vary), Doom running out at 43.0s, twister timing/radius as in Wrath, Holy Chain breaking
// at 32y (P1's).
public sealed class DragonsongP5DeathOfTheHeavensScenario : IScenario
{
    public string Name => "Death of the Heavens";
    public IPhase Phase => DragonsongZone.ThordanReturns;
    // P5 80s, on Wrath's music clock.
    public float BgmSecondsAtStart => 80f + P5WrathOfTheHeavens.DragonsongP5WrathOfTheHeavensScenario.MusicLead;
    public bool SupportsSolo => true;
    public IReadOnlyList<IScenarioAi> AiStrats => [new DragonsongP5DeathOfTheHeavensAi()];

    public object SettingsOverrides => overrides;
    private readonly DragonsongP5DeathOfTheHeavensStateOverrides overrides = new();

    private const float TwisterRadius = 2f;
    private const float CleansePuddle = 4f;
    private const float ChainBreakDistance = 32f;

    private SimWorld world = null!;
    private DragonsongP5DeathOfTheHeavensState state = null!;
    private readonly DragonsongHelpers helpers = new();
    private SimEnemy? thordan, grinnaux, guerrique, zephirin, vedrfolnir, darkscale, vidofnir, charibert, noudenet;
    private readonly List<SimEnemy?> meteors = [];
    private readonly Dictionary<SimEnemy, SimEventObject> fallingMeteors = [];
    private readonly Dictionary<SimEnemy, long> meteorLives = [];
    private readonly Dictionary<SimEnemy, DamageApplied> defeatedMeteors = [];
    private readonly Dictionary<SimEnemy, Placement> edges = [];
    private const float SummonRadius = 9f;
    private readonly DragonsongChoreography.Stage stage = new();
    private readonly List<Vector3> twisters = [];
    private readonly DragonsongGroundEffects twisterEffects = new();
    private readonly DragonsongGroundEffects cleanseEffects = new();
    private readonly List<(PartyRole A, PartyRole B, SimTether Tether)> chains = [];
    private readonly HashSet<SimCharacter> struck = [];
    private bool twistersUp;
    private readonly DragonsongHelpers salvationCasters = new();
    private readonly List<SimEventObject> activeCleanses = [];
    private bool salvationWindow;
    private readonly HashSet<PartyRole> cleansedDooms = [];
    private bool healthGated;
    private bool meteorsFailed;
    private bool returned;
    private byte? activeEyeSlot;
    private DragonsongP5DeathOfTheHeavensAi? selectedStrategy;
    public bool CanComplete => !healthGated;

    public static Vector3 Guerrique(DragonsongP5DeathOfTheHeavensState s) => s.Orient(new(s.GuerriqueSide * GuerriqueOffset, 0, 0));
    public static Vector3 Eye(DragonsongP5DeathOfTheHeavensState s) => Bearing(s.EyeBearing, 40f);
    public static Vector3 ThordanAtEdge(DragonsongP5DeathOfTheHeavensState s) => Bearing(s.ThordanBearing, ThordanRadius);

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        world = worldParam;
        healthGated = DragonsongFight.Of(world)?.Progression?.HasSurrenderGate == true;
        meteorsFailed = returned = false;
        cleansedDooms.Clear();
        meteorLives.Clear(); defeatedMeteors.Clear();
        selectedStrategy = null;
        state = new DragonsongP5DeathOfTheHeavensState(world.Rng, overrides, DragonsongTargets.For(world));
        twisters.Clear(); chains.Clear(); struck.Clear(); edges.Clear();
        twistersUp = salvationWindow = false;
        activeCleanses.Clear();
        twisterEffects.Clear(); cleanseEffects.Clear();
        if (selectedAi is { } idx && idx < AiStrats.Count)
        {
            selectedStrategy = (DragonsongP5DeathOfTheHeavensAi)AiStrats[idx];
            selectedStrategy.Run(state, world);
        }
        else world.Teaching.Explain(DoomAt, DoomExpiresAt - DoomAt, "死刻 · 死亡宣告", "四人有宣告，四人无宣告。", role => state.Dooms.Contains(role)
            ? "有宣告，躲地震和直线，击退落白圈。" : "无宣告，让出白圈。");

        world.Events.Add(0f, Spawn);
        // The rest of what the logged actors cast (P5 log time = this block + 80s), Ser Grinnaux among them.
        stage.Own(BNpcBaseId.KingThordanP5, () => thordan, DragonsongThordanMotion.LeapAction, ActionId.KnightsOfTheRound, ActionId.DeathOfTheHeavens, ActionId.LightningStorm, ActionId.DragonsGaze,
                ActionId.AncientQuaga, ActionId.HeavenlyHeel, ActionId.AscalonsMight)
            .Own(BNpcBaseId.SerGuerrique, () => guerrique, ActionId.HeavyImpact)
            .Own(BNpcBaseId.SerZephirin, () => zephirin, ActionId.SpearOfTheFuryP5)
            .Own(BNpcBaseId.Vedrfolnir, () => vedrfolnir, ActionId.TwistingDive)
            .Own(BNpcBaseId.Darkscale, () => darkscale, ActionId.Deathstorm, ActionId.CauterizeDarkscale)
            .Own(BNpcBaseId.Vidofnir, () => vidofnir, ActionId.WingsOfSalvation)
            .Own(BNpcBaseId.SerCharibert, () => charibert, ActionId.Heavensflame)
            .Own(BNpcBaseId.SerNoudenet, () => noudenet, ActionId.HolyMeteor)
            .Own(BNpcBaseId.SerGrinnaux, () => grinnaux, ActionId.FaithUnmoving)
            .Play(world, DragonsongChoreography.P5, offset: 80f, from: 80f, to: 158f);
        DragonsongFight.Clock(world, 80f);
        if (!healthGated) DragonsongAutoAttack.Swings(world, () => thordan, DragonsongAutoAttack.Id.KingThordan, PartyRole.MainTank, DragonsongAutoAttack.Times.P5Thordan, offset: 80f, from: 80f);
        // HP-gated runs skip the timed swings, but he still holds his tank until he leaves (user, 2026-11-13).
        else DragonsongAutoAttack.Hold(world, () => thordan, PartyRole.MainTank, 0f, UntargetableAt);
        world.Events.Add(.78f, () => DragonsongThordanMotion.Leap(world, thordan, new Placement(Vector3.Zero, MathF.PI)));
        world.Events.Add(KnightsOfTheRoundAt, () => thordan?.Cast(Actions.KnightsOfTheRound));
        world.Events.Add(KnightsOfTheRoundAt + 0.1f, () => world.Yell(thordan, NpcYellId.ToMeMyServants));
        // "我乃人中之神！" as Death of the Heavens ends (the clear's voice at block 10.0s).
        world.Events.Add(10.0f, () => world.Yell(thordan, NpcYellId.GodAmongMen, VoiceLineId.GodAmongMen));
        // P5 144.65, and the poet's narration 5.45s before P6.
        if (!healthGated) world.Events.Add(64.65f, () => DragonsongZone.Talk(world, thordan, BattleTalkLine.ThousandYears, BNpcNameId.KingThordan));
        if (!healthGated) world.Events.Add(P6ZeroAt - 5.45f, () => DragonsongZone.Narrate(world, BattleTalkLine.P6Narration));
        world.Events.Add(DeathCastAt, () => thordan?.Cast(Actions.DeathOfTheHeavens));
        // Thordan jumps out (user, 2026-11-13: he stood still and then vanished). FFLogs logs no cast for
        // it, so it is a server-played timeline: d1053's hide/mon_sp004 (4576) fades the model 4.17-4.50s in
        // (lum tmbt). Started as Death of the Heavens' cast ends (FFLogs 88.96 = block 8.96), the fade
        // lands at 93.1-93.5; video 2 has him crouch at 92.6, leap at 92.8 and be gone by 93.0-93.2.
        // The warp afterwards only keeps the faded model hidden until ReturnAt.
        world.Events.Add(JumpOutAt, () => thordan?.PlayActionTimeline(ThordanJumpOut));
        world.Events.Add(UntargetableAt, () => thordan?.SetTargetable(false));
        world.Events.Add(JumpOutAt + JumpOutFadedAfter, () => DragonsongChoreography.Stage.Hide(thordan));
        // As in Wrath, video 2 (P5 84.5-92.5): with the cast the knights stand around him, leap away with
        // him, and return at their attack positions.
        world.Events.Add(DeathCastAt, Summon);
        world.Events.Add(UntargetableAt, () => { foreach (var a in Summoned) DragonsongChoreography.Stage.Hide(a);
            foreach (var dragon in new[] { vedrfolnir, darkscale, vidofnir }) DragonsongChoreography.Stage.Hide(dragon); });
        world.Events.Add(UntargetableAt + 1.2f, () => { foreach (var (a, at) in edges) a.SetPosition(at); });
        world.Events.Add(GuerriqueRevealAt, () => stage.Reveal(guerrique));
        world.Events.Add(DeathstormAt - .5f, () => { foreach (var a in new[] { zephirin, vedrfolnir, darkscale, vidofnir }) stage.Reveal(a); });
        world.Events.Add(32.5f, () => { stage.Reveal(charibert); stage.Reveal(noudenet); stage.Reveal(grinnaux); });
        world.Events.Add(32.7f, () => { foreach (var a in new[] { guerrique, zephirin, vedrfolnir, darkscale }) a?.FadeOut(); });
        world.Events.Add(43.6f, () => { foreach (var a in new[] { vidofnir, charibert, noudenet, grinnaux }) a?.FadeOut(); });
        world.Events.Add(DeathstormAt, () => darkscale?.Cast(Actions.Deathstorm));
        world.Events.Add(DoomAt, () => { foreach (var role in state.Dooms) Member(role)?.AddStatus(StatusId.Doom, DoomExpiresAt - DoomAt + 1f); });
        world.Events.Add(DoomExpiresAt, () =>
        {
            foreach (var member in world.Party.ActiveMembers().Where(m => m.IsAlive() && m.HasStatus(StatusId.Doom)))
            {
                member.RemoveStatus(StatusId.Doom);
                helpers.At(DragonsongHelpers.Flat(member.Position))?.Cast(Actions.DoomExpired, member);
            }
        });

        world.Events.Add(HeavyImpactCastAt, () => guerrique?.Cast(Actions.HeavyImpact));
        world.Events.Add(HeavyImpactCastAt, () => helpers.At(Guerrique(state))?.Cast(Actions.HeavyImpactFirst));
        for (var ring = 0; ring < HeavyImpactRingAt.Length; ring++)
        {
            var action = Actions.HeavyImpactRings[ring];
            world.Events.Add(HeavyImpactRingAt[ring], () => helpers.At(Guerrique(state))?.Cast(action));
        }

        world.Events.Add(LightningStormCastAt - 0.1f, () =>
        {
            thordan?.SetPosition(new Placement(ThordanAtEdge(state), Facing(state.ThordanBearing + 180f)));
            stage.Reveal(thordan);
        });
        world.Events.Add(LightningStormCastAt, () => thordan?.Cast(Actions.LightningStorm));
        world.Events.Add(LinesCastAt, () =>
        {
            zephirin?.Cast(Actions.SpearOfTheFuryP5);
            vedrfolnir?.Cast(Actions.TwistingDive);
            darkscale?.Cast(Actions.CauterizeDarkscale);
        });
        world.Events.Add(WingsCastAt, () => vidofnir?.Cast(Actions.WingsOfSalvation));
        world.Events.Add(LightningStormAt, () =>
        {
            foreach (var member in world.Party.ActiveMembers().Where(m => m.IsAlive()))
                helpers.At(DragonsongHelpers.Flat(member.Position))?.Cast(Actions.LightningStormAoe, member);
        });
        world.Events.Add(TwisterSnapshotAt, () =>
        {
            twisters.AddRange(world.Party.ActiveMembers().Where(m => m.IsAlive()).Select(m => DragonsongHelpers.Flat(m.Position)));
            foreach (var at in twisters) twisterEffects.Add(world, DragonsongConstants.EObjId.Twister, at, TwistersActiveAt - TwisterSnapshotAt);
        });
        world.Events.Add(TwistersActiveAt, () => twistersUp = true);
        world.Events.Add(TwistersEndAt, () => { twistersUp = false; twisters.Clear(); twisterEffects.Clear(); });
        world.Events.Add(CleanseCastAt, () =>
        {
            salvationWindow = true;
            var baits = world.Party.ActiveMembers().Where(m => m.IsAlive() && !m.HasStatus(StatusId.Doom))
                .Select(m => DragonsongHelpers.Flat(m.Position)).ToArray();
            selectedStrategy?.ObserveSalvation(baits);
            foreach (var at in baits) salvationCasters.At(at)?.Cast(Actions.WingsOfSalvationAoe, at);
        });
        world.Events.Add(CleansesEndAt, ClearSalvation);

        world.Events.Add(MathF.Max(1f, GazeAt - 23.5f), () =>
        {
            var slot = MapEffectId.EyeSlotForBearing(state.EyeBearing);
            activeEyeSlot = slot;
            world.Map.AddEffect(MapEffectId.EyeReveal, slot);
        });
        world.Events.Add(IconsAt, Icons);
        world.Events.Add(HeavensflameCastAt, () => charibert?.Cast(Actions.Heavensflame));
        world.Events.Add(GazeCastAt, () => thordan?.Cast(Actions.DragonsGaze));
        world.Events.Add(FaithUnmovingCastAt, () => grinnaux?.Cast(Actions.FaithUnmoving));
        world.Events.Add(HolyMeteorCastAt, () => noudenet?.Cast(Actions.HolyMeteor));
        world.Events.Add(ChainsAt, Chains);
        world.Events.Add(GazeAt, () =>
        {
            // A targeted heal can turn a managed actor after the strategy's initial turn.
            if (DragonsongFight.Of(world) is { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true })
                selectedStrategy?.FaceAwayFromGazes(world, refreshManaged: true);
            helpers.At(Eye(state))?.Cast(Actions.DragonsGazeAoe);
            helpers.At(ThordanAtEdge(state))?.Cast(Actions.DragonsGlory);
        });
        world.Events.Add(GazeAt + 2.5f, HideOuterEye);
        world.Events.Add(HeavensflameAt, Heavensflame);
        Finale();
    }

    // Back at the centre for the burn to P5's end; the off tank takes the Might north of him.
    private void Finale()
    {
        world.Events.Add(MeteorsAt, () =>
        {
            meteors.Clear();
            for (var i = 0; i < MeteorDownAt.Length; i++)
            {
                var bearing = i * 45f;
                var meteor = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.MeteorCircle, NameId: BNpcNameId.MeteorCircle, Level: Level,
                    Targetable: true, Placement: new Placement(Bearing(bearing, MeteorRadius), Facing(bearing + 180f))));
                meteors.Add(meteor);
                // The ground target stays in melee range. Its separate SharedGroup contains the
                // airborne comet, its descent and falling sound. Bit 2 selects come_on_anim.
                if (meteor != null && world.SpawnEventObject(new EventObjectSpawnConfig
                    { EObjId = DragonsongConstants.EObjId.MeteorVisual, Placement = meteor.Placement(), TimelineState = 1 }) is { } visual)
                {
                    fallingMeteors.Add(meteor, visual);
                    world.Events.Add(.2f, () => { if (visual.IsActive) visual.PlayBeat(1, 2); });
                }
                if (healthGated && meteor is not null)
                {
                    meteor.HealthFloor = 0;
                    meteorLives.Add(meteor, meteor.LifeRevision);
                }
            }
            if (healthGated) selectedStrategy?.BeginMeteorWindow(world, MeteorWindow);
        });
        if (healthGated)
        {
            // UNVERIFIED exact native deadline; the original mechanic state bounds it at 14.8s.
            world.Events.Add(MeteorsAt + MeteorWindow, () =>
            {
                if (returned || meteorsFailed) return;
                foreach (var (meteor, life) in meteorLives)
                    if (meteor.IsAlive() && meteor.LifeRevision == life) meteor.Cast(Actions.MeteorImpact);
            });
            return;
        }
        for (var i = 0; i < MeteorDownAt.Length; i++)
        {
            var n = i;
            world.Events.Add(MeteorDownAt[n], () =>
            {
                if (n >= meteors.Count || meteors[n] is not { IsActive: true } meteor || !meteor.IsAlive()) return;
                meteor.Defeat(corpseFadeDelay: 2f);
                ClearMeteorVisual(meteor);
            });
        }
        world.Events.Add(ReturnAt - 0.6f, () => { thordan?.SetPosition(new Placement(Vector3.Zero, 0f)); stage.Reveal(thordan); });
        world.Events.Add(ReturnAt, () => thordan?.SetTargetable(true));
        world.Events.Add(FinaleQuagaCastAt, () => thordan?.Cast(Actions.AncientQuaga));
        world.Events.Add(FinaleHeelCastAt, () => { if (Tank(PartyRole.MainTank) is { } mt) thordan?.Cast(Actions.HeavenlyHeel, mt); });
        DragonsongFight.PlanHeel(world, FinaleHeelCastAt, () => thordan, provokeBack: false, allowPrecastProvoke: true);
        if (!healthGated) world.Events.Add(YieldAt, () => world.Yell(thordan, NpcYellId.IYield));
        foreach (var at in FinaleMightAt)
            world.Events.Add(at, () =>
            {
                if (Tank(PartyRole.OffTank) is { } ot) thordan?.Cast(Actions.AscalonsMight, ot);
            });
        world.Events.Add(NaiveAt, () => world.Yell(thordan, NpcYellId.Naive));
        // The surrender: he stays targetable (and takes damage) until SurrenderUntargetableAt.
        world.Events.Add(DefeatAt, () => Actions.Surrender(thordan));
        world.Events.Add(SurrenderUntargetableAt, () => thordan?.SetTargetable(false));
        // Video 2: a white pillar takes him about 2.5s after the untargetability, as warp_start does.
        world.Events.Add(SurrenderUntargetableAt + WarpOutAfter, () => DragonsongChoreography.Stage.Hide(thordan));
        // Holds the block to where P6's dragons become targetable.
        world.Events.Add(NextPhaseAt, () => { });
    }

    internal SimEnemy[] LivingMeteors() => returned || meteorsFailed ? [] :
        meteorLives.Where(pair => pair.Key.LifeRevision == pair.Value && pair.Key.IsAlive() && pair.Key.Targetable)
            .Select(pair => pair.Key).ToArray();

    public void OnDamageApplied(DamageApplied damage)
    {
        if (!healthGated || returned || meteorsFailed || damage.Context != world.DamageContext
            || damage.Target.Actor is not SimEnemy meteor || !meteorLives.TryGetValue(meteor, out var life)
            || !meteor.IsActive || !meteor.Dead || meteor.Health != 0 || meteor.LifeRevision != life + 1
            || meteor.Proxy is not { Exists: true } proxy || proxy.EntityId != damage.Target.EntityId
            || proxy.GameObjectId.Id != damage.Target.GameObjectId || damage.HealthBefore == 0
            || damage.HealthAfter != 0 || damage.ActualDelta != damage.HealthBefore
            || damage.Source is not { } source || !world.Party.AllMembers().Any(member => ReferenceEquals(member, source.Actor)
                && member.Proxy is { Exists: true } p && p.EntityId == source.EntityId && p.GameObjectId.Id == source.GameObjectId)) return;
        ClearMeteorVisual(meteor);
        defeatedMeteors[meteor] = damage;
        if (defeatedMeteors.Count != 8 || meteorLives.Count != 8
            || meteorLives.Any(pair => !pair.Key.Dead || pair.Key.LifeRevision != pair.Value + 1
                || pair.Key.Proxy is { Exists: true } native && (native.Health != 0
                    || native.EntityId != defeatedMeteors[pair.Key].Target.EntityId
                    || native.GameObjectId.Id != defeatedMeteors[pair.Key].Target.GameObjectId))) return;
        returned = true;
        world.Events.Add(.05f, ReturnAfterMeteors);
    }

    public void OnActionResolved(ActionResolved resolved) =>
        DragonsongFight.Of(world)?.MeteorStrategy?.OnCasterSnapshot(world, resolved);

    public void OnActionReleased(ActionReleased release)
    {
        DragonsongFight.Of(world)?.MeteorStrategy?.OnCasterRelease(release);
        if (salvationWindow && release.Sequence != 0 && release.Action.ActionId == ActionId.WingsOfSalvationAoe &&
            release.Caster.Casting.TargetLocation is { } at)
        {
            // The ground cast plays the pillar. The reference opens the prop 0.24s after impact.
            world.Events.Add(.24f, () =>
            {
                if (salvationWindow) cleanseEffects.Add(world, DragonsongConstants.EObjId.WingsOfSalvation, at, .65f, activeCleanses.Add);
            });
        }
        if (!healthGated || returned || meteorsFailed || release.Sequence == 0 || release.Action.ActionId != ActionId.MeteorImpact
            || release.Caster is not SimEnemy meteor || !meteorLives.TryGetValue(meteor, out var life)
            || !meteor.IsAlive() || meteor.LifeRevision != life || meteor.Casting.ActionExecutionId != release.ExecutionId) return;
        foreach (var survivor in fallingMeteors.Keys.ToArray()) ClearMeteorVisual(survivor);
        meteorsFailed = true;
        DragonsongFight.Of(world)?.Progression?.Fail("Meteor Impact: a Holy Meteor survived its detonation.");
    }

    private void ClearMeteorVisual(SimEnemy meteor)
    {
        if (!fallingMeteors.Remove(meteor, out var visual)) return;
        visual.PlayBeat(2, 8);
        visual.Despawn();
    }

    private void ReturnAfterMeteors()
    {
        thordan?.SetPosition(new Placement(Vector3.Zero, 0f));
        stage.Reveal(thordan);
        thordan?.SetTargetable(true);
        const float enrageCastIn = 85.62f - ReturnAt;
        if (DragonsongFight.Of(world) is { } fight)
        {
            fight.MeteorStrategy = null;
            if (Core.Native.Interfaces.Natives.Data.Action(ActionId.AethericBurstP5) is { CastSeconds: > 0 } enrage)
                fight.ThordanEnrageReleaseAt = world.Events.Elapsed + enrageCastIn + enrage.CastSeconds;
        }
        selectedStrategy?.Finale(world);
        DragonsongFight.Clock(world, ReturnAt + 80f);
        DragonsongAutoAttack.Swings(world, () => thordan, DragonsongAutoAttack.Id.KingThordan,
            PartyRole.MainTank, DragonsongAutoAttack.Times.P5Thordan, offset: ReturnAt + 80f, from: ReturnAt + 80f);
        world.Events.Add(64.65f - ReturnAt, () => DragonsongZone.Talk(world, thordan, BattleTalkLine.ThousandYears, BNpcNameId.KingThordan));
        world.Events.Add(FinaleQuagaCastAt - ReturnAt, () => thordan?.Cast(Actions.AncientQuaga));
        world.Events.Add(FinaleHeelCastAt - ReturnAt, () =>
        {
            if (Tank(PartyRole.MainTank) is { } mt) thordan?.Cast(Actions.HeavenlyHeel, mt);
        });
        DragonsongFight.PlanFinalHeel(world, FinaleHeelCastAt - ReturnAt, () => thordan);
        foreach (var at in FinaleMightAt)
            world.Events.Add(at - ReturnAt, () =>
            {
                if (Tank(PartyRole.OffTank) is { } ot) thordan?.Cast(Actions.AscalonsMight, ot);
            });
        world.Events.Add(enrageCastIn, () => thordan?.Cast(Actions.AethericBurstP5));
    }

    private static float Facing(float bearing) => MathF.PI - bearing * MathF.PI / 180f;

    private IEnumerable<SimEnemy> Summoned => new[] { guerrique, zephirin, charibert, noudenet, grinnaux }.OfType<SimEnemy>();

    // Each knight stands SummonRadius out on its own side, facing him. The dragons come in at their
    // own spots by the rim before the trio departs.
    private void Summon()
    {
        foreach (var a in new[] { vedrfolnir, darkscale, vidofnir }) stage.Reveal(a);
        foreach (var a in Summoned)
        {
            edges[a] = new Placement(a.Position, a.Rotation);
            var flat = DragonsongHelpers.Flat(a.Position);
            var dir = flat.LengthSquared() > 0.01f ? Vector3.Normalize(flat) : Vector3.UnitZ;
            a.SetPosition(new Placement(dir * SummonRadius, MathF.Atan2(-dir.X, -dir.Z)));
            stage.Reveal(a);
        }
    }

    private SimEnemy? Spawn(uint baseId, uint nameId, Vector3 at, float bearing, bool targetable = false)
        => DragonsongPhaseActors.Spawn(world, new EnemySpawnConfig(baseId, NameId: nameId, Level: Level, Targetable: targetable,
            EnemyList: targetable ? EnemyListMode.Always : EnemyListMode.OnlyWhenVisible,
            Visibility: targetable ? SpawnVisibility.Visible : SpawnVisibility.HiddenUntilShown, Placement: new Placement(at, Facing(bearing))));

    private void Spawn()
    {
        var axis = state.GuerriqueBearing;
        thordan = Spawn(BNpcBaseId.KingThordanP5, BNpcNameId.KingThordan, Vector3.Zero, 0f, targetable: true);
        grinnaux = Spawn(BNpcBaseId.SerGrinnaux, BNpcNameId.SerGrinnaux, Vector3.Zero, 180f);
        guerrique = Spawn(BNpcBaseId.SerGuerrique, BNpcNameId.SerGuerrique, Guerrique(state), axis + 180f);
        noudenet = Spawn(BNpcBaseId.SerNoudenet, BNpcNameId.SerNoudenet, -Guerrique(state), axis);
        charibert = Spawn(BNpcBaseId.SerCharibert, BNpcNameId.SerCharibert, state.Orient(new(0, 0, -9)), state.NorthSouth ? 270f : 180f);
        SimEnemy? AtRim(uint id, uint name, float bearing) => Spawn(id, name, Bearing(bearing, 23f), bearing + 180f);
        zephirin = AtRim(BNpcBaseId.SerZephirin, BNpcNameId.SerZephirin, state.SpearBearing);
        vedrfolnir = AtRim(BNpcBaseId.Vedrfolnir, BNpcNameId.Vedrfolnir, state.DiveBearing);
        darkscale = AtRim(BNpcBaseId.Darkscale, BNpcNameId.Darkscale, state.DarkscaleBearing);
        vidofnir = AtRim(BNpcBaseId.Vidofnir, BNpcNameId.Vidofnir, state.VidofnirBearing);
        helpers.Spawn(world, 20);
        salvationCasters.Spawn(world, 4);
    }

    private SimCharacter? Member(PartyRole role) => world.Party.Get(role) is { } m && m.IsAlive() ? m : null;

    // The tank Thordan is on: `role` unless another tank Provoked him (DragonsongFight).
    private SimCharacter? Tank(PartyRole role) => DragonsongFight.Tank(world, thordan, role) is { } m && m.IsAlive() ? m : null;

    private void Icons()
    {
        state.SnapshotCircles(role => Member(role) is { } member ? DragonsongHelpers.Flat(member.Position) : null);
        selectedStrategy?.ObserveCircles(world);
        foreach (var (role, shape) in state.Shapes)
            Member(role)?.AttachLockonVfx(shape switch
            {
                PlaystationShape.Circle => LockonId.HeavensflameCircle,
                PlaystationShape.Triangle => LockonId.HeavensflameTriangle,
                PlaystationShape.Square => LockonId.HeavensflameSquare,
                _ => LockonId.HeavensflameCross,
            });
    }

    private void Chains()
    {
        foreach (var group in state.Shapes.GroupBy(p => p.Value))
        {
            var pair = group.Select(p => p.Key).OrderBy(r => r).ToArray();
            if (pair.Length == 2 && Member(pair[0]) is { } a && Member(pair[1]) is { } b)
                chains.Add((pair[0], pair[1], world.Tether(a, b, TetherId.HolyChain, duration: 15f, debuffStatusId: StatusId.BurningChains)
                    .BreaksWhen(t => t.StretchGt(ChainBreakDistance))));
        }
    }

    private void Heavensflame()
    {
        foreach (var member in world.Party.ActiveMembers().Where(m => m.IsAlive()))
            helpers.At(DragonsongHelpers.Flat(member.Position))?.Cast(Actions.HeavensflameAoe, member);
        foreach (var (a, b, tether) in chains)
        {
            if (tether.IsActive && Member(a) is { } ma && Member(b) is { } mb
                && Vector3.Distance(DragonsongHelpers.Flat(ma.Position), DragonsongHelpers.Flat(mb.Position)) < ChainBreakDistance)
                foreach (var m in new[] { ma, mb })
                    helpers.At(DragonsongHelpers.Flat(m.Position))?.Cast(Actions.HolyChain, m);
            tether.Despawn();
        }
        chains.Clear();
    }

    public void Tick(float delta, float elapsed)
    {
        if (healthGated && !returned && !meteorsFailed && elapsed >= MeteorsAt)
            selectedStrategy?.Meteors(world, delta);
        if (!twistersUp && activeCleanses.Count == 0) return;
        foreach (var member in world.Party.ActiveMembers())
        {
            if (!member.IsAlive()) continue;
            var p = DragonsongHelpers.Flat(member.Position);
            if (activeCleanses.Find(c => c.IsActive && Vector3.DistanceSquared(c.Position, p) <= CleansePuddle * CleansePuddle) is { } pool)
            {
                var hadDoom = member.HasStatus(StatusId.Doom);
                if (hadDoom) member.RemoveStatus(StatusId.Doom);
                activeCleanses.Remove(pool);
                pool.Despawn();
                if (hadDoom && DragonsongFight.Of(world) is { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
                    member is ISimPartyMember seat && state.Dooms.Contains(seat.Role) && !member.HasStatus(StatusId.Doom) && cleansedDooms.Add(seat.Role))
                {
                    world.Party.LimitBreak.CreditDragonsongP5Mechanic(doomCleanse: true);
                    Core.DiagnosticLog.Info($"[DragonsongMeteor] Doom cleansed {seat.Role}, gauge={world.Party.LimitBreak.CurrentUnits}.");
                }
            }
            if (twistersUp && !struck.Contains(member) && twisters.Any(t => Vector3.Distance(t, p) < TwisterRadius))
            {
                struck.Add(member);
                helpers.At(p)?.Cast(Actions.TwisterTouched, member);
            }
        }
    }

    private void ClearSalvation()
    {
        salvationWindow = false;
        activeCleanses.Clear();
        cleanseEffects.Clear();
    }

    private void HideOuterEye()
    {
        if (activeEyeSlot is not { } slot) return;
        activeEyeSlot = null;
        world.Map.AddEffect(MapEffectId.EyeHide, slot);
    }

    public void OnRunEnd(SimWorld worldParam)
    {
        HideOuterEye();
        twisterEffects.Clear();
        ClearSalvation();
        salvationCasters.Clear();
        helpers.Clear();
        stage.Clear();
        foreach (var (_, _, tether) in chains) tether.Despawn();
        chains.Clear();
        twisters.Clear();
        struck.Clear();
        foreach (var meteor in fallingMeteors.Keys.ToArray()) ClearMeteorVisual(meteor);
        foreach (var meteor in meteors) meteor?.Despawn();
        meteors.Clear();
        meteorLives.Clear(); defeatedMeteors.Clear();
        selectedStrategy = null;
    }
}
