using System;
using System.Numerics;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Game.Motion;

// Bots and NPCs, which the server moves in retail: the sim owns the position, and the model
// follows it through SetPos/Move packets, trailing by however long the client takes to apply them.
internal sealed class SimulatedMotion : CharacterMotion, INavigated
{
    private readonly Func<IBattleCharaProxy?> proxy;
    private readonly Coordinates coordinates;
    private readonly ActorControl actorControl;
    private readonly ModelSync model;
    private readonly Navigator navigator;
    private RemoteMotion? ownerWalk;

    private Vector3 position;
    private float rotation;

    // False until the sim gives the character a transform; the first tick with a model adopts
    // the model's instead, so a turn can't drag it to the origin.
    private bool placed;

    // A step went out since the last Halt, so the model may be aimed ahead of the sim.
    private bool stepping;
    private float stepSpeed;

    private Trajectory? forcedMove;
    private bool skillTravel;
    private bool marching;

    // The forced move's packet animates the model itself (a server carry, an NPC knockback), so no
    // ActorMove may cut across it.
    private bool forcedByActorControl;
    private float forcedSpeed;

    // An NPC, which the server moves through a knockback with its own packet; a bot's knockback is
    // what its client reports, ActorMoves.
    private readonly bool npc;

    // Retail's Super Cyclone push of a Razor Plume (3-4y, row speed 40). UNVERIFIED whether the
    // server sends another duration for other pushes.
    private const float NpcKnockbackSeconds = 0.5f;

    public SimulatedMotion(Func<IBattleCharaProxy?> proxy, Coordinates coordinates, ActorControl actorControl, ObstacleField obstacles, float? turnSpeed, bool npc)
    {
        this.proxy = proxy;
        this.coordinates = coordinates;
        this.actorControl = actorControl;
        this.npc = npc;
        Obstacles = obstacles;
        model = new ModelSync(proxy, coordinates, turnSpeed);
        navigator = new Navigator(this);
    }

    public override Vector3 Position => position;
    public override float Rotation => rotation;
    public ObstacleField Obstacles { get; }
    public float HitboxRadius => proxy()?.HitboxRadius ?? 0f;
    public bool TurnsAlongPath => true;

    public override bool IsMoving => navigator.IsMoving || forcedMove != null;
    public override bool IsForcedMoving => forcedMove != null;
    public override Vector3? Destination => navigator.Destination ?? forcedMove?.End;
    public override bool IsIntercepting => navigator.IsIntercepting;

    public override float ModelDivergence => modelDivergence;
    public override float MaxModelDivergence => maxModelDivergence;
    private float modelDivergence;
    private float maxModelDivergence;

    public override void SetPosition(Vector3 newPosition)
    {
        EndOwnerWalk();
        placed = true;
        position = newPosition;
        model.SetPos(newPosition);
    }

    internal void StopAtDisplayedPosition(Vector3 displayed)
    {
        // End the previous glide at the actual model position, keeping the navigation order.
        stepping = false;
        SetPosition(displayed);
    }

    public override void SetPlacement(Placement placement)
    {
        EndOwnerWalk();
        placed = true;
        position = placement.Position;
        rotation = placement.Rotation;
        model.SetPos(placement.Position, placement.Rotation);
    }

    public override void Seed(Placement placement)
    {
        EndOwnerWalk();
        placed = true;
        position = placement.Position;
        rotation = placement.Rotation;
        model.Assume(placement.Position, placement.Rotation);
    }

    public override void ResendTransform() => model.SetPos(position);

    internal void ApplyOwnerPose(Placement pose, Vector3 velocity, bool jumping, long stamp, bool reconcile = false)
    {
        if (forcedMove != null || npc) return;
        if (ownerWalk == null)
        {
            ownerWalk = new(proxy, coordinates, model);
            ownerWalk.Seed(new(position, rotation));
            stepping = false;
        }
        placed = true;
        position = pose.Position;
        rotation = pose.Rotation;
        ownerWalk.ApplyPose(position, rotation, velocity, jumping, stamp, reconcile);
    }

    internal void EndOwnerWalk()
    {
        if (ownerWalk == null) return;
        ownerWalk = null;
        model.CancelGlide();
        WalkVelocity = default;
    }

    internal Vector3 ReportedVelocity => ownerWalk?.PoseVelocity ?? WalkVelocity;
    internal bool ReportedJump => ownerWalk?.PoseJumping == true;

    // The sim's turn takes effect at once, so a scenario that faces and fires in the same tick
    // still aims where it faced; only the model turns at the turn speed.
    public override void TurnTo(float newRotation)
    {
        if (AssignToOwner)
        {
            OwnerFacing = newRotation;
            return;
        }
        rotation = newRotation;
        model.Turn(newRotation);
    }

