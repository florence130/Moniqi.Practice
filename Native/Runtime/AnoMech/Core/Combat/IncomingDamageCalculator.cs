using System;
using System.Collections.Generic;

namespace AnoMech.Core.Combat;

public enum IncomingDamageType { Physical, Magical }
public enum IncomingDamageStageKind { Defense, Tenacity, Passive, Mitigation, Variance, Split, Falloff }
public sealed record IncomingDamageStage(IncomingDamageStageKind Kind, int Numerator, int Denominator, string Source);
public sealed record IncomingBaseDamage(uint ActionId, uint AmountBeforeTargetDefense, string GameVersion, string Source);
public sealed record IncomingTargetProfile(uint EntityId, ulong GameObjectId, int Level, int PhysicalDefense,
    int MagicalDefense, int Tenacity, bool TenacityApplies, string Source, string GameVersion);
public sealed record IncomingDamageInput(IncomingBaseDamage? Base, IncomingTargetProfile? Target,
    IncomingDamageType DamageType, IReadOnlyList<IncomingDamageStage>? OrderedStages,
    bool CompleteContext, string OrderSource, uint ShieldAmount, string ShieldSource);
public sealed record IncomingDamageResult(bool Supported, uint BeforeShield, uint ShieldAbsorbed, uint HealthDamage,
    string Reason, string FormulaRevision, bool NativeValidated, IReadOnlyDictionary<string, decimal> Steps);

