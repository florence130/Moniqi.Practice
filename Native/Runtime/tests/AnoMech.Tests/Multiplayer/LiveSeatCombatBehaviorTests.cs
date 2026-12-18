using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class LiveSeatCombatBehaviorTests
{
    private const string Dragonsong = "dragonsong.combat90";
    private const string Eden = "fru.full";
    private const PartyRole Guest = PartyRole.PhysRangedDps;
    private const byte Machinist = 31;
    private const uint HeatedSplitShot = 7411;
    private static readonly uint Swing = CombatAutoAttackProfiles.Find(Machinist)!.ActionId;

    private static SimPartyNpc Seat(TestClient c) => (SimPartyNpc)c.Game.World.Party.Get(Guest)!;
    private static SimEnemy Boss(TestClient c) => c.Game.World.Children.OfType<SimEnemy>()
        .First(e => e.IsActive && !e.Dead && e.Targetable && e.Proxy != null);
    private static long Damage(TestClient c) => c.Game.World.SimEvents.Meter.Capture(c.Game.Events.Elapsed).rows
        .Where(r => r.role == (int)Guest && r.job == Machinist).Sum(r => r.damage);

    // PracticeDamageMeter writes PartyHit only after the host has applied real HP damage.
    // Count weapon skills separately from swings, delayed Wildfire and Queen hits.
    private static int Hits(TestClient c, params uint[] actions)
    {
        var prefixes = actions.Select(id => $"[PartyHit] seat={(int)Guest} job={Machinist} action={id} ").ToArray();
        return c.Log.Lines.Count(line => prefixes.Any(p => line.Contains(p, StringComparison.Ordinal)));
    }

    private static int Weaponskills(TestClient c) => Hits(c, HeatedSplitShot, 7412, 7413, 16498, 16500, 25788, 7410, 36978, 36981, 36982);

    private static void Choose(TestClient c, bool enabled)
    {
        Assert.That(c.Multiplayer.SetDebugBotControlled(enabled), Is.True);
        Assert.That(c.Multiplayer.DebugBotControlled, Is.EqualTo(enabled));
    }

    private static void CheckOwner(TestClient c, bool enabled)
    {
        Assert.That(c.Multiplayer.OwnAiConfirmed, Is.True);
        Assert.That(c.Multiplayer.DebugBotControlled, Is.EqualTo(enabled));
        Assert.That(c.Multiplayer.Session.DebugBots.Contains(c.PeerId), Is.EqualTo(enabled));
    }

    private static void CheckGuest(TestClient c, SimPartyNpc original, bool enabled)
    {
        Assert.That(Seat(c), Is.SameAs(original));
        Assert.That(original.ClassJob, Is.EqualTo(Machinist));
        Assert.That(original.AiEnabled, Is.EqualTo(enabled));
        Assert.That(c.Game.World.Party.IsBotDriven(original), Is.EqualTo(enabled));
        Assert.That(c.Multiplayer.IsManualRoomSeat(original), Is.EqualTo(!enabled));
        Assert.That(c.Game.World.Party.Get(PartyRole.OffTank), Is.InstanceOf<SimPartyNpc>());
        Assert.That(((SimPartyNpc)c.Game.World.Party.Get(PartyRole.OffTank)!).AiEnabled, Is.True);
    }

    private static void Play(string id, double end, List<(double At, int Client, Action<TestClient> Input)> inputs,
        bool combat = true)
    {
        var duty = ProjectRoomDuty.ListedDuties.Single(d => d.Id == id);
        var sheets = combat && id == Dragonsong ? new DelegatedManualTests() : null;
        ClientCombatRuntime? runtime = null;
        TestClient? host = null;
        try
        {
            sheets?.InstallNativeSheets();
            // TestClient.Frame drives Eden through Game.Tick. The plugin drives the DSR runtime separately.
            // Keep the host manual during combat ticks so no native player action manager is needed.
            if (combat && id == Dragonsong)
                for (int i = 1; i < end * 20; i++) inputs.Add((i / 20d, 0, _ => runtime!.Tick()));
            if (!combat)
            {
                // Verify the runtime gate as well as the room flag, without submitting a native action.
                inputs.Add((4.35, 0, _ => Assert.That(runtime!.PlayerAiEnabled, Is.True)));
                inputs.Add((5.3, 0, _ => Assert.That(runtime!.PlayerAiEnabled, Is.False)));
                inputs.Add((7.8, 0, _ => Assert.That(runtime!.PlayerAiEnabled, Is.True)));
            }
            inputs.Add((end, 0, c =>
            {
                c.Multiplayer.AssistedDragonsongInput = null;
                runtime!.Dispose();
                runtime = null;
                c.Game.Reset();
            }));
            var run = MultiplayerRun.Play(duty.Create().GetType(), 0, 2026, new PlayerSeat(PartyRole.MainTank, false),
                [new PlayerSeat(Guest, false)], roomDuty: duty, immortal: true, publishDuty: true, configure: c =>
                {
                    c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                    if (id == Eden)
                    {
                        c.Fake.BattleCharas.Player.Level = 100;
                        c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)21 : Machinist;
                    }
                    if (!c.IsHost) return;
                    host = c;
                    c.Do(() =>
                    {
                        runtime = new ClientCombatRuntime(c.Game);
                        c.Multiplayer.AssistedDragonsongInput = runtime.ActForAssistedSeat;
                    });
                }, inLobby: id == Eden ? null : c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : Machinist), inputs: inputs);
            Assert.That(run.Failure, Is.Null, string.Join("\n", run.Host.Log.Warnings.TakeLast(10)));
            Assert.That(run.InputsLeft, Is.Zero, "The fight ended before the last observation.");
            Assert.That(run.Relay.Rejected, Is.Empty);
        }
        finally
        {
            try { if (runtime is { } remaining) host?.Do(remaining.Dispose); }
            finally { sheets?.RestoreNativeSheets(); }
        }
    }

    [TestCase(Eden, false)]
    [TestCase(Eden, true)]
    [TestCase(Dragonsong, false, Category = "InstalledClientIntegration")]
    [TestCase(Dragonsong, true, Category = "InstalledClientIntegration")]
    public void ManualSwingsStartStopAndResumeWithOrWithoutAnOpeningButton(string id, bool pressFirst)
    {
        double t = id == Eden ? 18 : 24;
        SimPartyNpc? seat = null;
        long before = 0, stopped = 0;
        int first = 0, paused = 0;
        Play(id, t + 18, [
            (t, 0, c =>
            {
                seat = Seat(c);
                CheckGuest(c, seat, false);
                Assert.That(Damage(c), Is.Zero, "Manual opening must not run the rotation.");
            }),
            (t, 1, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (t + .4, 1, c =>
            {
                if (pressFirst) c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action,
                    HeatedSplitShot, (ulong)Boss(c).GameObjectId, 0, 41));
            }),
            (t + 2, 0, c =>
            {
                before = Damage(c);
                Assert.That(Hits(c, HeatedSplitShot), Is.EqualTo(pressFirst ? 1 : 0));
                Assert.That(Hits(c, Swing), Is.Zero, "An action alone must not authorize manual swings.");
            }),
            (t + 2.1, 1, c => c.Fake.PlayerInput.AutoAttackTargetId = (ulong)Boss(c).GameObjectId),
            (t + 3, 0, c => Assert.That(c.Multiplayer.ManualRoomAutoTarget(seat!), Is.Positive, "Peer target did not reach the host.")),
            (t + 7, 0, c =>
            {
                first = Hits(c, Swing);
                Assert.That(first, Is.Positive, "The host received a target but never settled a swing.");
                Assert.That(Damage(c), Is.GreaterThan(before));
            }),
            (t + 7.1, 1, c => c.Fake.PlayerInput.AutoAttackTargetId = 0),
            (t + 8.5, 0, c =>
            {
                Assert.That(c.Multiplayer.ManualRoomAutoTarget(seat!), Is.Zero);
                stopped = Damage(c);
                paused = Hits(c, Swing);
            }),
            (t + 12, 0, c =>
            {
                Assert.That(Damage(c), Is.EqualTo(stopped), "Stop must outlast a complete weapon delay.");
                Assert.That(Hits(c, Swing), Is.EqualTo(paused));
            }),
            (t + 12, 1, c =>
            {
                CheckOwner(c, false);
                Assert.That(c.Multiplayer.PeerMeter?.rows.Single(r => r.role == (int)Guest && r.player).damage, Is.EqualTo(stopped));
                c.Game.Player!.SetPosition(Boss(c).Position);
                c.Fake.PlayerInput.AutoAttackTargetId = (ulong)Boss(c).GameObjectId;
            }),
            (t + 17, 0, c =>
            {
                CheckGuest(c, seat!, false);
                Assert.That(Hits(c, Swing), Is.GreaterThan(paused));
                Assert.That(Damage(c), Is.GreaterThan(stopped));
                Assert.That(Weaponskills(c), Is.EqualTo(pressFirst ? 1 : 0));
            })]);
    }

    [TestCase(Eden)]
    [TestCase(Dragonsong, Category = "InstalledClientIntegration")]
    public void GuestTakesOverFromOpeningAiThenReturnsTheSameSeatToAi(string id)
    {
        double t = id == Eden ? 18 : 24;
        SimPartyNpc? seat = null;
        int swings = 0, skills = 0, manual = 0;
        Play(id, t + 21, [
            (4, 0, c => { seat = Seat(c); CheckGuest(c, seat, false); }),
            (4.2, 1, c => Choose(c, true)),
            (5, 1, c => CheckOwner(c, true)),
            (5, 0, c => { CheckOwner(c, false); CheckGuest(c, seat!, true); }),
            (t + 4, 0, c =>
            {
                Assert.That(Damage(c), Is.Positive);
                Assert.That(Weaponskills(c), Is.Positive, "AI must actually attack after a manual lobby start.");
                Assert.That(Hits(c, Swing), Is.Positive);
            }),
            (t + 4.1, 1, c => Choose(c, false)),
            (t + 5, 1, c => CheckOwner(c, false)),
            (t + 6, 0, c =>
            {
                CheckGuest(c, seat!, false);
                Assert.That(c.Multiplayer.ManualRoomAutoTarget(seat!), Is.Zero);
                swings = Hits(c, Swing);
                skills = Weaponskills(c);
                manual = Hits(c, HeatedSplitShot);
            }),
            (t + 10, 0, c =>
            {
                Assert.That(Weaponskills(c), Is.EqualTo(skills));
                Assert.That(Hits(c, Swing), Is.EqualTo(swings), "No stale AI auto target after handback.");
            }),
            (t + 10, 1, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (t + 10.4, 1, c =>
            {
                for (int i = 0; i < 2; i++) c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action,
                    HeatedSplitShot, (ulong)Boss(c).GameObjectId, 0, 55));
            }),
            (t + 10.7, 0, c => Assert.That(seat!.ManualActionUntil, Is.GreaterThan(c.Game.World.Events.Elapsed))),
            (t + 12, 0, c =>
            {
                Assert.That(Hits(c, HeatedSplitShot), Is.EqualTo(manual + 1));
                Assert.That(Hits(c, Swing), Is.EqualTo(swings));
            }),
            (t + 12.1, 1, c => Choose(c, true)),
            (t + 13, 1, c => CheckOwner(c, true)),
            (t + 20, 0, c =>
            {
                CheckOwner(c, false);
                CheckGuest(c, seat!, true);
                Assert.That(Weaponskills(c), Is.GreaterThan(skills + 1), "Rotation did not recover.");
                Assert.That(Hits(c, Swing), Is.GreaterThan(swings), "AI swings did not recover after manual stop.");
            })]);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DragonsongFormationTracksGuestControlChangesBeforePull(bool initialAi)
    {
        var duty = ProjectRoomDuty.ListedDuties.Single(d => d.Id == Dragonsong);
        var away = new Vector3(10, 0, -9);
        int checks = 0, afterChange = 0;
        SimPartyNpc? seat = null;
        var run = MultiplayerRun.Play(duty.Create().GetType(), 0, 2026, new PlayerSeat(PartyRole.MainTank, true),
            [new PlayerSeat(Guest, initialAi)], roomDuty: duty, immortal: true, publishDuty: true,
            configure: c =>
            {
                c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
                if (!c.IsHost) return;
                c.Multiplayer.AssistedDragonsongInput = (_, _, _) => throw new InvalidOperationException("Unexpected button before pull.");
                // Hold only the shield receipt. The real preparation poll issues the formation and
                // calls this predicate only after every currently automated member has arrived.
                c.Game.RunStarting += (parameters, _) =>
                {
                    var opening = (DragonsongP1KnightsScenario)((RoomDragonsongCombatRun)parameters.Scenario).Opening;
                    opening.ConfigurePreparation(world => { checks++; return false; }, prepareFormation: true, mixedRoom: !initialAi);
                };
            }, inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : Machinist), inputs: [
                (4, 1, c => { if (!initialAi) c.Game.Player!.SetPosition(away); }),
                (4.9, 0, c =>
                {
                    seat = Seat(c);
                    CheckGuest(c, seat, initialAi);
                    Assert.That(checks, Is.Positive, "Initial formation never reached the readiness check.");
                    if (!initialAi) Assert.That(Vector3.Distance(seat.Position, away), Is.LessThan(.2f));
                }),
                (5, 1, c => Choose(c, !initialAi)),
                (5.6, 1, c =>
                {
                    CheckOwner(c, !initialAi);
                    if (initialAi) c.Game.Player!.SetPosition(away);
                }),
                (6.3, 0, c =>
                {
                    CheckGuest(c, seat!, !initialAi);
                    if (initialAi) Assert.That(Vector3.Distance(seat!.Position, away), Is.LessThan(.2f));
                    afterChange = checks;
                }),
                (11.5, 0, c =>
                {
                    CheckOwner(c, true);
                    CheckGuest(c, seat!, !initialAi);
                    Assert.That(checks, Is.GreaterThan(afterChange), initialAi
                        ? "A released manual guest still blocks the all-AI starting formation."
                        : "A newly automated guest never received the opening formation order.");
                    var distance = Vector3.Distance(seat!.Position, away);
                    if (initialAi) Assert.That(distance, Is.LessThan(.2f));
                    else Assert.That(distance, Is.GreaterThan(1f));
                    c.Game.Reset();
                })]);
        Assert.That(run.Failure, Is.Null, string.Join("\n", run.Host.Log.Warnings.TakeLast(10)));
        Assert.That(run.InputsLeft, Is.Zero);
        Assert.That(run.Relay.Rejected, Is.Empty);
    }

    [TestCase(Dragonsong)]
    [TestCase(Eden)]
    public void HostAndGuestReleaseOnlyTheirOwnMovementAndCanReenableIt(string id)
    {
        SimPartyNpc? seat = null;
        var shift = new Vector3(8, 0, 0);
        Vector3 hostStart = default, guestStart = default, released = default;
        Play(id, 9, [
            (4, 0, c =>
            {
                seat = Seat(c);
                CheckGuest(c, seat, false);
                var player = c.Game.Player!;
                hostStart = player.Position;
                player.MoveTo(player.Position + shift);
                seat.MoveTo(seat.Position + shift);
                Assert.That(player.MoveDestination, Is.Null);
                Assert.That(seat.MoveDestination, Is.Null);
                Choose(c, true);
                player.MoveTo(player.Position + shift);
                Assert.That(player.MoveDestination, Is.Not.Null);
            }),
            (4.3, 0, c =>
            {
                CheckGuest(c, seat!, false);
                Assert.That(c.Fake.PlayerInput.SteerDirection, Is.Not.Null);
            }),
            (4.4, 1, c => { guestStart = c.Game.Player!.Position; Choose(c, true); }),
            (5, 0, c =>
            {
                CheckGuest(c, seat!, true);
                Assert.That(Vector3.Distance(hostStart, c.Game.Player!.Position), Is.GreaterThan(.5f));
                seat!.MoveTo(seat.Position + shift);
                Assert.That(seat.MoveDestination, Is.Not.Null);
                Choose(c, false);
                Assert.That(c.Game.Player!.MoveDestination, Is.Null);
                Assert.That(c.Fake.PlayerInput.SteerDirection, Is.Null);
                Assert.That(seat.MoveDestination, Is.Not.Null);
            }),
            (5.6, 1, c =>
            {
                CheckOwner(c, true);
                released = c.Game.Player!.Position;
                Assert.That(Vector3.Distance(guestStart, released), Is.GreaterThan(.5f));
                Choose(c, false);
                Assert.That(c.Fake.PlayerInput.SteerDestination, Is.Null);
            }),
            (6.2, 0, c =>
            {
                CheckGuest(c, seat!, false);
                Assert.That(seat!.MoveDestination, Is.Null);
                Choose(c, true);
                c.Game.Player!.MoveTo(c.Game.Player.Position + shift);
            }),
            (6.5, 0, c => Assert.That(c.Fake.PlayerInput.SteerDirection, Is.Not.Null)),
            (6.6, 1, c =>
            {
                CheckOwner(c, false);
                Assert.That(Vector3.Distance(c.Game.Player!.Position, released), Is.LessThan(.1f));
                Choose(c, true);
            }),
            (7.2, 0, c =>
            {
                CheckOwner(c, true);
                CheckGuest(c, seat!, true);
                seat!.MoveTo(seat.Position + new Vector3(0, 0, 8));
                Assert.That(seat.MoveDestination, Is.Not.Null);
            }),
            (8, 1, c =>
            {
                CheckOwner(c, true);
                Assert.That(Vector3.Distance(c.Game.Player!.Position, released), Is.GreaterThan(.5f));
            })], combat: false);
    }
}
