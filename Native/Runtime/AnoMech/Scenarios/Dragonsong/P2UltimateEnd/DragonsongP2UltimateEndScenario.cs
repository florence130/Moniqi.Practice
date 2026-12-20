using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P2UltimateEnd;

public sealed class DragonsongP2UltimateEndState
{
    public static readonly float[] SwingCastAt = [25.09f];
    public static readonly float[] FullPhaseSwingCastAt = [25.09f, 33.69f];
    public static readonly float EnrageAt = FullPhaseSwingCastAt[1] + 5.79f + 2.4f;
    private static readonly float[] HitAfterCast = [3.83f, 4.76f, 5.79f];
    public static float SwingHitAt(int swing, int hit, bool fullPhase = false) => (fullPhase ? FullPhaseSwingCastAt : SwingCastAt)[swing] + HitAfterCast[hit];
    // Thordan stands on the north rim (0,-19) from his return, walks to (0,-9) from 170.48 (-13.26 at
    // 171.82, 4.3y/s) and swings from there: the cones come out of him, not the middle.
    public static readonly Vector3 ThordanReturnSpot = new(0, 0, -19f);
    public static readonly Vector3 ThordanSwingSpot = new(0, 0, -9f);
    public const float ThordanWalkAt = 21.84f;
    public const float ThordanWalkSpeed = 4.3f;
    public const float DefeatAt = 33.59f;
    public const float EndAt = 38.44f;
    // Twelve knights stand on the rim through Ultimate End (the AsuMech reference's lineup: 19y, facing
    // the centre, 27 degrees apart with Thordan's north and the south left open). They appear 8.57s
    // before the raidwide with their show/mon_sp002 and leave 1.2s after it, in its white-out.
    public static readonly (uint BaseId, uint NameId, float Bearing)[] Knights =
    [
        (BNpcBaseId.SerVellguine, BNpcNameId.SerVellguine, 27f), (BNpcBaseId.SerGuerrique, BNpcNameId.SerGuerrique, 108f),
        (BNpcBaseId.SerAdelphel, BNpcNameId.SerAdelphel, 279f), (BNpcBaseId.SerHermenost, BNpcNameId.SerHermenost, 225f),
        (BNpcBaseId.SerGrinnaux, BNpcNameId.SerGrinnaux, 54f), (BNpcBaseId.SerJanlenoux, BNpcNameId.SerJanlenoux, 198f),
        (BNpcBaseId.SerZephirin, BNpcNameId.SerZephirin, 333f), (BNpcBaseId.SerCharibert, BNpcNameId.SerCharibert, 306f),
        (BNpcBaseId.SerPaulecrain, BNpcNameId.SerPaulecrain, 81f), (BNpcBaseId.SerNoudenet, BNpcNameId.SerNoudenet, 135f),
        (BNpcBaseId.SerIgnasse, BNpcNameId.SerIgnasse, 162f), (BNpcBaseId.SerHaumeric, BNpcNameId.SerHaumeric, 252f),
    ];
    public const float KnightRadius = 19f;
    public const float RaidwideAt = 16.1f;
    public const float KnightsAppearAt = SpaceAt;
    public const float KnightsLeaveAt = RaidwideAt + 1.2f;
    public const float KnightsGoneAfter = 3f;
    public const ushort KnightShow = 4562;
    public const float ArrivalAt = 151.26f - 148.64f;
    public const float SwordAt = 156.33f - 148.64f;
    // The space scene (teal star floor, starry sky with the planet) is weather 44: this zone's layers
    // follow the weather, and the 0x39 layout draws nothing. Video 2 swaps to it at P2 152.45 and back
    // to the golden arena (45) as Ultimate End's white-out clears at 167.5, under the glass shatter.
    public const byte SpaceWeather = 44;
    public const float SpaceAt = 152.45f - 148.64f;
    public const float SpaceEndsAt = 167.5f - 148.64f;
    // Video 2 has P3's square floor up 1.7s before Final Chorus (P3 0).
    public const float P3FloorAt = EndAt - 1.7f;
    public const uint P3Layout = 0x48;

    public bool[] RightFirst { get; }
    public PartyRole[] Faced { get; }

