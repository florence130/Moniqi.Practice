using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P3UltimateRelativity;

namespace AnoMech.Tests;

public sealed class FruOracleShadoweyeRecoveryTests
{
    [TestCase(3.99f, false)]
    [TestCase(4f, true)]
    [TestCase(7.23f, true)]
    [TestCase(7.24f, false)]
    [TestCase(41.75f, false)]
    public void RecoveryNeverOwnsTheAssignedApproachOrRelativity(float elapsed, bool expected) =>
        Assert.That(FruOracleSequence.CanRecoverOpeningMelee(elapsed), Is.EqualTo(expected));

    [TestCase(27, true)]
    [TestCase(42, true)]
    [TestCase(27, false)]
    public void LateTurnIsRecoveredOnlyWhileControlled(int job, bool automated)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = (byte)job;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            game.StartScenario(new(new FruP3UltimateRelativityScenario(), FruRecordedParty.Create(), 0, 0, 1079));
            void Until(float time)
            {
                for (int i = 0; i < 3000 && game.Events.Elapsed < time; i++) fake.Frame(.025f, game.Tick);
                Assert.That(game.Events.Elapsed, Is.GreaterThanOrEqualTo(time));
            }
            Until(51.3f);
            var player = game.World.Party.Player!;
            Assert.That(player.Role, Is.EqualTo(PartyRole.CasterDps));
            var outward = player.Rotation;
            player.ClearAiFacing();
            DebugBotControl.Enabled = automated;
            fake.BattleCharas.Player.Rotation = outward > 0 ? outward - MathF.PI : outward + MathF.PI;
            Until(51.68f);
            var difference = MathF.Abs(MathF.IEEERemainder(player.Rotation - outward, MathF.Tau));
            if (!automated)
            {
                Assert.That(difference, Is.GreaterThan(3f));
                Assert.That(player.HoldingAiFacing, Is.False);
                return;
            }
            Assert.That(difference, Is.LessThan(.02f));
            fake.BattleCharas.Player.Rotation = outward > 0 ? outward - MathF.PI : outward + MathF.PI;
            Until(51.8f);
            Assert.That(MathF.Abs(MathF.IEEERemainder(player.Rotation - outward, MathF.Tau)), Is.LessThan(.02f));
            Until(60f);
            Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
        }
        finally { DebugBotControl.Enabled = previous; }
    }
}