    void INavigated.Turn(float newRotation) => TurnTo(newRotation);

    public override void Face(Vector3 target) => navigator.Face(target);

    public override void MoveTo(Vector3 target, float speed, float? finalRotation)
    {
        OwnerFacing = null;
        navigator.MoveTo(target, speed, finalRotation);
    }

    public override void MovePreciselyTo(Vector3 target, float speed, float tolerance)
    {
        if (!AssignToOwner) { base.MovePreciselyTo(target, speed, tolerance); return; }
        OwnerFacing = null;
        navigator.MovePreciselyTo(target, speed, tolerance);
    }

    public override void Follow(SimCharacter? target, float speed) => navigator.Follow(target, speed, forced: false);

    internal void FollowAtRange(SimCharacter target, float distance, float slack) =>
        navigator.Follow(target, 6f, forced: false, distance, slack);

    public void KeepFacing(SimCharacter? target) => navigator.KeepFacing(target);

    public override void Intercept(SimTether? tether, float margin) => navigator.Intercept(tether, margin);

    public override void Stop() => navigator.Stop();

    public override void Clear()
    {
        EndOwnerWalk();
        navigator.Clear();
        forcedMove = null;
    }

    internal Action<ForcedMove>? RelayForcedMove { get; set; }
    internal Vector3 WalkVelocity { get; private set; }
    internal bool AssignToOwner { get; private set; }
    internal float? OwnerFacing { get; private set; }
    internal (float Rotation, float At, float Until)? FacingWindow { get; private set; }
    internal void AssignFacing(float rotation, float at, float duration)
    {
        if (AssignToOwner) FacingWindow = (rotation, at, at + duration);
    }
    internal float? SprintRequestedAt { get; private set; }
    internal void RequestSprint(float at)
    {
        if (AssignToOwner) SprintRequestedAt = at;
    }
    internal float AssignedSpeed => navigator.Speed;
    internal float AssignedTolerance => navigator.ArrivalTolerance ?? .05f;
    internal float? AssignedFinalRotation => navigator.FinalRotation;
    internal void AssignNavigation(bool value)
    {
        if (AssignToOwner == value) return;
        AssignToOwner = value;
        OwnerFacing = null;
        FacingWindow = null;
        SprintRequestedAt = null;
        navigator.DropUnforced();
        navigator.KeepFacing(null);
    }

    public override void Force(ForcedMove move)
    {
        EndOwnerWalk();
        OwnerFacing = null;
        FacingWindow = null;
        SprintRequestedAt = null;
        WalkVelocity = default;
        RelayForcedMove?.Invoke(move);
        skillTravel = move is ForcedMove.Skill;
        marching = move is ForcedMove.March;
        switch (move)
        {
            case ForcedMove.March walk:
            {
                navigator.Clear();
                forcedByActorControl = false;
                var direction = walk.To - position;
                forcedSpeed = walk.DurationSeconds > 0 ? direction.Length() / walk.DurationSeconds : 0;
                if (forcedSpeed > 0) TurnTo(MathF.Atan2(direction.X, direction.Z));
                forcedMove = Trajectory.Walk(position, walk.To, walk.DurationSeconds);
                break;
            }
            case ForcedMove.Skill skill:
                navigator.Clear();
                rotation = skill.To.Rotation;
                forcedMove = skill.Travel(position);
                forcedByActorControl = false;
                break;
            case ForcedMove.Attract attract:
                navigator.Clear();
                Slide(attract.To, Vector3.Distance(position, attract.To) / attract.Speed);
                break;
            case ForcedMove.Knockback kb:
                SlideAway(kb.From, kb.Row.Distance, kb.Row.Speed > 0f ? kb.Row.Distance / kb.Row.Speed : 0f);
                break;
            case ForcedMove.PushAway away:
                SlideAway(away.From, away.Distance, away.DurationSeconds);
                break;
            case ForcedMove.Push push:
            {
                var to = position + new Vector3(MathF.Sin(push.Heading), 0f, MathF.Cos(push.Heading)) * push.Distance;
                Slide(to, push.DurationSeconds);
                break;
            }
            case ForcedMove.Carry carry:
                navigator.Clear();
                actorControl.CarryTo(coordinates.ToGlobal(carry.To), rotation, carry.Timeline);
                forcedMove = Trajectory.Carry(position, carry.To);
                forcedByActorControl = true;
                model.Assume(carry.To);
                break;
            case ForcedMove.IceSlide slide:
            {
                navigator.Clear();
                var direction = slide.To - position;
                var heading = direction.LengthSquared() > 1e-6f ? MathF.Atan2(direction.X, direction.Z) : rotation;
                actorControl.Slide(coordinates.ToGlobal(slide.To), heading);
                forcedMove = Trajectory.Slide(position, slide.To, slide.DurationSeconds);
                forcedByActorControl = true;
                rotation = heading;
                model.Assume(slide.To, heading);
                break;
            }
            case ForcedMove.Teleport teleport:
                SetPlacement(teleport.To);
                break;
            case ForcedMove.Follow follow:
                navigator.Follow(follow.Target, follow.Speed, forced: true);
                break;
        }
    }

