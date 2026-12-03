using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrWyrmsbreathRoleTests
{
    [Test]
    public void FirstBreathPartnerTracksActualMovementRatherThanPreparationPosition()
    {
        var e = new Rules.DsrEncounter(7) { ProtectedPractice = true };
        e.SelectPhase(Rules.Phase.P6Dragons); e.SetPaused(false);
        while (e.Time < 29) e.Advance(.05f);
        var fire = e.Hazards.First(h => h.ActionId == 27958);
        var ice = e.Hazards.Where(h => h.ActionId == 27959).ToArray();
        e.Party[fire.TargetSlot].Position = new(0, 7);
        e.Party[ice[0].TargetSlot].Position = new(0, 7);
        e.Party[ice[1].TargetSlot].Position = new(0, 18);
        e.Advance(.05f);
        Assert.That(fire.ExemptMask, Is.EqualTo(1 << ice[0].TargetSlot));
        e.Party[ice[0].TargetSlot].Position = new(0, 18);
        e.Party[ice[1].TargetSlot].Position = new(0, 7);
        e.Advance(.05f);
        Assert.That(fire.ExemptMask, Is.EqualTo(1 << ice[1].TargetSlot));
    }

    [TestCase(false)] [TestCase(true)]
    public void FirstTethersAppearAtTheirOriginalCastAndPairHitsIncludeBothParticipantsOrCancel(bool jump)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P6Dragons, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 19)); Frame();
        while (scenario.Encounter.Time < 28.2f) Frame();
        Assert.That(game.World.Children.OfType<SimTether>().Any(t => t.IsActive && t.TetherId is 194 or 195 or 196), Is.False);
        while (scenario.Encounter.Time < 28.5f) Frame();
        var tethers = game.World.Children.OfType<SimTether>().Where(t => t.IsActive && t.TetherId is 194 or 195 or 196).ToArray();
        Assert.That(tethers.Length, Is.EqualTo(6));
        Assert.That(tethers.Count(t => t.B is SimEnemy { BNpcBaseId: 0x3144 }), Is.EqualTo(3));
        Assert.That(tethers.Count(t => t.B is SimEnemy { BNpcBaseId: 0x3145 }), Is.EqualTo(3));
        foreach (var tether in tethers)
        {
            var stretched = Rules.WyrmsbreathRules.Stretched(new(tether.A!.Position.X, tether.A.Position.Z), new(tether.B!.Position.X, tether.B.Position.Z));
            Assert.That(tether.TetherId, Is.EqualTo(stretched ? ((SimEnemy)tether.B).BNpcBaseId == 0x3144 ? 194 : 195 : 196));
        }
        if (jump)
        {
            game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, 1)); Frame();
            for (var i = 0; i < 400; i++) Frame();
            Assert.That(tethers.All(t => !t.IsActive), Is.True);
            Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "ability" && row["id"] is "27958" or "27959"), Is.False);
            return;
        }
        foreach (var (slot, point) in DsrWyrmsbreathRoles.Plan(scenario.Encounter))
            game.World.Party.Get(slot)!.SetPosition(new Vector3(point.X, 0, point.Y));
        while (scenario.Encounter.Time < 36) Frame();
        Assert.That(tethers.All(t => !t.IsActive), Is.True);
        var cues = scenario.Encounter.Cues.Where(c => c.Kind == "Resolve" && c.ActionId is 27958 or 27959).ToArray();
        Assert.That(cues.Length, Is.EqualTo(6));
        foreach (var cue in cues)
        {
            Assert.That(cue.ResolvedHitSlots.Length, Is.EqualTo(2));
            var primary = game.World.Party.Get(cue.TargetSlot)!.EntityId.ToString("X8");
            var release = fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == cue.ActionId.ToString() && row["targets"].Split(' ')[0] == primary);
            Assert.That(release["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                Is.EquivalentTo(cue.ResolvedHitSlots.Select(slot => game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
        }
    }
}
