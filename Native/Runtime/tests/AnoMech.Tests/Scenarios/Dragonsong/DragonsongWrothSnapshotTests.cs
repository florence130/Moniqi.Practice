using System.Globalization;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongWrothSnapshotTests
{
    private const float Offset = 62f;
    private static Vector3[] Pools(SimWorld world) => world.Children.OfType<SimEventObject>()
        .Where(o => o.IsActive && o.SpawnConfig.EObjId == EObjId.AkhMorn).Select(o => o.Position).ToArray();

    private static void FixFlames(object settings)
    {
        var plan = (DragonsongP6StateOverrides)settings;
        plan.Spreading = [PartyRole.MainTank, PartyRole.OffTank, PartyRole.RegenHealer, PartyRole.ShieldHealer];
        plan.Entangled = [PartyRole.MeleeDpsA, PartyRole.MeleeDpsB];
        plan.Tail1 = false;
        plan.OrbLayout = 0;
        plan.WrothLane = 0;
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ARealCrossNeedsAReleaseForDamageDownAndDoesNotForceKillAHealthyTank(bool suppress)
    {
        var observed = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.OffTank, StopAt = 85.25f - Offset,
            Configure = config => config.DragonsongRealDamage = true, Overrides = FixFlames,
            Takeovers = [new(83.4f - Offset, new(13, 0))],
            Probe = p =>
            {
                var fake = (FakeBattleCharas)Natives.BattleCharas;
                if (p.Time < 83f - Offset)
                    foreach (var member in p.World.Party.ActiveMembers()) fake.Find(member.EntityId)!.Health = member.MaxHealth;
                var tank = p.Member(PartyRole.OffTank)!;
                if (suppress && p.Crossed(83.55f - Offset))
                    foreach (var orb in p.World.Children.OfType<SimEnemy>().Where(e => e.BNpcBaseId == BNpcBaseId.ScarletPrice))
                        ((FakeBattleChara)orb.Proxy!).ActionEffectReceiptOverride = e => e.ActionId == ActionId.FlameBlast ? 0u : null;
                if (p.Crossed(84f - Offset)) Assert.That(tank.ActiveStatuses.Any(s => s.StatusId == StatusId.DamageDown), Is.False);
                if (!p.Crossed(85.1f - Offset)) return;
                var grant = DragonsongFight.Of(p.World)!.EncounterTargetEffects(tank);
                Assert.That(tank.ActiveStatuses.Any(s => s.StatusId == StatusId.DamageDown), Is.EqualTo(!suppress));
                Assert.That(grant.Count, Is.EqualTo(suppress ? 0 : 1));
                if (!suppress)
                {
                    Assert.That(tank.Health, Is.InRange(1u, tank.MaxHealth - 1));
                    Assert.That(grant.Single().Status.RemainingTime, Is.InRange(178.8f, 180f));
                    grant.Single().ConfirmCurrent();
                }
                observed = true;
            },
        });
        Assert.That(run.Passed && observed, Is.True, run.ToString);
    }

    [TestCase(PartyRole.MeleeDpsA, ActionId.EntangledPyre, true)]
    [TestCase(PartyRole.MeleeDpsA, ActionId.EntangledPyre, false)]
    [TestCase(PartyRole.ShieldHealer, ActionId.SpreadingFlames, true)]
    [TestCase(PartyRole.ShieldHealer, ActionId.SpreadingFlames, false)]
    public void EarlyDeathDetonatesAtTheHolderButRunCleanupDoesNot(PartyRole seat, uint action, bool death)
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new()
        {
            StopAt = 68.5f - Offset, Overrides = FixFlames, WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (!p.Crossed(68f - Offset)) return;
                var holder = p.Member(seat)!;
                if (death) holder.ApplyDamage(uint.MaxValue, 7);
                else holder.RemoveStatus(seat == PartyRole.MeleeDpsA ? StatusId.EntangledFlames : StatusId.SpreadingFlames);
            },
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
        Assert.That(effects.Count(e => e.Effect.ActionId == action), Is.EqualTo(death ? 1 : 0), run.ToString);
    }

    [Test]
    public void BothPairsTakeActualDamageAndThreeSecondsOfFireVulnerability()
    {
        var checkedHits = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.CasterDps, StopAt = 90.6f - Offset,
            Configure = config => config.DragonsongRealDamage = true, Overrides = FixFlames,
            Probe = p =>
            {
                var fake = (FakeBattleCharas)Natives.BattleCharas;
                if (p.Time < 89.4f - Offset)
                    foreach (var member in p.World.Party.ActiveMembers()) fake.Find(member.EntityId)!.Health = member.MaxHealth;
                if (!p.Crossed(90.5f - Offset)) return;
                foreach (var role in Enum.GetValues<PartyRole>())
                {
                    var member = p.Member(role)!;
                    if (role.IsDps())
                    {
                        Assert.That(member.Health, Is.InRange(1u, member.MaxHealth - 1), role.ToString());
                        Assert.That(member.FindStatus(StatusId.FireResistanceDown)?.RemainingTime, Is.InRange(2f, 2.2f));
                    }
                    else Assert.That(member.HasStatus(StatusId.FireResistanceDown), Is.False);
                }
                checkedHits = true;
            },
        });
        Assert.That(run.Passed && checkedHits, Is.True, run.ToString);
        var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
        Assert.That(effects.Count(e => e.Effect.ActionId == ActionId.SpreadingFlames), Is.EqualTo(4));
        Assert.That(effects.Where(e => e.Effect.ActionId == ActionId.EntangledFlames)
            .Select(e => e.Effect.Targets!.Count()), Is.EqualTo(new[] { 2, 2 }));
        Assert.That(effects.Any(e => e.Effect.ActionId == ActionId.EntangledPyre), Is.False);
    }

    [TestCase(1)]
    [TestCase(3)]
    public void WrongPairCountReleasesOneRaidwidePyre(int occupants)
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.CasterDps, StopAt = 91f - Offset, Overrides = FixFlames,
            WriteArtifactsOnFailure = false,
            Probe = p =>
            {
                if (!p.Crossed(89.35f - Offset)) return;
                var mover = p.Member(occupants == 1 ? PartyRole.PhysRangedDps : PartyRole.ShieldHealer)!;
                mover.StopMoving();
                mover.SetPosition(occupants == 1 ? new Vector3(0f, 0f, 8f) : p.Member(PartyRole.MeleeDpsA)!.Position);
            },
        });
        var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
        Assert.That(effects.Where(e => e.Effect.ActionId == ActionId.EntangledFlames)
            .Select(e => e.Effect.Targets!.Count()), Is.EquivalentTo(new[] { occupants, 2 }), run.ToString);
        var pyres = effects.Where(e => e.Effect.ActionId == ActionId.EntangledPyre).ToArray();
        Assert.That(pyres, Has.Length.EqualTo(1), run.ToString);
        Assert.That(pyres.Single().Effect.Targets!.Count(), Is.EqualTo(8));
        Assert.That(run.Deaths.Any(d => d.ActionId == ActionId.EntangledPyre), Is.True, run.ToString);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AClippedSpreadPushesTheOtherPlayerFifteenYalmsEvenInPractice(bool godMode)
    {
        var checkedPush = false;
        var furthestLeft = 0f;
        var furthestRight = 0f;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.RegenHealer, StopAt = 91.6f - Offset, Overrides = FixFlames,
            Configure = config => config.DragonsongRealDamage = true,
            Takeovers = [new(89.35f - Offset, new(-1, 0)), new(89.35f - Offset, new(1, 0), Bot: PartyRole.ShieldHealer)],
            Probe = p =>
            {
                if (p.Time < 89.4f - Offset)
                    foreach (var member in p.World.Party.ActiveMembers())
                        ((FakeBattleCharas)Natives.BattleCharas).Find(member.EntityId)!.Health = member.MaxHealth;
                if (p.Crossed(89.35f - Offset)) Plugin.Game!.GodMode = godMode;
                if (p.Time < 89.6f - Offset) return;
                var player = p.Member(PartyRole.RegenHealer)!;
                var other = p.Member(PartyRole.ShieldHealer)!;
                // The bot is free to start returning to its next assignment once the slide ends.
                furthestLeft = Math.Min(furthestLeft, player.Position.X);
                furthestRight = Math.Max(furthestRight, other.Position.X);
                if (!p.Crossed(91.5f - Offset)) return;
                Assert.That(furthestLeft, Is.EqualTo(-16).Within(.4f));
                Assert.That(furthestRight, Is.EqualTo(16).Within(.4f));
                Assert.That(player.HasStatus(StatusId.FireResistanceDown), Is.True);
                Assert.That(player.Health == player.MaxHealth, Is.EqualTo(godMode));
                checkedPush = true;
            },
        });
        Assert.That(run.Passed && checkedPush, Is.True, run.ToString);
    }

    [TestCase(PartyRole.MeleeDpsA, PartyRole.MeleeDpsA)]
    [TestCase(PartyRole.CasterDps, PartyRole.OffTank)]
    [TestCase(PartyRole.MainTank, PartyRole.RegenHealer)]
    [TestCase(PartyRole.ShieldHealer, PartyRole.ShieldHealer)]
    public void EachReleasedStackAndPoolShareOneOriginAndAllEightRecipients(PartyRole player, PartyRole bait)
    {
        var centers = new List<Vector3>();
        Vector3[] pools = [];
        ulong[] party = [];
        void Capture(AoeQuery query)
        {
            if (query.ActionId is not (ActionId.AkhMornFirst or ActionId.AkhMornRest)) return;
            var at = query.Source.Position;
            if (centers.Count == 0 || Vector3.Distance(at, centers[^1]) > .001f) centers.Add(at);
        }
        AoeQuery.Evaluated += Capture;
        ScenarioRun run;
        try
        {
            run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new()
            {
                PlayerRole = player, StopAt = 82.2f - Offset,
                BeforeScenario = w => w.Numbers = new DragonsongFight("P6", [], [])
                    { SourceOwnsActions = true, SourceOwnsP1Support = true, SourceOwnsP6Healing = true },
                Overrides = value => ((DragonsongP6StateOverrides)value).AkhMornTarget = bait,
                Probe = p =>
                {
                    if (!p.Crossed(82f - Offset)) return;
                    pools = Pools(p.World);
                    party = p.World.Party.ActiveMembers().Select(m => m.GameObjectId.Id).ToArray();
                },
            });
        }
        finally { AoeQuery.Evaluated -= Capture; }
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(centers, Has.Count.EqualTo(4));
        Assert.That(pools, Has.Length.EqualTo(4));
        Assert.That(party, Has.Length.EqualTo(8));
        foreach (var center in centers)
            Assert.That(pools.Count(pool => Vector3.Distance(pool, center) < .01f), Is.EqualTo(1));
        var stacks = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects
            .Where(e => e.Effect.ActionId is ActionId.AkhMornFirst or ActionId.AkhMornRest).ToArray();
        Assert.That(stacks, Has.Length.EqualTo(4));
        foreach (var stack in stacks)
            Assert.That(stack.Effect.Targets!.Select(t => t.Id.Id), Is.EquivalentTo(party));
    }

    private static void NorthwestOpening(object settings)
    {
        var plan = (DragonsongP6StateOverrides)settings;
        plan.AkhMornTarget = PartyRole.MainTank;
        plan.WrothLane = 0;
        plan.OrbLayout = 1;
    }

    [TestCase(1, 3.8f)]
    [TestCase(2, 2.75f)]
    [TestCase(3, 2.75f)]
    [TestCase(4, 2.75f)]
    public void EachPoolAllowsStandingThroughItsVisualCueUntilItsOwnContactTime(int drop, float delay)
    {
        float? spawned = null, firstBleed = null;
        var index = drop - 1;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.OffTank, Overrides = NorthwestOpening,
            StopAt = DragonsongP6State.AkhMornAt[index] - Offset + delay + .2f,
            Probe = p =>
            {
                if (spawned == null)
                {
                    if (Pools(p.World).Length < drop) return;
                    spawned = p.Time;
                }
                var player = p.Member(PartyRole.OffTank)!;
                if (p.Crossed(spawned.Value + 1.1f))
                {
                    var pools = Pools(p.World);
                    var point = pools[index];
                    // The second drop overlaps the first. Stand on its far side to isolate this timer.
                    if (drop == 2) point += 3f * Vector3.Normalize(point - pools[0]);
                    Assert.That(pools.Take(index).All(at => Vector3.Distance(at, point) > 6f), Is.True);
                    DebugBotControl.Enabled = false;
                    player.StopMoving();
                    player.SetPosition(point);
                }
                if (player.HasStatus(DragonsongP6State.AkhMornBleeding)) firstBleed ??= p.Time;
            },
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        var rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
        var release = rows.Where(r => r["kind"] == "ability" &&
            (r["id"] == ActionId.AkhMornFirst.ToString() || r["id"] == ActionId.AkhMornRest.ToString())).ElementAt(index);
        var released = float.Parse(release["t"], CultureInfo.InvariantCulture);
        var pool = rows.Where(r => r["kind"] == "eobj_spawn" && r["id"] == EObjId.AkhMorn.ToString()).ElementAt(index);
        var visual = rows.First(r => r["kind"] == "ac" && r["actor"] == pool["actor"] && r["id"] == "0x199" && r["p"] == "0x1");
        var activated = float.Parse(visual["t"], CultureInfo.InvariantCulture);
        Assert.That(activated - released, Is.EqualTo(1.2f).Within(2 * ScenarioRun.FrameSeconds));
        Assert.That(firstBleed - released, Is.EqualTo(delay).Within(2 * ScenarioRun.FrameSeconds), run.ToString);
        TestContext.Out.WriteLine($"Drop {drop} released at {released:F3}s, visual +{activated - released:F3}s, bleed +{firstBleed - released:F3}s.");
    }

    [Test]
    public void RecordedOverlappingPoolsAllowTheFullPartyToShareTheSecondHit()
    {
        var checkedHit = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.OffTank, StopAt = 78.79f - Offset, Overrides = NorthwestOpening,
            Configure = config => config.DragonsongRealDamage = true,
            Probe = p =>
            {
                var fake = (FakeBattleCharas)Natives.BattleCharas;
                var party = p.World.Party.ActiveMembers().ToArray();
                foreach (var member in party)
                {
                    if (p.Time < 77.45f - Offset) fake.Find(member.EntityId)!.Health = member.MaxHealth;
                    if (p.Time < 75.4f - Offset || p.Time > 77.56f - Offset) continue;
                    member.StopMoving();
                    member.SetPosition(p.Time < 77f - Offset ? new Vector3(-19.73f, 0, -10.08f) : new Vector3(-19.77f, 0, -10.65f));
                }
                if (!p.Crossed(78.76f - Offset)) return;
                var pools = Pools(p.World);
                Assert.That(pools, Has.Length.EqualTo(2));
                Assert.That(Vector3.Distance(pools[0], pools[1]), Is.InRange(.5f, .65f));
                Assert.That(party, Has.Length.EqualTo(8));
                foreach (var member in party)
                {
                    Assert.That(member.Health, Is.InRange(1u, member.MaxHealth - 1));
                    Assert.That(member.HasStatus(DragonsongP6State.AkhMornBleeding), Is.False);
                }
                checkedHit = true;
            },
        });
        Assert.That(run.Passed && checkedHit, Is.True, run.ToString);
        var actions = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Select(e => e.Effect.ActionId);
        Assert.That(actions.Where(id => id is ActionId.AkhMornFirst or ActionId.AkhMornRest),
            Is.EqualTo(new[] { ActionId.AkhMornFirst, ActionId.AkhMornRest }));
    }

    [TestCase("leave")]
    [TestCase("protected")]
    [TestCase("protect-after-contact")]
    [TestCase("remove")]
    [TestCase("raise")]
    public void ArmedPoolTicksOnceOnTheOriginalUnprotectedLifeWithoutAnotherStack(string mode)
    {
        var sawContact = false;
        var sawExit = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.OffTank, StopAt = 83.2f - Offset, Overrides = NorthwestOpening,
            WriteArtifactsOnFailure = false,
            Takeovers = [new(81.5f - Offset, new(-19.8f, -10.4f)), new(81.75f - Offset, new(0, 0))],
            Probe = p =>
            {
                var player = p.Member(PartyRole.OffTank)!;
                if (mode == "protected" && p.Crossed(81.4f - Offset)) p.Game.GodMode = true;
                if (p.Crossed(81.65f - Offset))
                {
                    Assert.That(player.HasStatus(DragonsongP6State.AkhMornBleeding), Is.EqualTo(mode != "protected"));
                    Assert.That(player.IsAlive(), Is.True);
                    sawContact = true;
                }
                if (!p.Crossed(81.85f - Offset)) return;
                Assert.That(Vector3.Distance(player.Position, Vector3.Zero), Is.LessThan(.1f));
                if (mode == "protect-after-contact") p.Game.GodMode = true;
                if (mode == "remove") player.RemoveStatus(DragonsongP6State.AkhMornBleeding);
                if (mode == "raise")
                {
                    player.ApplyDamage(player.Health, 7);
                    Assert.That(player.Dead, Is.True);
                    player.ReviveFromLimitBreak();
                    Assert.That(player.IsAlive(), Is.True);
                }
                sawExit = true;
            },
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        Assert.That(sawContact && sawExit, Is.True, run.ToString);
        Assert.That(run.Deaths, Has.Count.EqualTo(mode is "leave" or "raise" ? 1 : 0), run.ToString);
        if (mode == "leave")
        {
            var death = run.Deaths.Single();
            Assert.That(death.StatusId, Is.EqualTo(DragonsongP6State.AkhMornBleeding));
            Assert.That(death.Cause, Does.Contain("第 1 滩死亡轮回残火"));
            Assert.That(death.Time + Offset, Is.EqualTo(83f).Within(.04f));
        }
        Assert.That(((FakeBattleCharas)Natives.BattleCharas).ActionEffects
            .Count(e => e.Effect.ActionId == ActionId.AkhMornRest), Is.EqualTo(3));
    }

    [TestCase(PartyRole.CasterDps)]
    [TestCase(PartyRole.OffTank)]
    public void AFullHealthPlayerSurvivesTheRealSecondSharedHitWithTheOtherSeven(PartyRole player)
    {
        var checkedHit = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new()
        {
            PlayerRole = player, StopAt = 78.8f - Offset,
            Configure = config => config.DragonsongRealDamage = true,
            Overrides = value => ((DragonsongP6StateOverrides)value).AkhMornTarget = PartyRole.MainTank,
            Probe = p =>
            {
                var party = p.World.Party.ActiveMembers().ToArray();
                var fake = (FakeBattleCharas)Natives.BattleCharas;
                if (p.Time < 77.45f - Offset)
                    foreach (var member in party) fake.Find(member.EntityId)!.Health = member.MaxHealth;
                if (!p.Crossed(77.5f - Offset + DragonsongActions.AkhMornRest.Timing.DamageDelay + .1f)) return;
                Assert.That(party, Has.Length.EqualTo(8));
                foreach (var member in party) Assert.That(member.Health, Is.InRange(1u, member.MaxHealth - 1));
                checkedHit = true;
            },
        });
        Assert.That(run.Passed && checkedHit, Is.True, run.ToString);
    }

    [Test]
    public void CancelledOpeningProducesNoPoolsOrFollowupStacks()
    {
        var cancelled = false;
        var checkedFloor = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new()
        {
            StopAt = 82f - Offset,
            Probe = p =>
            {
                if (p.Crossed(71f - Offset))
                {
                    p.World.Children.OfType<SimEnemy>().Single(e => e.Casting.ActionId == ActionId.AkhMornFirst)
                        .CancelCast(CastCancelReason.Interrupted);
                    cancelled = true;
                }
                if (!p.Crossed(81.5f - Offset)) return;
                Assert.That(Pools(p.World), Is.Empty);
                checkedFloor = true;
            },
        });
        Assert.That(run.Passed && cancelled && checkedFloor, Is.True, run.ToString);
        Assert.That(((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Any(e =>
            e.Effect.ActionId is ActionId.AkhMornFirst or ActionId.AkhMornRest), Is.False);
    }
}
