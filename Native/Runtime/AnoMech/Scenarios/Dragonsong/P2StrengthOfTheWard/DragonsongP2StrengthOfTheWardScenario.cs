using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardState;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;

// P2 opening and Strength of the Ward on cactbot's phase 2 timeline (0 = 550.0), mechanics per
// BossMod DSW2 (P2AscalonsMercyConcealed, P2StrengthOfTheWard1/2, HeavyImpact).
// UNVERIFIED: the Mercy cones come from the centre;
// tower spots are read off the Mogu diagram (P2 05m07s) at 12y
// around Thordan's side.
// The opening (video 2 and the logs): Thordan's speech box "反抗神明的光之战士啊……" (InstanceContentTextData
// 32601, P2 5.75s, before the first Mercy); Knights of the Round summons the eight knights of this
// mechanic onto a ring around him; "帝王的荣耀！" (13582, voice 8201185) as Strength of the Ward ends;
// the knights leap away at 32.9 and Thordan 0.3s later (untargetable 32.1), then each knight lands on
// its own spot. UNVERIFIED: the ring's radius and order (the video shows an even ring of eight).
public sealed class DragonsongP2StrengthOfTheWardScenario : IScenario
{
    public string Name => "Strength of the Ward";
    public IPhase Phase => DragonsongZone.Thordan;
    // The block starts this long before the old P2 8.6s start, for the opening speech box.
    public const float IntroLead = 3f;
    internal bool CountdownEnabled { get; set; }
    internal bool UsePrecast { get; set; }
    internal Func<SimWorld, bool>? PrepareFreshParty { get; set; }
    internal float? PulledAt { get; private set; }
    private float openingEndsAt;
    internal bool FromIntermission { get; set; }
    internal PartyRole MightTank => world != null && DragonsongFight.Of(world)?.HeelMightHolder is { } holder ? holder : PartyRole.OffTank;
    public float BgmSecondsAtStart => FromIntermission ? 0 : 8.6f - IntroLead;
    public bool SupportsSolo => true;
    public IReadOnlyList<IScenarioAi> AiStrats => [new DragonsongP2StrengthOfTheWardMoguAi()];

    // Tower spots around Thordan's bearing, at 12y.
    public static readonly float[] TowerOffsets = [0f, 45f, 90f, 180f, 270f, 315f];
    public const float TowerRadius = 12f;
    private const float TowerSize = 3f;
    // After the charge: the knight's Holy Bladedance visual, then six hits 0.446s apart (all three logs).
    private const int BladedanceHits = 6;
    private const float BladedanceVisualAfter = 2.09f;
    private const float BladedanceHitsAfter = 3.02f;
    private const float BladedanceHitGap = 0.446f;
    internal const float LastBladedanceHitAfterBash = BladedanceHitsAfter + (BladedanceHits - 1) * BladedanceHitGap;

    // The 8s effect covers Bash through +5.25. Leave time for the 25s recast and
    // native application before the first Might at 74.4, including a late weave.
    internal static float DanceShortAt(bool managed, PartyRole seat, uint? job) => !managed ? 43.56f + 2.7f :
        BashAt - (seat == PartyRole.OffTank && job == 21 ? 2f : .8f);

