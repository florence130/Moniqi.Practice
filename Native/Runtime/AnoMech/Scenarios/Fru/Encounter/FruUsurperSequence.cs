using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P2DiamondDust;
using AnoMech.Scenarios.Fru.P2LightRampant;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed class FruUsurperSequence : IWorldEventListener, IDisposable
{
    private static readonly EnemyAction Slap = new(40191)
    {
        // In all three kills the vulnerability lands 0.759 to 0.760 seconds after release.
        Effects = [Damage(Severity.TankBuster), ApplyImpactStatus(4162, 15f)],
        Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + .76f }
    };
    private static readonly EnemyAction SecondSlap = new(40192)
    {
        Effects = [FruSharedDamage.SecondSlap],
        Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + .8f }
    };
    private static readonly EnemyAction Ray = new(40211) { Effects = [FruSharedDamage.Eight] };
    private static readonly EnemyAction Auto = new(40176) { Effects = [Damage()], Timing = new() { DamageDelay = .8f } };
    private static readonly EnemyAction Zero = new(40333) { Effects = [Damage()], Timing = new() { DamageDelay = .17f } };
    private static readonly EnemyAction Enrage = new(40334) { Effects = [Damage(Severity.Lethal)] };
    private readonly FruPositioning? movement;
    private readonly SimWorld world;
    private readonly SimEnemy boss;
    private readonly FruEncounterRules rules;
    private readonly FruMechanicActors actors;
    private EventScheduler.Scope? block;
    private FruP2DiamondDustScenario? dust;
    private FruP2LightRampantScenario? light;
    private FruMirrorMirror? mirrors;
    private SimEnemy? zeroCaster;
    private float blockStart;
    private bool disposed;
    internal FruDamageReceipts Receipts { get; }

    internal FruUsurperSequence(SimWorld world, SimEnemy boss, FruEncounterRules rules, Func<SimCharacter?> currentAggro, int? ai)
    {
        movement = ai != null ? new(world) : null;
        this.world = world;
        this.boss = boss;
        this.rules = rules;
        actors = new(world);
        Receipts = new(world, rules);
        Receipts.Bind(new(EdenActor.Usurper), boss);
        boss.HealthFloor = 1;
        if (ai != null)
        {
            // Recorded party (6MaK/6), positions relative to arena center. The tank seats walk
            // independently of enmity: only the actual target and Provoke releases select victims.
            WalkTank(0, .94f, PartyRole.MainTank, .05f, 4.26f);
            WalkTank(0, .94f, PartyRole.OffTank, -.28f, 4.69f);
            WalkTank(7.7f, 8f, PartyRole.OffTank, -.01f, 3.44f);
            WalkTank(18.05f, 18.27f, PartyRole.OffTank, -.01f, 4.48f);
            WalkTank(21.50f, 24.20f, PartyRole.MainTank, .18f, 1.34f);
            WalkTank(24.95f, 25.98f, PartyRole.OffTank, -.25f, 2.01f);
            WalkTank(31.54f, 31.92f, PartyRole.OffTank, -.29f, 1.52f);
            WalkTank(28.0f, 29.06f, PartyRole.MainTank, 4.03f, -.58f);
            WalkTank(31.42f, 31.74f, PartyRole.MainTank, 4.97f, -.01f);
        }
        actors.At(6.26f, () => { if (currentAggro() is { } first) boss.Cast(Slap, first); });
        actors.At(12.90f, () => { if (currentAggro() is { } second) boss.Cast(SecondSlap, second); });
        actors.At(19.93f, () => BeginBlock(() => { dust = new(); dust.Start(world, ai, boss); }));
        actors.At(74.34f, () => { EndBlock(); HallowedRay(); });
        // 6MaK/6: 40179 begins at +85.870. The Light Rampant bar begins at +123.517,
        // with targetability returning at +160.588 on the same original.
        actors.At(85.87f, () => mirrors = new(world, boss, movement, currentAggro));
        actors.At(120.52f, () => BeginBlock(() => { light = new(); light.Start(world, ai, boss); }));
        actors.At(175.08f, () =>
        {
            EndBlock();
            boss.Cast(new EnemyAction(40224) { OnNativeRelease = _ => boss.SetTargetable(false) });
            movement?.CloseOnCastingBoss(boss);
        });
        foreach (float time in new[] { 18.39f, 21.43f, 74.17f, 82.24f, 85.28f, 91.34f, 94.38f,
                    103.42f, 106.45f, 109.48f, 112.51f, 120.56f, 128.64f, 160.58f, 168.63f, 171.66f })
            actors.At(time, () => { if (currentAggro() is { } target) boss.Cast(Auto, target); });
    }

    private void WalkTank(float start, float arrive, PartyRole seat, float x, float z)
    {
        actors.At(start, () =>
        {
            if (world.Party.Get(seat) is not { } tank || !world.Party.IsBotDriven(tank)) return;
            var spot = new Vector3(x, 0, z);
            var distance = Vector3.Distance(tank.Position, spot);
            if (distance > .05f) tank.MovePreciselyTo(spot, MathF.Min(AiManager.RunSpeed, distance / (arrive - start)));
        });
    }

    private void BeginBlock(Action start)
    {
        blockStart = world.Events.Elapsed;
        block = world.Events.CreateScope();
        block.Run(start);
    }

    private void HallowedRay()
    {
        var living = world.Party.ActiveMembers().ToArray();
        if (living.Length == 0) return;
        var marked = living[world.Stream("eden.usurper.ray").Next(living.Length)];
        marked.AttachLockonVfx(525);
        var direction = marked.Position - boss.Position;
        if (direction.LengthSquared() < .01f) direction = Vector3.UnitZ;
        var stack = boss.Position + Vector3.Normalize(direction) * 2.5f;
        movement?.Move(_ => stack);
        boss.Cast(40210);
        actors.At(5.45f, () => { boss.Face(marked.Position); boss.Cast(Ray); });
    }

    internal void Tick(float delta)
    {
        float elapsed = world.Events.Elapsed - blockStart;
        dust?.Tick(delta, elapsed);
        light?.Tick(delta, elapsed);
    }

    public void OnActionResolved(ActionResolved e) => block?.Run(() => { dust?.OnActionResolved(e); light?.OnActionResolved(e); });
    public void OnTetherEnded(TetherEnded e) => block?.Run(() => light?.OnTetherEnded(e));
    public void OnStatusAdded(StatusAdded e) => block?.Run(() => light?.OnStatusAdded(e));
    public void OnDamageApplied(DamageApplied e) { if (!disposed) Receipts.Accept(e); }

    public void OnActionReleased(ActionReleased e)
    {
        if (disposed || rules.Phase != EdenPhase.Usurper || e.Sequence == 0) return;
        if (ReferenceEquals(e.Caster, boss) && e.Action.ActionId == 40224 && zeroCaster == null)
        {
            var outcome = rules.SnapshotAbsoluteZero() == 40333 ? Zero : Enrage;
            zeroCaster = actors.Helper(boss.Placement(), BNpcNameId.Usurper);
            if (outcome == Zero && world.Numbers is FruEncounterNumbers numbers) numbers.BindRaidwideOwner(zeroCaster, boss);
            actors.At(.89f, () => zeroCaster.Cast(outcome));
        }
        else if (ReferenceEquals(e.Caster, zeroCaster)) rules.ConfirmAbsoluteZero(e.Action.ActionId);
    }

    private void EndBlock()
    {
        block?.Dispose();
        block = null;
        dust?.EndEncounterBlock();
        light?.EndEncounterBlock();
        dust = null;
        light = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        EndBlock();
        mirrors?.Dispose();
        boss.CancelCast(CastCancelReason.Cancelled);
        actors.Dispose();
    }
}
