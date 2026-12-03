using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Uwu;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Uwu.UwuConstants;

namespace AnoMech.Tests;

public sealed class UwuSpinyPlumeTests
{
    [TestCase("provoke")]
    [TestCase("damage")]
    public void OriginalOpeningCarriesPlumeHitsThroughFirstCharge(string pull)
    {
        using var stream = GetType().Assembly.GetManifestResourceStream("Moniqi.Tests.SpinyPlumeHits.json")!;
        using var json = JsonDocument.Parse(stream);
        var profile = json.RootElement.GetProperty(pull);
        int provoke = profile.GetProperty("provokeMs").GetInt32();
        var hits = profile.GetProperty("hits").EnumerateArray().Select(row => row.EnumerateArray().Select(col => col.GetInt32()).ToArray()).ToArray();
        int next = 0, maxStacks = 0;
        float depleted = 0, burst = 0, charge = 0;
        SimEnemy? plume = null, boss = null;
        bool tethered = false, survivedShriek = false;
        var jobs = profile.GetProperty("jobs").EnumerateArray().Select(x => x.GetByte()).ToArray();
        var hp = profile.GetProperty("maximumHp").EnumerateArray().Select(x => x.GetUInt32()).ToArray();
        var fake = FakeGame.Install();
        fake.UserActions.Enabled = true;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 37;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = hp[1];
        var previous = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            var duty = new UwuControlDuty(game);
            duty.Enter(_ => { });
            fake.Frame(ScenarioRun.FrameSeconds, game.Tick);
            game.StartScenario(new(new UwuGarudaOpening(), new RecordedParty(jobs, hp), 0, 0, 777));
            fake.Frame(ScenarioRun.FrameSeconds, game.Tick);
            Assert.That(game.Status, Is.EqualTo(SessionStatus.Running));
            Assert.That(game.GodMode, Is.False);
            var party = game.World.Party;
            for (int seat = 0; seat < 8; seat++)
            {
                Assert.That(party.Get(seat)!.Proxy!.ClassJob, Is.EqualTo(jobs[seat]));
                Assert.That(party.Get(seat)!.MaxHealth, Is.EqualTo(hp[seat]));
            }
            for (int frame = 0; frame < 6000 && game.Status == SessionStatus.Running; frame++)
            {
                float before = game.Events.Elapsed;
                fake.Frame(ScenarioRun.FrameSeconds, game.Tick);
                float now = game.Events.Elapsed;
                bool Crossed(float time) => before < time && now >= time;
                boss ??= game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Garuda);
                plume ??= game.World.Children.OfType<SimEnemy>().SingleOrDefault(e => e.BNpcBaseId == BNpcBaseId.SpinyPlume);
                if (plume == null) continue;
                var tank = party.Get(PartyRole.OffTank)!;
                if (provoke > 0 && Crossed(provoke / 1000f))
                    ((FakeUserActions)Natives.UserActions).Act(new(PlayerActionStep.Resolved, ActionType.Action, 7533, plume.GameObjectId.Id));
                while (next < hits.Length && now * 1000 >= hits[next][0])
                {
                    var h = hits[next++];
                    Assert.That(plume.ApplyDamage((uint)h[3], (uint)h[2], source: game.World.Party.Get(h[1])), Is.EqualTo(h[3]));
                    if (next == hits.Length)
                    {
                        Assert.That(plume.Health, Is.Zero);
                        Assert.That(plume.Targetable, Is.False);
                        Assert.That(plume.Dead, Is.False);
                        Assert.That(plume.Casting.ActionId, Is.EqualTo(11078));
                        Assert.That(tank.FindStatus(StatusId.ThermalLow)?.Stacks, Is.EqualTo(pull == "provoke" ? 1 : 2));
                        depleted = now;
                    }
                }
                if (now > 22.5f && now < 26f)
                {
                    var tether = game.World.Children.OfType<SimTether>().Single(t => t.TetherId == 17 && t.IsActive);
                    Assert.That(tether.A, Is.SameAs(plume));
                    Assert.That(tether.B, Is.SameAs(tank));
                    tethered = true;
                }
                maxStacks = Math.Max(maxStacks, tank.FindStatus(StatusId.ThermalLow)?.Stacks ?? 0);
                if (burst == 0 && plume.Dead) burst = now;
                if (Crossed(44.4f)) survivedShriek = game.World.Party.AllMembers().All(m => m.IsAlive() && m.Health < m.MaxHealth);
                if (charge == 0 && boss.HasStatus(StatusId.AetheriallyCharged))
                {
                    Assert.That(tank.HasStatus(StatusId.ThermalLow), Is.False);
                    Assert.That(tank.HasStatus(StatusId.ThermalHigh), Is.True);
                    Assert.That(boss, Is.SameAs(game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Garuda)));
                    charge = now;
                }
            }
            Assert.That(game.LastRun!.Issues, Is.Empty);
            Assert.That(game.Status, Is.EqualTo(SessionStatus.Succeeded));
            Assert.That(party.AllMembers().Count(m => m.IsAlive()), Is.EqualTo(8));
        }
        finally { DebugBotControl.Enabled = previous; }
        Assert.That(next, Is.EqualTo(hits.Length));
        Assert.That(tethered && survivedShriek, Is.True);
        Assert.That(maxStacks, Is.EqualTo(2));
        Assert.That(burst - depleted, Is.InRange(2.95f, 3.1f));
        Assert.That(charge, Is.GreaterThan(burst));
        TestContext.Out.WriteLine($"Hits {next}, loss {hits.Sum(h => h[3])}, lethal {depleted:F3}, Gigastorm {burst:F3}, first charge {charge:F3}");
    }

    private sealed class RecordedParty(byte[] jobs, uint[] hp) : IPartyProvider
    {
        public byte? ActionLevelCap => 70;
        public IReadOnlyList<PartySlot?> Roster(uint playerJob) => jobs.Select((job, seat) =>
            seat == (int)PartyRole.OffTank ? (PartySlot)new PlayerSlot(PartyRole.OffTank) : new BotSlot(
                AllJobPartyPresets.All.Single(p => p.Member.ClassJob == job).Member with { EncounterMaximumHealth = hp[seat] })).ToArray();
    }

    [Test]
    public void MissingSecondCycloneReleaseCannotGrantSecondStack()
    {
        int releases = 0, maximum = 0;
        var run = ScenarioRun.Execute(typeof(UwuGarudaOpening), 0, 777, new ScenarioRunOptions
        {
            WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                var tank = p.Member(PartyRole.OffTank)!;
                var plume = p.World.Children.OfType<SimEnemy>().SingleOrDefault(e => e.BNpcBaseId == BNpcBaseId.SpinyPlume);
                if (plume == null) return;
                if (p.Crossed(21.6f))
                {
                    ((FakeBattleChara)plume.Proxy!).ActionEffectReceiptOverride = a => a.ActionId == 11077 && ++releases == 2 ? 0u : null;
                    plume.ApplyDamage(1000, 16137, source: tank);
                }
                maximum = Math.Max(maximum, tank.FindStatus(StatusId.ThermalLow)?.Stacks ?? 0);
                if (p.Crossed(38.25f)) plume.ApplyDamage(plume.Health, 16137, source: tank);
            }
        });
        Assert.That(releases, Is.EqualTo(2));
        Assert.That(maximum, Is.EqualTo(1));
        Assert.That(run.MechanicFailures.Any(f => f.Reason.Contains("第一次双层")), Is.True, run.ToString());
    }

    [Test]
    public void SurvivingWithOneHpDoesNotStartGigastorm()
    {
        bool oneHp = false;
        var run = ScenarioRun.Execute(typeof(UwuGarudaOpening), 0, 777, new ScenarioRunOptions
        {
            WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                var plume = p.World.Children.OfType<SimEnemy>().SingleOrDefault(e => e.BNpcBaseId == BNpcBaseId.SpinyPlume);
                if (plume == null) return;
                if (p.Crossed(21.6f)) plume.ApplyDamage(plume.Health - 1, 16137, source: p.Member(PartyRole.OffTank));
                if (p.Crossed(65f)) oneHp = plume.Health == 1 && plume.Targetable && !plume.Dead;
            }
        });
        Assert.That(oneHp, Is.True);
        Assert.That(run.MechanicFailures.Any(f => f.Reason.Contains("未在本次开场练习中被击倒")), Is.True, run.ToString());
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EarlyLethalCannotEarnTwoStackCharge(bool suppressBurst)
    {
        bool charged = false, burst = false, seenOne = false;
        var run = ScenarioRun.Execute(typeof(UwuGarudaOpening), 0, 777, new ScenarioRunOptions
        {
            WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (p.Time < 21f) return;
                var plume = p.World.Children.OfType<SimEnemy>().SingleOrDefault(e => e.BNpcBaseId == BNpcBaseId.SpinyPlume);
                var first = p.Member(PartyRole.MeleeDpsA)!;
                if (plume != null)
                {
                    if (p.Crossed(21.5f)) plume.ApplyDamage(1000, 75, source: first);
                    if (p.Crossed(22f)) plume.ApplyDamage(1000, 16137, source: p.Member(PartyRole.OffTank));
                    if (p.Crossed(24f))
                        Assert.That(p.World.Children.OfType<SimTether>().Single(t => t.TetherId == 17).B, Is.SameAs(first));
                    seenOne |= first.FindStatus(StatusId.ThermalLow)?.Stacks == 1;
                    if (p.Crossed(32f))
                    {
                        if (suppressBurst) ((FakeBattleChara)plume.Proxy!).ActionEffectReceiptOverride = a => a.ActionId == 11078 ? 0u : null;
                        plume.ApplyDamage(plume.Health, 75, source: first);
                    }
                    burst |= plume.Dead;
                }
                charged |= p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Garuda).HasStatus(StatusId.AetheriallyCharged);
            }
        });
        Assert.That(seenOne, Is.True);
        Assert.That(burst, Is.EqualTo(!suppressBurst));
        Assert.That(charged, Is.False);
        Assert.That(run.MechanicFailures.Any(f => f.Reason.Contains(suppressBurst ? "未释放" : "第一次双层")), Is.True, run.ToString());
    }
}
