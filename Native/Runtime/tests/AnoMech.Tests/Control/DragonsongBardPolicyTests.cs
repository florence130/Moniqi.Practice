using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private CombatJobModelAction? BardOffense()
    {
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        owned.TryBind(boss, out var enemy);
        return (CombatJobModelAction?)typeof(ClientCombatRuntime).GetMethod("SelectNpcOffense", Private)!
            .Invoke(runtime, [source, preset, bridge, enemy, true]);
    }

    // Outside P1 the bard weaves GCD-first: a song is chosen in the window after a GCD, not over a ready GCD.
    private CombatJobModelAction? BardWeaveOffense()
    {
        if (CombatDragonsongP1Offense.GcdRemaining(bridge) == 0)
        {
            owned.TryBind(boss, out var enemy);
            var sequence = Guid.NewGuid().ToString("N");
            Assert.That(bridge.Press("BURST_SHOT", sequence, [enemy!], false, true), Is.True);
            Assert.That(bridge.CompleteInput(sequence), Is.True);
            Step(.7);
        }
        return BardOffense();
    }

    private void PlaySong(string key)
    {
        var sequence = Guid.NewGuid().ToString("N");
        Assert.That(bridge.Press(key, sequence, [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput(sequence), Is.True);
        Step(1);
        Assert.That(bridge.Resource(key), Is.EqualTo(1));
    }

    private void StartBardInCombat()
    {
        Start("BRD");
        owned.TryBind(boss, out var enemy);
        Assert.That(bridge.Press("BURST_SHOT", "bard-pull", [enemy!], false, true), Is.True);
        Assert.That(bridge.CompleteInput("bard-pull"), Is.True);
        Step(2.5);
    }

    [Test]
    public void SelectedBardDoesNotImmediatelyOverwriteItsLiveMinuetWithAnotherSong()
    {
        StartBardInCombat();
        Assert.That(BardWeaveOffense()!.Key, Is.EqualTo("WANDERERS_MINUET"));
        PlaySong("WANDERERS_MINUET");
        Assert.That(BardOffense()?.Key, Is.Not.AnyOf("MAGES_BALLAD", "ARMYS_PAEON"));
        Assert.That(bridge.Resource("WANDERERS_MINUET"), Is.EqualTo(1));
    }

    [Test]
    public void SelectedBardKeepsBalladThenReturnsFromPaeonWhenMinuetActuallyRecovers()
    {
        StartBardInCombat();
        PlaySong("WANDERERS_MINUET");
        Step(44.1);
        Assert.That(BardWeaveOffense()!.Key, Is.EqualTo("MAGES_BALLAD"));
        PlaySong("MAGES_BALLAD");
        Assert.That(BardOffense()?.Key, Is.Not.AnyOf("WANDERERS_MINUET", "ARMYS_PAEON"));
        Step(44.1);
        Assert.That(BardWeaveOffense()!.Key, Is.EqualTo("ARMYS_PAEON"));
        PlaySong("ARMYS_PAEON");
        Assert.That(BardOffense()?.Key, Is.Not.AnyOf("WANDERERS_MINUET", "MAGES_BALLAD"));
        Step(29.2);
        Assert.That(bridge.Resource("ARMYS_PAEON"), Is.EqualTo(1));
        Assert.That(BardWeaveOffense()!.Key, Is.EqualTo("WANDERERS_MINUET"));
        PlaySong("WANDERERS_MINUET");
        Assert.That(bridge.Resource("ARMYS_PAEON"), Is.Zero);
    }

    [Test]
    public void SelectedBardUsesTheSameSongPolicyThroughActualSupportAndOffenseExecution()
    {
        Start("BRD");
        var rotation = new NinjaRotationResolver(this);
        combat = new DragonsongPartyCombat(rotation);
        combat.Update(game.World);
        var tickModels = typeof(ClientCombatRuntime).GetMethod("TickModels", Private)!;
        for (var i = 0; i < 2600; i++)
        {
            fake.Frame(.05f, game.Tick);
            tickModels.Invoke(runtime, [(double)game.World.Events.Elapsed]);
            combat.Update(game.World);
        }
        var songs = rotation.Began.Where(row => row.Key is "WANDERERS_MINUET" or "MAGES_BALLAD" or "ARMYS_PAEON").ToArray();
        Assert.That(songs.Select(row => row.Key), Is.EqualTo(new[] { "WANDERERS_MINUET", "MAGES_BALLAD", "ARMYS_PAEON", "WANDERERS_MINUET" }),
            string.Join(", ", songs.Select(row => $"{row.Key} at {row.Time:F2} (model {row.ModelTime:F2})")));
        Assert.That(songs[1].Time - songs[0].Time, Is.InRange(44.8f, 47f));
        Assert.That(songs[2].Time - songs[1].Time, Is.InRange(44.8f, 47f));
        Assert.That(songs[3].Time - songs[0].Time, Is.InRange(119.9f, 123f));
        Assert.That(rotation.Completed, Is.GreaterThan(40));
    }

    [Test]
    public void BardSongSelectionIsReadOnlyAndTheOriginalUnselectedPolicyRemainsAvailable()
    {
        StartBardInCombat();
        PlaySong("WANDERERS_MINUET");
        var before = bridge.Snapshot.GetRawText();
        for (var i = 0; i < 3; i++) BardOffense();
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
        owned.TryBind(boss, out var enemy);
        Assert.Throws<InvalidOperationException>(() => CombatBard90SongPolicy.Select("unselected", bridge, enemy!, bridge.NativeMetadata));
        game.World.Numbers = null;
        Assert.That(BardOffense()!.Key, Is.EqualTo("MAGES_BALLAD"));
    }

    [TestCase(70)][TestCase(80)][TestCase(100)]
    public void BardSongPolicyRejectsOtherLevelsWithoutReplacingTheirOriginalSelector(int level)
    {
        Start("BRD");
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        using var other = new CombatJobModelBridge(engine.Dispatch, owned, bridge.NativeMetadata, _ => { },
            "song-policy-level-" + level, "BRD", actor, preset!.Profile with { Level = level }, preset.Action.Formula);
        owned.TryBind(boss, out var enemy);
        Assert.Throws<InvalidOperationException>(() => CombatBard90SongPolicy.Select(CombatBard90SongPolicy.Profile90, other, enemy!, other.NativeMetadata));
        Assert.Throws<InvalidOperationException>(() => CombatBardSongPolicy.Select(CombatBardSongPolicy.Level100, other, enemy!, other.NativeMetadata));
        Assert.That(CombatJobActionPolicy.Select("BRD", other, enemy!, other.NativeMetadata), Is.Not.Null);
    }
}
