using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed class PlayerMovementArrivalTests
{
    [TestCase(1f / 60f)][TestCase(.1f)][TestCase(.3f)][TestCase(1f)]
    public void PreciseApproachConvergesAndReleasesWithoutSnapping(float frame)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => 0));
        var old = DebugBotControl.Enabled;
        DebugBotControl.Enabled = true;
        var player = new SimPlayer(new Coordinates(() => Vector3.Zero), ObstacleField.Empty);
        try
        {
            var before = player.Position;
            var destination = before + new Vector3(2.3f, 0, -.7f);
            player.MovePreciselyTo(destination, 6.5f);
            player.Tick(frame);
            Assert.That(player.Position, Is.EqualTo(before), "An input request must not teleport the native character");
            for (var i = 0; i < 12f / frame && player.MoveDestination != null; i++)
                fake.Frame(frame, player.Tick);
            Assert.That(Vector3.Distance(player.Position, destination), Is.LessThanOrEqualTo(.051f));
            Assert.That(player.MoveDestination, Is.Null);
            Assert.That(fake.PlayerInput.SteerDirection, Is.Null);
            Assert.That(fake.PlayerInput.SteerDestination, Is.Null);
        }
        finally { player.StopMoving(); DebugBotControl.Enabled = old; }
    }

    [Test]
    public void DisablingPlayerAiReleasesAnActivePreciseApproach()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => 0));
        var old = DebugBotControl.Enabled;
        DebugBotControl.Enabled = true;
        var player = new SimPlayer(new Coordinates(() => Vector3.Zero), ObstacleField.Empty);
        try
        {
            player.MovePreciselyTo(player.Position + new Vector3(.3f, 0, .2f));
            player.Tick(.1f);
            Assert.That(fake.PlayerInput.SteerDestination, Is.Not.Null);
            DebugBotControl.Enabled = false;
            player.Tick(.1f);
            Assert.That(fake.PlayerInput.SteerDestination, Is.Null);
            Assert.That(player.MoveDestination, Is.Null);
        }
        finally { player.StopMoving(); DebugBotControl.Enabled = old; }
    }

    [TestCase(0f)][TestCase(.3f)][TestCase(1f)]
    public void ALongOrZeroFrameCannotCompleteAnUntravelledNativeMove(float delta)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Game),game);
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>0));
        var old=DebugBotControl.Enabled;DebugBotControl.Enabled=true;
        var player=new SimPlayer(new Coordinates(()=>Vector3.Zero),ObstacleField.Empty);
        try
        {
            var before=player.Position;var destination=before+new Vector3(2,0,0);
            player.MoveTo(destination,speed:8.3f);player.Tick(delta);
            Assert.That(player.Position,Is.EqualTo(before));
            Assert.That(player.MoveDestination,Is.EqualTo(destination));
            if(delta>0)Assert.That(fake.PlayerInput.SteerDirection,Is.Not.Null);
        }
        finally{player.StopMoving();DebugBotControl.Enabled=old;}
    }

    [Test]
    public void ActualNativePositionWithinArrivalRangeReleasesTheInput()
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Game),game);
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>0));
        var old=DebugBotControl.Enabled;DebugBotControl.Enabled=true;
        var player=new SimPlayer(new Coordinates(()=>Vector3.Zero),ObstacleField.Empty);
        try
        {
            var destination=player.Position+new Vector3(2,0,0);
            player.MoveTo(destination,speed:8.3f);player.Tick(.05f);
            Assert.That(fake.PlayerInput.SteerDirection,Is.Not.Null);
            fake.BattleCharas.Player.Position=destination-new Vector3(.1f,0,0);
            player.Tick(.05f);
            Assert.That(player.MoveDestination,Is.Null);
            Assert.That(fake.PlayerInput.SteerDirection,Is.Null);
        }
        finally{player.StopMoving();DebugBotControl.Enabled=old;}
    }
}
