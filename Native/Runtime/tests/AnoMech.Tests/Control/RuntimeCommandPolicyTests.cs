using AnoMech.Control;
using Moniqi.Control.Protocol;
using NUnit.Framework;

namespace AnoMech.Tests;

public sealed class RuntimeCommandPolicyTests
{
    [Test]
    public void LocalActionsCannotReachLocalHandlersFromARoom()
    {
        string[] actions = ["enter", "start", "jump", "restart", "leave", "reset", "setRetrySeed", "setPresentation",
            "setSpeed", "setNpc", "setPartySetup", "setPlayerRole", "setPracticeJob", "equipPracticeGearset",
            "setActualDsrAttributes", "setActualDsrPartyAttributes", "validatePracticeCure", "validatePracticeAction",
            "validatePracticeJobInput", "validatePracticeBarrageBuff", "validatePracticeBarrageShot", "validatePracticeJobSupport",
            "validatePracticeJobGround", "validatePracticeAdlo", "validateAllJobs", "armCalibration", "stopCalibration",
            "refreshCombatProfile", "armEncounterIncomingReference", "configureNextRunNpcAi", "configureNextRunDirectHits",
            "validateNpcHealing", "validateHealerBarrier", "validateNpcDefense"];
        foreach (var action in actions)
        {
            Assert.That(RuntimeCommandPolicy.Scope(action, false, false, false), Is.EqualTo(CommandScope.Local), action);
            Assert.That(RuntimeCommandPolicy.Scope(action, true, false, false), Is.EqualTo(CommandScope.Denied), action);
            Assert.That(RuntimeCommandPolicy.Scope(action, true, true, true), Is.EqualTo(CommandScope.Denied), action);
        }
    }

    [TestCase(false, false, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, false)]
    [TestCase(true, true, true)]
    public void SettingsAndRoomOperationsKeepTheirOriginalAdmissionRoutes(bool room, bool host, bool canSetRoomAi)
    {
        void Expect(CommandScope expected, params string[] actions)
        {
            foreach (var action in actions)
                Assert.That(RuntimeCommandPolicy.Scope(action, room, host, canSetRoomAi), Is.EqualTo(expected), action);
        }
        Expect(CommandScope.RoomLobby, "roomAlias", "roomJob", "roomSeat", "roomSelect", "roomStart", "roomStop");
        Expect(CommandScope.RoomConnection, "createRoom", "joinRoom", "leaveRoom");
        Expect(CommandScope.RoomSetup, "roomSetup");
        Expect(CommandScope.Shared, "setAiPresentation", "setAiBonuses", "setBriefing", "setPracticeOptions", "setLimitBreak");
        Expect(room ? CommandScope.RoomProtection : CommandScope.Local, "setInvincible");
        Expect(room ? CommandScope.RoomLobby : CommandScope.Local, "setPlayerAi");
        Expect(!room || host ? CommandScope.Shared : CommandScope.Denied, "setTeaching");
        Expect(!room || canSetRoomAi ? CommandScope.Shared : CommandScope.Denied, "setCasterMobileCast", "setAutomaticMarks");
    }

    [Test]
    public void OnlyChangesToSeatsJobsOrPresetsInvalidatePreparedParties()
    {
        foreach (var action in new[] { "setPlayerRole", "setPartySetup", "setPracticeJob" })
            Assert.That(RuntimeCommandPolicy.ChangesRoster(new() { action = action }), Is.True, action);
        foreach (var operation in new[] { "job", "preset", "rotate", "move", "ai" })
        {
            var command = new ControlCommand { action = "setNpc", npc = new() { operation = operation } };
            Assert.That(RuntimeCommandPolicy.ChangesRoster(command), Is.EqualTo(operation is "job" or "preset"), operation);
        }
        Assert.That(RuntimeCommandPolicy.ChangesRoster(new() { action = "setNpc" }), Is.False);
    }

    [TestCase("start")]
    [TestCase("jump")]
    [TestCase("restart")]
    public void LaunchRetainsSeedAndDispatchesToTheSelectedDutyOperation(string action)
    {
        var command = new ControlCommand { action = action, phaseId = "p2", seed = 137, rerollOnRetry = true };
        RuntimeCommandPolicy.ValidateTargets(command, DutyTargetFamily.None);
        var launch = DutyLaunch.From(command, DutyTargetFamily.None);
        Assert.That(launch.RerollOnRetry, Is.True);
        Assert.That(launch.Targets, Is.Null);
        IControlDuty duty = new RecordingDuty();
        var replies = new List<ControlOutcome>();
        duty.Launch(launch, replies.Add);
        Assert.That(replies.Single(), Is.EqualTo(new ControlOutcome(true, action == "restart" ? "restart 137" : $"{action} p2 137")));
    }

    [Test]
    public void MissingPhaseOrUnknownOperationCannotBecomeAnImplicitRestart()
    {
        var command = new ControlCommand { action = "start", phaseId = null! };
        Assert.Throws<InvalidOperationException>(() => DutyLaunch.From(command, DutyTargetFamily.None));
        command.action = "anything";
        Assert.Throws<InvalidOperationException>(() => DutyLaunch.From(command, DutyTargetFamily.None));
    }

    [TestCase("dragonsong", "p6.vow")]
    [TestCase("fru", "fru.bound")]
    public void PinsRequireMatchingDutyFamilyAndOperationOrAnExactRoomPrefix(string duty, string mechanic)
    {
        var dsr = duty == "dragonsong";
        var family = dsr ? DutyTargetFamily.Dragonsong : DutyTargetFamily.Eden;
        var other = dsr ? DutyTargetFamily.Eden : DutyTargetFamily.Dragonsong;
        DragonsongTarget[] pins = [new() { mechanic = mechanic, seat = 6, choice = "yes" }];
        var command = new ControlCommand { dutyId = duty, phaseId = "p1" };
        if (dsr) command.dragonsongTargets = pins;
        else command.fruTargets = pins;
        foreach (var action in new[] { "start", "jump", "restart" })
        {
            command.action = action;
            RuntimeCommandPolicy.ValidateTargets(command, family);
            Assert.That(DutyLaunch.From(command, family).Targets, Is.SameAs(pins));
            Assert.Throws<InvalidOperationException>(() => RuntimeCommandPolicy.ValidateTargets(command, other));
        }
        command.action = "enter";
        Assert.Throws<InvalidOperationException>(() => RuntimeCommandPolicy.ValidateTargets(command, family));
        command.action = "roomStart";
        command.roomOptions = new() { scenario = duty + "2.p1" };
        Assert.Throws<InvalidOperationException>(() => RuntimeCommandPolicy.ValidateTargets(command, family));
        command.roomOptions.scenario = duty + ".p1";
        RuntimeCommandPolicy.ValidateTargets(command, DutyTargetFamily.None);
        pins[0].seat = 8;
        Assert.Throws<InvalidOperationException>(() => RuntimeCommandPolicy.ValidateTargets(command, DutyTargetFamily.None));
    }

    private sealed class RecordingDuty : IControlDuty
    {
        public bool OwnsCurrentSession => true;
        public string CurrentPhaseId => "p1";
        public DutyInfo Describe() => new() { id = "sample" };
        public void Enter(Action<ControlOutcome> done) => throw new AssertionException("Unexpected enter");
        public void Start(string phase, int seed, Action<ControlOutcome> done) => done(new(true, $"start {phase} {seed}"));
        public void Jump(string phase, int seed, Action<ControlOutcome> done) => done(new(true, $"jump {phase} {seed}"));
        public void Restart(int seed, Action<ControlOutcome> done) => done(new(true, $"restart {seed}"));
    }
}
