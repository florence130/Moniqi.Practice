using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Map;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Fru.FruConstants;
using static AnoMech.Scenarios.Fru.P5ParadiseRegained.FruP5ParadiseRegainedState;
using Actions = AnoMech.Scenarios.Fru.FruActions;

namespace AnoMech.Scenarios.Fru.P5ParadiseRegained;

// Owned by the encounter that accepts the original Provoke release on Pandora.
internal interface IFruPandoraWingEnmity
{
    SimCharacter? CurrentEnmityTarget { get; }
}

public sealed class FruP5ParadiseRegainedScenario : IScenario
{
    public string Name => "Paradise Regained";
    public IPhase Phase => FruZone.P5;
    IReadOnlyList<EnemySpawnConfig> IScenario.OpeningEnemies(SimWorld world) => [FruMechanicBosses.Pandora];

    public IReadOnlyList<IScenarioAi> AiStrats => [new FruP5ParadiseRegainedAi()];

    public void DrawSettings() => settingsWindow.Draw();
    public object SettingsOverrides => settingsWindow.Overrides;
    private readonly FruP5ParadiseRegainedSettingsWindow settingsWindow = new();

    private SimWorld world = null!;
    private FruP5ParadiseRegainedState state = null!;
    private SimEnemy? pandora;
    private ActionActorSnapshot? firstCleaveTarget;
    private bool encounterWings;
    private FruParadiseRegainedNumbers? numbers;
    private SimEnemy? busterHelper;
    private SimEnemy? towerHelper;
    private readonly MapEffectTower?[] towers = new MapEffectTower?[3];
    private SimTether? wingTether;
    private ActionActorSnapshot? wingBait;
    // Per round: the light line's helper, then the dark one's.
    private readonly SimEnemy?[,] lineHelpers = new SimEnemy?[4, 2];
    private readonly bool[] linesAimed = new bool[4];
    private int wingNumber;

    public void Run(SimWorld worldParam, int? selectedAi) => Start(worldParam, selectedAi, null, false, null);

    internal void Start(SimWorld worldParam, int? selectedAi, SimEnemy? existingBoss, bool second, bool? darkFirst)
    {
        world = worldParam;
        encounterWings = existingBoss != null;
        wingNumber = second ? 2 : 1;
        firstCleaveTarget = null;
        wingBait = null;
        Array.Clear(linesAimed);
        state = new FruP5ParadiseRegainedState(world.Rng, existingBoss == null ? settingsWindow.Overrides :
            new FruP5ParadiseRegainedStateOverrides { DarkFirst = darkFirst });
        // Offsets from 40319 in three retail clears: 40316 at 28.87-28.94s in round one
        // and 23.60-23.83s in round two, with both possible first-wing orders.
        var lineShift = existingBoss == null ? 0f : EncounterLineShift(second);
        // In 6MaK/6 the first cleave releases before the first tower (56.760 vs 56.894).
        // Both independent clears show the same separation and a 0.80s helper delay.
        var firstCleaveAt = encounterWings && !second ? 15.52f : TowerHitAt(0);
        var secondCleaveAt = encounterWings && !second ? 19.26f : 19.4f;
        if (selectedAi is { } idx && idx < AiStrats.Count)
            ((FruP5ParadiseRegainedAi)AiStrats[idx]).Run(state, world, lineShift,
                encounterWings ? () => (firstCleaveTarget?.Actor as ISimPartyMember)?.Role : null, firstCleaveAt);

        world.Events.Add(0f, () => SpawnActors(existingBoss));
        world.Events.Add(1f, () => pandora?.SetTarget(DisplayTank, follow: false));
        world.Events.Add(1.3f, () => pandora?.Cast(ActionId.ParadiseRegained, animationLock: 3.1f));
        world.Events.Add(TowerShowAt(0), () => ShowTower(0));
        if (!second)
        {
            world.Events.Add(7.27f, () => FruZone.BattleTalk(world, 39, RyneBattleTalk));
            world.Events.Add(12.4f, () => FruZone.BattleTalk(world, 40, GaiaBattleTalk));
            world.Events.Add(49.45f + lineShift, () => FruZone.BattleTalk(world, 41, GaiaBattleTalk));
            world.Events.Add(54.45f + lineShift, () => FruZone.BattleTalk(world, 42, RyneBattleTalk));
        }
        world.Events.Add(existingBoss == null ? 8.3f : 8.42f, () =>
        {
            if (encounterWings && CurrentEnmityTarget is { } holder) firstCleaveTarget = ActionActorSnapshot.Capture(holder);
            pandora?.SetModelState(4);
            TetherWingBait(0);
            pandora?.Cast(state.DarkFirst ? ActionId.WingsDarkThenLight : ActionId.WingsLightThenDark, animationLock: 0.2f);
        });
        world.Events.Add(TowerShowAt(1), () => ShowTower(1));
        if (!encounterWings) world.Events.Add(12.4f, TargetWingBait);
        world.Events.Add(TowerShowAt(2), () => ShowTower(2));
        if (!encounterWings) world.Events.Add(15.5f, () => FaceTank(PartyRole.MainTank));
        world.Events.Add(TowerHitAt(0), () => ResolveTower(0));
        world.Events.Add(firstCleaveAt, () => WingCleave(0));
        world.Events.Add(firstCleaveAt + .8f, () => WingBuster(0));
        world.Events.Add(17f, () => TetherWingBait(1));
        world.Events.Add(TowerHitAt(1), () => ResolveTower(1));
        world.Events.Add(secondCleaveAt, () => WingCleave(1));
        world.Events.Add(secondCleaveAt + .8f, () => { WingBuster(1); pandora?.SetModelState(0); });
        world.Events.Add(20.7f, () => wingTether?.Despawn());
        world.Events.Add(TowerHitAt(2), () => ResolveTower(2));
        world.Events.Add(23.1f, () =>
        {
            pandora?.SetRotation(MathF.PI);
            pandora?.SetTarget(DisplayTank, follow: false);
        });

        world.Events.Add(30.35f + lineShift, () => pandora?.Cast(ActionId.PolarizingStrikes, animationLock: 2.1f));
        for (var round = 0; round < 4; round++)
        {
            var r = round;
            world.Events.Add(LinesAt(r) - 0.1f + lineShift, () => AimLines(r));
            world.Events.Add(LinesAt(r) + lineShift, () => CastLines(r));
            if (r < 3) world.Events.Add(PathsCastAt(r) + lineShift, () => pandora?.Cast(ActionId.PolarizingPaths, animationLock: 2.1f));
            world.Events.Add(EchoAt(r) + lineShift, () => Echo(r));
        }
    }

