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
    internal SimEnemy Original => boss;
    private readonly FruEncounterRules rules;
    private readonly FruMechanicActors actors;
    private EventScheduler.Scope? block;
    private FruP2DiamondDustScenario? dust;
    private FruP2LightRampantScenario? light;
    private FruMirrorMirror? mirrors;
    private SimEnemy? zeroCaster;
    private const float DustAt = 19.77f, LightAt = 120.52f;
    private readonly float started;
    private float blockStart;
    internal (double TargetableFor, double HiddenFor)? NextIntermission(SimEnemy target)
    {
        if (!ReferenceEquals(target, boss) || !boss.Targetable) return null;
        float elapsed = world.Events.Elapsed - started;
        float dustHide = DustAt + FruP2DiamondDustScenario.HideOriginalAt;
        float lightHide = LightAt + FruP2LightRampantScenario.HideOriginalAt;
        if (elapsed < dustHide) return (dustHide - elapsed, FruP2DiamondDustScenario.ShowOriginalAt - FruP2DiamondDustScenario.HideOriginalAt);
        return elapsed < lightHide ? (lightHide - elapsed, FruP2LightRampantScenario.ShowOriginalAt - FruP2LightRampantScenario.HideOriginalAt) : null;
    }
    internal double? TimeUntilReturn
    {
        get
        {
            if (disposed || boss.Targetable) return null;
            float elapsed = world.Events.Elapsed - started;
            if (elapsed >= DustAt + FruP2DiamondDustScenario.HideOriginalAt && elapsed < DustAt + FruP2DiamondDustScenario.ShowOriginalAt)
                return DustAt + FruP2DiamondDustScenario.ShowOriginalAt - elapsed;
            if (elapsed >= LightAt + FruP2LightRampantScenario.HideOriginalAt && elapsed < LightAt + FruP2LightRampantScenario.ShowOriginalAt)
                return LightAt + FruP2LightRampantScenario.ShowOriginalAt - elapsed;
            return null;
        }
    }
    private bool disposed, rayReleased;
    internal FruDamageReceipts Receipts { get; }

    internal FruUsurperSequence(SimWorld world, SimEnemy boss, FruEncounterRules rules, Func<SimCharacter?> currentAggro, int? ai)
    {
        movement = ai != null ? new(world) : null;
        this.world = world;
        started = world.Events.Elapsed;
        this.boss = boss;
        this.rules = rules;
        actors = new(world);
        Receipts = new(world, rules);
        Receipts.Bind(new(EdenActor.Usurper), boss);
        boss.HealthFloor = 1;
        FruZone.BattleTalk(world, 3, FruConstants.UsurperBattleTalk, boss);
        if (ai != null)
        {
            // Keep both Slaps and the first autos facing away from the rear group.
            // Resume the recorded dash and Mirror Image routes after the last swing.
            WalkTank(0, .94f, PartyRole.MainTank, .5f, -4.25f);
            WalkTank(0, .94f, PartyRole.OffTank, -.5f, -4.25f);
            WalkTank(21.50f, 24.20f, PartyRole.MainTank, .18f, 1.34f);
            WalkTank(24.95f, 25.98f, PartyRole.OffTank, -.25f, 2.01f);
            WalkTank(31.54f, 31.92f, PartyRole.OffTank, -.29f, 1.52f);
            // Close with the original during Mirror Image before the Diamond Dust assignments.
            actors.At(23.5f, () => movement?.Move(role => role switch
            {
                PartyRole.CasterDps => new(2.34f, 0, -.25f),
                PartyRole.MeleeDpsA => new(4.02f, 0, 5.03f),
                _ => new(-1.81f, 0, 2.46f)
            }, role => role is PartyRole.CasterDps or PartyRole.MeleeDpsA or PartyRole.MeleeDpsB,
                arriveBy: world.Events.Elapsed + 4.2f));
            WalkTank(28.0f, 29.06f, PartyRole.MainTank, 4.03f, -.58f);
            WalkTank(31.42f, 31.74f, PartyRole.MainTank, 4.97f, -.01f);
        }
        actors.At(6.26f, () => { if (currentAggro() is { } first) boss.Cast(Slap, first); });
        actors.At(12.90f, () => { if (currentAggro() is { } second) boss.Cast(SecondSlap, second); });
        // The second auto stays on its 3.034s swing interval. In 6MaK/6 the dash
        // releases 0.935s before that swing and Mirror Image starts 0.401s after it.
        actors.At(DustAt, () => BeginBlock(() =>
        {
            dust = new();
            dust.Start(world, ai, boss);
            if (movement == null) return;
            // The original moves to GazePosition at +32.75. Run after the AI stop at +39.90,
            // then correct a late turn before Shining Armor resolves at +40.05.
            void HoldGaze() => movement.HoldDiamondDustFacing(boss.Position, world.Events.Elapsed - blockStart);
            world.Events.Add(39.9f, HoldGaze);
            world.Events.Add(40.01f, HoldGaze);
        }));
        actors.At(74.34f, () => { EndBlock(); HallowedRay(); });
        // 6MaK/6: 40179 begins at +85.870. The Light Rampant bar begins at +123.517,
        // with targetability returning at +160.588 on the same original.
        actors.At(85.87f, () => mirrors = new(world, boss, movement, currentAggro));
        actors.At(LightAt, () => BeginBlock(() => { light = new(); light.Start(world, ai, boss); }));
        actors.At(175.08f, () =>
        {
            EndBlock();
            FruZone.BattleTalk(world, 16, FruConstants.UsurperBattleTalk, boss);
            actors.At(6f, () => FruZone.BattleTalk(world, 17, FruConstants.RyneBattleTalk));
            boss.Cast(new EnemyAction(40224) { OnNativeRelease = _ => boss.SetTargetable(false) });
            movement?.CloseOnCastingBoss(boss);
            if (movement != null) actors.At(5f, () => FruIceSequence.StageFrost(world, world.Events.Elapsed + 5f));
        });
        foreach (float time in new[] { 18.39f, 21.43f, 74.17f, 82.24f, 85.28f, 91.34f, 94.38f,
                    103.42f, 106.45f, 109.48f, 112.51f, 120.56f, 128.64f, 160.58f, 168.63f, 171.66f })
            actors.At(time, () => { if (currentAggro() is { } target) boss.Cast(Auto, target); });
    }

    private void WalkTank(float start, float arrive, PartyRole seat, float x, float z)
    {
        actors.At(start, () =>
        {
            if (world.Party.Get(seat) is not { } tank || !MeleeApproach.Driven(world, tank)) return;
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
        marked = FruTargets.Eligible(FruTargets.For(world), "fru.ray", living, marked);
        world.Teaching.Explain(0, 6f, "神圣射线", "任一存活队员可能成为直线分摊目标。", role => world.Party.Get(role) == marked
            ? "射线点名，和全队集合。" : "站在首领与点名队友之间分摊。");
        marked.AttachLockonVfx(525, "神圣射线，直线分摊");
        var direction = marked.Position - boss.Position;
        if (direction.LengthSquared() < .01f) direction = Vector3.UnitZ;
        var stack = boss.Position + Vector3.Normalize(direction) * 2.5f;
        movement?.Move(_ => stack);
        boss.Cast(40210);
        actors.At(5.45f, () => { boss.Face(marked.Position); boss.Cast(Ray); });
    }

    internal void Tick(float delta)
    {
        // The opening tank walks leave melee free until Diamond Dust takes ownership.
        var phaseTime = world.Events.Elapsed - started;
        if (!disposed && (phaseTime < DustAt || rayReleased && phaseTime < 85.87f || phaseTime >= 175.08f))
            movement?.RecoverMelee(boss);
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
        if (ReferenceEquals(e.Caster, boss) && e.Action.ActionId == Ray.ActionId) rayReleased = true;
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
