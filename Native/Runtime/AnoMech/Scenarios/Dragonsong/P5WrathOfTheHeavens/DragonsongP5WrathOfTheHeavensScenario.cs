using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens.DragonsongP5WrathOfTheHeavensState;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;

// Wrath of the Heavens on the FFLogs P5 timeline with BossMod's P5WrathOfTheHeavens shapes (see the
// state): Spiral Pierce charges along their tethers, Skyward Leap's 24y spread, Twisting Dive and the
// twisters it leaves where everyone stood, Thunderstruck's Chain Lightning, Ascalon's Mercy Revealed
// at everyone, Liquid Heaven's five drops and pools, Altar Flare's four puddles, the two Cauterize
// dives at the green-marked player, Empty Dimension, then Ancient Quaga, Heavenly Heel and three
// Ascalon's Mights. UNVERIFIED: the twisters' snapshot and arming (41.0s, 42.0s) and radius (2y),
// Liquid Heaven's pools burning 2s after each drop until 58s and Altar Flare being lethal.
// The opening, from the three kills and the reference clears (video 2 477.75s = P5 0): the rewind ends
// IntroLead before P5 0 on the arena with the three fallen dragons lying in it and King Thordan coming
// down to the centre; he is targetable 0.13s before Incarnation, which tethers the dragons to him (165)
// and, landing, raises them ("Vile dragons!" and their three answers); they fly off as the Dragon's Eye
// ends (untargetable 9.65s). Two swings, the leap to the centre, Knights of the Round ("To me, my loyal
// servants!"), and with Wrath of the Heavens the knights and dragons appear around him until all of them
// leap away (31.8s) to come back at the edge; "The glory is mine!" as the cast ends. The music is heard
// from P5 0 (see MusicLead). UNVERIFIED in game: the lying pose (ModelState 43) and the dragons rising
// at its reset, their exit, the summoned ring's 9y.
public sealed class DragonsongP5WrathOfTheHeavensScenario : IScenario
{
    public string Name => "Wrath of the Heavens";
    public IPhase Phase => DragonsongZone.ThordanReturns;
    public bool SupportsSolo => true;

    // This block starts as the rewind ends; its mechanics (and the state's times) keep P5 log time.
    public const float IntroLead = 2.27f;
    // Both clears' audio fingerprinted against 925 (video 1: -1.0s, video 2: -1.15s): the track starts
    // 1.0s before P5 0, and its first 0.9s are silent.
    public const float MusicLead = 1.0f;
    public float BgmSecondsAtStart => MusicLead - IntroLead;

    // P5 log time of the opening (FFLogs, three kills).
    private const float TargetableAt = -0.13f;
    private const float DragonsRiseAt = 4.0f;
    // The clear's voice for "Vile dragons" starts at P5 4.04s.
    private const float VileDragonsAt = 4.05f;
    private const float FallenUntargetableAt = 9.65f;
    private const float FallenLeaveAt = 10.0f;
    private const float FallenGoneAt = 12.0f;
    private const float SummonRadius = 9f;
    private const float EdgeReturnAt = 33.0f;
    // King Thordan's facing all P5 long: south (FFLogs θ -4.72).
    private const float Facing0 = 0f;
    public IReadOnlyList<IScenarioAi> AiStrats => [new DragonsongP5WrathOfTheHeavensAi()];

    public object SettingsOverrides => overrides;
    private readonly DragonsongP5WrathOfTheHeavensStateOverrides overrides = new();

    private const float TwisterRadius = 2f;
    private const float PoolRadius = 6f;

