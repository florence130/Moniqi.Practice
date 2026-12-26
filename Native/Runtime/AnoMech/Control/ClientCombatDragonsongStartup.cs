#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private bool? previousDragonsongRealDamage;

    internal static bool RoomOpeningHealer(System.Collections.Generic.IReadOnlyList<PartySlot?> roster, byte playerJob, bool playerAi)
    {
        if (roster.Count != 8 || roster.Any(slot => slot == null)) return false;
        // A BotSlot here means automatic preparation, including a healer running on another client.
        int Job(PartySlot? slot) => slot switch { BotSlot bot => bot.Preset.ClassJob, PuppetSlot peer => peer.Preset.ClassJob, PlayerSlot => playerJob, _ => 0 };
        var shieldJob = roster.Any(slot => Job(slot) == 28) ? 28 : 40;
        return roster.Count(slot => Job(slot) == shieldJob) == 1 &&
            roster.Any(slot => Job(slot) == shieldJob && (slot is BotSlot || slot is PlayerSlot && playerAi));
    }

    // Return the opening that can wait for party preparation, if any.
    internal static IScenario? ConfigureDragonsongEntry(SimWorld world, IScenario scenario, bool local, bool precast)
    {
        var duty = scenario as DragonsongRun;
        duty?.ConfigureOpeningPrecasts(precast);
        var first = duty?.Opening ?? scenario;
        if (first is DragonsongP1KnightsScenario knights) knights.ConfigurePreparation(null);
        else if (first is DragonsongP2StrengthOfTheWardScenario checkpoint)
        {
            if (duty == null) checkpoint.UsePrecast = precast;
            checkpoint.PrepareFreshParty = null;
        }
        else return null;

        // The solo timer must protect damage immediately, even while a shield is missing.
        // Keep the duty's precast policy for later transitions and post-pull actions.
        return local && duty != null && scenario.IncludesPullCountdown && PullCountdown.PlayerInitiated(world)
            ? null : first;
    }

    private void ConfigureDragonsongPreparation(RunScenarioParams parameters, bool local)
    {
        var precast = local && PlayerAiEnabled && parameters.SelectedAi != null && Plugin.Config.DragonsongRealDamage &&
            game.Zone == DragonsongZone.Instance && ConfirmedPracticeProfile is { Level: 90 };
        var first = ConfigureDragonsongEntry(game.World, parameters.Scenario, local, precast);
        if (first == null) return;
        var opening = first as DragonsongP1KnightsScenario;
        var checkpoint = first as DragonsongP2StrengthOfTheWardScenario;
        var roomOpening = RoomCombatHost && opening != null && parameters.SelectedAi != null &&
            game.Zone == DragonsongZone.Instance && ConfirmedPracticeProfile is { Level: 90 };
        if (!roomOpening && !precast) return;
        var playerJob = Natives.BattleCharas.LocalPlayer.ClassJob;
        var originalRoster = parameters.Party.Roster(playerJob);
        var roster = originalRoster;
        // The seat keeps the same actor when its owner changes control during preparation.
        PartySlot?[] RoomRoster() => originalRoster.Select((slot, index) => slot is BotSlot bot &&
            Plugin.Multiplayer?.IsManualRoomRole((PartyRole)index) == true ? new PuppetSlot(bot.Preset) : slot).ToArray();
        if (roomOpening)
        {
            roster = RoomRoster();
            if (!RoomOpeningHealer(roster, playerJob, PlayerAiEnabled)) return;
        }
        else if (roster.Count != 8 || roster.Any(slot => slot is not (PlayerSlot or BotSlot))) return;
        var scholars = roster.Count(slot => slot is PlayerSlot ? playerJob == 28 : slot is BotSlot bot && bot.Preset.ClassJob == 28);
        var sages = roster.Count(slot => slot is PlayerSlot ? playerJob == 40 : slot is BotSlot bot && bot.Preset.ClassJob == 40);
        if (scholars != 1 && (scholars != 0 || sages != 1)) return;
        var expectedRun = game.LastRun;
        var expectedWorld = game.World;
        var reportAt = expectedWorld.Events.Elapsed + 8f;
        bool Ready(SimWorld world)
        {
            if (!ReferenceEquals(world, expectedWorld) || !ReferenceEquals(game.LastRun, expectedRun) ||
                expectedRun is not { Ended: false, Paused: false } ||
                (roomOpening ? !RoomCombatHost : !PlayerAiEnabled || !Plugin.Config.DragonsongRealDamage) ||
                ConfirmedPracticeProfile is not { Level: 90 })
                throw new InvalidOperationException("The selected Dragonsong preparation owner changed before pull.");
            // The unique shield healer may have released AI before the opener completed.
            if (roomOpening && !RoomOpeningHealer(RoomRoster(), playerJob, PlayerAiEnabled)) return true;
            if (P1PreparationEffectsReady(world)) return true;
            if (world.Events.Elapsed >= reportAt)
            {
                reportAt = world.Events.Elapsed + 8f;
                var fight = AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(world);
                Core.DiagnosticLog.Warn($"[DragonsongPreparation] phase={fight?.Phase} owner={ReferenceEquals(owner, expectedRun)} transport={transport?.Ready} direct={directHitsEnabled} actions={fight?.SourceOwnsActions} support={fight?.SourceOwnsP1Support} player={DragonsongPlayerReady} job={playerJob} models={liveJobModels.Count} inputs={p1PreparationAttempts.Values.Sum(list => list.Count)} failure={playerModelFailure ?? playerGaugeFailure ?? playerRecastFailure ?? playerModel?.Failure}");
            }
            return false;
        }
        // The room already has a shared pull time. Never wait for a manual caster to lead it.
        opening?.ConfigurePreparation(Ready, prepareFormation: true, precast: precast,
            mixedRoom: roomOpening && (!PlayerAiEnabled || roster.Any(slot => slot is PuppetSlot)));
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
        if (game.Opening?.Session != owner || owner == null || !directHitsEnabled)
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
