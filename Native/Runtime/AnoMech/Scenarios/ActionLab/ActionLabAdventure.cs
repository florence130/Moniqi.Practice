using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.ActionLab;

internal sealed partial class ActionLabScenario
{
    internal LabAdventure? Adventure { get; private set; }

    internal bool ChooseOpening(LabBlessing blessing)
    {
        if (State != LabState.Choosing || !Live || Plugin.Game.Paused || Adventure == null || !Adventure.Choose(blessing))
            return false;
        Book.OpeningAction = Adventure.Opening!.Action;
        BeginRound();
        return Ready;
    }

    internal bool ChooseReward(LabChoice choice, LabRelic? relic = null)
    {
        if (State != LabState.Reward || !Live || Plugin.Game.Paused || Adventure == null || !Adventure.Decide(choice, relic))
            return false;
        if (choice == LabChoice.Continue) SpawnRound();
        return true;
    }

    private void SpawnRound()
    {
        State = LabState.Loading;
        loadingSince = Now;
        placed = false;
        Duration = 0;
        world.SetDamageContext($"{Name} · 第 {Adventure!.Round} 场");
        battle = world.Events.CreateScope();
        battle.Run(() =>
        {
            foreach (var spawn in Adventure.Upcoming.Enemies)
                Spawn(spawn.Enemy, spawn.X, spawn.Z, spawn.Health, spawn.First);
        });
    }

    private void BeginRound()
    {
        var run = Adventure!;
        State = LabState.Ready;
        if (run.Opening!.Blessing == LabBlessing.Veteran) effects.ReadyJob(Now);
        foreach (var relic in run.Owned)
            if (!effects.GrantRelic(relic.Status, relic.Duration, combat!, Now))
            {
                Finish(LabState.Failed, $"无法应用「{relic.Name}」，请重试。");
                return;
            }
        Say($"第 {run.Round} 场 · {run.Opening.Name}");
    }

    private void Victory()
    {
        if (Adventure == null || !Adventure.Victory())
        {
            Finish(LabState.Won, Adventure == null ? "已击败所有对手。" : "四场全胜，冒险完成。");
            return;
        }

        State = LabState.Reward;
        hotbar = null;
        var player = world.Party.Player!;
        StopCast(player);
        if (player.IsForcedMoving) player.TeleportTo(player.Placement());
        Kit.BetweenBattles();
        battle?.Dispose();
        battle = null;
        foreach (var opponent in opponents) opponent.Stop();
        effects.BetweenBattles();
        combat!.ClearBarriers();
        foreach (var enemy in enemies)
            if (enemy.IsActive) enemy.RetirePacketSafely();
        opponents.Clear();
        enemies.Clear();
        walkDirection = default;
        Step = null;
        returnPoint = null;
        SelectedTarget = 0;
    }
}
