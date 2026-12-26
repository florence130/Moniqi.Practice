#nullable enable
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Game.Party;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private CombatAttributeObservation? attributeCapture;
    private string attributeCaptureReason="Not captured.";
    public object AttributeSnapshot => new {Capture=attributeCapture,Reason=attributeCaptureReason};
    internal PracticeEquipmentAlternative? EntryPreset { get; private set; }
    private void CaptureAttributeProfile()
    {
        var reader = new CombatAttributeReader();
        if (reader.TryRead(out attributeCapture, out attributeCaptureReason)) return;
        EntryPreset = reader.Alternative;
        if (EntryPreset != null)
            Core.DiagnosticLog.Warn($"[PracticeEquipment] Job {EntryPreset.Job} can use the i605 preset. {attributeCaptureReason}");
    }
    internal ControlOutcome CapturedProfileOutcome => attributeCapture!=null
        ? new(true,"Current equipment attributes captured and checked against the native panel; the90/i605 preview is not an active combat profile.")
        : mnk100Capture!=null ? new(true,"Current MNK100 attributes captured; explicit profile selection is still required.")
        : profile?.Profiles.CurrentCoverage==true ? new(true,"Current healer reference profile captured; full-duty calibration remains separate.")
        : new(false,"No supported current profile was captured. "+attributeCaptureReason+" "+reason);
    internal ControlOutcome RefreshProfile()
    {
        CaptureBeforeEntry();
        return CapturedProfileOutcome;
    }
    internal CombatAttributeObservation ActualDsrCapture => attributeCapture??throw new System.InvalidOperationException(attributeCaptureReason);
    internal bool HasActualDsrCapture => attributeCapture is { Dsr90.Food: null, Dsr90.Medicine: null,
        Dsr90.FoodBonuses.Count: 0, Dsr90.MedicineBonuses.Count: 0, EquipmentIdentity.Length: 64 };
    internal bool IsDsrAttributeWorld => game.Zone==AnoMech.Scenarios.Dsr.DsrZone.Instance||game.Zone==AnoMech.Scenarios.Dragonsong.DragonsongZone.Instance||game.Zone==AnoMech.Scenarios.Training.TrainingZone.Instance;
    private bool ActualDsrRun => IsDsrAttributeWorld&&PracticeJobOverride.Current?.OwnsActualDsr==true&&game.ActiveScenario!=null;
    public static byte NumericalTrainingLevel => PracticeJobOverride.Current?.ConfirmedProfile?.Level switch
    {
        80 => 80, 90 => 90, _ => 100
    };

    private bool SelectedTrainingRun => (game.Mode == Core.Game.SessionMode.Local || SharedRoomModel) &&
        game.Zone == Scenarios.Training.TrainingZone.Instance && game.CombatSession?.Scenario is Scenarios.Training.TrainingScenario { UsesSelectedProfile: true };

    internal bool TrainingPlayerReady => game.ActiveScenario is Scenarios.Training.TrainingScenario &&
        (game.PartyCombat is { } party ? party.OwnsPlayerJobState
            : SelectedTrainingRun && DragonsongPlayerReady);

    internal IReadOnlyList<uint> ConfiguredAttributeParty()
    {
        if(!IsDsrAttributeWorld||game.Mode!=AnoMech.Core.Game.SessionMode.Local)
            throw new InvalidOperationException("Configured attributes require their local practice world.");
        var job=ActualDsrCapture.Dsr90.JobId;
        var provider=game.Zone==AnoMech.Scenarios.Training.TrainingZone.Instance
            ? (IPartyProvider)new LocalPartyProvider{Solo=true}:NpcControlService.For(game).CreateLocalParty(selectedDsr90: true);
        var roster=provider.Roster(job);
        if(roster.Count(s=>s is PlayerSlot)!=1)throw new InvalidOperationException("Configured party must retain exactly one player seat.");
        return roster.Where(s=>s!=null).Select(s=>s switch{
            PlayerSlot=>job, BotSlot bot=>(uint)bot.Preset.ClassJob,
            _=>throw new InvalidOperationException("Configured attributes cannot adopt a remote party member.")}).ToArray();
    }
}
