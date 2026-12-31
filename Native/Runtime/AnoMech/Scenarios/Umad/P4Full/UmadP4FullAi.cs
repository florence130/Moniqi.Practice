using System;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Umad.P4KefkaSays;

namespace AnoMech.Scenarios.Umad.P4Full;

public sealed class UmadP4FullAi : IScenarioAi<UmadP4FullState>
{
    public string Name => "CN PF Full P4 (国服野队/固定队)";

    private static float AtKs(float time) => UmadP4FullScenario.PreKefkaSaysOffsetSec + time;

    public void Run(UmadP4FullState state, SimWorld world)
    {
        var ks = state.KefkaSays;
        var ai = new AiManager(world);

        ai.Move(0.1f, () => AiMove.All(new Vector2(0f, 3.5f)), jitter: 0.6f);
        ai.Move(AtKs(2f), () => AiMove.All(Vector2.Zero), jitter: 1.0f);
        ai.Move(AtKs(11.3f), () => AiMove.All(MysterySafeSpots.Near(ks.Mystery[0])), jitter: 0.6f, sprint: true);
        ai.Move(AtKs(26.1f), () => AiMove.All(MysterySafeSpots.Near(ks.Mystery[1])), jitter: 0.6f, sprint: true);
        ai.Move(AtKs(41.2f), () => AiMove.All(MysterySafeSpots.Near(ks.Mystery[2])), jitter: 0.6f, sprint: true);

        ai.Move(AtKs(57.5f), () => KefkaMovement.FloodOfNaught(ks), jitter: 1.5f, sprint: true);
        ai.Move(AtKs(63.2f), () => KefkaElements.FullPhase.Arrange(ks.ElemRoles[0], ks.ElemTrue[0]), sprint: true);

        ai.Move(AtKs(72.0f), () => Gaze(ks.Wave1, ks.Wave1True, ks.Mystery[3]), jitter: 0f, sprint: true);
        world.Events.Add(AtKs(79.4f), () => FaceGaze(world, ks.Wave1, ks.Wave1True, ks.Mystery[3]));

        ai.Move(AtKs(81.0f), () => AiMove.All(Vector2.Zero), jitter: 0.6f, sprint: true);
        ai.Move(AtKs(87.6f), () => KefkaMovement.StrayFlames(ks.InfernoMystery), jitter: 0.5f, sprint: true);

        ai.Move(AtKs(92.5f), () => KefkaElements.FullPhase.Arrange(ks.ElemRoles[1], ks.ElemTrue[1], ks.Mystery[3]), sprint: true);

        ai.Move(AtKs(97.5f), () => Gaze(ks.Wave2, ks.Wave2True), jitter: 0f, sprint: true);
        world.Events.Add(AtKs(103.4f), () => FaceGaze(world, ks.Wave2, ks.Wave2True));

        ai.Move(AtKs(105.0f), () => AiMove.All(Vector2.Zero), jitter: 0.6f, sprint: true);
        ai.Move(AtKs(110.3f), () => KefkaMovement.StraySprayAndMystery(ks.TsunamiMystery, ks.Mystery[4]), jitter: 0.3f, sprint: true);
        ai.Move(AtKs(116.5f), () => AiMove.All(Vector2.Zero), jitter: 0.6f);

        KefkaMovement.ScheduleBomb(ks, world, UmadP4FullScenario.PreKefkaSaysOffsetSec);
    }

    private static (Vector2 Right, Vector2 Down) Wave1GazeBasis(MysteryCast thunder)
    {
        var rot = ThrummingThunder.BaseRotation * thunder.LightningOrientation;
        var fwd = new Vector2(MathF.Sin(rot), MathF.Cos(rot));
        Vector2 outerMid = new(0f, 1f);
        for (var i = 0; i < ThrummingThunder.Count; i++)
        {
            if (!ThrummingThunder.IsReal(i, thunder.LightningOffset)) continue;
            var anchor = ThrummingThunder.Anchor(i, thunder.LightningOrientation);
            var mid = anchor + fwd * 20f;
            if (mid.LengthSquared() > 100f)
            {
                outerMid = mid;
                break;
            }
        }
        var down = Vector2.Normalize(outerMid);
        var right = new Vector2(down.Y, -down.X);
        return (right, down);
    }

    private static IAiMove Gaze(RoleList wave, bool isTrue, MysteryCast? thunder = null)
    {
        var (right, down) = thunder == null ? (Vector2.UnitX, Vector2.UnitY) : Wave1GazeBasis(thunder);
        Vector2 Along(float x, float y) => thunder == null ? new Vector2(x, y) : right * x + down * y;
        var coords = new Vector2?[8];
        var spread = isTrue ? 1f : 4f;
        var depth = isTrue ? 8f : thunder == null ? 0f : 1f;
        coords[(int)wave[0]] = Along(-spread, depth);
        coords[(int)wave[4]] = Along(spread, depth);
        ReadOnlySpan<int> others = [1, 2, 3, 5, 6, 7];
        for (var k = 0; k < others.Length; k++)
        {
            var x = (k % 3 - 1f) * 0.45f;
            var y = (isTrue ? 4f : 8f) + (k / 3 - 0.5f) * 0.45f;
            coords[(int)wave[others[k]]] = Along(x, y);
        }
        return AiMove.Create(coords).NaturalOrder();
    }

    private static void FaceGaze(SimWorld world, RoleList wave, bool isTrue, MysteryCast? thunder = null)
    {
        var down = thunder == null ? Vector2.UnitY : Wave1GazeBasis(thunder).Down;
        var direction = new Vector3(down.X, 0f, down.Y);
        var first = world.Party.Get(wave[0]);
        var second = world.Party.Get(wave[4]);
        for (var i = 0; i < 8; i++)
        {
            var member = world.Party.Get(i);
            if (member == null || !member.IsAlive() || !world.Party.IsBotDriven(member)) continue;
            var role = (PartyRole)i;
            var partner = role == wave[0] ? second : role == wave[4] ? first : null;
            if (partner == null) member.Face(member.Position - direction * 5f);
            else member.Face(isTrue ? member.Position - (partner.Position - member.Position) : partner.Position);
        }
    }
}