    // Placement.Face keeps the facing of a character standing on `from`, which is flung along it.
    private void SlideAway(Vector3 from, float distance, float duration)
        => Slide(new Placement(position, rotation).Face(from).MoveForward(-distance).Position, duration);

    // A knockback or push: an NPC's is one server packet, which the client slides out; a bot's
    // model follows it in ActorMove steps.
    private void Slide(Vector3 to, float duration)
    {
        navigator.Clear();
        if (npc)
        {
            forcedMove = Trajectory.Slide(position, to, NpcKnockbackSeconds);
            forcedByActorControl = true;
            model.NpcKnockback(to, NpcKnockbackSeconds);
            return;
        }
        forcedMove = Trajectory.Slide(position, to, duration);
        forcedByActorControl = false;
        forcedSpeed = duration > 0f ? Vector3.Distance(position, to) / duration : 0f;
    }

    public override void Tick(float deltaSeconds, MotionGates gates)
    {
        WalkVelocity = default;
        if (proxy() is { Exists: true } native)
        {
            var modelPosition = coordinates.ToLocal(native.Position);
            if (!placed)
            {
                position = modelPosition;
                rotation = native.Rotation;
                model.Assume(modelPosition, native.Rotation);
                placed = true;
            }
            modelDivergence = Vector2.Distance(new Vector2(position.X, position.Z), new Vector2(modelPosition.X, modelPosition.Z));
            maxModelDivergence = MathF.Max(maxModelDivergence, modelDivergence);
        }

        if ((skillTravel || marching) && !gates.Alive) forcedMove = null;
        if (forcedMove is { } trajectory)
        {
            trajectory.Advance(deltaSeconds);
            if (marching && forcedSpeed > 0)
            {
                Step(trajectory.Position, trajectory.Ahead(ModelSync.LeadSeconds), forcedSpeed, trajectory.Done);
                if (trajectory.Done) ((INavigated)this).Halt();
            }
            else position = trajectory.Position;
            if (skillTravel) model.SetPos(position, rotation);
            else if (!marching && !forcedByActorControl)
            {
                stepping = true;
                model.Glide(trajectory.Ahead(ModelSync.LeadSeconds), ActorMoveFlags.Knockback, forcedSpeed, now: trajectory.Done);
            }
            if (trajectory.Done) forcedMove = null;
            else if (forcedByActorControl) return;
        }
        else if (!gates.Alive)
        {
            if (ownerWalk != null) SetPlacement(new(position, rotation));
            if (navigator.HasOrders) navigator.Clear();
        }
        else
        {
            if (gates.MovementLocked) navigator.DropUnforced();
            navigator.Tick(deltaSeconds, held: gates.AnimationLocked, maxWalkSpeed: gates.MaxWalkSpeed,
                assignmentOnly: AssignToOwner, expedience: gates.Expedience);
            if (ownerWalk != null)
            {
                ownerWalk.Tick(deltaSeconds, gates);
                return;
            }
        }

        model.Flush(deltaSeconds);
    }

    private void Step(Vector3 next, Vector3 glide, float speed, bool arrived)
    {
        EndOwnerWalk();
        stepping = true;
        stepSpeed = speed;
        var step = new Vector3(next.X - position.X, 0, next.Z - position.Z);
        WalkVelocity = !arrived && step.LengthSquared() > 1e-8f ? Vector3.Normalize(step) * speed : default;
        position = next;
        model.Glide(glide, ActorMoveFlags.None, speed);
    }

    void INavigated.Step(Vector3 next, Vector3 glide, float speed, bool arrived) => Step(next, glide, speed, arrived);

    // The last throttled move left the model short of where the sim stopped; it walks the rest at
    // the walk's speed, since the ground controller moves at the speed byte.
    void INavigated.Halt()
    {
        WalkVelocity = default;
        if (!stepping) return;
        stepping = false;
        model.Glide(position, ActorMoveFlags.None, stepSpeed, now: true);
    }
}