public static class IncomingDamageCalculator
{
    public const string Revision = "explicit-incoming-order-level90-reference-v1";
    public const string Mnk100Revision = "actual-mnk100-explicit-incoming-reference-v1";
    public static IncomingDamageResult Calculate(IncomingDamageInput input) => CalculateProfile(input,90,400,1900,Revision);
    public static IncomingDamageResult CalculateMnk100(IncomingDamageInput input,CombatMnk100Context context)
    {
        var stats=context.Stats;
        if(!CombatMnk100Profile.Matches(context,context.Profile)||input.Target is not{} target||target.Level!=100||
            target.EntityId!=stats.EntityId||target.GameVersion!=context.Profile.GameVersion||target.PhysicalDefense!=stats.PhysicalDefense||
            target.MagicalDefense!=stats.MagicalDefense||target.Tenacity!=stats.Tenacity||target.TenacityApplies||
            input.OrderedStages is not{} stages||System.Linq.Enumerable.Any(stages,s=>s!=null&&s.Kind==IncomingDamageStageKind.Passive&&s.Numerator!=s.Denominator))
            return new(false,0,0,0,"Actual MNK100 incoming requires its independent matching equipment/stat context, non-tank TEN and explicit neutral innate passive.",Mnk100Revision,false,new Dictionary<string,decimal>());
        return CalculateProfile(input,100,420,2780,Mnk100Revision);
    }
    private static IncomingDamageResult CalculateProfile(IncomingDamageInput input,int level,int baseSub,int levelDiv,string revision)
    {
        var steps = new Dictionary<string, decimal>();
        IncomingDamageResult Reject(string reason) => new(false, 0, 0, 0, reason, revision, false, steps);
        if (!input.CompleteContext || string.IsNullOrWhiteSpace(input.OrderSource))
            return Reject("A complete, explicitly sourced incoming stage order is required; unknown modifiers cannot default to identity.");
        if (input.Base is not { ActionId: > 0, AmountBeforeTargetDefense: > 0 and <= 0xFFFFFF } basis ||
            string.IsNullOrWhiteSpace(basis.GameVersion) || string.IsNullOrWhiteSpace(basis.Source))
            return Reject("A source-backed pre-target-defense HP amount is required; potency and observed U amounts are not base damage.");
        var target = input.Target;
        if (target == null || target.EntityId is 0 or 0xE0000000 || target.GameObjectId == 0 || target.Level != level ||
            target.PhysicalDefense is < 0 or > 100000 || target.MagicalDefense is < 0 or > 100000 ||
            target.Tenacity < baseSub || target.Tenacity > 100000 || string.IsNullOrWhiteSpace(target.Source) || target.GameVersion != basis.GameVersion)
            return Reject($"Explicit level{level} target defense, magic defense, tenacity, applicability and identity are required.");
        if (!Enum.IsDefined(input.DamageType) || input.OrderedStages == null || input.OrderedStages.Count is < 6 or > 32 ||
            string.IsNullOrWhiteSpace(input.ShieldSource)) return Reject("Damage type, complete ordered factors and explicit shield context are required.");
        var defense = input.DamageType == IncomingDamageType.Physical ? target.PhysicalDefense : target.MagicalDefense;
        var defenseNumerator = Math.Max(0, 100 - (int)decimal.Floor(15m * defense / levelDiv));
        var tenacityNumerator = target.TenacityApplies ? 1000 - (int)decimal.Floor(200m * (target.Tenacity - baseSub) / levelDiv) : 1000;
        if (tenacityNumerator < 0) return Reject("The target tenacity is outside the supported incoming range.");
        var counts = new Dictionary<IncomingDamageStageKind, int>();
        decimal amount = basis.AmountBeforeTargetDefense;
        steps["baseBeforeTargetDefense"] = amount;
        steps["targetDefense"] = defense; steps["targetTenacity"] = target.Tenacity;
        steps["defenseFactorNumerator100"] = defenseNumerator; steps["tenacityFactorNumerator1000"] = tenacityNumerator;
        foreach (var stage in input.OrderedStages)
        {
            if (stage == null || !Enum.IsDefined(stage.Kind) || stage.Denominator is < 1 or > 1000000 ||
                stage.Numerator is < 0 or > 1000000 || string.IsNullOrWhiteSpace(stage.Source))
                return Reject("Every incoming stage requires a bounded rational factor and source.");
            counts[stage.Kind] = counts.GetValueOrDefault(stage.Kind) + 1;
            var ratio = (decimal)stage.Numerator / stage.Denominator;
            if (stage.Kind == IncomingDamageStageKind.Defense && (stage.Numerator != defenseNumerator || stage.Denominator != 100) ||
                stage.Kind == IncomingDamageStageKind.Tenacity && (stage.Numerator != tenacityNumerator || stage.Denominator != 1000))
                return Reject($"Defense/TEN factors do not match the explicit target profile and supported level{level} relationships.");
            if (stage.Kind == IncomingDamageStageKind.Variance ? ratio is < .95m or > 1.05m : ratio is < 0 or > 1)
                return Reject("An incoming factor is outside its supported domain; vulnerability/block/critical rules require a separate model.");
            amount = decimal.Floor(amount * stage.Numerator / stage.Denominator);
            steps[stage.Kind + ":" + counts[stage.Kind]] = amount;
        }
        foreach (var kind in new[] { IncomingDamageStageKind.Defense, IncomingDamageStageKind.Tenacity, IncomingDamageStageKind.Passive,
                     IncomingDamageStageKind.Variance, IncomingDamageStageKind.Split, IncomingDamageStageKind.Falloff })
            if (counts.GetValueOrDefault(kind) != 1) return Reject("Exactly one explicit " + kind + " stage is required, including identity factors.");
        if (!counts.ContainsKey(IncomingDamageStageKind.Mitigation))
            return Reject("At least one explicit mitigation stage is required, including a sourced identity when no mitigation applies.");
        var beforeShield = checked((uint)amount);
        var absorbed = Math.Min(beforeShield, input.ShieldAmount);
        steps["shieldAbsorbed"] = absorbed; steps["healthDamage"] = beforeShield - absorbed;
        return new(true, beforeShield, absorbed, beforeShield - absorbed,
            "Explicit ordered incoming reference; caller-provided base, target stats and order are not native calibration.", revision, false, steps);
    }
}
