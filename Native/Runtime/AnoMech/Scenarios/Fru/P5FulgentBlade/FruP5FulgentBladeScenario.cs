using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;
using static AnoMech.Scenarios.Fru.FruConstants;
using static AnoMech.Scenarios.Fru.P5FulgentBlade.FruP5FulgentBladeState;
using Actions = AnoMech.Scenarios.Fru.FruActions;

namespace AnoMech.Scenarios.Fru.P5FulgentBlade;

// Pandora's exalines: three groups of two seams, each seam splitting into a light and a dark strip
// telegraphed by its first cast's omen and then rolling on as instant hits from the same helper.
// Akh Morn closes it on one member of each light party.
public sealed class FruP5FulgentBladeScenario : IScenario
{
    public string Name => "Fulgent Blade";
    public IPhase Phase => FruZone.P5;
    IReadOnlyList<EnemySpawnConfig> IScenario.OpeningEnemies(SimWorld world) => [FruMechanicBosses.Pandora];
    public bool SupportsSolo => true;

    public IReadOnlyList<IScenarioAi> AiStrats => [new FruP5FulgentBladeAi()];

    public void DrawSettings() => settingsWindow.Draw();
    public object SettingsOverrides => settingsWindow.Overrides;
    private readonly FruP5FulgentBladeSettingsWindow settingsWindow = new();

    private const uint SeamAppearState = 1;
    private const uint SeamAppearMask = 0x2;
    private const uint SeamArmState = 32;
    private const uint SeamArmMask = 0x10;
    private const uint SeamFireState = 4;
    private const uint SeamFireMask = 0x8;
    private const uint SeamArg2Base = 0x40;

    private SimWorld world = null!;
    private FruP5FulgentBladeState state = null!;
    private SimEnemy? pandora;
    private readonly SimEnemy?[,,] strips = new SimEnemy?[GroupCount, SeamsPerGroup, 2];
    private readonly SimEventObject?[,] seams = new SimEventObject?[GroupCount, SeamsPerGroup];
    private readonly SimEnemy?[] targetedHelpers = new SimEnemy?[2];
    private ActionActorSnapshot? akhMornLeftTarget;
    internal int BladeNumber { get; init; } = 1;
    private ActionActorSnapshot? akhMornRightTarget;
    private bool trackEnmity;

    internal static SimCharacter? ActiveTank(SimWorld world) =>
        world.SimEvents.Listener is IFruPandoraWingEnmity source ? source.CurrentEnmityTarget : world.Party.Get(PartyRole.MainTank);

    public void Run(SimWorld worldParam, int? selectedAi) => Start(worldParam, selectedAi, null);

