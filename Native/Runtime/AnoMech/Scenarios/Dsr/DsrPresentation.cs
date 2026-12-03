using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrPresentation
{
    internal sealed record Seat(IReadOnlySet<ushort> Statuses, uint Icon, string TetherActor, int TetherSlot, ushort TetherId);
    private readonly Dictionary<(int, ushort), SimStatus> statuses = new();
    private readonly Dictionary<int, (Seat Plan, SimTether Tether)> tethers = new();
    private readonly Dictionary<int, uint> icons = new();

    internal static Seat Plan(DsrEncounter encounter, int slot)
    {
        var p = encounter.Party[slot];
        var wanted = p.StatusStacks.Keys.Where(id=>!(encounter.Phase==Rules.Phase.P5Thordan&&encounter.WrathProfile==WrathProfile.PinnedFirstTrio&&id is 2833 or 2940 or 2941) &&
            !(encounter.SourcePureHeart && encounter.Phase == Rules.Phase.P2Thordan && id == DsrP2Statuses.SlashingResistanceDown)).Select(id => (ushort)id).ToHashSet();
        uint icon = 0;
        if (encounter.SourceHyperdimensionalMarkedSlots.Contains(slot)) icon = 234;
        string actor = "";
        int other = -1;
        ushort tether = 0;
        if (p.MeteorUntil > encounter.Time) { wanted.Add(562); icon = 285; }
        var targeted = encounter.Hazards.Where(h => !h.Resolved && h.TargetSlot == slot).ToArray();
        if (targeted.Any(h => h.ActionId == 25565)) icon = 330;
        if (targeted.Any(h => h.ActionId == 29346)&&encounter.WrathProfile!=WrathProfile.PinnedFirstTrio) icon = 14;
        if (targeted.Any(h => h.ActionId == 27533)) icon = 20;
        if (targeted.Any(h => h.ActionId == 25571) && p.Status.StartsWith("神圣斩破点名", StringComparison.Ordinal))
            icon = p.Status.EndsWith("1", StringComparison.Ordinal) ? 50u : 51u;
        if (encounter.Phase == Rules.Phase.P3Nidhogg && p.JumpOrder is >= 1 and <= 3 &&
            !encounter.Cues.Any(cue => cue.Kind == "Resolve" && cue.TargetSlot == slot && cue.ActionId is 26382 or 26383 or 26384))
        {
            wanted.Add((ushort)(3003 + p.JumpOrder));
            wanted.Add((ushort)(p.JumpDirection < 0 ? 2757 : p.JumpDirection > 0 ? 2756 : 2755));
            icon = (uint)(318 + p.JumpOrder);
        }
        if (encounter.Phase == Rules.Phase.P4Eyes && p.EyeColor is "Red" or "Blue")
        {
            var red = p.EyeColor == "Red";
            wanted.Add((ushort)(red ? 2775 : 2776));
            actor = red ? "LeftEyeP4" : "RightEyeP4"; tether = (ushort)(red ? 52 : 51);
            if (p.SwapLockedUntil > encounter.Time) wanted.Add(2777);
        }
        if (encounter.Phase == Rules.Phase.P4Eyes && encounter.Time >= SoulRules.MarkAt &&
            encounter.Time < SoulRules.GrantAt && encounter.SoulMarkedSlot == slot) icon = 286;
        if (encounter.Phase == Rules.Phase.P5Thordan && p.Doom) wanted.Add(2976);
        if (encounter.Phase is Rules.Phase.P1Knights or Rules.Phase.P5Thordan && p.Pair >= 0)
        {
            wanted.Add(769); if(slot < p.Pair) { other = p.Pair; tether = 9; }
            if (int.TryParse(p.Status.Split(' ').Last(), out var pair) && pair is >= 1 and <= 4) icon = (uint)(280 + pair);
        }
        if (encounter.Phase == Rules.Phase.P6Dragons)
        {
            if (encounter.Hazards.Any(h => !h.Resolved && h.TargetSlot == slot && h.ActionId == 29739)) wanted.Add(2758);
            if (encounter.Hazards.Any(h => !h.Resolved && h.TargetSlot == slot && h.ActionId == 29740)) wanted.Add(2759);
            if (encounter.MortalVowHolder == slot) wanted.Add(2896);
            if (p.AtonementUntil > encounter.Time) wanted.Add(2897);
            if (p.PyreticUntil > encounter.Time) wanted.Add(960);
            if (encounter.Hazards.Any(h => !h.Resolved && h.TargetSlot == slot && h.ActionId == 27958)) { actor = "NidhoggP6"; tether = 194; }
            if (encounter.Hazards.Any(h => !h.Resolved && h.TargetSlot == slot && h.ActionId == 27959)) { actor = "HraesvelgrP6"; tether = 195; }
        }
        return new(wanted, icon, actor, other, tether);
    }

    public void Update(DsrEncounter encounter, SimWorld world, IReadOnlyDictionary<string, SimEnemy> actors)
    {
        for (var slot = 0; slot < 8; slot++)
        {
            var member = world.Party.Get(slot);
            if (member == null) continue;
            var plan = member is ISimPartyMember { Dead: true } ? new Seat(new HashSet<ushort>(), 0, "", -1, 0) : Plan(encounter, slot);
            foreach (var key in statuses.Keys.Where(key => key.Item1 == slot && !plan.Statuses.Contains(key.Item2)).ToArray())
            { member.RemoveStatus(key.Item2); statuses.Remove(key); }
            foreach (var status in plan.Statuses)
            {
                var p = encounter.Party[slot];
                var expires = status switch
                {
                    2777 => p.SwapLockedUntil,
                    2897 => p.AtonementUntil,
                    960 => p.PyreticUntil,
                    562 => p.MeteorUntil,
                    2758 => encounter.Hazards.FirstOrDefault(h => !h.Resolved && h.ActionId == 29739 && h.TargetSlot == slot)?.Resolve ?? 0,
                    2759 => encounter.Hazards.FirstOrDefault(h => !h.Resolved && h.ActionId == 29740 && h.TargetSlot == slot)?.Resolve ?? 0,
                    _ => p.StatusExpires.GetValueOrDefault(status)
                };
                var duration = Math.Max(0, expires - encounter.Time);
                var stacks = Math.Max(1, encounter.Party[slot].StatusStacks.GetValueOrDefault(status));
                if ((!statuses.TryGetValue((slot, status), out var existing) || !existing.IsActive) &&
                    member.AddStatus(status, duration, stacks, overrideStacks: true) is { } added) statuses[(slot, status)] = added;
            }
            if (plan.Icon != 0 && icons.GetValueOrDefault(slot) != plan.Icon) member.AttachLockonVfx(plan.Icon);
            icons[slot] = plan.Icon;
            var target = plan.TetherSlot >= 0 ? world.Party.Get(plan.TetherSlot) : actors.GetValueOrDefault(plan.TetherActor);
            if (encounter.Phase == Rules.Phase.P6Dragons && plan.TetherActor is "NidhoggP6" or "HraesvelgrP6")
            {
                var alive = target is { IsActive: true, Dead: false, Health: > 0 };
                var stretched = alive && WyrmsbreathRules.Stretched(new(member.Position.X, member.Position.Z), new(target!.Position.X, target.Position.Z));
                plan = plan with { TetherId = alive ? stretched ? plan.TetherId : (ushort)196 : (ushort)0 };
            }
            if (tethers.TryGetValue(slot, out var previous) &&
                (!previous.Tether.IsActive || previous.Plan.TetherActor != plan.TetherActor || previous.Plan.TetherSlot != plan.TetherSlot || previous.Plan.TetherId != plan.TetherId))
            { previous.Tether.Despawn(); tethers.Remove(slot); }
            if (plan.TetherId != 0 && target != null && !tethers.ContainsKey(slot))
                tethers[slot] = (plan, world.Tether(member, target, plan.TetherId));
        }
    }

    public void Clear(SimWorld world)
    {
        foreach (var key in statuses.Keys) world.Party.Get(key.Item1)?.RemoveStatus(key.Item2);
        foreach (var tether in tethers.Values) tether.Tether.Despawn();
        statuses.Clear(); tethers.Clear(); icons.Clear();
    }
}

