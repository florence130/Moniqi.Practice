using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using System.Reflection;
using System.Text.Json;

namespace AnoMech.Tests;

public sealed partial class CombatDsrLeyLinesTests
{
    private bool NativeBlmStatus(ushort status) => caster.Proxy is ICombatStatusReadback read &&
        read.ReadCombatStatuses()?.Any(s => s.StatusId == status && s.SourceEntityId == caster.EntityId) == true;
    private string NativeBlmDiagnostic(CombatJobModelBridge model)
    {
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
        var selected = (CombatJobNativeData?)typeof(CombatJobModelBridge).GetField("nativeData", fields)!.GetValue(model);
        return JsonSerializer.Serialize(new { Caster = caster.EntityId, Source = source.EntityId, selected?.BossModBlmStatusProfile,
            Logical = caster.ActiveStatuses.Select(s => new { s.StatusId, s.SourceObject.Id, s.RemainingTime }),
            Native = (caster.Proxy as ICombatStatusReadback)?.ReadCombatStatuses(),
            Resources = model.Snapshot.GetProperty("resources").EnumerateArray().Where(r =>
                new[] { "THUNDERHEAD", "FIRESTARTER", "SWIFTCAST", "TRIPLECAST" }.Contains(r.GetProperty("key").GetString())),
            Confirmed = typeof(CombatJobModelBridge).GetField("confirmedInputs", fields)!.GetValue(model),
            Pending = typeof(CombatJobModelBridge).GetField("pendingInputs", fields)!.GetValue(model) });
    }

