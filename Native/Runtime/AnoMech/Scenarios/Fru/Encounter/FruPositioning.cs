using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

// Navigation requests only. The attack still snapshots actual positions, including the human seat.
internal sealed class FruPositioning(SimWorld world)
{
    internal static bool CanTimeRecordedCast(SimWorld world, SimCharacter member)
        => world.Numbers is FruEncounterNumbers or P5ParadiseRegained.FruParadiseRegainedNumbers { Encounter: FruEncounterNumbers } &&
            world.PrepareEnemyDamageAbsorption != null && world.Party.IsBotDriven(member) &&
            member.Proxy?.ClassJob is 24 or 28 or 35 or 39 && member is not SimPartyNpc { AiEnabled: false };

    internal static Vector3 Clock(float octant, float radius)
    {
        float angle = octant * MathF.PI / 4;
        return new(radius * MathF.Sin(angle), 0, -radius * MathF.Cos(angle));
    }

    internal void Move(Func<PartyRole, Vector3> destination, Func<PartyRole, bool>? included = null, float? arriveBy = null)
    {
        foreach (var (role, member) in world.Party.FilledSlots())
        {
            if (!member.IsAlive() || !world.Party.IsBotDriven(member) || member.MovementLocked || member is SimPartyNpc { AiEnabled: false } ||
                included != null && !included(role)) continue;
            member.MovePreciselyTo(destination(role), AiManager.RunSpeed);
            if (arriveBy is not { } deadline || member.MoveDestination == null) continue;
            member.CastMoveDeadline = deadline;
            member.CastMoveSpeed = AiManager.RunSpeed;
            if (member.Casting.IsCasting)
                member.TryPauseNavigationForCast(world.Events.Elapsed, member.Casting.Total * (1 - member.Casting.Progress));
        }
    }

    // First position per seat between +3.5 and +4.8s of Pandora in 6MaK/6. The
    // cinematic returns the party at (0,14). The players close the gap on engagement.
    private static readonly Vector3[] PandoraOpeningPositions =
    [
        new(-.16f, 0, 6.10f), new(.02f, 0, -1.91f), new(-.12f, 0, 6.27f), new(-.16f, 0, 7.35f),
        new(-.10f, 0, 7.38f), new(-.13f, 0, 6.71f), new(-.40f, 0, 5.06f), new(-.13f, 0, 6.25f)
    ];

    internal void EngagePandora() => Move(role => PandoraOpeningPositions[(int)role], arriveBy: world.Events.Elapsed + 3.8f);

    // The recorded roster baits E/N/W/S and SE/SW/NW/NE. Each tank or melee shares
    // a gap with a ranged seat. On spread they use two radii more than six yalms apart.
    private static readonly int[] CyclonicClock = [2, 0, 6, 4, 3, 5, 7, 1];
    private static readonly float[] CyclonicGap = [1.5f, 7.5f, 5.5f, 3.5f, 3.5f, 5.5f, 7.5f, 1.5f];

    internal void Cyclonic(bool pairs, int wave, float? firstSnapshot = null)
    {
        Move(role =>
        {
            bool close = role.IsTank() || role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;
            float radius = pairs ? 6.75f : close ? 6 : 13.5f;
            float octant = wave == 0 ? CyclonicClock[(int)role] : CyclonicGap[(int)role] + (wave - 1) * .5f;
            return Clock(octant, radius);
        }, arriveBy: firstSnapshot);
    }

    // First Powder Mark, 6MaK1w4hXbt3cZvQ/6. The first two waypoints are the
    // positions approaching Utopian Sky and at the eight-target Concitation release.
    // The last uses both Burn Mark targets and the last sampled positions of the other six.
    private static readonly Vector3[] AfterCyclonic = [
        new(-.07f, 0, -5.96f), new(-.04f, 0, -3.18f), new(-3.28f, 0, .57f), new(.02f, 0, 6.10f),
        new(-2.64f, 0, 3.14f), new(-1.41f, 0, 2.37f), new(-3.73f, 0, -2.51f), new(5.11f, 0, -.05f) ];
    private static readonly Vector3[] Concitation = [
        new(7.45f, 0, -8.46f), new(1.24f, 0, -13.34f), new(-2.02f, 0, 1.08f), new(-.07f, 0, 3.01f),
        new(8.21f, 0, 8.23f), new(-9.47f, 0, 9.94f), new(-3.70f, 0, -3.47f), new(10.31f, 0, -.01f) ];
    private static readonly Vector3[] BurnMark = [
        new(12.05f, 0, -13.41f), new(1.03f, 0, -18.23f), new(-13.64f, 0, 2.94f), new(.32f, 0, 15.39f),
        new(11.96f, 0, 12.10f), new(-11.09f, 0, 11.59f), new(-12.05f, 0, -11.57f), new(10.60f, 0, 0) ];

