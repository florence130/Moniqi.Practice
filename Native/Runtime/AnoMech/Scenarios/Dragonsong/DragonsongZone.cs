using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Map;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Scenarios.Dragonsong;

// Dragonsong's Reprise (Ultimate), authored the upstream way: one IScenario per mechanic block.
// A separate zone instance from Scenarios/Dsr's, so both duties can be listed during the rebuild.
public sealed class DragonsongZone : IZone
{
    public static readonly DragonsongZone Instance = new();

    // Weather, music and the director's arena layout per phase, from the existing DSR's environment table
    // (Scenarios/Dsr/DsrPhaseEnvironment.cs); the music rows resolve in the CN BGM sheet to 920 Event_Soten,
    // 921 Boss02, 922 Ban_Nidhogg_02, 923 Event_DragonWar, 924 Dungeon_Kyoko, 925 Event_27,
    // 926 Ban_Nidhogg_01, 907 Ban_06. UNVERIFIED: which track plays in which phase was not heard against a
    // clear; the mid-phase layout cues are
    // replayed by DragonsongChoreography.Stage (P2Layouts, P6Layouts).
    public static readonly Phase Knights = Environment("P1", 2, 920, 0, 1, 758);
    public static readonly Phase PureOfHeart = Environment("P1.5", 2, 920, 0, 0x14, 758);
    public static readonly Phase Thordan = Environment("P2", 45, 921, 0, 0x1E, 765);
    public static readonly Phase Nidhogg = Environment("P3", 3, 922, 0, 0x48, 758);
    public static readonly Phase Eyes = Environment("P4", 3, 923, 0, 0x5A, 758);
    public static readonly Phase Rescue = Environment("P4.5", 2, 924, 0, 0x14, 758);
    public static readonly Phase ThordanReturns = Environment("P5", 46, 925, 0, 0x64, 765);
    public static readonly Phase Dragons = Environment("P6", 3, 926, 1, 0x2D, 758);
    // Weather selects the final circular floor; no additional director tuple is needed on direct entry.
    public static readonly Phase DragonKing = Environment("P7", 47, 907, null, null, null);

    internal const uint LayoutUpdate = 0x80000016;
    // DSR's speech-box lines are InstanceContentTextData 32600 + n (BattleTalkLine). Shown through the
    // client's BattleTalk window; 5s matches the boxes in video 2.
    internal const uint TextStart = 32600;
    internal const float TalkSeconds = 5f;

    internal static void Talk(SimWorld world, SimCharacter? speaker, uint line, uint nameId)
    {
        if (speaker is { IsActive: true }) world.Talk(TextStart + line, nameId, residentName: false, TalkSeconds, style: 0);
    }

    // A friendly NPC's NpcYell line as retail shows it: a balloon over the speaker plus a log line
    // (video 2, P6 195-205; user, 2026-11-13: the P6-end lines were wrong as BattleTalk boxes). The
    // yell queue never handled freshly spawned allies, so the balloon is opened on the actor itself;
    // a speech box with the row's text only when there is no actor to carry it.
    internal static void SayYell(SimWorld world, SimCharacter? speaker, uint nameId, uint npcYellRow)
    {
        if (!world.YellBalloon(speaker, npcYellRow))
            world.Talk(1u << 30 | npcYellRow, nameId, residentName: false, TalkSeconds, style: 0);
    }

    // The foreign poet's narration between phases. Retail plays it as an InstanceContentTextClip in
    // TalkSubtitle mode (a dark box); here it is a speech box under the poet's name (ENpcResident
    // "异国的诗人"): UIModule.ShowTalkSubtitle and BattleTalk style 6 showed nothing in game.
    internal const uint PoetName = 1000533;
    // Only this duty's authored text rows may be replayed by a room client.
    private const uint PoetResidentNameId = PoetName;
    private static readonly IEnumerable<uint> BattleTextIds = DialogueRows();
    private static IEnumerable<uint> DialogueRows()
    {
        foreach (var field in typeof(BattleTalkLine).GetFields())
            if (field.IsLiteral && field.GetRawConstantValue() is uint line) yield return TextStart + line;
    }

