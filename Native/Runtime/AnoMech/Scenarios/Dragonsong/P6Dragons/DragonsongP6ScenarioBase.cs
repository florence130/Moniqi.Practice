using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P6Dragons.DragonsongP6State;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P6Dragons;

// The dragons' phase in three blocks on one P6 clock (template method): each block starts `Offset`
// seconds into the phase (the first `Lead` seconds before it, for the dragons' descent) and stages its
// part with the shared mechanics here. Mortal Vow is a status,
// so in a chained run it carries over; a block run alone hands it to whoever Mogu's order says holds
// it by then. UNVERIFIED: breath cones' half-angle (8°: under the 9.2° the logs allow), Mortal Vow passed to two at
// once being fatal and the exact duration of persistent ground damage.
public abstract class DragonsongP6ScenarioBase : IScenario
{
    public abstract string Name { get; }
    public IPhase Phase => DragonsongZone.Dragons;
    public bool SupportsSolo => true;
    public virtual bool CanComplete => true;
    public IReadOnlyList<IScenarioAi> AiStrats => [new DragonsongP6MoguAi(Clock)];

    public object SettingsOverrides => overrides;
    private readonly DragonsongP6StateOverrides overrides = new();

    public abstract float Offset { get; }
    // Seconds the block runs before P6 time `Offset`, and the P6 time at its start.
    protected virtual float Lead => 0f;
    protected float Clock => Offset - Lead;
    // Where the next block takes over (the last runs to the phase's end).
    private float BlockEnd => Offset < 62f ? 62f : Offset < 107f ? 107f : DragonsongP6State.EndAt;
    protected virtual float ChoreographyEnd => BlockEnd;
    public float BgmSecondsAtStart => Clock;
    protected abstract void Stage();

    // BossMod guesses 10° ("TODO verify"); in the logs players 9.2° off another's breath survived.
    private const float BreathHalfAngle = 8f * MathF.PI / 180f;
    private const float VowRadius = 5f;

