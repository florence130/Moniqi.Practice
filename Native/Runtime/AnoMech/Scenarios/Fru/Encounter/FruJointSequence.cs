using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using ActionType = FFXIVClientStructs.FFXIV.Client.Game.ActionType;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P4CrystallizeTime;
using AnoMech.Scenarios.Fru.P4DarklitDragonsong;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed class FruJointSequence : IWorldEventListener, IDisposable
{
    private readonly SimWorld world;
    private readonly FruEncounterRules rules;
    private readonly FruMechanicActors actors;
    private readonly SimEnemy usurper, oracle, fragment, helper;
    private readonly FruFragmentHits fragmentHits;
    private readonly int? ai;
    private SimCharacter? usurperTank, oracleTank;
    private static readonly EnemyAction UsurperSwing = new(40177) { Effects = [Damage()], Timing = new() { DamageDelay = .81f } };
    private static readonly EnemyAction WyrmSwing = new(40178) { Effects = [Damage()], Timing = new() { DamageDelay = .65f } };
    private EventScheduler.Scope? block;
    private FruP4DarklitDragonsongScenario? darklit;
    private FruP4CrystallizeTimeScenario? crystallize;
    private const float DarklitAt = 12.93f;
    private readonly float oracleTargetableAt;
    private float blockStart;
    private bool canDragUsurper, finalAfah;
    private readonly FruPositioning? movement;
    private bool concluded, exitScheduled, afahPending, recoverAfterAfah;
    private EnemyAction? pendingAfahHit, exitHelperAction;
    private float lastAfahRelease = float.NegativeInfinity;
    private readonly DamageEventContext context;
    private ActionActorSnapshot? originalUsurper;
    internal FruDamageReceipts Receipts { get; }
    internal bool NeedsEnrageBurst { get; private set; }
    internal float? TimeUntilSecondOriginal => !concluded && !oracle.Targetable && world.Events.Elapsed < oracleTargetableAt
        ? oracleTargetableAt - world.Events.Elapsed : null;
    internal double? TimeUntilOriginalsReturn => crystallize != null && !concluded && !usurper.Targetable && !oracle.Targetable &&
        world.Events.Elapsed < blockStart + FruP4CrystallizeTimeScenario.OriginalsReturnAt
        ? blockStart + FruP4CrystallizeTimeScenario.OriginalsReturnAt - world.Events.Elapsed : null;

    internal static EnemySpawnConfig OpeningConfig(SimWorld world, bool engaged)
    {
        float openingZ = world.Stream("eden.joint.materialization").NextBool() ? 10f : -10f;
        return new((uint)EdenActor.JointUsurper, NameId: BNpcNameId.Usurper, Level: 100, Targetable: true, Engaged: engaged,
            LayoutId: LayoutId.UsurperP4, InitialModeAttributeFlags: 0xFC, Placement: new(new(0, 0, openingZ), openingZ < 0 ? 0 : MathF.PI), MaxHealth: FruEncounterRules.Maximum(EdenActor.JointUsurper));
    }

    internal FruJointSequence(SimWorld world, FruEncounterRules rules, int? ai, SimEnemy? opening = null)
    {
        this.world = world;
        context = world.DamageContext;
        this.rules = rules;
        this.ai = ai;
        usurperTank = world.Party.Get(PartyRole.MainTank);
        oracleTank = world.Party.Get(PartyRole.OffTank);
        actors = new(world);
        Receipts = new(world, rules);
        usurper = opening ?? actors.Spawn(OpeningConfig(world, true));
        if (opening != null) actors.Adopt(opening);
        float openingZ = usurper.SpawnConfig.Placement.Position.Z;
        oracle = actors.Spawn(new((uint)EdenActor.JointOracle, NameId: BNpcNameId.Oracle, Level: 100,
            LayoutId: LayoutId.OracleP4, Appearance: Appearance.Oracle, Visibility: SpawnVisibility.HiddenUntilShown,
            Placement: new(new(3.54f, 0, 0), MathF.PI / 4), MaxHealth: FruEncounterRules.Maximum(EdenActor.JointOracle)));
        fragment = actors.Spawn(new((uint)EdenActor.Fragment, NameId: BNpcNameId.FragmentOfFate, Level: 100,
            IsHostile: false, Targetable: true, EnemyList: EnemyListMode.Never, LayoutId: LayoutId.FragmentOfFate,
            DisplayFlags: 0x40003, Statuses: [new(StatusId.Incurable)], Placement: new(new(0, 0, -16), 0), MaxHealth: FruEncounterRules.Maximum(EdenActor.Fragment)));
        Receipts.Bind(new(EdenActor.JointUsurper), usurper);
        Receipts.Bind(new(EdenActor.JointOracle), oracle);
        Receipts.Bind(new(EdenActor.Fragment), fragment);
        usurper.WhenSpawned(() => originalUsurper = ActionActorSnapshot.Capture(usurper));
        // The defeated original still owns 40231 after the other boss dies. Stage teardown owns its despawn.
        usurper.RetainDefeatedBodyUntilDespawn = true;
        fragmentHits = new(world, fragment, actors, Receipts);
        helper = actors.Helper(new(Vector3.Zero, MathF.PI), BNpcNameId.Usurper);
        if (ai != null)
        {
            var positioning = new FruPositioning(world);
            movement = positioning;
            // 6MaK/6: six west and two melee east at the +19.378 ground snapshots.
            actors.At(0f, () => positioning.Move(role => new(role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB ? 7.5f : -7.4f,
                0, openingZ * .7f), arriveBy: world.Events.Elapsed + 19.3f));
            // MT crosses center after the puddles. At +24.377 the northern pull has MT at (98.90,104.93).
            actors.At(23.35f, () => positioning.Move(_ => new(-1.1f, 0, -openingZ * .493f), role => role == PartyRole.MainTank));
        }
        FruZone.BattleTalk(world, 28, BNpcNameId.Usurper, usurper);
        actors.At(5.22f, () => { FruZone.BattleTalk(world, 29, BNpcNameId.Usurper, usurper); usurper.Cast(40246); });
        actors.At(8.2f, () => canDragUsurper = true);
        oracleTargetableAt = world.Events.Elapsed + DarklitAt + FruP4DarklitDragonsongScenario.OracleTargetableAt;
        actors.At(DarklitAt, StartDarklit);
        actors.At(27.55f, () => { canDragUsurper = false; usurper.Follow(); });
        actors.At(28.24f, () => { if (usurper.IsAlive()) usurper.SetPosition(Vector3.Zero); });
        foreach (float swing in new[] { 22.319f, 25.365f, 28.389f, 63.327f }) actors.At(swing, AutoAttacks);
        actors.At(74f, () => MornAfah(false));
        actors.At(84.23f, () =>
        {
            if (concluded) return;
            if (usurper.IsAlive()) usurper.Cast(ActionId.Unnamed, animationLock: 1.1f);
            if (oracle.IsAlive()) oracle.Cast(ActionId.OracleReposition, animationLock: 1.1f);
        });
        actors.At(84.55f, StartCrystallize);
        // 6MaK/6 +85.037: the same two bodies move before the two Crystallize Time bars.
        actors.At(85.04f, () =>
        {
            if (concluded) return;
            if (usurper.IsAlive()) usurper.SetPosition(new Placement(new(0, 0, 5), 0));
            if (oracle.IsAlive()) oracle.SetPosition(new Placement(Vector3.Zero, MathF.PI));
        });
        long healthAtLastAfah = 0;
        float lastAfahTime = 0;
        actors.At(156.45f, () =>
        {
            healthAtLastAfah = (long)usurper.Health + oracle.Health;
            lastAfahTime = world.Events.Elapsed;
            MornAfah(true);
        });
        actors.At(165.68f, () =>
        {
            // Only carry Shroud into P5 if the party is on track to finish both
            // originals within the first three 1.5s Enshroud weaponskills.
            long remaining = (long)usurper.Health + oracle.Health;
            float rate = (healthAtLastAfah - remaining) / (world.Events.Elapsed - lastAfahTime);
            NeedsEnrageBurst = remaining > 4.5f * rate;
            usurper.Cast(new EnemyAction(40245) { Effects = [Damage(Severity.Lethal)] });
            oracle.Cast(new EnemyAction(40305) { Effects = [Damage(Severity.Lethal)] });
        });
    }

    internal void Provoke(SimEnemy boss, SimCharacter source)
    {
        if (boss == usurper)
        {
            if (canDragUsurper && usurperTank != source) usurper.Follow();
            usurperTank = source;
        }
        else if (boss == oracle) oracleTank = source;
        else return;
        boss.SetTarget(source, follow: false);
    }

    private SimCharacter? Tank(PartyRole seat)
    {
        var holder = seat == PartyRole.MainTank ? usurperTank : oracleTank;
        if (holder != null && holder.IsAlive()) return holder;
        if (world.Party.Get(seat) is { } original && original.IsAlive()) return original;
        return world.Party.ActiveMembers().FirstOrDefault();
    }

    private void AutoAttacks()
    {
        if (concluded) return;
        if (Tank(PartyRole.MainTank) is { } primary) usurper.Cast(UsurperSwing, primary);
        if (darklit?.GreatWyrm is { } wyrm && Tank(PartyRole.OffTank) is { } secondary)
        {
            wyrm.SetPosition(usurper.Placement());
            wyrm.Cast(WyrmSwing, secondary);
        }
    }

    private void StartDarklit()
    {
        if (concluded) return;
        blockStart = world.Events.Elapsed;
        block = world.Events.CreateScope();
        darklit = new();
        block.Run(() => darklit.Start(world, ai, usurper, oracle, fragment, Tank));
    }

    private void StartCrystallize()
    {
        if (concluded) return;
        EndBlock();
        blockStart = world.Events.Elapsed;
        block = world.Events.CreateScope();
        crystallize = new();
        block.Run(() => crystallize.Start(world, ai, usurper, oracle, fragment, Tank));
    }

    // The visual bars release before the helper samples both HP bars and the four-yalm stack.
    // Read the actual HP writes here, including party damage whose event is still queued this frame.
    internal sealed class MornAfahHit(SimEnemy usurper, SimEnemy oracle) : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            if (!FruEncounterRules.MornAfahOverLimit(usurper.Health, oracle.Health))
            {
                // The helper delivers the packet. On the first recorded stack the Usurper's
                // Reprisal applied (0.90), while the Oracle's additional Feint and Addle did not.
                FruSharedDamage.Eight.Apply(ctx, hits, usurper);
                return;
            }
            foreach (var member in hits)
            {
                const uint punishment = 9_999_999;
                ctx.ShowDamage(member, punishment, DamageKind.Unique);
                if (ctx.World != null && ctx.Numbers?.ConfirmsIncomingDamage == true && !member.PracticeProtected)
                    ctx.TakeConfirmedHealth(ctx.World, member, punishment, DamageKind.Unique);
                else ctx.TakeHealth(member, punishment, DamageKind.Unique, requireOriginalRelease: true);
            }
        }
    }

    internal static EnemyAction MornAfahAction(SimEnemy usurper, SimEnemy oracle) => new(40250)
    {
        CaptureActorState = true, Effects = [new MornAfahHit(usurper, oracle)], Timing = new() { DamageDelay = .63f }
    };

    private void MornAfah(bool final)
    {
        if (concluded || afahPending || Tank(PartyRole.MainTank) is not { } target ||
            ActionActorSnapshot.Capture(usurper) is not { } ice || ActionActorSnapshot.Capture(oracle) is not { } dark) return;
        world.Teaching.Explain(0, 6.5f, "无尽顿悟 · 八人分摊", "当前主坦承受分摊，全队集合。", role => world.Party.Get(role) == target ? "带分摊，回场中。" : "回场中与主坦分摊。", _ => Vector3.Zero);
        finalAfah = final;
        afahPending = true;
        int outstanding = 2;
        void ReleasedBar()
        {
            if (--outstanding != 0) return;
            // In the three sampled kills 40250 followed both original bar releases by about 0.88s.
            actors.At(.88f, () =>
            {
                if (world.DamageContext != context || rules.Phase != EdenPhase.Both) return;
                var recipient = target.IsAlive() ? target : Tank(PartyRole.MainTank);
                if (recipient == null) return;
                pendingAfahHit = MornAfahAction(usurper, oracle);
                helper.Cast(pendingAfahHit, recipient);
            });
        }
        CastAfahVisual(ice, 40249, ReleasedBar);
        CastAfahVisual(dark, 40304, ReleasedBar);
        // The four-person stacks travel only a few yalms. A caster can finish a legal cast
        // before regrouping if the remaining travel still fits the two original bars.
        if (ai != null) new FruPositioning(world).Move(_ => Vector3.Zero,
            arriveBy: world.Events.Elapsed + Math.Min(usurper.Casting.Total, oracle.Casting.Total));
    }

    private void CastAfahVisual(ActionActorSnapshot original, uint id, Action onRelease)
    {
        var boss = (SimEnemy)original.Actor;
        bool released = false;
        void Confirm()
        {
            if (released || world.DamageContext != context || rules.Phase != EdenPhase.Both) return;
            released = true;
            onRelease();
        }
        boss.Cast(new EnemyAction(id) { OnNativeRelease = e =>
        {
            if (e.Sequence != 0 && ReferenceEquals(e.Caster, boss) && original.IsCurrent) Confirm();
        } }, boss);
        long revision = boss.Casting.Revision;
        // A lethal hit interrupts a live bar once. Both original bodies finished bars already
        // in progress in myfVqxtHD17QAbBz/8. The death must account for exactly one interruption of this bar.
        actors.At(6.01f, () =>
        {
            if (!released && boss.Casting.ActionId == id && boss.Casting.Revision == revision + 1 &&
                ReleaseFromDefeatedBody(original, id) != 0) Confirm();
        });
    }

    private bool IsOriginalBody(ActionActorSnapshot? original)
    {
        if (original == null) return false;
        var actor = original.Actor;
        return context == world.DamageContext && actor.IsActive && actor.Dead && actor.Health == 0 &&
            actor.LifeRevision == original.LifeRevision + 1 && world.Children.Contains(actor) &&
            ReferenceEquals(actor.Proxy, original.Proxy) && original.Proxy.Exists && actor.EntityId == original.EntityId &&
            actor.GameObjectId.Id == original.GameObjectId;
    }

    private uint ReleaseFromDefeatedBody(ActionActorSnapshot original, uint id)
    {
        if (!IsOriginalBody(original)) return 0;
        var actor = original.Actor;
        return actor.Casting.NativeActionEffect(id, .6f, (ushort)id, 0, ActionType.Action, 0,
            rotation: actor.Rotation, position: actor.Position, animationTargetId: actor.GameObjectId, targets: [new ActionEffectTarget(actor.GameObjectId)]);
    }

    internal void Tick(float delta)
    {
        if (recoverAfterAfah && !concluded && !afahPending) movement?.RecoverMelee(usurper, oracle);
        if (canDragUsurper && !concluded && usurper.IsAlive() && Tank(PartyRole.MainTank) is { } aggro &&
            usurper.MoveDestination == null && Vector3.Distance(usurper.Position, aggro.Position) > usurper.HitboxRadius + aggro.HitboxRadius + 3f)
            usurper.Follow(aggro);
        float elapsed = world.Events.Elapsed - blockStart;
        block?.Run(() => { darklit?.Tick(delta, elapsed); crystallize?.Tick(delta, elapsed); });
    }

    public void OnActionResolved(ActionResolved e)
    {
        if (e.Caster is SimEnemy caster) fragmentHits.Snapshot(e, caster == usurper || caster == oracle ||
            darklit?.OwnsCaster(caster) == true || crystallize?.OwnsCaster(caster) == true);
        block?.Run(() => darklit?.OnActionResolved(e));
    }

    public void OnStatusAdded(StatusAdded e) => block?.Run(() => darklit?.OnStatusAdded(e));
    public void OnStatusLost(StatusLost e) => block?.Run(() => crystallize?.OnStatusLost(e));
    public void OnTetherEnded(TetherEnded e) => block?.Run(() => darklit?.OnTetherEnded(e));

    public void OnActionReleased(ActionReleased e)
    {
        if (e.Sequence == 0 || rules.Phase != EdenPhase.Both || world.DamageContext != context) return;
        fragmentHits.Release(e);
        uint action = e.Action.ActionId;
        if (e.Caster == helper && ReferenceEquals(e.Action, pendingAfahHit))
        {
            pendingAfahHit = null;
            afahPending = false;
            lastAfahRelease = e.WorldTime;
            if (finalAfah && !concluded) recoverAfterAfah = true;
            if (concluded) ScheduleExit();
        }
        if (e.Caster == helper && ReferenceEquals(e.Action, exitHelperAction) && IsOriginalBody(originalUsurper))
            rules.Resolve(40232);
        if ((e.Caster == helper && action == 40263) ||
            (e.Caster == usurper && action == 40245) || (e.Caster == oracle && action == 40305)) rules.Resolve(action);
    }

    public void OnDamageApplied(DamageApplied e)
    {
        if (!Receipts.Accept(e) || !rules.BothDefeated || concluded) return;
        concluded = true;
        EndBlock();
        if (rules.Health(new(EdenActor.Fragment)) == 0 || rules.DarkCrystalsDestroyed != 0)
        {
            FruZone.BattleTalk(world, 30, BNpcNameId.Usurper, usurper);
            actors.At(20f, () =>
            {
                var guardian = actors.Spawn(new(BNpcBaseId.GuardianOfEden, NameId: BNpcNameId.GuardianOfEden,
                    Level: 100, Engaged: false, EnemyList: EnemyListMode.Never, Placement: new(Vector3.Zero, 0)));
                FruZone.BattleTalk(world, 31, BNpcNameId.GuardianOfEden, guardian);
                actors.At(6f, () => FruZone.BattleTalk(world, 32, BNpcNameId.GuardianOfEden, guardian));
            });
            actors.At(35.6f, () => helper.Cast(new EnemyAction(40263) { Effects = [Damage(Severity.Lethal)], Timing = new() { DamageDelay = .54f } }));
            return;
        }
        if (!afahPending) ScheduleExit();
    }

    internal const float FusionStunDuration = 67.24f;

    private void ScheduleExit()
    {
        if (exitScheduled || !rules.BothDefeated || rules.DarkCrystalsDestroyed != 0 || rules.Health(new(EdenActor.Fragment)) == 0) return;
        exitScheduled = true;
        // A late kill waits for the defeat animation. An Afah already in flight must finish first.
        float delay = MathF.Max(7.71f, lastAfahRelease + 10.94f - world.Events.Elapsed);
        actors.At(delay, () =>
        {
            if (originalUsurper == null || ReleaseFromDefeatedBody(originalUsurper, 40231) == 0)
            {
                world.Fail("Eden transition stopped: the defeated Usurper could not release 40231.", freeze: true);
                return;
            }
            rules.Resolve(40231);
            actors.At(.89f, () =>
            {
                if (!IsOriginalBody(originalUsurper) || !rules.BothDefeated) return;
                exitHelperAction = new EnemyAction(40232) { Effects = [ApplyStatus(2408, FusionStunDuration)] };
                helper.Cast(exitHelperAction);
            });
        });
    }

    private SimEnemy? arrivingPandora;
    internal SimEnemy? TakePandora()
    {
        if (arrivingPandora is not { } actor) return null;
        actors.Release(actor);
        arrivingPandora = null;
        return actor;
    }

    // The cut-in is anchored to the second fusion line. Camera shots still require their authored track.
    internal void StageFusion()
    {
        actors.At(.5f, () => FruZone.BattleTalk(world, 54, BNpcNameId.Usurper, usurper));
        actors.At(6f, () => FruZone.BattleTalk(world, 55, BNpcNameId.Usurper, usurper));
        actors.At(12f, () =>
        {
            world.Map.AddEffect(MapEffect.FragmentFusionFade, MapEffect.FragmentOfFate);
            fragment.FadeOut();
            usurper.FadeOut();
        });
        // Ryne and Gaia speak from within the fusion, even when Pandora is the only visible body.
        actors.At(23f, () => FruZone.BattleTalk(world, 57, GaiaBattleTalk));
        actors.At(29f, () =>
        {
            world.Map.AddEffect(MapEffect.PandoraMonitorReveal, MapEffect.PandoraArena);
            var pandora = actors.Spawn(new(BNpcBaseId.Pandora, NameId: BNpcNameId.Pandora, Level: 100,
                LayoutId: LayoutId.PandoraP5, MaxHealth: FruEncounterRules.Maximum(EdenActor.Pandora),
                Placement: new(Vector3.Zero, 0), Engaged: false));
            pandora.HealthFloor = uint.MaxValue;
            arrivingPandora = pandora;
            pandora.WhenSpawned(() => pandora.PlayActionTimeline(ActionTimelineId.WarpEnd));
            actors.At(23f, () => FruZone.BattleTalk(world, 61, BNpcNameId.Pandora, pandora));
            actors.At(30f, () =>
            {
                FruZone.PlayMusic(world, BgmId.Pandora);
                FruZone.BattleTalk(world, 33, BNpcNameId.Pandora, pandora);
            });
        });
        actors.At(36f, () => FruZone.BattleTalk(world, 58, RyneBattleTalk));
        actors.At(40f, () => FruZone.BattleTalk(world, 59, GaiaBattleTalk));
        actors.At(45f, () => FruZone.BattleTalk(world, 60, RyneBattleTalk));
    }

    private void EndBlock()
    {
        block?.Dispose();
        block = null;
        darklit?.EndEncounterBlock();
        crystallize?.EndEncounterBlock();
        darklit = null;
        crystallize = null;
    }

    public void Dispose() { EndBlock(); actors.Dispose(); }
}
