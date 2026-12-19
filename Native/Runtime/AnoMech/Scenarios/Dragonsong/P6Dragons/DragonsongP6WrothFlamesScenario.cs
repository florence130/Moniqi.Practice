using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P6Dragons.DragonsongP6State;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P6Dragons;

// Wroth Flames: four Spreading and two Entangled Flames, Akh Morn's four 6y party stacks (each leaving
// a 6y pool), Hraesvelgr's Cauterize through the middle, three sets of Scarlet Price crosses, Hot Tail
// or Hot Wing, the flames going off, the second vow pass and Akh Afah II.
// UNVERIFIED: the pools burning 1.2s after each hit until 91s, Spreading Flames' 15y knockback taken as
// lethal to anyone else within 5y, Entangled Flames needing exactly one unmarked partner.
public sealed class DragonsongP6WrothFlamesScenario : DragonsongP6ScenarioBase
{
    public override string Name => "Wroth Flames";
    public override float Offset => 62f;

    private const float PoolRadius = 6f;
    private readonly List<(Vector3 At, bool Burning)> pools = [];
    private readonly DragonsongGroundEffects poolEffects = new();
    private bool poolsUp;

    protected override void Reset()
    {
        pools.Clear();
        poolEffects.Clear();
        poolsUp = false;
    }

    protected override void Stage()
    {
        // The block's dragons are new at 62s, so what they do in its first second waits for their models.
        At(WrothCastAt, () => CastOnceDrawn(nidhogg, ActionId.WrothFlames, world.Events.Elapsed + 1f));
        At(HraesvelgrTakesOffAt, () => TakeOffOnceDrawn(hraesvelgr, HraesvelgrRises));
        Unseen(HraesvelgrTakesOffAt + TakeOffHides, () => hraesvelgr);
        ShownAt(HraesvelgrTakesOffAt + TakeOffShows, () => hraesvelgr, new Placement(new Vector3(11 * state.WrothLane, 0, 34 * state.WrothFrom), Facing(state.WrothFrom < 0 ? 180f : 0f)));
        At(FlamesAt, () =>
        {
            foreach (var r in state.Spreading) Member(r)?.AddStatus(StatusId.SpreadingFlames, FlamesResolveAt - FlamesAt);
            foreach (var r in state.Entangled) Member(r)?.AddStatus(StatusId.EntangledFlames, FlamesResolveAt - FlamesAt);
        });
        At(AkhMornCastAt, () => { if (Member(state.AkhMornTarget) is { } t) nidhogg?.Cast(Actions.AkhMorn, t); });
        for (var hit = 0; hit < AkhMornAt.Length; hit++)
        {
            var h = hit;
            At(AkhMornAt[h], () => AkhMornHit(h));
        }
        At(AkhMornPoolsEndAt, () => { poolsUp = false; pools.Clear(); poolEffects.Clear(); });
        At(CauterizeHCastAt, () => hraesvelgr?.Cast(Actions.CauterizeHraesvelgrP6));
        Unseen(CauterizeHCastAt + CauterizeLands, () => hraesvelgr);
        ShownAt(CauterizeHCastAt + CauterizeLands + HraesvelgrHomeAfterDive, () => hraesvelgr, new Placement(Hraesvelgr, Facing(270f)));
        for (var set = 0; set < 3; set++)
        {
            var s = set;
            At(OrbBirthAt[s], () => SpawnOrbs(s));
            At(OrbCastAt[s], () => { foreach (var orb in OrbsOf(s)) orb.Cast(Actions.FlameBlast); });
            At(OrbCastAt[s] + OrbCast + 0.8f, () => { foreach (var orb in OrbsOf(s)) orb.Despawn(); });
        }
        HotTailOrWing(Tail1CastAt, state.Tail1);
        At(FlamesResolveAt, ResolveFlames);
        At(PassAt[1], PassVow);
        AkhAfah(AkhAfah2CastAt, AkhAfah2At);
        At(AkhAfah2At + 1f, () => { });
    }

    private readonly Dictionary<int, List<SimEnemy>> orbSets = [];
    private IEnumerable<SimEnemy> OrbsOf(int set) => orbSets.TryGetValue(set, out var list) ? list : [];

