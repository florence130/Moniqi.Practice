using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;

// Nidhogg on the FFLogs P3 timeline (BossMod P3DiveFromGrace for the rules: a High Jump leaves its
// tower where the player stood, Spineshatter 14y ahead of their facing, Elusive 14y behind; first
// towers are for third in line, second for first in line, third for whoever the strategy sends).
// UNVERIFIED: which player Eye of the Tyrant targets (any of the five, it is shared), Drachenlance's
// first facing (a random cardinal), the tethers' first holders (random non-tanks).
public sealed class DragonsongP3DiveFromGraceScenario : IScenario
{
    public string Name => "Dive from Grace";
    public IPhase Phase => DragonsongZone.Nidhogg;
    public float BgmSecondsAtStart => 2.3f;
    public bool SupportsSolo => true;
    public IReadOnlyList<IScenarioAi> AiStrats => [new DragonsongP3DiveFromGraceMoguAi()];

    public void DrawSettings() => settingsWindow.Draw();
    public object SettingsOverrides => settingsWindow.Overrides;
    private readonly DragonsongP3DiveFromGraceSettingsWindow settingsWindow = new();

    internal const ushort NidhoggLeaves = 4575;
    private const float NidhoggLeavesSeconds = 6.7f;
    // A copy leaves with m0711's hide/mon_sp001: shown at 0.17s, faded out by 0.83s, the leap between.
    private const ushort DrakeLeaps = 4573;
    // UNVERIFIED: the exact release-to-departure interval; original-speed clears only bound it.
    private const float LeapAfterGeirskogul = 1.5f;

    private SimWorld world = null!;
    private DragonsongP3DiveFromGraceState state = null!;
    private SimEnemy? nidhogg;
    private readonly DragonsongChoreography.Stage stage = new();
    private readonly DragonsongHelpers helpers = new();
    private readonly List<SimEnemy> drakes = [];
    private readonly List<(SimEnemy Drake, Vector3 Tower)>[] waves = [[], [], []];
    private readonly List<SimTether> tethers = [];
    private DragonsongP3DiveFromGraceMoguAi? selectedStrategy;
    private sealed record DrakeDeparture(Guid ExecutionId, long CastRevision, long Life, DamageEventContext Context);
    private readonly Dictionary<SimEnemy, DrakeDeparture> departures = [];

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        world = worldParam;
        state = new DragonsongP3DiveFromGraceState(world.Rng, settingsWindow.Overrides);
        foreach (var w in waves) w.Clear();
        drakes.Clear();
        tethers.Clear();
        departures.Clear();
        selectedStrategy?.End();
        selectedStrategy = selectedAi is 0 ? new DragonsongP3DiveFromGraceMoguAi() : null;
        selectedStrategy?.Run(state, world);

