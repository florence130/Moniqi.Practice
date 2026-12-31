using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using System.Numerics;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P3Apocalypse;
using AnoMech.Scenarios.Fru.P3UltimateRelativity;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed class FruOracleSequence : IWorldEventListener, IDisposable
{
    private const float ApocalypseAt = 87.86f;
    internal static float DanceKnockbackAt => ApocalypseAt + FruP3ApocalypseScenario.DanceKnockbackAt;

    private static readonly EnemyAction Judgment = new(40265) { CaptureActorState = true, Effects = [new ReduceToOne()], Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + 1f } };
    private static readonly EnemyAction Auto = new(40264) { Effects = [Damage()], Timing = new() { DamageDelay = .8f } };
    private static readonly EnemyAction BlackHalo = new(40290)
    {
        CaptureActorState = true, Effects = [FruSharedDamage.Solo], Timing = new() { DamageDelay = .804f }
    };
    private static readonly EnemyAction Memories = new(40335) { Effects = [Damage()], Timing = new() { DamageDelay = .16f } };
    private static readonly EnemyAction Enrage = new(40336) { PiercesTankProtection = true, Effects = [Damage(Severity.Lethal)] };
    private static readonly Vector3[] OpeningParty = [
        new(.05f, 0, 7.35f), new(.69f, 0, 7.65f), new(.66f, 0, 5.15f), new(.33f, 0, 12.14f),
        new(.21f, 0, 7.74f), new(-.89f, 0, 8.69f), new(-.89f, 0, 7.29f), new(.05f, 0, 6.74f) ];
    private readonly SimWorld world;
    private readonly SimEnemy oracle;
    private readonly FruPositioning? openingMovement;
    private readonly float openingStarted;
    internal FruDamageReceipts Receipts { get; }
    private readonly FruEncounterRules rules;
    private readonly Func<SimCharacter?> currentAggro;
    private readonly FruMechanicActors actors;
    private readonly int? ai;
    private EventScheduler.Scope? block;
    private FruP3UltimateRelativityScenario? relativity;
    private FruP3ApocalypseScenario? apocalypse;
    private SimEnemy? memoriesCaster;
    private Guid? memorysEndExecution;
    private bool memoriesReleased, originalWindowClosed;
    internal float JointEntryAt { get; private set; }
    private SimEnemy? enteringUsurper;

    internal SimEnemy? TakeUsurper()
    {
        if (enteringUsurper is not { IsActive: true, PacketSpawnFailed: false } actor) return null;
        actors.Release(actor);
        enteringUsurper = null;
        return actor;
    }
    internal float? DepartureZ { get; private set; }
    private bool disposed;

    internal FruOracleSequence(SimWorld world, SimEnemy oracle, FruEncounterRules rules, Func<SimCharacter?> currentAggro, int? ai)
    {
        if (rules.Phase != EdenPhase.Oracle) throw new InvalidOperationException("Oracle of Darkness has not entered combat.");
        this.world = world;
        this.oracle = oracle;
        this.rules = rules;
        this.currentAggro = currentAggro;
        this.ai = ai;
        Receipts = new(world, rules);
        Receipts.Bind(new(EdenActor.Oracle), oracle);
        oracle.HealthFloor = 1;
        actors = new(world);
        oracle.SetPosition(new Vector3(0, 0, 10));
        openingStarted = world.Events.Elapsed;
        if (ai != null)
        {
            openingMovement = new FruPositioning(world);
            openingMovement.Move(role => OpeningParty[(int)role], arriveBy: openingStarted + 4f);
        }
        actors.At(.09f, () => oracle.Cast(Judgment));
        actors.At(7.24f, () => oracle.Cast(ActionId.OracleReposition));
        actors.At(7.82f, () => oracle.SetPosition(Vector3.Zero));
        actors.At(7.36f, StartRelativity);
        actors.At(69.45f, () => oracle.VoiceLine(VoiceLineId.ShockwavePulsar));
        actors.At(69.55f, () => { EndBlock(); oracle.Cast(FruActions.ShockwavePulsar); });
        if (ai != null) actors.At(72f, () =>
        {
            // Black Halo faces the original tank. Keep both tanks on its north side.
            // The remaining six retail positions were south of the original Oracle.
            new FruPositioning(world).Move(role => role switch
            {
                PartyRole.MainTank => new Vector3(-.25f, 0, -8),
                PartyRole.OffTank => new Vector3(-.27f, 0, -9.39f),
                PartyRole.RegenHealer => new Vector3(-3.91f, 0, 3.85f),
                PartyRole.ShieldHealer => new Vector3(4.66f, 0, 5.58f),
                PartyRole.MeleeDpsA => new Vector3(1.24f, 0, 5.39f),
                PartyRole.MeleeDpsB => new Vector3(8.42f, 0, 3.14f),
                PartyRole.PhysRangedDps => new Vector3(6.77f, 0, 4.57f),
                _ => new Vector3(7.87f, 0, 6.57f)
            }, arriveBy: world.Events.Elapsed + 8f);
        });
        actors.At(77.67f, CastBlackHalo);
        actors.At(ApocalypseAt, StartApocalypse);
        actors.At(147.72f, () =>
        {
            EndBlock();
            oracle.Cast(new EnemyAction(40300) { OnNativeRelease = release =>
            {
                memorysEndExecution = release.ExecutionId;
                // Close a failed pull before the party driver runs in this frame. The queued
                // release selects the follow-up from the attributed HP receipts in packet order.
                if (!FruEncounterRules.PassesMemorysEnd(oracle.Health)) oracle.SetTargetable(false);
            } });
            if (ai != null) new FruPositioning(world).CloseOnCastingBoss(oracle);
        });
        foreach (float time in new[] { 69.45f, 77.47f, 85.55f, 88.57f, 93.62f, 101.69f, 108.72f, 137.96f, 146.03f })
            actors.At(time, () => { if (currentAggro() is { } tank) oracle.Cast(Auto, tank); });
    }

    // In 6MaK1w4hXbt3cZvQ/6 the bar starts on the Dark Knight, who dies mid-cast.
    // The same Oracle releases on the Paladin. Both the area and its packet use that target.
    private void CastBlackHalo()
    {
        if (ActionActorSnapshot.Capture(oracle) is not { } caster || oracle.ActionsLocked ||
            currentAggro() is not { } tank || ActionActorSnapshot.Capture(tank) is not { } original) return;
        var context = world.DamageContext;
        const float releaseAfter = 5.122f;
        tank.AttachLockonVfx(259, "黑色光环死刑");
        // The handler owns cancellation of the original bar. The release below selects its target.
        oracle.Cast(new EnemyAction(BlackHalo.ActionId)
        {
            Cast = new() { CastSecondsOverride = releaseAfter - CastSpec.ActionEffectOffset }, CanRelease = () => false
        }, tank);
        long revision = oracle.Casting.Revision;
        actors.At(releaseAfter, () =>
        {
            if (context != world.DamageContext || rules.Phase != EdenPhase.Oracle || !caster.IsCurrent ||
                oracle.Casting.Revision != revision || oracle.Casting.ActionId != BlackHalo.ActionId) return;
            var recipient = original.IsCurrent ? original.Actor : currentAggro();
            if (recipient != null && recipient.IsAlive() && world.Party.AllMembers().Contains(recipient))
                oracle.TryResolveAndReleaseNow(BlackHalo, recipient);
        });
    }

    private void StartRelativity()
    {
        block = world.Events.CreateScope();
        relativity = new();
        block.Run(() => relativity.Start(world, ai, oracle));
    }

    private void StartApocalypse()
    {
        block = world.Events.CreateScope();
        apocalypse = new();
        block.Run(() => apocalypse.Start(world, ai, oracle));
    }

    public void OnDamageApplied(DamageApplied hit) { if (!disposed) Receipts.Accept(hit); }

    public void OnActionReleased(ActionReleased released)
    {
        if (disposed || released.Sequence == 0 || rules.Phase != EdenPhase.Oracle) return;
        if (ReferenceEquals(released.Caster, oracle) && released.Action.ActionId == 40300 &&
            released.ExecutionId == memorysEndExecution && memoriesCaster == null)
        {
            var outcome = rules.SnapshotMemorysEnd() == 40335 ? Memories : Enrage;
            if (outcome == Memories)
            {
                JointEntryAt = released.WorldTime + 8.969f;
                actors.At(released.WorldTime + 3.574f - world.Events.Elapsed, () =>
                {
                    DepartureZ = oracle.Position.Z;
                    oracle.SetTargetable(false);
                    originalWindowClosed = true;
                    oracle.SetTarget(null);
                    oracle.Follow(null);
                    oracle.PlayActionTimeline(TimelineId.OracleHide);
                    var arrival = enteringUsurper = actors.Entrance(FruJointSequence.OpeningConfig(world, false, DepartureZ));
                    // m0640/show/004 has its final reveal at frames 111–118. The first line
                    // and the white flare precede the hitbox by about four seconds in both POVs.
                    actors.At(JointEntryAt - 4f - world.Events.Elapsed, () =>
                    {
                        FruZone.BattleTalk(world, 28, BNpcNameId.Usurper, arrival);
                        actors.PlayTracks(.8f, (arrival, TimelineId.UsurperShow));
                    });
                });
            }
            else if (oracle.Targetable) oracle.SetTargetable(false);
            memoriesCaster = actors.Helper(oracle.Placement(), BNpcNameId.Oracle);
            // The clear applies Reprisal and Feint to the Oracle before helper 40335 hits.
            if (outcome == Memories && world.Numbers is FruEncounterNumbers numbers) numbers.BindRaidwideOwner(memoriesCaster, oracle);
            actors.At(.1f, () => memoriesCaster.Cast(outcome));
        }
        else if (ReferenceEquals(released.Caster, memoriesCaster))
        {
            if (released.Action.ActionId == Memories.ActionId)
            {
                memoriesReleased = true;
                if (ai != null) actors.At(.35f, () => new FruPositioning(world).Move(_ => Vector3.Zero, arriveBy: JointEntryAt - 5.2f));
            }
            else rules.ConfirmMemorysEnd(released.Action.ActionId);
        }
    }

    internal static bool CanRecoverOpeningMelee(float elapsed) => elapsed is >= 4f and < 7.24f;

    // Dispatch drains HP receipts for hits that landed before the close in this same frame.
    internal void AfterDamageDispatch()
    {
        // The scripted approach owns the first four seconds. Stop before the Oracle relocates.
        if (!disposed && rules.Phase == EdenPhase.Oracle && CanRecoverOpeningMelee(world.Events.Elapsed - openingStarted))
            openingMovement?.RecoverMelee(oracle);
        if (!memoriesReleased || !originalWindowClosed) return;
        memoriesReleased = false;
        rules.ConfirmMemorysEnd(Memories.ActionId);
    }

    private void EndBlock()
    {
        block?.Dispose();
        block = null;
        relativity?.EndEncounterBlock();
        relativity = null;
        apocalypse?.EndEncounterBlock();
        apocalypse = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        EndBlock();
        oracle.CancelCast(CastCancelReason.Cancelled);
        actors.Dispose();
    }
}
