using AnoMech.Core.Combat;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelAction? DsrDragoonChoice(CombatJobModelBridge model, string phase, double? swordIn = null,
        Func<CombatJobModelAction, bool>? held = null, string? refused = null, bool future = true,
        bool travel = false, double movementIn = double.MaxValue, float raidLeft = 0)
    {
        model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase, RaidBuffsLeft: raidLeft));
        return CombatDragoon90Rotation.Select(model, target, id => P1Metadata(model, id),
            a => a.Key != refused && (a.Kind == "ability" || a.Ready),
            a => future && P1LifeFutureGeometry(model, a, target), a => held?.Invoke(a) == true,
            false, travel, DragonsongCombatWindows.ForDragoon(phase, swordIn, movementIn));
    }

    [TestCase("P2", "FANG_AND_CLAW")]
    [TestCase("P3", "WHEELING_THRUST")]
    public void DsrDragoonSpendsFullFocusBeforeRaidenWithoutReplacingReadyGcd(string phase, string fourth)
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        ushort sequence = 1;
        void Weapon(string key)
        {
            P1LifeInput(model, key, sequence++);
            model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        }
        foreach (var first in new[] { "TRUE_THRUST", "RAIDEN_THRUST" })
        {
            Weapon(first); Weapon("VORPAL_THRUST"); Weapon("HEAVENS_THRUST");
            Weapon("FANG_AND_CLAW"); Weapon("DRAKESBANE");
        }
        Weapon("RAIDEN_THRUST");
        var chaos = fourth == "WHEELING_THRUST";
        Weapon(chaos ? "DISEMBOWEL" : "VORPAL_THRUST");
        Weapon(chaos ? "CHAOTIC_SPRING" : "HEAVENS_THRUST");
        P1LifeInput(model, fourth, sequence++);
        model.Advance(.85, false);
        bool Held(CombatJobModelAction a) => a.Kind == "ability" && a.Key is not ("HIGH_JUMP" or "WYRMWIND_THRUST");
        Assert.That(model.Resource("FIRSTMINDS_FOCUS"), Is.EqualTo(2));
        Assert.That(DsrDragoonChoice(model, phase, held: Held)?.Key, Is.EqualTo("WYRMWIND_THRUST"));
        Assert.That(DsrDragoonChoice(model, phase, held: Held, refused: "WYRMWIND_THRUST")?.Key, Is.EqualTo("HIGH_JUMP"));
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        Assert.That(DsrDragoonChoice(model, phase, held: Held)?.Key, Is.EqualTo("DRAKESBANE"));
        P1LifeInput(model, "DRAKESBANE", sequence++);
        model.Advance(.85, false);
        Assert.That(DsrDragoonChoice(model, phase, held: Held)?.Key, Is.EqualTo("WYRMWIND_THRUST"));
        P1LifeInput(model, "WYRMWIND_THRUST", sequence++);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        Assert.That(DsrDragoonChoice(model, phase, held: Held)?.Key, Is.EqualTo("RAIDEN_THRUST"));
        P1LifeInput(model, "RAIDEN_THRUST", sequence);
        Assert.That(model.Resource("FIRSTMINDS_FOCUS"), Is.EqualTo(1));
    }

    [TestCase("P7", 5.1, true, "VORPAL_THRUST")]
    [TestCase("P7", 6.5, true, "VORPAL_THRUST")]
    [TestCase("P7", 3.1, true, "DISEMBOWEL")]
    [TestCase("P7", 8.0, true, "DISEMBOWEL")]
    [TestCase("P7", 5.1, false, "DISEMBOWEL")]
    [TestCase("P6", 5.1, true, "DISEMBOWEL")]
    public void DsrDragoonSwordChangesOnlyTheCoveredComboFork(string phase, double left, bool power, string expected)
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        ushort sequence = 1;
        if (power)
        {
            P1LifeInput(model, "TRUE_THRUST", sequence++);
            model.Advance(P1OriginalGcdRemaining(model) + .001, false);
            P1LifeInput(model, "DISEMBOWEL", sequence++);
            model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        }
        P1LifeInput(model, "TRUE_THRUST", sequence++);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        Assert.That(DsrDragoonChoice(model, phase)?.Key, Is.EqualTo("DISEMBOWEL"));
        Assert.That(DsrDragoonChoice(model, phase, left, refused: "VORPAL_THRUST")?.Key, Is.EqualTo("DISEMBOWEL"));
        Assert.That(DsrDragoonChoice(model, phase, left, a => a.Key == "VORPAL_THRUST")?.Key, Is.EqualTo("DISEMBOWEL"));
        Assert.That(DsrDragoonChoice(model, phase, left)?.Key, Is.EqualTo(expected));
        P1LifeInput(model, expected, sequence);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        Assert.That(DsrDragoonChoice(model, phase, 4)?.Key,
            Is.EqualTo(expected == "VORPAL_THRUST" ? "HEAVENS_THRUST" : "CHAOTIC_SPRING"));
        Assert.That(CombatDragoon90Rotation.DirectFinish(5.1, 2.5, 5.0), Is.False);
    }

    [TestCase("HEAVENS_THRUST")]
    [TestCase("DRAKESBANE")]
    public void DsrDragoonSwordUsesSingleSurgeOnlyForReachableFinisher(string next)
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        PrepareP1LifeNext(model, "HEAVENS_THRUST");
        P1LifeInput(model, "LIFE_SURGE", 50);
        ushort sequence = 51;
        void Follow(string key)
        {
            model.Advance(P1OriginalGcdRemaining(model) + .001, false);
            P1LifeInput(model, key, sequence++);
        }
        Follow("HEAVENS_THRUST"); Follow("FANG_AND_CLAW");
        if (next == "HEAVENS_THRUST") { Follow("DRAKESBANE"); Follow("RAIDEN_THRUST"); Follow("VORPAL_THRUST"); }
        model.Advance(.85, false);
        bool Held(CombatJobModelAction a) => a.Kind == "ability" && a.Key != "LIFE_SURGE";
        Assert.That(P1LifeCooldown(model).GetProperty("stacks").GetInt32(), Is.EqualTo(1));
        Assert.That(DsrDragoonChoice(model, "P7", held: Held), Is.Null);
        Assert.That(DsrDragoonChoice(model, "P7", 1.8, Held), Is.Null);
        Assert.That(DsrDragoonChoice(model, "P7", 4, Held, future: false), Is.Null);
        Assert.That(DsrDragoonChoice(model, "P7", 4, Held, refused: "LIFE_SURGE"), Is.Null);
        Assert.That(DsrDragoonChoice(model, "P7", 4, Held)?.Key, Is.EqualTo("LIFE_SURGE"));
        model.Advance(P1OriginalGcdRemaining(model) - .73, false);
        Assert.That(DsrDragoonChoice(model, "P7", 4, Held), Is.Null);
        model.Advance(P1OriginalGcdRemaining(model) + .001, false);
        Assert.That(DsrDragoonChoice(model, "P7", 4, Held)?.Key, Is.EqualTo(next));
    }

    [TestCase(1.6, .9, 20, "STARDIVER")]
    [TestCase(1.1, .9, 20, null)]
    [TestCase(1.1, 16, 20, "STARDIVER")]
    [TestCase(1.1, .9, 3, "STARDIVER")]
    [TestCase(.8, 16, 20, null)]
    public void DsrDragoonStardiverProtectsGcdUnlessWindowClosing(double remaining, double elapsed, double travelIn, string? expected)
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        P1LifeInput(model, "GEIRSKOGUL", 1);
        model.Advance(elapsed, false);
        P1LifeInput(model, "TRUE_THRUST", 2);
        model.Advance(P1OriginalGcdRemaining(model) - remaining, false);
        bool Held(CombatJobModelAction a) => a.Kind == "ability" && a.Key != "STARDIVER";
        Assert.That(DsrDragoonChoice(model, "P7", held: Held, movementIn: travelIn)?.Key, Is.EqualTo(expected));
        Assert.That(DsrDragoonChoice(model, "P7", held: Held, travel: true), Is.Null);
        Assert.That(DsrDragoonChoice(model, "P6", held: Held)?.Key, Is.EqualTo(remaining >= .95 ? "STARDIVER" : null));
    }

    [Test]
    public void DsrDragoonUsesLongLockBeforeNastrondOnlyWhenAdmitted()
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        P1LifeInput(model, "GEIRSKOGUL", 1);
        model.Advance(.9, false);
        P1LifeInput(model, "TRUE_THRUST", 2);
        model.Advance(P1OriginalGcdRemaining(model) - 1.6, false);
        bool Held(CombatJobModelAction a) => a.Kind == "ability" && a.Key is not ("STARDIVER" or "NASTROND");
        Assert.That(DsrDragoonChoice(model, "P7", held: Held)?.Key, Is.EqualTo("STARDIVER"));
        Assert.That(DsrDragoonChoice(model, "P7", held: Held, refused: "STARDIVER")?.Key, Is.EqualTo("NASTROND"));
        model.Advance(.5, false);
        Assert.That(DsrDragoonChoice(model, "P7", held: Held)?.Key, Is.EqualTo("NASTROND"));
    }

    [TestCase("P4.5")][TestCase("P5")]
    public void DsrDragoonDragonfireHonorsTravelAndReservations(string phase)
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        P1LifeInput(model, "TRUE_THRUST", 1);
        model.Advance(.85, false);
        bool Held(CombatJobModelAction a) => a.Kind == "ability" && a.Key is not ("HIGH_JUMP" or "DRAGONFIRE_DIVE");
        Assert.That(DsrDragoonChoice(model, phase, held: Held)?.Key, Is.EqualTo("DRAGONFIRE_DIVE"));
        Assert.That(DsrDragoonChoice(model, phase, held: a => Held(a) || a.Key == "DRAGONFIRE_DIVE")?.Key, Is.EqualTo("HIGH_JUMP"));
        Assert.That(DsrDragoonChoice(model, phase, held: Held, travel: true), Is.Null);
    }

    [Test]
    public void DsrDragoonDragonfireWaitsOnlyInsideSafeLanceWindow()
    {
        var model = P1LifeSurgeModel(new ObserveTransport(transport));
        P1LifeInput(model, "LANCE_CHARGE", 1);
        model.Advance(30, false);
        model.Advance(27.5, false);
        P1LifeInput(model, "TRUE_THRUST", 2);
        model.Advance(.85, false);
        bool Held(CombatJobModelAction a) => a.Kind == "ability" && a.Key != "DRAGONFIRE_DIVE";
        Assert.That(DsrDragoonChoice(model, "P7", held: Held, raidLeft: 10), Is.Null);
        Assert.That(DsrDragoonChoice(model, "P7", held: Held, raidLeft: 3)?.Key, Is.EqualTo("DRAGONFIRE_DIVE"));
        Assert.That(DsrDragoonChoice(model, "P7", held: Held, raidLeft: 10, movementIn: 4)?.Key, Is.EqualTo("DRAGONFIRE_DIVE"));
        Assert.That(DsrDragoonChoice(model, "P7", 5, Held, raidLeft: 10)?.Key, Is.EqualTo("DRAGONFIRE_DIVE"));
    }
}
