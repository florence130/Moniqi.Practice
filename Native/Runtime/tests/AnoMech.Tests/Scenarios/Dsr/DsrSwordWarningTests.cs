using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrSwordWarningTests
{
    [TestCase(1, "3D953829568C69D48FC94D8F4ADEFFDDC91AE653C290C4808AABEA753575C40C", "28050,28050,28049,28049,28049,28050,28050,28050")]
    [TestCase(7, "22CE63F1FD1B38DC83ACFC52C96C85234110B2EB18039F8501236B6482B70581", "28050,28050,28049,28049,28050,28050,28050,28050")]
    [TestCase(19, "032D969139DF60872D2EC3CDE410824852092236F5E7A85ADDBCF64016BE8AD4", "28049,28050,28049,28049,28049,28050,28050,28049")]
    [TestCase(37, "2A91BD2740A2AAE071B613E957435213DA88C9440F18EFDE4ACFE108CD5B6FC2", "28049,28050,28050,28049,28050,28050,28050,28049")]
    [TestCase(73, "D3F7C1641E4AA85C42F8F84F8B13E17BDCB8017400AF7F46144832C613CFB5CB", "28050,28050,28049,28050,28050,28050,28050,28049")]
    public void EarlierWarningPreservesAllEightBranchesAndEveryInterleavedHazardFromPackage24(int seed, string expectedHash, string expectedBranches)
    {
        var e = new Rules.DsrEncounter(seed) { EnableNominalAutoAttacks = false, ProtectedPractice = true };
        e.SelectPhase(Rules.Phase.P7DragonKing); e.SetPaused(false);
        var seen = new HashSet<Rules.Hazard>(); var history = new List<Rules.Hazard>();
        for (var frame = 0; frame < 6000; frame++)
        {
            e.Advance(.05f);
            foreach (var hazard in e.Hazards) if (seen.Add(hazard)) history.Add(hazard);
        }
        var rows = history.Select(hazard => string.Join("|", Fields.Select(field => Value(hazard, field))));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", rows))));
        Assert.That(history, Has.Count.EqualTo(269));
        Assert.That(hash, Is.EqualTo(expectedHash), "Geometry, targets, resolve times and interleaved random decisions must match the frozen package24 DLL.");
        var hits = history.Where(hazard => hazard.ActionId is 28049 or 28050).ToArray();
        Assert.That(string.Join(',', hits.Select(hazard => hazard.ActionId)), Is.EqualTo(expectedBranches));
        var warnings = e.Cues.Where(cue => cue.Kind == "ActorStatus").ToArray();
        Assert.That(warnings, Has.Length.EqualTo(8));
        for (var index = 0; index < hits.Length; index++)
        {
            Assert.That(warnings[index].ActorKey, Is.EqualTo("BossP7"));
            Assert.That(warnings[index].SourceActorOID, Is.EqualTo(0x3148));
            Assert.That(warnings[index].ActorStatusId, Is.EqualTo(2056));
            Assert.That(warnings[index].ActorStatusParam, Is.EqualTo(hits[index].ActionId == 28049 ? 0x12A : 0x12B));
            Assert.That(warnings[index].At, Is.EqualTo(hits[index].Resolve - 6.2f).Within(.026f));
            Assert.That(warnings[index].ReleaseAt, Is.EqualTo(hits[index].Resolve));
            Assert.That(warnings[index].Duration, Is.Zero);
            Assert.That(hits[index].Start, Is.EqualTo(hits[index].Resolve - 3).Within(.026f), "Early warning does not move the original hazard preparation.");
        }
    }

    [TestCase(1)] [TestCase(19)]
    public void OriginalBossReceivesExactNativeUshortStateForAllEightWarningsWithoutAFabricatedDuration(int seed)
    {
        using var f = new NativeFixture(seed);
        f.AdvanceTo(53);
        var boss = f.Boss;
        var health = boss.Health;
        var windows = f.Scenario.Encounter.Timeline.Where(e => e.Component == "P7FlamesIceOfAscalon").ToArray();
        f.AdvanceTo(57);
        Assert.That(boss.FindStatus(2056), Is.Null);
        SimStatus? previous = null;
        foreach (var window in windows)
        {
            f.AdvanceTo(window.At - 6.1f);
            var cue = f.Scenario.Encounter.Cues.Single(cue => cue.Kind == "ActorStatus" && cue.ReleaseAt == window.At);
            var state = boss.FindStatus(2056)!;
            Assert.That(state, Is.Not.Null);
            Assert.That(state.Stacks, Is.EqualTo(cue.ActorStatusParam));
            Assert.That(state.RemainingTime, Is.Zero, "The native warning lead is not a guessed status countdown.");
            if (previous != null) Assert.That(state, Is.SameAs(previous), "The next known sword parameter replaces the owned model state.");
            var revision = state.Revision;
            var native = ((ICombatStatusReadback)boss.Proxy!).ReadCombatStatuses()!.Single(status => status.StatusId == 2056);
            Assert.That(native.Param, Is.EqualTo(cue.ActorStatusParam));
            Assert.That(native.Param, Is.AnyOf((ushort)298, (ushort)299));
            Assert.That(native.RemainingTime, Is.Zero);
            Assert.That(native.SourceEntityId, Is.Zero);
            Assert.That(f.Game.World.Children.OfType<SimEnemy>().Where(actor => !ReferenceEquals(actor, boss))
                .Any(actor => actor.HasStatus(2056)), Is.False);
            Assert.That(f.Scenario.Encounter.Hazards.Any(hazard => hazard.Resolve == window.At && hazard.ActionId is 28049 or 28050), Is.False,
                "Choice/warning occurs before the original three-second hazard preparation.");
            f.AdvanceTo(window.At + .2f);
            var hit = f.Scenario.Encounter.Cues.Single(cue => cue.Kind == "Resolve" && cue.At >= window.At - .05f && cue.At <= window.At + .05f && cue.ActionId is 28049 or 28050);
            Assert.That(hit.ActionId, Is.EqualTo(cue.ActorStatusParam == 298 ? 28049 : 28050));
            Assert.That(boss.FindStatus(2056), Is.SameAs(state), "The hit does not invent an unsupported model-state removal anchor.");
            Assert.That(state.Revision, Is.EqualTo(revision));
            previous = state;
        }
        Assert.That(boss.Health, Is.EqualTo(health));
        Assert.That(f.Fake.Timeline.Rows.Any(row => row["kind"] == "ability" && row["id"] == "2056"), Is.False);
        Assert.That(f.Scenario.Encounter.Cues.Count(cue => cue.Kind == "ActorStatus"), Is.EqualTo(8));
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("death-before")] [TestCase("death-after")]
    public void ModelStateIsBoundToTheActualLivingBossAndOwnedPhase(string operation)
    {
        using var f = new NativeFixture(19);
        f.AdvanceTo(operation == "death-before" ? 56 : 58);
        var boss = f.Boss; var state = boss.FindStatus(2056);
        Assert.That(state != null, Is.EqualTo(operation != "death-before"));
        if (operation.StartsWith("death")) boss.ApplyDamage(boss.Health, 7, "native warning source leaves");
        else if (operation == "leave") f.Game.Leave();
        else f.Game.StartScenario(new(new DsrScenario(operation == "jump" ? DsrStart.P3Nidhogg : DsrStart.P7DragonKing, () => true),
            new LocalPartyProvider(), null, 0, 7));
        f.Frames(120);
        Assert.That(state?.IsActive ?? false, Is.False);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Any(actor => actor.HasStatus(2056)), Is.False);
        Assert.That(f.Scenario.Encounter.Cues.Count(cue => cue.Kind == "ActorStatus"), Is.EqualTo(operation == "death-before" ? 0 : 1),
            "Old phase updates cannot produce a replacement source or a later warning.");
    }

    [Test]
    public void ActorStatusCueCannotRedirectToADifferentOriginalSource()
    {
        using var f = new NativeFixture(7);
        f.AdvanceTo(53);
        f.Scenario.Encounter.Cues.Add(new Rules.Cue { Kind = "ActorStatus", ActorKey = "BossP7", SourceActorOID = 0x3141,
            ActorStatusId = 2056, ActorStatusParam = 0x12A });
        f.Frames(3);
        Assert.That(f.Boss.HasStatus(2056), Is.False);
        Assert.That(f.Game.World.Children.OfType<SimEnemy>().Any(actor => actor.BNpcBaseId == 0x3141), Is.False);
    }

    private static readonly string[] Fields = ["Shape", "ActionId", "Origin.X", "Origin.Y", "Radius", "InnerRadius", "Length", "HalfWidth", "HalfAngle", "Facing", "Resolve", "TargetSlot", "RequiredCount", "MaxCount", "AllowedMask", "ExemptMask", "TankOnly", "FollowTarget", "FollowFacing", "FollowActorTarget", "FollowNearestActor", "NearestRank", "NearestAllowedMask", "NearestFarthest", "ContactOrb", "GildedOrb", "KnockbackDistance", "PersistentFrom", "PersistentUntil", "ReadyAt"];
    private static string Value(object instance, string field)
    {
        object value = instance;
        foreach (var part in field.Split('.')) value = value.GetType().GetField(part)!.GetValue(value)!;
        return value is IFormattable formatted ? formatted.ToString(value is float ? "R" : null, CultureInfo.InvariantCulture) : value.ToString()!;
    }

    private sealed class NativeFixture : IDisposable
    {
        internal FakeGame Fake { get; } = FakeGame.Install();
        internal Game Game { get; } = new() { GodMode = true };
        internal DsrScenario Scenario { get; }
        internal SimEnemy Boss => Game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3148);
        internal NativeFixture(int seed)
        {
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.BattleCharas.Player.ClassJob = 24;
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frames(1);
            Scenario = new DsrScenario(DsrStart.P7DragonKing, () => true);
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, seed)); Frames(1);
        }
        internal void Frames(int count) { for (var frame = 0; frame < count; frame++) Fake.Frame(.05f, Game.Tick); }
        internal void AdvanceTo(float at)
        {
            for (var frame = 0; frame < 7000 && Scenario.Encounter.Time < at; frame++) Frames(1);
            Assert.That(Scenario.Encounter.Time, Is.GreaterThanOrEqualTo(at));
        }
        public void Dispose() => Game.Dispose();
    }
}
