using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase(90)]
    [TestCase(100)]
    public void ViperSelectsWrithingSnapOutsideMeleeAndEmitsComboContinuationOnSting(int level)
    {
        var observed = new ObserveTransport(transport);
        var model = PlayerPolicyModel("VPR", observed, level: level,
            rotationProfile: level == 100 ? CombatJobActionPolicy.Viper100 : null);
        game.Player!.SetPosition(enemy.Position + new Vector3(12, 0, 0));
        var ranged = CombatJobActionPolicy.Select("VPR", model, target, model.NativeMetadata,
            a => a.Kind == "ability", gcdAware: true);
        Assert.That(ranged?.ActionId, Is.EqualTo(34632u));

        game.Player.SetPosition(enemy.Position);
        ushort seq = 7100;
        var opener = model.Actions(34606).Single(a => a.Ready);
        AcceptPlayerPolicyAction(model, opener, ++seq);
        model.Advance(2.6, false);
        var sting = model.Actions(34608).Single(a => a.Ready);
        AcceptPlayerPolicyAction(model, sting, ++seq);
        model.Advance(2.6, false);
        var stingPacket = observed.Emitted.Single(e => e.ActionId == 34608);
        Assert.That(stingPacket.Targets!.Single().Effects!.Any(e => e.Type == 0x1B && e.Param0 == 1), Is.True);
        bridges.Remove(model);
        model.Dispose();

        if (level == 100)
        {
            using var mirrored = PlayerPolicyModel("VPR", transport, level: 100,
                rotationProfile: CombatJobActionPolicy.Viper100);
            AcceptPlayerPolicyAction(mirrored, mirrored.Actions(34606).Single(a => a.Ready), ++seq);
            mirrored.Advance(2.6, false);
            AcceptPlayerPolicyAction(mirrored, mirrored.Actions(34608).Single(a => a.Ready), ++seq);
            mirrored.Advance(2.6, false);
            fake.Frame(0, game.World.Tick);
            Assert.That(game.Player.FindStatus(3668, game.Player.GameObjectId), Is.Not.Null);
        }
        else
        {
            Assert.That(CombatJobNativeData.LoadEmbedded().WithJobFollowUps("VPR").Status("VPR", "HUNTERS_INSTINCT"), Is.EqualTo((ushort)3668));
            Assert.That(CombatJobNativeData.LoadEmbedded().WithJobFollowUps("VPR").Status("VPR", "SWIFTSCALED"), Is.EqualTo((ushort)3669));
        }
    }

    [Test]
    public void ReaperEnforcesUnveiledEnhancementHoldsLevel90CommunioAndRetainsPerfectioOnBossHide()
    {
        var rpr90 = PlayerPolicyModel("RPR", new ObserveTransport(transport), level: 90);
        ushort seq = 7200;
        foreach (uint id in new uint[] { 24378, 24380, 24389, 24382, 24380 })
        {
            if (id == 24380 && !rpr90.Actions(24380).Any(a => a.Ready))
            {
                rpr90.Advance(16, false);
                rpr90.Advance(15, false);
            }
            AcceptPlayerPolicyAction(rpr90, rpr90.Actions(id).Single(a => a.Ready), ++seq);
            rpr90.Advance(2.6, false);
        }
        Assert.That(rpr90.Resource("ENHANCED_GALLOWS"), Is.EqualTo(1));
        Assert.That(rpr90.Actions().Any(a => a.Key == "UNVEILED_GALLOWS" && a.Ready), Is.True);
        Assert.That(rpr90.Actions().Any(a => a.Key == "UNVEILED_GIBBET" && a.Ready), Is.False);

        AcceptPlayerPolicyAction(rpr90, rpr90.Actions(24391).Single(a => a.Ready), ++seq);
        rpr90.Advance(1.5, false);
        AcceptPlayerPolicyAction(rpr90, rpr90.Actions(24383).Single(a => a.Ready), ++seq);
        rpr90.Advance(2.6, false);
        while (rpr90.Resource("SHROUD") < 50)
        {
            rpr90.Advance(16, false);
            rpr90.Advance(15, false);
            AcceptPlayerPolicyAction(rpr90, rpr90.Actions(24380).Single(a => a.Ready), ++seq);
            rpr90.Advance(1.5, false);
            var spender = rpr90.Actions().First(a => a.Ready && a.Key is "BLOOD_STALK" or "UNVEILED_GIBBET" or "UNVEILED_GALLOWS");
            AcceptPlayerPolicyAction(rpr90, spender, ++seq);
            rpr90.Advance(1.5, false);
            var reaver = rpr90.Actions().First(a => a.Ready && a.Key is "GIBBET" or "GALLOWS");
            AcceptPlayerPolicyAction(rpr90, reaver, ++seq);
            rpr90.Advance(2.6, false);
        }
        AcceptPlayerPolicyAction(rpr90, rpr90.Actions(24394).Single(a => a.Ready), ++seq);
        rpr90.Advance(.8, false);
        Assert.That(rpr90.Resource("LEMURE_SHROUD"), Is.EqualTo(5));
        var firstShroudGcd = CombatJobActionPolicy.Select("RPR", rpr90, target, rpr90.NativeMetadata, a => a.Kind == "ability", gcdAware: true);
        Assert.That(firstShroudGcd?.Key, Is.AnyOf("VOID_REAPING", "CROSS_REAPING"));
        bridges.Remove(rpr90);
        rpr90.Dispose();

        using var rpr100 = PlayerPolicyModel("RPR", transport, level: 100,
            rotationProfile: CombatReaperActionPolicy.Level100);
        var confirmedActions = new List<CombatJobConfirmedAction>();
        rpr100.ActionConfirmed += confirmedActions.Add;
        AcceptPlayerPolicyAction(rpr100, rpr100.Actions(24388).Single(a => a.Ready), ++seq);
        rpr100.Advance(2.6, false);
        AcceptPlayerPolicyAction(rpr100, rpr100.Actions(24387).Single(a => a.Ready), ++seq);
        rpr100.Advance(5.5, false);
        fake.Frame(0, game.World.Tick);
        Assert.That(game.Player!.FindStatus(2594, game.Player.GameObjectId), Is.Not.Null);

        AcceptPlayerPolicyAction(rpr100, rpr100.Actions(24405).Single(a => a.Ready), ++seq);
        rpr100.Advance(1.0, false);
        transport.SynchronizePartyEffects(rpr100.SourceActor, rpr100.ConfirmedGrants(), CombatJobNativeData.LoadEmbedded().Action);
        fake.Frame(0, game.World.Tick);
        var circleGrant = rpr100.ConfirmedPartyResourceGrants().Single(g => g.Resource == "CIRCLE_OF_SACRIFICE");
        AcceptPlayerPolicyAction(rpr100, rpr100.Actions(24373).Single(a => a.Ready), ++seq);
        rpr100.Advance(1.2, false);
        var sliceReceipt = confirmedActions.Last();
        Assert.That(rpr100.ObservePartyAction(sliceReceipt, circleGrant, sliceReceipt.InputConfirmTime, sliceReceipt.ApplicationTime), Is.True);
        rpr100.Advance(5.6, false);
        AcceptPlayerPolicyAction(rpr100, rpr100.Actions(24385).Single(a => a.Ready), ++seq);
        rpr100.Advance(2.6, false);
        Assert.That(rpr100.Resource("PERFECTIO_OCCULTA"), Is.EqualTo(1));
        AcceptPlayerPolicyAction(rpr100, rpr100.Actions(24394).Single(a => a.Ready), ++seq);
        rpr100.Advance(.8, false);
        for (int i = 0; i < 4; i++)
        {
            var reaping = rpr100.Actions().First(a => a.Ready && a.Key is "VOID_REAPING" or "CROSS_REAPING");
            AcceptPlayerPolicyAction(rpr100, reaping, ++seq);
            rpr100.Advance(1.6, false);
        }
        Assert.That(rpr100.Resource("LEMURE_SHROUD"), Is.EqualTo(1));
        Assert.That(rpr100.Press("COMMUNIO", "communio-hide", [target], deferNative: true, nativeSequence: ++seq), Is.True);
        rpr100.Advance(1.35, false);
        Assert.That(rpr100.CompleteInput("communio-hide"), Is.True);
        enemy.SetTargetable(false);
        rpr100.Advance(1.5, false);
        enemy.SetTargetable(true);
        fake.Frame(0, game.World.Tick);
        Assert.That(game.Player.FindStatus(3860, game.Player.GameObjectId), Is.Not.Null);
    }

    [Test]
    public void BlackMage100IceParadoxRestoresManaAndColdOpenerLandsTwoFlareStars()
    {
        Assert.That(CombatJobActionPolicy.CountdownSpell(25, 100), Is.EqualTo(154u));
        using var blm = PlayerPolicyModel("BLM", new ObserveTransport(transport), level: 100,
            rotationProfile: CombatJobActionPolicy.BlackMage100);
        ushort seq = 7400;
        int flareStars = 0;
        bool observedIceParadoxMana = false;
        for (int tick = 0; tick < 360; tick++)
        {
            var next = CombatJobActionPolicy.Select("BLM", blm, target, blm.NativeMetadata,
                a => a.Key is "LEY_LINES" or "RETRACE" || a.Key.Contains("TINCTURE"), gcdAware: true, partyBurst: (15f, 0f));
            if (next != null)
            {
                bool iceParadox = next.ActionId == 25797 && blm.Resource("UMBRAL_ICE") > 0;
                if (next.ActionId == 36989) flareStars++;
                AcceptPlayerPolicyAction(blm, next, ++seq);
                if (iceParadox)
                {
                    blm.Advance(1.2, false);
                    Assert.That(blm.Resource("MANA"), Is.EqualTo(10000));
                    observedIceParadoxMana = true;
                }
            }
            blm.Advance(.25, false);
        }
        Assert.That(flareStars, Is.GreaterThanOrEqualTo(2));
        Assert.That(observedIceParadoxMana, Is.True);
    }

    [Test]
    public void PictomancerProtectsMonochromeSpendsPortraitBlocksBurstMotifAndScopesLevel90StarryMuse()
    {
        var pct100 = PlayerPolicyModel("PCT", new ObserveTransport(transport), level: 100);
        ushort seq = 7600;
        AcceptPlayerPolicyAction(pct100, pct100.Actions(34670).Single(a => a.Ready), ++seq);
        pct100.Advance(1.5, false);
        AcceptPlayerPolicyAction(pct100, pct100.Actions().Single(a => a.Key == "WING_MOTIF" && a.Ready), ++seq);
        pct100.Advance(4.5, false);
        AcceptPlayerPolicyAction(pct100, pct100.Actions(34671).Single(a => a.Ready), ++seq);
        pct100.Advance(1.5, false);
        Assert.That(pct100.Resource("PORTRAIT"), Is.EqualTo(1));
        AcceptPlayerPolicyAction(pct100, pct100.Actions().Single(a => a.Key == "CLAW_MOTIF" && a.Ready), ++seq);
        pct100.Advance(4.5, false);
        var portraitBeforeMuse = CombatJobActionPolicy.Select("PCT", pct100, target, pct100.NativeMetadata,
            a => a.Kind != "ability" || a.Key is "STARRY_MUSE" or "STRIKING_MUSE" || a.Key.Contains("TINCTURE"), gcdAware: true);
        Assert.That(portraitBeforeMuse?.Key, Is.EqualTo("MOG_OF_THE_AGES"));

        AcceptPlayerPolicyAction(pct100, pct100.Actions(34675).Single(a => a.Ready), ++seq);
        pct100.Advance(1.0, false);
        Assert.That(pct100.Resource("STARRY_MUSE"), Is.EqualTo(1));
        var burstPick = CombatJobActionPolicy.Select("PCT", pct100, target, pct100.NativeMetadata,
            a => a.Key.Contains("TINCTURE"), gcdAware: true, partyBurst: (18f, 0f));
        Assert.That(burstPick?.Key, Does.Not.EndWith("_MOTIF"));
        bridges.Remove(pct100);
        pct100.Dispose();

        var ally = game.World.Party.AllMembers().OfType<SimPartyNpc>().First();
        transport.TryBind(ally, out var allyToken);
        transport.TryBind(game.Player!, out var selfToken);
        using var pct90 = PlayerPolicyModel("PCT", new ObserveTransport(transport), level: 90);
        pct90.SetFriendlyParty([selfToken!, allyToken!]);
        AcceptPlayerPolicyAction(pct90, pct90.Actions(34650).Single(a => a.Ready), ++seq);
        pct90.Advance(2.8, false);
        Assert.That(pct90.Press("STARRY_MUSE", "muse90", [selfToken!], true, true, [selfToken!, allyToken!], ++seq), Is.True);
        pct90.Advance(.8, false);
        Assert.That(pct90.CompleteInput("muse90"), Is.True);
        var grants = pct90.ConfirmedGrants();
        Assert.That(grants.Single(g => g.StatusId == 3685).Recipients, Has.Count.EqualTo(2));
        foreach (ushort personal in new ushort[] { 3688, 3689, 3690 })
            Assert.That(grants.Where(g => g.StatusId == personal).All(g => g.Scope == "self" && g.Recipients.Count == 1), Is.True);
    }

    [Test]
    public void SamuraiClearsKaeshiOgiOnOtherWeaponskillsPrioritizesKaeshiAndPopsTengentsu()
    {
        using var sam = PlayerPolicyModel("SAM", transport, level: 100,
            rotationProfile: CombatJobActionPolicy.Samurai100);
        ushort seq = 7800;
        foreach (string key in new[] { "MEIKYO_SHISUI", "GEKKO", "KASHA", "YUKIKAZE", "TENDO_SETSUGEKKA", "TENDO_KAESHI_SETSUGEKKA", "IKISHOTEN", "OGI_NAMIKIRI" })
        {
            var step = sam.Actions().Single(a => a.Key == key && a.Ready);
            AcceptPlayerPolicyAction(sam, step, ++seq);
            sam.Advance(3.0, false);
        }
        Assert.That(sam.Resource("KAESHI_OGI_READY"), Is.EqualTo(1));
        Assert.That(CombatJobActionPolicy.Select("SAM", sam, target, sam.NativeMetadata,
            a => a.Kind == "ability", gcdAware: true)?.Key, Is.EqualTo("KAESHI_NAMIKIRI"));
        AcceptPlayerPolicyAction(sam, sam.Actions(36963).Single(a => a.Ready), ++seq);
        sam.Advance(2.6, false);
        Assert.That(sam.Resource("KAESHI_OGI_READY"), Is.Zero);

        var kenkiBefore = sam.Resource("KENKI");
        var tengentsu = sam.Actions().Single(a => a.Key == "TENGENTSU" && a.Ready);
        AcceptPlayerPolicyAction(sam, tengentsu, ++seq);
        sam.Advance(.2, false);
        var samTime = sam.Snapshot.GetProperty("time").GetDouble();
        var hit = new CombatConfirmedIncomingDamage(Guid.NewGuid(), Guid.NewGuid(), target, sam.SourceActor,
            40000, 1, 0, 100000, 95000, 5000, 0, false, samTime);
        Assert.That(sam.ObserveIncomingDamage(hit, samTime), Is.True);
        fake.Frame(0, game.World.Tick);
        Assert.That(sam.Resource("KENKI"), Is.EqualTo(kenkiBefore + 10));
        Assert.That(game.Player!.FindStatus(3854, game.Player.GameObjectId), Is.Not.Null);
    }
}
