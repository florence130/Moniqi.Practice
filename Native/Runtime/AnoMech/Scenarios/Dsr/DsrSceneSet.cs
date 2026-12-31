using System.Collections.Generic;
using AnoMech.Core;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrSceneSet
{
    internal readonly DsrPresentation Presentation = new();
    internal readonly DsrHazardActors HazardActors = new();
    internal readonly DsrBossAutoAttackScene BossAutoAttack = new();
    internal readonly DsrRescuePresentation RescuePresentation = new();

    internal readonly DsrShieldBashTether ShieldBashTether = new();
    internal readonly DsrPureHeartSpearScene PureHeartSpear = new();
    internal readonly DsrSkyblindScene Skyblind = new();
    internal readonly DsrPlanarPrisonScene PlanarPrison = new();
    internal readonly DsrBroadSwingScene BroadSwing = new();
    internal readonly DsrHyperdimensionalScene Hyperdimensional = new();

    internal readonly DsrWardScene Ward = new();
    internal readonly DsrHeavyImpactScene HeavyImpact = new();
    internal readonly DsrStrengthFinaleScene StrengthFinale = new();
    internal readonly DsrSanctityIntroScene SanctityIntro = new();
    internal readonly DsrSanctityRouteScene SanctityRoute = new();
    internal readonly DsrSanctityGroundScene SanctityGround = new();
    internal readonly DsrSanctityCometScene SanctityComet = new();
    internal readonly DsrSanctityPuddleScene SanctityPuddle = new();
    internal readonly DsrUltimateEndScene UltimateEnd = new();
    internal readonly Rules.DsrP2Statuses P2Statuses = new();

    internal readonly DsrSoulTetherScene SoulTether = new();
    internal readonly DsrCounterGeirskogulScene CounterGeirskogul = new();
    internal readonly DsrEyeScene Eye = new();
    internal readonly DsrSoulScene Soul = new();

    internal readonly DsrP5OpeningScene P5Opening = new();
    internal readonly DsrP5WrathScene P5Wrath = new();
    internal readonly DsrP5FirstTrioScene FirstTrio = new();
    internal readonly DsrP5DeathScene P5Death = new();
    internal readonly DsrP5SalvationScene P5Salvation = new();
    internal readonly DsrP5FinaleScene P5Finale = new();

    internal readonly DsrWrothSourceScene WrothSource = new();
    internal readonly DsrP7TransitionScene P7Transition = new();
    internal readonly DsrAkhMornTowerScene AkhMornTower = new();
    internal readonly DsrMornAfahTowerScene MornAfahTower = new();

    internal void ObserveSources(DsrEncounter encounter)
    {
        SoulTether.Observe(encounter);
        CounterGeirskogul.Observe(encounter);
        PureHeartSpear.Observe(encounter);
        Skyblind.Observe(encounter);
    }

    internal void Update(DsrEncounter encounter, SimWorld world, IReadOnlyDictionary<string, SimEnemy> actors)
    {
        P7Transition.Update(encounter, world);
        Eye.Update(encounter, world, actors);
        Soul.Update(encounter, world);
        ShieldBashTether.Update(encounter, world, actors);
        UpdateThordan(encounter, world, actors);
        UpdateHeavens(encounter, world, actors);
        HazardActors.Update(encounter, world);
        SoulTether.Update(encounter, world, actors, HazardActors);
        CounterGeirskogul.Update(encounter, HazardActors);
        AkhMornTower.Update(encounter, HazardActors);
        MornAfahTower.Update(encounter, HazardActors);
        WrothSource.Update(encounter, world);
        PureHeartSpear.Update(encounter, world);
        Skyblind.Update(encounter, world);
        PlanarPrison.Update(encounter, world, actors);
        BroadSwing.Update(encounter, world, actors);
        Hyperdimensional.Update(encounter, world);
    }

    private void UpdateThordan(DsrEncounter encounter, SimWorld world, IReadOnlyDictionary<string, SimEnemy> actors)
    {
        UltimateEnd.Update(encounter, world, actors);
        Ward.Update(encounter, world, actors);
        HeavyImpact.Update(encounter, world, Ward);
        StrengthFinale.Update(encounter, world, Ward, actors);
        SanctityIntro.Update(encounter, world, actors);
        SanctityRoute.Update(encounter, SanctityIntro);
        SanctityGround.Update(encounter, world, SanctityIntro);
        SanctityComet.Update(encounter, world);
        SanctityPuddle.Update(encounter, world);
    }

    private void UpdateHeavens(DsrEncounter encounter, SimWorld world, IReadOnlyDictionary<string, SimEnemy> actors)
    {
        P5Opening.Update(encounter, world, actors);
        P5Wrath.Update(encounter, world);
        FirstTrio.Update(encounter, world);
        P5Death.Update(encounter, world);
        P5Salvation.Update(encounter, world, P5Death);
        P5Finale.Update(encounter, world);
    }

    internal void Clear(CleanupSteps cleanup, SimWorld world, bool continuing)
    {
        if (continuing)
        {
            cleanup.Run(UltimateEnd.Clear);
            cleanup.Run(Ward.Clear);
        }
        cleanup.Run(FirstTrio.Clear);
        cleanup.Run(P5Salvation.Clear);
        cleanup.Run(P5Wrath.Clear);
        cleanup.Run(P5Death.Clear);
        cleanup.Run(P5Finale.Clear);
        cleanup.Run(P5Opening.Clear);
        cleanup.Run(SanctityPuddle.Clear);
        cleanup.Run(SanctityComet.Clear);
        cleanup.Run(SanctityGround.Clear);
        cleanup.Run(SanctityRoute.Clear);
        cleanup.Run(SanctityIntro.Clear);
        cleanup.Run(StrengthFinale.Clear);
        cleanup.Run(HeavyImpact.Clear);
        if (!continuing)
        {
            cleanup.Run(Ward.Clear);
            cleanup.Run(UltimateEnd.Clear);
        }
        cleanup.Run(ShieldBashTether.Clear);
        cleanup.Run(() => Soul.Clear(world));
        cleanup.Run(Eye.Clear);
        cleanup.Run(SoulTether.Clear);
        cleanup.Run(CounterGeirskogul.Clear);
        cleanup.Run(AkhMornTower.Clear);
        cleanup.Run(MornAfahTower.Clear);
        cleanup.Run(WrothSource.Clear);
        cleanup.Run(PureHeartSpear.Clear);
        cleanup.Run(Skyblind.Clear);
        cleanup.Run(PlanarPrison.Clear);
        cleanup.Run(BroadSwing.Clear);
        cleanup.Run(P7Transition.Clear);
        if (!continuing) cleanup.Run(RescuePresentation.Clear);
    }

    internal void ClearEffects(CleanupSteps cleanup)
    {
        cleanup.Run(HazardActors.Clear);
        cleanup.Run(Hyperdimensional.Clear);
        cleanup.Run(BossAutoAttack.Clear);
        cleanup.Run(P2Statuses.Clear);
    }
}
