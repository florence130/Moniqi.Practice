using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P6;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopP6Tests
{
    [Test]
    public void SecondMeteorSpreadPreservesTheRangedLimitBreakLineAndCoversAllSeatsWithTheScholar()
    {
        var formation = Enum.GetValues<PartyRole>().Select(TopP6Ai.SecondSpread).ToArray();
        Assert.That(formation[(int)PhysRangedDps], Is.EqualTo(TopP6Ai.Point(0, 13.5f)));
        Assert.That(formation[(int)CasterDps], Is.EqualTo(TopP6Ai.Point(TopP6Ai.Clock(CasterDps, meteor: true), 13.5f)));
        for (var i = 0; i < formation.Length; i++)
        {
            Assert.That(Vector2.Distance(formation[i], formation[(int)ShieldHealer]), Is.LessThan(15));
            for (var j = i + 1; j < formation.Length; j++)
                Assert.That(Vector2.Distance(formation[i], formation[j]), Is.GreaterThan(5.5f), $"{i}/{j}");
        }
    }

    [TestCase(22, CasterDps, 30, 3)]
    [TestCase(25, MeleeDpsA, 20, 4)]
    [TestCase(23, MeleeDpsB, 30, 5)]
    [TestCase(34, PhysRangedDps, 20, 6)]
    public void CrossSeatDpsUsesTheSelectedSpreadButCastsByJob(byte job, PartyRole seat, int fps, int seed)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Game), game);
        var run = new TopP6Opening();
        var failures = new List<string>();
        game.PartyMemberKilled += (role, reason, _, _) => failures.Add($"{game.Events.Elapsed:F2} {role} {reason}");
        game.MechanicFailed += reason => failures.Add($"{game.Events.Elapsed:F2} {reason}");
        var spread = false;
        var meteor = false;
        DebugBotControl.Enabled = PerRole.ForceSeats = true;
        try
        {
            game.ZoneIn(run.Phase.Zone, SessionMode.Local);
            game.StartScenario(new(run, new LocalPartyProvider { RoleOverride = seat, FixedDpsParty = true }, 0, 0, seed));
            for (var i = 0; i < fps * 246 && failures.Count == 0; ++i)
            {
                fake.Frame(1f / fps, game.Tick);
                if (!spread && game.Events.Elapsed >= 82.25f)
                {
                    var player = game.Player!;
                    Assert.That(player.Role, Is.EqualTo(seat));
                    var point = new Vector2(player.Position.X, player.Position.Z);
                    var clock = seat switch { MeleeDpsA => 5, MeleeDpsB => 3, PhysRangedDps => 7, _ => 1 };
                    Assert.That(Vector2.Distance(point, TopP6Ai.Point(clock, 9)), Is.LessThan(.5f));
                    spread = true;
                }
                if (!meteor && game.Events.Elapsed >= 181)
                {
                    var bard = game.World.Party.AllMembers().Single(m => m.Proxy!.ClassJob == 23);
                    Assert.That(bard.Position.Z, Is.LessThan(-13), "Physical ranged LB3 must cover both large meteors.");
                    meteor = true;
                }
            }
            Assert.That(failures, Is.Empty);
            Assert.That(spread && meteor, Is.True);
            Assert.That(run.P6!.MeteorsCleared, Is.True);
            var releases = run.P6.Breaks;
            Assert.That(releases, Has.Count.EqualTo(10));
            Assert.That(releases[3].User.Proxy!.ClassJob, Is.EqualTo(25));
            Assert.That(releases[4].User.Proxy!.ClassJob, Is.EqualTo(23));
            Assert.That(releases.Skip(1).Take(8).Select(b => b.User).Distinct().Count(), Is.EqualTo(8));
            Assert.That(releases.Count(b => b.User == game.Player), Is.EqualTo(job == 22 ? 2 : 1));
            // Count the effects actually sent by the boss and helpers. An AI
            // survival check alone would also pass if a wave failed to fire.
            var effects = fake.BattleCharas.ActionEffects.Select(e => e.Effect.ActionId).ToArray();
            void Count(uint id, int expected) =>
                Assert.That(effects.Count(action => action == id), Is.EqualTo(expected), $"action {id}");
            Count(ActionId.CosmoMemory, 1);
            Count(ActionId.FlashGale, 20);
            Count(ActionId.CosmoArrowOmen, 12);
            Count(ActionId.CosmoArrowDamage, 72);
            Count(ActionId.CosmoDive_7BA7, 4);
            Count(ActionId.CosmoDive_7BA8, 2);
            Count(ActionId.WaveCannonProtean, 16);
            Count(ActionId.WaveCannonWildCharge, 2);
            Count(ActionId.WaveCannon_7BAD, 8);
            Count(ActionId.WaveCannon_7BAE, 48);
            Count(ActionId.WaveCannon_7BAF, 96);
            Count(ActionId.MeteorPuddle, 8);
            Count(ActionId.MeteorSpread, 16);
            Count(ActionId.MeteorFlare, 3);
            Count(ActionId.MeteorStack, 1);
            Count(ActionId.MagicNumber, 2);
        }
        finally
        {
            DebugBotControl.Enabled = PerRole.ForceSeats = false;
        }
    }

    [Test]
    public void FinalCastReleaseDoesNotClearOrEndTheNumericalPullBeforeTheTerminalCheck()
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P6);
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 6, new()
        {
            CreateScenario = () => run, PlayerRole = MeleeDpsA, StopAt = TopP6.EnrageAt + 1,
            WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                // Exercise all ten assigned releases without an ordinary damage rotation.
                // The meteors should die, leaving Alpha Omega alive after the cast bar.
                var party = probe.World.Party;
                var encounter = party.LimitBreakEncounter!;
                foreach (var member in party.AllMembers())
                    if (encounter.AssignedLimitBreak(member) is { } aim)
                        party.TryAssignedLimitBreak(member, aim);
                if (!probe.Crossed(TopP6.RunAt + 16.5f) && !probe.Crossed(TopP6.EnrageAt - .1f)) return;
                Assert.That(run.P6!.MeteorsCleared, Is.True);
                Assert.That(run.P6.Breaks, Has.Count.EqualTo(10));
                Assert.That(run.Boss, Is.SameAs(encounter.LimitBreakTargets(probe.Game.Player!).Single()));
                Assert.That(run.Boss!.Health, Is.InRange(1u, TopP6.Health - 1));
                Assert.That(run.CanComplete || run.P6.Expired || probe.World.SimEvents.Meter.Finished, Is.False);
                ++checks;
            }
        });
        Assert.That(result.Failure, Is.Null, result.ToString());
        Assert.That(checks, Is.EqualTo(2), result.ToString());
        Assert.That(result.Deaths.Count, Is.EqualTo(8), result.ToString());
        Assert.That(result.Deaths.All(d => d.ActionId == ActionId.RunDynamis &&
            MathF.Abs(d.Time - TopP6.EnrageAt) < .05f), Is.True, result.ToString());
    }

    [TestCase("far", ActionId.FlashGale)]
    [TestCase("unprotected", ActionId.FlashGale)]
    [TestCase("missed-puddle", ActionId.WaveCannon_7BAF)]
    [TestCase("missed-meteors", ActionId.MeteorExplosion)]
    [TestCase("no-tank", ActionId.MagicNumber)]
    [TestCase("no-heal", ActionId.MagicNumber)]
    public void RealPositionsAndReceivedEffectsDecideTheFailure(string error, uint expected)
    {
        var run = new TopP6Opening();
        var changed = false;
        var cursePresent = false;
        var result = ScenarioRun.Execute(typeof(TopP6Opening), 0, 63, new()
        {
            CreateScenario = () => run, PlayerRole = MeleeDpsA, WriteArtifactsOnFailure = false,
            StopAt = error is "far" or "unprotected" ? 18 : error == "missed-puddle" ? 69 : 222,
            Probe = probe =>
            {
                var party = probe.World.Party;
                if (probe.Crossed(15.8f) && error is "far" or "unprotected")
                {
                    if (error == "far")
                    {
                        var player = probe.Game.Player!;
                        player.StopMoving();
                        player.SetPosition(new System.Numerics.Vector3(-18, 0, 0));
                    }
                    else probe.Member(MainTank)!.RemoveStatus(StatusId.BrilliantDynamis);
                    changed = true;
                }
                if (error == "missed-puddle" && probe.Crossed(TopP6.FirstUnlimited + 12.35f))
                {
                    var player = probe.Game.Player!;
                    player.StopMoving();
                    player.SetPosition(Vector3.Zero);
                    changed = true;
                }
                if (error == "missed-meteors" && probe.Crossed(186) ||
                    error == "no-tank" && probe.Crossed(205) ||
                    error == "no-heal" && probe.Crossed(211))
                {
                    party.LimitBreak.SetBotUsageDisabled(true);
                    changed = true;
                }
                if (error == "no-heal" && probe.Crossed(215))
                    cursePresent = party.AllMembers().All(m =>
                        m.ActiveStatuses.Any(s => s.StatusId == StatusId.MagicNumber));
            }
        });
        Assert.That(result.Failure, Is.Null, result.ToString());
        Assert.That(changed, Is.True, result.ToString());
        Assert.That(result.Deaths.Any(d => d.ActionId == expected), Is.True, result.ToString());
        if (error == "no-heal") Assert.That(cursePresent, Is.True, result.ToString());
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OnlyTheActiveAlphaOmegaCanFinishNumericalCombat(bool original)
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P6);
        var checkedResult = false;
        var reported = false;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 6, new()
        {
            CreateScenario = () => run, PlayerRole = MeleeDpsA,
            StopAt = original ? 1 + SimEnemy.DefaultCorpseFadeDelay + SimEnemy.CorpseFadeDuration + 2 : 4,
            WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                var world = probe.World;
                if (probe.Crossed(1))
                {
                    Assert.That(run.CanComplete, Is.False);
                    var target = original ? run.Boss! : world.SpawnEnemy(new(BNpcBaseId.AlphaOmega, BNpcNameId.AlphaOmega,
                        TopConstants.Level, Targetable: true, MaxHealth: TopP6.Health))!;
                    target.ApplyDamage(target.Health, 75, source: probe.Game.Player);
                    Assert.That(target.Dead, Is.True);
                    Assert.That(run.P6!.Cleared, Is.False, "The damage receipt is still queued.");
                    Assert.That(GameRuntimeControlAdapter.DutyComplete(run, SessionStatus.Succeeded), Is.False);
                }
                if (probe.Game.Status == SessionStatus.Succeeded)
                {
                    Assert.That(probe.Game.CaptureLastRun()?.outcome, Is.EqualTo("clear"));
                    reported = GameRuntimeControlAdapter.DutyComplete(run, probe.Game.LastRun?.Status);
                }
                if (!probe.Crossed(1.1f)) return;
                Assert.That(run.P6!.Cleared, Is.EqualTo(original));
                Assert.That(run.CanComplete, Is.EqualTo(original));
                Assert.That(world.SimEvents.Meter.Finished, Is.EqualTo(original));
                foreach (var status in Enum.GetValues<SessionStatus>())
                    Assert.That(GameRuntimeControlAdapter.DutyComplete(run, status),
                        Is.EqualTo(original && status == SessionStatus.Succeeded), status.ToString());
                Assert.That(GameRuntimeControlAdapter.DutyComplete(run, null), Is.False);
                Assert.That(((ICombatEncounter90)run).TargetsFor(probe.Game.Player!).Count, Is.EqualTo(original ? 0 : 1));
                Assert.That(world.Party.AllMembers().All(m => m.HasStatus(StatusId.QuickeningDynamis)), Is.EqualTo(!original));
                checkedResult = true;
            }
        });
        Assert.That(checkedResult && result.Passed, Is.True, result.ToString());
        Assert.That(reported, Is.EqualTo(original), result.ToString());
    }

    [Test]
    public void OpeningThroughBothNumbersUsesTenActualPartyReleases()
    {
        var turns = new HashSet<int>();
        for (var seed = 0; seed < 8; ++seed)
        {
            var run = new TopP6Opening();
            var checks = 0;
            var steps = 0;
            var lastBait = Vector3.Zero;
            var firstTell = Vector3.Zero;
            var startDirection = Vector3.Zero;
            var result = ScenarioRun.Execute(typeof(TopP6Opening), 0, seed, new()
            {
                CreateScenario = () => run, PlayerRole = (PartyRole)seed,
                WriteArtifactsOnFailure = false, StopAt = TopP6.EnrageAt - .25f,
                Probe = probe =>
                {
                    var party = probe.World.Party;
                    var phase = run.P6!;
                    if (probe.Crossed(1))
                    {
                        Assert.That(run.Phase, Is.SameAs(TopZone.P6));
                        Assert.That(run.Boss!.HitboxRadius, Is.EqualTo(13).Within(.001));
                        Assert.That(((ICombatEncounter90)run).Sync, Is.EqualTo(CombatJobSync.Standalone));
                        Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(3));
                        Assert.That(TopDynamis.Read(party, 4), Is.Not.Null);
                        ++checks;
                    }
                    if (probe.Crossed(13.8f))
                    {
                        Assert.That(phase.Breaks.Count, Is.EqualTo(1));
                        Assert.That(party.LimitBreak.FilledBars, Is.Zero);
                        Assert.That(TopDynamis.Read(party, 4), Is.Not.Null);
                        ++checks;
                    }
                    if (probe.Crossed(15))
                    {
                        Assert.That(party.AllMembers().All(m => !m.HasStatus(StatusId.QuickeningDynamis) &&
                            m.HasStatus(StatusId.BrilliantDynamis)), Is.True);
                        Assert.That(run.Boss!.HasStatus(StatusId.CodeMi), Is.True);
                        Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(1));
                        ++checks;
                    }
                    if (probe.Crossed(28.1f))
                    {
                        Assert.That(probe.Member(MainTank)!.Position.Z, Is.LessThan(-5));
                        Assert.That(party.FilledSlots().Where(s => s.role != MainTank)
                            .All(s => s.member.Position is { X: < -5, Z: > 5 }), Is.True);
                        ++checks;
                    }
                    if (probe.Crossed(43.2f))
                    {
                        Assert.That(probe.Member(MainTank)!.Position is { X: < 0, Z: < 0 }, Is.True);
                        Assert.That(probe.Member(OffTank)!.Position.X, Is.GreaterThan(0));
                        Assert.That(party.FilledSlots().Where(s => !s.role.IsTank())
                            .All(s => s.member.Position is { X: < -8, Z: > 8 }), Is.True);
                        ++checks;
                    }
                    var waveAt = steps < 6 ? TopP6.FirstUnlimited : TopP6.SecondUnlimited;
                    if (probe.Crossed(waveAt + .6f) || probe.Crossed(waveAt + 1.6f))
                    {
                        var tells = probe.World.Children.OfType<SimEnemy>().Where(e => e.IsActive &&
                            e.BNpcBaseId == BNpcBaseId.OmegaHelper && MathF.Abs(e.Position.Length() - 24) < .1f)
                            .Select(e => Vector3.Normalize(e.Position)).ToArray();
                        if (probe.Crossed(waveAt + .6f)) firstTell = tells.Single();
                        else
                        {
                            var next = tells.Single(p => Vector3.Dot(firstTell, p) < .99f);
                            var turn = Math.Sign(firstTell.X * next.Z - firstTell.Z * next.X);
                            turns.Add(turn);
                            startDirection = Vector3.Transform(firstTell, Matrix4x4.CreateRotationY(turn * 3 * MathF.PI / 8));
                        }
                    }
                    if (steps < 12 && probe.Crossed(waveAt + 11.6f + 2 * (steps % 6)))
                    {
                        if (steps == 6) lastBait = Vector3.Zero;
                        var current = probe.Member(MeleeDpsB)!.Position;
                        if (steps % 6 < 2)
                            Assert.That(Vector3.Dot(Vector3.Normalize(current), startDirection), Is.GreaterThan(.999f),
                                $"seed {seed}, bait {steps}, expected direction {startDirection}, actual {current}");
                        Assert.That(Vector3.Distance(lastBait, current), Is.InRange(6.7f, 7.1f), $"bait {steps}");
                        Assert.That(party.AllMembers().All(m => Vector3.Distance(current, m.Position) < .2f), Is.True);
                        lastBait = current;
                        ++steps;
                    }
                    if (probe.Crossed(82.3f) || probe.Crossed(116.7f))
                    {
                        PartyRole[] clockwise = [MainTank, CasterDps, OffTank, MeleeDpsB,
                            ShieldHealer, MeleeDpsA, RegenHealer, PhysRangedDps];
                        for (var i = 0; i < clockwise.Length; ++i)
                        {
                            var angle = i * MathF.PI / 4;
                            var direction = new Vector3(MathF.Sin(angle), 0, -MathF.Cos(angle));
                            var actual = probe.Member(clockwise[i])!.Position;
                            Assert.That(Vector3.Dot(Vector3.Normalize(actual), direction), Is.GreaterThan(.97f),
                                $"{clockwise[i]} at {actual}, seed {seed}");
                        }
                        ++checks;
                    }
                    if (probe.Crossed(180))
                    {
                        Assert.That(phase.Meteors.Count(m => m.Health == TopP6.MeteorHealth), Is.EqualTo(2));
                        Assert.That(phase.Meteors.Count(m => m.Health == TopP6.CometHealth), Is.EqualTo(6));
                        ++checks;
                    }
                    if (probe.Crossed(187.5f))
                    {
                        Assert.That(phase.Meteors.Where(m => m.IsAlive()).Select(m => m.BNpcBaseId),
                            Is.EqualTo(new[] { BNpcBaseId.CosmoMeteor, BNpcBaseId.CosmoMeteor }));
                        ++checks;
                    }
                    if (probe.Crossed(TopP6.FlareAt + .2f))
                    {
                        var rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
                        var markers = rows.Where(row => row["kind"] is "ac" or "ac_self" && row["id"] == "0x22" &&
                            float.Parse(row["t"], System.Globalization.CultureInfo.InvariantCulture) >= TopP6.MeteorAt).ToList();
                        Assert.That(markers, Has.Count.EqualTo(3));
                        foreach (var role in phase.Flares)
                        {
                            var id = probe.Member(role)!.EntityId;
                            var marker = markers.Single(row => row["actor"] == id.ToString("X8"));
                            Assert.That(marker["p"], Is.EqualTo(SimTimeline.Params(346, id)));
                            Assert.That(float.Parse(marker["t"], System.Globalization.CultureInfo.InvariantCulture),
                                Is.EqualTo(TopP6.FlareAt).Within(.1f));
                        }
                        ++checks;
                    }
                    if (probe.Crossed(209)) Assert.That(phase.MagicNumbersResolved, Is.Zero);
                    if (probe.Crossed(220)) Assert.That(phase.MagicNumbersResolved, Is.EqualTo(1));
                    if (probe.Crossed(245))
                    {
                        Assert.That(phase.MeteorsCleared, Is.True);
                        Assert.That(phase.MagicNumbersResolved, Is.EqualTo(2));
                        Assert.That(phase.Breaks.Select(b => ((ISimPartyMember)b.User).Role), Is.EqualTo(new[]
                        {
                            MainTank, MeleeDpsB, MeleeDpsA, CasterDps, PhysRangedDps,
                            MainTank, ShieldHealer, OffTank, RegenHealer, MeleeDpsA
                        }), () => string.Join(" ", phase.Breaks.Select(b => $"{b.At:F2}/{b.Action}")));
                        Assert.That(party.AllMembers().All(m => !m.HasStatus(StatusId.BrilliantDynamis) &&
                            m.HasStatus(StatusId.SparkOfDynamis) && !m.ActiveStatuses.Any(s => s.StatusId == StatusId.MagicNumber)), Is.True);
                        Assert.That(party.LimitBreak.FilledBars, Is.Zero);
                        ++checks;
                    }
                }
            });
            Assert.That(result.Passed, Is.True,
                () => $"seed {seed} after {checks} checks\n{result}\n{string.Join("\n", result.Warnings.TakeLast(3))}");
            Assert.That(result.Warnings.Where(w => w.Contains("threw")), Is.Empty);
            Assert.That(steps, Is.EqualTo(12));
            Assert.That(checks, Is.EqualTo(11), result.ToString());
        }
        Assert.That(turns, Is.EquivalentTo(new[] { -1, 1 }));
    }
}
