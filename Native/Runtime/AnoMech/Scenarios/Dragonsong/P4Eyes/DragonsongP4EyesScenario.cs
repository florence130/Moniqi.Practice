using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P4Eyes.DragonsongP4EyesState;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P4Eyes;

// The eyes on the FFLogs P4 timeline with BossMod's P4Hatebound/P4MirageDive rules (see the state).
// UNVERIFIED: the contact distance that swaps colours (1y here) and pops a grown orb (2y), touches
// before an orb is grown doing nothing, the drakes picking two reds at random, the colour tethers
// drawn to the logged eye positions (BossMod tether ids 52 red, 51 blue; the side each is on is the
// logs' left/right eye), and the eyes' HP check left to the full run. Estinien stands at the centre all
// phase with both eyes tethered to him (178/179, chn_eye_to_est: the blood-red streaks in the clears);
// the eyes enter 2y beside him with 29050 and stand 10y out after it, as in the P6 interlude.
public sealed class DragonsongP4EyesScenario : IScenario
{
    public string Name => "Eyes";
    public IPhase Phase => DragonsongZone.Eyes;
    public bool SupportsSolo => true;
    public IReadOnlyList<IScenarioAi> AiStrats => [new DragonsongP4EyesMoguAi()];

    public void DrawSettings() => settingsWindow.Draw();
    public object SettingsOverrides => settingsWindow.Overrides;
    private readonly DragonsongP4EyesSettingsWindow settingsWindow = new();

    public const float SwapRange = 1f;
    public const float PopRange = 2f;

    private sealed class Orb(SimEnemy actor, bool yellow, float spawnedAt)
    {
        public SimEnemy Actor { get; } = actor;
        public bool Yellow { get; } = yellow;
        public bool Popped { get; set; }
        private float applied;
        private bool ready;

        public void Grow(float now)
        {
            if (Actor.Proxy is not { Exists: true } proxy || proxy is not IActorModelScale model) return;
            var scale = EyeOrbRules.Radius(Yellow, now - spawnedAt);
            if (applied == scale && ready == proxy.IsModelReady && model.ModelScale == scale) return;
            if (!model.TrySetModelScale(scale)) return;
            applied = scale;
            ready = proxy.IsModelReady;
        }
    }

    private SimWorld world = null!;
    private DragonsongP4EyesState state = null!;
    private SimEnemy? leftEye;
    private SimEnemy? rightEye;
    private SimEnemy? estinien;
    private readonly List<SimTether> eyeTethers = [];
    private const uint EstinienBase = 0x333F, EstinienName = 11312;
    // 29050's logged spots; the eyes move out 0.6s into it (as in the P6 interlude).
    internal const float EnterOffset = 2f;
    private const float EnterMoveAfter = 0.6f;
    private readonly DragonsongChoreography.Stage stage = new();
    private readonly DragonsongHelpers helpers = new();
    private readonly List<Orb> orbs = [];
    // The two drakes that dive (retail: Nidhogg#6 and #7, BNpcBase 0x313E), shown as each lands.
    private readonly List<SimEnemy> drakes = [];
    private readonly HashSet<SimCharacter> red = [];
    private readonly Dictionary<SimCharacter, SimTether> colourTethers = [];
    private DragonsongEyeResources? resources;
    internal DragonsongEyeResources? Resources => resources;
    private DragonsongEyeSouls? souls;
    internal DragonsongEyeSouls? Souls => souls;
    private EnemyDamageSourceAuthority? resentment;
    private bool colorsUp;
    private bool yellowReady;
    private bool blueReady;
    private readonly HashSet<SimEnemy> rageReleased = [];

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        resources?.Retire();
        souls?.Retire();
        resentment?.Retire();
        world = worldParam;
        resentment = new(world, () => estinien, ActionId.Resentment);
        souls = new(world);
        resources = new(world, () => leftEye, () => rightEye);
        state = new DragonsongP4EyesState(world.Rng, settingsWindow.Overrides, DragonsongTargets.For(world));
        orbs.Clear(); red.Clear(); drakes.Clear(); eyeTethers.Clear();
        rageReleased.Clear();
        estinien = null;
        colorsUp = yellowReady = blueReady = false;
        if (selectedAi is { } idx && idx < AiStrats.Count)
            ((IScenarioAi<DragonsongP4EyesState>)AiStrats[idx]).Run(state, world);

