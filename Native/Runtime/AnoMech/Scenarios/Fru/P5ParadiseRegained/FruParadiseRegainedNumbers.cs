using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru.P5ParadiseRegained;

// Active only while the encounter's original Pandora and this set of wing/line helpers are in play.
internal sealed class FruParadiseRegainedNumbers : IDutyNumbers
{
    internal IDutyNumbers Encounter { get; }
    private readonly SimWorld world;
    private readonly ActionActorSnapshot pandora;
    private readonly ActionActorSnapshot? buster;
    private readonly Dictionary<SimCharacter, ActionActorSnapshot> helpers = [];

    internal FruParadiseRegainedNumbers(IDutyNumbers encounter, SimWorld world, ActionActorSnapshot pandora,
        SimEnemy? busterHelper, IEnumerable<SimEnemy> lines)
    {
        Encounter = encounter;
        this.world = world;
        this.pandora = pandora;
        buster = busterHelper == null ? null : ActionActorSnapshot.Capture(busterHelper);
        if (buster != null) helpers.Add(buster.Actor, buster);
        foreach (var line in lines)
            if (ActionActorSnapshot.Capture(line) is { } source) helpers.Add(line, source);
    }

    public IncomingHit? Hit(EnemyAction action, SimCharacter caster)
    {
        if (pandora.IsCurrent)
        {
            // 6MaK/6, P5 +56.760..61.305 and +175.077..179.438. Median unmitigated tank
            // damage per action, excluding immune packets. Non-tanks fail the wing's TankBuster check.
            var amount = action.ActionId switch
            {
                ActionId.WingsCleaveLight when caster == pandora.Actor => 449_961u,
                ActionId.WingsCleaveDark when caster == pandora.Actor => 473_301u,
                ActionId.WingsBusterLight when buster is { IsCurrent: true } && caster == buster.Actor => 466_230u,
                ActionId.WingsBusterDark when buster is { IsCurrent: true } && caster == buster.Actor => 479_959u,
                _ => 0u
            };
            if (amount != 0) return new(amount, amount, amount, amount, TankDirect: true);
        }
        return Encounter.Hit(action, caster);
    }

    public IEnumerable<ushort> EnemyDebuffs(SimCharacter caster)
    {
        var own = Encounter.EnemyDebuffs(caster);
        if (!pandora.IsCurrent || !helpers.TryGetValue(caster, out var helper) || !helper.IsCurrent) return own;
        // Read the original body's outgoing mitigation at the helper's actual snapshot.
        return own.Concat(pandora.Actor.ActiveStatusSnapshot.Select(s => s.StatusId).Where(id => id is 1193 or 1195 or 1203)).Distinct();
    }

    public bool ResolvesProtectionAtImpact(uint actionId) => Encounter.ResolvesProtectionAtImpact(actionId) ||
        (actionId is ActionId.WingsCleaveLight or ActionId.WingsCleaveDark or ActionId.WingsBusterLight or ActionId.WingsBusterDark &&
         world.PrepareEnemyDamageAbsorption?.Target is OwnedWorldCombatTransport);

    public bool TracksLethalDamageForLimitBreak => Encounter.TracksLethalDamageForLimitBreak;
    public bool ConfirmsIncomingDamage => Encounter.ConfirmsIncomingDamage;
    public float? PartyDamageReduction(ushort status) => Encounter.PartyDamageReduction(status);
    public uint PartyDamageDivisor(SimCharacter source, SimEnemy target, uint actionId) => Encounter.PartyDamageDivisor(source, target, actionId);
    public float HpScale(SimCharacter target) => Encounter.HpScale(target);
    public uint? MeleeLimitBreakDamage(SimCharacter user, SimEnemy target, uint actionId) => Encounter.MeleeLimitBreakDamage(user, target, actionId);
    public uint? MaxHealth(uint bnpcBaseId) => Encounter.MaxHealth(bnpcBaseId);
    public uint HealthFloor(uint bnpcBaseId) => Encounter.HealthFloor(bnpcBaseId);
    public void Damaged(SimCharacter target) => Encounter.Damaged(target);
    public void OnPlayerAction(PlayerAction action, SimWorld owner) => Encounter.OnPlayerAction(action, owner);
    public void ActionStarted(EnemyAction action, SimCharacter caster, float resolvesIn, SimWorld owner) => Encounter.ActionStarted(action, caster, resolvesIn, owner);
}