    internal static void Narrate(SimWorld world, uint line, float seconds = TalkSeconds)
        => world.Talk(TextStart + line, PoetName, residentName: true, seconds, style: 0);
    private const uint MapChange = 0x8000001F;

    private static Phase Environment(string name, byte? weather, ushort bgm, uint? layoutArg1, uint? layoutArg2, uint? map)
        => new(Instance, name, weather, bgm, world =>
        {
            // Use the authored round floor for P2. Exact client contact at its rim is unverified.
            if (name == "P2") world.EnforceArenaBoundary(RoundRadius, "越出场地边界");
            else world.ClearArenaBoundary();
            // The room replays mechanics on the host. Local numeric combat requires a confirmed solo profile.
            world.Numbers = (world.SimEvents.Listener is Multiplayer.RoomDragonsongCombatRun || world.SimEvents.Listener is not Multiplayer.RoomDragonsongRun && Plugin.Config.DragonsongRealDamage) ? DragonsongNumbers.For(name, DragonsongFight.Of(world)) : null;
        })
        {
            Layout = world =>
            {
                if (layoutArg1 is { } a1 && layoutArg2 is { } a2) world.Map.DirectorUpdate(LayoutUpdate, a1, a2);
                if (map is { } m) world.Map.DirectorUpdate(MapChange, m);
            }
        };

    // P2 and P5 are fought on a round arena.
    public const float RoundRadius = 21f;

    internal static void ShowNidhoggFloor(SimWorld world)
    {
        world.ClearArenaBoundary();
        world.Map.DirectorUpdate(LayoutUpdate, 0, P2UltimateEnd.DragonsongP2UltimateEndState.P3Layout);
        world.Map.SetPhaseWeather(PhaseEnvironment.NidhoggWeather, false);
    }

    public string Name => "Dragonsong's Reprise";
    public uint TerritoryId => 968;
    public Vector3 Origin => new(100, 0, 100);

    // Mogu P1 04m37s, read west to east: 1 A B 2 north, D 4 C 3 south.
    // The guide establishes the order. Use the simulator's two slash waves for the actual offsets.
    public IReadOnlyList<WaymarkLayout> WaymarkPresets { get; } = [new("国服 · 莫古力", [
        new(WaymarkSlot.One, SlashPosition(true, 0)), new(WaymarkSlot.A, SlashPosition(true, 1)),
        new(WaymarkSlot.B, SlashPosition(true, 2)), new(WaymarkSlot.Two, SlashPosition(true, 3)),
        new(WaymarkSlot.Three, SlashPosition(false, 0)), new(WaymarkSlot.C, SlashPosition(false, 1)),
        new(WaymarkSlot.Four, SlashPosition(false, 2)), new(WaymarkSlot.D, SlashPosition(false, 3))
    ])];

    private static readonly IReadOnlyList<WaymarkLayout> ThordanWaymarks =
        [new("国服 · 莫古力", Core.Game.WaymarkPresets.Ring(13.2f))];

    // Keep the existing ring for later phases.
    private static readonly IReadOnlyList<WaymarkLayout> LaterWaymarks =
        [new("国服 · 莫古力", Core.Game.WaymarkPresets.Ring(12f))];

    public IReadOnlyList<WaymarkLayout> WaymarkPresetsFor(IPhase phase)
        => phase == Knights || phase == PureOfHeart ? WaymarkPresets : phase == Thordan ? ThordanWaymarks : LaterWaymarks;

    // The entrance barrier the existing DSR checked against the client's PlanMap (ARENA-SOURCE-AUDIT.md).
    public DutyInitData DutyInitData { get; } = new(new EntranceBarrier(2007457, 8870882, 8870880, new(100, 2.384186E-07f, 118), 0), [4, 4, 4, 4, 4, 4, 4, 4, 4], [], []);

    // UNVERIFIED: the square arenas' walls are not enforced yet; SimArenaBoundary only knows circles.
}
