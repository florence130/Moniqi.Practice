using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P6Dragons.DragonsongP6State;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P6Dragons;

// From Hallowed Wings II to the end: wings with Hot Tail or Hot Wing, the third vow pass, Wyrmsbreath
// II (no crossing; fire burns Boiling, ice Freezing, logged), Pyretic on the Boiling, both dragons'
// Cauterize down the two halves (each led by a tank; Boiling must not stand in Nidhogg's, Freezing not
// in Hraesvelgr's: BossMod P6TouchdownCauterize), Touchdown, the last pass, and the interlude to P7
// (see the state). UNVERIFIED: the exact Pyretic movement penalty and Touchdown's
// falloff (fatal inside 10y of the centre or of 25y south).
public sealed class DragonsongP6TouchdownScenario : DragonsongP6ScenarioBase
{
    public override string Name => "Touchdown";
    public override float Offset => 107f;
    private bool UsesKillGate => DragonsongFight.Of(world)?.Progression is { IsCurrent: true };
    public override bool CanComplete => !UsesKillGate || sceneComplete;
    protected override float ChoreographyEnd => UsesKillGate ? RevengeCastAt : base.ChoreographyEnd;
    private bool nidhoggDeparted, hraesvelgrDeparted, interludeStarted, sceneComplete;
    internal const float InterludeAfterLastKill = 10.28f;
    // UNVERIFIED native dialogue offset from Hraesvelgr's lethal hit.
    private const float ThanksAfterKill = .44f;

    private EnemyDamageSourceAuthority? resentment;
    private SimEnemy? kingThordan, dragonKing, estinien, alphinaud, leftEye, rightEye;
    private SimEnemy? firstAbsorption, secondAbsorption, shockwaveCaster, alternativeEndCaster;
    private readonly List<SimTether> eyeTethers = [];
    private const uint EstinienBase = 0x333F, EstinienName = 11312, AlphinaudBase = 0x35C9, AlphinaudName = 4130;
    // The eyes start beside Estinien (29050's logged spots) and stand 10y out after it.
    private const float EyesNear = 2f, EyesFar = 10f;
    // Estinien is a c0501 human. His DSR timelines are human_sp130-132, and Resentment (from the cue) is
    // 131. UNVERIFIED order: 132 (5.5s, no effect) as he struggles from his arrival, and 130 (his sound
    // and effect, ending on zetu_ded) as he collapses after Resentment, lying there until he is
    // carried away.
    private const ushort EstinienStruggles = 8774, EstinienCollapses = 8772;
    private const float EstinienCollapsesAt = 185.4f;
    // P7's floor (weather 47). The floor's blue glow (video 2, 199.8-215) is not reproduced: weather
    // 48 gives a round golden arena and 46 (P5's) P5's round arena (batch zd), so it is no weather row.
    private const byte DragonKingWeather = 47;
    private const uint AbsorbFirst = 29365, AbsorbSecond = 25588, EyeFlight = 25587;
    private const float AbsorbAt = 201.40f;
    // Both absorption TMBs resolve on m0105 and last 100 frames. The anonymous retail casters
    // are distinct from the flying eyes; the generic helper's model 0 cannot resolve these TMBs.
    // UNVERIFIED native placement/visibility: retain the existing Thordan origin while supplying
    // the required eye skeleton on two untargetable, unnamed presentation helpers.
    private const uint AbsorptionModel = 3140;
    private const float AbsorptionLifetime = 4f;
    // mon_sp/d1053/hide/mon_sp002 (Thordan) and mon_sp/m0678/hide/mon_sp001 (the Dragon-king): see
    // TransformAt.
    private const ushort ThordanTransforms = 4574, DragonKingTransforms = 4573;
    private static readonly Vector3 ThordanSpot = new(0, 0, -12);
    // Video 2: the transformation stands on the floor until 205, then rises above the north rim by
    // 206.5 and charges up there until the slash. ESTIMATED height (from video 2's camera): 5y.
    private const float RisesAt = 205.0f, RiseSeconds = 1.5f, RiseHeight = 5f;
    // P6's track plays through the slash and stops after the shatter: it is turned down to silence
    // over 3s (heard on the clears, 2026-11-03 report), 2.5s before P7's boss lands.
    private const float MusicFadesAt = 219.1f;
    private const float MusicFadeSeconds = 3f;
    // hide/mon_sp006: his dying roar, faded out by 4.97s.
    private const ushort NidhoggLeaves = 4578;
    private const float NidhoggLeavesSeconds = 5.0f;

