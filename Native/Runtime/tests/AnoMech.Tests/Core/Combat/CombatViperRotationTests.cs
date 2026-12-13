using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase(70, false)]
    [TestCase(80, false)]
    [TestCase(90, true)]
    [TestCase(100, true)]
    public void ViperCoilOnlyOpensItsOwnLevelSyncedFollowUps(int level, bool gcdAware)
    {
        var actor = game.World.Party.AllMembers().OfType<SimPartyNpc>().First();
        fake.BattleCharas.Find(actor.EntityId)!.ClassJob = 41;
        actor.SetPosition(enemy.Position);
        Assert.That(transport.TryBind(actor, out var source), Is.True);
        Assert.That(NpcCombatPresets.TryGet(41, out var preset), Is.True);
        var data = CombatJobNativeData.LoadEmbedded();
        var viper = AllJobPartyPresets.All.Single(p => p.Member.ClassJob == 41).Member;
        CombatJobActionMetadata? Metadata(uint id)
        {
            var row = data.Action(id);
            if (row == null || id is not (34620 or 34622 or 34636 or 34637)) return row;
            // Offline VPR main hand only. Explicit Bite ranges come from their own action rows.
            var range = AnoMech.Control.ClientCombatRuntime.SelectNpcActionRange((int)row.Range, viper.ClassJob, viper.Name,
                (item, job) => item == 43636 && job == 41 ? (byte)3 : null);
            if (range == null) return null;
            // Match DeliveryAttackType for physical actions with an unspecified sheet type.
            return row with { Range = range.Value, AttackType = row.AttackType == 0 ? (byte)1 : row.AttackType };
        }
        var model = new CombatJobModelBridge(engine.Dispatch, transport, Metadata, results.Add,
            "vpr-" + level, "VPR", source!, preset!.Profile with { Level = level }, preset.Action.Formula,
            nativeData: data, selectedDsrCaster: level == 90,
            jobRotationProfile: level == 100 ? CombatJobActionPolicy.Viper100 : null);
        bridges.Add(model);
        string? Next() => CombatJobActionPolicy.Select("VPR", model, target, Metadata, held: a => a.Key == "SERPENTS_IRE", gcdAware: gcdAware)?.Key;
        void Use(string key, double wait)
        {
            Assert.That(model.Press(key, key, [target]), Is.True, key);
            model.Advance(wait, autoEnabled: false);
        }
        Use("VICEWINDER", 3.1);
        Assert.That(Next(), Is.EqualTo("SWIFTSKINS_COIL"));
        Use("SWIFTSKINS_COIL", .8);
        Assert.That(model.Actions().Any(a => a.Ready && a.Key is ("DEATH_RATTLE" or "LAST_LASH" or "FIRST_LEGACY")), Is.False);
        if (level < 75)
        {
            Assert.That(model.Actions().Any(a => a.Ready && a.Key is ("TWINBLOOD_BITE" or "TWINFANG_BITE")), Is.False);
            return;
        }
        Assert.That(Next(), Is.EqualTo("TWINBLOOD_BITE"));
        Use("TWINBLOOD_BITE", .75);
        Assert.That(Next(), Is.EqualTo("TWINFANG_BITE"));
        Use("TWINFANG_BITE", .75);
        Assert.That(model.Resource("COIL_OGCD_READY"), Is.Zero);
    }
}