    public DragonsongP2UltimateEndState(Rng rng, bool fullPhase = false, Moniqi.Control.Protocol.DragonsongTargetPlan? targets = null)
    {
        RightFirst = [rng.NextBool()];
        Faced = [rng.NextRole()];
        if (targets?.Has("p2.swing1") == true) Faced[0] = targets.One("p2.swing1");
        if (!fullPhase) return;
        RightFirst = [RightFirst[0], rng.NextBool()];
        Faced = [Faced[0], rng.NextRole()];
        if (targets?.Has("p2.swing2") == true) Faced[1] = targets.One("p2.swing2");
    }
}

public sealed class DragonsongP2UltimateEndScenario : IScenario
{
    public string Name => "Ultimate End";
    public IPhase Phase => DragonsongZone.Thordan;
    public float BgmSecondsAtStart => 148.64f;
    public bool SupportsSolo => true;
    public IReadOnlyList<IScenarioAi> AiStrats { get; } = [new DragonsongP2UltimateEndMoguAi()];

    private SimWorld world = null!;
    private DragonsongP2UltimateEndState state = null!;
    private SimEnemy? thordan;
    private readonly DragonsongChoreography.Stage stage = new();
    private readonly DragonsongHelpers helpers = new();
    private readonly List<SimEnemy> knights = [];
    private readonly Dictionary<SimEnemy, long> pendingKnightShows = [];
    private DragonsongP2UltimateEndMoguAi? selectedStrategy;
    private DamageEventContext context = null!;
    private float startedAt;
    private bool active;
    private bool fullPhase;
    private SimEnemy? ultimateCaster;
    private Guid? ultimateExecution;
    private long ultimateCasterLife;
    private long ultimateCastRevision;
    private bool discomposedQueued;
    private bool arrivalShown, swordShown;
    private readonly Dictionary<SimEnemy, long> pendingKnightSalutes = [];
    private long thordanLife;

    // The three cones' bearings, relative to the faced bearing (helper rotation = faced rotation minus
    // the offset: engine rotations turn the other way from clockwise bearings).
    public static float[] SwingOffsets(bool rightFirst) => rightFirst ? [60f, -60f, 180f] : [-60f, 60f, 180f];

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        if (active) OnRunEnd(world);
        world = worldParam;
        context = world.DamageContext;
        startedAt = world.Events.Elapsed;
        active = true;
        arrivalShown = swordShown = false;
        pendingKnightSalutes.Clear();
        thordan = null;
        fullPhase = DragonsongFight.Of(world)?.Progression is { IsCurrent: true };
        ultimateCaster=null;ultimateExecution=null;discomposedQueued=false;
        state = new DragonsongP2UltimateEndState(world.Rng, fullPhase, DragonsongTargets.For(world));
        knights.Clear();
        pendingKnightShows.Clear();
        selectedStrategy = selectedAi is { } idx && idx >= 0 && idx < AiStrats.Count
            ? (DragonsongP2UltimateEndMoguAi)AiStrats[idx] : null;
        selectedStrategy?.Run(state, world);

