using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState;

namespace AnoMech.Tests;

public sealed class DragonsongP3WheelTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new();
        internal readonly SimEnemy Boss;
        internal readonly DragonsongFight Fight;
        internal SimCharacter Player => Game.World.Party.Player!;
        internal Fixture()
        {
            Fake.BattleCharas.Player.ClassJob = 25;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
            DalamudServices.Install(nameof(Plugin.Game), Game);
            var scenario = new DragonsongP3DiveFromGraceScenario();
            Game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
            Game.StartScenario(new(scenario, new LocalPartyProvider { RoleOverride = PartyRole.CasterDps }, null, 0, 2026));
            Step(.1f);
            Game.Events.Clear();
            Game.Events.Add(220, () => { });
            Boss = Game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Nidhogg);
            Fight = DragonsongFight.Of(Game.World)!;
            Fight.SourceOwnsActions = true;
            foreach (var member in Game.World.Party.ActiveMembers())
            {
                var native = Fake.BattleCharas.Find(member.EntityId)!;
                native.Health = native.MaxHealth = 150_000;
                member.StopMoving();
                member.SetPosition(Bearing(180, 12));
            }
        }

        internal void Step(float seconds)
        {
            for (var left = seconds; left > .0001f; left -= 1f / 60f)
                Fake.Frame(MathF.Min(left, 1f / 60f), Game.Tick);
        }
        public void Dispose() => Game.Dispose();
    }

    private static uint[] Combo(bool lashFirst) =>
    [
        lashFirst ? ActionId.LashAndGnash : ActionId.GnashAndLash,
        ActionId.EyeOfTheTyrant,
        lashFirst ? ActionId.LashingWheel : ActionId.GnashingWheel,
        lashFirst ? ActionId.GnashingWheel : ActionId.LashingWheel,
    ];

    [Test, Category("InstalledClientIntegration")]
    public void InstalledChineseBarsAndNativeTimelinesMatchTheTwoHitShapes()
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!Directory.Exists(path)) Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK to check Nidhogg's installed action rows.");
        using var client = new Lumina.GameData(path!, new Lumina.LuminaOptions
        {
            DefaultExcelLanguage = Lumina.Data.Language.ChineseSimplified,
        });
        var sheet = client.GetExcelSheet<Lumina.Excel.Sheets.Action>()
            ?? throw new InvalidOperationException("The installed CN Action sheet is unavailable.");
        void Check(uint id, string name, int cast, int type, int range, uint timeline, string? effect = null)
        {
            var row = sheet.GetRow(id);
            Assert.That(row.Name.ToString(), Is.EqualTo(name));
            Assert.That(row.Cast100ms, Is.EqualTo(cast), name);
            Assert.That(row.CastType, Is.EqualTo(type), name);
            Assert.That(row.EffectRange, Is.EqualTo(range), name);
            Assert.That(row.AnimationEnd.RowId, Is.EqualTo(timeline), name);
            var animation = row.AnimationEnd.ValueNullable ?? throw new InvalidOperationException($"Missing timeline for {name}.");
            var key = animation.Key.ToString().Replace("[SKL_ID]", "m0711");
            var track = client.GetFile($"chara/action/{key}.tmb");
            Assert.That(track, Is.Not.Null, name);
            if (effect != null)
                Assert.That(System.Text.Encoding.ASCII.GetString(track!.Data), Does.Contain(effect), name);
        }
        Check(ActionId.GnashAndLash, "牙尾连旋", 76, 1, 0, 1378);
        Check(ActionId.LashAndGnash, "尾牙连旋", 76, 1, 0, 1378);
        Check(ActionId.EyeOfTheTyrant, "暴君之瞳", 0, 2, 6, 3204, "m0285sp_18");
        Check(ActionId.GnashingWheel, "锐牙大回旋", 0, 2, 8, 3205, "m0711sp_05c0x");
        Check(ActionId.LashingWheel, "邪尾大回旋", 0, 10, 40, 3207, "m0711sp_07c0x");
    }

    [Test]
    public void IndependentSeededBarsCoverAllFourPairsAndKeepForcedPracticeOrders()
    {
        var pairs = new HashSet<(bool, bool)>();
        for (var seed = 0; seed < 128; seed++)
        {
            var state = new DragonsongP3DiveFromGraceState(new Rng(seed));
            var replay = new DragonsongP3DiveFromGraceState(new Rng(seed));
            var pair = (state.LashFirst, state.SecondLashFirst);
            pairs.Add(pair);
            Assert.That((replay.LashFirst, replay.SecondLashFirst), Is.EqualTo(pair));
            var forced = new DragonsongP3DiveFromGraceState(new Rng(seed), new() { LashFirst = state.LashFirst });
            Assert.That(forced.SecondLashFirst, Is.EqualTo(state.LashFirst));
        }
        Assert.That(pairs.Count, Is.EqualTo(4));
    }

    [TestCase(.5f)]
    [TestCase(1f)]
    [TestCase(3f)]
    public void ContinuousP3EntryPlaysAllFourSeededOrdersWithoutPracticeOverrides(float clockRate)
    {
        var seen = new HashSet<(bool, bool)>();
        for (var seed = 0; seed < 128 && seen.Count < 4; seed++)
        {
            var rolls = new DragonsongP3DiveFromGraceState(new Rng(seed));
            if (!seen.Add((rolls.LashFirst, rolls.SecondLashFirst))) continue;
            int observed = 0, checkedWheels = 0;
            float holdUntil = 0;
            bool stayInside = false;
            var run = ScenarioRun.Execute(typeof(DragonsongRunFrom), 0, seed, new()
            {
                CreateScenario = () => new DragonsongRunFrom(new DragonsongP3DiveFromGraceScenario()),
                Configure = config => config.DragonsongRealDamage = true,
                // At 3x only simulated characters move on the encounter clock.
                // Check the real-time player separately against their actual position.
                BeforeScenario = clockRate > 1
                    ? world => world.ApplyParty(PartyPresets.Standard.Select(p => (PartySlot?)new BotSlot(p)).ToArray())
                    : null,
                StopAt = 61,
                Probe = p =>
                {
                    if (p.Crossed(.1f))
                    {
                        p.Game.GodMode = true;
                        p.Game.EventTimeScale = clockRate;
                    }
                    var sent = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
                    for (; observed < sent.Count; observed++)
                    {
                        var id = sent[observed].Effect.ActionId;
                        if (id is not (ActionId.GnashingWheel or ActionId.LashingWheel)) continue;
                        stayInside = id == ActionId.LashingWheel;
                        holdUntil = p.Time + MathF.Max(.89f, clockRate * (stayInside ? 21 : 19) / 30f);
                        checkedWheels++;
                    }
                    if (p.Time >= holdUntil - .001f) return;
                    foreach (var (role, member) in p.World.Party.FilledSlots())
                    {
                        var position = member.Position;
                        var radius = new Vector2(position.X, position.Z).Length();
                        if ((radius <= 8) != stayInside)
                            Assert.Fail($"Seed {seed} at {clockRate}x, wheel {checkedWheels}: {role} crossed 8y at {p.Time:F3} before {holdUntil:F3}, radius {radius:F3}.");
                    }
                },
            });
            Assert.That(run.Passed, Is.True, run.ToString);
            Assert.That(checkedWheels, Is.EqualTo(4));
            var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
            var boss = effects.Single(e => e.Effect.ActionId == ActionId.FinalChorus).Source;
            var chain = effects.Where(e => e.Effect.ActionId is >= ActionId.GnashAndLash and <= ActionId.LashingWheel).ToArray();
            Assert.That(chain.Select(e => e.Source), Is.All.EqualTo(boss));
            Assert.That(chain.Select(e => e.Effect.ActionId), Is.EqualTo(Combo(rolls.LashFirst).Concat(Combo(rolls.SecondLashFirst))));
            foreach (var (_, effect) in chain.Where(e => e.Effect.ActionId == ActionId.EyeOfTheTyrant))
                Assert.That(effect.Targets, Has.Count.EqualTo(5));
            foreach (var (_, effect) in chain.Where(e => e.Effect.ActionId is ActionId.LashingWheel or ActionId.GnashingWheel))
                Assert.That(effect.Targets!.Select(t => t.Id.ObjectId), Is.EqualTo(new[] { boss }));
            Assert.That(effects.Count(e => e.Effect.ActionId == ActionId.DarkdragonDive), Is.EqualTo(8));
            Assert.That(effects.Any(e => e.Effect.ActionId == ActionId.DarkdragonDiveFail), Is.False);
            TestContext.Out.WriteLine($"P3 seed {seed} at {clockRate}x released {string.Join(", ", chain.Select(e => e.Effect.ActionId))}");
        }
        Assert.That(seen.Count, Is.EqualTo(4));
    }

    [TestCase(0)]
    [TestCase(2)]
    [TestCase(5)]
    [TestCase(11)]
    public void AcceleratedLocalPartyKeepsBothFivePersonStacksAndChecksTheActualPlayerPosition(int seed)
    {
        var positions = new List<(uint Player, float Distance)>();
        var run = ScenarioRun.Execute(typeof(DragonsongRunFrom), 0, seed, new()
        {
            CreateScenario = () => new DragonsongRunFrom(new DragonsongP3DiveFromGraceScenario()),
            Configure = config => config.DragonsongRealDamage = true,
            StopAt = 60,
            Probe = p =>
            {
                if (p.Crossed(.1f))
                {
                    p.Game.GodMode = true;
                    p.Game.EventTimeScale = 3f;
                }
                if (!p.Crossed(1f)) return;
                var boss = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Nidhogg);
                var player = p.World.Party.Player!;
                ((FakeBattleChara)boss.Proxy!).ActionEffectReceiptOverride = e =>
                {
                    if (e.ActionId is ActionId.LashingWheel or ActionId.GnashingWheel)
                        positions.Add((player.EntityId, Vector3.Distance(DragonsongHelpers.Flat(player.Position), DragonsongHelpers.Flat(boss.Position))));
                    return null;
                };
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
        var bossId = effects.Single(e => e.Effect.ActionId == ActionId.FinalChorus).Source;
        var chain = effects.Where(e => e.Effect.ActionId is >= ActionId.GnashAndLash and <= ActionId.LashingWheel).ToArray();
        var rolls = new DragonsongP3DiveFromGraceState(new Rng(seed));
        Assert.That(chain.Select(e => e.Source), Is.All.EqualTo(bossId));
        Assert.That(chain.Select(e => e.Effect.ActionId), Is.EqualTo(Combo(rolls.LashFirst).Concat(Combo(rolls.SecondLashFirst))));
        Assert.That(effects.Count(e => e.Effect.ActionId == ActionId.DarkdragonDive), Is.EqualTo(8));
        Assert.That(effects.Any(e => e.Effect.ActionId == ActionId.DarkdragonDiveFail), Is.False, $"Seed {seed} missed a tower after a wheel.");
        foreach (var (_, effect) in chain.Where(e => e.Effect.ActionId == ActionId.EyeOfTheTyrant))
            Assert.That(effect.Targets, Has.Count.EqualTo(5));
        var wheels = chain.Where(e => e.Effect.ActionId is ActionId.LashingWheel or ActionId.GnashingWheel).ToArray();
        Assert.That(positions, Has.Count.EqualTo(4));
        for (var i = 0; i < wheels.Length; i++)
        {
            var (player, distance) = positions[i];
            var hit = wheels[i].Effect.ActionId == ActionId.GnashingWheel ? distance <= 8 : distance is > 8 and <= 40;
            Assert.That(wheels[i].Effect.Targets!.Select(t => t.Id.ObjectId),
                Is.EquivalentTo(hit ? new[] { bossId, player } : new[] { bossId }), $"wheel {i}, distance {distance}");
        }
    }

    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void BothCombosHaveOneReleasePerStepFromTheOriginalBoss(bool first, bool second)
    {
        uint boss = 0;
        var releases = new List<float>();
        var bars = new List<uint>();
        var expectedStacks = new List<uint[]>();
        var seen = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 2026, new()
        {
            StopAt = 60,
            Overrides = o =>
            {
                var settings = (DragonsongP3DiveFromGraceStateOverrides)o;
                settings.LashFirst = first;
                settings.SecondLashFirst = second;
                settings.JumpOrder = Enum.GetValues<PartyRole>();
            },
            Probe = p =>
            {
                if (p.Crossed(1))
                {
                    boss = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Nidhogg).EntityId;
                    var members = Enum.GetValues<PartyRole>().Select(r => p.Member(r)!.EntityId).ToArray();
                    expectedStacks.Add(members[3..]);
                    expectedStacks.Add(members[..5]);
                }
                if (p.Crossed(23) || p.Crossed(45))
                {
                    var actor = p.World.Children.OfType<SimEnemy>().Single(e => e.EntityId == boss);
                    Assert.That(actor.Proxy!.IsCasting, Is.True);
                    bars.Add(actor.Proxy.CastActionId);
                }
                var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
                for (; seen < effects.Count; seen++)
                    if (effects[seen].Effect.ActionId is >= ActionId.GnashAndLash and <= ActionId.LashingWheel)
                        releases.Add(p.Time);
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(run.Warnings, Is.Empty);
        var actions = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects
            .Where(e => e.Effect.ActionId is >= ActionId.GnashAndLash and <= ActionId.LashingWheel).ToArray();
        Assert.That(bars, Is.EqualTo(new[] { Combo(first)[0], Combo(second)[0] }));
        Assert.That(actions.Select(e => e.Effect.ActionId), Is.EqualTo(Combo(first).Concat(Combo(second))));
        Assert.That(actions.Select(e => e.Source), Is.All.EqualTo(boss));
        for (var pair = 0; pair < 2; pair++)
        {
            var i = pair * 4;
            var stack = actions[i + 1].Effect;
            Assert.That(stack.Targets!.Select(t => t.Id.ObjectId), Is.EquivalentTo(expectedStacks[pair]));
            Assert.That(expectedStacks[pair], Does.Contain(stack.AnimationTarget?.ObjectId));
            Assert.That(releases[i + 1], Is.EqualTo(EyeAt[pair]).Within(.10f));
            Assert.That(releases[i + 1] - releases[i], Is.EqualTo(.267f).Within(.025f));
            Assert.That(releases[i + 2] - releases[i + 1], Is.EqualTo(3.41f).Within(.05f));
            Assert.That(releases[i + 3] - releases[i + 2], Is.EqualTo(3.12f).Within(.04f));
            foreach (var (_, effect) in actions.Skip(i + 2).Take(2))
            {
                Assert.That(effect.AnimationTarget?.ObjectId, Is.EqualTo(boss));
                Assert.That(effect.Targets!.Select(t => t.Id.ObjectId), Is.EqualTo(new[] { boss }));
                Assert.That(effect.Targets!.Single().Effects, Is.EqualTo(new[] { ActionEffectEntry.ActionMarker(effect.ActionId) }));
            }
        }
    }

    [TestCase("cancel", 27f, 0)]
    [TestCase("replace", 28f, 0)]
    [TestCase("failed release", 29f, 0)]
    [TestCase("context", 30.35f, 1)]
    [TestCase("replace", 31f, 2)]
    [TestCase("instant", 31f, 2)]
    [TestCase("defeat", 34.5f, 3)]
    public void RetiredBarCannotLeaveFollowUps(string change, float at, int expected)
    {
        var changed = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 2026, new()
        {
            StopAt = 38f,
            Probe = p =>
            {
                if (p.Crossed(.2f)) p.Game.GodMode = true;
                if (!p.Crossed(at)) return;
                var actor = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Nidhogg);
                changed = true;
                if (change == "cancel") actor.CancelCast(CastCancelReason.Interrupted);
                else if (change == "replace") actor.Cast(DragonsongActions.Drachenlance);
                else if (change == "instant") actor.Cast(DragonsongActions.Shown(ActionId.FinalChorus));
                else if (change == "failed release")
                    ((FakeBattleChara)actor.Proxy!).ActionEffectReceiptOverride = e =>
                        e.ActionId is ActionId.LashAndGnash or ActionId.GnashAndLash ? 0u : null;
                else if (change == "context") p.World.SetDamageContext("new P3 block");
                else actor.Defeat(corpseFadeDelay: 10);
            },
            WriteArtifactsOnFailure = false,
        });
        Assert.That(changed, Is.True, run.ToString);
        Assert.That(run.Failure, Is.Null, run.ToString);
        var actions = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
        Assert.That(actions.Count(e => e.Effect.ActionId is >= ActionId.GnashAndLash and <= ActionId.LashingWheel), Is.EqualTo(expected));
    }

    [TestCase(true, 7.95f, false)]
    [TestCase(true, 8f, false)]
    [TestCase(true, 8.05f, true)]
    [TestCase(false, 7.95f, true)]
    [TestCase(false, 8f, true)]
    [TestCase(false, 8.05f, false)]
    public void WheelSnapshotsTheCorrectSideOfTheEightYalmBoundaryAroundTheBoss(bool lash, float distance, bool hit)
    {
        using var f = new Fixture();
        var center = new Vector3(2, 0, -3);
        f.Boss.SetPosition(center);
        f.Player.SetPosition(center + Vector3.UnitX * distance);
        var before = f.Player.Health;
        var action = lash ? DragonsongActions.LashingWheel : DragonsongActions.GnashingWheel;
        f.Boss.Cast(action, f.Boss);
        var packet = f.Fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == action.ActionId);
        Assert.That(packet.Source, Is.EqualTo(f.Boss.EntityId));
        Assert.That(packet.Effect.AnimationTarget, Is.EqualTo(f.Boss.GameObjectId));
        Assert.That(packet.Effect.Targets!.Any(t => t.Id == f.Player.GameObjectId), Is.EqualTo(hit));
        Assert.That(packet.Effect.Targets!.Single(t => t.Id == f.Boss.GameObjectId).Effects,
            Is.EqualTo(new[] { ActionEffectEntry.ActionMarker(action.ActionId) }));
        f.Player.SetPosition(center + Vector3.UnitX * (distance <= 8 ? 10 : 6));
        f.Step(.85f);
        Assert.That(f.Player.Health, Is.EqualTo(before));
        Assert.That(f.Player.FindStatus(StatusId.DamageDown, f.Boss.GameObjectId), Is.Null);
        f.Step(.1f);
        Assert.That(f.Player.IsAlive(), Is.True);
        var status = f.Player.FindStatus(StatusId.DamageDown, f.Boss.GameObjectId);
        Assert.That(status != null, Is.EqualTo(hit));
        if (hit)
        {
            Assert.That(before - f.Player.Health, Is.InRange(19_000u, 21_000u));
            Assert.That(status!.RemainingTime, Is.InRange(179.85f, 180f));
            f.Fight.EncounterTargetEffects(f.Player).Single().ConfirmCurrent();
        }
        else Assert.That(f.Player.Health, Is.EqualTo(before));
    }

    [Test]
    public void ASecondClipRefreshesOneConfirmedWindowAndDoesNotAcceptUnconfirmedChanges()
    {
        using var f = new Fixture();
        f.Player.SetPosition(Bearing(0, 6));
        f.Boss.Cast(DragonsongActions.GnashingWheel, f.Boss);
        f.Step(3.12f);
        var first = f.Fight.EncounterTargetEffects(f.Player).Single();
        Assert.That(first.Status.RemainingTime, Is.LessThan(178f));
        f.Player.SetPosition(Bearing(0, 10));
        f.Boss.Cast(DragonsongActions.LashingWheel, f.Boss);
        f.Step(.96f);
        var second = f.Fight.EncounterTargetEffects(f.Player).Single();
        Assert.That(second, Is.SameAs(first));
        Assert.That(second.Status.Stacks, Is.EqualTo(1));
        Assert.That(second.Status.RemainingTime, Is.InRange(179.85f, 180f));
        second.ConfirmCurrent();
        second.Status.Reapply(180, 0);
        Assert.Throws<InvalidOperationException>(second.ConfirmCurrent);
    }

    [Test]
    public void MissingNativeWheelReleaseCannotApplyDamageDownOrSpendHp()
    {
        using var f = new Fixture();
        f.Player.SetPosition(Bearing(0, 6));
        var before = f.Player.Health;
        ((FakeBattleChara)f.Boss.Proxy!).ActionEffectReceiptOverride = _ => 0;
        f.Boss.Cast(DragonsongActions.GnashingWheel, f.Boss);
        f.Step(1.1f);
        Assert.That(f.Player.Health, Is.EqualTo(before));
        Assert.That(f.Player.ActiveStatuses.Any(s => s.StatusId == StatusId.DamageDown), Is.False);
        Assert.That(f.Fight.EncounterTargetEffects(f.Player), Is.Empty);
    }

    [Test]
    public void MissingEyeReceiptCannotSpendTheStackRecipientsHp()
    {
        using var f = new Fixture();
        var members = f.Game.World.Party.ActiveMembers().ToArray();
        var before = members.Select(m => m.Health).ToArray();
        ((FakeBattleChara)f.Boss.Proxy!).ActionEffectReceiptOverride = _ => 0;
        f.Boss.Cast(DragonsongActions.EyeOfTheTyrant, f.Player);
        f.Step(1.1f);
        Assert.That(members.Select(m => m.Health), Is.EqualTo(before));
    }

    [TestCase(4)]
    [TestCase(5)]
    [TestCase(6)]
    public void EyeSharesTheFivePersonReferenceAcrossActualRecipients(int count)
    {
        using var f = new Fixture();
        var stack = Bearing(0, 6);
        f.Player.SetPosition(stack);
        foreach (var member in f.Game.World.Party.ActiveMembers().Where(m => m != f.Player).Take(count - 1))
            member.SetPosition(stack + Vector3.UnitX * 5.9f);
        var before = f.Player.Health;
        f.Boss.Cast(DragonsongActions.EyeOfTheTyrant, f.Player);
        var packet = f.Fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == ActionId.EyeOfTheTyrant);
        Assert.That(packet.Effect.Targets, Has.Count.EqualTo(count));
        f.Step(.85f);
        Assert.That(f.Player.Health, Is.EqualTo(before));
        f.Step(.1f);
        var share = DragonsongNumbers.Unmitigated("P3", ActionId.EyeOfTheTyrant)!.Value.OtherLost * 5f / count;
        Assert.That(before - f.Player.Health, Is.EqualTo(share).Within(share * .051f));
    }

    [Test]
    public void ThreePersonTowerUsesItsOwnPerRecipientDamageAndNoFailureCast()
    {
        using var f = new Fixture();
        var tower = f.Game.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId == BNpcBaseId.Helper);
        tower.SetPosition(Vector3.Zero);
        var tank = f.Game.World.Party.Get(PartyRole.MainTank)!;
        var healer = f.Game.World.Party.Get(PartyRole.RegenHealer)!;
        foreach (var member in new[] { f.Player, tank, healer }) member.SetPosition(Vector3.UnitX);
        var before = f.Player.Health;
        var tankBefore = tank.Health;
        var tankReference = 7_328 * ((IDutyNumbers)f.Fight).HpScale(tank);
        tower.Cast(DragonsongActions.DarkdragonDiveFor[2]);
        f.Step(6f);
        var packets = f.Fake.BattleCharas.ActionEffects;
        Assert.That(packets.Single(e => e.Effect.ActionId == ActionId.DarkdragonDiveForThree).Effect.Targets, Has.Count.EqualTo(3));
        Assert.That(packets.Any(e => e.Effect.ActionId == ActionId.DarkdragonDiveFail), Is.False);
        Assert.That(before - f.Player.Health, Is.EqualTo(13_600).Within(680));
        Assert.That(tankBefore - tank.Health, Is.EqualTo(tankReference).Within(tankReference * .051f));
    }

    [TestCase(ActionId.FinalChorusAoe, .334f)]
    [TestCase(ActionId.DarkHighJump, .58f)]
    [TestCase(ActionId.DarkSpineshatterDive, .58f)]
    [TestCase(ActionId.DarkElusiveJump, .58f)]
    [TestCase(ActionId.DarkdragonDive, .49f)]
    [TestCase(ActionId.DarkdragonDiveForOne, .49f)]
    [TestCase(ActionId.DarkdragonDiveForTwo, .512f)]
    [TestCase(ActionId.DarkdragonDiveForThree, .534f)]
    [TestCase(ActionId.DarkdragonDiveForFour, .557f)]
    [TestCase(ActionId.SoulTether, 1.16f)]
    public void OverlappingMechanicsSpendHpAfterTheirOwnRelease(uint id, float delay)
    {
        using var f = new Fixture();
        var party = f.Game.World.Party;
        var target = id == ActionId.SoulTether ? party.Get(PartyRole.MainTank)! : f.Player;
        var helper = f.Game.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId == BNpcBaseId.Helper);
        var drake = f.Game.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId == BNpcBaseId.NidhoggDrake);
        var before = target.Health;
        target.SetPosition(Bearing(0, 7));
        if (id == ActionId.FinalChorusAoe)
        {
            helper.SetPosition(Vector3.Zero);
            helper.Cast(DragonsongActions.FinalChorusAoe);
        }
        else if (id == ActionId.SoulTether) f.Boss.Cast(DragonsongActions.SoulTether, target);
        else if (id is >= ActionId.DarkHighJump and <= ActionId.DarkElusiveJump)
        {
            drake.SetPosition(target.Position);
            drake.Cast(DragonsongActions.DarkJumps.Single(action => action.ActionId == id), target);
        }
        else
        {
            var count = id == ActionId.DarkdragonDive ? 1 : (int)(id - ActionId.DarkdragonDiveForOne) + 1;
            foreach (var member in party.ActiveMembers().Where(m => m != target).Take(count - 1))
                member.SetPosition(target.Position);
            helper.SetPosition(target.Position);
            helper.Cast(id == ActionId.DarkdragonDive ? DragonsongActions.DarkdragonDive : DragonsongActions.DarkdragonDiveFor[count - 1]);
        }
        for (var i = 0; i < 310 && !f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == id); i++)
            f.Step(1f / 60f);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == id), Is.EqualTo(1));
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.DarkdragonDiveFail), Is.False);
        if (id is not (ActionId.FinalChorusAoe or ActionId.SoulTether))
        {
            var jump = id is >= ActionId.DarkHighJump and <= ActionId.DarkElusiveJump;
            var source = (jump ? drake : helper).GameObjectId;
            Assert.That(target.FindStatus(StatusId.FireResistanceDown, source)?.RemainingTime, Is.EqualTo(12f).Within(.03f));
            Assert.That(target.FindStatus(StatusId.PhysicalVulnerabilityUp, source)?.RemainingTime, Is.EqualTo(jump ? 3f : 7f).Within(.03f));
        }
        f.Step(delay - .04f);
        Assert.That(target.Health, Is.EqualTo(before));
        f.Step(.08f);
        Assert.That(target.Health, Is.LessThan(before));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void MissingJumpOrTowerReceiptLeavesNeitherVulnerability(bool jump)
    {
        using var f = new Fixture();
        f.Player.SetPosition(Bearing(0, 7));
        var source = f.Game.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId ==
            (jump ? BNpcBaseId.NidhoggDrake : BNpcBaseId.Helper));
        ((FakeBattleChara)source.Proxy!).ActionEffectReceiptOverride = _ => 0;
        source.SetPosition(f.Player.Position);
        var before = f.Player.Health;
        if (jump) source.Cast(DragonsongActions.DarkJumps[0], f.Player);
        else source.Cast(DragonsongActions.DarkdragonDive);
        f.Step(3.2f);
        Assert.That(f.Player.Health, Is.EqualTo(before));
        Assert.That(f.Player.ActiveStatuses.Any(s => s.StatusId is StatusId.FireResistanceDown or StatusId.PhysicalVulnerabilityUp), Is.False);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void JumpClipsOnlyTheBystanderWithinFiveYalms(int index)
    {
        using var f = new Fixture();
        var drake = f.Game.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId == BNpcBaseId.NidhoggDrake);
        var clipped = f.Game.World.Party.Get(PartyRole.MainTank)!;
        var outside = f.Game.World.Party.Get(PartyRole.OffTank)!;
        f.Player.SetPosition(Bearing(0, 7));
        clipped.SetPosition(f.Player.Position + Vector3.UnitX * 4.95f);
        outside.SetPosition(f.Player.Position - Vector3.UnitX * 5.05f);
        drake.SetPosition(f.Player.Position);
        drake.Cast(DragonsongActions.DarkJumps[index], f.Player);
        f.Step(.65f);
        Assert.That(f.Player.IsAlive(), Is.True);
        Assert.That(f.Player.Health, Is.LessThan(f.Player.MaxHealth));
        Assert.That(clipped.IsAlive(), Is.False);
        Assert.That(outside.Health, Is.EqualTo(outside.MaxHealth));
        Assert.That(outside.FindStatus(StatusId.PhysicalVulnerabilityUp, drake.GameObjectId), Is.Null);
    }

    [TestCase(true, 4f, false)]
    [TestCase(true, 8f, true)]
    [TestCase(false, 7f, false)]
    [TestCase(false, 13f, true)]
    public void JumpAndTowerCheckTheMatchingVulnerabilityFromThePreviousActor(bool towerFirst, float gap, bool survives)
    {
        using var f = new Fixture();
        var tower = f.Game.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId == BNpcBaseId.Helper);
        var drake = f.Game.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId == BNpcBaseId.NidhoggDrake);
        f.Player.SetPosition(Bearing(0, 7));
        drake.SetPosition(f.Player.Position);
        tower.SetPosition(f.Player.Position);
        if (towerFirst)
        {
            tower.Cast(DragonsongActions.DarkdragonDive);
            f.Step(2.5f + gap);
            drake.Cast(DragonsongActions.DarkJumps[0], f.Player);
        }
        else
        {
            drake.Cast(DragonsongActions.DarkJumps[0], f.Player);
            f.Step(gap - 2.5f);
            tower.Cast(DragonsongActions.DarkdragonDive);
            f.Step(2.5f);
        }
        f.Step(.7f);
        Assert.That(f.Player.IsAlive(), Is.EqualTo(survives));
    }

    [Test]
    public void SecondTowerSoakerCanShareEyeWhileBothDebuffsAreActive()
    {
        using var f = new Fixture();
        var tower = f.Game.World.Children.OfType<SimEnemy>().First(e => e.BNpcBaseId == BNpcBaseId.Helper);
        f.Player.SetPosition(Bearing(0, 7));
        tower.SetPosition(f.Player.Position);
        tower.Cast(DragonsongActions.DarkdragonDive);
        f.Step(2.4f);
        Assert.That(f.Player.FindStatus(StatusId.FireResistanceDown, tower.GameObjectId), Is.Null);
        f.Step(5.2f);
        Assert.That(f.Player.FindStatus(StatusId.PhysicalVulnerabilityUp, tower.GameObjectId), Is.Not.Null);
        foreach (var ally in f.Game.World.Party.ActiveMembers().Where(m => m != f.Player).Take(4))
            ally.SetPosition(f.Player.Position);
        var before = f.Player.Health;
        f.Boss.Cast(DragonsongActions.EyeOfTheTyrant, f.Player);
        f.Step(.95f);
        Assert.That(f.Player.IsAlive(), Is.True);
        Assert.That(before - f.Player.Health, Is.EqualTo(39_782).Within(2_000));
        f.Step(1.1f);
        Assert.That(f.Player.FindStatus(StatusId.PhysicalVulnerabilityUp, tower.GameObjectId), Is.Null);
        Assert.That(f.Player.FindStatus(StatusId.FireResistanceDown, tower.GameObjectId), Is.Not.Null);
    }

    [Test]
    public void EyeRollsAmongLivePlayersInFrontRegardlessOfJumpOrder()
    {
        var selected = new HashSet<PartyRole>();
        foreach (var seed in Enumerable.Range(1, 8))
        {
            var roles = new Dictionary<uint, PartyRole>();
            var run = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, seed, new()
            {
                StopAt = 30.7f,
                Overrides = o => ((DragonsongP3DiveFromGraceStateOverrides)o).JumpOrder = Enum.GetValues<PartyRole>(),
                Probe = p =>
                {
                    if (p.Time is < 30.35f or > 30.6f) return;
                    var boss = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Nidhogg);
                    boss.SetRotation(MathF.PI / 2);
                    foreach (var (role, member) in p.World.Party.FilledSlots())
                    {
                        roles[member.EntityId] = role;
                        member.StopMoving();
                        member.SetPosition(Bearing(role is PartyRole.OffTank or PartyRole.CasterDps ? 90 : 270, 7));
                    }
                },
            });
            Assert.That(run.Passed, Is.True, run.ToString);
            var eye = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Single(e => e.Effect.ActionId == ActionId.EyeOfTheTyrant).Effect;
            Assert.That(eye.Targets!.Select(t => roles[t.Id.ObjectId]), Is.EquivalentTo(new[] { PartyRole.OffTank, PartyRole.CasterDps }));
            selected.Add(roles[eye.AnimationTarget!.Value.ObjectId]);
        }
        Assert.That(selected, Is.EquivalentTo(new[] { PartyRole.OffTank, PartyRole.CasterDps }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EyeKeepsTheBarHeadingAndOnlyTurnsForTheWheelsAfterAReceipt(bool delivered)
    {
        float? eyeHeading = null;
        var run = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 2026, new()
        {
            StopAt = 37.3f,
            Probe = p =>
            {
                if (p.Crossed(.2f)) p.Game.GodMode = true;
                if (p.Crossed(22f))
                {
                    var boss = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Nidhogg);
                    boss.SetRotation(MathF.PI / 2);
                    ((FakeBattleChara)boss.Proxy!).ActionEffectReceiptOverride = e =>
                    {
                        if (e.ActionId != ActionId.EyeOfTheTyrant) return null;
                        eyeHeading = e.Rotation;
                        return delivered ? null : 0u;
                    };
                }
                if (p.Time is < 30.35f or > 30.6f || eyeHeading != null) return;
                foreach (var (role, member) in p.World.Party.FilledSlots())
                {
                    member.StopMoving();
                    member.SetPosition(Bearing(role == PartyRole.OffTank ? 120 : 270, 7));
                }
            },
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Select(e => e.Effect).ToArray();
        var bar = effects.Single(e => e.ActionId is ActionId.GnashAndLash or ActionId.LashAndGnash);
        Assert.That(eyeHeading, Is.EqualTo(bar.Rotation));
        var wheels = effects.Where(e => e.ActionId is ActionId.GnashingWheel or ActionId.LashingWheel).ToArray();
        Assert.That(wheels, Has.Length.EqualTo(2));
        Assert.That(wheels[0].Rotation, Is.EqualTo(wheels[1].Rotation));
        var heading = new Placement(Vector3.Zero, wheels[0].Rotation).MoveForward(1).Position;
        Assert.That(Vector3.Dot(heading, Bearing(delivered ? 120 : 90, 1)), Is.GreaterThan(.999f));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void NoFrontalRecipientDoesNotRedirectEyeOrCancelTheWheels(bool lashFirst)
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 2026, new()
        {
            StopAt = 37.3f,
            Overrides = o => ((DragonsongP3DiveFromGraceStateOverrides)o).LashFirst = lashFirst,
            Probe = p =>
            {
                if (p.Crossed(.2f)) p.Game.GodMode = true;
                if (p.Time is < 30.35f or > 30.6f) return;
                var boss = p.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.Nidhogg);
                boss.SetRotation(MathF.PI);
                foreach (var member in p.World.Party.ActiveMembers())
                {
                    member.StopMoving();
                    member.SetPosition(Bearing(180, 7));
                }
            },
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
        var chain = effects.Select(e => e.Effect.ActionId).Where(id => id is >= ActionId.GnashAndLash and <= ActionId.LashingWheel);
        Assert.That(chain, Is.EqualTo(Combo(lashFirst).Where(id => id != ActionId.EyeOfTheTyrant)));
    }

    [TestCase(null, 32f)]
    [TestCase(2, 180f)]
    public void FirstLanceAimsAtTheCurrentPartyUnlessThePracticeDirectionIsForced(int? cardinal, float expected)
    {
        var observed = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 2026, new()
        {
            StopAt = FirstDrachenlanceAt - 3.1f,
            Overrides = o => ((DragonsongP3DiveFromGraceStateOverrides)o).DrachenlanceCardinal = cardinal,
            Probe = p =>
            {
                if (p.Time is > 66.7f and < 67.07f)
                    foreach (var member in p.World.Party.ActiveMembers())
                    {
                        member.StopMoving();
                        member.SetPosition(Bearing(32, 6));
                    }
                if (!p.Crossed(FirstDrachenlanceAt - 3.3f)) return;
                var bars = p.World.Children.OfType<SimEnemy>().Where(e => e.IsCasting &&
                    e.Casting.ActionId is ActionId.Drachenlance or ActionId.DrachenlanceAoe).ToArray();
                Assert.That(bars.Select(e => e.Casting.ActionId), Is.EquivalentTo(new[] { ActionId.Drachenlance, ActionId.DrachenlanceAoe }));
                foreach (var caster in bars)
                {
                    var heading = new Placement(Vector3.Zero, caster.Casting.Rotation).MoveForward(1).Position;
                    Assert.That(Vector3.Dot(heading, Bearing(expected, 1)), Is.GreaterThan(.999f));
                }
                observed = true;
            },
        });
        Assert.That(run.Passed && observed, Is.True, run.ToString);
    }
}
