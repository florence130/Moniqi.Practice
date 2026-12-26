namespace AnoMech.Core.Native.Interfaces;

public interface IInstanceContentDirector
{
    // The server's DirectorUpdate packet. False while there is no director yet; the caller retries.
    bool ProcessDirectorUpdate(uint category, uint arg1 = 0, uint arg2 = 0, uint arg3 = 0, uint arg4 = 0, uint arg5 = 0, uint arg6 = 0);

    void SetDirectorData(byte sequence, byte unknown, byte[] unionData);

    // The server's NpcYell packet: `entityId` speaks NpcYell row `npcYellId`. False when it can't be
    // queued (no sim, queue full).
    bool ProcessNpcYell(uint entityId, uint npcYellId, uint nameId = 0);

    // NpcYell row `npcYellId` in `entityId`'s own yell balloon, also printed to the log as the NPC's line:
    // what the client does with a yell it resolves, for speakers its queue can't (allies spawned here).
    // False when there is no such character or row.
    bool OpenYellBalloon(uint entityId, uint npcYellId);

    // A speech box (the client's BattleTalk window): InstanceContentTextData row `textRow`, spoken by
    // BNpcName `nameRow` (ENpcResident when `residentName`), shown `duration` seconds in `style`.
    // False when it can't be shown (no sim, no row).
    bool ShowBattleTalk(uint textRow, uint nameRow, bool residentName, float duration, byte style);

    void Commence();
}

// Optional capture at the presentation boundary. Neither callback settles a hit.
internal interface IEncounterPresentationRecorder
{
    void RecordVoice(uint speaker, uint row);
    void LinkedTimelines(uint requiredModel, float start, float latestStart, System.Action submit, bool requireAllModels);
}
