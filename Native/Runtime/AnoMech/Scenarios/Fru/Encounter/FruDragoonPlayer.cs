using System;
using System.Linq;
using System.Collections.Generic;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Combat.Player.Kits;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Fru.Encounter.FruJointSequence;

namespace AnoMech.Scenarios.Fru.Encounter;

internal static class FruDragoonPlayer
{
    internal static bool Supports(uint job, int level) => job == 22 && level == 100;

    internal static CombatGear100.Stats Gear => CombatGear100.For(22);
    private static readonly CombatNumericProfile Numeric = CombatGear100.Numeric(Gear);
    private static readonly CombatHitAttributes Attributes = new(Gear.CriticalHit, Gear.DirectHit, Gear.Determination, Gear.SkillSpeed, Gear.SpellSpeed);

    internal static readonly CombatMedicineProfile Medicine = new(Numeric, Attributes, Gear.Job, Gear.MedicineItem);
    internal static readonly CombatAutoAttackProfile Weapon = CombatGear100.Weapon(Gear);

    internal static CombatHitResult RollSwing(CombatHitInput snapshot, CombatHitRolls rolls) =>
        CombatAutoSettlement.Damage100(Numeric, Gear.Job, Weapon, snapshot, rolls, Medicine, 100);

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

    internal static DamageRoll SecondWind(double time, int potency, CombatHealingRolls rolls)
    {
        var input = AttackSnapshot(time, potency, 1, 1, 0, false) with { CanDirect = false, Factors = [] };
        var heal = CombatHealingSettlement.Direct(CombatHealingSettlement.Level100, Numeric, input, rolls);
        return new(heal.Amount, heal.Critical, false);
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

    internal static float DistanceToHitbox(SimCharacter actor, SimEnemy enemy) =>
        System.Numerics.Vector3.Distance(actor.Position, enemy.Position) - actor.HitboxRadius - enemy.HitboxRadius;

    // Keep the two bosses' HP balanced among targets reachable with the same type of attack.
    internal static int AttackRangeBand(float distance) => distance <= 3 ? 2 : distance <= 15 ? 1 : distance <= 20 ? 0 : -1;

    private static readonly DragoonKit Kit = new();

    internal static bool PreferJointTarget(double elapsed, EdenActor candidate, int band, int bestBand, uint health, uint bestHealth)
    {
        if (band != bestBand) return band > bestBand;
        // Target selection precedes combo selection. Leave room for Spiral Blow and native acknowledgement.
        if (JointTargetableFor(EdenActor.JointUsurper, elapsed) is { } left && left <= Kit.Actions[36955].HitDelay + .15)
            return candidate == EdenActor.JointOracle;
        return health > bestHealth;
    }

    // Party damage accelerates as the other lights break. Only shorten the weave window on a dying light.
    internal static double? LightTargetableFor(uint health, uint maximum, double? estimate) =>
        health > 0 && health <= maximum / 16 && estimate is > 0 and <= 1.5 ? estimate * .75 : null;

    internal static uint ReachableWeaponskill(float distance, uint melee) => distance switch
    {
        <= 3 => melee,
        <= 20 => 90,
        _ => 0
    };

    // The next hide must cover the whole delay, including a GCD to find a weave.
    // Otherwise using the one-minute abilities now can earn an additional use.
    internal static bool WaitForPartyBurst((float Left, float UntilNext) burst,
        (double TargetableFor, double HiddenFor)? intermission) =>
        intermission is { TargetableFor: <= 60 } window &&
        CombatRaidBurstPlanner.ReserveForWindow(burst, 60, window.TargetableFor) &&
        burst.UntilNext + 20 <= window.TargetableFor &&
        burst.UntilNext + 60 + 2.5 <= window.TargetableFor + window.HiddenFor;

    // At Pandora's scripted pull the party closes from 14y into melee in under a second.
    // Starting the combo there moves the last Raiden Thrust and its second Focus up by most of a GCD.
    internal static bool WaitForPandoraMelee(double? elapsed, float distance, float destinationDistance) =>
        elapsed is >= 0 and < .9 && distance is > 3 and <= 8.5f && destinationDistance <= 3;

    // ObserveRecovery ignores zero. After a native refusal at the recast boundary, retry on the
    // next frame instead of waiting for the normal 100 ms decision interval. Never change the recast.
    private const double PandoraRetry = 1d / 120;
    internal static double? RecoveryCheck(bool pandora, double? remaining) =>
        pandora && (remaining == 0 || remaining is > PandoraRetry and <= .1) ? PandoraRetry : remaining;

    // Only defer a due swing on an original with sustained uptime. Ice and the joint
    // execute can lose the current target before the next native request settles.
    internal static bool CanYieldEarlySwing(EdenPhase phase, EdenActor actor, uint health, double elapsed,
        double? untilHidden, bool holdUsurperBurst)
    {
        if (!(elapsed >= 0) || health == 0 || untilHidden is <= 2) return false;
        return (phase, actor) switch
        {
            (EdenPhase.Fatebreaker, EdenActor.Fatebreaker) => health > FruEncounterRules.Maximum(actor) / 20,
            (EdenPhase.Usurper, EdenActor.Usurper) => !holdUsurperBurst,
            (EdenPhase.Oracle, EdenActor.Oracle) => !FruEncounterRules.PassesMemorysEnd(health),
            (EdenPhase.Both, EdenActor.JointUsurper or EdenActor.JointOracle) => JointTargetableFor(actor, elapsed) > 2,
            _ => false
        };
    }

    // In the 2411 pull, 18 late GCDs followed swings 45-147 ms before recovery.
    // Allow a frame of margin. A stalled recast must not keep renewing the hold.
    internal sealed class PandoraSwingOrder
    {
        private double? deadline;
        private double? sample;

        internal void Observe(double? elapsed, double? remaining, bool canSubmit)
        {
            sample = null;
            if (!canSubmit || elapsed is not { } now || remaining is not (> 0 and <= .20))
            {
                deadline = null;
                return;
            }
            deadline ??= now + .25;
            if (now < deadline) sample = now;
        }

        internal bool YieldOnce(double? elapsed, double? releaseIn = null)
        {
            var defer = sample != null && sample == elapsed && releaseIn is not <= 2;
            sample = null;
            return defer;
        }
    }

    internal enum BurstPlan { Scheduled, Finish, SaveForIce }

    internal readonly record struct AttackWindow(BurstPlan Plan, double SecondsLeft, double? KnockbackIn = null,
        bool PrioritizeNastrond = false, bool ReserveLitany = false, bool Pandora = false)
    {
        private double HitMargin => Pandora ? .15 : .1;

        // Allow for native acknowledgement and a slow frame at the end of the animation lock.
        private bool Fits(double gcdLeft, double animationLock) =>
            CombatJobActionPolicy.WeaveFits(gcdLeft, animationLock + (Pandora ? .08 : 0));

        // The first weave after the next weaponskill would land after Paradise Lost.
        internal bool LastWyrmwindSlot(double gcdLeft) => Pandora && CanWeave(25773, gcdLeft) &&
            Kit.Find(25773, 100) is { } wind && SecondsLeft <= gcdLeft + .7 + wind.HitDelay + HitMargin;

        internal bool CanWeave(uint action, double gcdLeft)
        {
            if (ReserveLitany && action == 3557) return false;
            // Ready follow-ups expire during the transition. Keep the cooldowns and Focus that survive it.
            if (Plan == BurstPlan.SaveForIce && action is 83 or 85 or 3557 or 3555 or 96 or 16478 or 25773) return false;
            // A knockback before the next GCD can spend Life Surge on Piercing Talon.
            if (action == 83 && KnockbackIn <= gcdLeft) return false;
            if (PrioritizeNastrond && action is 83 or 85 or 3557) return false;
            if (Kit.Find(action, 100) is not { Weaponskill: false } ability ||
                !Fits(gcdLeft, ability.Lock)) return false;
            if (action is 83 or 85 or 3557 && SecondsLeft <= gcdLeft + .6) return false;
            return SecondsLeft > ability.HitDelay + HitMargin;
        }

        internal bool CanDose(double gcdLeft) => !PrioritizeNastrond && Plan != BurstPlan.SaveForIce && SecondsLeft > gcdLeft + .6 &&
            Fits(gcdLeft, 1.1);
    }

    // Require both low HP and a short estimate from continuous damage on this life of the boss.
    internal static double? FatebreakerKillIn(uint health, uint maximum, double? estimate) =>
        health > 0 && health <= maximum / 20 && estimate is > 0 and <= 8 ? estimate : null;

    internal static double? DanceKnockbackIn(double elapsed)
    {
        double left = FruOracleSequence.DanceKnockbackAt - elapsed;
        // The nested Apocalypse callback and its hit can each run one frame late.
        return left >= -CombatAutomaticInput.ModelBatchSeconds ? Math.Max(0, left) : null;
    }

    internal static AttackWindow Window(EdenPhase phase, bool holdUsurperBurst, double? untilHidden, double? enrageIn,
        double? knockbackIn = null, double? killIn = null, bool nastrondReady = false, bool reserveForPandora = false)
    {
        if (phase != EdenPhase.Fatebreaker || untilHidden != null) killIn = null;
        if (phase is not (EdenPhase.Fatebreaker or EdenPhase.Oracle) || untilHidden != null) knockbackIn = null;
        // After Light Rampant the original stays available until Absolute Zero snapshots HP.
        var plan = phase switch
        {
            EdenPhase.Usurper when holdUsurperBurst => BurstPlan.SaveForIce,
            EdenPhase.Usurper when untilHidden == null || enrageIn != null => BurstPlan.Finish,
            EdenPhase.Fatebreaker when enrageIn != null || killIn != null => BurstPlan.Finish,
            _ => BurstPlan.Scheduled
        };
        var deadline = Math.Min(untilHidden ?? double.PositiveInfinity, enrageIn ?? double.PositiveInfinity);
        // Release Geirskogul before enrage. Allow for a slowdown in party damage before rejecting a late hit.
        if (killIn is { } estimate) deadline = Math.Min(deadline, estimate * 1.5);
        return new(plan, deadline, knockbackIn, killIn != null && nastrondReady,
            ReserveLitany: phase == EdenPhase.Both && reserveForPandora, Pandora: phase == EdenPhase.Pandora);
    }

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
    internal static bool HoldIceDive(EdenPhase? phase, double elapsed, string key) =>
        phase == EdenPhase.Ice && elapsed is >= 19 and < FruIceSequence.BaitsEndAt && key is "DRAGONFIRE_DIVE" or "STARDIVER";
    // A single 20s Life window starting with the volley covers the remaining
    // crystal attacks and the regroup at 61.98s. Other attacks can keep weaving.
    internal static bool HoldIceGeirskogul(EdenPhase? phase, double elapsed, uint action) =>
        phase == EdenPhase.Ice && action == 3555 && elapsed < FruIceSequence.RayAimAt;
    internal bool HoldDragoonDive(string key) => HoldIceDive(phase, world.Events.Elapsed - entered, key);
    internal double? DragoonPandoraElapsed => phase == EdenPhase.Pandora && !preparing ? world.Events.Elapsed - entered : null;

    internal double? DragoonSwingElapsed => !preparing && phase == encounter.CombatPhase &&
        phase is EdenPhase.Fatebreaker or EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora
        ? world.Events.Elapsed - entered : null;

    internal FruDragoonPlayer.AttackWindow DragoonWindow(SimEnemy target, SimCharacter? attacker = null)
    {
        var untilHidden = encounter.TargetableFor(target);
        var currentPhase = encounter.CombatPhase;
        if (currentPhase == EdenPhase.Both && phase == currentPhase && !preparing)
            untilHidden ??= JointTargetableFor((EdenActor)target.BNpcBaseId, world.Events.Elapsed - entered);
        if (currentPhase == EdenPhase.Ice && target.BNpcBaseId == (uint)EdenActor.Light && target.HealthFloor == 0)
            untilHidden ??= FruDragoonPlayer.LightTargetableFor(target.Health, target.MaxHealth,
                target.EstimatedTargetableSeconds(world.DamageContext, world.Events.Elapsed));
        double? knockbackIn = null, killIn = null;
        bool nastrondReady = false;
        var dragoon = attacker ?? world.Party.Player;
        if (encounter is IFruCombatTimeline { CombatPhase: EdenPhase.Fatebreaker } opening && untilHidden == null &&
            target.BNpcBaseId == (uint)EdenActor.Fatebreaker && dragoon != null)
        {
            knockbackIn = dragoon.IsForcedMoving ? 0 : opening.TimeUntilTowerBlastburn;
            // Start observation on return so the target has a damage history before low HP.
            var estimate = target.EstimatedTargetableSeconds(world.DamageContext, world.Events.Elapsed);
            if (target.HealthFloor == 0) killIn = FruDragoonPlayer.FatebreakerKillIn(target.Health, target.MaxHealth, estimate);
            nastrondReady = killIn != null && dragoon.FindStatus(3844, dragoon.GameObjectId) is { IsActive: true } &&
                FruDragoonPlayer.DistanceToHitbox(dragoon, target) <= 15;
        }
        if (encounter is IFruCombatTimeline { CombatPhase: EdenPhase.Oracle, PhaseStartedAt: { } start } &&
            target.BNpcBaseId == (uint)EdenActor.Oracle && dragoon != null)
            knockbackIn = dragoon.IsForcedMoving ? 0 : FruDragoonPlayer.DanceKnockbackIn(world.Events.Elapsed - start);
        // Pandora's own cast ends early. Only the helper's release closes the damage window.
        double? enrageIn = currentPhase == EdenPhase.Pandora ? (encounter as IFruCombatTimeline)?.TimeUntilPandoraRelease :
            target.Casting.ActionId is 40128 or 40224 ? target.Casting.Total * (1 - target.Casting.Progress) : null;
        return FruDragoonPlayer.Window(currentPhase, HoldUsurperBurst, untilHidden, enrageIn,
            knockbackIn, killIn, nastrondReady, reserveForPandora: currentPhase == EdenPhase.Both && ReserveForPandora);
    }

    internal FruDragoonPlayer.PandoraSwingOrder PandoraSwing { get; } = new();
    internal CombatAutomaticInput DragoonInputs { get; } = new();
    internal bool DragoonAiActive { get; set; }

    private readonly Dictionary<(PartyRole Seat, uint Action), double> plannedSeatInputs = [];
    private CombatCooldownPlanner.Window[] playerBuffWindows = [];
    private bool waitingForMedicine;

    private void RefreshPlayerBurstPlan()
    {
        plannedSeatInputs.Clear();
        playerBuffWindows = partyBurstWindows.Select(at => new CombatCooldownPlanner.Window(at, at + 20)).ToArray();
    }

    internal bool PlayerBurstWindowOpen(uint action, double recast, double duration, double recovery) =>
        !HoldIceGeirskogul(phase, world.Events.Elapsed - entered, action) &&
        SeatBurstWindowOpen(world.Party.Player?.Role ?? PartyRole.MeleeDpsA, action, recast, duration, recovery);

    internal bool PreparingCountdown => preparing && encounter is IFruCombatTimeline { StartingPhase: EdenPhase.Fatebreaker, CountdownRemaining: > 0 and <= 1.6f };

    internal bool SeatBurstWindowOpen(PartyRole seat, uint action, double recast, double duration, double recovery)
    {
        if (phase == null || preparing) return false;
        double at = world.Events.Elapsed - entered;
        var uptime = recast < 90
            ? FruPartyProfile.Instance.PhaseTargetableWindows(phase.Value)
            : FruPartyProfile.Instance.TargetableWindows(phase.Value);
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

    internal bool MedicineLocksDragoon
    {
        get
        {
            if (!waitingForMedicine) return false;
            if (world.Party.Player is { } player && models.TryGetValue(player, out var model) && !model.Faulted &&
                !model.SourceCanAct) return true;
            waitingForMedicine = false;
            return false;
        }
    }

    internal bool TryDragoonMedicine(SimPlayer player, bool finish = false)
    {
        if (!DragoonAiActive || disposed || !current() || ReserveMedicineForIce || !ReferenceEquals(world.Party.Player, player) ||
            player.Proxy is not { Exists: true, Level: 100, ClassJob: 22 } || PlayerGear is not { MedicineItem: > 0 } gear ||
            Model(player) is not { Faulted: false } model) return false;
        var now = world.Events.Elapsed;
        uint item = gear.MedicineItem;
        bool countdownDose = PreparingCountdown;
        if (model.SecondsToNextCharge("cd_TINCTURE") > 0 ||
            !countdownDose && !finish && !PlayerBurstWindowOpen(item, 270, 30, 1.1)) return false;
        AdvanceModel(player, model, now);
        if (model.Faulted || !model.TryUseMedicine100(item)) return false;
        waitingForMedicine = !model.SourceCanAct;
        if (!countdownDose) PlayerBurstInputAccepted(item);
        DiagnosticLog.Info($"[FruMedicine] {player.Role} item={item} phase={phase} time={now - entered:F3}");
        return true;
    }

    // Only the AI's scheduling decision is encounter-specific. The model owns the target,
    // weapon clock, damage roll and confirmation during both manual and automatic play.
    internal bool HoldDragoonSwing(SimPlayer player, CombatActorToken? target)
    {
        if (!DragoonAiActive) return false;
        if (target == null || encounter.PartyPreparation || world.Party.IsUsingLimitBreak(player)) return true;
        var enemy = encounter.DamageTargets.FirstOrDefault(e => e.EntityId == target.EntityId);
        if (enemy == null || !CombatAttackTarget.Available(enemy) ||
            !encounter.CanApplyPartyDamage(world, player, enemy, FruDragoonPlayer.Weapon.ActionId, world.DamageContext)) return true;
        if (DragoonSwingElapsed is not { } elapsed ||
            !PandoraSwing.YieldOnce(elapsed, (encounter as IFruCombatTimeline)?.TimeUntilPandoraRelease)) return false;
        return phase == EdenPhase.Pandora || enemy.Casting.ActionId is not (40128 or 40224 or 40300) &&
            ReferenceEquals(enemy, DragoonTarget(player)) &&
            FruDragoonPlayer.CanYieldEarlySwing(encounter.CombatPhase, (EdenActor)enemy.BNpcBaseId, enemy.Health,
                elapsed, encounter.TargetableFor(enemy), HoldUsurperBurst);
    }

    internal SimEnemy? DragoonTarget(SimPlayer player)
    {
        if (!DragoonAiActive || !current() || disposed || encounter.PartyPreparation || !player.IsAlive() || world.Party.AutoStop.Holding(world) ||
            player.ActionsLocked || world.Party.IsUsingLimitBreak(player)) return null;
        var targets = encounter.DamageTargets;
        if (phase == EdenPhase.Ice)
            return FruIceSequence.AttackTarget(player.Role, player, targets);
        if (phase != EdenPhase.Both || targets.Count < 2) return targets.FirstOrDefault();
        double elapsed = world.Events.Elapsed - entered;
        SimEnemy best = targets[0];
        var bestBand = FruDragoonPlayer.AttackRangeBand(FruDragoonPlayer.DistanceToHitbox(player, best));
        for (int i = 1; i < targets.Count; i++)
        {
            var other = targets[i];
            int band = FruDragoonPlayer.AttackRangeBand(FruDragoonPlayer.DistanceToHitbox(player, other));
            if (FruDragoonPlayer.PreferJointTarget(elapsed, (EdenActor)other.BNpcBaseId, band, bestBand, other.Health, best.Health))
            {
                best = other;
                bestBand = band;
            }
        }
        return best;
    }
}
