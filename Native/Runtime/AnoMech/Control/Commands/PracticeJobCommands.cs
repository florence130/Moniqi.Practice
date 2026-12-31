#nullable enable
using System;
using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private bool LocalJobContextReady => WorldReady() && game.Mode == SessionMode.Local &&
        game.ActiveScenario == null && PracticeJobInputIdle();

    private bool ReadyForLocalJob => !Busy && LocalJobContextReady;

    private static void CancelPracticeInput() =>
        (Natives.UserActions as Core.UserActions.UserActions)?.CancelPendingForPracticeJob();

    private string PracticeJobJson() => JsonSerializer.Serialize(practiceJob.CaptureSnapshot(), ControlJson.Options);

    private void PrepareWeapon(uint job, int level, Func<bool> eligible, Action commit, Func<string> snapshot,
        Action<ControlOutcome> callback, int timeoutSeconds = 20)
    {
        operations.Begin(callback, static () => true, operation =>
        {
            var preparation = new PracticeJobPreparationCommand(eligible, practiceJob.PollWeaponPreparation,
                () => { CancelPracticeInput(); commit(); }, practiceJob.CancelWeaponPreparation, snapshot);
            operation.OnRetire = preparation.Cancel;
            practiceJob.BeginWeaponPreparation(job, level);
            operation.Prepare = () =>
            {
                if (preparation.Tick() is not { } outcome) return false;
                operation.Respond(outcome);
                return true;
            };
        }, timeoutSeconds);
    }

    private ControlOutcome ApplyActualAttributes(bool includeParty)
    {
        if (combat?.IsDsrAttributeWorld != true || !ReadyForLocalJob)
            throw new InvalidOperationException("Select actual DSR attributes in the ready local DSR or training world.");
        CancelPracticeInput();
        practiceJob.ApplyActualDsr(combat.ActualDsrCapture, includeParty ? combat.ConfiguredAttributeParty : null);
        return Changed(PracticeJobJson());
    }

    private void SetPracticeJob(ControlCommand command, Action<ControlOutcome> callback)
    {
        var job = (uint)command.playerJob;
        var level = command.playerLevel;
        ValidatePracticeLevel(level);
        if (level == 100 && command.playerJob > 0 && command.playerJob == EquippedLevel100Job())
        {
            callback(UseEquippedJob(command.playerJob));
            return;
        }

        var actualMonk = job == 20 && level == 100;
        if (level is not (80 or 90) && !actualMonk || job != 0 && CombatJobCatalog.Find(job) == null || !ReadyForLocalJob)
            throw new InvalidOperationException("Select a reviewed practice level-80/i475 or level-90 profile, or actual current-equipment MNK100 profile in the ready local duty.");
        if (actualMonk || job == 0)
        {
            CancelPracticeInput();
            if (actualMonk) practiceJob.ApplyActualMnk100();
            else
            {
                practiceJob.Restore();
                RememberSelectedJob(null);
            }
            callback(Changed(PracticeJobJson()));
            return;
        }
        if (job == 27 && RequiresRegisteredPet() && !RegisteredCarbuncle(Natives.BattleCharas.LocalPlayer.EntityId))
            throw new InvalidOperationException("当前角色的宠物栏没有登记宝石兽。请返回旅馆，换上召唤师套装，再点击进入场地；控制台会先召唤宝石兽。");
        if (!practiceJob.CanApply(job, level, out var rejection)) throw new InvalidOperationException(rejection);

        var world = game.World;
        var zone = game.Zone;
        bool Eligible() => ReferenceEquals(game.World, world) && ReferenceEquals(game.Zone, zone) && LocalJobContextReady;
        PrepareWeapon(job, level, Eligible, () => CommitLocalJob(job, level), PracticeJobJson, callback, timeoutSeconds: 7);
    }

    private bool RequiresRegisteredPet() => game.Zone == Scenarios.Dragonsong.DragonsongZone.Instance ||
        game.Zone == Scenarios.Top.TopZone.Instance || game.Zone == Scenarios.Tea.TeaZone.Instance;

    private void RememberSelectedJob(uint? selected)
    {
        if (game.Zone == Scenarios.Top.TopZone.Instance) topJob = selected;
        if (game.Zone == Scenarios.Tea.TeaZone.Instance) teaJob = selected;
    }

    private void CommitLocalJob(uint job, int level)
    {
        var equipment = duties.Active switch
        {
            Scenarios.Top.TopControlDuty top => top.PracticeEquipment(job),
            Scenarios.Tea.TeaControlDuty tea => tea.PracticeEquipment(job),
            Scenarios.Training.TrainingControlDuty when level == 80 => CombatGear475.For(job, [job]),
            _ => null
        };
        practiceJob.CommitWeaponPreparation(equipment);
        RememberSelectedJob(job);
        Revision++;
    }

    private void ValidatePracticeLevel(int level)
    {
        if (game.Zone == Scenarios.Top.TopZone.Instance && level != 90)
            throw new InvalidOperationException("绝欧只支持 90 级装等 635 练习配装。");
        if (game.Zone == Scenarios.Tea.TeaZone.Instance && level != 80)
            throw new InvalidOperationException("绝亚只支持 80 级装等 475 练习配装。");
        if (game.Zone != Scenarios.Tea.TeaZone.Instance && level == 80 && duties.Active is not Scenarios.Training.TrainingControlDuty)
            throw new InvalidOperationException("当前场地不支持 80 级练习配装。");
    }

    private ControlOutcome UseEquippedJob(int job)
    {
        if (!ReadyForLocalJob)
            throw new InvalidOperationException("请在场地准备就绪、技能队列空闲时选择 100 级职业。");
        if (practiceJob.Active)
        {
            CancelPracticeInput();
            practiceJob.Restore();
        }
        if (practiceJob.EffectiveLevel != 100 || practiceJob.EffectiveJob != job)
            throw new InvalidOperationException("当前装备职业与所选职业不一致。");
        return Changed("已选用当前装备职业的 100 级副本配置。");
    }
}
