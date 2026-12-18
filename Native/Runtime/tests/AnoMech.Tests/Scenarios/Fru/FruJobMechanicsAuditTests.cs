using AnoMech.Core.Combat;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruJobMechanicsAuditTests
{
    [TestCase(1079, 40149u, 1)]
    [TestCase(1077, 40147u, 2)]
    public void FirstCyclonicWithDrivenSummonerSurvivesConfirmedHits(int seed, uint circle, int share)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 27;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = CombatGear100.For(27).Hp;
        using var game = new Game { GodMode = false };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            game.StartScenario(new FruEncounterScenario().CreateRun(seed, 38));
            var impacts = new System.Collections.Generic.List<AnoMech.Core.EnemyActions.EnemyDamageConfirmation>();
            game.World.EnemyDamageConfirmed += impacts.AddRange;
            for (int frame = 0; frame < 816; ++frame) fake.Frame(.04f, game.Tick);

            var party = game.World.Party;
            var slots = party.FilledSlots().OrderBy(slot => slot.role).ToArray();
            Assert.That(slots.Select(s => s.role), Is.EqualTo(System.Enum.GetValues<PartyRole>()));
            Assert.That(slots.Select(s => s.member.Proxy!.ClassJob), Is.EqualTo(new byte[] { 32, 19, 24, 28, 30, 39, 38, 27 }));
            Assert.That(party.Get(PartyRole.CasterDps), Is.SameAs(party.Player));
            Assert.That(party.IsBotDriven(party.Player!), Is.True);
            Assert.That(slots.Take(7).All(s => s.member is SimPartyNpc { AiEnabled: true }), Is.True);
            Assert.That(slots.Any(s => s.member.PracticeProtected), Is.False);
            var seats = slots.Select(s => s.member.GameObjectId.Id).ToArray();
            Assert.That(seats.Distinct().Count(), Is.EqualTo(8));
            var releases = fake.BattleCharas.ActionEffects.Select(r => r.Effect).ToArray();
            foreach (var (action, count, recipients) in new[] { (40145u, 8, 1), (40146u, 8, 0), (circle, 8 / share, share) })
            {
                var hits = releases.Where(e => e.ActionId == action)
                    .Select(e => (e.Targets ?? []).Select(t => t.Id.Id).Where(seats.Contains).ToArray()).ToArray();
                Assert.That(hits, Has.Length.EqualTo(count), $"Releases for {action}");
                Assert.That(hits.All(group => group.Length == recipients), Is.True, $"Recipients for {action}");
                if (recipients > 0) Assert.That(hits.SelectMany(group => group), Is.EquivalentTo(seats), $"Snapshots for {action}");
            }
            Assert.That(impacts.Any(hit => hit.ActionId == circle), Is.False, "Circle damage must still be pending");
            // Allow the 0.67 s delayed impacts, stopping before the next turning wave.
            for (int frame = 816; frame < 846; ++frame) fake.Frame(.04f, game.Tick);
            Assert.That(impacts.Any(hit => hit.ActionId == 40146), Is.False);
            foreach (var action in new[] { 40145u, circle })
            {
                var confirmed = impacts.Where(hit => hit.ActionId == action).ToArray();
                Assert.That(confirmed.Select(hit => hit.Target.GameObjectId), Is.EquivalentTo(seats), $"Impacts for {action}");
                Assert.That(confirmed.All(hit => !hit.Protected && hit.HealthAfter > 0 && hit.HealthAfter <= hit.HealthBefore), Is.True);
                Assert.That(confirmed.Any(hit => hit.HealthAfter < hit.HealthBefore), Is.True, $"No HP loss for {action}");
            }
            foreach (var (role, member) in slots)
            {
                Assert.That(party.Get(role), Is.SameAs(member));
                Assert.That(member.IsAlive() && member.Health > 0, Is.True, $"{role} after Cyclonic");
            }
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [TestCase(20)]
    [TestCase(22)]
    [TestCase(30)]
    [TestCase(34)]
    [TestCase(38)]
    [TestCase(39)]
    [TestCase(41)]
    public void FacingHoldSurvivesLostWalkOrder(int job)
    {
        WithPlayer(job, (game, scenario) =>
        {
            var player = game.World.Party.Player!;
            var boss = scenario.DamageTargets.Single();
            player.StopMoving();
            player.SetPosition(Vector3.UnitZ * 17);
            player.PrepareAiFacing(1f, .1f, .5f);
            Assert.That(FruPositioning.MechanicOwnsMovement(player), Is.True);
            var movement = new FruPositioning(game.World);
            movement.RecoverMelee(boss);
            Assert.That(player.MoveDestination, Is.Null);
            player.ClearAiFacing();
            Assert.That(FruPositioning.MechanicOwnsMovement(player), Is.False);
            movement.RecoverMelee(boss);
            Assert.That(player.MoveDestination.HasValue, Is.EqualTo(job != 38));
            var assigned = new Vector3(7, 0, 10);
            player.MovePreciselyTo(assigned);
            movement.RecoverMelee(boss);
            Assert.That(player.MoveDestination, Is.EqualTo(assigned));
        });
    }

    [TestCase(30)]
    [TestCase(39)]
    [TestCase(38)]
    [TestCase(27)]
    public void DiamondDustRetriesLateTurnAndReleasesForIce(int job)
    {
        WithPlayer(job, (game, _) =>
        {
            var player = game.World.Party.Player!;
            var movement = new FruPositioning(game.World);
            player.StopMoving();
            var gaze = player.Position + Vector3.UnitZ * 10;
            movement.HoldDiamondDustFacing(gaze, System.MathF.BitDecrement(39.9f));
            Assert.That(player.HoldingAiFacing, Is.True);
            Assert.That(player.Placement().IsLookingAt(gaze), Is.False);
            player.TurnTo(0);
            Assert.That(player.Placement().IsLookingAt(gaze), Is.True);
            movement.HoldDiamondDustFacing(gaze, 40.01f);
            Assert.That(player.Placement().IsLookingAt(gaze), Is.False);
            player.TurnTo(0);
            player.Tick(.04f);
            Assert.That(player.HoldingAiFacing, Is.True);
            Assert.That(player.Placement().IsLookingAt(gaze), Is.False);
            player.Tick(.13f);
            Assert.That(player.HoldingAiFacing, Is.False);
            movement.HoldDiamondDustFacing(gaze, 40.17f);
            Assert.That(player.HoldingAiFacing, Is.False);
            DebugBotControl.Enabled = false;
            movement.HoldDiamondDustFacing(gaze, 39.9f);
            DebugBotControl.Enabled = true;
            Assert.That(player.HoldingAiFacing, Is.False);
        });
    }

    [Test]
    public void SummonerMobileCastDoesNotAuthorizeCycloneOnRoute()
    {
        WithPlayer(27, (game, _) =>
        {
            var player = game.World.Party.Player!;
            player.StopMoving();
            Assert.That(FruPartyCombat.HoldSummonerDash(player, "CRIMSON_CYCLONE"), Is.False);
            player.MovePreciselyTo(new Vector3(0, 0, -12));
            Assert.That(FruPartyCombat.HoldSummonerDash(player, "CRIMSON_CYCLONE"), Is.True);
            Assert.That(FruPartyCombat.HoldSummonerDash(player, "CRIMSON_STRIKE"), Is.False);
            player.StopMoving();
            player.PrepareAiFacing(0, 0, .2f);
            Assert.That(FruPartyCombat.HoldSummonerDash(player, "CRIMSON_CYCLONE"), Is.True);
        });
    }

    [TestCase(38, 16010)]
    [TestCase(39, 24401)]
    [TestCase(39, 24402)]
    public void FacingHoldBlocksAlignedDashWithoutReplacingRoute(int job, int action)
    {
        WithPlayer(job, (game, _) =>
        {
            var player = game.World.Party.Player!;
            player.StopMoving();
            player.SetPosition(-Vector3.UnitZ * 8);
            var goal = Vector3.UnitZ * 8;
            player.MovePreciselyTo(goal);
            float heading = action == 24402 ? System.MathF.PI : 0;
            player.TurnTo(heading);
            float? Dash() => FruPartyCombat.RouteDashFacing(game.World, player, (uint)action);
            Assert.That(Dash(), Is.Not.Null);
            player.PrepareAiFacing(heading, 0, .2f);
            Assert.That(Dash(), Is.Null);
            Assert.That(player.MoveDestination, Is.EqualTo(goal));
            player.ClearAiFacing();
            Assert.That(Dash(), Is.Not.Null);
        });
    }

    private static void WithPlayer(int job, System.Action<Game, FruEncounterScenario> check)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = (byte)job;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var scenario = new FruEncounterScenario();
            game.StartScenario(scenario.CreateRun(1079));
            for (int i = 0; i < 425; i++) fake.Frame(.04f, game.Tick);
            check(game, scenario);
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [TestCase(33, PartyRole.RegenHealer, true)]
    [TestCase(40, PartyRole.ShieldHealer, false)]
    public void ChainAnchorRequiresScholarInShieldSeat(int job, PartyRole home, bool hasChain)
    {
        var slots = FruRecordedParty.Create().Roster((uint)job);
        Assert.That(slots[(int)home], Is.TypeOf<PlayerSlot>());
        byte? Equipped(PartyRole seat) => slots[(int)seat] is BotSlot bot ? bot.Preset.ClassJob : (byte)job;
        FruPartyProfile.Input[] inputs =
        [
            new(2000, PartyRole.RegenHealer, 136, 0, 0),
            new(8100, PartyRole.ShieldHealer, 7436, 0, 0),
            new(43000, PartyRole.CasterDps, 7520, 0, 0)
        ];
        var windows = FruPartyProfile.Instance.PartyBurstWindows(EdenPhase.Pandora, inputs, Equipped);
        Assert.That(windows, Is.EqualTo(hasChain ? new[] { 8.1f, 43f } : new[] { 43f }));
    }

    [TestCase(21, PartyRole.MainTank, 7535)]
    [TestCase(37, PartyRole.MainTank, 7531)]
    [TestCase(20, PartyRole.MeleeDpsA, 7549)]
    [TestCase(22, PartyRole.MeleeDpsB, 7549)]
    [TestCase(34, PartyRole.MeleeDpsA, 7549)]
    [TestCase(41, PartyRole.MeleeDpsB, 7549)]
    [TestCase(23, PartyRole.PhysRangedDps, 16012)]
    [TestCase(31, PartyRole.PhysRangedDps, 16012)]
    [TestCase(25, PartyRole.CasterDps, 7560)]
    [TestCase(27, PartyRole.CasterDps, 7560)]
    [TestCase(42, PartyRole.CasterDps, 7560)]
    public void AlternateSeatRetainsAssignedMitigation(int job, PartyRole seat, int action)
    {
        var input = new FruPartyProfile.Input(0, seat, (uint)action, 0, 0);
        Assert.That(FruPartyCombat.AcceptsAlternateRecording(input, (uint)job), Is.True);
        Assert.That(FruPartyCombat.AcceptsAlternateRecording(input with { Action = 25859 }, (uint)job), Is.False);
    }
}
