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
    // From the frozen column northward: alpha, beta, delta, gamma.
    private static readonly ushort[] Decree = [2222, 2223, 2138, 2137];
    private static readonly ushort[] Verdict = [2224, 2225, 2140, 2139];
    private const ushort PenaltyIII = 1035;
    private const float DecreeDuration = 36;
    private readonly int[] required = new int[8];
    private readonly float[,] contact = new float[8, 8];
    private bool decreesActive;
    private int firstGroup;
    private readonly int[] thirdDonor = new int[8];

    private void ScheduleDecrees()
    {
        var rng = World.Stream("tea.nisi");
        firstGroup = rng.NextBool() ? 0 : 4;
        var colors = rng.Shuffle(Enumerable.Range(0, 4)).ToArray();
        for (var group = 0; group < 8; group += 4)
            rng.Shuffle(Enumerable.Range(0, 4)).ToArray().CopyTo(required, group);
        PairAt(11.2f, () => justice.Cast((uint)TeaSkill.Nisi));
        PairAt(15.2f, () =>
        {
            decreesActive = true;
            for (var i = 0; i < 4; i++) Seat(firstGroup + i)?.AddStatus(Decree[colors[i]], DecreeDuration);
        });
        PairAt(76.8f, () => justice.Cast((uint)TeaSkill.Verdict));
        PairAt(80.8f, () =>
        {
            for (var i = 0; i < 8; i++)
            {
                Seat(i)?.AddStatus(Verdict[required[i]], 50);
                Seat(i)?.AddStatus(PenaltyIII, 50);
            }
        });
        At(94.4f, MatchThirdPass);
        PairAt(125.4f, () => justice.Cast((uint)TeaSkill.Gavel));
        PairAt(130.4f, ResolveVerdict);
    }

    private static int Color(SimCharacter? member, bool judgment = false)
    {
        if (member == null) return -1;
        var statuses = judgment ? Verdict : Decree;
        for (var i = 0; i < statuses.Length; i++)
            if (member.HasStatus(statuses[i])) return i;
        return -1;
    }

    private bool InitialCarrier(int seat) => seat / 4 == firstGroup / 4;

    // Freeze the assignment before the first new copy can become a second donor.
    private void MatchThirdPass()
    {
        Array.Fill(thirdDonor, -1);
        for (var seeker = 4 - firstGroup; seeker < 8 - firstGroup; seeker++)
        {
            var wanted = Color(Seat(seeker), judgment: true);
            if (wanted < 0) continue;
            for (var donor = firstGroup; donor < firstGroup + 4; donor++)
                if (Color(Seat(donor)) == wanted)
                {
                    thirdDonor[seeker] = donor;
                    break;
                }
        }
    }

    // Contacts are sampled for every pair, including manual and remote seats. A continuous
    // overlap is one contact; the original carrier keeps their own expiration time.
    private void CheckContact(float delta)
    {
        if (!decreesActive) return;
        for (var i = 0; i < 7; i++)
        {
            var left = Seat(i);
            for (var j = i + 1; j < 8; j++)
            {
                if (left == null || Seat(j) is not { } right || !Within(Flat(left), Flat(right), 1.25f) ||
                    Color(left) < 0 && Color(right) < 0)
                {
                    contact[i, j] = 0;
                    continue;
                }
                if (contact[i, j] >= .4f) continue;
                contact[i, j] += delta;
                if (contact[i, j] >= .4f) Pass(left, right);
            }
        }
    }

    private void Pass(SimCharacter left, SimCharacter right)
    {
        int a = Color(left), b = Color(right);
        if (a == b) return;
        if (a < 0) left.AddStatus(Decree[b], DecreeDuration);
        else if (b < 0) right.AddStatus(Decree[a], DecreeDuration);
        else
        {
            Strike(TeaSkill.FinalSentence, left, "不同颜色的最终判决发生接触。");
            Strike(TeaSkill.FinalSentence, right, "不同颜色的最终判决发生接触。");
        }
    }

    private void ResolveVerdict()
    {
        for (var i = 0; i < 8; i++)
        {
            if (Seat(i) is { } actor && actor.HasStatus(PenaltyIII) &&
                Color(actor, judgment: true) == required[i] && Color(actor) == required[i]) continue;
            Helper(Vector2.Zero)?.Cast(TeaHits.Enrage(TeaSkill.Gavel) with
            {
                Cast = new() { CastSecondsOverride = 0 },
                DeathExplanation = "最终审判时有人死亡、失去终审状态，或持有的毒色与要求不符。"
            });
            break;
        }
        ClearDecrees();
    }

    private void ClearDecrees()
    {
        decreesActive = false;
        ClearStatuses(Decree);
        ClearStatuses(Verdict);
        ClearStatuses(PenaltyIII);
    }
}