    internal void Start(SimWorld worldParam, int? selectedAi, SimEnemy? existingBoss)
    {
        world = worldParam;
        state = new FruP5FulgentBladeState(world.Rng, settingsWindow.Overrides);
        var solo = existingBoss == null && !world.Party.AllMembers().Skip(1).Any();
        trackEnmity = false;
        akhMornLeftTarget = akhMornRightTarget = null;
        if (selectedAi is { } idx && idx < AiStrats.Count)
            ((IScenarioAi<FruP5FulgentBladeState>)AiStrats[idx]).Run(state, world);

        world.Events.Add(0f, () => SpawnActors(existingBoss));
        world.Events.Add(1f, () => pandora?.SetTarget(ActiveTank(world), follow: false));
        world.Events.Add(1.5f, () => pandora?.Cast(Actions.FulgentBlade));
        world.Events.Add(1.5f, () =>
        {
            trackEnmity = existingBoss != null;
            pandora?.KeepFacing(ActiveTank(world));
        });
        world.Events.Add(1.5f, SpawnSeams);
        world.Events.Add(9.45f, () => BeatAllSeams(SeamAppearState, SeamAppearMask));
        // In the continuous encounter Pandora owns all 26 swings across all three blade rounds.
        if (existingBoss == null)
        {
            foreach (float at in new[] { 10.65f, 13.8f, 16.9f, 20.05f, 23.3f }) world.Events.Add(at, SwingAtTanks);
            foreach (float at in new[] { 11.35f, 14.55f, 17.7f, 20.8f, 23.95f }) world.Events.Add(at, AutoAttackTanks);
        }
        world.Events.Add(11.45f, () => BeatSeams(0, SeamArmState, SeamArmMask));
        world.Events.Add(11.55f, () => StartStrips(0));
        world.Events.Add(15.45f, () => BeatSeams(1, SeamArmState, SeamArmMask));
        world.Events.Add(15.6f, () => StartStrips(1));
        world.Events.Add(18.5f, () => BeatSeams(0, SeamFireState, SeamFireMask));
        world.Events.Add(19.45f, () => BeatSeams(2, SeamArmState, SeamArmMask));
        world.Events.Add(19.55f, () => StartStrips(2));
        world.Events.Add(20.75f, () => RemoveSeams(0));
        world.Events.Add(22.55f, () => BeatSeams(1, SeamFireState, SeamFireMask));
        world.Events.Add(24.75f, () => RemoveSeams(1));
        world.Events.Add(26.35f, () => pandora?.Cast(ActionId.AkhMornPandora, animationLock: 3.1f));
        world.Events.Add(26.5f, () => BeatSeams(2, SeamFireState, SeamFireMask));
        world.Events.Add(28.75f, () => RemoveSeams(2));
        for (var group = 0; group < GroupCount; group++)
            for (var hit = 1; hit < MaxHitCount; hit++)
            {
                var g = group;
                var h = hit;
                world.Events.Add(HitAt(g, h), () => RollStrips(g, h));
            }
        // Only a solo roster lacks partners. A full party can run without a selected AI.
        if (!solo)
        {
            world.Events.Add(34.05f, PickAkhMornTargets);
            var owner = existingBoss == null ? null : ActionActorSnapshot.Capture(existingBoss);
            var left = FruAkhMorn.FromPandora(Actions.AkhMornPandoraLeft, owner);
            var right = FruAkhMorn.FromPandora(Actions.AkhMornPandoraRight, owner);
            world.Events.Add(34.45f, () => AkhMornOnLightParties(left, right));
        }
    }

    internal void TrackTankFacing()
    {
        if (trackEnmity) pandora?.KeepFacing(ActiveTank(world));
    }

    internal void EndEncounterBlock()
    {
        trackEnmity = false;
        pandora?.KeepFacing(null);
        foreach (var strip in strips) strip?.Despawn();
        foreach (var helper in targetedHelpers) helper?.Despawn();
        for (var group = 0; group < GroupCount; group++) RemoveSeams(group);
    }

    private void SpawnActors(SimEnemy? existingBoss)
    {
        pandora = existingBoss ?? world.SpawnEnemy(FruMechanicBosses.Pandora);
        for (var group = 0; group < GroupCount; group++)
            for (var seam = 0; seam < SeamsPerGroup; seam++)
                for (var light = 0; light < 2; light++)
                    strips[group, seam, light] = SpawnHelper(state.Strip(group, seam, light == 1, 0)!.Value);
        for (var i = 0; i < targetedHelpers.Length; i++)
            targetedHelpers[i] = SpawnHelper(new Placement(Vector3.Zero, 0f));
    }

    private SimEnemy? SpawnHelper(Placement placement) => world.SpawnEnemy(new EnemySpawnConfig(
        BNpcBaseId: BNpcBaseId.Helper,
        NameId: BNpcNameId.Pandora,
        Level: 1,
        EnemyList: EnemyListMode.Never,
        Visibility: SpawnVisibility.InvisibleHelper,
        Placement: placement));

    private void SpawnSeams()
    {
        for (var group = 0; group < GroupCount; group++)
            for (var seam = 0; seam < SeamsPerGroup; seam++)
                seams[group, seam] = world.SpawnEventObject(new EventObjectSpawnConfig
                {
                    EObjId = EObjId.ExalineSeam,
                    Placement = state.Seam(group, seam),
                    EventId = DirectorEventId,
                    TargetableStatus = 5,
                    TimelineState = 4,
                    Arg2 = (SeamArg2Base + (uint)(group * SeamsPerGroup + seam)) << 16 | 3,
                });
    }