    public void Tick(float delta, float elapsed)
    {
        foreach (var tower in towers) tower?.Tick(world.Party);
    }

    internal void EndEncounterBlock()
    {
        if (numbers != null && ReferenceEquals(world.Numbers, numbers)) world.Numbers = numbers.Encounter;
        numbers = null;
        wingTether?.Despawn();
        towerHelper?.Despawn();
        busterHelper?.Despawn();
        foreach (var helper in lineHelpers) helper?.Despawn();
        for (int i = 0; i < towers.Length; i++)
        {
            if (towers[i] != null) world.Map.AddEffect(MapEffect.TowerHide, state.TowerSlot(i));
            towers[i] = null;
        }
    }

    private void SpawnActors(SimEnemy? existingBoss)
    {
        pandora = existingBoss ?? world.SpawnEnemy(FruMechanicBosses.Pandora);
        busterHelper = SpawnHelper(Vector3.Zero, MathF.PI);
        towerHelper = SpawnHelper(Vector3.Zero);
        for (var round = 0; round < 4; round++)
            for (var side = 0; side < 2; side++)
                lineHelpers[round, side] = SpawnHelper(Vector3.Zero);
        if (existingBoss != null && world.Numbers is { } encounter && ActionActorSnapshot.Capture(existingBoss) is { } owner)
            world.Numbers = numbers = new(encounter, world, owner, busterHelper, lineHelpers.OfType<SimEnemy>());
    }

    private SimEnemy? SpawnHelper(Vector3 position, float rotation = 0f) => world.SpawnEnemy(new EnemySpawnConfig(
        BNpcBaseId: BNpcBaseId.Helper,
        NameId: BNpcNameId.Pandora,
        Level: 1,
        EnemyList: EnemyListMode.Never,
        Visibility: SpawnVisibility.InvisibleHelper,
        Placement: new Placement(position, rotation)));

    private void ShowTower(int tower)
    {
        var slot = state.TowerSlot(tower);
        world.Map.AddEffect(MapEffect.TowerShow, slot);
        world.Map.AddEffect(MapEffect.TowerBase, (byte)(slot - MapEffect.ParadiseFirstTower + MapEffect.ParadiseFirstTowerBase));
        towers[tower] = new MapEffectTower(world.Map, slot, state.TowerPosition(tower), TowerRadius, MapEffect.TowerOccupied[..2], MapEffect.DarklitTowerEmpty);
    }

    private void FaceTank(PartyRole role)
    {
        if (world.Party.Get(role) is not { } tank || !tank.IsAlive()) return;
        pandora?.Face(tank);
    }

    private void ResolveTower(int tower)
    {
        towers[tower] = null;
        world.Map.AddEffect(MapEffect.TowerHide, state.TowerSlot(tower));
        towerHelper?.SetPosition(new Placement(state.TowerPosition(tower), 0f).Face(Vector3.Zero));
        towerHelper?.Cast(Actions.ParadiseTowerExplosion);
    }

