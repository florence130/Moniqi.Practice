using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P4Eyes.DragonsongP4EyesState;

namespace AnoMech.Scenarios.Dragonsong.P4Eyes;

// CN party-finder Mogu (莫古力) P4 (frames P4 00m37s-06m18s):
// - groups MT/D1/D2/H1 west and ST/D3/D4/H2 east; the DPS end up red for the yellow orbs (D1/D2 west,
//   D3/D4 east), then hand red to their tank/healer (D1 MT, D2 H1, D3 ST, D4 H2) for the blue orbs
//   (tanks north, healers south);
// - Mirage Dive: the reds hold four slots around the blue eye (1 north-west MT, 2 north-east ST,
//   3 south-east H1, 4 south-west H2) and the blues stack on it; after each dive one swapper counts
//   clockwise from slot 1 and the other counter-clockwise from slot 4 to the first dived: D1/D2, then
//   D3/D4, then the first wave's dived by MT > ST > H1 > H2.
// Every spot keeps the paths of opposite colours more than a contact apart, so nobody swaps by accident.
// UNVERIFIED: Mogu swaps inside each queue; here the red tank/healer walks to the blue DPS of its own
// group first, then across, and the waiting spots are this AI's, not read off the frames.
public sealed class DragonsongP4EyesMoguAi : IScenarioAi<DragonsongP4EyesState>
{
    public string Name => "国服 · 莫古力";
    public string Group => "CN";

    private static readonly PartyRole[] Dps = [PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps];
    private static readonly PartyRole[] Support = [PartyRole.MainTank, PartyRole.RegenHealer, PartyRole.OffTank, PartyRole.ShieldHealer];

    private static readonly Dictionary<PartyRole, Vector3> Wait = new()
    {
        [PartyRole.MainTank] = new(-6, 0, -4), [PartyRole.OffTank] = new(6, 0, -4),
        [PartyRole.RegenHealer] = new(-6, 0, 4), [PartyRole.ShieldHealer] = new(6, 0, 4),
        [PartyRole.MeleeDpsA] = new(-13, 0, -1), [PartyRole.MeleeDpsB] = new(-13, 0, 1),
        [PartyRole.PhysRangedDps] = new(13, 0, -1), [PartyRole.CasterDps] = new(13, 0, 1),
    };
    private static readonly Dictionary<PartyRole, Vector3> YellowPop = new()
    {
        [PartyRole.MeleeDpsA] = new(-15.8f, 0, -0.4f), [PartyRole.MeleeDpsB] = new(-15.8f, 0, 0.4f),
        [PartyRole.PhysRangedDps] = new(15.8f, 0, -0.4f), [PartyRole.CasterDps] = new(15.8f, 0, 0.4f),
    };
    private static readonly Dictionary<PartyRole, PartyRole> Partner = new()
    {
        [PartyRole.MeleeDpsA] = PartyRole.MainTank, [PartyRole.MeleeDpsB] = PartyRole.RegenHealer,
        [PartyRole.PhysRangedDps] = PartyRole.OffTank, [PartyRole.CasterDps] = PartyRole.ShieldHealer,
    };
    private static readonly Dictionary<PartyRole, Vector3> BluePop = new()
    {
        [PartyRole.MainTank] = new(-9.3f, 0, -6.3f), [PartyRole.OffTank] = new(9.3f, 0, -6.3f),
        [PartyRole.RegenHealer] = new(-9.3f, 0, 6.3f), [PartyRole.ShieldHealer] = new(9.3f, 0, 6.3f),
    };
    private static readonly Dictionary<PartyRole, Vector3> Centre = new()
    {
        [PartyRole.MeleeDpsA] = new(-1.5f, 0, -1), [PartyRole.MeleeDpsB] = new(-1.5f, 0, 1),
        [PartyRole.PhysRangedDps] = new(1.5f, 0, -1), [PartyRole.CasterDps] = new(1.5f, 0, 1),
    };
    // Around the blue eye: 1 north-west, 2 north-east, 3 south-east, 4 south-west.
    private static readonly Vector3[] Slots = [new(-14.5f, 0, -4.5f), new(-5.5f, 0, -4.5f), new(-5.5f, 0, 4.5f), new(-14.5f, 0, 4.5f)];

    private DragonsongP4EyesState state = null!;
    private SimWorld world = null!;
    private readonly PartyRole[] slotOwner = new PartyRole[4];