    private void BeatAllSeams(uint beatState, uint mask)
    {
        for (var group = 0; group < GroupCount; group++)
            BeatSeams(group, beatState, mask);
    }

    private void BeatSeams(int group, uint beatState, uint mask)
    {
        for (var seam = 0; seam < SeamsPerGroup; seam++)
            seams[group, seam]?.PlayBeat(beatState, mask);
    }

    private void RemoveSeams(int group)
    {
        for (var seam = 0; seam < SeamsPerGroup; seam++)
        {
            seams[group, seam]?.Despawn();
            seams[group, seam] = null;
        }
    }

    private void StartStrips(int group)
    {
        for (var seam = 0; seam < SeamsPerGroup; seam++)
        {
            strips[group, seam, 0]?.Cast(Actions.PathOfDarknessFirst);
            strips[group, seam, 1]?.Cast(Actions.PathOfLightFirst);
        }
    }

    private void RollStrips(int group, int hit)
    {
        for (var seam = 0; seam < SeamsPerGroup; seam++)
            for (var light = 0; light < 2; light++)
            {
                if (state.Strip(group, seam, light == 1, hit) is not { } placement) continue;
                strips[group, seam, light]?.SetPosition(placement);
                strips[group, seam, light]?.Cast(light == 1 ? Actions.PathOfLightRest : Actions.PathOfDarknessRest);
            }
    }

    private void SwingAtTanks() => pandora?.Cast(ActionId.PandoraAttack, animationLock: 0.2f);

    // The hitting helpers stand on Pandora, facing her way.
    private void AutoAttackTanks()
    {
        if (pandora is null) return;
        foreach (var helper in targetedHelpers) helper?.SetPosition(pandora.Placement());
        if (world.Party.Get(PartyRole.MainTank) is { } mainTank) targetedHelpers[0]?.Cast(Actions.PandoraAutoAttack, mainTank);
        if (world.Party.Get(PartyRole.OffTank) is { } offTank) targetedHelpers[1]?.Cast(Actions.PandoraAutoAttack, offTank);
    }

    // As the bar ends: one random member of the four furthest to Pandora's left, and one of the
    // four furthest to her right.
    private void PickAkhMornTargets()
    {
        if (pandora is null) return;
        var byBearing = world.Party.Find.ByBearing(pandora.Placement());
        if (byBearing.Count == 0) return;
        var half = Math.Min(4, byBearing.Count);
        var right = byBearing[Math.Min(state.AkhMornRightPick, half - 1)];
        var left = byBearing[byBearing.Count - 1 - Math.Min(state.AkhMornLeftPick, half - 1)];
        var targets = FruTargets.For(world);
        var id = "fru.akh" + BladeNumber;
        if (targets?.Has(id) == true && byBearing.Count >= 2)
        {
            var split = byBearing.Count / 2;
            right = FruTargets.Eligible(targets, id, byBearing.Take(split), byBearing[Math.Min(state.AkhMornRightPick, split - 1)]);
            left = FruTargets.Eligible(targets, id, byBearing.Skip(split), byBearing[Math.Max(split, byBearing.Count - 1 - state.AkhMornLeftPick)]);
        }
        akhMornRightTarget = ActionActorSnapshot.Capture(right);
        akhMornLeftTarget = ActionActorSnapshot.Capture(left);
    }

    private void AkhMornOnLightParties(EnemyAction leftAction, EnemyAction rightAction)
    {
        if (akhMornLeftTarget is { IsCurrent: true } left) targetedHelpers[0]?.Cast(leftAction, left.Actor);
        if (akhMornRightTarget is { IsCurrent: true } right) targetedHelpers[1]?.Cast(rightAction, right.Actor);
    }
}
