using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

// The director exists while a zone is loaded.
internal sealed class FakeInstanceContentDirector(FakeZoneControl zone, SimTimeline timeline) : IInstanceContentDirector
{
    public bool ProcessDirectorUpdate(uint category, uint arg1 = 0, uint arg2 = 0, uint arg3 = 0, uint arg4 = 0, uint arg5 = 0, uint arg6 = 0)
    {
        if (zone.IsActive)
            timeline.Add("director", id: $"0x{category:X}", detail: $"values={SimTimeline.Params(arg1, arg2, arg3, arg4, arg5, arg6)}",
                p: SimTimeline.Params(category, arg1, arg2, arg3, arg4, arg5, arg6));
        return zone.IsActive;
    }

    public void SetDirectorData(byte sequence, byte unknown, byte[] unionData)
        => timeline.Add("director_data", id: sequence.ToString(), detail: $"unknown={unknown} data={Convert.ToHexString(unionData)}");

    public bool ProcessNpcYell(uint entityId, uint npcYellId, uint nameId = 0)
    {
        if (zone.IsActive) timeline.Add("yell", id: npcYellId.ToString(), detail: $"entity=0x{entityId:X} name={nameId}", p: SimTimeline.Params(entityId, npcYellId, nameId));
        return zone.IsActive;
    }

    public bool OpenYellBalloon(uint entityId, uint npcYellId)
    {
        if (zone.IsActive) timeline.Add("yell_balloon", id: npcYellId.ToString(), detail: $"entity=0x{entityId:X}", p: SimTimeline.Params(entityId, npcYellId));
        return zone.IsActive;
    }

    public bool ShowBattleTalk(uint textRow, uint nameRow, bool residentName, float duration, byte style)
    {
        if (zone.IsActive) timeline.Add("battletalk", id: textRow.ToString(), detail: $"name={nameRow} resident={residentName} duration={duration} style={style}");
        return zone.IsActive;
    }

    public void Commence() => timeline.Add("commence");
}
