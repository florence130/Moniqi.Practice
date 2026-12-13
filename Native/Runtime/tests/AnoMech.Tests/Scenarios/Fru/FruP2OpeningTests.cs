using System.Globalization;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruP2OpeningTests
{
    private sealed class Pull : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new();
        internal readonly FruEncounterScenario Scenario = FruEncounterScenario.FromStage(EdenPhase.Usurper);
        internal readonly List<EnemyDamageConfirmation> Damage = [];
        internal SimCharacter Main => Game.World.Party.Get(PartyRole.MainTank)!;
        internal SimCharacter Off => Game.World.Party.Get(PartyRole.OffTank)!;

        internal Pull()
        {
            Fake.BattleCharas.Player.ClassJob = 35;
            Fake.BattleCharas.Player.Level = 100;
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Game), Game);
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            Game.ZoneIn(FruZone.Instance, SessionMode.Local);
            Game.StartScenario(Scenario.CreateRun(1079));
            Game.World.EnemyDamageConfirmed += Damage.AddRange;
        }

        internal void Until(float seconds)
        {
            for (int i = 0; Game.Events.Elapsed < seconds && i < 900; i++) Fake.Frame(.04f, Game.Tick);
            Assert.That(Game.Events.Elapsed, Is.GreaterThanOrEqualTo(seconds));
        }

        public void Dispose()
        {
            Game.World.EnemyDamageConfirmed -= Damage.AddRange;
            Game.Dispose();
        }
    }

    [Test]
    public void RecordedProvokesKeepBothSlapsOnDarkKnightAndBothAutosOnPaladin()
    {
        using var pull = new Pull();
        pull.Until(11.6f);
        var boss = pull.Scenario.DamageTargets.Single();
        var main = pull.Main;
        var off = pull.Off;
        var rows = pull.Fake.Timeline.Rows;
        Assert.That(rows.Any(r => r["kind"] == "ability" && r["id"] == "40191"), Is.True);
        Assert.That(main.HasStatus(4162), Is.False, "The physical vulnerability starts on impact, after the first release.");
        Assert.That(Vector3.Distance(main.Position, new(.05f, 0, 4.26f)), Is.LessThan(.3f));
        pull.Until(12.15f);
        Assert.That(main.FindStatus(4162, boss.GameObjectId), Is.Not.Null);
        Assert.That(off.HasStatus(4162), Is.False);
        pull.Until(22.5f);
        var bossId = boss.EntityId.ToString("X8");
        var mt = main.EntityId.ToString("X8");
        var st = off.EntityId.ToString("X8");
        var provokes = rows.Where(r => r["kind"] == "ability" && r["id"] == "7533").ToArray();
        Assert.That(provokes.Select(r => (r["actor"], r["target"])), Is.EqualTo(new[] { (mt, bossId), (st, bossId) }));
        foreach (var provoke in provokes)
            Assert.That(rows.Any(r => r["kind"] == "ac_target" && r["id"] == "0x32" && r["actor"] == bossId &&
                r["target"] == provoke["actor"] && r["t"] == provoke["t"]), Is.True);
        var attacks = rows.Where(r => r["kind"] == "ability" && r["actor"] == bossId && r["id"] is "40191" or "40192" or "40176").ToArray();
        Assert.That(attacks.Select(r => (r["id"], r["target"])), Is.EqualTo(new[] { ("40191", mt), ("40192", mt), ("40176", st), ("40176", st) }));
        Assert.That(pull.Damage.Where(h => h.Source.Actor == boss).Select(h => (h.ActionId, h.Target.Actor)),
            Is.EqualTo(new[] { (40191u, main), (40192u, main), (40176u, off), (40176u, off) }));
        var gain = rows.Single(r => r["kind"] == "status_gain" && r["id"] == "4162" && r["actor"] == mt);
        double Time(Dictionary<string, string> r) => double.Parse(r["t"], CultureInfo.InvariantCulture);
        Assert.That(Time(gain) - Time(attacks[0]), Is.EqualTo(.76).Within(.08));
        var dash = rows.Single(r => r["kind"] == "ability" && r["actor"] == bossId && r["id"] == "40175");
        var mirror = rows.Single(r => r["kind"] == "cast" && r["actor"] == bossId && r["id"] == "40180");
        Assert.That(Time(attacks[3]) - Time(attacks[2]), Is.EqualTo(3.034).Within(.08));
        Assert.That(Time(attacks[3]) - Time(dash), Is.EqualTo(.935).Within(.08));
        Assert.That(Time(mirror) - Time(attacks[3]), Is.EqualTo(.401).Within(.08));
        pull.Until(32.2f);
        Assert.That(main.HasStatus(4162), Is.False);
        Assert.That(Vector3.Distance(main.Position, new(4.97f, 0, -.01f)), Is.LessThan(.3f));
        Assert.That(Vector3.Distance(off.Position, new(-.29f, 0, 1.52f)), Is.LessThan(.3f));
        Assert.That(Vector3.Distance(boss.Position, new(0, 0, 5)), Is.LessThan(.05f));
    }

    [Test]
    public void FirstLethalSlapConsumesBlackestNightAndTriggersOwnedWalkingDead()
    {
        using var pull = new Pull();
        pull.Until(10.5f);
        var knight = pull.Main;
        Assert.That(knight.FindStatus(810, knight.GameObjectId), Is.Not.Null);
        Assert.That(knight.ConfirmedShieldHp, Is.EqualTo(59_063u));
        pull.Until(12.6f);
        var hit = pull.Damage.Single(h => h.ActionId == 40191 && h.Target.Actor == knight);
        Assert.That(hit.GlobalSequence, Is.Positive);
        Assert.That(hit.HealthBefore, Is.EqualTo(236_252u));
        Assert.That(hit.HealthAfter, Is.EqualTo(1u), "The 6MaK/6 first slap depleted TBN and triggered Living Dead in the same hit.");
        Assert.That(knight.ConfirmedShieldHp, Is.Zero);
        Assert.That(knight.HasStatus(810), Is.False);
        Assert.That(knight.FindStatus(811, knight.GameObjectId), Is.Not.Null);
    }
}
