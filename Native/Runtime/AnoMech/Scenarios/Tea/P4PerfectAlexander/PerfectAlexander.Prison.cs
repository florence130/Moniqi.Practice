using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Tea.TeaArena;

namespace AnoMech.Scenarios.Tea.P4PerfectAlexander;

internal sealed partial class PerfectAlexander
{
    private const ushort PrisonStatus = 2165;
    // Practice circles align with the eight outer gear centers. The last cage has a shorter lead.
    private const float PrisonRadius = 5;
    private static readonly float[] CageTimes = [316.4f, 321.4f, 326.4f, 331.5f, 336.5f, 341.6f, 346.6f, 349.8f];
    private static readonly int[] PrisonPriority = [3, 2, 1, 0, 6, 7, 5, 4];
    private static readonly string[] PrisonRoles = ["MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4"];
    private readonly ulong[] damageBySeat = new ulong[8];
    private ICircleOmen? prisonOmen;

    internal override void Damaged(DamageApplied damage)
    {
        if (damage.Target.Actor == boss && Time < 305.6f && TeaCombatRoster.Attacker(World, damage) is ISimPartyMember attacker)
            damageBySeat[(int)attacker.Role] += damage.ActualDelta;
        base.Damaged(damage);
    }

    internal void SchedulePrison()
    {
        var order = PrisonPriority;
        At(297.8f, () => boss.Cast((uint)TeaSkill.Interference));
        At(305.6f, () =>
        {
            order = PrisonPriority.OrderBy(i => damageBySeat[i]).ToArray();
            if (Routing)
                World.Announce("时间牢狱从东北开始顺时针接笼，顺序为 " + string.Join(" → ", order.Select(i => PrisonRoles[i])));
            // Keep a single native cast. Existing damage-over-time effects can finish the
            // fight after the last cage, until the delayed wipe lands.
            if (Numerical) boss.Cast(TeaHits.Enrage(TeaSkill.Prison) with { Timing = new() { DamageDelay = 9 } });
            else boss.Cast((uint)TeaSkill.Prison);
        });
        for (var n = 0; n < CageTimes.Length; n++)
        {
            var index = n;
            var at = CageTimes[n];
            var show = at - (n == 7 ? 3 : 4.5f);
            var point = Clock(45 * (n + 1), 12);
            At(show, () => ShowPrison(point));
            Move(show, seat => seat == order[index] ? point : null, sprint: true);
            At(at, () => ClosePrison(index, point));
        }
        if (!Numerical) At(CageTimes[^1] + .5f, Finish);
    }

    private void ShowPrison(Vector2 point)
    {
        ClearPrisonOmen();
        // A practice telegraph, using the phase's circle omen. Occupancy is independent of rendering.
        if (Natives.Data.Action((uint)TeaSkill.Reveal)?.OmenPath is not { Length: > 0 } name) return;
        try { prisonOmen = Natives.GroundVfx.PlaceCircleOmen(name, World.Coordinates.ToGlobal(Xz(point)), PrisonRadius); }
        catch (Exception e) { DiagnosticLog.Warn($"[TEA] Prison circle unavailable: {e.Message}"); }
    }

    private void ClosePrison(int index, Vector2 point)
    {
        ClearPrisonOmen();
        var occupied = false;
        foreach (var member in Alive)
        {
            if (member.HasStatus(PrisonStatus) || !Within(Flat(member), point, PrisonRadius)) continue;
            member.StopMoving();
            member.AddStatus(PrisonStatus, EnrageAt - Time + 5);
            occupied = true;
        }
        if (!occupied) Fail($"时间牢狱第 {index + 1} 圈无人接笼。");
    }

    private void ClearPrisonOmen()
    {
        prisonOmen?.Dispose();
        prisonOmen = null;
    }
}
