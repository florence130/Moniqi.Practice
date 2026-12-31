using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

// The tanks with real numbers on (DragonsongFight): enmity, the logged Heavenly Heel swap, the
// invulnerabilities on Soul Tether, and a tank-direct hit through the tank's own cooldowns. The
// party's attacks use a stand-in for Codex's runtime that never acts, so only the plan presses.
public class DragonsongTankingTests
{
    internal sealed class IdleResolver : IPartyCombatResolver
    {
        public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out PartyCastPlan? plan)
        {
            plan = null;
            return false;
        }

        public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId) => false;
    }

    internal static (FakeGame Fake, Game Game, DragonsongPartyCombat Combat) Start(IScenario scenario, PartyRole player = PartyRole.MeleeDpsA, byte? playerJob = null)
    {
        var fake = FakeGame.Install();
        if (playerJob.HasValue) fake.BattleCharas.Player.ClassJob = playerJob.Value;
        fake.BattleCharas.PreloadedActors.Add(DragonsongConstants.BNpcBaseId.DragonKingThordan);
        var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.GodMode = true;
        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(scenario, new LocalPartyProvider { RoleOverride = player }, 0, 0, 2026));
        return (fake, game, new DragonsongPartyCombat(new IdleResolver()));
    }

    internal static void RunTo(FakeGame fake, Game game, DragonsongPartyCombat combat, float time)
    {
        while (game.Events.Elapsed < time) fake.Frame(1f / 60f, dt => { game.Tick(dt); combat.Update(game.World); });
    }

    internal static SimEnemy Thordan(Game game)
        => game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.KingThordan);

    [TestCase(19, false)] [TestCase(21, false)] [TestCase(22, false)]
    [TestCase(19, true)] [TestCase(21, true)] [TestCase(22, true)]
    public void DefaultWarriorPaladinPartyBaitsWithThePaladinOutside(int playerJob, bool second)
    {
        var previous = DebugBotControl.Enabled;
        try
        {
            var fake = FakeGame.Install();
            fake.BattleCharas.Player.ClassJob = (byte)playerJob;
            fake.BattleCharas.Player.Level = 90;
            using var game = new Game();
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = false });
            DalamudServices.Install(nameof(Plugin.Game), game);
            DebugBotControl.Enabled = true;
            DragonsongP6ScenarioBase block = second ? new DragonsongP6TouchdownScenario() : new DragonsongP6WyrmsbreathScenario();
            var settings = (DragonsongP6StateOverrides)block.SettingsOverrides;
            settings.Wings1Left = settings.Wings2Left = playerJob != 19;
            settings.Wings1Far = settings.Wings2Far = playerJob == 21;
            game.ZoneIn(block.Phase.Zone, SessionMode.Local);
            var party = AnoMech.Control.NpcControlService.For(game).CreateLocalParty(selectedDsr90: true);
            game.StartScenario(new(block, party, 0, 0, 2026));
            var at = (second ? DragonsongP6State.Wings2At : DragonsongP6State.Wings1At) - block.BgmSecondsAtStart;
            for (var frame = 0; frame < 4000 && game.Events.Elapsed < at - .1f && !game.Paused; frame++)
                fake.Frame(1f / 60f, game.Tick);
            Assert.That(game.Events.Elapsed, Is.GreaterThanOrEqualTo(at - .1f));
            var mt = game.World.Party.Get(PartyRole.MainTank)!;
            var st = game.World.Party.Get(PartyRole.OffTank)!;
            Assert.That(mt.Proxy!.ClassJob, Is.EqualTo(21));
            Assert.That(st.Proxy!.ClassJob, Is.EqualTo(19));
            Assert.That(st.Position.Length(), Is.GreaterThan(mt.Position.Length()));
            Assert.That(MathF.Abs(second ? st.Position.X : st.Position.Z), Is.GreaterThan(19));
            Assert.That(MathF.Abs(second ? mt.Position.X : mt.Position.Z), Is.LessThan(8.5f));
        }
        finally { DebugBotControl.Enabled = previous; }
    }

    [TestCase(PartyRole.MainTank)]
    [TestCase(PartyRole.OffTank)]
    public void DragonKingBotProvokesAfterTheCastAndManualTankOwnsItsOwnSwap(PartyRole player)
    {
        var (fake, game, combat) = Start(new DragonsongP7Scenario(), player);
        using var _ = game;
        RunTo(fake, game, combat, 24.9f);
        var fight = DragonsongFight.Of(game.World)!;
        var king = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.DragonKingThordan);
        var mt = game.World.Party.Get(PartyRole.MainTank);
        var st = game.World.Party.Get(PartyRole.OffTank);
        Assert.That(fight.Holder(king), Is.SameAs(mt));
        void Provoke() => fight.OnPlayerAction(new(PlayerActionStep.Resolved, ActionType.Action, 7533, king.GameObjectId.Id), game.World);
        RunTo(fake, game, combat, 27f);
        if (player == PartyRole.OffTank)
        {
            Assert.That(fight.Holder(king), Is.SameAs(mt));
            Provoke();
        }
        Assert.That(fight.Holder(king), Is.SameAs(st));
        RunTo(fake, game, combat, 52f);
        if (player == PartyRole.MainTank)
        {
            Assert.That(fight.Holder(king), Is.SameAs(st));
            Provoke();
        }
        Assert.That(fight.Holder(king), Is.SameAs(mt));
    }

    [TestCase(24.8f)]
    [TestCase(25.2f)]
    public void ManualProvokeAroundAkhMornSurvivesTheNextScriptedTankHit(float at)
    {
        var block = new DragonsongP7Scenario();
        var (fake, game, combat) = Start(new DragonsongRun([block]), PartyRole.OffTank, 19);
        using var _ = game;
        RunTo(fake, game, combat, at);
        var world = game.World;
        var king = world.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.DragonKingThordan);
        var main = world.Party.Get(PartyRole.MainTank)!;
        var off = game.Player!;
        var fight = DragonsongFight.Of(world)!;
        Assert.That(world.Party.IsBotDriven(off), Is.False);
        main.StopMoving();
        king.ApplyDamage(5000, 31, source: main);
        off.AddStatus(79, 0, sourceObject: off.GameObjectId);
        king.ApplyDamage(100, 9, source: off);
        Assert.That(world.SimEvents.Threat.Amount(king, off), Is.Positive);
        Assert.That(fight.Holder(king), Is.SameAs(main));
        fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 7533, king.GameObjectId.Id));
        RunTo(fake, game, combat, at + .1f);
        Assert.That(fight.Holder(king), Is.SameAs(off));
        king.ApplyDamage(7000, 31, source: main);
        RunTo(fake, game, combat, 27f);
        Assert.That(block.FirstTank, Is.EqualTo(PartyRole.OffTank));
        Assert.That(PartyEnmity.Seats(world, king).Take(2), Is.EqualTo(new byte[] { 1, 0 }));
        Assert.That(DragonsongP7Scenario.TrinityTargets(world, king, fight.Holder(king)).Ranks, Is.EqualTo(new[] { off, main }));
        Assert.That(fake.BattleCharas.ActionEffects.Any(p => p.Effect.ActionId == 7533 && p.Source == main.EntityId), Is.False);
        RunTo(fake, game, combat, 52f);
        Assert.That(fight.Holder(king), Is.SameAs(main), "The next Gigaflare should still request the other tank's Provoke.");
    }

    [Test]
    public void DragonKingKeepsEachOfEightHeadingsAndTurnsToTheNewHolderAfterSevenProvokes()
    {
        var (fake, game, combat) = Start(new DragonsongP7Scenario());
        using var _ = game;
        void Until(float time)
        {
            for (var i = 0; i < 2400 && game.Events.Elapsed < time && !game.Paused; ++i)
                fake.Frame(1f / 60f, dt => { game.Tick(dt); combat.Update(game.World); });
            Assert.That(game.Events.Elapsed, Is.GreaterThanOrEqualTo(time));
        }
        Until(1f);
        var fight = DragonsongFight.Of(game.World)!;
        var king = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.DragonKingThordan);
        var mt = game.World.Party.Get(PartyRole.MainTank)!;
        var st = game.World.Party.Get(PartyRole.OffTank)!;
        Vector3 Forward() => king.Placement().MoveForward(1).Position - king.Position;
        var previous = mt;
        // Independently sample all three cycles, including the longer 6- and 7-hit tower windows.
        (float Cast, float Turn, SimCharacter Next)[] windows =
        [
            (3.80f, 14.00f, mt), (25.01f, 38.51f, st), (49.47f, 61.77f, mt),
            (82.68f, 92.88f, st), (103.89f, 118.46f, mt), (129.42f, 141.72f, st),
            (162.63f, 172.83f, mt), (183.84f, 199.48f, st),
        ];
        foreach (var (cast, turn, next) in windows)
        {
            Until(cast - .18f);
            Assert.That(fight.Holder(king), Is.SameAs(previous), $"before {cast}");
            previous.StopMoving();
            previous.SetPosition(new Vector3(4, 0, -6));
            Until(cast + .22f);
            Assert.That(fight.Holder(king), Is.SameAs(previous), $"early swap at {cast}");
            var locked = Vector3.Normalize(new Vector3(4, 0, -6));
            Assert.That(Vector3.Dot(Forward(), locked), Is.GreaterThan(.995f), $"snapshot at {cast}");
            Until(turn - .18f);
            Assert.That(fight.Holder(king), Is.SameAs(next), $"handoff at {cast}");
            Assert.That(Vector3.Dot(Forward(), locked), Is.GreaterThan(.995f), $"lock at {turn}");
            next.StopMoving();
            next.SetPosition(new Vector3(-6, 0, -4));
            Until(turn + .20f);
            Assert.That(Vector3.Dot(Forward(), Vector3.Normalize(next.Position - king.Position)),
                Is.GreaterThan(.99f), $"restore at {turn}");
            previous = next;
        }
        var actions = fake.BattleCharas.ActionEffects.Where(p => p.Effect.ActionId == 7533).ToArray();
        Assert.That(actions.Select(p => p.Source), Is.EqualTo(windows.Skip(1).Select(w => w.Next.EntityId)));
    }

    // P2 Strength: Main starts at IntroLead and casts Heavenly Heel 67.2s in.
    internal const float HeelAt = DragonsongP2StrengthOfTheWardScenario.IntroLead + 67.2f;

    // The main tank holds Thordan from the opening Mights; the off tank Provokes 0.8s into Heavenly
    // Heel and takes the Mights; the main tank Provokes him back once they are done.
    [Test]
    public void TheBotTanksSwapOnHeavenlyHeelAndBack()
    {
        var (fake, game, combat) = Start(new DragonsongP2StrengthOfTheWardScenario());
        using var _ = game;
        RunTo(fake, game, combat, HeelAt - 0.5f);
        var fight = DragonsongFight.Of(game.World)!;
        Assert.That(fight.Holder(Thordan(game)), Is.SameAs(game.World.Party.Get(PartyRole.MainTank)));
        RunTo(fake, game, combat, HeelAt + 3f);
        Assert.That(fight.Holder(Thordan(game)), Is.SameAs(game.World.Party.Get(PartyRole.OffTank)));
        RunTo(fake, game, combat, HeelAt + 13.5f);
        Assert.That(fight.Holder(Thordan(game)), Is.SameAs(game.World.Party.Get(PartyRole.MainTank)));
    }

    // A human off tank who never Provokes leaves Thordan on the main tank; their own Provoke takes him.
    [Test]
    public void AHumanTankHasToProvokeThemselves()
    {
        var (fake, game, combat) = Start(new DragonsongP2StrengthOfTheWardScenario(), player: PartyRole.OffTank);
        using var _ = game;
        RunTo(fake, game, combat, HeelAt + 3f);
        var fight = DragonsongFight.Of(game.World)!;
        var thordan = Thordan(game);
        Assert.That(fight.Holder(thordan), Is.SameAs(game.World.Party.Get(PartyRole.MainTank)));
        fight.OnPlayerAction(new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 7533, thordan.GameObjectId.Id), game.World);
        Assert.That(fight.Holder(thordan), Is.SameAs(game.World.Party.Player));
    }

    // Both bot tanks are under an invulnerability as their Soul Tethers land.
    [Test]
    public void TheTanksInvulnTheSoulTethers()
    {
        var (fake, game, combat) = Start(new DragonsongP3DiveFromGraceScenario());
        using var _ = game;
        RunTo(fake, game, combat, DragonsongP3DiveFromGraceState.SoulTetherAt - 1f);
        ushort[] invulnerable = [82, 409, 810, 1836];
        foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
            Assert.That(game.World.Party.Get(role)!.ActiveStatusSnapshot.Any(s => invulnerable.Contains(s.StatusId)), Is.True, role.ToString());
    }

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void SoulTetherUsesTheCooldownsCarriedFromThordan(bool spentWarrior, bool spentPaladin)
    {
        var (fake, game, combat) = Start(new DragonsongP3DiveFromGraceScenario());
        using var _ = game;
        RunTo(fake, game, combat, 1f);
        var fight = DragonsongFight.Of(game.World)!;
        var warrior = (SimPartyNpc)game.World.Party.Get(PartyRole.MainTank)!;
        var paladin = (SimPartyNpc)game.World.Party.Get(PartyRole.OffTank)!;
        var hitAt = DragonsongP3DiveFromGraceState.SoulTetherAt;
        if (spentWarrior) fight.ConfirmPlannedAction(warrior, DragonsongFight.Move.Invulnerability, null, hitAt - 232f);
        if (spentPaladin) fight.ConfirmPlannedAction(paladin, DragonsongFight.Move.Invulnerability, null, hitAt - 212f);
        RunTo(fake, game, combat, hitAt - .1f);
        foreach (var (tank, spent, invuln, major, shortCd) in new[]
            { (warrior, spentWarrior, 409, 89, 2679), (paladin, spentPaladin, 82, 74, 2675) })
        {
            var statuses = tank.ActiveStatusSnapshot.Select(s => (int)s.StatusId).ToHashSet();
            Assert.That(statuses.Contains(invuln), Is.EqualTo(!spent), tank.Role.ToString());
            if (spent) Assert.That(statuses, Is.SupersetOf(new[] { 1191, major, shortCd }), tank.Role.ToString());
        }
    }

    // The opening Mights (P2 Strength, 6.2s into Main, 1.6s apart): before the second, the main
    // tank carries Rampart, Bloodwhetting, the off tank's Intervention and Aquaveil, as the logged
    // main tanks carried their own two and the others' (0.42-0.65 through, 17.7-43.4k lost); its
    // Might comes in inside the logged HP lost.
    [Test]
    public void TheOpeningMightsGoOnACoveredMainTank()
    {
        var (fake, game, combat) = Start(new DragonsongP2StrengthOfTheWardScenario());
        using var _ = game;
        RunTo(fake, game, combat, DragonsongP2StrengthOfTheWardScenario.IntroLead + 7.7f);
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        var statuses = tank.ActiveStatusSnapshot.Select(s => s.StatusId).ToHashSet();
        Assert.That(statuses, Is.SupersetOf(new ushort[] { 1191, 2678, 1174, 2708, 1220 }));
        var might = DragonsongNumbers.Unmitigated("P2", 25541)!.Value;
        Assert.That(IncomingDamage.Taken(tank, might, DamageKind.Physical, new Rng(1), botDriven: true), Is.InRange(17_700, 45_000));
    }

    // A bot's hits are scaled by its max HP over the logged party's for its role (tanks 98,432);
    // the human player's are not.
    [Test]
    public void ABotTakesTheLoggedShareOfItsHp()
    {
        var (fake, game, combat) = Start(new DragonsongP2StrengthOfTheWardScenario());
        using var _ = game;
        RunTo(fake, game, combat, 0.3f);
        IDutyNumbers numbers = DragonsongFight.Of(game.World)!;
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        Assert.That(numbers.HpScale(tank), Is.EqualTo(tank.MaxHealth / 98_432f).Within(1e-4));
        Assert.That(numbers.HpScale(game.World.Party.Get(PartyRole.MeleeDpsA)!), Is.EqualTo(1f));
        var might = DragonsongNumbers.Unmitigated("P2", 25541)!.Value;
        var logged = IncomingDamage.Taken(tank, might, DamageKind.Physical, new Rng(1), botDriven: true);
        var scaled = IncomingDamage.Taken(tank, might, DamageKind.Physical, new Rng(1), botDriven: true, scale: numbers.HpScale(tank));
        Assert.That(scaled, Is.EqualTo((uint)MathF.Round(logged * numbers.HpScale(tank))).Within(2));
    }

    [TestCase(PartyRole.MainTank, PartyRole.OffTank, 84760u)]
    [TestCase(PartyRole.ShieldHealer, PartyRole.RegenHealer, 53183u)]
    [TestCase(PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, 59437u)]
    public void BothSeatsOfTheSameBenchmarkTakeIdenticalHits(PartyRole local, PartyRole other, uint hp)
    {
        var (fake, game, combat) = Start(new DragonsongP2StrengthOfTheWardScenario(), player: local);
        using var _ = game;
        RunTo(fake, game, combat, .3f);
        var fight = DragonsongFight.Of(game.World)!;
        var player = game.World.Party.Player!;
        var npc = game.World.Party.Get(other)!;
        fake.BattleCharas.ActorAt(player.Proxy!.Slot)!.MaxHealth = hp;
        fake.BattleCharas.ActorAt(npc.Proxy!.Slot)!.MaxHealth = hp;
        IDutyNumbers numbers = fight;
        Assert.That(numbers.HpScale(player), Is.EqualTo(1f));
        fight.BenchmarkPlayer = player;
        Assert.That(numbers.HpScale(player), Is.EqualTo(numbers.HpScale(npc)));
        var leap = DragonsongNumbers.Unmitigated("P2", ActionId.SkywardLeap)!.Value;
        uint Take(SimCharacter actor) => IncomingDamage.Taken(actor, leap, DamageKind.Magic, new Rng(2026), false, scale: numbers.HpScale(actor));
        var manual = Take(player);
        var assisted = Take(npc);
        Assert.That(assisted, Is.EqualTo(manual));
        Plugin.Config.AiTankReductionPercent = 0;
        var unassisted = Take(player);
        Assert.That(Take(npc), Is.EqualTo(unassisted));
        Assert.That(manual, Is.EqualTo(unassisted * .9).Within(1));
        fight.BenchmarkPlayer = null;
        Assert.That(numbers.HpScale(player), Is.EqualTo(1f));
    }

    // Excogitation heals its holder once a hit leaves it below half (the logged 0.32 of max HP),
    // and goes; above half it waits.
    [Test]
    public void ExcogitationHealsBelowHalf()
    {
        var (fake, game, combat) = Start(new DragonsongP2StrengthOfTheWardScenario());
        using var _ = game;
        game.GodMode = false;
        RunTo(fake, game, combat, 0.3f);
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        IDutyNumbers numbers = DragonsongFight.Of(game.World)!;
        tank.AddStatus(1220, 45f);
        numbers.Damaged(tank);
        Assert.That(tank.FindStatus(1220), Is.Not.Null);
        tank.ApplyDamage(tank.MaxHealth * 6 / 10, 25541, "test", tank);
        var low = tank.Health;
        numbers.Damaged(tank);
        Assert.That(tank.FindStatus(1220), Is.Null);
        Assert.That(tank.Health - low, Is.EqualTo((uint)MathF.Round(0.32f * tank.MaxHealth)).Within(1));
    }

    // Heavenly Heel on a tank: its 173,760 unmitigated, through Rampart and a 30% (and nothing for an
    // invulnerability); the others' numbers do not apply.
    [TestCase(0)]
    [TestCase(10)]
    public void ATankDirectHitGoesThroughTheTanksOwnCooldowns(int reduction)
    {
        var (fake, game, combat) = Start(new DragonsongP2StrengthOfTheWardScenario());
        using var _ = game;
        RunTo(fake, game, combat, 0.3f);
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        var heel = DragonsongNumbers.Unmitigated("P2", 25543)!.Value;
        Plugin.Config.AiTankReductionPercent = reduction;
        Assert.That(heel.TankDirect, Is.True);
        var bare = IncomingDamage.Taken(tank, heel, DamageKind.Physical, new Rng(1), botDriven: true);
        var expected = 173_760 * (1 - reduction / 100d);
        Assert.That(bare, Is.InRange(expected * 0.95, expected * 1.05));
        tank.AddStatus(1191, 20f);
        tank.AddStatus(89, 15f);
        var mitigated = IncomingDamage.Taken(tank, heel, DamageKind.Physical, new Rng(1), botDriven: true);
        Assert.That(mitigated, Is.EqualTo((uint)MathF.Round(bare * 0.8f * 0.7f)).Within(2));
        tank.AddStatus(409, 10f);
        Assert.That(IncomingDamage.Taken(tank, heel, DamageKind.Physical, new Rng(1), botDriven: true), Is.LessThan(tank.Health));
        tank.AddStatus(82, 10f);
        Assert.That(IncomingDamage.Taken(tank, heel, DamageKind.Physical, new Rng(1), botDriven: true), Is.Zero);
    }
}