    // Nearest position samples to the +85.363 Passage of Arms party application in 6MaK/6.
    private static readonly Vector3[] AfterBound = [
        new(-.22f, 0, 1.64f), new(.05f, 0, .53f), new(.07f, 0, 3.91f), new(.02f, 0, 5.30f),
        new(.85f, 0, 4.11f), new(-.05f, 0, 4.59f), new(2.62f, 0, 2.49f), new(.08f, 0, 3.59f) ];
    internal void RegroupAfterBound(float deadline) => Move(role => AfterBound[(int)role], arriveBy: deadline);

    internal void RegroupAfterCyclonic(float deadline) => Move(role => AfterCyclonic[(int)role], arriveBy: deadline);
    internal void GatherForConcitation(FruMechanicActors actors, float deadline)
    {
        foreach (var (seat, member) in world.Party.FilledSlots())
        {
            var spot = Concitation[(int)seat];
            bool melee = seat.IsTank() || seat is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;
            // Keep melee reach until departure is necessary. The shield still snapshots
            // at the original destination, including the two tanks baiting Burn Mark.
            var travel = Vector3.Distance(member.Position, spot) / AiManager.RunSpeed;
            var delay = melee ? MathF.Max(0, deadline - world.Events.Elapsed - travel - .20f) : 0;
            actors.At(delay, () => Move(_ => spot, role => role == seat, deadline));
        }
    }
    internal void BaitFirstBurn(float deadline) => Move(role => BurnMark[(int)role], arriveBy: deadline);

    // After the second Burn Mark, 6MaK/6 at +152 s. Mirror across X for the opposite tower side.
    private static readonly Vector3[] AfterTowers = [
        new(2.9f, 0, 5), new(3.9f, 0, -1.5f), new(-8.4f, 0, -4.2f), new(-5.8f, 0, 0),
        new(-5.2f, 0, -1.1f), new(-5.4f, 0, 1.3f), new(-4.9f, 0, .5f), new(-8.3f, 0, 5.7f) ];

    internal void RegroupAfterTowers(int towerSide, float deadline) => Move(role =>
    {
        var point = AfterTowers[(int)role];
        return new(-towerSide * point.X, 0, point.Z);
    }, arriveBy: deadline);

    internal void CloseOnCastingBoss(SimEnemy boss)
    {
        // No positional hazards follow the final P2/P3 cast. Keep the active boss
        // as the origin because Darkest Dance can leave Oracle on either side.
        var origin = boss.Placement();
        Move(role => role switch
        {
            PartyRole.MainTank => origin.MoveForward(3).Position,
            PartyRole.OffTank => origin.MoveForward(2).MoveRight(1).Position,
            PartyRole.MeleeDpsA => origin.MoveForward(-3).Position,
            PartyRole.MeleeDpsB => origin.MoveRight(3).Position,
            _ => origin.MoveForward(-4).Position
        }, arriveBy: world.Events.Elapsed + 5f);
    }

    internal void Utopian(int safeAxis, bool stacks)
    {
        Move(role =>
        {
            int index = (int)role;
            int within = index / 2;
            float octant = safeAxis + (index % 2) * 4;
            if (stacks) return Clock(octant, 15);
            float offset = within switch { 2 => -.4f, 3 => .4f, _ => 0 };
            return Clock(octant + offset, within == 0 ? 13 : 19);
        });
    }

    internal void Bound(SimCharacter[] marks, int safeSide, float x, float z)
    {
        if (marks.Length != 2) return;
        var rest = world.Party.AllMembers().Where(p => !marks.Contains(p)).ToList();
        Move(role =>
        {
            var member = world.Party.Get(role)!;
            int group = ReferenceEquals(member, marks[0]) ? 0 : ReferenceEquals(member, marks[1]) ? 1 : rest.IndexOf(member) % 2;
            return new(safeSide * x, 0, group == 0 ? -z : z);
        });
    }

    internal void Fall(SimCharacter[] marks, int active, bool fire)
    {
        if (marks.Length != 4) return;
        var help = world.Party.AllMembers().Where(p => !marks.Contains(p)).ToList();
        Move(role =>
        {
            var member = world.Party.Get(role)!;
            int mark = Array.IndexOf(marks, member);
            int aide = help.IndexOf(member);
            int side = (mark >= 0 ? mark % 2 : aide / 2) == 0 ? -1 : 1;
            var origin = new Vector3(side * 6, 0, 0);
            if (side != (active % 2 == 0 ? -1 : 1) || member == marks[active]) return origin;
            if (fire || mark >= 0) return origin + new Vector3(side * 2, 0, 0);
            return origin + new Vector3(0, 0, aide % 2 == 0 ? -2 : 2);
        });
    }
}