    private SimWorld world = null!;
    private DragonsongP2StrengthOfTheWardState state = null!;
    private SimEnemy? thordan, guerrique, hermenost, grinnaux;
    private const float SummonRadius = 9f;
    private readonly List<SimEnemy> spiralKnights = [];
    private readonly DragonsongChoreography.Stage stage = new();
    private SimEnemy? leftKnight, rightKnight;
    private readonly List<SimTether> bashTethers = [];
    private readonly DragonsongHelpers helpers = new();

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        world = worldParam;
        state = new DragonsongP2StrengthOfTheWardState(world.Rng, DragonsongTargets.For(world));
        spiralKnights.Clear();
        bashTethers.Clear();
        leftKnight = rightKnight = guerrique = hermenost = grinnaux = null;
        PulledAt = null;
        openingEndsAt = float.PositiveInfinity;
        float? earliestPull = CountdownEnabled ? DragonsongPullCountdown.Start(world) : null;
        var manualCountdown = earliestPull.HasValue && PullCountdown.PlayerInitiated(world);
        void Pull()
        {
            if (PulledAt.HasValue) return;
            PullCountdown.Pulled(world);
            PulledAt = world.Events.Elapsed;
            if (earliestPull.HasValue) world.Announce("开战！");
            StartOpening(selectedAi);
        }
        // With a fixed pull and no preparation, arm the timed cast synchronously below.
        if (UsePrecast && (!manualCountdown || PrepareFreshParty != null) && DragonsongFight.Of(world) is { } fight)
        {
            var prepare = PrepareFreshParty;
            PrepareFreshParty = null;
            var generation = fight.PhaseGeneration;
            var deadline = MathF.Max(world.Events.Elapsed + P1Knights.DragonsongP1KnightsScenario.PreparationTimeout, earliestPull ?? 0);
            fight.P2Preparing = prepare != null;
            if (prepare != null) SpawnThordanActor(false);
            var staged = prepare != null ? thordan : null;
            var activated = false;
            void Activate()
            {
                if (activated) return;
                activated = true;
                fight.P2Preparing = false;
                if (prepare == null) SpawnThordan();
                else
                {
                    P1Knights.DragonsongP1KnightsScenario.ActivateOpeningBoss(staged);
                    SpawnOpeningHelpers();
                }
            }
            if (manualCountdown) PullCountdown.OnAttack(world, () =>
            {
                fight.FinishOpeningPreparation();
                Activate();
                Pull();
            });
            void StartPrecast()
            {
                if (PulledAt.HasValue || DragonsongFight.Of(world) != fight || generation != fight.PhaseGeneration) return;
                bool prepared;
                try { prepared = prepare == null || prepare(world); }
                catch (InvalidOperationException error) when (manualCountdown)
                {
                    Core.DiagnosticLog.Warn("[P2Preparation] Unconfirmed opening support: " + error.Message);
                    prepared = true; // Continue with observed effects only, without replaying the support action.
                }
                if (!prepared && (!manualCountdown || world.Events.Elapsed < earliestPull))
                {
                    if (world.Events.Elapsed < deadline) world.Events.Add(.05f, StartPrecast);
                    else { fight.P2Preparing = false; staged?.Despawn(); world.Fail("P2: party preparation timed out before pull.", freeze: true); }
                    return;
                }
                if (!prepared) Core.DiagnosticLog.Warn("[P2Preparation] Countdown ended without full shield confirmation.");
                Activate();
                fight.WaitForOpeningCast(world, Pull, earliestPull, fixedTime: manualCountdown);
            }
            world.Events.Add(0f, StartPrecast);
            return;
        }
        if (earliestPull is { } due)
        {
            DragonsongPullCountdown.WaitForPull(world, due, SpawnThordan, Pull);
            PullCountdown.OnAttack(world, () =>
            {
                if (DragonsongFight.Of(world) is { } owner) owner.FinishOpeningPreparation();
                else SpawnThordan();
                Pull();
            });
        }
        else
        {
            world.Events.Add(0f, SpawnThordan);
            StartOpening(selectedAi);
        }
    }

    internal void StageOpening(int? selectedAi)
    {
        if (selectedAi != 0 || world.Events.Elapsed >= openingEndsAt || thordan is not { IsActive: true } ||
            DragonsongFight.Of(world) is not { SourceOwnsActions: true, SourceOwnsP1Support: true } fight) return;
        var current = fight.ResolveHolder(world, thordan, world.Party.Get(PartyRole.MainTank));
        var holder = current is ISimPartyMember tank && current.IsAlive()
            ? tank.Role : PartyRole.MainTank;
        foreach (var (seat, member) in world.Party.FilledSlots())
        {
            if (!MeleeApproach.CloseRange(member) && member.Position.Z > 0) continue;
            MeleeApproach.Stage(world, member, thordan.Position + DragonsongP2StrengthOfTheWardMoguAi.OpeningSpot(seat, holder));
        }
    }

    private void StartOpening(int? selectedAi)
    {
        var intro = FromIntermission ? 8.6f : IntroLead;
        openingEndsAt = world.Events.Elapsed + intro;
        if (selectedAi == 0 && DragonsongFight.Of(world) is { SourceOwnsActions: true })
            DragonsongFight.Plan(world, 0, PartyRole.MainTank, DragonsongFight.Move.Provoke, () => thordan, patience: 3f);
        if (FromIntermission)
        {
            DragonsongFight.Clock(world, 0f);
            if (UsePrecast) DragonsongFight.ReserveSoil(world, 60f);
            PulledAt ??= world.Events.Elapsed;
            if (UsePrecast && selectedAi is >= 0 && selectedAi < AiStrats.Count &&
                DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true } &&
                world.Party.GetByJobSeat(PartyRole.CasterDps) is SimPartyNpc { ClassJob: 25, NavigationEnabled: true })
                new AiManager(world).Move(0f, () => AiMove.Single(world.Party.SwapJobSeat(PartyRole.CasterDps), new Vector2(0, 3)),
                    jitter: 0f, casterArrivalTime: 6.5f);
            DragonsongAutoAttack.Swings(world, () => thordan, DragonsongAutoAttack.Id.KingThordan,
                PartyRole.MainTank, DragonsongAutoAttack.Times.P2Thordan, to: 8f);
            DragonsongFight.Plan(world, 5.5f, PartyRole.MainTank, DragonsongFight.Move.Rampart, () => thordan);
        }
        else world.Events.Add(0.1f, () =>
        {
            if (selectedAi == 0 && DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true } &&
                world.Party.Player is { } player && world.Party.IsBotDriven(player)) return;
            PlacePlayerBehindThordan();
        });
        world.Events.Add(FromIntermission ? 5.75f : .15f, () => DragonsongZone.Talk(world, thordan, BattleTalkLine.WarriorsOfLight, BNpcNameId.KingThordan));
        world.Events.Add(intro, () => Main(selectedAi));
    }

    // A direct start leaves the real player at the duty entrance, 18 y south of Thordan, while the bots already stand
    // on him: the player's Dragoon jogged in throwing Piercing Talon, its first melee GCD came at log 13.5 (the kills':
    // 1.3 s after their first hit) and its burst was cut off when he left (game run 2026-11-14 22:30). It starts at his
    // rear (he faces north), in melee range, as the kills' Dragoon is.
    private void PlacePlayerBehindThordan()
    {
        if (world.Party.Player is not { } player || thordan == null) return;
        var at = new Vector3(0f, 0f, thordan.HitboxRadius + player.HitboxRadius + 2.2f);
        player.SetPosition(new Placement(at, MathF.Atan2(-at.X, -at.Z)));
    }

    // The mechanics on their old clock (P2 log time = this + 8.6s).
    private void Main(int? selectedAi)
    {
        var protectDance = FromIntermission && DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true };
        state.PaladinTakesHeel = protectDance && world.Party.Get(PartyRole.MainTank)?.Proxy?.ClassJob == 21 &&
            world.Party.Get(PartyRole.OffTank)?.Proxy?.ClassJob == 19;
        if (selectedAi is { } idx && idx < AiStrats.Count)
            ((IScenarioAi<DragonsongP2StrengthOfTheWardState>)AiStrats[idx]).Run(state, world);
        // The shield healer keeps an Aetherflow stack for the Sacred Soil under Conviction (cast 41.8, hit +11.2),
        // which also covers Holy Bladedance; TH9 P2 laid it 5.4s before the first Bladedance hit. Without it the
        // opener's Excogitation and Lustrates spend all three (game runs 2026-11-13: Soil never cast).
        DragonsongFight.ReserveSoil(world, 53f);
        // The logged actors around the mechanics (P2 log time = this block + 8.6s, up to Sanctity).
        stage.Own(BNpcBaseId.KingThordan, () => thordan, 25544, 25541, 25581, 25555, 25548, 25550, 25542, 25543, DragonsongThordanMotion.LeapAction)
            .Own([BNpcBaseId.SerIgnasse, BNpcBaseId.SerPaulecrain, BNpcBaseId.SerVellguine], () => spiralKnights, 25556, ActionId.SkywardLeap)
            .Own(BNpcBaseId.SerAdelphel, () => rightKnight, 25297, 25298)
            .Own(BNpcBaseId.SerJanlenoux, () => leftKnight, 25297, 25298)
            .Own(BNpcBaseId.SerGuerrique, () => guerrique)
            .Own(BNpcBaseId.SerHermenost, () => hermenost, 25566)
            .Own(BNpcBaseId.SerGrinnaux, () => grinnaux)
            .Play(world, DragonsongChoreography.P2, offset: 8.6f, from: 8f, to: 93f, layouts: DragonsongChoreography.P2Layouts);
        if (!FromIntermission) DragonsongFight.Clock(world, 8.6f);
        DragonsongAutoAttack.Swings(world, () => thordan, DragonsongAutoAttack.Id.KingThordan, PartyRole.MainTank, DragonsongAutoAttack.Times.P2Thordan, offset: 8.6f, from: 8f, to: 93f);
        world.Events.Add(0f, () => thordan?.Cast(Actions.AscalonsMercyConcealed));
        // The tanks' cooldowns around the opening Mights and the Holy Shield Bash charges (P2 log time
        // = this + 8.6s, three kills): Rampart at 5.7-7.3, a short cooldown 2.1-4.7s after Mercy, both
        // tanks' 30% 1.9-4.5s after Dragon's Rage begins (Shadow Wall 54.7, 56.8; Vengeance 54.2;
        // Nebula 51.1, 54.3) and their short cooldowns 1.8-3.4s after it. Ancient Quaga's Reprisal,
        // party mitigation and healer cooldowns are its raidwide plan's (DragonsongFight.Raidwides).
        // On the opening Mights the logged main tank also carried the other tank's single-target
        // cooldown (Nascent Glint 1.6s before the first Might, Heart of Corundum 0.2s before and 0.9s
        // after) and a healer's (Aquaveil 2.0s before, Haima 4.2s before, The Bole and Exaltation):
        // its Mights went through at 0.42-0.65 with 7-56k absorbed, where Rampart and a short
        // cooldown alone let 0.72 through.
        if (protectDance)
        {
            // Cover all three opening cleaves while Holmgang is reserved for Bladedance.
            DragonsongFight.Plan(world, 1.3f, PartyRole.OffTank, DragonsongFight.Move.Reprisal, () => thordan);
            DragonsongFight.Plan(world, 2.1f, PartyRole.PhysRangedDps, DragonsongFight.Move.RangedParty, () => thordan);
        }
        if (!FromIntermission) DragonsongFight.Plan(world, 0f, PartyRole.MainTank, DragonsongFight.Move.Rampart, () => thordan);
        DragonsongFight.Plan(world, FromIntermission ? 4.7f : 2.5f, PartyRole.MainTank, DragonsongFight.Move.Short, () => thordan);
        // The three opening Mights are lethal when the local model does not settle the layered
        // shield receipts before the first hit. Reserve the tank invulnerability in the full P2
        // path so a lethal chain always uses the direct death-prevention fallback.
        if (!FromIntermission) DragonsongFight.Plan(world, 4.6f, PartyRole.MainTank, DragonsongFight.Move.Invulnerability, () => thordan, patience: 1.2f);
        DragonsongFight.Healers(world, 4.2f, DragonsongFight.Move.TankCooldown, PartyRole.MainTank, () => thordan);
        if (FromIntermission && DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            world.Party.Get(PartyRole.ShieldHealer)?.Proxy?.ClassJob == 28)
        {
            // TH9 SCH keeps the third stack for Soil. Both early Benisons belong to WHM.
            DragonsongFight.Plan(world, 3.4f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, () => thordan, PartyRole.MainTank);
            DragonsongFight.Plan(world, 56.175f - 8.6f, PartyRole.ShieldHealer, DragonsongFight.Move.HealerField, () => thordan);
        }
        else DragonsongFight.Healers(world, FromIntermission ? 3.4f : 4.6f, DragonsongFight.Move.TankShield, PartyRole.MainTank, () => thordan);
        // WHM applied both original Benison charges to the sword holder at 12.457 and 17.222.
        if (FromIntermission && world.Party.Get(PartyRole.RegenHealer)?.Proxy?.ClassJob == 24)
            DragonsongFight.Plan(world, 8.3f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, () => thordan, PartyRole.MainTank);
        DragonsongFight.Plan(world, 5.0f, PartyRole.OffTank, DragonsongFight.Move.TankCover, () => thordan, PartyRole.MainTank);
        if (protectDance && world.Party.Get(PartyRole.MainTank)?.Proxy?.ClassJob == 21)
        {
            DragonsongFight.Plan(world, 2.8f, PartyRole.MainTank, DragonsongFight.Move.ThrillOfBattle, () => thordan);
            DragonsongFight.Plan(world, 8.5f, PartyRole.MainTank, DragonsongFight.Move.Equilibrium, () => thordan);
        }
        if (protectDance)
        {
            // Benison has to land before the two tower groups separate beyond healing range.
            var shieldTank = state.PaladinTakesHeel ? PartyRole.OffTank : PartyRole.MainTank;
            DragonsongFight.Plan(world, state.PaladinTakesHeel ? BashAt - 7f : BashAt - 2f,
                PartyRole.RegenHealer, DragonsongFight.Move.TankShield, () => thordan, shieldTank);
            if (state.PaladinTakesHeel)
                DragonsongFight.Plan(world, BashAt - 6f, PartyRole.OffTank, DragonsongFight.Move.Rampart, () => thordan);
            if (world.Party.Get(PartyRole.MainTank)?.Proxy?.ClassJob == 21)
                DragonsongFight.Plan(world, state.PaladinTakesHeel ? BashAt - 1.4f : BashAt + .2f, PartyRole.MainTank, DragonsongFight.Move.Invulnerability, () => thordan);
            DragonsongFight.Plan(world, BashAt + 1f, PartyRole.OffTank, DragonsongFight.Move.TankCover, () => thordan, PartyRole.MainTank);
        }
        foreach (var tank in new[] { PartyRole.MainTank, PartyRole.OffTank })
        {
            // The split can leave one tank beyond the opposite healer's range. Cover Bash and
            // all six hits without spending Rampart, which may be needed for the Heel swap.
            if (protectDance && world.Party.Get(tank)?.Proxy?.ClassJob is 32 or 37)
                DragonsongFight.Plan(world, BashAt - 2.5f, tank, DragonsongFight.Move.SecondaryDefense, () => thordan);
            var majorAt = state.PaladinTakesHeel && tank == PartyRole.MainTank ? 68f : 43.56f + 2.5f;
            DragonsongFight.Plan(world, majorAt, tank, DragonsongFight.Move.Major, () => thordan);
            DragonsongFight.Plan(world, DanceShortAt(protectDance, tank, world.Party.Get(tank)?.Proxy?.ClassJob), tank, DragonsongFight.Move.Short, () => thordan);
        }
        world.Events.Add(3.0f, MercyCones);
        for (var hit = 0; hit < 3; hit++)
            world.Events.Add(6.2f + hit * 1.6f, () => thordan?.Cast(Actions.AscalonsMight, DragonsongFight.Tank(world, thordan, PartyRole.MainTank)));
        world.Events.Add(12.2f, () => DragonsongThordanMotion.Leap(world, thordan, new Placement(Vector3.Zero, MathF.PI)));
        world.Events.Add(13.3f, () => thordan?.Cast(ActionId.KnightsOfTheRound, animationLock: 2.1f));
        world.Events.Add(16.4f, () => thordan?.Cast(Actions.StrengthOfTheWard));
        world.Events.Add(SummonAt, Summon);
        world.Events.Add(GloryAt, () => world.Yell(thordan, NpcYellId.ImperialGloryP2, VoiceLineId.ImperialGlory));
        world.Events.Add(23.5f, () => thordan?.SetTargetable(false));
        world.Events.Add(KnightsLeaveAt, () => { foreach (var k in Ring) DragonsongChoreography.Stage.Hide(k); });
        world.Events.Add(ThordanLeavesAt, () => DragonsongChoreography.Stage.Hide(thordan));

        // Spiral Thrust, Lightning Storm and Heavy Impact.
        world.Events.Add(KnightsLandAt, LandFirstKnights);
        world.Events.Add(GrinnauxLandsAt, () => Land(grinnaux, Bearing(state.ThordanBearing, 15f)));
        world.Events.Add(27.0f, () => thordan?.Cast(Actions.LightningStorm));
        world.Events.Add(27.0f, () => { foreach (var knight in spiralKnights) knight.Cast(Actions.SpiralThrust); });
        world.Events.Add(27.0f, () => helpers.At(state.ImpactOrigin)?.Cast(Actions.HeavyImpactFirst));
        world.Events.Add(SpiralThrustAt - 0.3f, LightningStormSpreads);
        for (var ring = 1; ring < HeavyImpactRings; ring++)
        {
            var action = Actions.HeavyImpactRings[ring - 1];
            world.Events.Add(HeavyImpactAt(ring), () => helpers.At(state.ImpactOrigin)?.Cast(action));
        }
        // warp_start hid him at ThordanLeavesAt and 25540 doesn't undo it (seen in game): video 2 has him
        // back at the centre for the second Mercy (P2 ~44) before the leap to the edge.
        world.Events.Add(ThordanBackAt, () => stage.Reveal(thordan));
        world.Events.Add(35.1f, () => thordan?.Cast(Actions.AscalonsMercyConcealed));
        world.Events.Add(MercyConesAt, MercyCones);

        // Leaps, Dragon's Rage, the two Holy Shield Bash charges and the Conviction towers.
        world.Events.Add(ThordanEdgeAt, () =>
        {
            var edge = Bearing(state.ThordanBearing, DragonsongZone.RoundRadius);
            DragonsongThordanMotion.Leap(world, thordan, new Placement(edge, MathF.Atan2(-edge.X, -edge.Z)));
        });
        world.Events.Add(MercyConesAt, () =>
        {
            Land(leftKnight, state.KnightSpot(left: true));
            Land(rightKnight, state.KnightSpot(left: false));
        });
        world.Events.Add(40.5f, RepositionForSecondHalf);
        world.Events.Add(DimensionalCollapseAt, VoidZones);
        world.Events.Add(41.8f, () => hermenost?.Cast(Actions.Conviction));
        world.Events.Add(41.8f, Towers);
        world.Events.Add(LeapMarkerAt, MarkLeaps);
        world.Events.Add(BashTethersAt, BashTethers);
        world.Events.Add(43.56f, () => thordan?.Cast(Actions.DragonsRage));
        world.Events.Add(DragonsRageAt, () => { if (world.Party.Get(state.RageTarget) is { } target && target.IsAlive()) helpers.At(target.Position)?.Cast(Actions.DragonsRageAoe, target); });
        world.Events.Add(LeapAt, Leaps);
        world.Events.Add(BashAt, Bash);
        world.Events.Add(TowersAt, SoakCheck);
        world.Events.Add(52.66f, () => DragonsongThordanMotion.Leap(world, thordan, new Placement(Vector3.Zero, MathF.PI)));
        world.Events.Add(54.5f, ReturnThordan);
        world.Events.Add(KnightsWarpOutAt, KnightsWarpOut);

        world.Events.Add(55.0f, () => thordan?.Cast(Actions.AncientQuaga));
        world.Events.Add(67.2f, () => thordan?.Cast(Actions.HeavenlyHeel, DragonsongFight.Tank(world, thordan, PartyRole.MainTank)));
        if (state.PaladinTakesHeel)
            DragonsongFight.Plan(world, 65.8f, PartyRole.MeleeDpsA, DragonsongFight.Move.Feint, () => thordan);
        DragonsongFight.PlanHeel(world, 67.2f, () => thordan, provokeBack: true, allowPrecastProvoke: !FromIntermission || state.PaladinTakesHeel);
        for (var hit = 0; hit < 3; hit++)
            world.Events.Add(74.4f + hit * 1.65f, () => thordan?.Cast(Actions.AscalonsMight, DragonsongFight.Tank(world, thordan, PartyRole.OffTank)));
        world.Events.Add(80.59f, () => DragonsongThordanMotion.Leap(world, thordan, new Placement(Vector3.Zero, MathF.PI)));
        // The second summon (P2 90.31); its knights come down as Sanctity of the Ward begins.
        world.Events.Add(81.71f, () => thordan?.Cast(ActionId.KnightsOfTheRound, animationLock: 2.1f));
    }

    private void SpawnThordan()
    {
        SpawnThordanActor(true);
        SpawnOpeningHelpers();
    }

    private void SpawnThordanActor(bool active)
    {
        thordan = DragonsongPhaseActors.Spawn(world, new EnemySpawnConfig(BNpcBaseId.KingThordan, NameId: BNpcNameId.KingThordan, Level: Level,
            Targetable: active, Engaged: active, Placement: new Placement(Vector3.Zero, MathF.PI)));
    }

    private void SpawnOpeningHelpers()
    {
        // Eight void zones, six towers and Dragon's Rage in flight together at most; the pool is
        // round-robin, so it leaves room for the Mercy cones just before them.
        helpers.Spawn(world, 24);
    }

    private SimEnemy? Knight(uint baseId, uint nameId, Vector3 at, bool hidden = false)
        => world.SpawnEnemy(new EnemySpawnConfig(baseId, NameId: nameId, Level: Level, EnemyList: EnemyListMode.Never,
            Visibility: hidden ? SpawnVisibility.HiddenUntilShown : SpawnVisibility.Visible,
            Placement: new Placement(at, MathF.Atan2(-at.X, -at.Z))));

    private IEnumerable<SimEnemy> Ring => spiralKnights.Concat(new[] { guerrique, hermenost, leftKnight, rightKnight, grinnaux }).OfType<SimEnemy>();

    // The eight knights of this mechanic come down on an even ring around Thordan, each in the slot
    // nearest the side it will take.
    private void Summon()
    {
        uint[] bases = [BNpcBaseId.SerVellguine, BNpcBaseId.SerPaulecrain, BNpcBaseId.SerIgnasse];
        uint[] names = [BNpcNameId.SerVellguine, BNpcNameId.SerPaulecrain, BNpcNameId.SerIgnasse];
        var t = state.ThordanBearing;
        var wanted = new List<(uint Base, uint Name, float Bearing)>();
        for (var i = 0; i < 3; i++) wanted.Add((bases[i], names[i], state.SpiralKnights[i] * 45f));
        wanted.Add((BNpcBaseId.SerGuerrique, BNpcNameId.SerGuerrique, state.GuerriqueBearing));
        wanted.Add((BNpcBaseId.SerHermenost, BNpcNameId.SerHermenost, t + 180f));
        wanted.Add((BNpcBaseId.SerAdelphel, BNpcNameId.SerAdelphel, t - 135f));
        wanted.Add((BNpcBaseId.SerJanlenoux, BNpcNameId.SerJanlenoux, t + 135f));
        wanted.Add((BNpcBaseId.SerGrinnaux, BNpcNameId.SerGrinnaux, t));
        var free = Enumerable.Range(0, 8).ToList();
        foreach (var (baseId, nameId, bearing) in wanted)
        {
            var slot = free.OrderBy(s => MathF.Abs(MathF.IEEERemainder(s * 45f - bearing, 360f))).First();
            free.Remove(slot);
            var knight = Knight(baseId, nameId, Bearing(slot * 45f, SummonRadius), hidden: true);
            stage.Reveal(knight);
            if (knight is null) continue;
            if (baseId == BNpcBaseId.SerGuerrique) guerrique = knight;
            else if (baseId == BNpcBaseId.SerHermenost) hermenost = knight;
            else if (baseId == BNpcBaseId.SerAdelphel) rightKnight = knight;
            else if (baseId == BNpcBaseId.SerJanlenoux) leftKnight = knight;
            else if (baseId == BNpcBaseId.SerGrinnaux) grinnaux = knight;
            else spiralKnights.Add(knight);
        }
    }

    // A knight that left the ring comes down on its own spot, facing the middle.
    private void Land(SimEnemy? knight, Vector3 at)
    {
        if (knight is not { IsActive: true }) return;
        knight.SetPosition(new Placement(at, MathF.Atan2(-at.X, -at.Z)));
        stage.Reveal(knight);
    }

    private void LandFirstKnights()
    {
        for (var i = 0; i < spiralKnights.Count; i++)
            Land(spiralKnights[i], Bearing(state.SpiralKnights[i] * 45f, DragonsongZone.RoundRadius));
        Land(guerrique, state.ImpactOrigin);
        // Hermenost waits, hidden, on his side until the towers.
        if (hermenost is { IsActive: true } h)
        {
            var at = Bearing(state.ThordanBearing + 180f, DragonsongZone.RoundRadius);
            h.SetPosition(new Placement(at, MathF.Atan2(-at.X, -at.Z)));
        }
    }

    // A cone from the middle at each player's spot as the cast begins; dodged by moving off it.
    private void MercyCones()
    {
        foreach (var member in world.Party.ActiveMembers().Where(m => m.IsAlive()))
        {
            var at = DragonsongHelpers.Flat(member.Position);
            if (at.LengthSquared() < 1e-4f) at = new Vector3(0, 0, 1);
            helpers.At(Vector3.Zero, MathF.Atan2(at.X, at.Z))?.Cast(Actions.AscalonsMercyConcealedAoe);
        }
    }

    private void LightningStormSpreads()
    {
        foreach (var member in world.Party.ActiveMembers().Where(m => m.IsAlive()))
            helpers.At(member.Position)?.Cast(Actions.LightningStormAoe, member);
    }

    private void RepositionForSecondHalf()
    {
        stage.Reveal(hermenost);
        foreach (var knight in spiralKnights) knight.PlayActionTimeline(ActionTimelineId.WarpStart);
        DragonsongChoreography.Stage.Hide(guerrique);
    }

    private void MarkLeaps()
    {
        foreach (var role in state.Leapers)
            if (world.Party.Get(role) is { } member && member.IsAlive()) member.AttachLockonVfx(LockonId.SkywardLeap, "苍穹跳跃");
    }

    private void BashTethers()
    {
        foreach (var (knight, role) in new[] { (leftKnight, state.LeftBashTarget), (rightKnight, state.RightBashTarget) })
            if (knight.IsAlive() && world.Party.Get(role) is { } holder && holder.IsAlive())
                bashTethers.Add(world.Tether(knight!, End.Passable(holder), TetherId.HolyShieldBash));
    }

    private void Leaps()
    {
        foreach (var (role, knight) in state.Leapers.Zip(spiralKnights))
            if (world.Party.Get(role) is { } member && member.IsAlive())
            {
                // This action includes the knight's aerial reveal; a generic helper has no matching skeleton.
                knight.SetPosition(new Placement(DragonsongHelpers.Flat(member.Position), knight.Rotation));
                knight.Cast(Actions.SkywardLeap, member);
            }
    }

    private void Bash()
    {
        foreach (var tether in bashTethers)
        {
            if (!tether.IsActive || tether.A is not SimEnemy knight || tether.B is not { } target || !target.IsAlive()) continue;
            tether.Despawn();
            knight.Cast(Actions.HolyShieldBash, target);
            var heading = target.Position - knight.Position;
            var landing = heading.LengthSquared() > 25f ? target.Position - Vector3.Normalize(heading) * 5f : knight.Position;
            var k = knight;
            world.Events.Add(0.3f, () => k.SetPosition(new Placement(landing, MathF.Atan2(heading.X, heading.Z))));
            world.Events.Add(BladedanceVisualAfter, () => k.Cast(ActionId.HolyBladedance, animationLock: 2.6f));
            // The hits come from a helper on the knight (retail), so they don't cut its visual short.
            for (var hit = 0; hit < BladedanceHits; hit++)
                world.Events.Add(BladedanceHitsAfter + hit * BladedanceHitGap, () =>
                {
                    if (target.IsAlive()) helpers.At(k.Position, k.Rotation)?.Cast(Actions.HolyBladedanceHit, target);
                });
        }
        bashTethers.Clear();
    }

    // Eight void zones laid out on Thordan's bearing T in all three logs: 18y at T+45+90k, 9y at
    // T+90k (8y opposite a cardinal Thordan).
    private void VoidZones()
    {
        var t = state.ThordanBearing;
        for (var k = 0; k < 4; k++)
        {
            helpers.At(Bearing(t + 45f + k * 90f, 18f))?.Cast(Actions.DimensionalCollapseAoe);
            helpers.At(Bearing(t + k * 90f, k == 2 && t % 90f == 0f ? 8f : 9f))?.Cast(Actions.DimensionalCollapseAoe);
        }
    }

    private readonly List<Vector3> towerSpots = [];

    private void Towers()
    {
        towerSpots.Clear();
        foreach (var offset in TowerOffsets)
        {
            var at = Bearing(state.ThordanBearing + offset, TowerRadius);
            towerSpots.Add(at);
            helpers.At(at)?.Cast(Actions.ConvictionAoe);
        }
    }

    // An unsoaked tower sets off Eternal Conviction; tanks do not count (BossMod: forbidden soakers).
    private void SoakCheck()
    {
        var soakers = world.Party.ActiveMembers().Where(m => m.IsAlive() && m is ISimPartyMember { Role: not (PartyRole.MainTank or PartyRole.OffTank) });
        if (towerSpots.Any(spot => !soakers.Any(m => Vector3.Distance(DragonsongHelpers.Flat(m.Position), spot) <= TowerSize)))
            helpers.At(Vector3.Zero)?.Cast(Actions.EternalConviction);
    }

    private void ReturnThordan() => thordan?.SetTargetable(true);

    // Video 2: the knights finish their charges and blades and warp out together (white pillars,
    // P2 ~66.5) while Thordan begins Ancient Quaga; they are gone once the warp has played.
    // Guerrique left at the reposition.
    private void KnightsWarpOut()
    {
        var leaving = spiralKnights.Concat(new[] { leftKnight, rightKnight, hermenost, grinnaux }).OfType<SimEnemy>().ToArray();
        foreach (var knight in leaving) DragonsongChoreography.Stage.Hide(knight);
        world.Events.Add(KnightsGoneAfter, () =>
        {
            foreach (var knight in leaving.Append(guerrique).OfType<SimEnemy>()) knight.Despawn();
            spiralKnights.Clear();
        });
    }

    public void OnRunEnd(SimWorld world)
    {
        helpers.Clear();
        stage.Clear();
        spiralKnights.Clear();
        foreach (var tether in bashTethers) tether.Despawn();
        bashTethers.Clear();
    }
}