    protected SimWorld world = null!;
    protected DragonsongP6State state = null!;
    internal DragonsongP6State? ContinuedState { get; set; }
    internal DragonsongP6State CurrentState => state;
    protected readonly DragonsongHelpers helpers = new();
    protected SimEnemy? nidhogg, hraesvelgr;
    protected readonly DragonsongChoreography.Stage stage = new();
    private readonly List<SimTether> tethers = [];
    private IScenarioAi<DragonsongP6State>? selectedStrategy;
    private long presentationGeneration;
    private SimCharacter? expiredVowHolder;
    protected readonly HashSet<SimCharacter> struck = [];

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        presentationGeneration++;
        world = worldParam;
        state = ContinuedState ?? new DragonsongP6State(world.Rng, overrides);
        ContinuedState = null;
        tethers.Clear(); struck.Clear();
        expiredVowHolder = null;
        Reset();
        selectedStrategy = null;
        if (selectedAi is { } idx && idx < AiStrats.Count)
        {
            selectedStrategy = (IScenarioAi<DragonsongP6State>)AiStrats[idx];
            selectedStrategy.Run(state, world);
        }
        world.Events.Add(0f, Spawn);
        // The dragons' other logged casts and the allies (Ysayle, Haurchefant) over this block's stretch.
        stage.Own(BNpcBaseId.NidhoggP6, () => nidhogg, ActionId.DreadWyrmsbreathNormal, ActionId.DreadWyrmsbreathGlow, ActionId.MortalVowApply,
                ActionId.AkhAfahNidhogg, ActionId.AkhAfahNidhoggAoe, ActionId.CauterizeNidhogg, ActionId.WrothFlames, ActionId.AkhMornFirst, ActionId.AkhMornRest,
                ActionId.HotTail, ActionId.HotWing, ActionId.RevengeOfTheHordeP6)
            .Own(BNpcBaseId.HraesvelgrP6, () => hraesvelgr, ActionId.GreatWyrmsbreathNormal, ActionId.GreatWyrmsbreathGlow, ActionId.AkhAfahHraesvelgr, ActionId.AkhAfahHraesvelgrAoe,
                ActionId.HallowedWingsLeftNear, ActionId.HallowedWingsLeftFar, ActionId.HallowedWingsRightNear, ActionId.HallowedWingsRightFar,
                ActionId.CauterizeHraesvelgr, ActionId.Touchdown, ActionId.RevengeOfTheHordeP6);
        OwnActors(stage);
        stage.Play(world, DragonsongChoreography.P6, offset: Clock, from: Offset, to: ChoreographyEnd, layouts: DragonsongChoreography.P6Layouts);
        DragonsongFight.Clock(world, Clock);
        DragonsongAutoAttack.Swings(world, () => nidhogg, DragonsongAutoAttack.Id.NidhoggP6, PartyRole.MainTank, DragonsongAutoAttack.Times.P6Nidhogg, offset: Clock, from: Offset, to: BlockEnd);
        DragonsongAutoAttack.Swings(world, () => hraesvelgr, DragonsongAutoAttack.Id.HraesvelgrP6, PartyRole.OffTank, DragonsongAutoAttack.Times.P6Hraesvelgr, offset: Clock, from: Offset, to: BlockEnd);
        world.Events.Add(Lead + 0.1f, EnsureVow);
        Stage();
    }

    protected virtual void Reset() { }

    // Logged actors this block spawns and places itself (their logged casts still play from them).
    protected virtual void OwnActors(DragonsongChoreography.Stage stage) { }

    // Schedules on the phase clock.
    protected void At(float p6Time, Action action) => world.Events.Add(MathF.Max(0f, p6Time - Clock), action);

    // A timeline sent before the model exists is lost, so it waits for the model (a second at most).
    protected void PlayOnceDrawn(SimEnemy? actor, ushort timeline, float deadline)
    {
        if (actor is not { IsActive: true }) return;
        if (actor.Proxy is { Exists: true, IsModelReady: true } || world.Events.Elapsed >= deadline)
            actor.PlayActionTimeline(timeline);
        else
            world.Events.Add(0.05f, () => PlayOnceDrawn(actor, timeline, deadline));
    }

    // Only presentation may be discarded when delayed model loading overlaps a newer cast.
    protected void CastOnceDrawn(SimEnemy? actor, uint actionId, float deadline)
    {
        if (actor == null || ActionActorSnapshot.Capture(actor) is not { } original) return;
        var ownerWorld = world;
        var context = ownerWorld.SimEvents.DamageContext;
        var generation = presentationGeneration;
        var waitingRevision = actor.Casting.Revision;
        bool Current() => generation == presentationGeneration && ReferenceEquals(world, ownerWorld)
            && ownerWorld.SimEvents.DamageContext == context && original.IsCurrent;

        void Present()
        {
            if (!Current() || actor.Casting.Revision != waitingRevision) return;
            if (original.Proxy.IsModelReady || ownerWorld.Events.Elapsed >= deadline)
            {
                // An instant shown action releases inline; a bar captures its revision before its scheduled release.
                var presentedRevision = waitingRevision;
                actor.Cast(Actions.Shown(actionId) with
                {
                    CanRelease = () => Current() && actor.Casting.Revision == presentedRevision,
                });
                presentedRevision = actor.Casting.Revision;
            }
            else
                ownerWorld.Events.Add(0.05f, Present);
        }
        Present();
    }

    // A dragon's flight up and away, and its landing. Before a lone dive each flies up with its own
    // hide/mon_sp004/005, a dark dissolve by 2.67s (video 2, Nidhogg at 37-39.5). The pair before the
    // lanes use hide/mon_sp002, with Nidhogg's red sigils (video 2 at 141.5-142.3).
    protected const ushort TakeOff = 4574, Landing = 4561, NidhoggRises = 4576, HraesvelgrRises = 4577;
    protected void TakeOffOnceDrawn(SimEnemy? dragon, ushort timeline = TakeOff) => PlayOnceDrawn(dragon, timeline, world.Events.Elapsed + 1f);

    // A faded-out dragon goes untargetable, then is shown at its next spot (warp_end2 brings the model
    // back, as for P5's dragons) and is targetable again.
    protected void Unseen(float p6Time, Func<SimEnemy?> dragon) => At(p6Time, () => dragon()?.SetTargetable(false));
    protected void ShownAt(float p6Time, Func<SimEnemy?> which, Placement spot) => At(p6Time, () =>
    {
        if (which() is not { IsActive: true } dragon) return;
        dragon.SetPosition(spot);
        dragon.SetTargetable(true);
        dragon.PlayActionTimeline(ActionTimelineId.WarpEnd2);
    });

    protected static float Facing(float bearing) => MathF.PI - bearing * MathF.PI / 180f;
    protected static float FacingTo(Vector3 from, Vector3 to) => MathF.Atan2(to.X - from.X, to.Z - from.Z);

    private void Spawn()
    {
        nidhogg = DragonsongPhaseActors.Spawn(world, new EnemySpawnConfig(BNpcBaseId.NidhoggP6, NameId: BNpcNameId.Nidhogg, Level: Level, Targetable: true,
            Placement: new Placement(Nidhogg, Facing(90f))), placeExisting: false);
        hraesvelgr = DragonsongPhaseActors.Spawn(world, new EnemySpawnConfig(BNpcBaseId.HraesvelgrP6, NameId: BNpcNameId.Hraesvelgr, Level: Level, Targetable: true,
            Placement: new Placement(Hraesvelgr, Facing(270f))), placeExisting: false);
        helpers.Spawn(world, 20);
        // The first block opens on both coming down (video 2, P6 -2.8 to -0.3).
        if (Lead <= 0f) return;
        PlayOnceDrawn(nidhogg, Landing, world.Events.Elapsed + 1f);
        PlayOnceDrawn(hraesvelgr, Landing, world.Events.Elapsed + 1f);
    }

    protected SimCharacter? Member(PartyRole role) => world.Party.Get(role) is { } m && m.IsAlive() ? m : null;
    protected IEnumerable<SimCharacter> Alive() => world.Party.ActiveMembers().Where(m => m.IsAlive());
    protected static PartyRole? RoleOf(SimCharacter m) => m is ISimPartyMember p ? p.Role : null;
    protected static Vector3 Flat(SimCharacter m) => DragonsongHelpers.Flat(m.Position);

    protected void Kill(SimCharacter member, EnemyAction why)
    {
        if (!member.IsAlive() || !struck.Add(member)) return;
        helpers.At(Flat(member))?.Cast(why, member);
    }

    // -- Mortal Vow --

    private void EnsureVow()
    {
        var held = Alive().Any(m => m.HasStatus(StatusId.MortalVow));
        var step = PassAt.Count(t => t <= Offset);
        if (held || Offset < VowApplyAt) return;
        var nextPass = PassAt.FirstOrDefault(t => t > Offset, Offset + VowSeconds);
        Member(state.VowChain[step])?.AddStatus(StatusId.MortalVow, nextPass - Offset);
        for (var i = 0; i < step; i++)
            Member(state.VowChain[i])?.AddStatus(StatusId.MortalAtonement, AtonementSeconds - (Offset - PassAt[i]));
    }

    protected void ApplyVow()
    {
        if (Member(state.VowFirst) is not { } target) return;
        nidhogg?.Cast(Actions.MortalVowP6, target);
        foreach (var other in Alive().Where(m => m != target && Vector3.Distance(Flat(m), Flat(target)) <= VowRadius))
            Kill(other, Actions.Fatal(ActionId.MortalVowApply, "beside the Mortal Vow target as it was applied"));
        target.AddStatus(StatusId.MortalVow, VowSeconds);
    }

    public void OnActionResolved(ActionResolved hit)
    {
        if (hit.Action.ActionId == ActionId.AkhMornRest && ReferenceEquals(hit.Caster, nidhogg))
            DragonsongFight.Of(world)?.ObservePendingHit(hit, world.Events.Elapsed);
    }

    public void OnDamageApplied(DamageApplied hit)
    {
        if (hit.ActionId == ActionId.AkhMornRest) DragonsongFight.Of(world)?.RetirePendingHit(hit);
    }

    // The 34s icon can expire one or more frames before the logged handoff. Keep the
    // actual holder for that snapshot, including when a player used a different pass order.
    public void OnStatusLost(StatusLost lost)
    {
        if (lost.StatusId == StatusId.MortalVow && lost.Reason == StatusLossReason.Expired &&
            DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP6Healing: true })
            expiredVowHolder = lost.Holder;
    }

    // The holder's vow goes off: the one other player in its 5y takes it on.
    protected void PassVow()
    {
        var holder = Alive().FirstOrDefault(m => m.HasStatus(StatusId.MortalVow)) ?? expiredVowHolder;
        expiredVowHolder = null;
        if (holder == null || !holder.IsAlive() || !world.Party.AllMembers().Contains(holder)) return;
        helpers.At(Flat(holder))?.Cast(Actions.Shown(ActionId.MortalVowPass));
        var receivers = Alive().Where(m => m != holder && Vector3.Distance(Flat(m), Flat(holder)) <= VowRadius).ToList();
        holder.RemoveStatus(StatusId.MortalVow);
        holder.AddStatus(StatusId.MortalAtonement, AtonementSeconds);
        if (receivers.Count == 0)
        {
            foreach (var m in Alive().ToList()) Kill(m, Actions.Fatal(ActionId.MortalVowPass, "Mortal Vow went off with nobody to pass it to"));
            return;
        }
        if (receivers.Count > 1 || receivers[0].HasStatus(StatusId.MortalAtonement))
        {
            foreach (var m in receivers) Kill(m, Actions.Fatal(ActionId.MortalVowPass, "took Mortal Vow with Mortal Atonement, or two at once"));
            return;
        }
        receivers[0].AddStatus(StatusId.MortalVow, VowSeconds);
    }

    // -- Wyrmsbreath --

    // Tethered players draw their dragon's 10° cone through themselves; whoever else it crosses dies,
    // except, the first time, one opposite-element breath (the fire/ice pair cancel).
    protected void Wyrmsbreath(float tethersAt, float castAt, float breathsAt, IReadOnlyDictionary<PartyRole, bool> pairs, DragonGlow glow, bool second)
    {
        At(tethersAt, () =>
        {
            foreach (var (role, fire) in pairs)
                if (Member(role) is { } m && (fire ? nidhogg : hraesvelgr) is { } dragon)
                    tethers.Add(world.Tether(m, dragon, fire ? TetherId.FlameBreath : TetherId.IceBreath));
        });
        At(castAt, () =>
        {
            nidhogg?.Cast(Actions.Shown(glow is DragonGlow.Both or DragonGlow.Nidhogg ? ActionId.DreadWyrmsbreathGlow : ActionId.DreadWyrmsbreathNormal, 1.1f));
            hraesvelgr?.Cast(Actions.Shown(glow is DragonGlow.Both or DragonGlow.Hraesvelgr ? ActionId.GreatWyrmsbreathGlow : ActionId.GreatWyrmsbreathNormal, 1.1f));
            helpers.At(Vector3.Zero)?.Cast(Actions.SwirlingBlizzard);
        });
        At(breathsAt - 8f, () => PlanTankBreathDefense(world, second, glow, () => nidhogg, () => hraesvelgr));
        At(breathsAt, () =>
        {
            Breaths(pairs, second);
            TankBreaths(glow);
            foreach (var t in tethers) t.Despawn();
            tethers.Clear();
        });
    }

    private void Breaths(IReadOnlyDictionary<PartyRole, bool> pairs, bool second)
    {
        var alive = Alive().ToList();
        var hits = alive.ToDictionary(m => m, _ => new List<(bool Fire, SimCharacter Owner)>());
        foreach (var (role, fire) in pairs)
        {
            if (Member(role) is not { } owner) continue;
            var origin = fire ? Nidhogg : Hraesvelgr;
            var dir = Vector3.Normalize(Flat(owner) - origin);
            helpers.At(origin, FacingTo(origin, Flat(owner)))?.Cast(Actions.Shown(fire ? ActionId.FlameBreath : ActionId.IceBreath));
            foreach (var m in alive)
            {
                var to = Flat(m) - origin;
                if (to.Length() < 0.01f) continue;
                var cos = Vector3.Dot(dir, Vector3.Normalize(to));
                if (MathF.Acos(Math.Clamp(cos, -1f, 1f)) <= BreathHalfAngle) hits[m].Add((fire, owner));
            }
            if (second) owner.AddStatus(fire ? StatusId.Boiling : StatusId.Freezing, BurnSeconds);
        }
        foreach (var (m, list) in hits)
        {
            var others = list.Where(h => h.Owner != m).ToList();
            var tethered = RoleOf(m) is { } r && pairs.ContainsKey(r);
            var ok = others.Count == 0
                || !second && tethered && others.Count == 1 && others[0].Fire != pairs[RoleOf(m)!.Value];
            if (!ok) Kill(m, Actions.Fatal(others[0].Fire ? ActionId.FlameBreath : ActionId.IceBreath, "caught in another player's Wyrmsbreath"));
        }
    }

    internal static void PlanTankBreathDefense(SimWorld world, bool second, DragonGlow glow, Func<SimEnemy?> nidhogg, Func<SimEnemy?> hraesvelgr)
    {
        if (DragonsongFight.Of(world) is not { SourceOwnsActions: true, SourceOwnsP6Healing: true } fight) return;
        var now = world.Events.Elapsed;
        var exposed = new List<SimCharacter>();
        PartyRole? solo = glow switch { DragonGlow.Nidhogg => PartyRole.OffTank, DragonGlow.Hraesvelgr => PartyRole.MainTank, _ => null };
        foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
        {
            if (world.Party.Get(role) is not { } tank || !tank.IsAlive()) continue;
            Func<SimEnemy?> dragon = role == PartyRole.MainTank ? nidhogg : hraesvelgr;
            var majorReady = !fight.RechargingAt(tank, DragonsongFight.Move.Major, now + 5f);
            var rampartReady = !fight.RechargingAt(tank, DragonsongFight.Move.Rampart, now + 5f);
            if (role == solo || glow == DragonGlow.Both && (second || !majorReady && !rampartReady)) exposed.Add(tank);
            // The incoming breath follows the mechanic seat even when its tank is manually controlled.
            if (DragonsongFight.AutomaticPartyMember(world, role) == null) continue;
            if (majorReady)
                DragonsongFight.Plan(world, 0, role, DragonsongFight.Move.Major, dragon, patience: 5f);
            if (rampartReady && (!majorReady || second))
                DragonsongFight.Plan(world, majorReady ? 3.8f : 0f, role, DragonsongFight.Move.Rampart, dragon,
                    patience: majorReady ? 3f : 5f);
            if (solo is { } recipient && role != recipient && tank.Proxy?.ClassJob is 19 or 21 &&
                !fight.RechargingAt(tank, DragonsongFight.Move.TankCover, now + 6f))
            {
                // Keep the eight-second Intervention on the bait through both the breath and the next claw.
                var coverAt = !second && tank.Proxy?.ClassJob == 19 ? 5.5f : 3f;
                DragonsongFight.Plan(world, coverAt, role, DragonsongFight.Move.TankCover, dragon, recipient, patience: 8f - coverAt);
            }
            else
                DragonsongFight.Plan(world, 5f, role, DragonsongFight.Move.Short, dragon, patience: 2f);
            if (role == (solo ?? PartyRole.MainTank) && DragonsongFight.AutomaticPartyMember(world, PartyRole.ShieldHealer) is { } healer &&
                !fight.RechargingAt(healer, DragonsongFight.Move.TankShield, now + 5f))
                DragonsongFight.Plan(world, .3f, PartyRole.ShieldHealer, DragonsongFight.Move.TankShield, dragon, role, patience: 4.7f);
        }
        // In a continuous pull P5's last Mights can consume both long personals and Excog.
        // Give the first available Benison to the exposed tank before requesting the other charge.
        var priority = solo ?? (second ? PartyRole.OffTank : (exposed.FirstOrDefault() as ISimPartyMember)?.Role ?? PartyRole.OffTank);
        if (exposed.Count > 0)
        {
            var impact = now + 8f;
            (float At, uint Action)? claw = null;
            if (!second && solo.HasValue)
            {
                var main = solo == PartyRole.MainTank;
                var swings = main ? DragonsongAutoAttack.Times.P6Nidhogg : DragonsongAutoAttack.Times.P6Hraesvelgr;
                var id = main ? DragonsongAutoAttack.Id.NidhoggP6 : DragonsongAutoAttack.Id.HraesvelgrP6;
                claw = (impact + (swings.First(t => t > Breaths1At) - Breaths1At) + DragonsongAutoAttack.Swing(id).Timing.DamageDelay, id);
            }
            fight.TankBreathRecovery = (impact, exposed.ToArray(), second, solo, claw);
        }
        if (world.Party.Get(priority)?.IsAlive() == true)
            DragonsongFight.Plan(world, .3f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, hraesvelgr, priority, patience: 4f);
        if (solo == null && priority == PartyRole.MainTank && world.Party.Get(PartyRole.OffTank)?.IsAlive() == true)
            DragonsongFight.Plan(world, 4.5f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, hraesvelgr, PartyRole.OffTank, patience: 2.5f);
    }

    // Both glowing: an orb on each tank, the two shared. One glowing: the other dragon's 15y solo
    // buster on its tank and the glowing one's cone at its own.
    private void TankBreaths(DragonGlow glow)
    {
        var mt = Member(PartyRole.MainTank);
        var st = Member(PartyRole.OffTank);
        switch (glow)
        {
            case DragonGlow.Both:
                if (mt != null) helpers.At(Nidhogg, Facing(90f))?.Cast(Actions.DarkOrb, mt);
                if (st != null) helpers.At(Hraesvelgr, Facing(270f))?.Cast(Actions.HolyOrb, st);
                break;
            case DragonGlow.Nidhogg:
                if (st != null) helpers.At(Hraesvelgr, Facing(270f))?.Cast(Actions.StaggeringBreath, st);
                if (mt != null) helpers.At(Nidhogg, Facing(90f))?.Cast(Actions.DarkBreath);
                break;
            default:
                if (mt != null) helpers.At(Nidhogg, Facing(90f))?.Cast(Actions.StaggeringBreath, mt);
                if (st != null) helpers.At(Hraesvelgr, Facing(270f))?.Cast(Actions.HolyBreath);
                break;
        }
    }

    // -- Akh Afah: a 4y stack on each healer (Nidhogg's on H1, Hraesvelgr's on H2) --

    protected void AkhAfah(float castAt, float hitAt)
    {
        At(castAt, () =>
        {
            nidhogg?.Cast(Actions.Shown(ActionId.AkhAfahNidhogg, 1.1f));
            hraesvelgr?.Cast(Actions.Shown(ActionId.AkhAfahHraesvelgr, 1.1f));
        });
        var empowered = 0;
        At(castAt + 8f, () =>
        {
            if (DragonsongFight.Of(world)?.Progression is { IsCurrent: true } &&
                nidhogg is { MaxHealth: > 0 } dark && hraesvelgr is { MaxHealth: > 0 } light)
                empowered = AkhAfahHealthLead(dark.Health, dark.MaxHealth, light.Health, light.MaxHealth);
        });
        At(hitAt, () =>
        {
            if (Member(PartyRole.RegenHealer) is { } h1) nidhogg?.Cast(Actions.AkhAfahStack(Actions.AkhAfahNidhoggAoe, empowered > 0), h1);
            if (Member(PartyRole.ShieldHealer) is { } h2) hraesvelgr?.Cast(Actions.AkhAfahStack(Actions.AkhAfahHraesvelgrAoe, empowered < 0), h2);
        });
    }

    internal static int AkhAfahHealthLead(uint dark, uint darkMax, uint light, uint lightMax)
    {
        var difference = 100m * ((decimal)dark * lightMax - (decimal)light * darkMax);
        return Math.Abs(difference) > 3m * darkMax * lightMax ? Math.Sign(difference) : 0;
    }

    // -- Hallowed Wings: half the arena from Hraesvelgr, 10y plumes on the two nearest or farthest --

    public static float WingsZ(bool left) => left ? 11f : -11f;

    internal static void PlanHallowedPlumeDefense(SimWorld world, bool second, Func<SimEnemy?> light)
    {
        if (DragonsongFight.Of(world) is not { Phase: "P6", SourceOwnsActions: true, SourceOwnsP6Healing: true }) return;
        const PartyRole war = PartyRole.MainTank, pld = PartyRole.OffTank;
        if (DragonsongFight.AutomaticPartyMember(world, war) is not { Proxy.ClassJob: 21 } ||
            DragonsongFight.AutomaticPartyMember(world, pld) is not { Proxy.ClassJob: 19 }) return;

        // Both bait independently. The first breath is 32s before Plume I, but the
        // second breath is only 19.5s after Plume II. Press the second short cooldowns
        // early enough for their eight-second effect and the following recast.
        if (second)
        {
            DragonsongFight.Plan(world, 0, war, DragonsongFight.Move.Rampart, light, patience: 3f);
            DragonsongFight.Plan(world, 0, pld, DragonsongFight.Move.Rampart, light, patience: 3f);
        }
        else
        {
            DragonsongFight.Plan(world, 0, war, DragonsongFight.Move.TankParty, light, patience: 3f);
            DragonsongFight.Plan(world, 0, pld, DragonsongFight.Move.Bulwark, light, patience: 3f);
        }
        DragonsongFight.Plan(world, 1f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, light, war, patience: 3.5f);
        DragonsongFight.Plan(world, 2.1f, PartyRole.RegenHealer, DragonsongFight.Move.TankCooldown, light, war, patience: 3.8f);
        DragonsongFight.Plan(world, 1f, PartyRole.ShieldHealer, DragonsongFight.Move.TankCooldown, light, pld, patience: 4f);
        DragonsongFight.Plan(world, 3.5f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, light, pld, patience: 3.5f);
        DragonsongFight.Plan(world, 2.6f, pld, DragonsongFight.Move.Reprisal, light, patience: 3f);
        foreach (var role in new[] { war, pld })
            DragonsongFight.Plan(world, second ? 1.7f : 5.1f, role, DragonsongFight.Move.Short, light, patience: 1.8f);
    }

    protected void HallowedWings(float castAt, float hitAt, bool left, bool far, bool second)
    {
        At(hitAt - 8f, () => PlanHallowedPlumeDefense(world, second, () => hraesvelgr));
        At(castAt, () => hraesvelgr?.Cast(Actions.Shown(left
            ? far ? ActionId.HallowedWingsLeftFar : ActionId.HallowedWingsLeftNear
            : far ? ActionId.HallowedWingsRightFar : ActionId.HallowedWingsRightNear, 1.1f)));
        At(hitAt, () =>
        {
            if (hraesvelgr is not { IsActive: true } light) return;
            var source = Flat(light);
            helpers.At(source, light.Rotation)?.Cast(left ? Actions.HallowedWingsLeft : Actions.HallowedWingsRight);
            var byRange = Alive().OrderBy(m => Vector3.Distance(Flat(m), source)).ToList();
            foreach (var target in (far ? byRange.AsEnumerable().Reverse() : byRange).Take(2))
                helpers.At(source, light.Rotation)?.Cast(Actions.HallowedPlume, target);
        });
    }

    // -- Hot Tail (16y wide through the middle) or Hot Wing (21y wide, 14.5y either side) --

    protected void HotTailOrWing(float castAt, bool tail)
    {
        At(castAt, () =>
        {
            nidhogg?.Cast(Actions.Shown(tail ? ActionId.HotTail : ActionId.HotWing, 1.1f));
            if (tail)
                helpers.At(Nidhogg, Facing(90f))?.Cast(Actions.HotTailAoe);
            else
                foreach (var z in new[] { -14.5f, 14.5f })
                    helpers.At(Nidhogg + new Vector3(0, 0, z), Facing(90f))?.Cast(Actions.HotWingAoe);
        });
    }

    public virtual void Tick(float delta, float elapsed) => selectedStrategy?.Tick(state, world, delta);

    public virtual void OnRunEnd(SimWorld worldParam)
    {
        presentationGeneration++;
        helpers.Clear();
        stage.Clear();
        foreach (var t in tethers) t.Despawn();
        tethers.Clear();
        struck.Clear();
    }
}
