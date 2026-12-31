using System.Globalization;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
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
        internal readonly TraceLog Log;
        internal SimCharacter Main => Game.World.Party.Get(PartyRole.MainTank)!;
        internal SimCharacter Off => Game.World.Party.Get(PartyRole.OffTank)!;

        internal Pull(byte caster = 0)
        {
            Fake.BattleCharas.Player.ClassJob = caster == 0 ? (byte)35 : (byte)30;
            Fake.BattleCharas.Player.Level = 100;
            Fake.Timeline.Clock = () => Game.Events.Elapsed;
            Log = TraceLog.Create(() => Game.Events.Elapsed);
            DalamudServices.Install(nameof(Plugin.Log), Log);
            DalamudServices.Install(nameof(Plugin.Game), Game);
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            Game.ZoneIn(FruZone.Instance, SessionMode.Local);
            if (caster == 0) Game.StartScenario(Scenario.CreateRun(1079));
            else Game.StartScenario(new(Scenario, new RescueParty(caster), 0, 0, 1079));
            Game.World.EnemyDamageConfirmed += Damage.AddRange;
        }

        internal void Until(float seconds)
        {
            seconds += PullCountdown.Seconds;
            for (int i = 0; Game.Events.Elapsed < seconds && i < 1500; i++) Fake.Frame(.04f, Game.Tick);
            Assert.That(Game.Events.Elapsed, Is.GreaterThanOrEqualTo(seconds));
        }

        public void Dispose()
        {
            Game.World.EnemyDamageConfirmed -= Damage.AddRange;
            Game.Dispose();
        }
    }

    private sealed class RescueParty(byte job) : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var slots = FruRecordedParty.Create().Roster(playerJob).ToArray();
            slots[(int)PartyRole.CasterDps] = new BotSlot(FruRecordedParty.RecordedMember(job));
            return slots;
        }
    }

    [TestCase((byte)27, 173u)]
    [TestCase((byte)35, 7523u)]
    [TestCase((byte)35, 7523u, true)]
    public void CasterRescuesHealerWithAnInstantSpell(byte job, uint action, bool coldStart = false)
    {
        using var pull = new Pull(job);
        pull.Until(-3);
        var party = pull.Game.World.Party;
        var caster = (SimPartyNpc)party.Get(PartyRole.CasterDps)!;
        if (coldStart) caster.AiEnabled = false;
        pull.Until(1);
        caster.AiEnabled = true;
        var healer = (SimPartyNpc)party.Get(PartyRole.RegenHealer)!;
        ((SimPartyNpc)party.Get(PartyRole.ShieldHealer)!).AiEnabled = false;
        healer.OnKilled(false);
        var death = healer.LifeRevision;
        pull.Until(11);
        var actions = pull.Fake.BattleCharas.ActionEffects.Where(e => e.Source == caster.EntityId)
            .Select(e => e.Effect.ActionId).ToList();
        var trace = string.Join(",", actions) + "\n" + string.Join("\n", pull.Log.Lines
            .Where(l => l.Contains("WARN") || l.Contains("Resurrection") || l.Contains("CasterDps")).TakeLast(15));
        Assert.That(actions.Count(id => id == action), Is.EqualTo(1), trace);
        Assert.That(healer.ConfirmedResurrectionLife, Is.EqualTo(death + 1), trace);
        if (job == 35) Assert.That(actions.Take(actions.IndexOf(action)), Does.Not.Contain(7561u), trace);
        if (coldStart) Assert.That(actions.Take(actions.IndexOf(action)), Does.Contain(7514u), trace);
    }

    [Test]
    public void HealerRespondsToVisibleRaidwideBeforeOrdinaryDamageRotation()
    {
        using var pull = new Pull();
        pull.Until(1);
        var patient = pull.Game.World.Party.Get(PartyRole.MeleeDpsA)!;
        var boss = pull.Scenario.DamageTargets.Single();
        var hp = patient.MaxHealth * 92 / 100;
        pull.Fake.BattleCharas.ActorAt(patient.Proxy!.Slot)!.Health = hp;
        boss.Casting.NativeCast(40224, FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, 0, 5f, false);
        var start = pull.Fake.BattleCharas.ActionEffects.Count;
        pull.Until(5.9f);
        var heals = pull.Fake.BattleCharas.ActionEffects.Skip(start).Where(p =>
            p.Effect.ActionId is 3570 or 16531 or 135 or 120 or 189 or 185 or 190 &&
            p.Effect.Targets?.Any(t => t.Id.Id == patient.GameObjectId.Id) == true).ToArray();
        Assert.That(heals, Is.Not.Empty);
        Assert.That(patient.Health, Is.GreaterThan(hp));
    }

    [TestCase(3, 80u, false)]
    [TestCase(3, 20u, true)]
    [TestCase(4, 20u, true)]
    [TestCase(2, 80u, true)]
    public void HealerOrdersUrgentRecoveryAndRoutineTopUpAroundRaise(int tier, uint healthPercent, bool healFirst)
    {
        using var pull = new Pull();
        pull.Until(-3);
        var party = pull.Game.World.Party;
        var healer = (SimPartyNpc)party.Get(PartyRole.RegenHealer)!;
        healer.AiEnabled = false;
        ((SimPartyNpc)party.Get(PartyRole.ShieldHealer)!).AiEnabled = false;
        pull.Until(1);
        Plugin.Config.AiHealingPriority = tier;
        var injured = party.Get(PartyRole.MeleeDpsB)!;
        pull.Fake.BattleCharas.ActorAt(injured.Proxy!.Slot)!.Health = injured.MaxHealth * healthPercent / 100;
        var fallen = (SimPartyNpc)party.Get(PartyRole.MeleeDpsA)!;
        fallen.OnKilled(false);
        var start = pull.Fake.BattleCharas.ActionEffects.Count;
        healer.AiEnabled = true;
        pull.Until(8);
        var actions = pull.Fake.BattleCharas.ActionEffects.Skip(start).Where(e => e.Source == healer.EntityId).ToArray();
        var raise = Array.FindIndex(actions, e => e.Effect.ActionId == 125 &&
            e.Effect.Targets?.Any(t => t.Id.Id == fallen.GameObjectId.Id) == true);
        Assert.That(raise, Is.GreaterThanOrEqualTo(0), string.Join(",", actions.Select(e => e.Effect.ActionId)));
        Assert.That(actions.Take(raise).Any(e => (e.Effect.ActionId == 140 || PartyRecovery.Direct(healer.ClassJob).Contains(e.Effect.ActionId)) &&
            e.Effect.Targets?.Any(t => t.Id.Id == injured.GameObjectId.Id) == true), Is.EqualTo(healFirst),
            string.Join(",", actions.Select(e => e.Effect.ActionId)));
    }

    [Test]
    public void HealerRaisesAnActualFallenPartyBotOnce()
    {
        using var pull = new Pull();
        pull.Until(1);
        var bot = (SimPartyNpc)pull.Game.World.Party.Get(PartyRole.MeleeDpsA)!;
        bot.OnKilled(false);
        Assert.That(bot.Dead, Is.True);
        var death = bot.LifeRevision;
        pull.Until(11);
        var raises = pull.Fake.BattleCharas.ActionEffects.Where(p => p.Effect.ActionId is 125 or 173 &&
            p.Effect.Targets?.Any(t => t.Id.Id == bot.GameObjectId.Id) == true).ToArray();
        var trace = $"dead={bot.Dead} hp={bot.Health} mp={bot.Proxy?.Mana} pending={bot.ResurrectionPending} " +
            $"statuses={string.Join(',', bot.ActiveStatuses.Select(s => s.StatusId))}\n" +
            string.Join('\n', pull.Log.Lines.Where(l => l.Contains("[Resurrection]") || l.Contains("WARN")).TakeLast(12));
        Assert.That(raises, Has.Length.EqualTo(1), trace);
        Assert.That(bot.ConfirmedResurrectionLife, Is.EqualTo(death + 1), trace);
        var healer = pull.Game.World.Party.AllMembers().Single(m => m.EntityId == raises[0].Source);
        Assert.That(bot.IsAlive() && bot.Health > 0 && bot.FindStatus(43, healer.GameObjectId) != null, Is.True, trace);
        var afterRise = pull.Fake.BattleCharas.ActionEffects.Count;
        pull.Until(21);
        Assert.That(bot.IsAlive() && !bot.ResurrectionActionLocked, Is.True, trace);
        Assert.That(pull.Fake.BattleCharas.ActionEffects.Skip(afterRise).Any(p =>
            p.Source == bot.EntityId && p.Effect.ActionId > 7), Is.True, "The revived bot must resume job actions.");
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
        Assert.That(Vector3.Distance(main.Position, FruPositioning.TankLane(PartyRole.MainTank, 4.25f)), Is.LessThan(.3f));
        Assert.That(off.Position.Z, Is.Negative);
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
