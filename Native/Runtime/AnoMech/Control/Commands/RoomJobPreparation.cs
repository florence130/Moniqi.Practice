#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private bool PreparingRoomJob() => game.Mode is SessionMode.Host or SessionMode.Peer &&
        Plugin.Multiplayer.IsRunning && Plugin.Multiplayer.TryResolveScenario() is { } room &&
        room is RoomDragonsongRun or IRoomCombatScenario && game.Zone == room.Phase.Zone;

    private void PrepareRoomJob(byte job, Action<string?> ready)
    {
        if (!PreparingRoomJob()) { ready("当前场地与房间选择不一致，无法切换职业。"); return; }
        var room = Plugin.Multiplayer;
        var session = room.Session;
        var pull = session.PullId;
        var scenario = room.TryResolveScenario();
        bool Current() => ReferenceEquals(room.Session, session) && session.PullId == pull &&
            ReferenceEquals(room.TryResolveScenario(), scenario) && PreparingRoomJob();
        // Returning to setup can leave the previous action's animation lock
        // for a few frames. Do not change jobs or abandon the room in that gap.
        waitingRoomJob = null;
        if (!PracticeJobInputIdle())
        {
            var until = Environment.TickCount64 + 5000;
            waitingRoomJob = () =>
            {
                var completed = false;
                void Finish(string? error)
                {
                    if (completed) return;
                    completed = true;
                    ready(error);
                }
                try
                {
                    if (!Current()) { waitingRoomJob = null; return; }
                    var idle = PracticeJobInputIdle();
                    if (!idle && Environment.TickCount64 < until) return;
                    waitingRoomJob = null;
                    if (!idle) { Finish("职业切换仍在等待施法、选点或技能队列结束，请取消后重新准备。"); return; }
                    PrepareRoomJob(job, Finish);
                }
                catch (Exception error)
                {
                    waitingRoomJob = null;
                    Core.DiagnosticLog.Warn($"[Practice] Room job preparation failed. {error}");
                    Finish(error.Message);
                }
            };
            return;
        }
        if (job == 0)
        {
            try
            {
                Natives.UserActions.CancelPendingForPracticeJob();
                practiceJob.Restore();
            }
            catch (Exception error) { ready(error.Message); return; }
            ready(null);
            return;
        }
        if (job == 27 && !RegisteredCarbuncle(Natives.BattleCharas.LocalPlayer.EntityId))
        { ready("召唤师需要先在旅馆登记宝石兽。"); return; }
        var level = (scenario as IRoomCombatScenario)?.RequiredLevel ?? 90;
        CombatEquipment90? equipment = null;
        if (scenario is IRoomScaledEncounter synced)
        {
            var slots = new LobbyPartyProvider(room, !room.IsHost).Roster(job);
            equipment = synced.Equipment(job, LobbyPartyProvider.Jobs(slots, job));
        }
        if (practiceJob.ConfirmedProfile is { } current && current.JobId == job && current.Level == level &&
            (equipment == null ? practiceJob.ConfirmedEquipment == null :
                practiceJob.ConfirmedEquipment is { } old && old.Sync == equipment.Sync &&
                old.ConfiguredPartyJobs?.SequenceEqual(equipment.ConfiguredPartyJobs!) == true)) { ready(null); return; }
        try
        {
            PrepareWeapon(job, level, () => Current() && PracticeJobInputIdle(), () =>
            {
                practiceJob.CommitWeaponPreparation(equipment);
                if (practiceJob.ConfirmedProfile?.JobId != job)
                    throw new InvalidOperationException("房间职业未能确认。");
            }, () => "房间职业已就绪。", outcome => ready(outcome.Succeeded ? null : outcome.Message));
        }
        catch (Exception error)
        {
            ready(error.Message);
        }
    }
}
