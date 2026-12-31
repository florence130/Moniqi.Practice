using System.Numerics;
using System.Reflection;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Motion;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

[NonParallelizable, Category("InstalledClientIntegration")]
public sealed class SkillMovementTimelineTests
{
    [Test]
    public void InstalledMovementTracksDriveSkillPosition()
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!Directory.Exists(path)) Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK to read the installed movement curves.");
        using var client = new Lumina.GameData(path!, new Lumina.LuminaOptions
        {
            DefaultExcelLanguage = Lumina.Data.Language.ChineseSimplified,
            PanicOnSheetChecksumMismatch = false,
        });
        var property = typeof(Plugin).GetProperty(nameof(Plugin.DataManager), BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = property.GetValue(null);
        var original = Natives.Data;
        try
        {
            DalamudServices.Install(nameof(Plugin.DataManager), new DragonsongSourcePlannedActionsTests.InstalledActionSheet(client));
            Natives.Data = new GameData();
            uint[] actions = [94,96,112,155,2262,7386,7419,7492,7493,7506,7515,16010,16461,16480,24295,
                24401,24402,24403,25753,25762,25777,25835,34646,34684,36926,36934,36951,37008];
            foreach (var action in actions)
            {
                var track = Natives.Data.Movement(action);
                Assert.That(track, Is.Not.Null, $"No installed track: {action}");
                Assert.That(Natives.Data.Movement(action), Is.SameAs(track));
                Assert.That((track!.Start, track.Length), Is.EqualTo(ForcedMove.Skill.Frames(action)), $"Window: {action}");
                var motion = Travel(action);
                Assert.That(motion.Position, Is.EqualTo(Vector3.Zero));
                var last = 0f;
                for (var i = 1; i <= 240; i++)
                {
                    var x = motion.Ahead(i / 120f).X;
                    Assert.That(x, Is.InRange(last - 1e-6f, 1f), $"{action} sample {i}");
                    last = x;
                }
                motion.Advance(2f);
                Assert.That(motion.Done && motion.Position == Vector3.UnitX, Is.True, $"Landing: {action}");
            }
            Check(155, 5, .03809024f);
            Check(7419, 10, .5613019f);
            Check(7386, 5, .02207695f);
            Check(7386, 10, 1);
            Check(7506, 6, .07225253f);
            Check(25753, 20, 0);
            Check(2262, 11, 0);
            Check(2262, 20, .9360991f);
            Check(112, 7, .18118f);
            Check(16461, 15, 1);
            Check(24402, 13, .5f);
            var actionsSheet = client.GetExcelSheet<Lumina.Excel.Sheets.Action>()
                ?? throw new AssertionException("The installed client has no action sheet.");
            var key = actionsSheet.GetRow(24402).AnimationEnd.Value.Key;
            var bytes = client.GetFile($"chara/action/{key}.tmb")!.Data;
            Assert.That(MovementTimeline.Read(bytes, false), Is.Not.Null);
            Assert.That(MovementTimeline.Read(bytes, true), Is.Not.Null);
            Assert.That(MovementTimeline.Read(bytes.AsSpan(0, bytes.Length - 1), true), Is.Null);
            var broken = bytes.ToArray();
            BitConverter.GetBytes(int.MaxValue).CopyTo(broken, 16);
            Assert.That(MovementTimeline.Read(broken, true), Is.Null);
        }
        finally
        {
            Natives.Data = original;
            property.SetValue(null, previous);
        }
    }

    private static Trajectory Travel(uint id) => new ForcedMove.Skill(new Placement(Vector3.UnitX, 0), id).Travel(Vector3.Zero);

    private static void Check(uint id, int frame, float expected)
        => Assert.That(Travel(id).Ahead(frame / 30f).X, Is.EqualTo(expected).Within(.00001f), $"{id} frame {frame}");
}