    [TestCase(false)] [TestCase(true)]
    public void ConfirmedOriginalFireThreeProjectsUntimedThunderheadOnlyForSelectedBlm90(bool selected)
    {
        var model = Model(selection: selected ? CombatDsrLeyLinesRules.Profile90 : null);
        var enemy = game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile);
        Assert.That(owned.TryBind(enemy, out var target), Is.True);
        Assert.That(model.Press("FIRE_III", "native-fire3", [target!], deferNative: true), Is.True);
        Step(model, 4.5);
        Assert.That(model.Resource("THUNDERHEAD"), Is.EqualTo(1));
        Assert.That(NativeBlmStatus(3870), Is.False, "A predicted grant cannot pass the native Thunder gate.");
        Assert.That(model.CompleteInput("native-fire3"), Is.True);
        fake.Frame(0, game.World.Tick);
        Assert.That(NativeBlmStatus(3870), Is.EqualTo(selected), NativeBlmDiagnostic(model));
        Assert.That(data.Status("BLM", "THUNDERHEAD"), Is.Null, "The shared metadata remains untouched.");
        if (!selected) return;
        var proc = caster.FindStatus(3870, caster.GameObjectId)!;
        Assert.That(proc.IsActive, Is.True);
        Assert.That(proc.RemainingTime, Is.Zero, "The original proc has no timer.");
        Step(model, 35);
        Assert.That(NativeBlmStatus(3870), Is.True);
        Assert.That(ReferenceEquals(proc, caster.FindStatus(3870, caster.GameObjectId)), Is.True);
        Assert.That(model.Press("THUNDER_III", "native-thunder3", [target!], deferNative: true), Is.True);
        Assert.That(model.CompleteInput("native-thunder3"), Is.True);
        fake.Frame(0, game.World.Tick);
        Assert.That(model.Resource("THUNDERHEAD"), Is.Zero);
        Assert.That(NativeBlmStatus(3870), Is.False);
    }

    [TestCase("SWIFTCAST", (ushort)167)] [TestCase("TRIPLECAST", (ushort)1211)]
    public void ConfirmedOriginalInstantBuffReachesNativeAdmissionAndExpiresWithTheSource(string key, ushort status)
    {
        var model = Model();
        Assert.That(model.Press(key, "native-instant", [source], true, true), Is.True);
        Step(model, .2);
        Assert.That(NativeBlmStatus(status), Is.False);
        Assert.That(model.CompleteInput("native-instant"), Is.True);
        fake.Frame(0, game.World.Tick);
        Assert.That(NativeBlmStatus(status), Is.True, NativeBlmDiagnostic(model));
        Assert.That(caster.FindStatus(status, caster.GameObjectId)!.RemainingTime, Is.GreaterThan(0));
        Step(model, 20);
        Assert.That(NativeBlmStatus(status), Is.False);
    }

    [TestCase("SWIFTCAST", (ushort)167, 1)]
    [TestCase("TRIPLECAST", (ushort)1211, 3)]
    public void EquippedBlackMage100SpendsOnlyConfirmedInstants(string key, ushort status, int charges)
    {
        var model = Model(CombatDsrLeyLinesRules.Profile100, 100, local: true, rotation: CombatJobActionPolicy.BlackMage100);
        var enemy = game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile);
        Assert.That(owned.TryBind(enemy, out var target), Is.True);
        Assert.That(model.Press(key, "grant-instant", [source], true, true, nativeSequence: 51), Is.True);
        Step(model, 1);
        Assert.That(NativeBlmStatus(status), Is.False);
        Assert.That(model.CompleteInput("grant-instant"), Is.True);
        for (int remaining = charges; remaining > 0; remaining--)
        {
            fake.Frame(0, game.World.Tick);
            Assert.That(NativeBlmStatus(status), Is.True);
            Assert.That(caster.FindStatus(status, caster.GameObjectId)!.Stacks, Is.EqualTo(remaining));
            Assert.That(Fire(model).CastSeconds, Is.Zero);
            var sequence = $"instant-fire-{remaining}";
            Assert.That(model.Press("FIRE", sequence, [target!], deferNative: true, nativeSequence: (ushort)(52 + charges - remaining)), Is.True);
            Assert.That(model.CompleteInput(sequence), Is.True);
            Step(model, 2.6);
        }
        Assert.That(NativeBlmStatus(status), Is.False);
        Assert.That(Fire(model).CastSeconds, Is.Positive);
    }

    [TestCase(70)] [TestCase(80)] [TestCase(100)]
    public void BossModNativeStateRejectsUnselectedLevels(int level) => Assert.Throws<InvalidOperationException>(() =>
        data.WithBossModBlm90("BLM", level, CombatBossModBlm90.NativeStateProfile90));

    [Test]
    public void OriginalParadoxProjectsItsConfirmedFirestarterForNativeFireThree()
    {
        var model = Model();
        var enemy = game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile);
        owned.TryBind(enemy, out var target);
        Assert.That(model.Press("FIRE_III", "fire3", [target!], deferNative: true), Is.True);
        Step(model, 4.5); Assert.That(model.CompleteInput("fire3"), Is.True);
        Assert.That(model.Press("MANAFONT", "font", [source], true, true), Is.True);
        Assert.That(model.CompleteInput("font"), Is.True); Step(model, 1);
        Assert.That(model.Press("PARADOX", "para", [target!], deferNative: true), Is.True);
        Step(model, 1); Assert.That(model.CompleteInput("para"), Is.True); fake.Frame(0, game.World.Tick);
        Assert.That(model.Resource("FIRESTARTER"), Is.EqualTo(1));
        Assert.That(NativeBlmStatus(165), Is.True, NativeBlmDiagnostic(model));
        Assert.That(caster.FindStatus(165, caster.GameObjectId)!.RemainingTime, Is.Zero);
    }

    [Test]
    public void OriginalAmplifierKeepsPolyglotInTheGaugeWithoutProjectingThePvpStatus()
    {
        var model = Model();
        var enemy = game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile);
        owned.TryBind(enemy, out var target);
        Assert.That(model.Press("FIRE_III", "fire3", [target!], deferNative: true), Is.True);
        Step(model, 4.5); Assert.That(model.CompleteInput("fire3"), Is.True);
        Assert.That(model.Press("AMPLIFIER", "amp", [source], true, true), Is.True);
        Assert.That(model.CompleteInput("amp"), Is.True); Step(model, 1.2);
        Assert.That(model.Resource("POLYGLOT"), Is.GreaterThanOrEqualTo(1));
        Assert.That(NativeBlmStatus(3169), Is.False);
        Assert.That(data.Status("BLM", "POLYGLOT"), Is.EqualTo(3169));
    }

    [Test]
    public void ConfirmedBossModSwiftcastProjectsDuringAnEarlierUnconfirmedThunderInput()
    {
        var model = Model();
        var enemy = game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile);
        owned.TryBind(enemy, out var target);
        Assert.That(model.Press("FIRE_III", "fire3", [target!], deferNative: true), Is.True);
        Step(model, 4.5); Assert.That(model.CompleteInput("fire3"), Is.True);
        Assert.That(model.Press("THUNDER_III", "thunder", [target!], deferNative: true), Is.True);
        Step(model, .7);
        Assert.That(model.Press("SWIFTCAST", "swift", [source], true, true), Is.True);
        Assert.That(model.CompleteInput("swift"), Is.True); fake.Frame(0, game.World.Tick);
        Assert.That(NativeBlmStatus(167), Is.True, NativeBlmDiagnostic(model));
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == 153), Is.False,
            "The earlier Thunder input has not been acknowledged by the confirmed ability.");
        Step(model, .4); Assert.That(model.CompleteInput("thunder"), Is.True);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 153), Is.EqualTo(1));
    }
}