        world.Events.Add(0f, () =>
        {
            thordan = DragonsongPhaseActors.Spawn(world, new EnemySpawnConfig(BNpcBaseId.KingThordan, NameId: BNpcNameId.KingThordan, Level: Level,
                Targetable: false, Placement: new Placement(DragonsongP2UltimateEndState.ThordanReturnSpot, 0f)));
            thordanLife = thordan?.LifeRevision ?? 0;
            helpers.Spawn(world, 4);
        });
        // Thordan's return and Ultimate End cast as logged (P2 log time = this block + 148.64s).
        stage.Own(BNpcBaseId.KingThordan, () => thordan, 25532, 25533, ActionId.ThordanAdvance,
                ActionId.BroadSwingRightLeft, ActionId.BroadSwingLeftRight, ActionId.AethericBurstP2)
            .Play(world, DragonsongChoreography.P2, offset: 148.64f, from: 150f, layouts: DragonsongChoreography.P2Layouts);
        DragonsongFight.Clock(world, 148.64f);
        DragonsongFight.Of(world)?.PlanUltimateEndSupport(world, () => thordan);
        world.Events.Add(2.5f, () => thordan?.SetTargetable(true));
        world.Events.Add(DragonsongP2UltimateEndState.RaidwideAt, StartUltimateEnd);
        world.Events.Add(DragonsongP2UltimateEndState.KnightsAppearAt - 2f, KnightsAppear);
        world.Events.Add(DragonsongP2UltimateEndState.ArrivalAt + 1f, () =>
        {
            DragonsongZone.SayYell(world, thordan, BNpcNameId.KingThordan, NpcYellId.SummonRoundTable);
            world.Voice(thordan, VoiceLineId.ThordanSummonsKnights);
        });
        world.Events.Add(DragonsongP2UltimateEndState.SwordAt + 1.9f, () =>
        {
            DragonsongZone.SayYell(world, thordan, BNpcNameId.KingThordan, NpcYellId.AscalonDragonEye);
            world.Voice(thordan, VoiceLineId.ThordanUltimateEnd);
        });
        world.Events.Add(DragonsongP2UltimateEndState.KnightsLeaveAt, () => { foreach (var k in knights) { k.SetVisibleInEnemyList(false); DragonsongChoreography.Stage.Hide(k); } });
        world.Events.Add(DragonsongP2UltimateEndState.KnightsLeaveAt + DragonsongP2UltimateEndState.KnightsGoneAfter, () => { foreach (var k in knights) k.Despawn(); knights.Clear(); });
        if (!fullPhase) world.Events.Add(DragonsongP2UltimateEndState.P3FloorAt, () =>
        {
            world.Map.DirectorUpdate(DragonsongZone.LayoutUpdate, 0, DragonsongP2UltimateEndState.P3Layout);
            world.Map.SetPhaseWeather(PhaseEnvironment.NidhoggWeather, false);
        });
        world.Events.Add(DragonsongP2UltimateEndState.SpaceAt, () => world.Map.SetPhaseWeather(DragonsongP2UltimateEndState.SpaceWeather, false));
        world.Events.Add(DragonsongP2UltimateEndState.SpaceEndsAt, () => world.Map.SetPhaseWeather(PhaseEnvironment.ThordanWeather, false));
        world.Events.Add(DragonsongP2UltimateEndState.ThordanWalkAt, AdvanceWithSword);
        // P2 169.2 as Ultimate End is withstood; the poet's narration 3.6s before P3.
        world.Events.Add(20.56f, () => DragonsongZone.Talk(world, thordan, BattleTalkLine.EndWithstood, BNpcNameId.KingThordan));
        if (!fullPhase) world.Events.Add(DragonsongP2UltimateEndState.EndAt - 3.6f, () => DragonsongZone.Narrate(world, BattleTalkLine.P3Narration));
        var swings = fullPhase ? DragonsongP2UltimateEndState.FullPhaseSwingCastAt : DragonsongP2UltimateEndState.SwingCastAt;
        for (var swing = 0; swing < swings.Length; swing++)
        {
            var s = swing;
            float faced = 0;
            var swingOrigin = DragonsongP2UltimateEndState.ThordanSwingSpot;
            Guid? execution = null;
            long revision = 0, life = 0;
            var ownerContext = context;
            world.Events.Add(swings[s], () =>
            {
                if (thordan is null) return;
                swingOrigin = DragonsongHelpers.Flat(thordan.Position);
                var target = world.Party.Get(state.Faced[s]);
                var toward = target is { } t && t.IsAlive() ? DragonsongHelpers.Flat(t.Position) - swingOrigin : new Vector3(0, 0, -1);
                if (toward.LengthSquared() < 1e-4f) toward = new Vector3(0, 0, -1);
                faced = MathF.Atan2(toward.X, toward.Z);
                thordan.SetRotation(faced);
                var before = thordan.Casting.ActionExecutionId;
                var action = state.RightFirst[s] ? Actions.BroadSwingRightLeft : Actions.BroadSwingLeftRight;
                thordan.Cast(action);
                execution = thordan.Casting.ActionId == action.ActionId && thordan.Casting.ActionExecutionId != before
                    ? thordan.Casting.ActionExecutionId : null;
                revision = thordan.Casting.Revision;
                life = thordan.LifeRevision;
            });
            var offsets = SwingOffsets(state.RightFirst[s]);
            for (var hit = 0; hit < 3; hit++)
            {
                var h = hit;
                world.Events.Add(DragonsongP2UltimateEndState.SwingHitAt(s, h, fullPhase),
                    () =>
                    {
                        if (!active || world.DamageContext != ownerContext || execution is null
                            || thordan is not { IsActive: true, Dead: false, Health: > 0 }
                            || thordan.LifeRevision != life || thordan.Casting.Revision != revision
                            || thordan.Casting.ActionExecutionId != execution) return;
                        helpers.At(swingOrigin, faced - offsets[h] * MathF.PI / 180f)?.Cast(Actions.BroadSwingAoe);
                    });
            }
        }
        if (fullPhase)
        {
            if (DragonsongFight.Of(world) is { } fight &&
                Core.Native.Interfaces.Natives.Data.Action(ActionId.AethericBurstP2) is { CastSeconds: > 0 } enrage)
                fight.ThordanEnrageReleaseAt = world.Events.Elapsed + DragonsongP2UltimateEndState.EnrageAt + enrage.CastSeconds;
            world.Events.Add(DragonsongP2UltimateEndState.EnrageAt, () =>
            {
                if (active && world.DamageContext == context && thordan is { IsActive: true, Dead: false, Health: > 0 })
                {
                    DragonsongZone.Talk(world, thordan, BattleTalkLine.LightsPower, BNpcNameId.KingThordan);
                    world.Voice(thordan, VoiceLineId.ThordanAethericBurst);
                    thordan.Cast(Actions.AethericBurstP2);
                }
            });
        }
        else
        {
            world.Events.Add(DragonsongP2UltimateEndState.DefeatAt, () => thordan?.Defeat(corpseFadeDelay: 2f));
            world.Events.Add(DragonsongP2UltimateEndState.EndAt, () => { });
        }
    }

    private void AdvanceWithSword()
    {
        if (!active || world.DamageContext != context || thordan is not { IsActive: true, Dead: false, Health: > 0 } boss ||
            boss.LifeRevision != thordanLife || boss.IsCasting) return;
        // 25535 targets the end of the walk. Its sword animation and motion start together.
        // The later Broad Swing casts still snapshot their actual origin independently.
        var destination = DragonsongP2UltimateEndState.ThordanSwingSpot;
        boss.Cast(ActionId.ThordanAdvance, destination, animationLock: 0f);
        boss.MoveTo(destination, DragonsongP2UltimateEndState.ThordanWalkSpeed, finalRotation: 0f);
    }

    private static void ShowOnThordan(SimEnemy boss, uint id)
    {
        var action = Actions.Shown(id);
        boss.Cast(action with { Cast = action.Cast with { ListSelf = true } }, boss);
    }

    private void KnightsAppear()
    {
        if (!active || world.DamageContext != context
            || world.Events.Elapsed >= startedAt + DragonsongP2UltimateEndState.KnightsLeaveAt) return;
        foreach (var (baseId, nameId, bearing) in DragonsongP2UltimateEndState.Knights)
        {
            var at = Bearing(bearing, DragonsongP2UltimateEndState.KnightRadius);
            if (world.SpawnEnemy(new EnemySpawnConfig(baseId, NameId: nameId, Level: Level, EnemyList: EnemyListMode.Manual,
                    Targetable: false, Engaged: false, Visibility: SpawnVisibility.HiddenUntilPopIn, Placement: new Placement(at, MathF.Atan2(-at.X, -at.Z)))) is not { } knight) continue;
            knights.Add(knight);
            pendingKnightShows.Add(knight, knight.LifeRevision);
        }
    }

    public void Tick(float delta, float elapsed)
    {
        if (!active) return;
        if (world.DamageContext != context) { OnRunEnd(world); return; }
        selectedStrategy?.Tick(state, world, delta);
        var sceneTime = world.Events.Elapsed - startedAt;
        if (thordan is { IsActive: true, Dead: false, IsCasting: false, Proxy: { Exists: true, IsModelReady: true } } boss && boss.LifeRevision == thordanLife)
        {
            if (!arrivalShown && sceneTime >= DragonsongP2UltimateEndState.ArrivalAt && sceneTime < DragonsongP2UltimateEndState.SwordAt)
            {
                arrivalShown = true;
                ShowOnThordan(boss, 25532);
            }
            if (!swordShown && sceneTime >= DragonsongP2UltimateEndState.SwordAt && sceneTime < DragonsongP2UltimateEndState.RaidwideAt)
            {
                swordShown = true;
                ShowOnThordan(boss, 25533);
            }
        }
        if (sceneTime < DragonsongP2UltimateEndState.KnightsAppearAt) return;
        if (world.Events.Elapsed >= startedAt + DragonsongP2UltimateEndState.KnightsLeaveAt)
        {
            pendingKnightShows.Clear();
            pendingKnightSalutes.Clear();
            return;
        }
        foreach (var (knight, life) in pendingKnightShows.ToArray())
        {
            if (!knight.IsActive || !knight.IsAlive() || knight.LifeRevision != life)
            {
                pendingKnightShows.Remove(knight);
                continue;
            }
            if (knight.Proxy is not { Exists: true, IsModelReady: true }) continue;
            pendingKnightShows.Remove(knight);
            pendingKnightSalutes.Add(knight, life);
            knight.SetVisibleInEnemyList(true);
            knight.ActorControl.PopIn(0);
            knight.ActorControl.SetWeaponDrawn(true);
        }
        if (sceneTime < DragonsongP2UltimateEndState.SwordAt) return;
        foreach (var (knight, life) in pendingKnightSalutes)
            if (knight.IsActive && knight.IsAlive() && knight.LifeRevision == life)
                knight.PlayActionTimeline(DragonsongP2UltimateEndState.KnightShow);
        pendingKnightSalutes.Clear();
    }

    public void OnActionResolved(ActionResolved resolved) => selectedStrategy?.Observe(resolved);
    private void StartUltimateEnd()
    {
        ultimateCaster=helpers.At(Vector3.Zero);
        if(ultimateCaster==null)return;
        ultimateCasterLife=ultimateCaster.LifeRevision;
        ultimateCaster.Cast(Actions.UltimateEndAoe);
        ultimateExecution=ultimateCaster.Casting.ActionExecutionId;
        ultimateCastRevision=ultimateCaster.Casting.Revision;
    }

    public void OnActionReleased(ActionReleased released)
    {
        selectedStrategy?.Observe(released);
        if(!fullPhase||!active||discomposedQueued||world.DamageContext!=context||released.Sequence==0||
            !float.IsFinite(released.WorldTime)||released.WorldTime<startedAt||released.WorldTime>world.Events.Elapsed+.001f||
            released.Action.ActionId!=ActionId.UltimateEndAoe||ultimateExecution==null||released.ExecutionId!=ultimateExecution||
            !ReferenceEquals(released.Caster,ultimateCaster)||ultimateCaster is not{IsActive:true,Dead:false}||
            ultimateCaster.LifeRevision!=ultimateCasterLife||ultimateCaster.Casting.Revision!=ultimateCastRevision||
            thordan is not{IsActive:true,Dead:false,Health:>0} target||!DragonsongPhaseActors.Owns(world,target)||
            DragonsongFight.Of(world) is not{} fight||fight.Progression is not{IsCurrent:true})return;
        discomposedQueued=true;
        var targetLife=target.LifeRevision;
        var phaseGeneration=fight.PhaseGeneration;
        var ownedContext=context;
        var execution=ultimateExecution;
        var casterProxy=ultimateCaster.Proxy;
        var casterEntity=casterProxy?.EntityId;
        var casterObject=casterProxy?.GameObjectId;
        // UNVERIFIED native timing; the selected model uses the retained post-release status window.
        world.Events.Add(MathF.Max(0,released.WorldTime+3.55f-world.Events.Elapsed),()=>
        {
            if(!active||world.DamageContext!=ownedContext||!ReferenceEquals(DragonsongFight.Of(world),fight)||
                fight.PhaseGeneration!=phaseGeneration||fight.Progression is not{IsCurrent:true}||
                target is not{IsActive:true,Dead:false,Health:>0}||target.LifeRevision!=targetLife||
                !DragonsongPhaseActors.Owns(world,target)||ultimateCaster is not{IsActive:true,Dead:false}||
                ultimateCaster.LifeRevision!=ultimateCasterLife||ultimateCaster.Casting.Revision!=ultimateCastRevision||
                ultimateCaster.Casting.ActionExecutionId!=execution||casterProxy is not{Exists:true}||
                !ReferenceEquals(ultimateCaster.Proxy,casterProxy)||casterProxy.EntityId!=casterEntity||casterProxy.GameObjectId!=casterObject)return;
            try
            {
                var status=target.AddStatus(2733,stacks:1,overrideStacks:true)
                    ??throw new InvalidOperationException("Discomposed status was not granted.");
                fight.ConfirmEncounterTargetEffect(world,target,status);
            }
            catch(Exception error){fight.FailEncounterTargetEffect(error.Message);world.Fail("Discomposed native status confirmation failed: "+error.Message,freeze:true);}
        });
    }

    public void OnRunEnd(SimWorld world)
    {
        active = false;
        selectedStrategy?.End();
        selectedStrategy = null;
        pendingKnightShows.Clear();
        pendingKnightSalutes.Clear();
        foreach (var knight in knights) knight.Despawn();
        knights.Clear();
        helpers.Clear();
        stage.Clear();
    }
}
