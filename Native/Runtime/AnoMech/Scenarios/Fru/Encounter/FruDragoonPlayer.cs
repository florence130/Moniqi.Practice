using System;
using System.Linq;
using System.Collections.Generic;
using AnoMech.Core.Combat.Player;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal static class FruDragoonPlayer
{
    internal const string Version = "fru-player-drg-100-il735-v1";
    internal static bool Supports(uint job, int level) => job == 22 && level == 100;

    // xivgear 7.3 FRU BiS, i735 sync, five party roles and food 46003. Medicine is separate.
    internal static readonly FruPartyProfile.Stats Gear = new(22, Version, 0, 5181, 440, 198, 286, 49234, true, false,
        440, 3076, 2336, 2031, 420, 420, 420, 161_601);
    internal static CombatStatsSnapshot EncounterStats(CombatStatsSnapshot actual) => actual with
    {
        Strength = Gear.Strength, PrimaryStat = Gear.Strength, AttackPower = Gear.Strength, Determination = Gear.Determination,
        CriticalHit = Gear.CriticalHit, DirectHit = Gear.DirectHit, SkillSpeed = Gear.SkillSpeed, RawPhysicalDamageAttribute = Numeric.WeaponDamage,
        Vitality = 5656, PhysicalDefense = 4580, MagicalDefense = 3600, DefenseSource = Version
    };

    private static readonly CombatNumericProfile Numeric = FruPartyProfile.Numeric(Gear);
    private static readonly CombatHitAttributes Attributes = new(Gear.CriticalHit, Gear.DirectHit, Gear.Determination, Gear.SkillSpeed, Gear.SpellSpeed);

    internal static readonly CombatMedicineProfile Medicine = new(Numeric, Attributes, Gear.Job, Gear.MedicineItem);
    internal static readonly CombatAutoAttackProfile Weapon = FruPartyProfile.Weapon(Gear);

    internal static CombatHitResult RollSwing(CombatHitInput snapshot, CombatHitRolls rolls) =>
        CombatAutoSettlement.RecordedEdenDamage(Numeric, Gear.Job, Weapon, snapshot, rolls, Medicine, 100);

    internal static CombatHitInput SwingSnapshot(double time, double multiplier, double critBonus)
    {
        decimal speed = CombatAutoSettlement.SkillSpeedFactor(Numeric, Attributes.SkillSpeed);
        return AttackSnapshot(time, 90, 1, multiplier, critBonus, false) with
        {
            Component = "auto", BasePotency = 90 * speed, EffectivePotency = 90 * speed,
            AutoAttack = new(90, Weapon.DelayMilliseconds)
        };
    }

    internal static CombatHitInput SpringSnapshot(double time, double multiplier, double critBonus) => new(
        CombatHitSettlement.Level100, 1, "periodic", 45, 0, 45,
        [new("DRG damage buffs", (decimal)multiplier)], 1, (decimal)critBonus, 0, false, false, true, true,
        false, false, false, time, time, time, Attributes, Periodic: new(45, "sks"));

    internal static CombatHitInput AttackSnapshot(double time, int potency, decimal falloff, double personalFactor,
        double personalCrit, bool forceCrit) => new(CombatHitSettlement.Level100, 1, "direct", potency, 0, potency,
        [new("DRG damage buffs", (decimal)personalFactor)], falloff, (decimal)personalCrit, 0, forceCrit, false,
        true, true, false, false, false, time, time, time, Attributes);

    internal static DamageRoll DirectDamage(CombatHitInput snapshot, CombatHitRolls rolls)
    {
        var hit = CombatHitSettlement.Direct(Numeric, DirectFormula.PhysicalDamage, snapshot, rolls, Medicine);
        return new(hit.Amount, hit.Critical, hit.Direct);
    }

    internal static uint SpringDamage(CombatHitInput snapshot, CombatHitRolls rolls) => CombatPeriodicSettlement.Damage(
        CombatPeriodicSettlement.Level100, Numeric, DirectFormula.PhysicalDamage, snapshot, rolls, Medicine).Amount;

    internal static void StartSpring(KitState kit, SimEnemy target, SimStatus status, CombatHitInput snapshot, Func<bool> admitted)
    {
        var world = kit.World;
        if (ActionActorSnapshot.Capture(target) is not { } original) return;
        var revision = status.Revision;
        var now = world.Events.Elapsed;
        var end = now + status.RemainingTime;
        var first = 3 * (MathF.Floor(now / 3) + 1);
        var rolls = world.Stream("fru100.player.dragoon.spring");
        for (var time = first; time < end; time += 3)
        {
            kit.After(time - now, () =>
            {
                if (!original.IsCurrent || !status.IsActive || status.Revision != revision || !admitted()) return;
                var amount = SpringDamage(snapshot, CombatHitRolls.Draw(rolls.NextDouble));
                if (target.ApplyDamage(amount, 25772, source: kit.Player) > 0)
                    target.ActorControl.PeriodicHealthTick(amount, false);
            });
        }
    }

    internal static bool CanReceiveFeint(ActionActorSnapshot? caster, ActionActorSnapshot? aimed,
        SimPlayer player, SimEnemy? enemy) => caster is { IsCurrent: true } && ReferenceEquals(caster.Actor, player) &&
        aimed is { IsCurrent: true } && ReferenceEquals(aimed.Actor, enemy) && enemy is { Targetable: true };

    internal static float DistanceToHitbox(SimPlayer player, SimEnemy enemy) =>
        System.Numerics.Vector3.Distance(player.Position, enemy.Position) - player.HitboxRadius - enemy.HitboxRadius;

    // Keep the two bosses' HP balanced among targets reachable with the same type of attack.
    internal static int AttackRangeBand(float distance) => distance <= 3 ? 2 : distance <= 15 ? 1 : 0;

    internal static uint Weaponskill(uint combo, bool draconianFire, float ownDotSeconds) => combo switch
    {
        75 or 16479 => ownDotSeconds > 7.5f ? 36954u : 36955u,
        87 or 36955 => 25772,
        88 or 25772 => 3556,
        78 or 36954 => 25771,
        84 or 25771 => 3554,
        3554 or 3556 => 36952,
        _ => draconianFire ? 16479u : 75u
    };
}

