using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P1PureOfHeart.DragonsongP1PureOfHeartState;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P1PureOfHeart;

// P1's scripted sacrifice has no rescue or limit-break success condition.
public sealed class DragonsongP1PureOfHeartScenario : DragonsongPureOfHeartScenarioBase
{
    public override string Name => "Pure of Heart";
    public override IPhase Phase => DragonsongZone.PureOfHeart;

    private SimEnemy? zephirin, adelphel, haurchefant, spear;
    private bool pureHeartReleased;
    public override bool CanComplete => pureHeartReleased;
    public override void OnActionReleased(ActionReleased release)
    {
        if (release.Sequence != 0 && release.Action.ActionId == ActionId.PureOfHeart
            && ReferenceEquals(release.Caster, charibert)
            && charibert?.Casting.ActionExecutionId == release.ExecutionId) pureHeartReleased = true;
    }
    private const float SacrificeAt = 22.221f;
    private const float SacrificeRetireAt = 28.08f;
    private static readonly EnemyAction SpearShockwave = new(25315)
    {
        Effects = [new ShockwaveHitEffect()],
        Timing = new() { DamageDelay = .403f },
    };
    protected override float WingAt(int wave) => 19.458f + wave * 5.032f;
    protected override EnemyAction PureOfHeartAction => Actions.PureOfHeart with
    {
        Timing = new() { DamageDelay = .922f },
    };
    protected override EnemyAction BrightwingAction => Actions.Brightwing with
    {
        Timing = new() { DamageDelay = .402f },
        // The status expires ~5.48s after the cone's release; its cast then lasts 2.5s.
        Effects = [EnemyActionEffects.Damage(EnemyActionEffects.VulnerableTo(StatusId.MagicVulnerabilityUp)),
            EnemyActionEffects.ApplyStatus(StatusId.Skyblind, 5.48f),
            EnemyActionEffects.ApplyStatus(StatusId.MagicVulnerabilityUp, 30f)],
    };
    protected override EnemyAction SkyblindAction => Actions.Skyblind with
    {
        Timing = new() { DamageDelay = .702f },
    };
    protected override SpawnVisibility CharibertVisibility => SpawnVisibility.HiddenUntilShown;
    protected override void RevealCharibert()
    {
        charibert?.PlayActionTimeline(7747);
        base.RevealCharibert();
    }

    protected override void Stage()
    {
        DragonsongFight.Clock(world, 0);
        pureHeartReleased = false;
        world.Events.Add(PureOfHeartCastAt + .5f, () => DragonsongFight.Of(world)?.PlanPrisonRecovery(world, charibert));
        // cactbot P1.5 prison at 500, P2 targetable at 541.5; our prison is at +3.6.
        // Keep the final Skyblind and the departure before changing arena/starting P2.
        world.Events.Add(45.1f, () => { });
        world.Events.Add(1.34f, () =>
        {
            zephirin = Spawn(BNpcBaseId.SerZephirin, BNpcNameId.SerZephirin, new(22, 0, 0), -MathF.PI / 2);
            adelphel = Spawn(BNpcBaseId.SerAdelphel, BNpcNameId.SerAdelphel, Charibert + new Vector3(0, 0, 6), MathF.PI);
        });
        world.Events.Add(3.6f, () =>
        {
            // Haurchefant enters near the end of this bar. Keep the bar and its targeted
            // release separate, so the effect is addressed to the real ally when he exists.
            zephirin?.Casting.NativeCast(ActionId.SpearOfTheFury, ActionType.Action, 0, 9.7f, false, rotation: -MathF.PI / 2);
            if (charibert is { } target) adelphel?.Cast(Actions.BrightwingedFlight, target);
        });
        world.Events.Add(4.37f, () =>
        {
            charibert?.AddStatus(2660, 33f);
            charibert?.AddStatus(2664, 33f);
        });
        world.Events.Add(10f, () => DragonsongZone.SayYell(world, haurchefant, BNpcNameId.Haurchefant, 13578));
        world.Events.Add(12.65f, () =>
        {
            haurchefant = Spawn(BNpcBaseId.Haurchefant, BNpcNameId.Haurchefant, Vector3.Zero, MathF.PI / 2, friendly: true);
            haurchefant?.SetTargetable(true);
        });
        world.Events.Add(13.6f, () =>
        {
            DragonsongZone.SayYell(world, zephirin, BNpcNameId.SerZephirin, 13579);
            if (haurchefant is { } hero)
                zephirin?.TryResolveAndReleaseNow(Actions.SpearOfTheFury with { Effects = [] }, hero);
            spear = Spawn(0x2E22, 11320, new(1, 0, 0), -MathF.PI / 2);
        });
        world.Events.Add(14.34f, () =>
        {
            haurchefant?.AddStatusParam(2193, 0x126);
            haurchefant?.AddStatusParam(2978, 0, 60f);
        });
        // Seven P1 pulses (15.402..21.818), not the longer P4.5 sequence.
        for (var i = 0; i < 7; i++)
            world.Events.Add(15.402f + i * 1.069f, () => spear?.Cast(SpearShockwave));
        world.Events.Add(19.02f, () => haurchefant?.AddStatusParam(2056, 0x127));
        world.Events.Add(SacrificeAt, () =>
        {
            haurchefant?.Defeat(SacrificeRetireAt - SacrificeAt - 1.7f);
            haurchefant?.AddStatusParam(2659, 0x8B4);
        });
        world.Events.Add(24.23f, () => haurchefant?.SetTargetable(false));
        world.Events.Add(SacrificeRetireAt, () => spear?.Despawn());
        world.Events.Add(41.6f, () =>
        {
            foreach (var actor in new[] { zephirin, adelphel, charibert })
                actor?.FadeOut();
        });
        world.Events.Add(41.8f, () => DragonsongZone.Narrate(world, BattleTalkLine.P2Narration));
        world.Events.Add(42.1f, () =>
        {
            if (!Plugin.Config.SuppressBgm) world.FadeOutBgm(2.5f);
        });
    }

    private SimEnemy? Spawn(uint oid, uint name, Vector3 at, float facing, bool friendly = false)
        => world.SpawnEnemy(new EnemySpawnConfig(oid, NameId: name, Level: Level, Targetable: false,
            EnemyList: EnemyListMode.Never, IsHostile: !friendly, Engaged: false, Placement: new(at, facing)));

    private sealed class ShockwaveHitEffect : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            foreach (var member in hits) ctx.MarkHit(member);
            foreach (var npc in ctx.NpcHits)
                if (npc.BNpcBaseId == BNpcBaseId.Haurchefant) ctx.MarkHit(npc);
        }
    }

    public override void OnRunEnd(SimWorld worldParam)
    {
        foreach (var actor in new[] { zephirin, adelphel, haurchefant, spear }) actor?.Despawn();
        zephirin = adelphel = haurchefant = spear = null;
        base.OnRunEnd(worldParam);
    }
}
