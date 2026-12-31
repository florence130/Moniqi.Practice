using Moniqi.Control.Protocol;
using Moniqi.Desktop;
using NUnit.Framework;

namespace AnoMech.Tests;

[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class AiSettingsEditorTests
{
    private readonly AiSettingsEditor editor = new();
    private static RuntimeSnapshot Session(bool? host = null) => new()
    {
        runtimeId = "first",
        dutyId = "top",
        capabilities = [ControlContract.AiSettingsFeature, ControlContract.PartyAssistsFeature, ControlContract.GlobalReductionFeature],
        room = host.HasValue ? new RoomSnapshot { host = host.Value, state = "lobby" } : null!,
        aiBonuses = AiSettingsEditor.Defaults
    };

    [Test]
    public void SliderDescribesTheConnectedPluginAndRefreshesWhenItsScopeChanges()
    {
        var session = Session();
        editor.Observe(session, _ => true);
        Assert.That(editor.ReductionLabel, Is.EqualTo("全局减伤"));
        var draft = session.aiBonuses.Copy();
        draft.tankReductionPercent = 20;
        session.capabilities = [ControlContract.AiSettingsFeature, ControlContract.PartyAssistsFeature];
        Assert.That(editor.Command(draft, session, _ => true), Is.Null);
        Assert.That(editor.Observe(session, _ => true), Is.EqualTo((true, false)));
        Assert.That(editor.ReductionLabel, Is.EqualTo("AI 坦克减伤"));
        Assert.That(editor.Command(draft, session, _ => true)!.aiBonuses.tankReductionPercent, Is.EqualTo(20));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void HostAndSoloPreserveExplicitZero(bool inRoom)
    {
        var session = Session(inRoom ? true : null);
        editor.Observe(session, _ => true);
        var draft = session.aiBonuses.Copy();
        Assert.That(draft.tankReductionPercent, Is.EqualTo(10));
        Assert.That(editor.CanReset(draft), Is.False);
        draft.tankReductionPercent = 0;
        Assert.That(editor.CanReset(draft), Is.True);
        var command = editor.Command(draft, session, _ => true)!;
        Assert.That(command.action, Is.EqualTo("setAiBonuses"));
        Assert.That(command.aiBonuses.tankReductionPercent, Is.Zero);
        Assert.That(session.aiBonuses.tankReductionPercent, Is.EqualTo(10));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OlderClientsNeverWriteAnUnavailableSlider(bool advertised)
    {
        var session = Session();
        if (advertised) session.aiBonuses.tankReductionPercent = null;
        else session.capabilities = [];
        editor.Observe(session, _ => true);
        var draft = session.aiBonuses.Copy();
        draft.tankReductionPercent = 0;
        Assert.That(editor.HasTankSlider, Is.False);
        Assert.That(editor.CanSave(draft), Is.False);
        draft.damagePercent++;
        Assert.That(editor.Command(draft, session, _ => true)!.aiBonuses.tankReductionPercent, Is.Null);
    }

    [Test]
    public void HostChangesLeaveGuestPresentationAloneAndGuestCannotEditCombat()
    {
        var session = Session(false);
        editor.Observe(session, _ => true);
        var draft = session.aiBonuses.Copy();
        draft.healingPercent = 80;
        Assert.That(editor.CanSave(draft), Is.False);
        draft.muteVoices = true;
        session.aiBonuses.damagePercent = 45;
        Assert.That(editor.Observe(session, _ => true), Is.EqualTo((true, false)));
        session.aiBonuses.healingPercent = 35;
        var command = editor.Command(draft, session, _ => true)!;
        Assert.That(command.action, Is.EqualTo("setAiPresentation"));
        Assert.That(command.aiBonuses.healingPercent, Is.EqualTo(35));
        Assert.That(command.aiBonuses.tankReductionPercent, Is.Null);
        Assert.That(command.aiBonuses.muteVoices, Is.True);
        Assert.That(editor.CanEditTank, Is.False);
    }

    [Test]
    public void ModelLookupPreservesTheSavedIdAndRejectsEmptyQueries()
    {
        var session = Session();
        session.aiBonuses.model = 1000140;
        editor.Observe(session, _ => true);
        var draft = session.aiBonuses.Copy();
        draft.model = AiBonusSettings.NpcLookup;
        draft.npc = "1000140";
        Assert.That(editor.CanSave(draft), Is.False);
        draft.npc = "";
        Assert.That(editor.CanSave(draft), Is.False);
        draft.npc = "1000141";
        Assert.That(editor.CanSave(draft), Is.True);
        session.aiBonuses.muteVoices = true;
        Assert.That(editor.Observe(session, _ => true), Is.EqualTo((false, true)));
    }

    [Test]
    public void AStaleClickCannotChangeAnotherRuntimeRoleOrRevision()
    {
        var session = Session(true);
        editor.Observe(session, _ => true);
        var draft = session.aiBonuses.Copy();
        draft.damagePercent++;
        Assert.That(editor.Command(draft, session, _ => false), Is.Null);
        Assert.That(editor.Command(draft, Session(false), _ => true), Is.Null);
        session.runtimeId = "second";
        Assert.That(editor.Command(draft, session, _ => true), Is.Null);
        session.runtimeId = "first";
        session.aiBonuses.tankReductionPercent = 0;
        Assert.That(editor.Command(draft, session, _ => true), Is.Null);
        editor.Observe(null, _ => true);
        Assert.That(editor.CanSave(draft), Is.False);
        Assert.That(editor.Observe(session, _ => true), Is.EqualTo((true, true)));
    }
}
