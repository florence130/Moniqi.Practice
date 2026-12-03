using AnoMech.Core.Native.Implementations.Pointers;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.Network;
using FFXIVClientStructs.FFXIV.Client.System.String;
using Lumina.Excel.Sheets;
using System;

namespace AnoMech.Core.Native.Implementations.Interop;

internal static unsafe class InstanceContentDirectorHelper
{
    // Returns false when the zone/director isn't ready yet (async load still in
    // flight) so MapController can retry instead of silently losing the call.
    public static bool ProcessDirectorUpdate(uint category, uint arg1 = 0, uint arg2 = 0, uint arg3 = 0, uint arg4 = 0, uint arg5 = 0, uint arg6 = 0)
    {
        // Outside a sim this resolves the director of whatever instance the player is really
        // in -- a live duty -- and drives its state machine. Nothing here may run there.
        if (Plugin.Game?.World.Map.IsInInstance != true)
        {
            Plugin.Log.Debug("[EventFrameworkHelper.ProcessDirectorUpdate] no sim in progress -- ignoring.");
            return false;
        }

        var eventFramework = EventFramework.Instance();

        if (eventFramework == null)
        {
            Plugin.Log.Debug("[EventFrameworkHelper.Commence] EventFramework.Instance() was null");
            return false;
        }

        var director = eventFramework->GetInstanceContentDirector();

        if (director == null)
        {
            Plugin.Log.Debug("[EventFrameworkHelper.Commence] eventFramework->GetInstanceContentDirector() was null");
            return false;
        }

        var localPlayer = Plugin.ObjectTable.LocalPlayer;
        if (localPlayer == null) return false;

        PacketDispatcher.HandleActorControlPacket(localPlayer.EntityId, DirectorUpdateCategory, director->GetEventId(),
            category, arg1, arg2, arg3, arg4, arg5, arg6, NoTarget, false);
        return true;
    }

    // The server's NpcYell packet, queued where its handler puts it: the next pending slot of the
    // client's yell queue. The client then expands it from the NpcYell row (text, balloon, log line,
    // BattleTalk, voice) as for a real one. False outside a sim or with the queue full.
    // UNVERIFIED in game: that a slot written here alone (Unk24 clear) shows as the packet's does.
    public static bool ProcessNpcYell(uint entityId, uint npcYellId, uint nameId)
    {
        if (Plugin.Game?.World.Map.IsInInstance != true)
        {
            DiagnosticLog.Warn($"[InstanceContentDirector] NpcYell {npcYellId} dropped: not in the instance.");
            return false;
        }
        var yells = FFXIVClientStructs.FFXIV.Client.Game.UI.NpcYell.Instance();
        if (yells == null) return false;
        // A slot whose speaker the client can't resolve is never handled and blocks the ones behind it
        // (the count only ever grew in game). Whatever is still pending from an earlier call is stale, so
        // each yell starts a fresh queue.
        var pending = yells->UnhandledYellCount;
        var slots = yells->YellSlots;
        if (pending > 0)
        {
            DiagnosticLog.Info($"[InstanceContentDirector] NpcYell row {npcYellId}: {pending} earlier yells never handled; cleared.");
            yells->UnhandledYellCount = 0;
            pending = 0;
        }
        ref var slot = ref slots[pending];
        slot = default;
        slot.ObjectId = entityId;
        slot.NpcYellRowId = npcYellId;
        slot.NameId = nameId;
        yells->UnhandledYellCount = (byte)(pending + 1);
        return true;
    }

    // The row's text in the speaker's own NpcYell balloon (Character.YellBalloon), for the time and
    // fade the row gives, printed to the log under the speaker's name: retail's presentation of an ally's
    // yell (video 2, P6 195-205: Alphinaud's lines are balloons over him plus log lines, no BattleTalk).
    // The yell queue never handles speakers spawned here, so the balloon is opened directly.
    // UNVERIFIED in game.
    public static bool OpenYellBalloon(uint entityId, uint npcYellId)
    {
        if (Plugin.Game?.World.Map.IsInInstance != true) return false;
        if (!Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.NpcYell>().TryGetRow(npcYellId, out var yell)) return false;
        if (Plugin.ObjectTable.SearchByEntityId(entityId) is not { Address: not 0 } speaker) return false;
        var character = (FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)speaker.Address;
        var seconds = yell.BalloonTime > 0f ? yell.BalloonTime : 5f;
        character->YellBalloon.OpenBalloon(yell.Text.ExtractText(), seconds, softOpen: yell.IsBalloonSlow, openDelay: 0f,
            printToLog: true, reducedCloseChecks: false, ignoreRangeCheck: true, parentBone: 0);
        return true;
    }

