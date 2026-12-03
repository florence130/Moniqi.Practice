namespace BossMod;

public readonly record struct WDir(float X, float Z)
{
    public float LengthSq() => X * X + Z * Z;
    public float Length() => MathF.Sqrt(LengthSq());
    public WDir Normalized() => Length() is > 0 and var length ? new(X / length, Z / length) : default;
    public float Dot(WDir other) => X * other.X + Z * other.Z;
    public Vector3 ToVec3() => new(X, 0, Z);
    public static WDir operator *(WDir v, float scalar) => new(v.X * scalar, v.Z * scalar);
}
public readonly record struct WPos(float X, float Z)
{
    public WPos(Vector2 value) : this(value.X, value.Y) { }
    public static WDir operator -(WPos a, WPos b) => new(a.X - b.X, a.Z - b.Z);
    public static WPos operator -(WPos a, WDir b) => new(a.X - b.X, a.Z - b.Z);
    public static WPos operator +(WPos a, WDir b) => new(a.X + b.X, a.Z + b.Z);
}
public readonly record struct Angle(float Rad) { public WDir ToDirection() => new(MathF.Sin(Rad), MathF.Cos(Rad)); }
public enum Positional { Any, Front, Flank, Rear }
public sealed class ArenaBounds
{
    public bool Contains(WDir position) => throw new NotSupportedException("BossMod navigation bounds are not bound by the BLM actor adapter.");
}
public sealed class ZoneShape { public Func<WPos, bool> Check { get; init; } = _ => false; }
public sealed class AIHints
{
    public sealed class Enemy(Actor actor)
    {
        public const int PriorityInvincible = -3, PriorityForbidden = -2, PriorityPointless = -1;
        public Actor Actor = actor;
        public int Priority;
        public bool ForbidDOTs;
    }
    public List<Enemy> PriorityTargets { get; } = [];
    public IEnumerable<Enemy> PotentialTargets => PriorityTargets;
    public IEnumerable<Enemy> ForbiddenTargets => [];
    public List<(DateTime activation, ZoneShape shape)> ForbiddenZones { get; } = [];
    public List<Func<WPos, float>> GoalZones { get; } = [];
    public ActionQueue ActionsToExecute { get; } = new();
    public float MaxCastTime = float.MaxValue;
    public float EffectiveMaxCastTime => MaxCastTime;
    public Vector3 ForcedMovement;
    public ArenaBounds PathfindMapBounds { get; } = new();
    public WPos PathfindMapCenter;
    public (Actor? Actor, Positional Positional, bool Imminent, bool Correct) RecommendedPositional;
    public IEnumerable<(bool[] Players, DateTime Activation)> PredictedDamage => [];
    public Enemy? FindEnemy(Actor? actor) => PriorityTargets.FirstOrDefault(e => e.Actor == actor);
    public int NumPriorityTargetsInAOECircle(WPos center, float radius) => PriorityTargets.Count(e => (e.Actor.Position - center).Length() <= radius + e.Actor.HitboxRadius);
    public Func<WPos, float> GoalSingleTarget(Actor target, Actor player, ActorCollection actors, float range)
        => position => -Math.Max(0, (target.Position - position).Length() - target.HitboxRadius - player.HitboxRadius - range);
    public Func<WPos, float> GoalSingleTarget(Actor target, Positional positional, Actor player, ActorCollection actors, float range)
        => throw new NotSupportedException("Positional navigation requires its own actor contract.");
    public static Func<WPos, float> GoalCombined(Func<WPos, float> single, Func<WPos, float> aoe, int count)
        => p => single(p) + aoe(p);
}
public static class ActionPredicate { public static bool IsDashSafe(WPos from, WPos to, AIHints hints) => !hints.ForbiddenZones.Any(z => z.shape.Check(to)); }
