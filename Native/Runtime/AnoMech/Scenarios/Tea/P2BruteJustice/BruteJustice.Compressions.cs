using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P2BruteJustice;

internal sealed partial class BruteJustice
{
    private const ushort CompressedWater = 2142, CompressedLightning = 2143;
    private const ushort WaterResistDown = 2144, LightningResistDown = 2145;
    private static readonly float[] CompressionTimes = [51.2f, 80.6f, 110.1f];
    private SimCharacter? water, lightning, secondWater;
    private int waterSeat, lightningSeat;
    private bool compressed;

    private void ScheduleCompressions()
    {
        var rng = World.Stream("tea.compressions");
        waterSeat = 2 + rng.Next(2);
        lightningSeat = 4 + rng.Next(4);
        PairAt(18.3f, () => justice.Cast((uint)TeaSkill.LinkUp));
        PairAt(21.3f, () => AssignCompressions(0, Seat(waterSeat), Seat(lightningSeat)));
        for (var i = 0; i < CompressionTimes.Length; i++)
        {
            var round = i;
            At(CompressionTimes[i], () => ResolveCompressions(round));
        }
    }

    private void AssignCompressions(int round, SimCharacter? wet, SimCharacter? charged)
    {
        water = wet;
        lightning = charged;
        if (round == 1) secondWater = wet;
        compressed = true;
        CheckCompressions();
        if (!compressed) return;
        var duration = CompressionTimes[round] - Time;
        water!.AddStatus(CompressedWater, duration);
        lightning!.AddStatus(CompressedLightning, duration);
        water.AttachLockonVfx(68);
        lightning.AttachLockonVfx(69);
    }

    private void CheckCompressions()
    {
        if (!compressed || water != lightning && water?.IsAlive() == true && lightning?.IsAlive() == true) return;
        compressed = false;
        var skill = water?.IsAlive() != true ? TeaSkill.WaterFailure : TeaSkill.LightningFailure;
        Helper(Vector2.Zero)?.Cast(TeaHits.Enrage(skill) with
        {
            DeathExplanation = water != null && water == lightning ? "同一人同时持有压缩水和压缩雷。" : "压缩水或压缩雷的持有者死亡。"
        });
    }

    private void ResolveCompressions(int round)
    {
        CheckCompressions();
        if (!compressed || water == null || lightning == null) return;
        compressed = false;
        var where = Flat(water);
        var nextWater = ResolveStack(water, true);
        var nextLightning = ResolveStack(lightning, false);
        if (nextWater == null || nextLightning == null)
        {
            var failure = nextWater == null ? TeaSkill.WaterFailure : TeaSkill.LightningFailure;
            Helper(Vector2.Zero)?.Cast(TeaHits.Enrage(failure) with
            {
                DeathExplanation = nextWater == null ? "压缩水无人接替。" : "压缩雷无人接替。"
            });
            return;
        }
        At(Time + 1, () =>
        {
            PlaceTornado(where);
            if (round + 1 < CompressionTimes.Length) AssignCompressions(round + 1, nextWater, nextLightning);
        });
    }

    private SimCharacter? ResolveStack(SimCharacter holder, bool wet)
    {
        var position = Flat(holder);
        var skill = wet ? TeaSkill.Water : TeaSkill.Lightning;
        var resistance = wet ? WaterResistDown : LightningResistDown;
        var hit = Alive.Where(actor => Within(Flat(actor), position, 8)).ToArray();
        var valid = wet ? hit.Length >= 3 : hit.Length == 2;
        var candidates = hit.Where(actor => actor != holder && !actor.HasStatus(resistance)).ToArray();
        var action = TeaHits.Hit(skill) with
        {
            Effects = [Damage(VulnerableTo(resistance), valid ? Severity.Normal : Severity.Lethal,
                Distribution.Stack(wet ? 3 : 2))],
            DeathExplanation = wet ? "压缩水分摊不足三人或重复吃水。" : "压缩雷需要两人分摊，且不能重复吃雷。"
        };
        Helper(position)?.Cast(action);
        holder.RemoveStatus(wet ? CompressedWater : CompressedLightning);
        At(Time + .7f, () => { if (holder.IsAlive()) holder.AddStatus(resistance, 38); });
        return candidates.Length == 0 ? null : candidates[World.Stream("tea.compressions").Next(candidates.Length)];
    }
}