        world.Events.Add(0f, Spawn);
        // Nidhogg's other logged casts (P3 log time = this block's).
        stage.Own(BNpcBaseId.Nidhogg, () => nidhogg, ActionId.FinalChorus, ActionId.DiveFromGrace, ActionId.GnashAndLash, ActionId.LashAndGnash, ActionId.EyeOfTheTyrant, ActionId.Drachenlance, ActionId.SoulTether)
            .Play(world, DragonsongChoreography.P3, offset: 0f, to: 109f);
        DragonsongFight.Clock(world, 0f);
        DragonsongAutoAttack.Swings(world, () => nidhogg, DragonsongAutoAttack.Id.Nidhogg, PartyRole.MainTank, DragonsongAutoAttack.Times.P3Nidhogg);
        // His pink fog starts with the cast at P3 0 (video 2); a cast sent before his model loads shows nothing.
        // The deadline is on the world clock: in a full run P3 starts about 190s in.
        var chorus = Actions.Shown(ActionId.FinalChorus);
        chorus = chorus with { Cast = chorus.Cast with { ListSelf = true } };
        world.Events.Add(0.05f, () => CastOnceDrawn(nidhogg, chorus, deadline: world.Events.Elapsed + 1f));
        world.Events.Add(FinalChorusAt, () => helpers.At(Vector3.Zero)?.Cast(Actions.FinalChorusAoe));
        world.Events.Add(NidhoggTargetableAt, () => nidhogg?.SetTargetable(true));
        world.Events.Add(0.4f, () => DragonsongZone.Talk(world, nidhogg, BattleTalkLine.FinalChorus, BNpcNameId.Nidhogg));
        world.Events.Add(7.0f, () => DragonsongZone.Talk(world, nidhogg, BattleTalkLine.ChorusWithstood, BNpcNameId.Nidhogg));
        world.Events.Add(OrdersAt, MarkOrders);
        world.Events.Add(OrdersAt, () => nidhogg?.Cast(Actions.DiveFromGrace));
        world.Events.Add(DirectionsAt, MarkDirections);
        for (var pair = 0; pair < 2; pair++)
        {
            var p = pair;
            world.Events.Add(WheelAt[p][0] - 11.2f, () => nidhogg?.Cast(state.LashFirst ? Actions.LashAndGnash : Actions.GnashAndLash));
            world.Events.Add(WheelAt[p][0], () => helpers.At(Vector3.Zero)?.Cast(state.LashFirst ? Actions.LashingWheel : Actions.GnashingWheel));
            world.Events.Add(WheelAt[p][1], () => helpers.At(Vector3.Zero)?.Cast(state.LashFirst ? Actions.GnashingWheel : Actions.LashingWheel));
            world.Events.Add(EyeAt[p], () => Eye(p == 0 ? 1 : 3));
        }
        for (var wave = 0; wave < 3; wave++)
        {
            var w = wave;
            world.Events.Add(JumpAt[w], () => Jump(w));
            world.Events.Add(TowersAt[w] - 2.5f, () => { foreach (var (drake, tower) in waves[w]) { drake.SetPosition(new Placement(tower, drake.Rotation)); drake.Cast(Actions.DarkdragonDive); } });
            world.Events.Add(GeirskogulAimAt(w), () => AimGeirskoguls(waves[w].Select(t => t.Drake), departAfterRelease: true));
        }
        world.Events.Add(FirstDrachenlanceAt - 3.5f, () => Drachenlance(state.FirstDrachenlanceBearing));
        world.Events.Add(FourTowersAt - 5f, FourTowers);
        world.Events.Add(TethersAt, Tethers);
        world.Events.Add(LastGeirskogulAimAt, () => AimGeirskoguls(drakes.Take(4).Where((_, i) => i != state.TetheringDrake)));
        world.Events.Add(SoulTetherAt, SoulTethers);
        if (DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true })
        {
            var swings = DragonsongAutoAttack.Times.P3Nidhogg;
            void Cover(float at, PartyRole role, DragonsongFight.Move move, PartyRole? recipient = null) =>
                DragonsongFight.Plan(world, at, role, move, () => nidhogg, recipient);
            Cover(swings[0] - 1.5f, PartyRole.MainTank, DragonsongFight.Move.Short);
            Cover(swings[0] - 1f, PartyRole.RegenHealer, DragonsongFight.Move.TankCooldown, PartyRole.MainTank);
            Cover(swings[3] - 2f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, PartyRole.MainTank);
            Cover(swings[3] - 1.5f, PartyRole.OffTank, DragonsongFight.Move.Reprisal);
            Cover(swings[5] - 1f, PartyRole.MainTank, DragonsongFight.Move.Reprisal);
            Cover(swings[7] - 1.5f, PartyRole.OffTank, DragonsongFight.Move.TankCover, PartyRole.MainTank);
            // Hold the final Aetherflow through the second auto pair. The field is due eight
            // seconds before the tether, ahead of its four towers and both damage snapshots.
            world.Events.Add(TowersAt[2], () => DragonsongFight.ReserveSoil(world, SoulTetherAt - 5f - TowersAt[2]));
        }
        world.Events.Add(SoulTetherAt - 14f, () => PlanSoulTetherMitigation(world, nidhogg));
        world.Events.Add(SoulTetherAt + 1.25f, () =>
        {
            if (DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true } &&
                DragonsongFight.AutomaticPartyMember(world, PartyRole.MainTank) is { Proxy.ClassJob: 21 } tank && tank.Health < tank.MaxHealth / 2)
                DragonsongFight.Plan(world, 0, PartyRole.MainTank, DragonsongFight.Move.Equilibrium, () => nidhogg);
        });
        // The drakes leave once the last Geirskogul and the Soul Tether land (FFLogs: 84.1s).
        // Only the four tower copies are still there; the fifth left after wave 2.
        world.Events.Add(SoulTetherAt + 1.4f, () => { foreach (var drake in drakes.Take(4)) drake.PlayActionTimeline(DrakeLeaps); });
        world.Events.Add(SoulTetherAt + 2.4f, () => { foreach (var drake in drakes) drake.Despawn(); });
        world.Events.Add(LastDrachenlanceAt - 3.5f, () => Drachenlance(180f));
        var fullPhase = DragonsongFight.Of(world)?.Progression is { IsCurrent: true };
        if (fullPhase && DragonsongFight.Of(world) is { } fight &&
            Core.Native.Interfaces.Natives.Data.Action(ActionId.RevengeOfTheHordeP3) is { CastSeconds: > 0 } enrage)
            fight.NidhoggEnrageReleaseAt = world.Events.Elapsed + RevengeOfTheHordeAt + enrage.CastSeconds;
        world.Events.Add(RevengeOfTheHordeAt, () => nidhogg?.Cast(fullPhase
            ? Actions.RevengeOfTheHordeP3 : Actions.Shown(ActionId.RevengeOfTheHordeP3)));
        // He goes with his hide/mon_sp003: a dark dissolve, a burst 2.33s in, the model gone by 5.7s
        // (video 2: smoke 0.5s after his last frame, the burst 2.4s after).
        if (!fullPhase) world.Events.Add(NidhoggFallsAt, () =>
        {
            nidhogg?.Defeat(corpseFadeDelay: NidhoggLeavesSeconds);
            nidhogg?.PlayActionTimeline(NidhoggLeaves);
        });
        // Holds the block until P4 would begin, so a full run hands over on the logged beat.
        if (!fullPhase) world.Events.Add(EndAt, () => { });
    }

    public static Vector3 FourTower(int i) => Bearing(45f + i * 90f, FourTowerRadius);

    private void Spawn()
    {
        nidhogg = DragonsongPhaseActors.Spawn(world, new EnemySpawnConfig(BNpcBaseId.Nidhogg, NameId: BNpcNameId.Nidhogg, Level: Level,
            Targetable: false, Placement: new Placement(Vector3.Zero, MathF.PI)));
        // Five copies, as in all three kills: three for wave 1, two for wave 2 (wave 1 is still casting
        // Geirskogul when it jumps), wave 1's three again for wave 3, and four of them for the last towers.
        for (var i = 0; i < 5; i++)
            if (world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.NidhoggDrake, NameId: BNpcNameId.Nidhogg, Level: Level,
                    EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.HiddenUntilShown, Placement: new Placement(FourTower(i % 4), 0f))) is { } drake)
                drakes.Add(drake);
        helpers.Spawn(world, 12);
    }

    // Cast at the actor itself, as the logs have Final Chorus: its target-side VFX (the blue wings,
    // m0285show_sp04c5t/c6t) need a target in the packet, so the action lists itself (CastSpec.ListSelf).
    private void CastOnceDrawn(SimEnemy? actor, EnemyAction action, float deadline)
    {
        if (actor is not { IsActive: true }) return;
        if (actor.Proxy is { Exists: true, IsModelReady: true } || world.Events.Elapsed >= deadline)
            actor.Cast(action, actor);
        else
            world.Events.Add(0.05f, () => CastOnceDrawn(actor, action, deadline));
    }

    private SimCharacter? Member(PartyRole role) => world.Party.Get(role) is { } m && m.IsAlive() ? m : null;

    private void MarkOrders()
    {
        foreach (var (role, order) in state.Order)
            if (Member(role) is { } m)
            {
                m.AttachLockonVfx(LockonId.FirstInLine + (uint)order - 1, $"第{order}组塔");
                m.AddStatus((ushort)(StatusId.FirstInLine + order - 1), 9999f);
            }
    }

    private void MarkDirections()
    {
        foreach (var (role, kind) in state.Kind)
            Member(role)?.AddStatus(kind switch { JumpKind.High => StatusId.HighJumpTarget, JumpKind.Forward => StatusId.SpineshatterDiveTarget, _ => StatusId.ElusiveJumpTarget },
                JumpAt[state.Order[role] - 1] - DirectionsAt);
    }

    // A drake lands on each player of this wave; its tower goes where the player's facing says.
    private void Jump(int wave)
    {
        selectedStrategy?.RefreshJumpFacing(wave + 1);
        var d = new[] { 0, 3, 0 }[wave];
        foreach (var role in state.InOrder(wave + 1))
        {
            if (Member(role) is not { } target || drakes.Count == 0) continue;
            var drake = drakes[d++ % drakes.Count];
            var kind = state.Kind[role];
            var facing = new Vector3(MathF.Sin(target.Rotation), 0, MathF.Cos(target.Rotation));
            var at = DragonsongHelpers.Flat(target.Position);
            var tower = kind switch { JumpKind.High => at, JumpKind.Forward => at + facing * JumpTowerOffset, _ => at - facing * JumpTowerOffset };
            drake.SetPosition(new Placement(at, target.Rotation));
            drake.Cast(Actions.DarkJumps[(int)kind], target);
            target.RemoveStatus((ushort)(StatusId.FirstInLine + wave));
            waves[wave].Add((drake, tower));
        }
    }

    // Shared by the five not jumped on this wave; aimed at the first of them.
    private void Eye(int jumpedOrder)
    {
        var target = Enum.GetValues<PartyRole>().Where(r => state.Order[r] != jumpedOrder).Select(Member).FirstOrDefault(m => m != null);
        if (target != null) nidhogg?.Cast(Actions.EyeOfTheTyrant, target);
    }

    // Each drake turns to whoever is nearest it as the cast begins and fires that way.
    private void AimGeirskoguls(IEnumerable<SimEnemy> sources, bool departAfterRelease = false)
    {
        foreach (var drake in sources)
        {
            var nearest = world.Party.ActiveMembers().Where(m => m.IsAlive()).MinBy(m => Vector3.Distance(m.Position, drake.Position));
            if (nearest is null) continue;
            var toward = nearest.Position - drake.Position;
            drake.SetPosition(new Placement(drake.Position, MathF.Atan2(toward.X, toward.Z)));
            var previousExecution = drake.Casting.ActionExecutionId;
            drake.Cast(Actions.Geirskogul);
            if (departAfterRelease && drake.Casting.ActionExecutionId is { } execution && execution != previousExecution)
                departures[drake] = new(execution, drake.Casting.Revision, drake.LifeRevision, world.DamageContext);
        }
    }

    private void Drachenlance(float bearing)
    {
        var facing = Bearing(bearing, 1f);
        nidhogg?.SetRotation(MathF.Atan2(facing.X, facing.Z));
        nidhogg?.Cast(Actions.Drachenlance);
        helpers.At(Vector3.Zero, MathF.Atan2(facing.X, facing.Z))?.Cast(Actions.DrachenlanceAoe);
    }

    private void FourTowers()
    {
        for (var i = 0; i < 4 && i < drakes.Count; i++)
        {
            drakes[i].SetPosition(new Placement(FourTower(i), 0f));
            drakes[i].Cast(Actions.DarkdragonDiveFor[state.FourTowerCounts[i] - 1]);
        }
    }

    // From Nidhogg and one drake to two random non-tanks; tanks take them over through the beam.
    private void Tethers()
    {
        var holders = world.Party.ActiveMembers().Where(m => m.IsAlive() && m is ISimPartyMember { Role: not (PartyRole.MainTank or PartyRole.OffTank) })
            .OrderBy(_ => world.Rng.Next(int.MaxValue)).Take(2).ToList();
        if (holders.Count < 2 || nidhogg is null || drakes.Count <= state.TetheringDrake) return;
        tethers.Add(world.Tether(nidhogg, End.Passable(holders[0]), TetherId.HolyShieldBash));
        tethers.Add(world.Tether(drakes[state.TetheringDrake], End.Passable(holders[1]), TetherId.HolyShieldBash));
    }

    public SimCharacter? TetherHolder(int i) => i < tethers.Count ? tethers[i].B : null;

    internal static void PlanSoulTetherMitigation(SimWorld world, SimEnemy? nidhogg)
    {
        if (DragonsongFight.Of(world) is not { } fight) return;
        const float lead = 14f;
        void Before(float seconds, PartyRole role, DragonsongFight.Move move, PartyRole? target = null) =>
            DragonsongFight.Plan(world, lead - seconds, role, move, () => nidhogg, target);

        var pressAt = world.Events.Elapsed + lead - 3.5f;
        PartyRole? shieldTarget = null;
        foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
        {
            if (DragonsongFight.AutomaticPartyMember(world, role) is not { } tank) continue;
            if (!fight.RechargingAt(tank, DragonsongFight.Move.Invulnerability, pressAt))
            {
                Before(3.5f, role, DragonsongFight.Move.Invulnerability);
                if (role == PartyRole.MainTank && tank.Proxy?.ClassJob == 21)
                {
                    // Holmgang leaves one HP. Cover the next pair of boss autos while the healers refill it.
                    Before(1f, role, DragonsongFight.Move.Rampart);
                    Before(-1.8f, role, DragonsongFight.Move.Short);
                    Before(3f, PartyRole.ShieldHealer, DragonsongFight.Move.TankShield, role);
                }
                continue;
            }
            Before(14f, role, DragonsongFight.Move.Rampart);
            Before(11f, role, DragonsongFight.Move.Major);
            Before(2.6f, role, DragonsongFight.Move.Short);
            if (tank.Proxy?.ClassJob == 21)
            {
                Before(6.5f, role, DragonsongFight.Move.ThrillOfBattle);
                Before(4.7f, role, DragonsongFight.Move.Equilibrium);
            }
            // The Warrior can refill its increased HP before the snapshot. Direct external support
            // to the other tether when both invulnerabilities were spent on Thordan.
            if (shieldTarget == null || tank.Proxy?.ClassJob != 21) shieldTarget = role;
        }
        if (shieldTarget is not { } target) return;
        Before(12f, PartyRole.OffTank, DragonsongFight.Move.TankParty);
        Before(10f, PartyRole.PhysRangedDps, DragonsongFight.Move.RangedParty);
        Before(9f, PartyRole.RegenHealer, DragonsongFight.Move.HealerBig);
        Before(8f, PartyRole.ShieldHealer, DragonsongFight.Move.HealerField);
        Before(6f, PartyRole.ShieldHealer, DragonsongFight.Move.TankCooldown, target);
        Before(5f, PartyRole.RegenHealer, DragonsongFight.Move.TankCooldown, target);
        Before(3f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, target);
    }

    private void SoulTethers()
    {
        foreach (var tether in tethers)
        {
            if (tether.A is SimEnemy { IsActive: true } source && tether.B is { } holder && holder.IsAlive())
                source.Cast(Actions.SoulTether, holder);
            tether.Despawn();
        }
        tethers.Clear();
    }

    internal bool HoldingThroughThirdRay(SimCharacter member) => selectedStrategy?.HoldingThroughThirdRay(member) == true;

    internal bool HoldingJumpFacing(SimCharacter member, float castSeconds = 0) => selectedStrategy?.HoldingJumpFacing(member, castSeconds) == true;

    public void OnRunEnd(SimWorld world)
    {
        departures.Clear();
        selectedStrategy?.End();
        selectedStrategy = null;
        helpers.Clear();
        stage.Clear();
        drakes.Clear();
        tethers.Clear();
    }

    public void Tick(float delta, float elapsed) => selectedStrategy?.Tick(state, world, delta);

    public void OnActionResolved(ActionResolved resolved)
    {
        selectedStrategy?.Observe(resolved);
        if (resolved.Caster is not SimEnemy { BNpcBaseId: BNpcBaseId.NidhoggDrake } drake) return;
        var id = resolved.Action.ActionId;
        var expected = id == ActionId.DarkdragonDive ? 1
            : id >= ActionId.DarkdragonDiveForOne && id <= ActionId.DarkdragonDiveForOne + 3 ? (int)(id - ActionId.DarkdragonDiveForOne + 1) : 0;
        if (expected > 0 && resolved.Hits.Count != expected) helpers.At(resolved.Origin.Position)?.Cast(Actions.DarkdragonDiveFail);
    }

    public void OnActionReleased(ActionReleased released)
    {
        if (released.Action.ActionId != ActionId.Geirskogul || released.Sequence == 0
            || released.Caster is not SimEnemy { BNpcBaseId: BNpcBaseId.NidhoggDrake } drake
            || !departures.TryGetValue(drake, out var departure)
            || released.ExecutionId != departure.ExecutionId || !OwnsDeparture(drake, departure)) return;
        world.Events.Add(MathF.Max(0, released.WorldTime + LeapAfterGeirskogul - world.Events.Elapsed), () =>
        {
            if (!OwnsDeparture(drake, departure)) return;
            departures.Remove(drake);
            drake.PlayActionTimeline(DrakeLeaps);
            world.Events.Add(1f, () =>
            {
                if (drake.IsActive && drake.Casting.Revision == departure.CastRevision && world.DamageContext == departure.Context)
                    drake.SetPosition(new Placement(new Vector3(0, -1000, 0), 0));
            });
        });
    }

    private bool OwnsDeparture(SimEnemy drake, DrakeDeparture departure)
        => departures.TryGetValue(drake, out var current) && ReferenceEquals(current, departure)
            && drake.IsActive && drake.IsAlive() && drake.LifeRevision == departure.Life
            && drake.Casting.ActionExecutionId == departure.ExecutionId && drake.Casting.Revision == departure.CastRevision
            && world.DamageContext == departure.Context;
}
