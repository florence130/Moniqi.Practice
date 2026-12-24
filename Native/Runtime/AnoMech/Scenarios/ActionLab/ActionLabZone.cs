using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Map;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Training;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.ActionLab;

// Use the same unsynced round floor as training. A separate zone identity keeps
// the control registry, retries and temporary actions local to the lab.
internal sealed class ActionLabZone : IZone
{
    internal static ActionLabZone Instance { get; } = new();
    internal static readonly Phase Arena = new(Instance, "动作练习场", weather: null, bgm: 0);
    public string Name => "动作练习场";
    public uint TerritoryId => TrainingZone.Instance.TerritoryId;
    public Vector3 Origin => TrainingZone.Instance.Origin;
    public bool AppliesDutySync => false;
    public IReadOnlyList<WaymarkLayout> WaymarkPresets => TrainingZone.Instance.WaymarkPresets;
    public DutyInitData DutyInitData => TrainingZone.Instance.DutyInitData;
}

internal sealed class ActionLabDuty(Game game) : IControlDuty
{
    internal const string Id = "actionlab", Drill = "drill", Duel = "duel", Crossfire = "crossfire", Rogue = "rogue";
    internal const int Seed = 1;
    private string lastPhase = Drill;
    public bool OwnsCurrentSession => game.Zone == ActionLabZone.Instance && game.Mode == SessionMode.Local;
    public string CurrentPhaseId => game.ActiveScenario is ActionLabScenario run ? run.Mode : "";
    public DutyInfo Describe() => new()
    {
        id = Id, name = ActionLabZone.Instance.Name, available = true,
        validation = "单人 · 当前 100 级战斗职业 · 装等 735 基准配装。使用临时 PvP 技能组。",
        phases = [
            new() { id = Drill, name = "自由练招", available = true, validation = "三个固定木人，尝试连段、局内强化和新月岛技能。" },
            new() { id = Duel, name = "单人对练", available = true, validation = "先出手再开战。躲开直线和扇形，精准闪避后用职业技反击。" },
            new() { id = Crossfire, name = "双敌夹击", available = true, validation = "近战追击与远程落点交错。走位引导两名敌人站成一线。" },
            new() { id = Rogue, name = "肉鸽冒险", available = true, validation = "龙骑士、暗黑骑士、吟游诗人。七选一开局，携带技能和遗物挑战四场战斗。" }
        ]
    };

    private static string? Unavailable()
    {
        if (Natives.BattleCharas.LocalPlayer is not { Exists: true, Level: 100 } player ||
            CombatGear100.Find(player.ClassJob, player.Level) == null)
            return "请在旅馆切换到已支持的 100 级战斗职业。";
        return LabOpponent.Validate(Natives.Data);
    }

    public void Enter(Action<ControlOutcome> completed)
    {
        if (OwnsCurrentSession && game.ZoneReady) { completed(new(true, "动作练习场已就绪。")); return; }
        if (game.Zone != null) { completed(new(false, "请先返回旅馆。")); return; }
        if (Unavailable() is { } reason) { completed(new(false, reason)); return; }
        game.ZoneIn(ActionLabZone.Instance, SessionMode.Local, error => completed(new(error == null, error ?? "练习场已就绪。")));
    }

    public void Start(string phaseId, int seed, Action<ControlOutcome> completed)
    {
        if (phaseId is not (Drill or Duel or Crossfire or Rogue)) { completed(new(false, "未知的练习模式。")); return; }
        if (!OwnsCurrentSession || !game.ZoneReady) { completed(new(false, "请等待练习场载入完成。")); return; }
        if (Unavailable() is { } reason) { completed(new(false, reason)); return; }
        if (phaseId == Rogue && Natives.BattleCharas.LocalPlayer.ClassJob is not (22 or 23 or 32))
        { completed(new(false, "肉鸽冒险请在旅馆换成 100 级龙骑士、暗黑骑士或吟游诗人。")); return; }
        var scenario = new ActionLabScenario(phaseId);
        game.StartScenario(new(scenario, new LocalPartyProvider { Solo = true }, null, 0,
            seed > 0 ? seed : phaseId == Rogue ? null : Seed), error =>
        {
            if (error == null) lastPhase = phaseId;
            completed(new(error == null, error ?? "练习开始。"));
        });
    }

    public void Restart(int seed, Action<ControlOutcome> completed) => Start(lastPhase, seed, completed);
    public void Jump(string phaseId, int seed, Action<ControlOutcome> completed) => Start(phaseId, seed, completed);
}
