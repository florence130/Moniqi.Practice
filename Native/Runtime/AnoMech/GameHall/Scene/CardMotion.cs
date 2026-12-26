using System.Collections.Generic;
using System.Numerics;

namespace Starlit.World;

internal enum Row { Hand, Opponent, Kitty, Play }
internal readonly record struct CardGroup(string Key, Face Face, int First, int Count, Row Row, int Index, int Id);

// All layers, including the tilted strokes and the seal on the reverse, share one
// transform about the card center. Interpolating each board origin cuts through the paper.
internal sealed class CardMotion
{
    private readonly Face from, to;
    private readonly float duration, lift;
    private float time;
    private Quaternion rotation;
    internal Face Current { get; private set; }
    internal bool Moving => time < duration;

    private CardMotion(Face end, Face start, float seconds, float arc = 0, float delay = 0)
    {
        to = end;
        from = start;
        duration = seconds;
        lift = arc;
        time = -delay;
        Tick(0);
    }

    internal void Tick(float delta)
    {
        time += delta;
        if (!Moving) { Current = to; return; }
        float t = Math.Max(0, time / duration);
        float ease = t * t * (3 - 2 * t);
        var center = Vector3.Lerp(from.Center, to.Center, ease) + Vector3.UnitY * (4 * lift * t * (1 - t));
        Current = to with { Center = center, Rotation = Quaternion.Slerp(from.Rotation, to.Rotation, ease) };
        rotation = Current.Rotation * Quaternion.Conjugate(to.Rotation);
    }

    internal ModelPose Apply(ModelPose pose) => !Moving ? pose : pose with
    {
        Position = Current.Center + Vector3.Transform(pose.Position - to.Center, rotation),
        Rotation = rotation * pose.Rotation
    };

    internal static CardMotion Plan(CardGroup card, TableChange change, Dictionary<string, CardMotion> previous)
    {
        var face = card.Face;
        int i = card.Index;
        if (change.Deal)
        {
            // Each seat draws from its own stack. Keep the raised foil and ink of
            // neighboring cards apart even before their staggered launch.
            float x = card.Row == Row.Opponent ? MathF.CopySign(.21f, face.Center.X) : 0;
            float z = card.Row == Row.Kitty ? -.39f : -.08f;
            float y = .91f + ((card.Row == Row.Hand ? 16 : 4) - i) * .022f;
            var pile = face with { Center = new(x, y, z), Rotation = Quaternion.CreateFromAxisAngle(
                Vector3.UnitX, card.Row == Row.Hand ? MathF.PI / 2 : -MathF.PI / 2) };
            return new(face, pile, .245f, .12f, i * (card.Row == Row.Hand ? .018f : .048f));
        }
        if (previous.TryGetValue(card.Key, out var same))
        {
            if (same.to == face) return same;
            var start = same.Current;
            bool lift = MathF.Abs(start.Center.Y - face.Center.Y) > .025f;
            return new(face, start, lift ? .14f : .105f, lift && face.Center.Y > start.Center.Y ? .014f : 0);
        }
        if (change.Reveal && card.Row == Row.Kitty)
        {
            var flipped = face with { Rotation = face.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) };
            return new(face, flipped, .22f, .068f, i * .045f);
        }
        if (change.Reveal && card.Row == Row.Hand)
        {
            var source = face with { Center = CardRoomDesign.KittyCenter + new Vector3(face.Center.X * .16f, .04f, .04f) };
            return new(face, source, .26f, .19f, .1f);
        }
        if (card.Row == Row.Play && change.PlayedBy is { } seat)
        {
            if (seat == Round.Me && previous.TryGetValue("hand." + card.Id, out var hand))
                return new(face, hand.Current, .21f, .15f, i * .004f);
            if (seat == Round.Me) return new(face, CardRoomDesign.HandFace(i, i + 1, true, false), .21f, .15f);
            var seatPosition = (seat == Round.Left ? CardRoomDesign.Room.Left : CardRoomDesign.Room.Right).Position;
            var center = seatPosition * .69f + new Vector3(face.Center.X * .17f, 1.02f + .003f * i, 0);
            var source = face with { Center = center, Rotation = Quaternion.CreateFromYawPitchRoll(
                seat == Round.Left ? -1.8f : 1.8f, -.45f, 0) };
            return new(face, source, .235f, .14f, i * .004f);
        }
        return new(face, face, 0);
    }
}
