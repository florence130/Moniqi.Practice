using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Training;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Combat;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase("RAGING_STRIKES", 7, true)]
    [TestCase("RAGING_STRIKES", 11, false)]
    [TestCase("RAGING_STRIKES", 0, false)]
    [TestCase("RADIANT_FINALE", 14, true)]
    [TestCase("EMYPREAL_ARROW", 4, false)]
    public void BardHoldsOnlyBurstBuffsForAnImminentBattleVoice(string key, double seconds, bool expected) =>
        Assert.That(CombatBardSongPolicy.HoldForBattleVoice(key, seconds), Is.EqualTo(expected));

    [TestCase((ushort)141)]
    [TestCase((ushort)2964)]
    [TestCase((ushort)1822)]
    public void RangedBurstRequiresAnActiveEffectFromTheExpectedSource(ushort status)
    {
        var recipient = game.Player!;
        var source = game.World.Party.Get(PartyRole.MainTank)!;
        Assert.That(CombatPartyBuffCoordinator.HasPhysicalRangedBurst(recipient, source), Is.False);
        var effect = recipient.AddStatus(status, 20, sourceObject: source.GameObjectId)!;
        Assert.That(CombatPartyBuffCoordinator.HasPhysicalRangedBurst(recipient, source), Is.True);
        Assert.That(CombatPartyBuffCoordinator.HasPhysicalRangedBurst(recipient, recipient), Is.False);
        effect.Tick(20);
        Assert.That(CombatPartyBuffCoordinator.HasPhysicalRangedBurst(recipient, source), Is.False);
    }

    [Test]
    public void SharedAttackTargetRechecksTheCurrentRosterAndWeaponReach()
    {
        var source = game.Player!;
        source.SetPosition(enemy.Position);
        var other = game.World.SpawnEnemy(new(enemy.BNpcBaseId, Targetable: true, IsHostile: true,
            MaxHealth: 1000000, InitialHealth: 1000000))!;
        other.SetPosition(source.Position);
        var targets = new[] { enemy, other };
        SimEnemy? Pick(float range) => CombatAttackTarget.FirstReachable(source, targets, range, other);
        Assert.That(Pick(3), Is.SameAs(other));
        other.SetPosition(source.Position + new Vector3(3 + source.HitboxRadius + other.HitboxRadius + 1, 0, 0));
        Assert.That(Pick(3), Is.SameAs(enemy));
        Assert.That(Pick(25), Is.SameAs(other));
        other.SetTargetable(false);
        Assert.That(Pick(25), Is.SameAs(enemy));
        other.SetTargetable(true);
        Assert.That(CombatAttackTarget.FirstReachable(source, new[] { enemy }, 25, other), Is.SameAs(enemy));
        enemy.HealthFloor = enemy.Health;
        Assert.That(Pick(3), Is.Null);
        Assert.That(CombatAttackTarget.FirstReachable(source, Array.Empty<SimEnemy>(), 25, other), Is.Null);
    }

    [Test]
    public void IndependentArenaRunsTheSelectedBardThroughItsSongCycle()
    {
        fake.BattleCharas.Player.ClassJob = 23;
        fake.BattleCharas.Player.Level = 100;
        game.Leave();
        fake.Frame(.04f, game.Tick);
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        fake.Frame(.04f, game.Tick);
        game.StartScenario(new RunScenarioParams(new TrainingScenario(1), new LocalPartyProvider { Solo = true }, null, 0, 7));
        fake.Frame(.04f, game.Tick);
        enemy = game.World.Children.OfType<SimEnemy>().Single();
        transport = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        Assert.That(transport.TryBind(enemy, out var dummy), Is.True);
        target = dummy!;
        game.Player!.SetPosition(enemy.Position);
        Assert.That(transport.TryBind(game.Player, out var player), Is.True);
        var attributes = CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(23) with { Profile = CombatAttributeProfile.Unsynced100 });
        var stats = attributes.HitAttributes;
        var weapon = CombatAutoAttackProfiles.Find(23)! with { DelayMilliseconds = attributes.Weapon.DelayMilliseconds };
        var data = CombatJobNativeData.LoadEmbedded();
        CombatJobActionMetadata? Metadata(uint id) => data.Action(id) is { } row
            ? row with { Range = row.Range < 0 ? 25 : row.Range, AttackType = row.AttackType is >= 1 and <= 6 ? row.AttackType : (byte)1 } : null;
        static CombatHitRolls Roll() => new(.999m, .999m, 1);
        using var model = new CombatJobModelBridge(engine.Dispatch, new BarrageTransport(new(transport), transport), Metadata,
            results.Add, "practice-bard", "BRD", player!, attributes.Numeric, DirectFormula.PhysicalDamage,
            new { criticalHit = stats.CriticalHit, directHit = stats.DirectHit, determination = stats.Determination,
                skillSpeed = stats.SkillSpeed, spellSpeed = stats.SpellSpeed, procMode = "Always" }, nativeData: data, localPlayer: true, autoAttack: weapon, autoApplicationProfile: CombatJobModelBridge.AutoApplication100,
            hitSettlement: new(CombatHitSettlement.Level100, stats, Roll, Timeline: new(attributes), PeriodicProfileId: CombatPeriodicSettlement.Level100, PeriodicDamageRoll: Roll, PeriodicHealingRoll: () => new(.999m, 1), AutoProfileId: CombatAutoSettlement.Level100, AutoRoll: Roll, BarrageProfileId: CombatBarrageSettlement.Level100, BarrageRoll: Roll),
            bardProfile: CombatBardSongPolicy.Level100);
        model.SetFriendlyParty([player!]);
        model.SetAutoTarget(target);
        CombatJobModelAction? Choose(CombatActorToken candidate) => CombatBardSongPolicy.Select(CombatBardSongPolicy.Level100, model, candidate, Metadata);
        var before = model.Snapshot.GetRawText();
        Assert.That(CombatBardSongPolicy.Select(CombatBardSongPolicy.Level100, model, null, Metadata), Is.Null);
        enemy.SetTargetable(false);
        Assert.That(Choose(target), Is.Null);
        enemy.SetTargetable(true);
        Assert.That(Choose(target with { Generation = target.Generation + 1 }), Is.Null);
        Assert.That(Choose(player!), Is.Null);
        game.Player.SetPosition(enemy.Position + new System.Numerics.Vector3(100, 0, 0));
        Assert.That(Choose(target)?.DamagePotency ?? 0, Is.Zero);
        game.Player.SetPosition(enemy.Position);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        var actions = new List<string>();
        var finales = new List<int>();
        var voices = new List<int>();
        double baseGcd = 0, fullPaeonGcd = 0;
        var checkedCleave = new HashSet<uint>();
        bool checkedApex = false;
        bool checkedBarrage = false;
        for (int tick = 0; tick < 540; tick++)
        {
            // An encounter can remove all attack targets while the bard remains in combat.
            var available = tick < 155 || tick >= 323;
            if (tick is 155 or 323)
            {
                enemy.SetTargetable(available);
                model.SetAutoTarget(available ? target : null);
            }
            if (!available)
            {
                var without = CombatBardSongPolicy.Select(CombatBardSongPolicy.Level100, model, null, Metadata);
                Assert.That(Choose(target)?.Key, Is.EqualTo(without?.Key), "Hidden enemy");
                Assert.That(Choose(target with { Generation = target.Generation + 1 })?.Key, Is.EqualTo(without?.Key), "Stale enemy");
            }
            if (Choose(target) is { } action)
            {
                uint expected = action.ActionId switch
                {
                    16495 => 25783u,
                    7409 when model.Resource("BARRAGE") == 0 => 16494u,
                    7409 => 7409u,
                    36975 => 117u,
                    _ => 0u
                };
                if (expected != 0 && checkedCleave.Add(expected))
                {
                    uint? WithBoth(bool both) => CombatBardSongPolicy.Select(CombatBardSongPolicy.Level100,
                        model, target, Metadata, hitsTwoTargets: _ => both)?.ActionId;
                    Assert.That(WithBoth(true), Is.EqualTo(expected));
                    Assert.That(WithBoth(false), Is.EqualTo(action.ActionId));
                }
                if (!checkedBarrage && action.ActionId == 107)
                {
                    uint? AtBurst(float left, float next) => CombatBardSongPolicy.Select(CombatBardSongPolicy.Level100,
                        model, target, Metadata, partyBurst: (left, next))?.ActionId;
                    Assert.That(AtBurst(0, 95), Is.Not.EqualTo(107), "Keep Barrage for the next two-minute burst");
                    Assert.That(AtBurst(0, 125), Is.EqualTo(107), "Barrage will recover before the next window");
                    Assert.That(AtBurst(10, 115), Is.EqualTo(107), "Use Barrage in the active window");
                    checkedBarrage = true;
                }
                if (!checkedApex && (action.ResolvedKey ?? action.Key) == "APEX_ARROW")
                {
                    string? WithGap(double hiddenFor)
                    {
                        var next = CombatBardSongPolicy.Select(CombatBardSongPolicy.Level100, model, target, Metadata,
                            intermission: (1.5, hiddenFor));
                        return next?.ResolvedKey ?? next?.Key;
                    }
                    Assert.That(WithGap(29), Is.Not.EqualTo("APEX_ARROW"));
                    Assert.That(WithGap(2), Is.EqualTo("APEX_ARROW"));
                    checkedApex = true;
                }
                if (!available) Assert.That(action.Key, Is.EqualTo("MAGES_BALLAD"));
                bool hostile = Metadata(action.ActionId)!.CanTargetHostile;
                bool measurePaeon = model.Resource("ARMYS_PAEON") > 0 && model.Resource("REPERTOIRE") == 4;
                string input = $"practice-{tick}";
                Assert.That(model.Press(action.Key, input, hostile ? [target] : [player!], healing: !hostile, deferNative: true, nativeSequence: (ushort)(tick + 1)), Is.True, action.Key);
                Assert.That(model.CompleteInput(input), Is.True, action.Key);
                if (action.Kind == "weaponskill")
                {
                    var gcd = CombatJobActionPolicy.GcdRemaining(model);
                    if (baseGcd == 0) baseGcd = gcd;
                    if (measurePaeon) fullPaeonGcd = gcd;
                }
                var key = action.ResolvedKey ?? action.Key;
                if (key == "RADIANT_FINALE") finales.Add(tick);
                if (key == "BATTLE_VOICE") voices.Add(tick);
                actions.Add(key);
            }
            if (tick == 240) Assert.That(model.Resource("MAGES_BALLAD"), Is.Positive, "Song during downtime");
            model.Advance(.25);
        }
        // The retained dummy gear and the source engine round each GCD separately to frames.
        Assert.That(checkedCleave, Is.EquivalentTo(new uint[] { 25783, 16494, 7409, 117 }));
        Assert.That(checkedApex, Is.True);
        Assert.That(checkedBarrage, Is.True);
        Assert.That(baseGcd, Is.EqualTo(148d / 60).Within(.0001), "Unhasted GCD");
        Assert.That(fullPaeonGcd, Is.EqualTo(123d / 60).Within(.0001), "Actual GCD after a four-stack Paeon weaponskill");
        TestContext.Out.WriteLine($"BRD source GCD: base {baseGcd:F3}s, four-stack Paeon {fullPaeonGcd:F3}s");
        var songs = actions.Where(key => key is "WANDERERS_MINUET" or "MAGES_BALLAD" or "ARMYS_PAEON").ToArray();
        Assert.That(songs.Take(4), Is.EqualTo(new[] { "WANDERERS_MINUET", "MAGES_BALLAD", "ARMYS_PAEON", "WANDERERS_MINUET" }), string.Join(",", actions));
        Assert.That(actions, Is.SupersetOf(new[] { "PITCH_PERFECT", "APEX_ARROW", "BLAST_ARROW", "REFULGENT_ARROW", "RADIANT_FINALE", "RADIANT_ENCORE" }));
        Assert.That(finales, Has.Count.EqualTo(2));
        Assert.That(voices, Has.Count.EqualTo(2));
        Assert.That(Math.Abs(finales[1] - voices[1]) * .25, Is.LessThan(5), "Second two-minute burst on the dummy");
        Assert.That(model.SettledAutoHits, Is.Positive);
        Assert.That(results.Any(hit => hit.TargetEntityId == target.EntityId && hit.State == "applied" && hit.HealthAfter < hit.HealthBefore), Is.True);
    }
}