    // A speech box whose text is an NpcYell row (textRow = NpcYellTextBase + row), for speakers the
    // yell queue can't resolve (friendly NPCs that were just spawned).
    public const uint NpcYellTextBase = 1u << 30;

    // The texts come from the client's own sheets, so they read as the client's language does.
    public static bool ShowBattleTalk(uint textRow, uint nameRow, bool residentName, float duration, byte style)
    {
        if (Plugin.Game?.World.Map.IsInInstance != true) return false;
        string line;
        if (textRow >= NpcYellTextBase)
        {
            if (!Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.NpcYell>().TryGetRow(textRow - NpcYellTextBase, out var yell)) return false;
            line = yell.Text.ExtractText();
        }
        else
        {
            if (!Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.InstanceContentTextData>().TryGetRow(textRow, out var text)) return false;
            line = text.Text.ExtractText();
        }
        var name = residentName
            ? Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.ENpcResident>().TryGetRow(nameRow, out var resident) ? resident.Singular.ExtractText() : ""
            : Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.BNpcName>().TryGetRow(nameRow, out var bnpc) ? bnpc.Singular.ExtractText() : "";
        var ui = FFXIVClientStructs.FFXIV.Client.UI.UIModule.Instance();
        if (ui == null) return false;
        ui->ShowBattleTalk(name, line, duration, style);
        return true;
    }

    // ActorControlSelf: p1 director id, p2 variable, p3..p8 its values.
    private const uint DirectorUpdateCategory = 0x6D;
    private const uint NoTarget = 0xE0000000;

    // 0 when no director is loaded.
    public static uint DirectorEventId()
    {
        var eventFramework = EventFramework.Instance();
        var director = eventFramework == null ? null : eventFramework->GetInstanceContentDirector();
        return director == null ? 0 : director->GetEventId();
    }

    public static void SetDirectorData(byte sequence, byte unknown, ReadOnlySpan<byte> unionData)
    {
        var eventFramework = EventFramework.Instance();
        var director = eventFramework == null ? null : eventFramework->GetInstanceContentDirector();

        if (director == null)
        {
            Plugin.Log.Debug("[EventFrameworkHelper.SetDirectorData] no InstanceContentDirector");
            return;
        }

        const int length = PacketDispatcherPointers.DirectorVarsDataLength;
        var data = stackalloc byte[length];
        var span = new Span<byte>(data, length);
        span.Clear();
        unionData[..Math.Min(unionData.Length, length)].CopyTo(span);

        PacketDispatcherPointers.HandleDirectorVarsPacket(director->GetEventId(), sequence, unknown, data, length);
    }

    public static void SetDutyData(ContentFinderCondition contentFinderCondition)
    {
        var eventFramework = EventFramework.Instance();

        if (eventFramework == null)
        {
            Plugin.Log.Debug("[EventFrameworkHelper.SetDutyData] EventFramework.Instance() was null");
            return;
        }

        var director = eventFramework->GetInstanceContentDirector();

        if (director == null)
        {
            Plugin.Log.Debug("[EventFrameworkHelper.SetDutyData] eventFramework->GetInstanceContentDirector() was null");
            return;
        }

        var uiState = UIState.Instance();

        if (uiState == null)
        {
            Plugin.Log.Debug("[EventFrameworkHelper.SetDutyData] UIState.Instance() was null");
            return;
        }

        var contentTypeRef = contentFinderCondition.ContentType;

        if (contentTypeRef.IsValid)
        {
            director->ContentTypeRowId = (byte)contentFinderCondition.ContentType.RowId;
            director->IconId = contentTypeRef.Value.IconDutyFinder;
        }
        else
        {
            Plugin.Log.Debug("[EventFrameworkHelper.SetDutyData] contentFinderCondition.ContentType was not valid, skipping director->ContentTypeRowId and director->IconId.");
        }

        using var str = new Utf8String(contentFinderCondition.Name);

        director->Title.SetString(str);
        uiState->DirectorTodo.Title.SetString(str);
        uiState->DirectorTodo.IsShown = true;
    }

    // Fire the three DirectorUpdate events the server sends at instance Commence
    // Note: these IDs/params are TOP-specific — other content fires different values
    // (e.g. T=1045 uses 40000007 / 40000001-E10 / 80000004-E0F). Future work to parameterize.
    public static void Commence()
    {
        ProcessDirectorUpdate(0x4000000C);
        ProcessDirectorUpdate(0x40000001, 0x1C20);
        ProcessDirectorUpdate(0x80000004, 0x1C1F);
    }
}
