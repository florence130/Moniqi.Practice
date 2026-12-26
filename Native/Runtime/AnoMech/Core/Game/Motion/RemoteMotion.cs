using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Game.Motion;

// A real remote player's seat: their own client moves them, and the poses they report are the
// position. Orders are dropped; forced moves are queued for the owner to apply to their character,
// and this copy shows them the way retail relays another player: an ActorMove aimed where they are
// now, walked at their own pace.
internal sealed class RemoteMotion(Func<IBattleCharaProxy?> proxy, Coordinates coordinates, ModelSync? presentation = null) : CharacterMotion
{
    private const float NetworkWalkInterval = .06f;
    private const float AngularCatchUpSpeed = MathF.PI * 20f;
    // An ActorMove's speed byte holds tenths of a y/s, up to this.
    private const float MaxWalkSpeed = 25.5f;

    private readonly ModelSync model = presentation ?? new(proxy, coordinates, turnSpeed: null);
    private readonly RemotePoseTrack track = new();

    // Where the client has this copy, if its ground controller walks as ModelSync says: to the last
    // ActorMove's spot at that packet's speed.
    private Vector3 modelPosition;
    private Vector3 walkTarget;
    private float walkSpeed;
    // What this tick's ActorMove carries, if ModelSync sends one.
    private Vector3 aim;
    private float aimSpeed;
    private float rotation;
    private bool placed;
    // In a jump the client flies the copy itself, so it only walks it over the ground.
    // UNVERIFIED in game, like the jump flags.
    private bool aimInAir;
    private bool walkInAir;

    // The owner's jump as their poses show it. Retail marks its stages with packets of their own,
    // sent the moment they happen at that stage's height: each goes out at once, in order.
    private bool poseJumping;
    private bool poseFalling;
    private float jumpPeak;
    private readonly Queue<(ActorMoveFlags Flags, float Y)> jumpStages = new();

    private Vector3? targetPosition;
    private float targetRotation;
    private float settledSeconds;
    private bool reconcileStop;

    private readonly List<ForcedMove> outbox = [];

    // Edge-triggered on the (target, speed) pair: Umad P1's confused chase re-issues Follow every
    // tick with the same target.
    private (SimCharacter? Target, float Speed) lastFollow;

    public override Vector3 Position => targetPosition ?? modelPosition;
    public override float Rotation => targetPosition == null ? rotation : targetRotation;
    public override bool IsMoving => false;

    // As the owner's client reported it.
    public Vector3 PoseVelocity => track.Velocity;
    public bool PoseJumping => poseJumping;

    // The model walks toward the pose in Tick. Only a new spot or velocity starts the
    // extrapolation over: a repeat, or a turn on its own, says nothing new about where they are.
    public void ApplyPose(Vector3 position, float poseRotation, Vector3 velocity, bool jumping, long stamp = 0,
        bool reconcile = false)
    {
        reconcileStop = reconcile && !jumping && velocity == Vector3.Zero;
        if (!reconcileStop || targetPosition != position || targetRotation != poseRotation) settledSeconds = 0;
        targetRotation = poseRotation;
        TrackJump(position.Y, jumping);
        track.Push(position, velocity, stamp);
        targetPosition = position;
    }

    // Takes off from the last pose's height and peaks where the poses start coming down.
    private void TrackJump(float y, bool jumping)
    {
        if (jumping && !poseJumping)
        {
            poseFalling = false;
            jumpPeak = y;
            jumpStages.Enqueue((ActorMoveFlags.JumpStart | ActorMoveFlags.InAir, targetPosition?.Y ?? y));
        }
        else if (jumping && !poseFalling)
        {
            if (y >= jumpPeak) jumpPeak = y;
            else
            {
                poseFalling = true;
                jumpStages.Enqueue((ActorMoveFlags.Apex | ActorMoveFlags.InAir | ActorMoveFlags.Falling, jumpPeak));
            }
        }
        else if (!jumping && poseJumping)
            jumpStages.Enqueue((ActorMoveFlags.Landed, y));
        poseJumping = jumping;
    }

    // In the order the mechanic made them.
    public IReadOnlyList<ForcedMove> DrainForced()
    {
        if (outbox.Count == 0) return [];
        var moves = outbox.ToArray();
        outbox.Clear();
        return moves;
    }

    public override void SetPosition(Vector3 position)
    {
        ResetPose();
        Place(position);
        model.SetPos(position);
    }

    public override void SetPlacement(Placement placement)
    {
        ResetPose();
        Place(placement.Position);
        rotation = placement.Rotation;
        model.SetPos(placement.Position, placement.Rotation);
    }

    public override void Seed(Placement placement)
    {
        ResetPose();
        Place(placement.Position);
        rotation = placement.Rotation;
        model.Assume(placement.Position, placement.Rotation);
    }

    public override void ResendTransform()
    {
        SetPlacement(new(Position, Rotation));
    }

    private void ResetPose()
    {
        reconcileStop = false;
        settledSeconds = 0;
        targetPosition = null;
        poseJumping = poseFalling = false;
        jumpStages.Clear();
        track.Clear();
    }

    // The model stands there, with no walk under way.
    private void Place(Vector3 position)
    {
        placed = true;
        modelPosition = walkTarget = aim = position;
        walkSpeed = aimSpeed = 0f;
        walkInAir = aimInAir = false;
    }

    public override void TurnTo(float newRotation) { }
    public override void Face(Vector3 target) { }
    public override void MoveTo(Vector3 target, float speed, float? finalRotation) { }
    public override void Intercept(SimTether? tether, float margin) { }
    public override void Stop() { }

    // A strat walking its bots: the person in this seat is playing, not being driven.
    public override void Follow(SimCharacter? target, float speed) { }