    protected override void Reset()
    {
        resentment?.Retire();
        resentment = new(world, () => estinien, ActionId.Resentment);
        kingThordan = dragonKing = estinien = alphinaud = leftEye = rightEye = null;
        firstAbsorption = secondAbsorption = shockwaveCaster = alternativeEndCaster = null;
        eyeTethers.Clear();
        nidhoggDeparted = hraesvelgrDeparted = interludeStarted = sceneComplete = false;
    }

    protected override void OwnActors(DragonsongChoreography.Stage stage)
        => stage.Own(BNpcBaseId.LeftEye, () => leftEye, EyeFlight).Own(BNpcBaseId.RightEye, () => rightEye, EyeFlight)
            .Own(EstinienBase, () => estinien, ActionId.Resentment).Own(AlphinaudBase, () => alphinaud);

    // Turned toward Thordan, so the flight heads for him, and aimed at him as in the logs.
    private void FlyIntoThordan(SimEnemy? eye)
    {
        if (eye is not { IsActive: true } || kingThordan is null) return;
        eye.SetRotation(FacingTo(Flat(eye), Flat(kingThordan)));
        eye.Cast(Actions.Shown(EyeFlight), kingThordan);
    }

    // A tether sent before both ends exist on the client is lost, so it waits for them (a second at most).
    private void TetherEyesOnceDrawn(float deadline)
    {
        if (estinien is null) return;
        static bool Drawn(SimEnemy? actor) => actor is null || actor.Proxy is { Exists: true, IsModelReady: true };
        if (!(Drawn(estinien) && Drawn(leftEye) && Drawn(rightEye)) && world.Events.Elapsed < deadline)
        {
            world.Events.Add(0.05f, () => TetherEyesOnceDrawn(deadline));
            return;
        }
        if (leftEye is not null) eyeTethers.Add(world.Tether(leftEye, estinien, TetherId.LeftEyeToEstinien));
        if (rightEye is not null) eyeTethers.Add(world.Tether(rightEye, estinien, TetherId.RightEyeToEstinien));
    }