    // Scarlet Price uses m0653's second appearance effect and its linked sound.
    private const ushort OrbRises = 4562;

    private void SpawnOrbs(int set)
    {
        var list = new List<SimEnemy>();
        foreach (var at in state.Orbs[set])
            if (world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.ScarletPrice, NameId: BNpcNameId.ScarletPrice, Level: Level,
                    Targetable: false, Engaged: false, EnemyList: EnemyListMode.Never, Placement: new Placement(at, 0f))) is { } orb)
            {
                list.Add(orb);
                PlayOnceDrawn(orb, OrbRises, world.Events.Elapsed + 1f);
            }
        orbSets[set] = list;
    }

    // Each hit lands on the target; the pool it leaves starts burning a moment later.
    private void AkhMornHit(int hit)
    {
        if (Member(state.AkhMornTarget) is not { } target) return;
        if (hit > 0) nidhogg?.Cast(Actions.AkhMornRest, target);
        var at = Flat(target);
        var index = pools.Count;
        pools.Add((at, false));
        Core.DiagnosticLog.Info($"[AkhMornPool] drop={index + 1} bait={state.AkhMornTarget} elapsed={world.Events.Elapsed:F3} center=({at.X:F2},{at.Z:F2})");
        poolEffects.Add(world, DragonsongConstants.EObjId.AkhMorn, at, AkhMornPoolDelay);
        poolsUp = true;
        world.Events.Add(AkhMornPoolDelay, () => { if (index < pools.Count) pools[index] = (at, true); });
    }

    private void ResolveFlames()
    {
        var alive = Alive().ToList();
        foreach (var role in state.Spreading)
        {
            if (Member(role) is not { } holder) continue;
            helpers.At(Flat(holder))?.Cast(Actions.Shown(ActionId.SpreadingFlames));
            foreach (var other in alive.Where(m => m != holder && Vector3.Distance(Flat(m), Flat(holder)) <= 5f))
                Kill(other, Actions.Fatal(ActionId.SpreadingFlames, "within 5y of Spreading Flames"));
        }
        foreach (var role in state.Entangled)
        {
            if (Member(role) is not { } holder) continue;
            helpers.At(Flat(holder))?.Cast(Actions.Shown(ActionId.EntangledFlames));
            var near = alive.Where(m => m != holder && Vector3.Distance(Flat(m), Flat(holder)) <= 4f).ToList();
            if (near.Count == 0 || near.Any(m => RoleOf(m) is { } r && state.Entangled.Contains(r)))
                Kill(holder, Actions.Fatal(ActionId.EntangledPyre, "Entangled Flames without one unmarked partner"));
        }
        foreach (var r in state.Spreading.Concat(state.Entangled))
        {
            Member(r)?.RemoveStatus(StatusId.SpreadingFlames);
            Member(r)?.RemoveStatus(StatusId.EntangledFlames);
        }
    }

    public override void Tick(float delta, float elapsed)
    {
        if (!poolsUp) return;
        foreach (var member in Alive().ToList())
        {
            if (struck.Contains(member)) continue;
            var position = Flat(member);
            var index = pools.FindIndex(p => p.Burning && Vector3.DistanceSquared(p.At, position) < PoolRadius * PoolRadius);
            if (index < 0) continue;
            var center = pools[index].At;
            Core.DiagnosticLog.Info($"[AkhMornPool] hit={index + 1} role={RoleOf(member)} elapsed={world.Events.Elapsed:F3} position=({position.X:F2},{position.Z:F2}) center=({center.X:F2},{center.Z:F2}) distance={Vector3.Distance(position, center):F2}");
            Kill(member, Actions.Fatal(ActionId.AkhMornRest, "stood in an Akh Morn pool"));
        }
    }

    public override void OnRunEnd(SimWorld worldParam)
    {
        base.OnRunEnd(worldParam);
        foreach (var list in orbSets.Values) foreach (var orb in list) orb.Despawn();
        orbSets.Clear();
        pools.Clear();
        poolEffects.Clear();
    }
}
