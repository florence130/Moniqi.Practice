#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private bool? previousDragonsongRealDamage;

    private void ConfigureDragonsongPreparation(RunScenarioParams parameters, bool local)
    {
        var first = parameters.Scenario is DragonsongRun run ? run.Opening : parameters.Scenario;
        var opening = first as DragonsongP1KnightsScenario;
        var checkpoint = first as DragonsongP2StrengthOfTheWardScenario;
        var precast = local && PlayerAiEnabled && parameters.SelectedAi != null && Plugin.Config.DragonsongRealDamage &&
            game.Zone == DragonsongZone.Instance && ConfirmedPracticeProfile is { Level: 90 };
        if (parameters.Scenario is DragonsongRun duty) duty.ConfigureOpeningPrecasts(precast);
        if (checkpoint != null)
        {
            checkpoint.UsePrecast = precast;
            checkpoint.PrepareFreshParty = null;
        }
        opening?.ConfigurePreparation(null);
        if (!precast || opening == null && checkpoint == null) return;
        var playerJob = Natives.BattleCharas.LocalPlayer.ClassJob;
        var roster = parameters.Party.Roster(playerJob);
        if (roster.Count != 8 || roster.Any(slot => slot is not (PlayerSlot or BotSlot))) return;
        var scholars = roster.Count(slot => slot is PlayerSlot ? playerJob == 28 : slot is BotSlot bot && bot.Preset.ClassJob == 28);
        var sages = roster.Count(slot => slot is PlayerSlot ? playerJob == 40 : slot is BotSlot bot && bot.Preset.ClassJob == 40);
        if (scholars != 1 && (scholars != 0 || sages != 1)) return;
        var expectedRun = game.LastRun;
        var expectedWorld = game.World;
        var reportAt = expectedWorld.Events.Elapsed + 8f;
        bool Ready(SimWorld world)
        {
            if (!ReferenceEquals(world, expectedWorld) || !ReferenceEquals(game.LastRun, expectedRun) ||
                expectedRun is not { Ended: false, Paused: false } || !PlayerAiEnabled ||
                !Plugin.Config.DragonsongRealDamage || ConfirmedPracticeProfile is not { Level: 90 })
                throw new InvalidOperationException("The selected Dragonsong preparation owner changed before pull.");
            if (P1PreparationEffectsReady(world)) return true;
            if (world.Events.Elapsed >= reportAt)
            {
                reportAt = world.Events.Elapsed + 8f;
                var fight = AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(world);
                Core.DiagnosticLog.Warn($"[DragonsongPreparation] phase={fight?.Phase} owner={ReferenceEquals(owner, expectedRun)} transport={transport?.Ready} direct={directHitsEnabled} actions={fight?.SourceOwnsActions} support={fight?.SourceOwnsP1Support} player={DragonsongPlayerReady} job={playerJob} models={liveJobModels.Count} inputs={p1PreparationAttempts.Values.Sum(list => list.Count)} failure={playerModelFailure ?? playerGaugeFailure ?? playerRecastFailure ?? playerModel?.Failure}");
            }
            return false;
        }
        opening?.ConfigurePreparation(Ready, prepareFormation: true, precast: true);
        if (checkpoint != null) checkpoint.PrepareFreshParty = Ready;
    }

    internal void PrepareDragonsongRun()
    {
        if (!Plugin.Framework.IsInFrameworkUpdateThread || game.Mode != SessionMode.Local ||
            game.Zone != DragonsongZone.Instance || ZoneControl.Current?.IsContained != true ||
            ConfirmedPracticeProfile is not { Level: 90 })
            throw new InvalidOperationException("Dragonsong requires a confirmed owned level90 player profile before starting. Restore a changed or level100 profile first.");

        previousDragonsongRealDamage ??= Plugin.Config.DragonsongRealDamage;
        Plugin.Config.DragonsongRealDamage = true;
        nextRunDirectHits = (game.World, true);
    }

    internal bool DragonsongPlayerReady => OwnsJobState && playerModel is { Faulted: false } &&
        playerModelFailure == null && playerGaugeFailure == null && playerRecastFailure == null && directHitsEnabled;

    private void RestoreDragonsongCombatSetting()
    {
        if (previousDragonsongRealDamage is not { } previous) return;
        Plugin.Config.DragonsongRealDamage = previous;
        previousDragonsongRealDamage = null;
    }
}
