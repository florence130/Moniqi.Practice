global using System.Numerics;
using System.Runtime.InteropServices;
using Moniqi.BossModAdapter;

namespace BossMod
{
    internal sealed class AdapterScope : IDisposable
    {
        [ThreadStatic] private static Blm90Frame? current;
        private readonly Blm90Frame? previous = current;
        internal static readonly DateTime Epoch = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        internal static Blm90Frame Frame => current ?? throw new InvalidOperationException("No actor frame bound.");
        public static AdapterScope Enter(Blm90Frame frame) { var scope = new AdapterScope(); current = frame; return scope; }
        public void Dispose() => current = previous;
    }
    public enum Class { THM = 7, BLM = 25, MNK = 20, DRG = 22, NIN = 30, RPR = 39, SMN = 27, RDM = 35, PCT = 42, BRD = 23, DNC = 38, SCH = 28, AST = 33 }
    public enum Visibility { Visible, Blocked }
    public readonly record struct HPMP(uint CurHP, uint MaxHP, uint CurMP, uint MaxMP);
    public sealed record ActorStatus(uint ID, ulong SourceID, DateTime ExpireAt, int Extra);
    public sealed class Actor
    {
        public ulong InstanceID, TargetID;
        public int Level;
        public WPos Position;
        public Vector3 PosRot;
        public Angle Rotation;
        public float HitboxRadius;
        public HPMP HPMP;
        public bool InCombat, IsTargetable, IsStrikingDummy, IsAlly, Omnidirectional;
        public Class Class = Class.BLM;
        public Visibility Visibility;
        public object? CastInfo;
        public List<object> PendingKnockbacks = [];
        public List<ActorStatus> Statuses = [];
        public bool IsDead => HPMP.CurHP == 0;
        public bool IsDeadOrDestroyed => IsDead;
        public float HPRatio => HPMP.MaxHP == 0 ? 0 : HPMP.CurHP / (float)HPMP.MaxHP;
        public long PendingMPRaw => HPMP.CurMP;
        public ActorStatus? FindStatus<T>(T sid, ulong? source = null, DateTime? max = null) where T : Enum
            => FindStatus(Convert.ToUInt32(sid), source, max);
        public ActorStatus? FindStatus(uint sid, ulong? source = null, DateTime? max = null)
            => Statuses.FirstOrDefault(s => s.ID == sid && (source == null || s.SourceID == source));
        public float DistanceToHitbox(Actor target) => Math.Max(0, (target.Position - Position).Length() - HitboxRadius - target.HitboxRadius);
        public WDir DirectionTo(Actor target) => (target.Position - Position).Normalized();
    }
    public sealed class ActorCollection
    {
        public List<Actor> Items = [];
        public Actor? Find(ulong id) => Items.FirstOrDefault(a => a.InstanceID == id);
    }
    public sealed class PartyState
    {
        public const int MaxPartySize = 8;
        public List<Actor> Members = [];
        public IEnumerable<Actor> WithoutSlot(bool includeDead = false, bool excludeAlliance = false, bool excludeNPCs = false)
            => Members.Where(p => includeDead || !p.IsDead);
        public IEnumerable<(int, Actor)> WithSlot(bool excludeAlliance = false) => Members.Select((p, i) => (i, p));
    }
    public readonly record struct Cooldown;
    public sealed class ClientState
    {
        internal Blm90Frame Frame = null!;
        public float? CountdownRemaining => Frame.Countdown;
        public Cooldown[] Cooldowns => [];
        public uint[] DutyActions => [];
        public float AnimationLock => Frame.SourceLock;
        public PlayerStats PlayerStats { get; } = new();
        public (float Remaining, uint Action) ComboState => default;
        public T GetGauge<T>() where T : struct
        {
            if (typeof(T) != typeof(FFXIVClientStructs.FFXIV.Client.Game.Gauge.BlackMageGauge)) throw new NotSupportedException();
            return (T)(object)new FFXIVClientStructs.FFXIV.Client.Game.Gauge.BlackMageGauge
            {
                AstralStacks = Frame.Astral, UmbralStacks = Frame.Umbral, UmbralHearts = Frame.Hearts,
                PolyglotStacks = Frame.Polyglot, AstralSoulStacks = Frame.AstralSoul, ParadoxActive = Frame.Paradox,
                EnochianTimer = (int)(Frame.NextPolyglot * 1000),
            };
        }
        public int GetInventoryItemQuantity(uint id) => 0;
    }
    public sealed class PlayerStats { public int SpellSpeed, SkillSpeed, Haste; }
    public sealed class WorldState
    {
        public DateTime CurrentTime;
        public ClientState Client { get; } = new();
        public ActorCollection Actors { get; } = new();
        public PartyState Party { get; } = new();
        public FrameState Frame { get; } = new();
        public DateTime FutureTime(float seconds) => CurrentTime.AddSeconds(seconds);
    }
    public sealed class FrameState { public ulong Index; }
    public sealed record ActorCastEvent(ActionID Action);
    public sealed class BossModule(Actor actor) { public Actor PrimaryActor = actor; }
    public sealed class BossModuleManager
    {
        public BossModule? ActiveModule;
        public RaidCooldowns RaidCooldowns { get; } = new();
    }
    public sealed class RaidCooldowns
    {
        public sealed record Entry(int Slot, DateTime AvailableAt);
        public List<Entry> DamageCooldowns => float.IsFinite(AdapterScope.Frame.RaidBuffsIn) && AdapterScope.Frame.RaidBuffsIn < 118f
            ? [new(0, AdapterScope.Epoch.AddSeconds(AdapterScope.Frame.Time + AdapterScope.Frame.RaidBuffsIn))] : [];
        public float DamageBuffLeft(Actor player, Actor? target) => AdapterScope.Frame.RaidBuffsLeft;
    }
    public static class StateTimeline
    {
        public static IEnumerable<DateTime> Raidwides(BossModule? module, WorldState world, AIHints hints)
            => AdapterScope.Frame.DamageIncoming ? [world.FutureTime(1)] : [];
    }
    public static class ActionSpeed { public static float GCDRounded(int speed, int haste, int level) => AdapterScope.Frame.GcdLength; }
    public static class CollectionExtensions
    {
        public static Span<T> AsSpan<T>(this List<T> list) => CollectionsMarshal.AsSpan(list);
        public static void SortByReverse<T, K>(this List<T> list, Func<T, K> key) => list.Sort((a, b) => Comparer<K>.Default.Compare(key(b), key(a)));
        public static Actor? Closest(this IEnumerable<Actor> actors, WPos position) => actors.MinBy(a => (a.Position - position).LengthSq());
        public static Vector2 XZ(this Vector3 v) => new(v.X, v.Z);
        public static Vector3 XYZ(this Vector3 v) => v;
    }
}
namespace FFXIVClientStructs.FFXIV.Client.Game.Gauge
{
    internal struct BlackMageGauge
    {
        public int AstralStacks, UmbralStacks, UmbralHearts, PolyglotStacks, AstralSoulStacks, EnochianTimer;
        public bool ParadoxActive;
    }
}