    public void OnActionResolved(ActionResolved resolved)
        => Towers.ResolveTower(world, resolved, ActionId.ParadiseTowerExplosion, Actions.ParadiseTowerFailure, minSoakers: 2);

    // The buster goes to whoever the tether holds: the nearest player for dark, the farthest for light.
    private void TetherWingBait(int wing)
    {
        wingTether?.Despawn();
        wingTether = state.IsDark(wing)
            ? world.Tether(pandora, End.ClosestPlayer(), TetherId.WingsDark)
            : world.Tether(pandora, End.FarthestPlayer(), TetherId.WingsLight);
    }

    private void TargetWingBait()
    {
        if (wingTether?.B is { } bait) pandora?.SetTarget(bait, follow: false);
    }

    private SimCharacter? CurrentEnmityTarget => (world.SimEvents.Listener as IFruPandoraWingEnmity)?.CurrentEnmityTarget;
    private SimCharacter? DisplayTank => encounterWings ? CurrentEnmityTarget : world.Party.Get(PartyRole.MainTank);

    private void WingCleave(int wing)
    {
        // Scheduled casts run before the tether's next tick. Sample its distance rule now,
        // then keep that life for the delayed helper even if the party moves afterwards.
        wingBait = pandora != null && world.Party.Find.Extreme(pandora.Position, closest: state.IsDark(wing)) is { } bait
            ? ActionActorSnapshot.Capture(bait) : null;
        var action = state.IsDark(wing) ? Actions.WingsCleaveDark : Actions.WingsCleaveLight;
        if (!encounterWings)
        {
            if (wing == 1) FaceTank(PartyRole.OffTank);
            pandora?.Cast(action);
            return;
        }
        // Both 6MaK wings: the old tank keeps the first cone through a mid-cast Provoke.
        // The second cone aims at the new holder. The cone itself can still catch any player.
        var target = wing == 0
            ? (firstCleaveTarget is { IsCurrent: true } first ? first.Actor : null)
            : CurrentEnmityTarget;
        if (target != null && target.IsAlive()) pandora?.Cast(action, target);
        else pandora?.Cast(action);
    }

    private void WingBuster(int wing)
    {
        if (wingBait is not { IsCurrent: true } bait) return;
        busterHelper?.Cast(state.IsDark(wing) ? Actions.WingsBusterDark : Actions.WingsBusterLight, bait.Actor);
    }

    private void AimLines(int round)
    {
        if (pandora is not { } boss) return;
        // MMW: each half supplies a random aim. CruelPath separately checks the front
        // recipient of the resulting line for resistance down, regardless of its aim.
        var side = new Vector3(MathF.Cos(boss.Rotation), 0f, -MathF.Sin(boss.Rotation));
        float Offset(SimCharacter player) => Vector3.Dot(player.Position - boss.Position, side);
        var players = world.Party.ActiveMembers().OrderByDescending(Offset).ToArray();
        if (players.Length < 2) return;
        int split = players.Count(player => Offset(player) > 0f);
        // No clean split on the centreline or with one side empty. Preserve two
        // distinct aims using the same lateral ordering as the paired Akh Morns.
        if (split == 0 || split == players.Length) split = players.Length / 2;
        var rng = world.Stream("eden.pandora.polarizing");
        var light = players[rng.Next(split)];
        var dark = players[split + rng.Next(players.Length - split)];
        var targets = FruTargets.For(world);
        var id = $"fru.aim{wingNumber}.{round + 1}";
        if (targets?.Has(id) == true)
        {
            light = FruTargets.Eligible(targets, id, players.Take(split), light);
            dark = FruTargets.Eligible(targets, id, players.Skip(split), dark);
        }
        linesAimed[round] = true;
        TurnTo(lineHelpers[round, 0], light);
        TurnTo(lineHelpers[round, 1], dark);
    }

    private static void TurnTo(SimEnemy? helper, SimCharacter bait) => helper?.SetRotation(helper.Placement().Face(bait.Position).Rotation);

    private void CastLines(int round)
    {
        if (!linesAimed[round]) return;
        lineHelpers[round, 0]?.Cast(Actions.CruelPathOfLight);
        lineHelpers[round, 1]?.Cast(Actions.CruelPathOfDarkness);
    }

    // The echo repeats each line where it went, from the same helper, still turned to its bait.
    private void Echo(int round)
    {
        if (!linesAimed[round]) return;
        lineHelpers[round, 0]?.Cast(Actions.CruelPathOfLightEcho);
        lineHelpers[round, 1]?.Cast(Actions.CruelPathOfDarknessEcho);
    }
}
