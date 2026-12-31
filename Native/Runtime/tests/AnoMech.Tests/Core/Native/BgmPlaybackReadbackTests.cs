using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Sound;

namespace AnoMech.Tests;

public sealed unsafe class BgmPlaybackReadbackTests
{
    [Test]
    public void ContentSceneIsSelectedByItsNativeIdRatherThanVectorIndexOrRequestedId()
    {
        BGMSystem system = default;
        var scenes = stackalloc BGMSystem.Scene[4];
        scenes[0] = new() { SceneId = 11, BgmId = 41, PlayingBgmId = 42 };
        scenes[1] = new() { SceneId = 3, BgmId = 920, PlayingBgmId = 921, PreviousBgmId = 924,
            PlayState = BGMSystem.PlayState.Playing, InitialVolume = .4f };
        scenes[2] = new() { SceneId = 1, BgmId = 88 };
        scenes[3] = new() { SceneId = 0, BgmId = 99 };
        system.NumScenes = 4; system.Scenes.First = scenes; system.Scenes.Last = system.Scenes.End = scenes + 4;
        var snapshot = Bgm.ReadNativePlaybackState(&system);
        Assert.That(snapshot.Available, Is.True);
        Assert.That(snapshot.Error, Is.Null);
        Assert.That(snapshot.VectorCount, Is.EqualTo(4));
        Assert.That(snapshot.ContentScene, Is.EqualTo(new Bgm.NativeSceneState(3, 920, 921, 924, "Playing", .4f)));
        Assert.That(scenes[1].BgmId, Is.EqualTo(920));
        Assert.That(scenes[1].PlayingBgmId, Is.EqualTo(921), "Reading must neither copy the request into playing state nor submit it again.");
    }

    [Test]
    public void UnavailableSystemAndAbsentSceneAreReportedWithoutInventingPlayback()
    {
        Assert.That(Bgm.ReadNativePlaybackState(null).Available, Is.False);
        BGMSystem system = default;
        var snapshot = Bgm.ReadNativePlaybackState(&system);
        Assert.That(snapshot.Available, Is.True);
        Assert.That(snapshot.Error, Is.EqualTo("Native Content scene missing"));
        Assert.That(snapshot.ContentScene, Is.Null);
    }

    [Test]
    public void DuplicateContentScenesRemainAnErrorAndNonFiniteVolumeRemainsUnknown()
    {
        BGMSystem system = default;
        var scenes = stackalloc BGMSystem.Scene[2];
        scenes[0] = scenes[1] = new() { SceneId = 3, InitialVolume = float.NaN };
        system.NumScenes = 2; system.Scenes.First = scenes; system.Scenes.Last = system.Scenes.End = scenes + 2;
        Assert.That(Bgm.ReadNativePlaybackState(&system).Error, Is.EqualTo("Duplicate native Content scene"));
        system.Scenes.Last = scenes + 1;
        Assert.That(Bgm.ReadNativePlaybackState(&system).ContentScene!.InitialVolume, Is.Null);
        Assert.That(Bgm.ReadNativePlaybackState(&system).Error, Is.EqualTo("Non-finite native Content scene initial volume"));
    }

    private static void SetBackgroundFlag(ref SoundManager sound, bool value)
    {
        // This is the shared field name in the two supported host SDKs.
#pragma warning disable CS0618
        sound.PlaySoundsWhenWindowInactive = value;
#pragma warning restore CS0618
    }

    [TestCase("music")] [TestCase("master")] [TestCase("active")]
    [TestCase("disabled")] [TestCase("master-mute")] [TestCase("background")]
    public void ZeroVolumeConditionsAreReadFromActualNativeSoundFields(string reason)
    {
        SoundManager sound = default;
        sound.MasterVolume = reason == "master" ? 0 : .7f;
        sound.ActiveVolume = reason == "active" ? 0 : .3f;
        sound.Disabled = reason == "disabled";
        sound.IsSndMaster = reason == "master-mute";
        sound.WindowInactive = reason == "background";
        SetBackgroundFlag(ref sound, reason != "background");
        var snapshot = Bgm.ReadSoundPlaybackState(&sound, reason == "music" ? 0 : 1, null);
        Assert.That(snapshot.Available, Is.True);
        Assert.That(snapshot.Error, Is.Null);
        Assert.That(snapshot.ZeroVolumeReasons, Has.Count.EqualTo(1));
        Assert.That(snapshot.ZeroVolumeReasons.Single(), Is.EqualTo(reason switch {
            "music" => "Effective music bus volume is zero", "master" => "Master volume is zero",
            "active" => "Active volume is zero", "disabled" => "SoundManager disabled",
            "master-mute" => "Master muted", _ => "Background playback disabled" }));
        Assert.That(sound.MasterVolume, Is.EqualTo(reason == "master" ? 0 : .7f));
        Assert.That(sound.ActiveVolume, Is.EqualTo(reason == "active" ? 0 : .3f));
        Assert.That(sound.WindowInactive, Is.EqualTo(reason == "background"));
    }

    [Test]
    public void MissingOrFailedVolumeReadRemainsUnknownAndDoesNotFallBackToFullVolume()
    {
        Assert.That(Bgm.ReadSoundPlaybackState(null, null, null).Error, Is.EqualTo("SoundManager unavailable"));
        SoundManager sound = default;
        sound.MasterVolume = sound.ActiveVolume = 1;
        var missing = Bgm.ReadSoundPlaybackState(&sound, null, "Music getter unavailable");
        Assert.That(missing.EffectiveMusicVolume, Is.Null);
        Assert.That(missing.CalculatedMusicVolume, Is.Null);
        Assert.That(missing.Error, Is.EqualTo("Music getter unavailable"));
        Assert.That(Bgm.ReadSoundPlaybackState(&sound, float.NaN, null).Error, Is.EqualTo("Non-finite effective music volume"));
    }

    [Test]
    public void NonMutedVolumeReadsTheExistingMusicMixWithoutChangingSettings()
    {
        SoundManager sound = default;
        sound.MasterVolume = .7f;
        sound.ActiveVolume = .3f;
        SetBackgroundFlag(ref sound, true);
        var snapshot = Bgm.ReadSoundPlaybackState(&sound, .5f, null);
        Assert.That(snapshot.CalculatedMusicVolume, Is.EqualTo(.105f).Within(.00001f));
        Assert.That(snapshot.ZeroVolumeReasons, Is.Empty);
        Assert.That(sound.MasterVolume, Is.EqualTo(.7f));
        Assert.That(sound.ActiveVolume, Is.EqualTo(.3f));
    }
}
