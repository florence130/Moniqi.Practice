using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed partial class PeerCombatFeedbackTests
{
    [TestCase(false)]
    [TestCase(true)]
    [TestCase(true, 0.25f)]
    [TestCase(true, 2f)]
    public void HostFeintReplacesNpcOnBothNativeBossLists(bool eden, float priorDuration = 0)
    {
        const PartyRole host = PartyRole.MeleeDpsA, npc = PartyRole.MeleeDpsB;
        static void Check(TestClient c, PartyRole provider)
        {
            var boss = Boss(c);
            var expected = c.Game.World.Party.Get(provider)!;
            var slots = c.Fake.BattleCharas.Find(boss.EntityId)!.Statuses.Values.Where(s => s.StatusId == 1195).ToArray();
            Assert.That(slots, Has.Length.EqualTo(1), $"{c.Seat} expects Feint from {provider}");
            Assert.That(slots[0].SourceEntityId, Is.EqualTo(expected.EntityId), $"{c.Seat} expects Feint from {provider}");
            Assert.That(slots[0].RemainingTime, Is.Positive);
        }
        var sheets = eden ? null : new DelegatedManualTests();
        try
        {
            sheets?.InstallNativeSheets();
            CheckRoom(eden, [(PartyRole.CasterDps, 25)],
            [
                (23, 0, c =>
                {
                    var boss = Boss(c);
                    c.Game.Player!.SetPosition(boss.Position);
                    if (!eden)
                        CombatAllJobsManualInputTests.BindPreset(c.Multiplayer.PeerCombatRuntime!, c.Game.Player!, 34, out _);
                    boss.AddStatus(1195, 4, sourceObject: c.Game.World.Party.Get(npc)!.GameObjectId);
                }),
                (24, 0, c => Check(c, npc)),
                (24, 1, c => Check(c, npc)),
                (24.3, 0, c =>
                {
                    if (priorDuration > 0)
                    {
                        Boss(c).AddStatus(1195, priorDuration, sourceObject: c.Game.Player!.GameObjectId);
                        return;
                    }
                    var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 7549, Boss(c).GameObjectId.Id, 0, 171);
                    var runtime = c.Multiplayer.PeerCombatRuntime!;
                    runtime.ObserveAccepted(input);
                    Assert.That(runtime.Prepare(input)?.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
                }),
                (24.95, 0, c => { if (eden && priorDuration == 0) Check(c, host); }),
                (25.1, 0, c =>
                {
                    Check(c, priorDuration > 0 ? npc : host);
                    if (eden) Assert.That(c.Fake.BattleCharas.ActionEffects.Count(e =>
                        e.Source == c.Game.World.Party.Get(npc)!.EntityId && e.Effect.ActionId == 7549), Is.EqualTo(1));
                }),
                (26, 0, c => Check(c, priorDuration > 0 ? npc : host)),
                (26, 1, c => Check(c, priorDuration > 0 ? npc : host)),
                (28, 0, c => Check(c, priorDuration > 0 ? npc : host)),
                (28, 1, c => Check(c, priorDuration > 0 ? npc : host))
            ], hostRuntime: true, hostSeat: host, hostJob: 34);
        }
        finally { sheets?.RestoreNativeSheets(); }
    }

    [Test]
    public void DelegatedScholarSummonsOnceAndManualHandoverKeepsTheSameFairy()
    {
        const PartyRole scholar = PartyRole.ShieldHealer;
        CombatJobModelBridge? original = null;
        uint? fairy = null;
        CheckRoom(false, [(scholar, 28)],
        [
            (23.5, 1, c =>
            {
                original = LocalModel(c);
                Assert.That(original.Summons, Is.Empty, "No automatic summon while manual.");
                Assert.That(c.Multiplayer.SetDebugBotControlled(true), Is.True);
            }),
            (30.5, 1, c =>
            {
                var model = LocalModel(c);
                Assert.That(c.Multiplayer.PeerCombatRuntime!.PlayerAiEnabled, Is.True);
                Assert.That(model, Is.SameAs(original));
                Assert.That(model.Faulted, Is.False, model.Failure);
                Assert.That(model.Summons.Any(s => s.PetRow == 6 && s.State == "ready"), Is.True,
                    $"A delegated player needs its own fairy before the next heal. {model.SummonReason} " +
                    $"available={model.MissingPersistentPetSpell()?.ActionId} input={model.AwaitingInputResponse} " +
                    $"bot={c.Game.World.Party.IsBotDriven(c.Game.Player!)} moving={c.Game.Player!.IsMoving} " +
                    $"travel={c.Game.Player.HasTravelToDestination} {c.Multiplayer.PeerCombatRuntime.PlayerAiStatus}");
                fairy = model.Summons.Single().Pawn!.EntityId;
                Assert.That(c.Multiplayer.SetDebugBotControlled(false), Is.True);
            }),
            (31.5, 0, c =>
            {
                var scholarCopy = c.Game.World.Party.Get(scholar)!;
                Assert.That(c.Fake.BattleCharas.ReadOwnedPets(scholarCopy.EntityId), Has.Count.EqualTo(1));
                var releases = c.StreamTaken.Select(t => t.Message).OfType<ActedMessage>()
                    .Where(m => m is { Step: PlayerActionStep.Resolved, ActionId: 17215 }).ToArray();
                Assert.That(releases, Has.Length.EqualTo(1));
                Assert.That(releases[0].OwnerSettled, Is.True);
            }),
            (32, 1, c =>
            {
                Assert.That(c.Multiplayer.PeerCombatRuntime!.PlayerAiEnabled, Is.False);
                Assert.That(LocalModel(c).Summons.Single().Pawn!.EntityId, Is.EqualTo(fairy));
            })
        ], end: 33);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BunshinReplaysOnceForOwnerHostAndObserverWithoutASecondDamageResult(bool eden)
    {
        const PartyRole ninja = PartyRole.MeleeDpsA;
        static void Use(TestClient c, uint action, ushort input, bool self = false)
        {
            var boss = Boss(c);
            c.Game.Player!.SetPosition(boss.Position);
            c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, action,
                self ? c.Game.Player.GameObjectId.Id : boss.GameObjectId.Id, 0, input));
        }
        List<(double At, int Client, Action<TestClient> Input)> inputs =
        [
            (23, 1, c => Use(c, 36957, 181)),
            (24.3, 1, c => Use(c, 2240, 182)),
            (27, 1, c => Use(c, 2242, 183)),
            (28.4, 1, c => Use(c, 16493, 184, true)),
            (29.8, 1, c => Use(c, 2240, 185)),
            (32.5, 1, c => Use(c, 2254, 186, true)),
            (34.8, 1, c =>
            {
                var model = LocalModel(c);
                Assert.That(model.Faulted, Is.False, model.Failure);
                Assert.That(model.Resource("BUNSHIN"), Is.EqualTo(3));
            }),
            (35, 0, c =>
            {
                var messages = c.StreamTaken.Select(t => t.Message).ToArray();
                var hits = messages.OfType<PeerCombatResultMessage>().Where(m => m.ActionId is 17413 or 17419).ToArray();
                Assert.That(hits.Select(m => m.ActionId).Distinct(), Is.EqualTo(new uint[] { 17413, 17419 }));
                var views = messages.OfType<PeerStatusResultMessage>().Where(m => m.Views?.ShadowTargets != null).ToArray();
                Assert.That(views.Select(m => m.Views!.PetAction), Is.EqualTo(new uint[] { 17413, 17419 }));
                foreach (var message in views)
                    Assert.That(message.Views!.ShadowTargets!.Select(t => t.Actor),
                        Is.EqualTo(hits.Where(m => m.ActionId == message.Views.PetAction).SelectMany(m => m.Results).Select(r => r.Target)));
                var meter = c.Game.World.SimEvents.Meter;
                var damage = meter.DamageForSeat((int)ninja);
                Assert.That(damage, Is.Positive);
                var last = views.Last();
                var view = last.Views!;
                var stale = view.ShadowTargets![0];
                void ReplayView(RoomSeatViews replay) => typeof(MultiplayerManager).GetMethod("ReceivePeerStatuses", Private)!
                    .Invoke(c.Multiplayer, [last with { Views = replay }]);
                ReplayView(view);
                ReplayView(view with { Revision = view.Revision + 1, ShadowTargets = [stale with { Life = stale.Life + 1 }] });
                ReplayView(view with { Revision = view.Revision + 2, PetAction = 2240 });
                foreach (var hit in hits)
                    typeof(MultiplayerManager).GetMethod("ApplyPeerCombatResult", Private)!.Invoke(c.Multiplayer, [hit]);
                Assert.That(meter.DamageForSeat((int)ninja), Is.EqualTo(damage));
            })
        ];
        var run = CheckRoom(eden, [(ninja, 30), (PartyRole.CasterDps, 27)], inputs, end: 36);
        foreach (var c in run.Peers.Prepend(run.Host))
        {
            var effects = c.Fake.BattleCharas.ActionEffects.Select(e => e.Effect)
                .Where(e => e.ActionId is 17413 or 17419).ToArray();
            Assert.That(effects.Select(e => e.ActionId), Is.EqualTo(new uint[] { 17413, 17419 }), c.Name);
            Assert.That(effects.All(e => e.SourceSequence == 0 && e.AnimationLock == 0), Is.True, c.Name);
            Assert.That(effects.All(e => e.Targets is { Count: > 0 }), Is.True, c.Name);
            if (c != run.Peers[0])
                Assert.That(effects.SelectMany(e => e.Targets!).All(t => t.Effects is not { Count: > 0 }), Is.True, c.Name);
        }
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false, true)]
    [TestCase(true, false, true)]
    public void EarthlyStarDetonatesOnceForTheOwnerHostAndObserver(bool eden, bool automatic, bool localCommand = false)
    {
        var expected = automatic || localCommand ? 7441u : 7440u;
        var end = automatic ? 46 : localCommand ? 40 : 29;
        var point = Vector3.Zero;
        List<(double At, int Client, Action<TestClient> Input)> inputs =
        [
            (23, 1, c =>
            {
                point = c.Game.Player!.Proxy!.Position + Vector3.UnitX;
                c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 7439,
                    CombatDsrLeyLinesRules.GroundTarget, 0, 181, point));
            })
        ];
        static void CheckStar(TestClient c, ushort expectedStatus)
        {
            var member = c.Game.World.Party.Get(PartyRole.RegenHealer)!;
            foreach (ushort status in new ushort[] { 1224, 1248 })
                Assert.That(member.FindStatus(status, member.GameObjectId) != null, Is.EqualTo(status == expectedStatus),
                    $"{c.Name} status {status}, expected {expectedStatus}");
        }
        foreach (var client in new[] { 0, 1, 2 })
        {
            inputs.Add((24.5, client, c => CheckStar(c, 1224)));
            if (automatic || localCommand) inputs.Add((35, client, c => CheckStar(c, 1248)));
            inputs.Add((end - 1, client, c => CheckStar(c, 0)));
        }
        if (localCommand)
            inputs.Add((36, 1, c =>
            {
                var model = LocalModel(c);
                Assert.That(model.DetonatePracticeStar(c.Game), Is.Null);
                Assert.That(model.DetonatePracticeStar(c.Game), Is.Not.Null);
            }));
        else if (!automatic)
            inputs.Add((25, 1, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 8324,
                c.Game.Player!.GameObjectId.Id, 0, 182))));
        var run = CheckRoom(eden, [(PartyRole.RegenHealer, 33), (PartyRole.CasterDps, 27)], inputs, end: end);
        var views = run.Host.StreamTaken.Select(t => t.Message).OfType<PeerStatusResultMessage>()
            .Where(m => m.PeerId == run.Peers[0].PeerId && m.Views != null).SelectMany(m => m.Views!.Fields).ToArray();
        var stars = views.Where(v => v.Action == 7439).ToArray();
        Assert.That(stars.Select(v => v.Instance).Distinct().Count(), Is.EqualTo(1));
        Assert.That(stars.Select(v => (uint)v.Detonation), Is.EqualTo(new[] { 0u, expected }));
        foreach (var c in run.Peers.Prepend(run.Host))
        {
            var effects = c.Fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId is 7440 or 7441).ToArray();
            Assert.That(effects, Has.Length.EqualTo(1), c.Name);
            Assert.That(effects[0].Effect.ActionId, Is.EqualTo(expected), c.Name);
            Assert.That(effects[0].Effect.SourceSequence, Is.Zero, c.Name);
            Assert.That(effects[0].Effect.Position, Is.EqualTo(point), c.Name);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void OwnerHostAndObserverSeeOneSummonHelperAndOnePlacement(bool eden)
    {
        const PartyRole caster = PartyRole.CasterDps, healer = PartyRole.RegenHealer;
        var command = eden ? 36992u : 7427u;
        var helper = eden ? 36993u : 7428u;
        var model = eden ? 4038u : 1930u;
        var point = Vector3.Zero;
        static void Summon(TestClient c, PlayerActionStep step) =>
            c.Fake.UserActions.Act(new(step, ActionType.Action, 25798, c.Game.Player!.GameObjectId.Id,
                step == PlayerActionStep.CastStarted ? 1.5f : 0, 181));
        static void Place(TestClient c, Vector3 at, uint action, ushort input) =>
            c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, action,
                CombatDsrLeyLinesRules.GroundTarget, 0, input, at));
        static int Bells(TestClient c) => c.Game.World.Children.OfType<SimEnemy>()
            .Count(e => e.IsActive && e.BNpcBaseId == GroundPresentation.Bell.Base);
        List<(double At, int Client, Action<TestClient> Input)> inputs =
        [
            (22.4, 1, c => c.Game.Player!.SetPosition(Boss(c).Position)),
            (23, 1, c => Summon(c, PlayerActionStep.CastStarted)),
            (23, 2, c =>
            {
                point = c.Game.Player!.Proxy!.Position + Vector3.UnitX * 3;
                Place(c, point, 3569, 183);
            }),
            (24.55, 1, c => Summon(c, PlayerActionStep.Resolved)),
            (25.3, 2, c => Place(c, point, 25862, 184)),
            (27.3, 1, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, command,
                Boss(c).GameObjectId.Id, 0, 182))),
            (29, 2, c => c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 28509,
                c.Game.Player!.GameObjectId.Id, 0, 185))),
            (33.1, 0, c =>
            {
                var received = c.StreamTaken.Select(t => t.Message).OfType<PeerStatusResultMessage>()
                    .Where(m => m.Views != null).ToArray();
                var summon = received.First(m => m.Views!.Summon?.PetRow == 23);
                var cue = received.Last(m => m.Views!.PetAction == helper);
                var bell = received.Last(m => m.Views!.Fields.Any(f => f.Action == 25862));
                var again = typeof(MultiplayerManager).GetMethod("ReceivePeerStatuses", Private)!;
                foreach (var previous in new[] { summon, cue, bell }) again.Invoke(c.Multiplayer, [previous]);
                var original = cue.Views!;
                var future = original with { Revision = original.Revision + 100 };
                foreach (var invalid in new[] { future with { Life = original.Life + 1 },
                             future with { PetAction = 140 }, future with { Summon = original.Summon!.Value with { PetRow = 6 } } })
                    again.Invoke(c.Multiplayer, [cue with { Views = invalid }]);
            })
        ];
        foreach (var client in new[] { 1, 2, 0 })
        {
            inputs.Add((26.8, client, c =>
            {
                var owner = c.Game.World.Party.Get(caster)!;
                Assert.That(c.Fake.BattleCharas.ReadOwnedPets(owner.EntityId)!.Select(p => p.ModelCharaId),
                    Is.EqualTo(new uint[] { 411 }), $"{c.Seat} Carbuncle");
                Assert.That(c.Fake.GroundVfx.Instances.Count(v => v.Row == 1771 && v.Position == point && v.Releases == 0),
                    Is.EqualTo(1), $"{c.Seat} Asylum");
                Assert.That(Bells(c), Is.EqualTo(1), $"{c.Seat} Bell");
            }));
            inputs.Add((33.4, client, c =>
            {
                var id = c.Game.World.Party.Get(caster)!.EntityId;
                var pet = c.Fake.BattleCharas.ReadOwnedPets(id)!.Single();
                Assert.That(pet.ModelCharaId, Is.EqualTo(model), c.Seat.ToString());
                var effects = c.Fake.BattleCharas.ActionEffects.Where(e => e.Source == pet.EntityId &&
                    e.Effect.ActionId == helper).ToArray();
                Assert.That(effects, Is.Not.Empty, $"{c.Seat} pet action {helper}");
                Assert.That(effects.All(e => e.Effect.SourceSequence == 0), Is.True);
                Assert.That(Bells(c), Is.Zero, $"{c.Seat} Bell was detonated");
            }));
        }
        var run = CheckRoom(eden, [(caster, 27), (healer, 24)], inputs, end: 34);
        var clients = run.Peers.Prepend(run.Host).ToArray();
        var counts = clients.Select(c => c.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == helper)).ToArray();
        Assert.That(counts.Distinct().Count(), Is.EqualTo(1), string.Join(", ", counts));
        foreach (var c in clients)
            Assert.That(c.Fake.GroundVfx.Instances.Where(v => v.Row == 1771 && v.Position == point)
                .Select(v => v.Releases), Is.EqualTo(new[] { 1 }), $"{c.Seat} cleanup");
    }
}
