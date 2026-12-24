using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Map;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using Starlit.World;

namespace Starlit.Practice;

// The room is private to one stay. No registration in the base duty catalog or combat registry.
internal sealed class LocalZone(RoomSpec room) : IZone
{
    public string Name => room.Title;
    public uint TerritoryId => room.Territory;
    public Vector3 Origin => room.Origin;
    public bool AppliesDutySync => false;
    public IReadOnlyList<WaymarkLayout> WaymarkPresets { get; } = [new("None", [])];
    public DutyInitData DutyInitData { get; } = new(new EntranceBarrier(room.BarrierObject, room.BarrierPlacement,
        room.BarrierGroup, room.Door, room.DoorYaw), [], [], []);
}

internal sealed class Visit : IDisposable
{
    private readonly Game game;
    private LocalZone? zone;
    private RoomSpec spec = null!;
    private int seed;
    private float stable, waiting;
    private VisitPhase resume;
    private bool disposed, cancelled;
    public VisitPhase Phase { get; private set; }
    public string Message { get; private set; } = "";
    public bool Owns => zone != null && ReferenceEquals(zone, game.Zone) && game.Mode == SessionMode.Local;
    public uint LeftId { get; private set; }
    public uint RightId { get; private set; }
    public Vector3 LocalPlayerPosition => Owns ? Natives.BattleCharas.LocalPlayer.Position - spec.Origin : default;
    internal Visit(Game runtime)
    {
        game = runtime;
        game.InstanceExited += OnExit;
    }
    internal static string EntryProblem(Game game)
    {
        if (game.Zone != null || Natives.Zone.IsActive) return "请先退出当前练习。";
        if (!Natives.Zone.IsInInn()) return "请先回旅馆客房，再进入牌室。";
        if (Natives.Zone.StartBlockedReason(out _) is { } why)
        {
            return why switch { "not logged in" => "请先登录角色。", "seated, dozing or in an emote" => "请先起身并结束当前动作。",
                "a fashion accessory is out" => "请先收起时尚配饰。", _ => "当前无法进入牌室，请等角色和场景就绪。" };
        }
        return "";
    }
    public void Enter(RoomSpec room, int roomSeed)
    {
        if (disposed || Phase != VisitPhase.Idle) return;
        if (EntryProblem(game) is {Length:>0} problem) { End(problem); return; }
        spec = room; seed = roomSeed; zone = new LocalZone(room); Phase = VisitPhase.Entering;
        game.ZoneIn(zone, SessionMode.Local, Entered);
    }
    private void Entered(string? rejection)
    {
        if (rejection != null || !Owns) { End("载入牌室未成功，已取消入场。"); return; }
        if (cancelled || disposed) { Leave(); return; }
        Phase = VisitPhase.Loading;
    }
    private void SpawnGuests()
    {
        try
        {
            var world = game.World;
            world.Reseed(seed);
            var slots = new PartySlot?[8];
            slots[(int)PartyRole.RegenHealer] = new BotSlot(PartyPresets.Standard[2] with { Name = spec.Left.Name, Head = 0, MainHand = 0 }, true);
            slots[(int)PartyRole.PhysRangedDps] = new BotSlot(PartyPresets.Standard[6] with { Name = spec.Right.Name, Head = 0, MainHand = 0 }, true);
            world.SeatParty(slots);
            Phase = VisitPhase.Spawning;
        }
        catch { Message = "无法安排牌友入场。"; Leave(); }
    }
    public void Tick(float delta)
    {
        if (Phase is VisitPhase.Idle or VisitPhase.Entering or VisitPhase.Leaving or VisitPhase.Ended) return;
        if (!Owns) { End("场地已切换。"); return; }
        if (!Natives.Zone.IsActive || game.ActiveScenario != null) { Message = "场地已关闭。"; Leave(); return; }
        bool ready=Natives.Zone.IsReady(spec.Territory), exists=Natives.BattleCharas.LocalPlayer.Exists;
        if (!ready || !exists)
        {
            if(Phase!=VisitPhase.Suspended) {resume=Phase;Phase=VisitPhase.Suspended;}
            stable=0;waiting+=delta;
            Message=!exists?"正在等待角色模型":"正在等待场景载入";
            if(waiting>10) {Message+="，等待超时。"; Leave();}
            return;
        }
        stable+=delta;
        if(Phase==VisitPhase.Suspended)
        {
            if(stable<.35f) return;
            Phase=resume; Message=""; waiting=0;
        }
        if(Phase==VisitPhase.Loading)
        {
            if(stable<.65f) return;
            SpawnGuests();return;
        }
        if(Phase==VisitPhase.Settling)
        {
            if(stable<.45f) return;
            Natives.Zone.InitializeArenaView(spec.Origin);
            Phase=VisitPhase.Present;
        }
        var party = game.World.Party;
        if (party.Get(PartyRole.RegenHealer) is not SimPartyNpc { PacketSpawnFailed: false, IsActive: true } left ||
            party.Get(PartyRole.PhysRangedDps) is not SimPartyNpc { PacketSpawnFailed: false, IsActive: true } right)
        { Message = "牌友未能入场。"; Leave(); return; }
        if (Phase != VisitPhase.Spawning || left.PacketSpawnPending || right.PacketSpawnPending) return;
        left.AiEnabled = right.AiEnabled = false;
        left.SetPosition(new Placement(spec.Left.Position, spec.Left.Yaw));
        right.SetPosition(new Placement(spec.Right.Position, spec.Right.Yaw));
        left.SetTargetable(false);
        right.SetTargetable(false);
        LeftId = left.EntityId; RightId = right.EntityId;
        Natives.BattleCharas.LocalPlayer.SetPos(spec.Origin + spec.Arrival, spec.Player.Yaw);
        stable = 0;
        Phase = VisitPhase.Settling;
    }
    public void SeatPlayer()
    {
        if (Owns && Phase == VisitPhase.Present && Natives.Zone.IsReady(spec.Territory))
            Natives.BattleCharas.LocalPlayer.SetPos(spec.Origin + spec.Player.Position, spec.Player.Yaw);
    }
    public void Leave()
    {
        cancelled = true;
        if (Phase is VisitPhase.Ended or VisitPhase.Leaving) return;
        if (!Owns) { if (Phase != VisitPhase.Entering) End(Message); return; }
        Phase = VisitPhase.Leaving;
        game.Leave();
    }
    private void End(string message) { Phase = VisitPhase.Ended; Message = message; }
    private void OnExit() { if (Phase != VisitPhase.Idle && !Owns) End(Message); }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { Leave(); } finally { game.InstanceExited -= OnExit; }
    }
}
