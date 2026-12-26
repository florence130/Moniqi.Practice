#nullable enable
using System;
using System.Linq;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    internal const string FairyHealing100 = "fru-100-il735-6mak-fairy-healing-v1";
    internal const string RaidFairyHealing100 = "cn-2026.10.06-scholar-fairy-healing100-v1";
    internal const string FairyHealing80 = "cn-2026.10.06-scholar-fairy-healing80-v1";
    internal const string FairyHealing90 = "cn-2026.10.06-scholar-fairy-healing90-v1";
    internal const uint EmbraceActionId = 802;
    internal const uint SeraphicVeilActionId = 16548;

    internal bool TryGetScholarFairy(CombatActorToken owner, out SimEnemy? fairy, out uint action)
    {
        fairy = null;
        action = 0;
        if (!(UsesLevel100Rules || UsesLevel90Rules || UsesLevel80Rules) || !Ready ||
            !TryRead(owner, out var caster, out _) || caster is not { Alive: true, PartyMember: true } ||
            Get(owner).Proxy.ClassJob != 28 || !summonedPawns.TryGetValue(owner, out var slot) ||
            slot.State != "ready" || slot.Source.Level != (UsesLevel100Rules ? 100 : UsesLevel80Rules ? 80 : 90) || slot.Source.Rule.JobId != 28 ||
            slot.Token == null || slot.Pawn is not { IsActive: true } pawn ||
            !TryRead(slot.Token, out var current, out _) || current is not { Alive: true } ||
            pawn.Proxy is not ICombatPetReadback reader || reader.ReadPetIdentity() is not { SubKind: 2 } id ||
            id.EntityId != slot.Token.EntityId || id.OwnerEntityId != owner.EntityId || id.ModelCharaId != slot.Source.Rule.ModelCharaId ||
            Natives.BattleCharas is not ICombatPetRegistry registry || registry.ReadOwnedPets(owner.EntityId) is not { } pets ||
            !ExpectedSummonCensus(pets, id, caster.LocalPlayer, owner, slot.Source.Rule)) return false;
        action = (slot.Source.Rule.PetRow, slot.Key.Resource) switch
        {
            (6, "MONIQI_PERSISTENT_EOS") => EmbraceActionId,
            (15, "SERAPH_SUMMON_TIMER") => SeraphicVeilActionId,
            _ => 0
        };
        fairy = action == 0 ? null : pawn;
        return fairy != null;
    }

    // Release and effect-result have the same execution, emitter, selected recipient and native sequence.
    // A depleted Veil can therefore absorb a hit before the corresponding delayed heal lands.
    internal Func<CombatResolutionResult?>? ReleaseScholarFairyHeal(CombatActorToken owner, SimEnemy fairy,
        CombatActorToken target, uint action, CombatHealingRolls rolls) =>
        ReleaseScholarFairyHeal(owner, fairy, target, action, rolls, out _);

    internal Func<CombatResolutionResult?>? ReleaseScholarFairyHeal(CombatActorToken owner, SimEnemy fairy,
        CombatActorToken target, uint action, CombatHealingRolls rolls, out uint releasedHealing,
        CombatJobModelBridge? model = null)
    {
        releasedHealing = 0;
        if (!TryGetScholarFairy(owner, out var pawn, out var ability) || ability != action || pawn != fairy ||
            !TryRead(target, out var to, out _) || to is not { Alive: true, PartyMember: true, Hostile: false } || to.Health >= to.MaxHealth ||
            !TryBind(fairy, out var pet) || pet == null || !TryRead(pet, out var from, out _) || from == null ||
            Vector3.DistanceSquared(from.Position, to.Position) > 30 * 30 || fairy.FindStatus(1222, Get(owner).Actor.GameObjectId) != null ||
            ActionActorSnapshot.Capture(Get(owner).Actor) is not { } ownerLife ||
            ActionActorSnapshot.Capture(Get(target).Actor) is not { } targetLife || ActionActorSnapshot.Capture(fairy) is not { } petLife) return null;
        var lease = summonedPawns[owner].Key;
        var context = world.DamageContext;
        var profile = JobSync == CombatJobSync.Level100Raid790V1 ? RaidFairyHealing100 :
            UsesLevel100Rules ? FairyHealing100 : UsesLevel80Rules ? FairyHealing80 : FairyHealing90;
        bool critical;
        decimal nominal;
        if (profile == FairyHealing100)
        {
            // Fixed-party calibration of the 180-potency unmodified hit. 6MaK/6 noncrit 802 at multiplier 1:
            // 9,278..9,827 with +/-3% variance. The report's SCH combatantinfo has simulatedCrit=.236.
            critical = rolls.Critical < .236m;
            nominal = decimal.Floor((critical ? decimal.Floor(9553m * 1.586m) : 9553m) * rolls.Variance);
        }
        else
        {
            if (model?.SourceActor != owner || model.ScholarFairyHealing(rolls) is not { } hit) return null;
            nominal = hit.Amount;
            critical = hit.Critical;
        }
        foreach (var buff in ReadReceivedHealingEffects(target))
        {
            if (buff.StatusId == 1912) nominal = decimal.Floor(nominal * 1.1m); // Asylum
            else if (CombatMaxHealthRules.Embedded.Rules.FirstOrDefault(r => r.StatusId == buff.StatusId) is { } vital)
                nominal = decimal.Floor(nominal * (100 + vital.ReceivedHealingPercent) / 100);
            else if (buff.StatusId == CombatMantraRules.Embedded.Rule.StatusId)
                nominal = decimal.Floor(nominal * (100 + CombatMantraRules.Embedded.Rule.ReceivedHealingPercent) / 100);
        }
        var (amount, steps) = AiBonusFor(owner).Apply(checked((uint)nominal), healing: true);
        bool grant = false;
        if (action == SeraphicVeilActionId)
        {
            if (!ShieldReady(out _) || !Census(target, shieldOwners.GetValueOrDefault(target), out _)) return null;
            // Both Seraph skills use 1917. A weaker new grant leaves the remaining stronger barrier alone.
            var existing = exactShields.Snapshot(ShieldActor(target)).Where(e => e.Key.StatusId == 1917).ToArray();
            if (existing.Any(e => e.Key.SourceInstanceId != owner.InstanceId)) return null;
            grant = existing.Length == 0 || existing[0].RemainingHp <= amount;
        }
        var execution = Guid.NewGuid();
        var targetId = new GameObjectId { Id = target.GameObjectId };
        var heal = ActionEffectEntry.Healing(amount) with { Param0 = (byte)(critical ? 0x20 : 0) };
        var sequence = Emit(pet, new(action, ActionType.Action, 0, (ushort)action, 0, 0, from.Rotation, from.Position,
            AnimationTarget: targetId, Targets: [new(targetId, grant ? [heal, ActionEffectEntry.StatusGain(1917)] : [heal])]));
        if (sequence == 0) throw new InvalidOperationException("Fairy action received no native release sequence.");
        // Keep the ledger under the SCH owner (as for Consolation). It must survive Seraph's return to Eos.
        // Both the native action and the settlement carry the emitting pet's own identity.
        var shieldConfirmed = !grant || RegisterPartyShield(owner, [target], 1917, amount, world.Events.Elapsed + 30,
            execution, profile, replaceGalvanize: true);
        releasedHealing = amount;
        bool spent = false;
        return () =>
        {
            if (spent) return null;
            spent = true;
            if (!Ready || world.DamageContext != context || !ownerLife.IsCurrent || !targetLife.IsCurrent || !petLife.IsCurrent ||
                !TryGetScholarFairy(owner, out var active, out _) || active != fairy || summonedPawns[owner].Key != lease ||
                !TryRead(target, out var before, out _) || before is not { Alive: true }) return null;
            var delta = ApplyHealing(target, amount);
            var hp = before.Health + Math.Min(amount, before.MaxHealth - before.Health);
            if (!TryRead(target, out var after, out _) || after?.Health != hp || delta != hp - before.Health)
                return Result("partial", "Fairy healing failed HP readback.", before.Health, after?.Health ?? before.Health, delta);
            Confirm(target, sequence, 0, hp);
            if (!TryRead(target, out after, out _) || after?.Health != hp)
                return Result("partial", "Fairy effect result failed final HP readback.", before.Health, hp, delta);
            var result = Result("applied", "Fairy healing confirmed against the original recipient.", before.Health, hp, delta);
            ConfirmHealing(result, owner, target);
            return shieldConfirmed ? result : result with { State = "partial", Reason = "Healing confirmed, but the released Seraphic Veil failed shield readback." };
        };

        CombatResolutionResult Result(string state, string reason, uint before, uint after, uint delta) =>
            new(execution, state, reason, amount, delta, before, after, sequence, true, profile,
                profile == FairyHealing100 ? "6MaK1w4hXbt3cZvQ/6" : CombatHealingSettlement.Revision,
                ActionId: action, SourceEntityId: owner.EntityId, TargetEntityId: target.EntityId,
                CalculationSteps: steps, NativeEmitterEntityId: pet.EntityId);
    }
}