internal sealed partial class FruPartyCombat
{
    internal CombatAutomaticInput DragoonInputs { get; } = new();
    internal bool DragoonAiActive { get; set; }

    private readonly Dictionary<(PartyRole Seat, uint Action), double> plannedSeatInputs = [];
    private CombatCooldownPlanner.Window[] playerBuffWindows = [];
    private CombatJobModelBridge? dragoonMedicine;
    private float medicineUpdated;

    private void RefreshPlayerBurstPlan()
    {
        plannedSeatInputs.Clear();
        playerBuffWindows = partyBurstWindows.Select(at => new CombatCooldownPlanner.Window(at, at + 20)).ToArray();
    }

    internal bool PlayerBurstWindowOpen(uint action, double recast, double duration, double recovery) =>
        SeatBurstWindowOpen(world.Party.Player?.Role ?? PartyRole.MeleeDpsA, action, recast, duration, recovery);

    internal bool SeatBurstWindowOpen(PartyRole seat, uint action, double recast, double duration, double recovery)
    {
        if (phase == null || preparing) return false;
        double at = world.Events.Elapsed - entered;
        var uptime = FruPartyProfile.Instance.TargetableWindows(phase.Value);
        if (at + recovery > uptime[^1].End) return true;
        if (!plannedSeatInputs.TryGetValue((seat, action), out var first))
        {
            first = CombatCooldownPlanner.Solve(at, recast, uptime[^1].End, recovery, duration, uptime, playerBuffWindows, .25).First;
            plannedSeatInputs[(seat, action)] = first;
        }
        return at >= first;
    }

    internal void PlayerBurstInputAccepted(uint id) =>
        SeatBurstInputAccepted(world.Party.Player?.Role ?? PartyRole.MeleeDpsA, id);

    internal void SeatBurstInputAccepted(PartyRole seat, uint id) => plannedSeatInputs.Remove((seat, id));

    private void AdvanceDragoonMedicine(float now)
    {
        if (dragoonMedicine is not { Faulted: false } model || now <= medicineUpdated) return;
        var elapsed = now - medicineUpdated;
        medicineUpdated = now;
        model.Advance(Math.Min(30, elapsed), false);
    }

    internal bool MedicineLocksDragoon => dragoonMedicine is { Faulted: false, SourceCanAct: false };