        world.Events.Add(0f, Spawn);
        var healthGated = DragonsongFight.Of(world)?.Progression?.IsCurrent == true;
        // The eyes' other casts and the allies (Haurchefant, Ysayle, Estinien, Alphinaud) as logged.
        stage.Own(BNpcBaseId.LeftEye, () => leftEye, ActionId.Hatebound, ActionId.MirageDive, ActionId.TeleportEye)
            .Own(BNpcBaseId.RightEye, () => rightEye, ActionId.Hatebound, ActionId.MirageDive, ActionId.SteepInRage, ActionId.TeleportEye)
            .Own(DragonsongEyeSouls.AlphinaudBase, () => souls?.Alphinaud)
            .Own(DragonsongEyeSouls.YsayleBase, () => souls?.Ysayle, 26822)
            .Own(DragonsongEyeSouls.HaurchefantBase, () => souls?.Haurchefant, 26821)
            .Own(EstinienBase, () => estinien, ActionId.Resentment);
        if (healthGated) stage.CastsItself(BNpcBaseId.LeftEye, ActionId.SteepInRage);
        stage.Play(world, DragonsongChoreography.P4, offset: 0f, to: 75f);
        DragonsongFight.Clock(world, 0f);
        DragonsongAutoAttack.Swings(world, () => rightEye, DragonsongAutoAttack.Id.Eye, PartyRole.MainTank, DragonsongAutoAttack.Times.P4Eyes);
        DragonsongAutoAttack.Swings(world, () => leftEye, DragonsongAutoAttack.Id.Eye, PartyRole.OffTank, DragonsongAutoAttack.Times.P4Eyes);
        if (DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true } fight)
        {
            // FFLogs cooldowns.tsv: Sacred Soil at 48.2 covers the last three dives around the blue eye.
            fight.PlanEyeOpening(world, () => rightEye);
            DragonsongFight.Plan(world, 45.4f, PartyRole.RegenHealer, DragonsongFight.Move.Asylum, () => rightEye, patience: 12f);
            // Desperate Measures lasts 20s and covers Steep in Rage after the soil field expires.
            DragonsongFight.Plan(world, 53f, PartyRole.ShieldHealer, DragonsongFight.Move.HealerBig, () => rightEye);
            DragonsongFight.Plan(world, DragonsongFight.EyeDiveSoilAt, PartyRole.ShieldHealer, DragonsongFight.Move.HealerField, () => rightEye);
        }
        world.Events.Add(ColorsAt, () =>
        {
            if (DragonsongFight.Of(world) is not { SourceOwnsActions: true, SourceOwnsP1Support: true }) return;
            // Both eyes continue swinging through the orbs. Apply the targeted shields before the
            // groups split, and keep the short reductions for the blue orb and the following swings.
            foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
            {
                Func<SimEnemy?> eye = role == PartyRole.MainTank ? () => rightEye : () => leftEye;
                DragonsongFight.Plan(world, 1f, role, DragonsongFight.Move.Rampart, eye);
                DragonsongFight.Plan(world, BlueReadyAt - ColorsAt - 4.5f, role, DragonsongFight.Move.Major, eye);
                DragonsongFight.Plan(world, BlueReadyAt - ColorsAt - 1.8f, role, DragonsongFight.Move.Short, eye);
            }
            DragonsongFight.Plan(world, 1.4f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, () => rightEye, PartyRole.MainTank);
            DragonsongFight.Plan(world, DragonsongFight.EyeTankHealDelay, PartyRole.ShieldHealer, DragonsongFight.Move.TankShield, () => leftEye, PartyRole.OffTank);
            DragonsongFight.Plan(world, BlueReadyAt - ColorsAt - 3.2f, PartyRole.MainTank, DragonsongFight.Move.ThrillOfBattle, () => rightEye);
            DragonsongFight.Plan(world, DiveAt[0] - ColorsAt - 2f, PartyRole.OffTank, DragonsongFight.Move.TankParty, () => leftEye);
            DragonsongFight.Plan(world, DiveAt[0] - ColorsAt - 1.5f, PartyRole.RegenHealer, DragonsongFight.Move.HealerBig, () => rightEye);
            DragonsongFight.Plan(world, DiveAt[1] - ColorsAt - 1.8f, PartyRole.OffTank, DragonsongFight.Move.TankCover, () => rightEye, PartyRole.MainTank);
            DragonsongFight.Plan(world, DiveAt[2] - ColorsAt - 1.5f, PartyRole.PhysRangedDps, DragonsongFight.Move.RangedParty, () => rightEye);
            DragonsongFight.Plan(world, DiveAt[3] - ColorsAt - 3f, PartyRole.MainTank, DragonsongFight.Move.Short, () => rightEye);
            DragonsongFight.Plan(world, DiveAt[3] - ColorsAt - 2f, PartyRole.RegenHealer, DragonsongFight.Move.TankShield, () => rightEye, PartyRole.MainTank);
        });
        world.Events.Add(TargetableAt, () => { leftEye?.SetTargetable(true); rightEye?.SetTargetable(true); });
        world.Events.Add(ResentmentAt, () => estinien?.Cast(Actions.Resentment with { SourceAuthority = resentment }));
        world.Events.Add(HateboundAt - 3f, () => { leftEye?.Cast(Actions.Hatebound); rightEye?.Cast(Actions.Hatebound); });
        world.Events.Add(ColorsAt, Colors);
        world.Events.Add(YellowReadyAt, () => yellowReady = true);
        world.Events.Add(BlueReadyAt, () => blueReady = true);
        world.Events.Add(YellowBurstAt, () => Burst(yellow: true));
        world.Events.Add(BlueBurstAt, () => Burst(yellow: false));
        world.Events.Add(MirageDiveAt - 3f, () => { leftEye?.Cast(Actions.MirageDive); rightEye?.Cast(Actions.MirageDive); });
        for (var wave = 0; wave < DiveAt.Length; wave++)
        {
            var w = wave;
            world.Events.Add(DiveAt[w], () => Dive(w));
        }
        world.Events.Add(DiveAt[^1] + 1.5f, () =>
        {
            foreach (var drake in drakes) drake.PlayActionTimeline(ActionTimelineId.WarpStart);
        });
        if (healthGated)
        {
            world.Events.Add(SteepInRageAt - 6f, () =>
            {
                foreach (var eye in new[] { leftEye, rightEye })
                    if (eye is { IsActive: true } && eye.IsAlive()) eye.Cast(WithResourceSnapshot(Actions.SteepInRage));
            });
        }
        else
        {
            world.Events.Add(SteepInRageAt - 6f, () => rightEye?.Cast(WithResourceSnapshot(Actions.SteepInRage)));
            world.Events.Add(SteepInRageAt + 1f, () => { ClearColors(); leftEye?.SetTargetable(false); rightEye?.SetTargetable(false); });
        }
    }

    public static Vector3 BlueEye => new(-EyeOffset, 0, 0);
    public static Vector3 RedEye => new(EyeOffset, 0, 0);

    private void Spawn()
    {
        souls?.Start(stage);
        estinien = world.SpawnEnemy(new EnemySpawnConfig(EstinienBase, NameId: EstinienName, Level: Level, EnemyList: EnemyListMode.Never,
            Visibility: SpawnVisibility.HiddenUntilShown, IsHostile: false, Placement: new Placement(Vector3.Zero, 0f)));
        stage.Reveal(estinien);
        var leftMax = DragonsongFight.Of(world) is not null ? DragonsongNumbers.MaxHealth(BNpcBaseId.LeftEye) : null;
        var rightMax = DragonsongFight.Of(world) is not null ? DragonsongNumbers.MaxHealth(BNpcBaseId.RightEye) : null;
        leftEye = DragonsongPhaseActors.Spawn(world, new EnemySpawnConfig(BNpcBaseId.LeftEye, NameId: BNpcNameId.LeftEye, Level: Level,
            Placement: new Placement(new Vector3(EnterOffset, 0, 0), -MathF.PI / 2), MaxHealth: leftMax, InitialHealth: leftMax));
        rightEye = DragonsongPhaseActors.Spawn(world, new EnemySpawnConfig(BNpcBaseId.RightEye, NameId: BNpcNameId.RightEye, Level: Level,
            Placement: new Placement(new Vector3(-EnterOffset, 0, 0), MathF.PI / 2), MaxHealth: rightMax, InitialHealth: rightMax / 2));
        Enter(world.Events.Elapsed + 1f);
        for (var i = 0; i < 2; i++)
            if (world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.NidhoggDrake, NameId: BNpcNameId.Nidhogg, Level: Level, EnemyList: EnemyListMode.Never,
                    Visibility: SpawnVisibility.HiddenUntilShown, Placement: new Placement(new Vector3(23, 0, 4), 0f))) is { } drake)
                drakes.Add(drake);
        helpers.Spawn(world, 6);
    }

    // A timeline or tether sent before the model exists is lost, so 29050 and the tethers wait for the
    // eyes and Estinien (a second at most).
    private void Enter(float deadline)
    {
        static bool Drawn(SimEnemy? actor) => actor is null || actor.Proxy is { Exists: true, IsModelReady: true };
        if (!(Drawn(leftEye) && Drawn(rightEye) && Drawn(estinien)) && world.Events.Elapsed < deadline)
        {
            world.Events.Add(0.05f, () => Enter(deadline));
            return;
        }
        if (estinien is not null)
        {
            if (leftEye is not null) eyeTethers.Add(world.Tether(leftEye, estinien, TetherId.LeftEyeToEstinien));
            if (rightEye is not null) eyeTethers.Add(world.Tether(rightEye, estinien, TetherId.RightEyeToEstinien));
        }
        leftEye?.Cast(Actions.Shown(ActionId.TeleportEye));
        rightEye?.Cast(Actions.Shown(ActionId.TeleportEye));
        world.Events.Add(EnterMoveAfter, () =>
        {
            leftEye?.SetPosition(new Placement(RedEye, -MathF.PI / 2));
            rightEye?.SetPosition(new Placement(BlueEye, MathF.PI / 2));
        });
    }

    private static PartyRole? RoleOf(SimCharacter m) => m is ISimPartyMember p ? p.Role : null;
    private IEnumerable<SimCharacter> Alive() => world.Party.ActiveMembers().Where(m => m.IsAlive());

    public bool IsRed(SimCharacter member) => red.Contains(member);

    private void Colors()
    {
        foreach (var member in Alive())
        {
            if (RoleOf(member) is { } role && state.InitialRed.Contains(role)) red.Add(member);
            Paint(member);
        }
        colorsUp = true;
        foreach (var x in YellowOrbX)
            SpawnOrb(BNpcBaseId.GildedPrice, BNpcNameId.GildedPrice, new Vector3(x, 0, 0), yellow: true);
        foreach (var (x, z) in BlueOrbs)
            SpawnOrb(BNpcBaseId.AzurePrice, BNpcNameId.AzurePrice, new Vector3(x, 0, z), yellow: false);
    }

    private void SpawnOrb(uint baseId, uint nameId, Vector3 at, bool yellow)
    {
        if (world.SpawnEnemy(new EnemySpawnConfig(baseId, NameId: nameId, Level: Level, EnemyList: EnemyListMode.Never,
                Placement: new Placement(at, 0f))) is { } actor)
            orbs.Add(new Orb(actor, yellow, world.Events.Elapsed));
    }

    private void Paint(SimCharacter member)
    {
        // Held until ClearColors takes them off; the tether runs to the eye of that colour.
        var isRed = red.Contains(member);
        member.RemoveStatus(StatusId.Clawbound);
        member.RemoveStatus(StatusId.Fangbound);
        member.AddStatus(isRed ? StatusId.Clawbound : StatusId.Fangbound);
        if (colourTethers.Remove(member, out var old)) old.Despawn();
        if ((isRed ? leftEye : rightEye) is { } eye)
            colourTethers[member] = world.Tether(member, eye, isRed ? TetherId.Clawbound : TetherId.Fangbound);
    }

    private void ClearColors()
    {
        colorsUp = false;
        foreach (var t in colourTethers.Values) t.Despawn();
        colourTethers.Clear();
        foreach (var member in world.Party.ActiveMembers())
        {
            member.RemoveStatus(StatusId.Clawbound);
            member.RemoveStatus(StatusId.Fangbound);
        }
        red.Clear();
    }

    public void Tick(float delta, float elapsed)
    {
        if (rageReleased.Count != 0 && souls != null &&
            DragonsongFight.Of(world) is { SourceOwnsActions: true, Progression: { IsCurrent: true, Failed: false, Defeated: false } progress } &&
            rageReleased.Any(souls.PartySoulExhausted))
        {
            rageReleased.Clear();
            progress.Fail("P4 仍有龙眼存活，队伍已失去对应的思念状态，无法继续造成伤害。");
        }
        if (!colorsUp) return;
        var alive = Alive().ToList();
        for (var i = 0; i < alive.Count; i++)
            for (var j = i + 1; j < alive.Count; j++)
            {
                var (a, b) = (alive[i], alive[j]);
                if (red.Contains(a) == red.Contains(b) || a.HasStatus(StatusId.BoundAndDetermined) || b.HasStatus(StatusId.BoundAndDetermined)) continue;
                if (Vector3.Distance(DragonsongHelpers.Flat(a.Position), DragonsongHelpers.Flat(b.Position)) > SwapRange) continue;
                if (!red.Remove(a)) red.Add(a);
                if (!red.Remove(b)) red.Add(b);
                foreach (var m in new[] { a, b })
                {
                    Paint(m);
                    m.AddStatus(StatusId.BoundAndDetermined, SwapLockout);
                }
            }

        foreach (var orb in orbs)
        {
            if (orb.Popped || !orb.Actor.IsActive) continue;
            orb.Grow(world.Events.Elapsed);
            if (!(orb.Yellow ? yellowReady : blueReady)) continue;
            var at = DragonsongHelpers.Flat(orb.Actor.Position);
            if (!alive.Any(m => red.Contains(m) && Vector3.Distance(DragonsongHelpers.Flat(m.Position), at) <= PopRange)) continue;
            orb.Popped = true;
            if (orb.Yellow) state.PoppedYellowOrbs.Add(at.X);
            else state.PoppedBlueOrbs.Add((at.X, at.Z));
            orb.Actor.Cast(WithResourceSnapshot(orb.Yellow ? Actions.FlareNova : Actions.FlareStar));
            world.Events.Add(1f, orb.Actor.Despawn);
        }
    }

    private void Burst(bool yellow)
    {
        foreach (var orb in orbs.Where(o => o.Yellow == yellow && !o.Popped))
        {
            orb.Popped = true;
            orb.Actor.Cast(yellow ? Actions.FlareNovaFail : Actions.FlareStarFail);
            world.Events.Add(1f, orb.Actor.Despawn);
        }
    }

    // Two of the reds, in party order, take a drake each.
    private void Dive(int wave)
    {
        var reds = Alive().Where(red.Contains).OrderBy(m => RoleOf(m)).ToList();
        if (reds.Count == 0) return;
        var (a, b) = state.DivePicks[wave];
        var d = 0;
        var picks = new[] { reds[a % reds.Count], reds[b % reds.Count] }.Distinct();
        if (DragonsongTargets.For(world) is { } targets && targets.Has("p4.dive1"))
        {
            var wanted = targets.Roles($"p4.dive{wave + 1}");
            picks = reds.Where(m => RoleOf(m) is { } role && wanted.Contains(role)).Concat(picks).Concat(reds).Distinct().Take(2);
        }
        foreach (var target in picks)
        {
            var caster = d < drakes.Count ? drakes[d++] : helpers.At(DragonsongHelpers.Flat(target.Position));
            if (caster is null) continue;
            var impact = DragonsongHelpers.Flat(target.Position);
            if (RoleOf(target) is { } role) state.Dived[wave].Add((role, impact));
            caster.SetPosition(new Placement(impact, target.Rotation));
            caster.Cast(WithResourceSnapshot(Actions.MirageDiveAoe), target);
            if (drakes.Contains(caster))
            {
                var diveRevision = caster.Casting.Revision;
                var context = world.DamageContext;
                world.Events.Add(3.0f, () =>
                {
                    if (caster.IsActive && caster.Casting.Revision == diveRevision && world.DamageContext == context)
                        caster.SetPosition(new Placement(new Vector3(0, -1000f, 0), 0f));
                });
            }
        }
    }

    public void OnActionResolved(ActionResolved resolved)
    {
        resources?.Resolve(resolved);
        DragonsongFight.Of(world)?.ObservePendingHit(resolved, world.Events.Elapsed);
    }

    public void OnDamageApplied(DamageApplied damage) => DragonsongFight.Of(world)?.RetirePendingHit(damage);
    public void OnActionReleased(ActionReleased released)
    {
        resources?.Release(released);
        if (released.Action.ActionId == ActionId.SteepInRage && released.Sequence != 0 &&
            released.Caster is SimEnemy eye && (eye == leftEye || eye == rightEye) &&
            eye.Casting.ActionExecutionId == released.ExecutionId)
            rageReleased.Add(eye);
    }

    private static EnemyAction WithResourceSnapshot(EnemyAction action) => action with { CaptureActorState = true };

    public void OnRunEnd(SimWorld world)
    {
        resources?.Retire();
        souls?.Retire();
        resentment?.Retire();
        ClearColors();
        helpers.Clear();
        stage.Clear();
        foreach (var drake in drakes) drake.Despawn();
        drakes.Clear();
        orbs.Clear();
        red.Clear();
        colorsUp = false;
        foreach (var t in colourTethers.Values) t.Despawn();
        colourTethers.Clear();
        foreach (var t in eyeTethers) t.Despawn();
        eyeTethers.Clear();
        estinien?.Despawn();
        estinien = null;
    }
}