    // Sent on a change only; ForceFollow is re-issued every tick.
    private void ForceFollow(SimCharacter? target, float speed)
    {
        var liveTarget = target.IsAlive() ? target : null;
        if (ReferenceEquals(liveTarget, lastFollow.Target) && (liveTarget == null || speed == lastFollow.Speed)) return;
        lastFollow = (liveTarget, speed);
        outbox.Add(new ForcedMove.Follow(liveTarget, speed));
    }

    public override void Force(ForcedMove move)
    {
        switch (move)
        {
            case ForcedMove.Follow follow:
                ForceFollow(follow.Target, follow.Speed);
                return;
            // The owner is sent a heading, taken from where this copy has them.
            case ForcedMove.PushAway away:
                var position = Position;
                var dx = position.X - away.From.X;
                var dz = position.Z - away.From.Z;
                if (dx * dx + dz * dz < 1e-6f) return;
                outbox.Add(away.Along(MathF.Atan2(dx, dz)));
                return;
            case ForcedMove.IceSlide slide:
                var offset = slide.To - Position;
                if (offset.LengthSquared() < 1e-6f) return;
                outbox.Add(new ForcedMove.Push(MathF.Atan2(offset.X, offset.Z), offset.Length(), slide.DurationSeconds));
                return;
            // This copy snaps too, so mechanics read the new spot until the owner's next pose.
            case ForcedMove.Teleport teleport:
                SetPlacement(teleport.To);
                break;
        }
        outbox.Add(move);
    }

    public override void Clear()
    {
        outbox.Clear();
        lastFollow = default;
        Place(Position);
        rotation = Rotation;
        ResetPose();
    }

    public override void Tick(float deltaSeconds, MotionGates gates)
    {
        if (!placed && proxy() is { Exists: true } native)
        {
            Place(coordinates.ToLocal(native.Position));
            rotation = native.Rotation;
            model.Assume(modelPosition, rotation);
        }

        // A jump the copy died in is over.
        if (!gates.Alive && targetPosition != null) SetPlacement(new(Position, Rotation));
        if (gates.Alive && targetPosition != null)
        {
            ReconcileRestingCopy(deltaSeconds, gates);
            FollowPose(deltaSeconds);
        }
        if (model.Flush(deltaSeconds, NetworkWalkInterval)) (walkTarget, walkSpeed, walkInAir) = (aim, aimSpeed, aimInAir);
        Walk(deltaSeconds);
    }

    // A spawn or animation can consume the last ActorMove without moving the
    // model. Re-seed only the display cursor after a sustained, stationary
    // disagreement. Never feed a native position back into encounter decisions.
    private void ReconcileRestingCopy(float deltaSeconds, MotionGates gates)
    {
        if (!reconcileStop || gates.MovementLocked || gates.AnimationLocked || jumpStages.Count != 0 ||
            Vector3.DistanceSquared(Position, modelPosition) > .01f)
        {
            settledSeconds = 0;
            return;
        }
        if ((settledSeconds += deltaSeconds) < 1.2f) return;
        settledSeconds = 0;
        if (proxy() is not { Exists: true, Slot: >= 0, IsCasting: false } native) return;
        var actual = coordinates.ToLocal(native.Position);
        if (!float.IsFinite(actual.LengthSquared()) || !float.IsFinite(native.Rotation)) return;
        var delta = Position - actual;
        if (delta.X * delta.X + delta.Z * delta.Z <= .0625f &&
            MathF.Abs(MathUtil.NormalizeRotation(targetRotation - native.Rotation)) <= .10f) return;
        Place(actual);
        rotation = native.Rotation;
        model.CancelGlide();
        model.Assume(actual, rotation);
    }

    // The client's own walk, which runs after the packets of its frame.
    private void Walk(float deltaSeconds)
    {
        var away = walkTarget - modelPosition;
        if (walkInAir) away.Y = 0f;
        var distance = away.Length();
        var step = walkSpeed * deltaSeconds;
        modelPosition = distance <= step ? walkTarget : modelPosition + away / distance * step;
        if (walkInAir) modelPosition.Y = walkTarget.Y;
    }

    private void FollowPose(float deltaSeconds)
    {
        var target = track.Advance(deltaSeconds, NetworkWalkInterval);
        rotation = MathUtil.StepRotation(rotation, targetRotation, AngularCatchUpSpeed * deltaSeconds);
        if (Vector3.Distance(target, modelPosition) > RemotePoseTrack.SnapDistance)
        {
            Place(Position);
            model.SetPos(modelPosition, rotation);
            return;
        }
        var stage = jumpStages.TryDequeue(out var next);
        var flags = stage ? next.Flags
            : !poseJumping ? ActorMoveFlags.None
            : poseFalling ? ActorMoveFlags.InAir | ActorMoveFlags.Falling
            : ActorMoveFlags.InAir;
        aim = target;
        if (stage) aim.Y = next.Y;
        aimInAir = flags != ActorMoveFlags.None;
        // The player's own pace while the copy keeps up with them, slow enough that it's still
        // walking when the next packet comes: the client walks this frame's time on top of the
        // interval. In the byte's tenths, rounded down for the same reason.
        var away = aim - modelPosition;
        if (aimInAir) away.Y = 0f;
        var walkSeconds = NetworkWalkInterval + Math.Min(deltaSeconds, NetworkWalkInterval);
        var distance = away.Length();
        var maxSpeed = distance < 2 ? 11f : MaxWalkSpeed;
        aimSpeed = distance < .001f ? 0 : MathF.Max(.1f, MathF.Floor(MathF.Min(distance / walkSeconds, maxSpeed) * 10f) / 10f);
        model.Face(rotation);
        model.Glide(aim, flags, aimSpeed, now: stage);
    }
}