    // Thordan appears and transforms in one timeline; the Dragon-king, at his spot, plays the other
    // half. Both are drawn at once and kept transparent by their timelines until they fade in.
    private void PrepareTransformation()
    {
        kingThordan = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.KingThordanP5, NameId: BNpcNameId.KingThordan, Level: Level,
            EnemyList: EnemyListMode.Manual, Visibility: SpawnVisibility.HiddenUntilPopIn, Placement: new Placement(ThordanSpot, Facing(180f))));
        dragonKing = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.DragonKingThordan, NameId: BNpcNameId.DragonKingThordan, Level: Level,
            EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.HiddenUntilPopIn, Placement: new Placement(ThordanSpot, Facing(180f))));
        firstAbsorption = AbsorptionCarrier();
        secondAbsorption = AbsorptionCarrier();
        shockwaveCaster = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Helper, NameId: BNpcNameId.KingThordan,
            Level: Level, EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper,
            Placement: new Placement(ThordanSpot, 0f)));
        alternativeEndCaster = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Helper, NameId: BNpcNameId.DragonKingThordan,
            Level: Level, EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper,
            Placement: new Placement(ThordanSpot, 0f)));
    }

    private void ShowTransformation()
    {
        var deadline = world.Events.Elapsed + 1f;
        void Reveal()
        {
            if (kingThordan is not { IsActive: true } || dragonKing is not { IsActive: true }) return;
            if (world.Events.Elapsed < deadline && (kingThordan.Proxy is not { Exists: true, IsModelReady: true }
                || dragonKing.Proxy is not { Exists: true, IsModelReady: true }))
            {
                world.Events.Add(.05f, Reveal);
                return;
            }
            kingThordan.PlayActionTimeline(ThordanTransforms);
            dragonKing.PlayActionTimeline(DragonKingTransforms);
            kingThordan.ActorControl.PopIn(0);
            dragonKing.ActorControl.PopIn(0);
            kingThordan.SetVisibleInEnemyList(true);
        }
        Reveal();
    }

    private SimEnemy? AbsorptionCarrier() => world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Helper,
        Level: Level, EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.HiddenUntilShown,
        ModelCharaId: AbsorptionModel, Placement: new Placement(ThordanSpot, 0f)));

    private void Absorb(SimEnemy? carrier, uint action)
    {
        if (carrier is not { IsActive: true } || kingThordan is not { IsActive: true }) return;
        carrier.Cast(Actions.Shown(action, AbsorptionLifetime), kingThordan);
        world.Events.Add(AbsorptionLifetime, () => carrier.Despawn());
    }

    // Lifted in 60 Hz steps so the rise has no visible 10 Hz staircase.
    private void Rise()
    {
        const float stepSeconds = 1f / 60f;
        var steps = (int)MathF.Round(RiseSeconds / stepSeconds);
        for (var i = 1; i <= steps; i++)
        {
            var at = new Placement(ThordanSpot + new Vector3(0, RiseHeight * i / steps, 0), Facing(180f));
            world.Events.Add(stepSeconds * i, () =>
            {
                if (kingThordan is { IsActive: true }) kingThordan.SetPosition(at);
                if (dragonKing is { IsActive: true }) dragonKing.SetPosition(at);
            });
        }
    }

    private SimEnemy? Interlude(uint baseId, uint nameId, Vector3 at, float rotation, bool hostile = true, byte? battalionOverride = null)
    {
        var actor = world.SpawnEnemy(new EnemySpawnConfig(baseId, NameId: nameId, Level: Level, EnemyList: EnemyListMode.Never,
            Visibility: SpawnVisibility.HiddenUntilShown, IsHostile: hostile, Placement: new Placement(at, rotation),
            BattalionOverride: battalionOverride));
        stage.Reveal(actor);
        return actor;
    }

    private void EyesArrive(Action<float, Action> at, float eyesAt)
    {
        at(eyesAt, () =>
        {
            estinien = Interlude(EstinienBase, EstinienName, Vector3.Zero, Facing(0f), hostile: false, battalionOverride: 4);
            alphinaud = Interlude(AlphinaudBase, AlphinaudName, new Vector3(6.98f, 0, 7.99f), Facing(315f), hostile: false);
            leftEye = Interlude(BNpcBaseId.LeftEye, BNpcNameId.LeftEye, new Vector3(EyesNear, 0, 0), Facing(270f));
            rightEye = Interlude(BNpcBaseId.RightEye, BNpcNameId.RightEye, new Vector3(-EyesNear, 0, 0), Facing(90f));
        });
        // After his reveal (warp_end), which the timeline would otherwise cut.
        at(eyesAt + 1.5f, () => PlayOnceDrawn(estinien, EstinienStruggles, world.Events.Elapsed + 1.5f));
        at(eyesAt + EyeTethersAt - EyesAt, () => TetherEyesOnceDrawn(world.Events.Elapsed + 1f));
    }

    private void InterludeAfterTheDragons(Action<float, Action> at)
    {
        at(CallEstinienAt, () => DragonsongZone.SayYell(world, alphinaud, AlphinaudName, NpcYellId.CallEstinien));
        at(EstinienCollapsesAt, () => estinien?.PlayActionTimeline(EstinienCollapses));
        at(EstinienCryAt, () => DragonsongZone.SayYell(world, estinien, EstinienName, NpcYellId.EstinienCry));
        // 29050 plays from the stage cue; the eyes end up 10y out (they stay tethered).
        // The red flash covers the eyes separating (video 2). Preserve their inward facing and tethers.
        for (var step = 1; step <= 6; step++)
        {
            var radius = EyesNear + (EyesFar - EyesNear) * step / 6f;
            at(EyesMoveAt + step * .1f, () =>
            {
                leftEye?.SetPosition(new Placement(new Vector3(radius, 0, 0), Facing(270f)));
                rightEye?.SetPosition(new Placement(new Vector3(-radius, 0, 0), Facing(90f)));
            });
        }
        at(ThatIsThordanAt, () => DragonsongZone.SayYell(world, alphinaud, AlphinaudName, NpcYellId.ThatIsThordan));
        at(FusionPathAt, () => DragonsongZone.SayYell(world, alphinaud, AlphinaudName, NpcYellId.FusionPath));
        at(CarryEstinienAt, () => DragonsongZone.SayYell(world, alphinaud, AlphinaudName, NpcYellId.CarryEstinien));
        at(AlliesLeaveAt, () =>
        {
            DragonsongChoreography.Stage.Hide(estinien);
            DragonsongChoreography.Stage.Hide(alphinaud);
        });
        at(AlliesLeaveAt + 1.3f, () => { estinien?.Despawn(); alphinaud?.Despawn(); });
        at(EyesMoveAt, () => estinien?.Cast(Actions.Resentment with { SourceAuthority = resentment }));
        // Separate sources preserve the flying eyes and both halves of Thordan's transformation.
        at(AbsorbAt, () => Absorb(firstAbsorption, AbsorbFirst));
        at(AbsorbAt + 0.18f, () => Absorb(secondAbsorption, AbsorbSecond));
        at(LeftEyeFliesAt, () =>
        {
            foreach (var t in eyeTethers) t.Despawn();
            eyeTethers.Clear();
            FlyIntoThordan(leftEye);
        });
        at(RightEyeFliesAt, () => FlyIntoThordan(rightEye));
        // Removed without a warp: a hide would play its vanish effect where the eye's model reappears.
        at(LeftEyeFliesAt + EyeFlightSeconds, () => leftEye?.Despawn());
        at(RightEyeFliesAt + EyeFlightSeconds, () => rightEye?.Despawn());
        at(RisesAt, Rise);
        at(FloorChangesAt, () => world.Map.SetWeather(DragonKingWeather, 1f));
        at(TransformAt - 2f, PrepareTransformation);
        at(TransformAt, ShowTransformation);
        at(ShockwaveAt, () => (shockwaveCaster ?? helpers.At(ThordanSpot))?.Cast(Actions.ShockwaveP7));
        at(ShockwaveAt, () => world.Map.SetWeather(PhaseEnvironment.EvilSkyWeather, 1.2f));
        at(AlternativeEndAt, () => (alternativeEndCaster ?? helpers.At(ThordanSpot))?.Cast(Actions.AlternativeEnd));
        at(AlternativeEndAt, () =>
        {
            kingThordan?.SetVisibleInEnemyList(false);
            world.Party.LimitBreak.CreditDragonsongAlternativeEnd();
        });
        at(MusicFadesAt, () => { if (!Plugin.Config.SuppressBgm) world.FadeOutBgm(MusicFadeSeconds); });
        at(193.2f, () => DragonsongZone.Talk(world, kingThordan, BattleTalkLine.Witness, BNpcNameId.KingThordan));
        at(NarrationAt, () => DragonsongZone.Narrate(world, BattleTalkLine.P7Narration));
        at(EndAt - 1.4f, () =>
        {
            kingThordan?.Despawn();
            dragonKing?.Despawn();
            shockwaveCaster?.Despawn();
            alternativeEndCaster?.Despawn();
        });
        at(EndAt, () => sceneComplete = true);
    }

    protected override void Stage()
    {
        HallowedWings(Wings2CastAt, Wings2At, state.Wings2Left, state.Wings2Far, second: true);
        HotTailOrWing(Tail2CastAt, state.Tail2);
        Wyrmsbreath(Tethers2At, Wyrmsbreath2CastAt, Breaths2At, state.Tethers2, state.Glow2, second: true);
        At(BothTakeOffAt, () => { TakeOffOnceDrawn(hraesvelgr); TakeOffOnceDrawn(nidhogg); });
        Unseen(BothTakeOffAt + TakeOffHides, () => hraesvelgr);
        Unseen(BothTakeOffAt + TakeOffHides, () => nidhogg);
        ShownAt(BothTakeOffAt + TakeOffShows, () => hraesvelgr, new Placement(new Vector3(-11 * state.FinalNidhoggSide, 0, -34), Facing(180f)));
        ShownAt(BothTakeOffAt + TakeOffShows, () => nidhogg, new Placement(new Vector3(11 * state.FinalNidhoggSide, 0, -34), Facing(180f)));
        // Unseen after the dives until Touchdown lands them.
        Unseen(CauterizeBothCastAt + CauterizeLands, () => hraesvelgr);
        Unseen(CauterizeBothCastAt + CauterizeLands, () => nidhogg);
        At(CauterizeBothCastAt, () =>
        {
            hraesvelgr?.Cast(Actions.CauterizeLaneHraesvelgr);
            nidhogg?.Cast(Actions.CauterizeLaneNidhogg);
        });
        foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
        {
            Func<SimEnemy?> dragon = role == PartyRole.MainTank ? () => nidhogg : () => hraesvelgr;
            var cast = CauterizeBothCastAt - Clock;
            if (!P7DragonKing.DragonsongP7MoguAi.SaveDiveInvulnerability(world, role))
            {
                DragonsongFight.Plan(world, cast + 1.8f, role, DragonsongFight.Move.Invulnerability, dragon);
                continue;
            }
            DragonsongFight.Plan(world, cast - .5f, role, DragonsongFight.Move.Bulwark, dragon, patience: 4f);
            DragonsongFight.Plan(world, cast - .5f, role, DragonsongFight.Move.ThrillOfBattle, dragon, patience: 4f);
            DragonsongFight.Plan(world, cast + .5f, role, DragonsongFight.Move.SecondaryDefense, dragon, patience: 2.5f);
            DragonsongFight.Plan(world, cast + 2.3f, role, DragonsongFight.Move.Short, dragon, patience: 2.1f);
            DragonsongFight.Plan(world, cast + .3f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, dragon, role, patience: 3.5f);
            DragonsongFight.Plan(world, cast + 1.1f, PartyRole.ShieldHealer, DragonsongFight.Move.TankCooldown, dragon, role, patience: 3f);
            DragonsongFight.Plan(world, cast + 1.8f, PartyRole.RegenHealer, DragonsongFight.Move.TankCooldown, dragon, role, patience: 2.6f);
        }
        // Both land (27968's show/mon_sp001 starts them unseen; Nidhogg's from the stage cue), moved
        // there just before: Hraesvelgr south facing north, Nidhogg in the middle facing south.
        At(TouchdownAt - 0.1f, () =>
        {
            hraesvelgr?.SetPosition(new Placement(new Vector3(0, 0, 25), Facing(0f)));
            nidhogg?.SetPosition(new Placement(Vector3.Zero, Facing(180f)));
        });
        At(TouchdownTargetableAt, () => { hraesvelgr?.SetTargetable(true); nidhogg?.SetTargetable(true); });
        At(TouchdownAt, () => hraesvelgr?.Cast(Actions.Shown(ActionId.Touchdown)));
        At(TouchdownAoeAt, () =>
        {
            helpers.At(Vector3.Zero)?.Cast(Actions.TouchdownAoe);
            helpers.At(new Vector3(0, 0, 25))?.Cast(Actions.TouchdownAoe);
        });
        At(RevengeCastAt, () =>
        {
            if (UsesKillGate)
            {
                if (nidhogg != null)
                {
                    nidhogg.RetainDefeatedBodyUntilDespawn = true;
                    nidhogg.CustomDefeatTimeline = NidhoggLeaves;
                }
                if (hraesvelgr != null)
                    hraesvelgr.RetainDefeatedBodyUntilDespawn = true;
            }
            nidhogg?.Cast(Actions.Shown(ActionId.RevengeOfTheHordeP6));
            hraesvelgr?.Cast(Actions.Shown(ActionId.RevengeOfTheHordeP6));
        });
        if (UsesKillGate) return;
        // Hraesvelgr is beaten first (his cast stops, his thanks follow), Nidhogg leaves with his own
        // roar, then Hraesvelgr dies.
        At(HraesvelgrDownAt, () =>
        {
            ClearDiveStatus(hraesvelgr, StatusId.Frostbite);
            hraesvelgr?.CancelCast(CastCancelReason.Interrupted);
        });
        At(NidhoggFallsAt, () =>
        {
            state.Vows.End(world);
            ClearDiveStatus(nidhogg, StatusId.Burns);
            nidhogg?.CancelCast(CastCancelReason.Interrupted);
            nidhogg?.SetTargetable(false);
            nidhogg?.PlayActionTimeline(NidhoggLeaves);
        });
        At(NidhoggFallsAt + NidhoggLeavesSeconds, () => nidhogg?.Despawn());
        At(HraesvelgrFallsAt, () => hraesvelgr?.Defeat(corpseFadeDelay: 3f));
        EyesArrive(At, EyesAt);
        InterludeAfterTheDragons(At);
        At(171.8f, () => DragonsongZone.Talk(world, hraesvelgr, BattleTalkLine.ThankYou, BNpcNameId.Hraesvelgr));
    }

    private void AfterKill(float time, Action action) => world.Events.Add(MathF.Max(0, time - world.Events.Elapsed), action);

    private void ClearDiveStatus(SimEnemy? dragon, ushort id)
    {
        if (dragon == null) return;
        foreach (var member in world.Party.AllMembers())
            member.FindStatus(id, dragon.GameObjectId)?.Despawn();
    }

    public override void OnStatusAdded(StatusAdded added)
    {
        if (added is not { Caster: SimEnemy dragon, Action: { } action, Holder: { } member } ||
            !((added.StatusId == StatusId.Burns && action.ActionId == ActionId.CauterizeNidhogg && dragon == nidhogg) ||
              (added.StatusId == StatusId.Frostbite && action.ActionId == ActionId.CauterizeHraesvelgr && dragon == hraesvelgr)) ||
            world.Numbers is not { ConfirmsIncomingDamage: true } numbers ||
            member.FindStatus(added.StatusId, dragon.GameObjectId) is not { DamageOrigin: { } origin } status) return;

        // Moeshen P6F and the clear logs put a tank tick near 20k. Exact base
        // damage and individual server tick offsets are estimates. Re-evaluate
        // mitigation each tick, only while the original grant is still present.
        var hit = new IncomingHit(DiveTickDamage, DiveTickDamage, DiveTickDamage, DiveTickDamage);
        var owner = world;
        var context = owner.DamageContext;
        // Holmgang can leave a front tank at 1 HP. Use the tank's available
        // short cooldown after the dive, covering ticks and both landings.
        if (member is ISimPartyMember seat && seat.Role.IsTank() &&
            DragonsongFight.Of(owner) is { SourceOwnsP6Healing: true } fight &&
            DragonsongFight.AutomaticPartyMember(owner, owner.Party.SwapJobSeat(seat.Role)) == member &&
            !fight.RechargingAt(member, DragonsongFight.Move.Short, owner.Events.Elapsed + DiveTickSeconds))
            DragonsongFight.Plan(owner, .35f, owner.Party.SwapJobSeat(seat.Role), DragonsongFight.Move.Short,
                () => dragon, patience: DiveTickSeconds);
        var first = DiveTickSeconds - owner.Events.Elapsed % DiveTickSeconds;
        var rng = owner.Stream("dsr-p6-dive-damage");
        for (int i = 0; i < DiveTickCount; i++)
        {
            int ordinal = i;
            owner.Events.Add(first + DiveTickSeconds * i, () =>
            {
                if (owner.DamageContext != context || !dragon.IsAlive() || !member.IsAlive() ||
                    !status.IsActive || status.DamageOrigin != origin || member.PracticeProtected) return;
                var damage = IncomingDamage.Taken(member, hit, DamageKind.Magic, rng, out _,
                    numbers.EnemyDebuffs(dragon), numbers.HpScale(member), includeShields: false, numbers: numbers, deferHpFloor: true);
                origin.ApplyTick(owner, status, ordinal, damage, DamageKind.Magic,
                    added.StatusId == StatusId.Burns ? "邪炎俯冲的火伤" : "圣力俯冲的冻伤");
            });
        }
    }

    public override void Tick(float delta, float elapsed)
    {
        if (UsesKillGate && DragonsongFight.Of(world)?.Progression is { Failed: false } progress)
        {
            if (!nidhoggDeparted && progress.TryDefeat(BNpcBaseId.NidhoggP6, out var nid, out var nidAt))
            {
                nidhoggDeparted = true;
                state.Vows.End(world);
                ClearDiveStatus(nid, StatusId.Burns);
                nid?.SetTargetable(false);
                AfterKill(nidAt + NidhoggLeavesSeconds, () => nid?.Despawn());
            }
            if (!hraesvelgrDeparted && progress.TryDefeat(BNpcBaseId.HraesvelgrP6, out var hrae, out var hraeAt))
            {
                hraesvelgrDeparted = true;
                ClearDiveStatus(hrae, StatusId.Frostbite);
                AfterKill(hraeAt + ThanksAfterKill, () => DragonsongZone.Talk(world, hrae, BattleTalkLine.ThankYou, BNpcNameId.Hraesvelgr));
                AfterKill(hraeAt + 5.05f, () => hrae?.Despawn());
            }
            if (!interludeStarted && progress.Defeated)
            {
                interludeStarted = true;
                var at = progress.DefeatedAt + InterludeAfterLastKill;
                EyesArrive(AfterKill, at - (EyesMoveAt - EyesAt));
                stage.Play(world, DragonsongChoreography.P6,
                    offset: EyesMoveAt - (at - world.Events.Elapsed), from: EyesMoveAt, to: EndAt);
                InterludeAfterTheDragons((time, action) => AfterKill(at + time - EyesMoveAt, action));
            }
        }
        base.Tick(delta, elapsed);
    }

    public override void OnRunEnd(SimWorld worldParam)
    {
        base.OnRunEnd(worldParam);
        resentment?.Retire();
        firstAbsorption?.Despawn();
        secondAbsorption?.Despawn();
        shockwaveCaster?.Despawn();
        alternativeEndCaster?.Despawn();
        firstAbsorption = secondAbsorption = shockwaveCaster = alternativeEndCaster = null;
    }
}
