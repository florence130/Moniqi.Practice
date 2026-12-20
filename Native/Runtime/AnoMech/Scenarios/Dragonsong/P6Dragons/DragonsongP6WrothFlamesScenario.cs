using System;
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
// Pool arming, despawn and the lethal environmental bleed tick are estimates.
public sealed class DragonsongP6WrothFlamesScenario : DragonsongP6ScenarioBase
{
    public override string Name => "Wroth Flames";
    public override float Offset => 62f;

    private const float PoolRadius = 6f;
    private readonly List<(Vector3 At, float ArmsAt)> pools = [];
    private readonly List<SimStatus> poolBleeds = [];
    private (Guid Execution, Vector3 Center)? pendingPool;
    private readonly Dictionary<Guid, Vector3> failedStacks = [];
    private readonly DragonsongGroundEffects poolEffects = new();

    protected override void Reset()
    {
        pools.Clear();
        pendingPool = null;
        failedStacks.Clear();
        poolEffects.Clear();
        poolBleeds.Clear();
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
        // Only a released stack can leave fire. An interrupted opening cast also cancels its repeats.
        for (var hit = 0; hit < AkhMornAt.Length; hit++)
        {
            var h = hit;
            At(h == 0 ? AkhMornCastAt : AkhMornAt[h], () =>
            {
                if (pools.Count != h || Member(state.AkhMornTarget) is not { } target) return;
                var action = h == 0 ? Actions.AkhMorn : Actions.AkhMornRest;
                nidhogg?.Cast(Actions.DragonAttack(action with { DeathExplanation = $"第 {h + 1} 次死亡轮回分摊" }, state.Vows.DarkEnraged), target);
            });
        }
        At(AkhMornPoolsEndAt, () => { pools.Clear(); poolEffects.Clear(); });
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
        AkhAfah(AkhAfah2CastAt, AkhAfah2At, state.SecondDarkAfah);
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

    public override void OnActionResolved(ActionResolved hit)
    {
        base.OnActionResolved(hit);
        if (hit.Action == Actions.EntangledFlames && hit.Hits.Count != 2 && hit.ExecutionId is { } stack)
            failedStacks[stack] = hit.Origin.Position;
        if (!ReferenceEquals(hit.Caster, nidhogg) || hit.Action.ActionId is not (ActionId.AkhMornFirst or ActionId.AkhMornRest)
            || hit.ExecutionId is not { } execution) return;
        var center = DragonsongHelpers.Flat(hit.Origin.Position);
        pendingPool = (execution, center);
        var local = world.Party.Player;
        var player = local == null ? "" : $" local={world.Party.PlayerRole} inStack={hit.Hits.Contains(local)} distance={Vector3.Distance(Flat(local), center):F2} hp={local.Health}/{local.MaxHealth}";
        Core.DiagnosticLog.Info($"[AkhMornStack] hit={pools.Count + 1} elapsed={world.Events.Elapsed:F3} center=({center.X:F2},{center.Z:F2}) count={hit.Hits.Count}{player}");
    }

    // The first cast snapshots before its visual release. Never sample the running bait again.
    public override void OnActionReleased(ActionReleased release)
    {
        base.OnActionReleased(release);
        if (release.Action == Actions.EntangledFlames && failedStacks.Remove(release.ExecutionId, out var stack) && release.Sequence != 0)
            helpers.At(stack)?.Cast(Actions.EntangledPyre);
        if (pendingPool is not { } pending || pending.Execution != release.ExecutionId ||
            !ReferenceEquals(release.Caster, nidhogg) || release.Sequence == 0) return;
        pendingPool = null;
        var at = pending.Center;
        var index = pools.Count;
        var armsAt = release.WorldTime + (index == 0 ? FirstPoolArmingDelay : RepeatPoolArmingDelay);
        pools.Add((at, armsAt));
        Core.DiagnosticLog.Info($"[AkhMornPool] drop={index + 1} bait={state.AkhMornTarget} elapsed={release.WorldTime:F3} arms={armsAt:F3} center=({at.X:F2},{at.Z:F2})");
        poolEffects.Add(world, DragonsongConstants.EObjId.AkhMorn, at, AkhMornPoolVisualDelay);
    }

    public override void OnStatusLost(StatusLost lost)
    {
        base.OnStatusLost(lost);
        if (lost.Reason != StatusLossReason.Died &&
            (lost.Reason != StatusLossReason.Expired || !lost.Holder.IsAlive())) return;
        if (lost.StatusId == StatusId.SpreadingFlames)
            helpers.At(Flat(lost.Holder))?.Cast(Actions.SpreadingFlames(lost.Holder));
        else if (lost.StatusId == StatusId.EntangledFlames)
            helpers.At(Flat(lost.Holder))?.Cast(lost.Reason == StatusLossReason.Died ? Actions.EntangledPyre : Actions.EntangledFlames);
    }

    public override void Tick(float delta, float elapsed)
    {
        base.Tick(delta, elapsed);
        if (pools.Count == 0) return;
        var now = world.Events.Elapsed;
        foreach (var member in Alive().ToList())
        {
            if (member.PracticeProtected || member.HasStatus(AkhMornBleeding)) continue;
            var position = Flat(member);
            var index = pools.FindIndex(p => now >= p.ArmsAt && Vector3.DistanceSquared(p.At, position) < PoolRadius * PoolRadius);
            if (index < 0) continue;
            var center = pools[index].At;
            Core.DiagnosticLog.Info($"[AkhMornPool] hit={index + 1} role={RoleOf(member)} elapsed={world.Events.Elapsed:F3} position=({position.X:F2},{position.Z:F2}) center=({center.X:F2},{center.Z:F2}) distance={Vector3.Distance(position, center):F2}");
            ApplyPoolBleed(member, index, Vector3.Distance(position, center));
        }
    }

    private void ApplyPoolBleed(SimCharacter member, int index, float distance)
    {
        // The only 30s environmental Bleeding in this window has no action packet. Approximate
        // its lethal result on the next 3s tick without releasing another party stack.
        if (ActionActorSnapshot.Capture(member) is not { } target ||
            member.AddStatus(AkhMornBleeding, 30f) is not { } bleed) return;
        poolBleeds.Add(bleed);
        var revision = bleed.Revision;
        var owner = world;
        var context = owner.DamageContext;
        owner.Events.Add(3f - owner.Events.Elapsed % 3f, () =>
        {
            if (!target.IsCurrent || !bleed.IsActive || bleed.Revision != revision ||
                owner.DamageContext != context || !owner.Map.IsInInstance || !owner.Party.AllMembers().Contains(member) ||
                !ReferenceEquals(member.FindStatus(AkhMornBleeding), bleed)) return;
            if (member.PracticeProtected) { bleed.Despawn(); return; }
            member.DieOfStatus(AkhMornBleeding,
                $"踩到第 {index + 1} 滩死亡轮回残火后流血，接触时距中心 {distance:F1} 米，需离开 6 米范围");
        });
    }

    public override void OnRunEnd(SimWorld worldParam)
    {
        base.OnRunEnd(worldParam);
        foreach (var list in orbSets.Values) foreach (var orb in list) orb.Despawn();
        orbSets.Clear();
        pools.Clear();
        pendingPool = null;
        failedStacks.Clear();
        foreach (var bleed in poolBleeds) bleed.Despawn();
        poolBleeds.Clear();
        poolEffects.Clear();
    }
}