    public void Run(DragonsongP4EyesState stateParam, SimWorld worldParam)
    {
        state = stateParam;
        world = worldParam;
        PartyRole[] initialSlots = [PartyRole.MainTank, PartyRole.OffTank, PartyRole.RegenHealer, PartyRole.ShieldHealer];
        initialSlots.CopyTo(slotOwner, 0);
        var ai = new AiManager(world);

        world.Teaching.Explain(ColorsAt, 4f, "双龙眼 · 初始连线", "红线或蓝线。", role =>
            (state.InitialRed.Contains(role) ? "你起手是红线。" : "你起手是蓝线。") + "和搭档换色，准备撞球。");
        ai.Move(0f, () => ByRole(_ => DragonsongEyeSouls.Stack), sprint: true);
        ai.Move(DragonsongEyeSouls.ReleaseAt + .3f, () => ByRole(role => Wait[role]));

        // Red tanks/healers walk to the blue DPS of their own group first, then across (sprinting,
        // across in 2.4s); back before the 3s lockout ends, or touching again swaps the colours back.
        ai.Move(ColorsAt + 0.2f, () => { var to = FirstSwap(); return ByRole(role => to.TryGetValue(role, out var at) ? at : null); }, jitter: 0.2f, sprint: true);
        ai.Move(ColorsAt + 3.2f, () => ByRole(role => Support.Contains(role) ? Wait[role] : null));

        // Yellow orbs, then red back to the tanks and healers.
        ai.Move(ColorsAt + 4.1f, () => ByRole(role => YellowPop.TryGetValue(role, out var at) ? at : null), jitter: 0.2f, arrivalTime: YellowReadyAt - 0.2f);
        ai.Move(YellowReadyAt + 0.3f, () => ByRole(role => Partner.TryGetValue(role, out var p) ? Wait[p] : null), jitter: 0f, precise: true);

        // A pair may still be approaching or locked when the nominal swap time arrives.
        // Keep both at their rendezvous until the simulated contact has actually exchanged colors.
        var phaseStart = world.Events.Elapsed;
        var exchanged = new HashSet<PartyRole>();
        var departedOrb = new HashSet<PartyRole>();
        void CheckOrbPairs()
        {
            var elapsed = world.Events.Elapsed - phaseStart;
            foreach (var (dps, support) in Partner)
            {
                if (!exchanged.Contains(dps) && IsRed(support) && world.Party.Get(dps)?.HasStatus(StatusId.Fangbound) == true)
                {
                    exchanged.Add(dps);
                    var destination = elapsed >= BlueReadyAt + 2.1f ? DragonsongP4EyesScenario.BlueEye : Centre[dps];
                    ai.Move(0f, () => ByRole(role => role == dps ? destination : role == support ? BluePop[support] : null), jitter: 0.2f);
                }
                var slot = Array.IndexOf(initialSlots, support);
                if (elapsed >= BlueReadyAt + 1.1f && state.PoppedBlueOrbs.Contains(BlueOrbs[slot]) && departedOrb.Add(support))
                    ai.Move(0f, () => ByRole(role => role == support ? Slots[slot] : null), jitter: 0.2f);
            }
            if (departedOrb.Count < Support.Length && elapsed < BlueBurstAt)
                world.Events.Add(0.125f, CheckOrbPairs);
        }
        world.Events.Add(YellowReadyAt + 2.8f, CheckOrbPairs);
        ai.Move(BlueReadyAt + 2.1f, () => ByRole(role => exchanged.Contains(role) ? DragonsongP4EyesScenario.BlueEye : null), jitter: 0.2f);
        for (var wave = 0; wave < 3; wave++)
        {
            var w = wave;
            world.Events.Add(DiveAt[w] + .25f, () => StartDiveSwap(ai, w, phaseStart));
        }

        // Once the fourth dive has landed, a surviving eye can still finish its raidwide.
        // Stack on the inner edge of the lower-HP eye so melee can help end its cast.
        ai.Move(DiveAt[^1] + 1.25f, () =>
        {
            var eye = FocusEye();
            return ByRole(_ => eye == null ? null : InnerEyePosition(eye));
        });
        ai.Move(SteepInRageAt - 4f, () =>
        {
            var eye = FocusEye();
            return ByRole(_ => eye == null ? new Vector3(0, 0, 2) : InnerEyePosition(eye));
        });
        ai.Move(SteepInRageAt + 1.5f, () =>
        {
            var eye = FocusEye();
            return ByRole(_ => eye == null ? null : InnerEyePosition(eye));
        });
    }

