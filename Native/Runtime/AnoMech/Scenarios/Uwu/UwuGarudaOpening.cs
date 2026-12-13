using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Uwu.UwuConstants;

namespace AnoMech.Scenarios.Uwu;

public sealed class UwuGarudaOpening : IScenario
{
    private sealed class OpeningAi : IScenarioAi { public string Name => "Off-tank intercept"; }
    private static readonly EnemyAction Slipstream = new(11091)
    {
        Effects = [Damage(), ApplyStatus(2, 3f)],
    };
    private static readonly EnemyAction Song = new(11074)
    {
        // UNVERIFIED: the line's width is absent from the Action row.
        Area = new() { CastTypeOverride = CastType.Rectangle, AdjustTargets = (ctx, _) => ctx.Party.Find.InsideRect(ctx.Origin, 3f, 40f)
            .OrderBy(p => Vector3.DistanceSquared(ctx.Origin.Position, p.Position)).ToArray() },
        Effects = [Damage(split: Distribution.WildCharge(1, frontHit: Severity.TankBuster))],
    };
    private static readonly EnemyAction Downburst = new(11088) { Effects = [Damage(Severity.TankBuster)] };
    private static readonly EnemyAction MistralShriek = new(11092)
    {
        Effects = [Damage()], Timing = new() { DamageDelay = 1.216f },
    };
    private sealed class OpeningNumbers : IDutyNumbers
    {
        public IncomingHit? Hit(EnemyAction action, SimCharacter caster) => action == MistralShriek &&
            caster is SimEnemy { BNpcBaseId: BNpcBaseId.Garuda } ? new(9534, 14963, 9534, 14963) : null;
    }
    private readonly OpeningNumbers numbers = new();
    private IDutyNumbers? previousNumbers;
    private SimWorld world = null!;
    private SimEnemy? garuda, whirlwind;
    private UwuSpinyPlume? spiny;
    private UwuSatinPlumes? satins;

    internal bool PartyAttacks { get; init; }
    public bool CanComplete => !PartyAttacks || satins?.Cleared == true && garuda?.HasStatus(StatusId.Woken) == true;
    public string Name => "Garuda opening";
    public IPhase Phase => UwuZone.Garuda;
    public IReadOnlyList<IScenarioAi> AiStrats { get; } = [new OpeningAi()];

    public void Run(SimWorld world, int? selectedAi)
    {
        this.world = world;
        previousNumbers = world.Numbers;
        world.Numbers = numbers;
        var healer = world.Rng.NextHealerRole();
        var clock = world.Events;
        garuda = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Garuda, BNpcNameId.Garuda, Level: 70,
            Targetable: true, LayoutId: BNpcLayoutId.Garuda, Placement: new Placement(Vector3.Zero, MathF.PI), MaxHealth: 1664845));
        whirlwind = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Dummy, BNpcNameId.Dummy, Level: 70,
            EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper));
        if (selectedAi.HasValue)
        {
            var moves = new AiManager(world);
            moves.Move(0, () => AiMove.All(new(-4, 5)), jitter: 0);
            moves.Move(0.1f, () => AiMove.Single(PartyRole.OffTank, new(9, 0)), jitter: 0);
            moves.Move(0.1f, () => AiMove.Single(healer, new(14, 0)), jitter: 0);
            void Tank(float t, Vector2 point) => moves.Move(t, () => AiMove.Single(PartyRole.MainTank, point), jitter: 0);
            Tank(.1f, new(0, -4));
            Tank(6.2f, new(-4, 0));
            moves.Move(11.5f, () => AiMove.All(new(-4, 5)), jitter: .2f);
            Tank(14f, new(0, -4));
            Tank(21.7f, new(-4, 0));
            Tank(24.3f, new(0, -4));
            if (PartyAttacks) Tank(28.4f, new(-4, 5));
            moves.Move(36.5f, () => AiMove.All(new(-10, -3)), jitter: 0);
        }
        spiny = null;
        satins = null;
        clock.Add(20.4f, () =>
        {
            if (PartyAttacks) satins = new(world);
            if (garuda != null) spiny = new UwuSpinyPlume(world, garuda, selectedAi.HasValue, satins);
        });
        void AimTank(EnemyAction action)
        {
            if (garuda == null || world.Party.Get(PartyRole.MainTank) is not { } tank) return;
            garuda.SetRotation(garuda.Placement().Face(tank.Position).Rotation);
            garuda.Cast(action);
        }
        clock.Add(6.013f, () => world.Party.Get(healer)?.AttachLockonVfx(LockonId.MistralSong, "寒风之歌"));
        clock.Add(6.103f, () => AimTank(Slipstream));
        clock.Add(11.269f, () => { if (world.Party.Get(healer) is { } marked) garuda?.Cast(Song, marked); });
        clock.Add(21.566f, () => AimTank(Slipstream));
        clock.Add(27.535f, () => AimTank(Downburst));
        clock.Add(34.885f, () => garuda?.SetTargetable(false));
        clock.Add(36.487f, FeatherRain);
        clock.Add(39.159f, () => garuda?.SetTargetable(true));
        clock.Add(39.248f, () => garuda?.Cast(MistralShriek));
        if (!PartyAttacks) return;
        clock.Add(69.771f, () => garuda?.SetTargetable(false));
        clock.Add(71.373f, FeatherRain);
        clock.Add(74.047f, () => garuda?.SetTargetable(true));
        clock.Add(92.317f, FeatherRain);
        clock.Add(103.772f, FeatherRain);
        if (selectedAi.HasValue)
        {
            var moves = new AiManager(world);
            moves.Move(80f, () => AiMove.All(Vector2.Zero), jitter: 0);
            moves.Move(92.33f, () => AiMove.All(new(6.5f, 0)), jitter: 0);
            moves.Move(103.79f, () => AiMove.All(Vector2.Zero), jitter: 0);
        }
    }

    private void FeatherRain()
    {
        var placements = RoleList.AllExcept(world.Rng, world.Party, []).List.Take(5)
            .Select(role => world.Party.Get(role)).Where(m => m != null && m.IsAlive())
            .Select(m => m!.Position).ToArray();
        foreach (var spot in placements)
        {
            var rain = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Dummy, BNpcNameId.Dummy, Level: 70,
                Placement: new(spot, 0), EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper));
            rain?.Cast(UwuActions.FeatherRain, spot);
        }
    }

    public void OnPlayerAction(PlayerAction action) => spiny?.OnPlayerAction(action);
    public void OnDamageApplied(DamageApplied hit)
    {
        spiny?.OnDamageApplied(hit);
        satins?.OnDamageApplied(hit);
    }
    public void OnActionReleased(ActionReleased action)
    {
        spiny?.OnActionReleased(action);
        satins?.OnActionReleased(action);
    }
    public void Tick(float delta, float elapsed) => spiny?.Tick(delta, elapsed);

    public void OnRunEnd(SimWorld owner)
    {
        spiny?.Dispose();
        if (ReferenceEquals(owner.Numbers, numbers)) owner.Numbers = previousNumbers;
    }

    public void OnActionResolved(ActionResolved resolved)
    {
        spiny?.OnActionResolved(resolved);
        if (resolved.Caster != garuda || resolved.Action != Song || resolved.Hits is not [var front, ..]) return;
        var spot = front.Position;
        foreach (float delay in new[] { 3.122f, 9.271f, 15.419f })
            world.Events.Add(delay, () =>
            {
                whirlwind?.SetPosition(spot);
                whirlwind?.Cast(UwuActions.GreatWhirlwind, spot);
            });
    }
}
