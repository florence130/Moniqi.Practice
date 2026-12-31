using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Umad.P3BlackHole.BlackHoleArena;

namespace AnoMech.Scenarios.Umad.P3BlackHole;

internal sealed class BlackHoleTimeline(
    UmadP3BlackHoleState state, SimWorld world, RoleList roles, BlackHoleTanks tanks, bool fullStage, float offset = 0f)
{
    private readonly AiManager ai = new(world);
    private readonly BlackHoleTethers tethers = new(state, world, roles, fullStage);
    private readonly BlackHoleFormation formation = new(state, world, roles, fullStage);

    private float At(float seconds) => offset + seconds;

    internal void Schedule()
    {
        FaceWave(25.17f, 0);
        FaceWave(55.70f, 1);
        FaceWave(89.95f, 2);
        FaceWave(123.83f, 3);
        tanks.Opening(ai, offset);
        OpeningTethers();
        tanks.FirstThunder(ai, offset);
        ai.Move(At(46.5f), formation.DodgeEdict);
        ai.Move(At(50.6f), () => formation.DodgeSlap(1, 1), sprint: true);
        ai.Move(At(56f), StackCentre);
        MiddleTethers();
        ai.Move(At(73.1f), formation.DodgeEdictAndLookUpon, sprint: fullStage);
        tanks.SecondThunder(ai, offset);
        ai.Move(At(88f), StackCentre);
        LateTethers();
        Implosion();
        FinalTethers();
        Stomp();
        tanks.Finish(ai, offset);
    }

    private void FaceWave(float time, int kefkaIndex) =>
        world.Events.Add(At(time), () => state.ScenarioObjects.TetherSortFrom = state.KefkaPosition[kefkaIndex]);

    private void OpeningTethers()
    {
        ai.Move(At(18f), () => formation.DodgeSlap(0, 0));
        ai.Move(At(25f), StackCentre);
        Grab(26.2f, 0, 4, 31.8f);
        tethers.ScheduleRegrab(At(26.6f), At(28.2f), 0, 4);
        Pull(28.2f, 4);
        Grab(32.4f, 0, 4, 38.8f);
        Grab(32.4f, 1, 0, 38.8f);
        Pull(34.4f, 4);
        Pull(34.4f, 0);
    }

    private void MiddleTethers()
    {
        Grab(58.1f, 0, 4, 62.4f);
        Grab(58.1f, 1, 0, 67.5f);
        Grab(58.1f, 2, 3, 72.6f);
        Pull(60.1f, 4);
        Pull(60.1f, 0);
        Pull(60.1f, 3);
        Handoff(0, from: 4, to: 5, grab: 64f, practiceReturn: 66f,
            releaseFrom: 62.95f, releaseUntil: 72.5f, holdUntil: 72.6f, pull: 66.2f);
        Handoff(1, from: 0, to: 1, grab: 69f, practiceReturn: 71f,
            releaseFrom: 68.05f, releaseUntil: 72.8f, holdUntil: 72.6f, pull: 71.2f);
    }

    private void LateTethers()
    {
        Grab(92.3f, 0, 5, 96.7f);
        Grab(92.3f, 1, 1, 101.8f);
        Grab(92.3f, 2, 7, 106.9f);
        Pull(94.3f, 5);
        Pull(94.3f, 1);
        Pull(94.3f, 7);
        Handoff(0, from: 5, to: 6, grab: 98f, practiceReturn: 100f,
            releaseFrom: 97.25f, releaseUntil: 108.5f, holdUntil: 106.9f, pull: 100.2f);
        Handoff(1, from: 1, to: 2, grab: 103f, practiceReturn: 105f,
            releaseFrom: 102.35f, releaseUntil: 108.5f, holdUntil: 106.9f, pull: 105.2f);
        Return(fullStage ? 108.5f : 109.5f, 7);
        Return(fullStage ? 109f : 110.5f, 6);
        Return(fullStage ? 109.5f : 111.5f, 2);
    }

    private void Implosion()
    {
        world.Events.Add(At(fullStage ? 110.2f : 110f), tanks.AnchorForImplosion);
        ai.Move(At(117f), () => formation.DodgeImplosion(0), jitter: 0f, arrivalTime: At(119.09f));
        ai.Move(At(119.2f), () => formation.DodgeImplosion(1), jitter: 0f, arrivalTime: At(121.11f));
        ai.Move(At(121.3f), () => formation.DodgeSlap(2, 3), sprint: true);
        ai.Move(At(124f), StackCentre);
    }

    private void FinalTethers()
    {
        Grab(125.9f, 0, 6, 130.2f);
        Grab(125.9f, 1, 2, 130.2f);
        Pull(127.9f, 6);
        Pull(127.9f, 2);
        world.Events.Add(At(130.8f), () => tethers.Grab(0, 2));
        Return(130.8f, 6);
        tethers.ScheduleRegrab(At(131.2f), At(134f), 0, 2);
        ai.Move(At(134f), () => formation.SplitHolder(leaveWithoutTether: false), sprint: true);
        ai.Move(At(134f), formation.SplitParty, sprint: true);
        ai.Move(At(134.5f), () => formation.SplitHolder(leaveWithoutTether: false), sprint: true);
        ai.Move(At(135f), () => formation.SplitHolder(leaveWithoutTether: true), sprint: true);
    }

    private void Stomp()
    {
        ai.Move(At(139f), formation.PrepositionForStomp);
        ai.Move(At(147f), formation.StompBlizzardCorners);
        ai.Move(At(149.8f), formation.StompStackAndTowers);
        ai.Move(At(152.4f), formation.StompSwapWest);
        ai.Move(At(153.7f), formation.StompSwapEast);
    }

    private void Handoff(int index, int from, int to, float grab, float practiceReturn,
        float releaseFrom, float releaseUntil, float holdUntil, float pull)
    {
        if (!fullStage)
        {
            world.Events.Add(At(grab), () => tethers.Grab(index, to, 1f));
            Return(practiceReturn, from);
            return;
        }

        world.Events.Add(At(releaseFrom), () => tethers.ReturnWhenFree(from, At(releaseUntil)));
        world.Events.Add(At(grab), () => tethers.Handoff(index, to, At(holdUntil)));
        Pull(pull, to);
    }

    private void Grab(float time, int index, int player, float holdUntil) =>
        world.Events.Add(At(time), () => tethers.GrabNew(index, player, At(holdUntil)));

    private void Pull(float time, int player) => world.Events.Add(At(time), () => tethers.Pull(player));

    private void Return(float time, int player) => world.Events.Add(At(time), () => tethers.Return(player));
}