    private SimWorld world = null!;
    private DragonsongP5WrathOfTheHeavensState state = null!;
    private readonly DragonsongHelpers helpers = new();
    private SimEnemy? thordan, vedrfolnir, darkscale, vidofnir, vellguine, ignasse, paulecrain, grinnaux, charibert;
    // The opening's fallen trio (the old DSR's spots: Vidofnir east, Darkscale west, Vedrfolnir south;
    // video 2's wide shot at P5 -2.4 has Vidofnir as far out as Darkscale, so 15y, not the old 11), in
    // the order they answer Thordan (whose line each speaks: the clear's balloons, UNVERIFIED for Vidofnir).
    private static readonly (uint BaseId, uint NameId, Vector3 At, float Rotation, uint Answer)[] Fallen =
    [
        (BNpcBaseId.VidofnirFallen, BNpcNameId.Vidofnir, new(15, 0, 0), -MathF.PI / 2, NpcYellId.ThyBidding),
        (BNpcBaseId.DarkscaleFallen, BNpcNameId.Darkscale, new(-15, 0, 0), MathF.PI / 2, NpcYellId.InTheNameOfThordan),
        (BNpcBaseId.Vedrfolnir, BNpcNameId.Vedrfolnir, new(0, 0, 14), MathF.PI, NpcYellId.GloryBeToTheFury),
    ];
    private readonly List<SimEnemy> fallen = [];
    private readonly Dictionary<SimEnemy, Placement> edges = [];
    private readonly DragonsongChoreography.Stage stage = new();
    private readonly List<SimTether> tethers = [];
    private readonly List<Vector3> twisters = [];
    private readonly DragonsongGroundEffects twisterEffects = new();
    private readonly DragonsongGroundEffects poolEffects = new();
    private readonly List<(Vector3 At, bool Burning)> pools = [];
    private readonly HashSet<SimCharacter> struck = [];
    private readonly HashSet<PartyRole> lightning = [];
    private bool twistersUp;
    private bool poolsUp;
    private readonly Dictionary<SimCharacter, Guid> cleanDives = [];
    private readonly HashSet<SimCharacter> releasedDives = [];

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        world = worldParam;
        cleanDives.Clear();
        releasedDives.Clear();
        state = new DragonsongP5WrathOfTheHeavensState(world.Rng, overrides, DragonsongTargets.For(world));
        lightning.Clear();
        lightning.UnionWith(state.Thunderstruck);
        world.Teaching.Explain(TethersAt, SkywardLeapAt - TethersAt, "风枪 · 跳跃与双线", "跳跃、骑士连线或无点名。", role => role == state.LeapTarget
            ? "你有跳跃点名，远离队伍放圈。" : state.SpiralTargets.Contains(role) ? "你有冲锋连线，向外拉开。" : "无点名，躲跳跃和冲锋。");
        tethers.Clear(); twisters.Clear(); pools.Clear(); struck.Clear();
        twistersUp = poolsUp = false;
        twisterEffects.Clear(); poolEffects.Clear();
        fallen.Clear(); edges.Clear();