    private SimEnemy? FocusEye() => DragonsongFight.Of(world) is { Phase: "P4", SourceOwnsActions: true,
            SourceOwnsP1Support: true, Progression.IsCurrent: true }
        ? world.Children.OfType<SimEnemy>().Where(eye => eye.IsAlive() && eye.Targetable && DragonsongPhaseActors.Owns(world, eye) &&
            eye.BNpcBaseId is BNpcBaseId.LeftEye or BNpcBaseId.RightEye).OrderBy(eye => eye.Health).FirstOrDefault()
        : null;

    internal static Vector3 InnerEyePosition(SimEnemy eye)
    {
        var towardCenter = -Vector3.Normalize(eye.Position);
        return eye.Position + towardCenter * Math.Min(eye.Position.Length(), eye.HitboxRadius + 1.5f);
    }

    private bool IsRed(PartyRole role) => world.Party.Get(role)?.HasStatus(StatusId.Clawbound) == true;

    // The red tanks/healers' targets: the blue DPS they swap with.
    private Dictionary<PartyRole, Vector3> FirstSwap()
    {
        var targets = new Dictionary<PartyRole, Vector3>();
        var reds = Support.Where(IsRed).ToList();
        var blues = Dps.Where(r => !IsRed(r)).ToList();
        bool West(PartyRole r) => Wait[r].X < 0;
        foreach (var side in new[] { true, false })
            foreach (var support in reds.Where(r => West(r) == side).ToList())
                if (blues.FirstOrDefault(d => West(d) == side) is var dps && blues.Contains(dps))
                {
                    targets[support] = Wait[dps];
                    reds.Remove(support);
                    blues.Remove(dps);
                }
        foreach (var (support, dps) in reds.Zip(blues))
            targets[support] = Wait[dps];
        return targets;
    }

    // One swapper counts clockwise from slot 1, the other counter-clockwise from slot 4, to the first
    // dived; each takes that slot.
    private void StartDiveSwap(AiManager ai, int wave, float phaseStart)
    {
        var incoming = wave switch
        {
            0 => [PartyRole.MeleeDpsA, PartyRole.MeleeDpsB],
            1 => [PartyRole.PhysRangedDps, PartyRole.CasterDps],
            _ => state.Dived[0].OrderBy(r => r).ToArray(),
        };
        var slots = Enumerable.Range(0, slotOwner.Length).Where(i => state.Dived[wave].Contains(slotOwner[i])).ToArray();
        if (incoming.Length != 2 || slots.Length != 2) return;
        var outgoing = slots.Select(i => slotOwner[i]).ToArray();
        ai.Move(0, () => ByRole(role => role == incoming[0] ? Slots[slots[0]] : role == incoming[1] ? Slots[slots[1]] : null),
            jitter: .2f, sprint: true);

        // A predicted arrival can precede the actual swap. A still-red holder returning to the blue eye
        // can pass red to a pierced player in the stack. Release each pair only after both colours change.
        void CheckHandoff()
        {
            var returning = new List<PartyRole>(2);
            for (var i = 0; i < slots.Length; i++)
            {
                if (slotOwner[slots[i]] != outgoing[i] || !IsRed(incoming[i]) ||
                    world.Party.Get(outgoing[i])?.HasStatus(StatusId.Fangbound) != true) continue;
                slotOwner[slots[i]] = incoming[i];
                returning.Add(outgoing[i]);
            }
            if (returning.Count > 0)
                ai.Move(0, () => ByRole(role => returning.Contains(role) ? DragonsongP4EyesScenario.BlueEye : null), jitter: .2f);
            if (slots.Where((slot, index) => slotOwner[slot] == outgoing[index]).Any() &&
                world.Events.Elapsed + .125f < phaseStart + DiveAt[wave + 1])
                world.Events.Add(.125f, CheckHandoff);
        }
        world.Events.Add(MathF.Max(0, phaseStart + DiveAt[wave] + 2.4f - world.Events.Elapsed), CheckHandoff);
    }

    private static IAiMove ByRole(Func<PartyRole, Vector3?> at)
        => AiMove.Create(Enum.GetValues<PartyRole>().Select(role => at(role) is { } p ? new Vector2(p.X, p.Z) : (Vector2?)null).ToArray()).NaturalOrder();
}