    internal bool TryDragoonMedicine(SimPlayer player)
    {
        var now = world.Events.Elapsed;
        uint item = FruDragoonPlayer.Gear.MedicineItem;
        if (!OwnsKitWeapon(player) || dragoonMedicine is { Faulted: true } ||
            dragoonMedicine?.SecondsToNextCharge("cd_TINCTURE") > 0 || !PlayerBurstWindowOpen(item, 270, 30, 1.1)) return false;
        if (dragoonMedicine == null)
        {
            if (!transport.TryBind(player, out var source) || source == null) return false;
            var gear = FruDragoonPlayer.Gear;
            dragoonMedicine = new(engine.Dispatch, transport, id => Metadata(player, id), _ => { },
                $"fru-dose-{source.InstanceId:N}", "DRG", source, FruPartyProfile.Numeric(gear), DirectFormula.PhysicalDamage,
                new { criticalHit = gear.CriticalHit, directHit = gear.DirectHit, determination = gear.Determination,
                    skillSpeed = gear.SkillSpeed, spellSpeed = gear.SpellSpeed }, localPlayer: true, hitSettlement: new(CombatHitSettlement.Level100,
                    new(gear.CriticalHit, gear.DirectHit, gear.Determination, gear.SkillSpeed, gear.SpellSpeed),
                    () => throw new InvalidOperationException("Medicine has no hit roll."), Medicine: FruDragoonPlayer.Medicine));
            medicineUpdated = now;
        }
        AdvanceDragoonMedicine(now);
        if (dragoonMedicine.Faulted || !dragoonMedicine.TryUseEdenMedicine(item)) return false;
        PlayerBurstInputAccepted(item);
        DiagnosticLog.Info($"[FruMedicine] {player.Role} item={item} phase={phase} time={now - entered:F3}");
        return true;
    }

    private ActionActorSnapshot? kitTarget;
    private DamageEventContext? kitTargetContext;
    private long kitOwnerLife;

    internal bool OwnsKitWeapon(SimPlayer player) => !disposed && current() && ReferenceEquals(world.Party.Player, player) &&
        PlayerGear == FruDragoonPlayer.Gear && player.Proxy is { Exists: true, Level: 100, ClassJob: 22 };

    internal void ConfirmKitTarget(SimPlayer player, SimEnemy enemy)
    {
        if (!OwnsKitWeapon(player)) return;
        kitTarget = ActionActorSnapshot.Capture(enemy);
        kitTargetContext = world.DamageContext;
        kitOwnerLife = player.LifeRevision;
    }

    internal SimEnemy? KitSwingTarget(SimPlayer player, ulong manualTarget)
    {
        if (!OwnsKitWeapon(player) || encounter.PartyPreparation || !player.IsAlive() || player.ActionsLocked ||
            player.Casting.IsBusy || world.Party.IsUsingLimitBreak(player)) return null;
        var enemy = DragoonAiActive
            ? kitTargetContext == world.DamageContext && kitOwnerLife == player.LifeRevision && kitTarget is { IsCurrent: true }
                ? kitTarget.Actor as SimEnemy : null
            : manualTarget == 0 ? null : encounter.DamageTargets.FirstOrDefault(e => e.GameObjectId.Id == manualTarget);
        return enemy != null && CombatAttackTarget.Available(enemy) && CombatAttackTarget.InRange(player, enemy, FruDragoonPlayer.Weapon.Range) &&
            encounter.CanApplyPartyDamage(world, player, enemy, FruDragoonPlayer.Weapon.ActionId, world.DamageContext) ? enemy : null;
    }

    internal DamageRoll RollKitSwing(SimPlayer player, SimEnemy enemy, double damageMultiplier, double critBonus)
    {
        var snapshot = FruDragoonPlayer.SwingSnapshot(world.Events.Elapsed, damageMultiplier, critBonus);
        var rolls = world.Stream("fru100.player.dragoon.swings");
        var hit = FruDragoonPlayer.RollSwing(SnapshotDragoonPartyEffects(snapshot, player, enemy), CombatHitRolls.Draw(rolls.NextDouble));
        return new(hit.Amount, hit.Critical, hit.Direct);
    }

    internal SimEnemy? DragoonTarget(SimPlayer player)
    {
        if (!DragoonAiActive || !current() || disposed || encounter.PartyPreparation || !player.IsAlive() ||
            player.ActionsLocked || world.Party.IsUsingLimitBreak(player)) return null;
        var targets = encounter.DamageTargets;
        if (phase == EdenPhase.Ice)
            return FruIceSequence.LightForSeat(player.Role, targets) ?? targets.FirstOrDefault(t => t.BNpcBaseId == (uint)EdenActor.Veil);
        if (phase != EdenPhase.Both || targets.Count < 2) return targets.FirstOrDefault();
        SimEnemy best = targets[0];
        var bestBand = FruDragoonPlayer.AttackRangeBand(FruDragoonPlayer.DistanceToHitbox(player, best));
        for (int i = 1; i < targets.Count; i++)
        {
            var other = targets[i];
            int band = FruDragoonPlayer.AttackRangeBand(FruDragoonPlayer.DistanceToHitbox(player, other));
            if (band > bestBand || (band == bestBand && other.Health > best.Health))
            {
                best = other;
                bestBand = band;
            }
        }
        return best;
    }
}