        world.Events.Add(0f, SpawnOpening);
        // The rest of what the logged actors cast (P5 log time + IntroLead), Thordan's leaps among it.
        stage.Own(BNpcBaseId.KingThordanP5, () => thordan, DragonsongThordanMotion.LeapAction, ActionId.Incarnation, ActionId.DragonsEye, ActionId.KnightsOfTheRound, ActionId.WrathOfTheHeavens,
                ActionId.AscalonsMercyRevealed, ActionId.AncientQuaga, ActionId.HeavenlyHeel, ActionId.AscalonsMight)
            .Own(BNpcBaseId.Vedrfolnir, () => vedrfolnir, ActionId.TwistingDive, ActionId.LiquidHeaven)
            .Own(BNpcBaseId.Darkscale, () => darkscale, ActionId.ChainLightning, ActionId.CauterizeDarkscale)
            .Own(BNpcBaseId.Vidofnir, () => vidofnir, ActionId.CauterizeVidofnir)
            .Own(BNpcBaseId.SerVellguine, () => vellguine, ActionId.SpiralPierce)
            .Own(BNpcBaseId.SerIgnasse, () => ignasse, ActionId.SpiralPierce)
            .Own(BNpcBaseId.SerPaulecrain, () => paulecrain, ActionId.SkywardLeapP5)
            .Own(BNpcBaseId.SerGrinnaux, () => grinnaux, ActionId.EmptyDimension)
            .Own(BNpcBaseId.SerCharibert, () => charibert, ActionId.AltarFlare)
            .Play(world, DragonsongChoreography.P5, offset: -IntroLead, to: 80f);
        DragonsongFight.Clock(world, -IntroLead);
        world.Events.Add(IntroLead + TargetableAt, Engage);
        world.Events.Add(IntroLead, () => Main(selectedAi));
    }

    // From P5 log time 0 (IntroLead into the block): everything below keeps the state's log times.
    private void Main(int? selectedAi)
    {
        if (selectedAi is { } idx && idx < AiStrats.Count)
            ((IScenarioAi<DragonsongP5WrathOfTheHeavensState>)AiStrats[idx]).Run(state, world);
        world.Events.Add(0f, Spawn);
        DragonsongAutoAttack.Swings(world, () => thordan, DragonsongAutoAttack.Id.KingThordan, PartyRole.MainTank, DragonsongAutoAttack.Times.P5Thordan, to: 80f);
        world.Events.Add(IncarnationAt + 0.05f, () => thordan?.Cast(Actions.Incarnation));
        world.Events.Add(DragonsRiseAt, RaiseFallen);
        world.Events.Add(VileDragonsAt, () => world.Yell(thordan, NpcYellId.VileDragons, VoiceLineId.VileDragons));
        for (var i = 0; i < Fallen.Length; i++)
        {
            var n = i;
            world.Events.Add(DragonsRiseAt + 0.7f + 0.25f * n, () => world.Yell(n < fallen.Count ? fallen[n] : null, Fallen[n].Answer));
        }
        world.Events.Add(FallenUntargetableAt, () => { foreach (var t in tethers) t.Despawn(); tethers.Clear(); });
        world.Events.Add(FallenLeaveAt, () => { foreach (var d in fallen) DragonsongChoreography.Stage.Hide(d); });
        world.Events.Add(FallenGoneAt, () => { foreach (var d in fallen) d.Despawn(); fallen.Clear(); });
        world.Events.Add(KnightsOfTheRoundAt + 0.1f, () => world.Yell(thordan, NpcYellId.ToMeMyServants));
        world.Events.Add(WrathCastAt, Summon);
        world.Events.Add(65.65f, () => DragonsongZone.Talk(world, thordan, BattleTalkLine.IAsk, BNpcNameId.KingThordan));
        world.Events.Add(WrathCastAt + 4.95f, () => world.Yell(thordan, NpcYellId.ImperialGlory, VoiceLineId.ImperialGlory));
        world.Events.Add(UntargetableAt, () => { paulecrain?.SetVisibleInEnemyList(false); foreach (var a in Summoned) DragonsongChoreography.Stage.Hide(a); });
        world.Events.Add(EdgeReturnAt, () => { foreach (var (a, at) in edges) a.SetPosition(at); });
        world.Events.Add(DragonsEyeAt, () => thordan?.Cast(Actions.DragonsEye));
        // He faces south at the centre throughout (FFLogs facing, every cast from (0, 0)).
        world.Events.Add(20.52f, () => DragonsongThordanMotion.Leap(world, thordan, new Placement(Vector3.Zero, Facing0)));
        world.Events.Add(KnightsOfTheRoundAt, () => thordan?.Cast(Actions.KnightsOfTheRound));
        world.Events.Add(WrathCastAt, () => thordan?.Cast(Actions.WrathOfTheHeavens));
        world.Events.Add(WrathCastAt + 3.96f, () => thordan?.PlayActionTimeline(P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensState.ThordanJumpOut));
        world.Events.Add(UntargetableAt, () => thordan?.SetTargetable(false));
        // Back at the centre with Vidofnir at the east edge (moeshen 09:04, its clock 0.8s ahead of the log's).
        world.Events.Add(40.2f, () => { stage.Reveal(thordan); stage.Reveal(vidofnir); });
        // Back at the edge one after another (moeshen 08:56, 09:00, 09:03): Vedrfolnir with the two
        // Spiral Pierce knights, then Darkscale, then Ser Grinnaux and Ser Charibert; Ser Paulecrain only
        // as Skyward Leap lands.
        world.Events.Add(33.35f, () => { foreach (var a in new[] { vedrfolnir, vellguine, ignasse }) stage.Reveal(a); });
        world.Events.Add(36.2f, () => stage.Reveal(darkscale));
        world.Events.Add(39.75f, () => { stage.Reveal(charibert); stage.Reveal(grinnaux); });
        world.Events.Add(SkywardLeapAt, () => stage.Reveal(paulecrain));
        world.Events.Add(43.25f, () => { paulecrain?.SetVisibleInEnemyList(false); foreach (var a in new[] { vellguine, ignasse, paulecrain }) a?.FadeOut(); });
        world.Events.Add(57.75f, () => { foreach (var a in new[] { vedrfolnir, darkscale, vidofnir, charibert, grinnaux }) a?.FadeOut(); });

        world.Events.Add(TethersAt, MarkTargets);
        world.Events.Add(TwistingDiveCastAt, () => vedrfolnir?.Cast(Actions.TwistingDive));
        world.Events.Add(ChainLightningAt, () => darkscale?.Cast(Actions.ChainLightning(Members(state.Thunderstruck).ToArray())));
        world.Events.Add(SkywardLeapAt, SkywardLeap);
        world.Events.Add(SpiralPierceAt, SpiralPierce);
        world.Events.Add(GreenMarkerAt, () => Member(state.GreenTarget)?.AttachLockonVfx(LockonId.Cauterize, "绿点，龙冲"));
        world.Events.Add(SpiralPierceAt + 0.2f, () => vedrfolnir?.SetPosition(new Placement(Bearing(state.DiveBearing + 180f, KnightRadius), Facing(state.DiveBearing))));
        world.Events.Add(TwisterSnapshotAt, () =>
        {
            twisters.AddRange(world.Party.ActiveMembers().Where(m => m.IsAlive()).Select(m => DragonsongHelpers.Flat(m.Position)));
            foreach (var at in twisters) twisterEffects.Add(world, DragonsongConstants.EObjId.Twister, at, TwistersActiveAt - TwisterSnapshotAt);
        });
        world.Events.Add(TwistersActiveAt, () => twistersUp = true);
        world.Events.Add(RevealedCastAt, () => thordan?.Cast(Actions.AscalonsMercyRevealed));
        world.Events.Add(ProteansAt, Proteans);
        world.Events.Add(ProteansAt, () => { twistersUp = false; twisters.Clear(); twisterEffects.Clear(); });

        Chase(state.LiquidTarget, LiquidHeavenAt, "dsr-wrath-liquid", LiquidDrop);
        world.Events.Add(LiquidPoolsEndAt, () => { poolsUp = false; pools.Clear(); poolEffects.Clear(); });
        world.Events.Add(AltarFlareCastAt[0], () => charibert?.Cast(Actions.AltarFlare));
        Chase(state.AltarTarget, AltarFlareCastAt, "dsr-wrath-altar",
            at => helpers.At(at)?.Cast(Actions.AltarFlareAoe));
        world.Events.Add(CauterizeCastAt, Cauterize);
        world.Events.Add(EmptyDimensionCastAt, () => grinnaux?.Cast(Actions.EmptyDimension));

        // Untargetable but on stage at the centre since 40.2: retail never warps him out after the proteans.
        world.Events.Add(ReappearAt, () => thordan?.SetTargetable(true));
        if (DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            world.Party.GetByJobSeat(PartyRole.PhysRangedDps) is SimPartyNpc { ClassJob: 23 })
            DragonsongFight.Plan(world, AncientQuagaCastAt - 3f, PartyRole.PhysRangedDps, DragonsongFight.Move.RangedParty, () => thordan);
        world.Events.Add(AncientQuagaCastAt, () => thordan?.Cast(Actions.AncientQuaga));
        world.Events.Add(HeavenlyHeelCastAt, () => { if (Tank(PartyRole.MainTank) is { } mt) thordan?.Cast(Actions.HeavenlyHeel, mt); });
        if (DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            world.Party.Get(PartyRole.MainTank) is SimPartyNpc { ClassJob: 21 })
        {
            // With Holmgang available, Rampart covers the lead-in and recovers for the final three Mights.
            // Vengeance has a 120s recast and the two Heels are only about 83s apart.
            world.Events.Add(HeavenlyHeelCastAt - 8f, () =>
            {
                var fight = DragonsongFight.Of(world)!;
                var war = (SimPartyNpc)world.Party.Get(PartyRole.MainTank)!;
                var reserveMajor = world.Party.Get(PartyRole.OffTank) is SimPartyNpc { ClassJob: 19 } pld &&
                    world.Party.IsBotDriven(pld) && DragonsongFight.CanSoloHeel(war, fight, world.Events.Elapsed);
                DragonsongFight.Plan(world, reserveMajor ? 0 : 5.5f, PartyRole.MainTank,
                    reserveMajor ? DragonsongFight.Move.Rampart : DragonsongFight.Move.Major, () => thordan);
            });
        }
        DragonsongFight.PlanHeel(world, HeavenlyHeelCastAt, () => thordan, provokeBack: true, allowPrecastProvoke: true);
        foreach (var t in AscalonsMightAt)
            world.Events.Add(t, () => { if (Tank(PartyRole.OffTank) is { } ot) thordan?.Cast(Actions.AscalonsMight, ot); });
        world.Events.Add(AscalonsMightAt[^1] + 1.5f, () => { });
    }

    private static float Facing(float bearing) => MathF.PI - bearing * MathF.PI / 180f;
    private static float FacingTo(Vector3 from, Vector3 to) => MathF.Atan2(to.X - from.X, to.Z - from.Z);

    private SimEnemy? Spawn(uint baseId, uint nameId, Vector3 at, float rotation, bool targetable = false)
        => world.SpawnEnemy(new EnemySpawnConfig(baseId, NameId: nameId, Level: Level, Targetable: targetable,
            EnemyList: baseId == BNpcBaseId.SerPaulecrain ? EnemyListMode.Manual : targetable ? EnemyListMode.Always : EnemyListMode.OnlyWhenVisible,
            Visibility: targetable ? SpawnVisibility.Visible : SpawnVisibility.HiddenUntilShown, Placement: new Placement(at, rotation)));

    // The rewind's last frame: the fallen trio lying where they are and Thordan dropping to the centre.
    private void SpawnOpening()
    {
        thordan = DragonsongPhaseActors.Spawn(world, new EnemySpawnConfig(BNpcBaseId.KingThordanP5, NameId: BNpcNameId.KingThordan, Level: Level,
            EnemyList: EnemyListMode.Manual, Visibility: SpawnVisibility.HiddenUntilShown, Placement: new Placement(Vector3.Zero, Facing0)));
        stage.Reveal(thordan);
        foreach (var (baseId, nameId, at, rotation, _) in Fallen)
            if (world.SpawnEnemy(new EnemySpawnConfig(baseId, NameId: nameId, Level: Level, EnemyList: EnemyListMode.Never,
                    Placement: new Placement(at, rotation), ModelState: ModelStateId.Lying)) is { } dragon)
                fallen.Add(dragon);
    }

    // Targetable a moment before Incarnation, which tethers the fallen to him.
    private void Engage()
    {
        if (thordan is not { IsActive: true } boss) return;
        boss.SetTargetable(true);
        boss.SetVisibleInEnemyList(true);
        foreach (var dragon in fallen) tethers.Add(world.Tether(dragon, boss, TetherId.Incarnation));
    }

    // Incarnation lands: the trio gets up.
    private void RaiseFallen()
    {
        foreach (var dragon in fallen) dragon.SetModelState(0);
    }

    private IEnumerable<SimEnemy> Summoned => new[] { vedrfolnir, darkscale, vidofnir, vellguine, ignasse, paulecrain, grinnaux, charibert }.OfType<SimEnemy>();

    // With Wrath of the Heavens the knights and dragons stand around Thordan, each on its own side.
    private void Summon()
    {
        paulecrain?.SetVisibleInEnemyList(true);
        foreach (var a in Summoned)
        {
            edges[a] = new Placement(a.Position, a.Rotation);
            var flat = DragonsongHelpers.Flat(a.Position);
            var dir = flat.LengthSquared() > 0.01f ? Vector3.Normalize(flat) : Vector3.UnitZ;
            a.SetPosition(new Placement(dir * SummonRadius, MathF.Atan2(-dir.X, -dir.Z)));
            stage.Reveal(a);
        }
    }

    private void Spawn()
    {
        var d = state.DiveBearing;
        // Each faces the centre from outside the arena.
        Vector3 At(float bearing, float r) => Bearing(bearing, r);
        float Inward(float bearing) => Facing(bearing + 180f);
        vedrfolnir = Spawn(BNpcBaseId.Vedrfolnir, BNpcNameId.Vedrfolnir, At(d, KnightRadius), Inward(d));
        darkscale = Spawn(BNpcBaseId.Darkscale, BNpcNameId.Darkscale, At(d - 90f, KnightRadius), Inward(d - 90f));
        vidofnir = Spawn(BNpcBaseId.Vidofnir, BNpcNameId.Vidofnir, At(d + 90f, KnightRadius), Inward(d + 90f));
        vellguine = Spawn(BNpcBaseId.SerVellguine, BNpcNameId.SerVellguine, At(d - 30f, KnightRadius), Inward(d - 30f));
        ignasse = Spawn(BNpcBaseId.SerIgnasse, BNpcNameId.SerIgnasse, At(d + 30f, KnightRadius), Inward(d + 30f));
        paulecrain = Spawn(BNpcBaseId.SerPaulecrain, BNpcNameId.SerPaulecrain, At(d, 20f), Inward(d));
        grinnaux = Spawn(BNpcBaseId.SerGrinnaux, BNpcNameId.SerGrinnaux, At(state.GrinnauxBearing, GrinnauxRadius), Inward(state.GrinnauxBearing));
        charibert = Spawn(BNpcBaseId.SerCharibert, BNpcNameId.SerCharibert, At(state.CharibertBearing, GrinnauxRadius), Inward(state.CharibertBearing));
        helpers.Spawn(world, 20);
    }

    private SimCharacter? Member(PartyRole role) => world.Party.Get(role) is { } m && m.IsAlive() ? m : null;

    // The tank Thordan is on: `role` unless another tank Provoked him (DragonsongFight).
    private SimCharacter? Tank(PartyRole role) => DragonsongFight.Tank(world, thordan, role) is { } m && m.IsAlive() ? m : null;
    private IEnumerable<SimCharacter> Members(IEnumerable<PartyRole> roles) => roles.Select(Member).OfType<SimCharacter>();

    private void MarkTargets()
    {
        paulecrain?.SetVisibleInEnemyList(true);
        Member(state.LeapTarget)?.AttachLockonVfx(LockonId.SkywardLeapP5, "蓝点，苍穹跳跃");
        SimEnemy?[] knights = [vellguine, ignasse];
        for (var i = 0; i < 2; i++)
            if (knights[i] is { } knight && Member(state.SpiralTargets[i]) is { } target)
                tethers.Add(world.Tether(knight, target, TetherId.SpiralPierce));
    }

    private void SkywardLeap()
    {
        if (Member(state.LeapTarget) is not { } target || paulecrain is null) return;
        paulecrain.SetPosition(new Placement(DragonsongHelpers.Flat(target.Position), paulecrain.Rotation));
        paulecrain.Cast(Actions.SkywardLeapP5, target);
    }

    // Each knight charges to where its tethered player stands.
    private void SpiralPierce()
    {
        SimEnemy?[] knights = [vellguine, ignasse];
        for (var i = 0; i < 2; i++)
            if (knights[i] is { } knight && Member(state.SpiralTargets[i]) is { } target)
                knight.Cast(Actions.SpiralPierce, DragonsongHelpers.Flat(target.Position));
        foreach (var tether in tethers) tether.Despawn();
        tethers.Clear();
    }

    private void Proteans()
    {
        foreach (var member in world.Party.ActiveMembers().Where(m => m.IsAlive()))
            helpers.At(Vector3.Zero, FacingTo(Vector3.Zero, member.Position))?.Cast(Actions.AscalonsMercyRevealedAoe, member);
    }

    public void OnStatusAdded(StatusAdded added)
    {
        if (added.StatusId == StatusId.Thunderstruck && added.Holder is ISimPartyMember member)
            lightning.Add(member.Role);
    }

    public void OnStatusLost(StatusLost lost)
    {
        if (lost.StatusId != StatusId.Thunderstruck || lost.Reason != StatusLossReason.Expired || !lost.Holder.IsAlive()) return;
        helpers.At(DragonsongHelpers.Flat(lost.Holder.Position))?.Cast(Actions.ChainLightningAoe, lost.Holder);
    }

    // A raise cannot restore the old lock or erase a previous lightning assignment.
    private void Chase(PartyRole role, float[] times, string stream, Action<Vector3> drop)
    {
        ActionActorSnapshot? original = null;
        foreach (var time in times)
            world.Events.Add(time, () =>
            {
                if (time == times[0] && !lightning.Contains(role) && Member(role) is { } first)
                    original = ActionActorSnapshot.Capture(first);
                if (original is { IsCurrent: true } && !lightning.Contains(role)) drop(DragonsongHelpers.Flat(original.Actor.Position));
                else
                {
                    var alive = world.Party.ActiveMembers().Where(m => m.IsAlive() && m is ISimPartyMember seat &&
                        !lightning.Contains(seat.Role)).ToArray();
                    if (alive.Length > 0) drop(DragonsongHelpers.Flat(world.Stream(stream).NextObj(alive).Position));
                }
            });
    }

    private void LiquidDrop(Vector3 at)
    {
        vedrfolnir?.Cast(Actions.LiquidHeaven, at);
        var index = pools.Count;
        pools.Add((at, false));
        poolEffects.Add(world, DragonsongConstants.EObjId.LiquidHeaven, at, LiquidPoolDelay);
        poolsUp = true;
        world.Events.Add(LiquidPoolDelay, () => { if (index < pools.Count) pools[index] = (at, true); });
    }

    // Both dragons turn to the green-marked player as the cast begins.
    private bool IsPairedDive(SimCharacter caster, uint action) =>
        caster == darkscale && action == ActionId.CauterizeDarkscale || caster == vidofnir && action == ActionId.CauterizeVidofnir;

    public void OnActionResolved(ActionResolved action)
    {
        if (IsPairedDive(action.Caster, action.Action.ActionId) && action.Hits.Count == 0 && action.ExecutionId is { } execution)
            cleanDives[action.Caster] = execution;
    }

    public void OnActionReleased(ActionReleased release)
    {
        if (DragonsongFight.Of(world) is not { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true } ||
            !IsPairedDive(release.Caster, release.Action.ActionId) || release.Sequence == 0 ||
            !cleanDives.TryGetValue(release.Caster, out var execution) || execution != release.ExecutionId ||
            !releasedDives.Add(release.Caster) || releasedDives.Count != 2 || world.Party.ActiveMembers().Count() != 8) return;
        world.Party.LimitBreak.CreditDragonsongP5Mechanic(doomCleanse: false);
        Core.DiagnosticLog.Info($"[DragonsongMeteor] Both Cauterizes cleared, gauge={world.Party.LimitBreak.CurrentUnits}.");
    }

    private void Cauterize()
    {
        if (Member(state.GreenTarget) is not { } green) return;
        var at = DragonsongHelpers.Flat(green.Position);
        foreach (var (dragon, action) in new[] { (darkscale, Actions.CauterizeDarkscale), (vidofnir, Actions.CauterizeVidofnir) })
        {
            if (dragon is null) continue;
            dragon.SetRotation(FacingTo(dragon.Position, at));
            dragon.Cast(action);
        }
    }

    public void Tick(float delta, float elapsed)
    {
        if (!twistersUp && !poolsUp) return;
        foreach (var member in world.Party.ActiveMembers())
        {
            if (!member.IsAlive() || struck.Contains(member)) continue;
            var p = DragonsongHelpers.Flat(member.Position);
            var action = twistersUp && twisters.Any(t => Vector3.Distance(t, p) < TwisterRadius) ? Actions.TwisterTouched
                : poolsUp && pools.Any(z => z.Burning && Vector3.Distance(z.At, p) < PoolRadius) ? Actions.LiquidHeavenPool : null;
            if (action is null) continue;
            struck.Add(member);
            helpers.At(p)?.Cast(action, member);
        }
    }

    public void OnRunEnd(SimWorld worldParam)
    {
        helpers.Clear();
        stage.Clear();
        foreach (var tether in tethers) tether.Despawn();
        tethers.Clear();
        twisters.Clear();
        pools.Clear();
        twisterEffects.Clear(); poolEffects.Clear();
        struck.Clear();
        foreach (var dragon in fallen) dragon.Despawn();
        fallen.Clear();
        edges.Clear();
    }
}
