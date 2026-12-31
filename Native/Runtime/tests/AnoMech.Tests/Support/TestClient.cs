using System.Reflection;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using Dalamud.Plugin.Services;

namespace AnoMech.Tests;

// One player's game client: its own fake game, Game and MultiplayerManager. Natives and Plugin's
// services are process-wide, so a client points them at its own for each call into it. Its
// timeline is stamped with the relay's clock, which every client shares: a client's own run clock
// only starts with its run, after it has already shown the host's first packets.
internal sealed class TestClient
{
    // One scope per room, outside the frame loop. A peer can still have its
    // replay adapters installed when the simulation returns or an assertion fails.
    internal sealed class RoomScope : IDisposable
    {
        private readonly NativesState previous = new();
        private readonly bool auto = DebugBotControl.Enabled;
        private readonly (string Name, object? Value)[] services =
        [
            (nameof(Plugin.Framework), Plugin.Framework), (nameof(Plugin.Log), Plugin.Log),
            (nameof(Plugin.Config), Plugin.Config), (nameof(Plugin.ObjectTable), Plugin.ObjectTable),
            (nameof(Plugin.Game), Plugin.Game), (nameof(Plugin.Multiplayer), Plugin.Multiplayer)
        ];

        public RoomScope() => previous.Capture();

        public void Dispose()
        {
            previous.Restore();
            foreach (var (name, value) in services) DalamudServices.Install(name, value!);
            DebugBotControl.Enabled = auto;
        }
    }

    private static readonly IObjectTable NoObjects = DispatchProxy.Create<IObjectTable, DalamudServices.NullService>();

    private readonly Configuration config = new();
    private readonly NativesState natives = new();
    private readonly Dictionary<uint, List<(double At, string Name)>> names = new();
    private readonly TestRelay relay;
    private bool botControl;

    public string Name { get; }
    public PartyRole Seat { get; }
    public bool IsHost { get; }
    public Guid PeerId => Multiplayer.MyPeerId;
    // Every numbered message as it first left, as it was then, and every one taken from another
    // client, on the relay's clock.
    public List<(double At, MpMessage Message, string Json)> StreamSent { get; } = [];
    public List<(double At, Guid From, MpMessage Message)> StreamTaken { get; } = [];
    internal PeerCastTimings CastTimings { get; } = new();
    public Configuration Config => config;
    public FakeGame Fake { get; }
    public Game Game { get; }
    public MultiplayerManager Multiplayer { get; }
    public TraceLog Log { get; }

    public TestClient(string name, PartyRole seat, int seed, TestRelay relay, bool isHost, int slotOffset, (int Min, int Max) spawnFrames,
        bool manualPulls = false, bool useRoomSockets = false,
        Func<System.Net.IPAddress, CancellationToken, Task<IRoomGateway>>? discoverRoomGateway = null,
        Func<System.Net.IPAddress[]>? localRoomIPv6Addresses = null)
    {
        Name = name;
        Seat = seat;
        IsHost = isHost;
        this.relay = relay;
        Fake = FakeGame.Create();
        Fake.BattleCharas.SlotOffset = slotOffset;
        Fake.EventObjects.SlotOffset = slotOffset;
        Fake.BattleCharas.PacketSpawnFrames = spawnFrames;
        // A real player's job always fits their seat; job-keyed actions read it.
        Fake.BattleCharas.Player.ClassJob = PartyPresets.Standard[(int)seat].ClassJob;
        Game? game = null;
        Log = TraceLog.Create(() => game?.Events.Elapsed ?? 0f);
        Fake.Activate();
        InstallServices();
        Game = game = new Game { ManualPulls = manualPulls };
        Multiplayer = new MultiplayerManager { RelayFactory = useRoomSockets ? null : relay.Connect, DisplayName = name,
            DiscoverRoomGateway = discoverRoomGateway ?? ((_, _) => throw new InvalidOperationException("A test must provide its own gateway.")),
            LocalRoomIPv6Addresses = localRoomIPv6Addresses ?? (() => []),
            Time = relay.Time, NextSeed = () => seed };
        Multiplayer.ActorReplayed += (local, host) => Remember(local, $"actor 0x{host:X}", relay.Now);
        Multiplayer.StreamSent += message => StreamSent.Add((relay.Now, message, JsonSerializer.Serialize(message)));
        Multiplayer.StreamTaken += (from, message) => StreamTaken.Add((relay.Now, from, message));
        Fake.Timeline.Clock = () => (float)relay.Now;
        if (!isHost)
        {
            Multiplayer.StreamTaken += (_, message) => CastTimings.Received(message, Game.Events.Elapsed);
            Fake.Timeline.CastSubmitted = (actor, cast, row) =>
                CastTimings.Submitted(NameAt(actor, relay.Now), cast, row, Game.Events.Elapsed);
        }
        InstallServices();
        Deactivate();
    }

    public void Do(Action action)
    {
        Activate();
        try { action(); }
        finally { Deactivate(); }
    }

    // A frame in Plugin.OnFrameworkUpdate's order.
    public void Frame(float deltaSeconds) => Do(() =>
    {
        relay.RaiseDisconnects(PeerId);
        Fake.Frame(deltaSeconds, delta =>
        {
            Natives.Tick(delta);
            Game.Tick(delta);
            Multiplayer.Tick(delta);
        });
        RecordNames();
    });

    // An entity id as both clients name it at `at`: its seat's role, or the host's entity id for an
    // actor the host spawned.
    public string NameAt(uint entityId, double at)
    {
        if (entityId is 0 or 0xE0000000) return "nobody";
        if (names.TryGetValue(entityId, out var history))
        {
            var name = history[0].Name;
            foreach (var (from, later) in history)
                if (from <= at + 1e-4) name = later;
            return name;
        }
        return IsHost ? $"actor 0x{entityId:X}" : $"unknown 0x{entityId:X}";
    }

    private void RecordNames()
    {
        var at = relay.Now;
        foreach (var role in Enum.GetValues<PartyRole>())
            if (Game.World.Party.Get(role) is { EntityId: not 0 } member) Remember(member.EntityId, role.ToString(), at);
    }

    private void Remember(uint entityId, string name, double at)
    {
        if (!names.TryGetValue(entityId, out var history)) names[entityId] = history = [];
        if (history.Count == 0 || history[^1].Name != name) history.Add((history.Count == 0 ? double.NegativeInfinity : at, name));
    }

    private void Activate()
    {
        natives.Restore();
        DalamudServices.Install(nameof(Plugin.Framework), Fake.Framework);
        InstallServices();
        DebugBotControl.Enabled = botControl;
    }

    private void InstallServices()
    {
        DalamudServices.Install(nameof(Plugin.Log), Log);
        DalamudServices.Install(nameof(Plugin.Config), config);
        DalamudServices.Install(nameof(Plugin.ObjectTable), NoObjects);
        if (Game != null) DalamudServices.Install(nameof(Plugin.Game), Game);
        if (Multiplayer != null) DalamudServices.Install(nameof(Plugin.Multiplayer), Multiplayer);
    }

    private void Deactivate()
    {
        natives.Capture();
        botControl = DebugBotControl.Enabled;
    }
}
