using System;
using System.Collections.Generic;
using System.Globalization;

namespace AnoMech.Core.Combat;

public sealed class NpcComboPreview
{
    public bool Supported { get; }
    public string Reason { get; }
    public uint JobId { get; }
    public NpcOrdinaryAction Action { get; }
    public uint ActiveComboActionId { get; }
    public long Revision { get; }
    public double PreparedAt { get; }
    public IReadOnlyList<string> UnimplementedCompanionEffects { get; }
    internal object Owner { get; }
    internal int NextStep { get; }
    internal bool UsesDraconianFire { get; }

    internal NpcComboPreview(bool supported, string reason, uint jobId, NpcOrdinaryAction action,
        uint predecessor, long revision, double preparedAt, object owner, int nextStep, bool usesFire, string[] gaps)
    {
        Supported = supported; Reason = reason; JobId = jobId; Action = action;
        ActiveComboActionId = predecessor; Revision = revision; PreparedAt = preparedAt; Owner = owner;
        NextStep = nextStep; UsesDraconianFire = usesFire;
        UnimplementedCompanionEffects = Array.AsReadOnly(gaps);
    }
}

/// <summary>Successful-action combo state for an owned NPC/run. No native actions or companion effects are applied.</summary>
public sealed class NpcComboRotation
{
    public const string GameVersion = "2026.10.06.0000.0000";
    public const string Evidence = "Evidence/native-online/cn-npc-basic-combo-actions.json";
    public const string ComboTimeoutEvidence = "30-second reference policy; CN numerical combo timer not calibrated";
    public long Revision { get; private set; }
    public double ComboExpiresAt { get; private set; }
    public double DraconianFireExpiresAt { get; private set; }
    public double ComboWindowSeconds { get; }
    private readonly object owner = new();
    private uint boundJob;
    private uint lastAction;
    private int step;
    private double lastAppliedAt;

    public NpcComboRotation(double comboWindowSeconds = 30)
    {
        if (!double.IsFinite(comboWindowSeconds) || comboWindowSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(comboWindowSeconds));
        ComboWindowSeconds = comboWindowSeconds;
    }

    public NpcComboPreview Preview(uint jobId, int level, double elapsedSeconds, bool? targetFlank = null)
    {
        NpcComboPreview Reject(string reason) => new(false, reason, jobId,
            new(0, 0, DirectFormula.PhysicalDamage, 0, 2500, 58, 0, 0, "Unsupported combo preview"),
            0, Revision, elapsedSeconds, owner, 0, false, Array.Empty<string>());
        if (level != 90 || jobId is not (19 or 21 or 22)) return Reject("Only CN level90 PLD, WAR and DRG direct combo branches are reviewed.");
        if (boundJob != 0 && boundJob != jobId) return Reject("Combo state belongs to another job; reset before changing roster.");
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds < lastAppliedAt || elapsedSeconds < 0)
            return Reject("Invalid or reversed run clock.");
        var activeStep = elapsedSeconds < ComboExpiresAt ? step : 0;
        var fire = jobId == 22 && activeStep == 0 && elapsedSeconds < DraconianFireExpiresAt;
        var id = jobId switch
        {
            19 => activeStep switch { 1 => 15u, 2 => 3539u, _ => 9u },
            21 => activeStep switch { 1 => 37u, 2 => 42u, _ => 31u },
            _ => activeStep switch { 1 => 78u, 2 => 25771u, 3 => 3554u, 4 => 36952u, _ => fire ? 16479u : 75u }
        };
        if (id == 3554 && !targetFlank.HasValue) return Reject("Fang and Claw requires actual target flank determination.");
        var potency = Potency(id, targetFlank == true);
        var predecessor = activeStep == 0 ? 0 : lastAction;
        var next = activeStep + 1;
        if (jobId == 22 ? next == 5 : next == 3) next = 0;
        return new(true, "Direct component only; no burst, damage-over-time, resource or companion-status simulation.", jobId,
            new(id, potency, DirectFormula.PhysicalDamage, 0, 2500, 58, 0, 0,
                "CN level90 selected direct combo component; Range=-1 requires native range evidence"),
            predecessor, Revision, elapsedSeconds, owner, next, fire, Gaps(id));
    }

    public bool Commit(NpcComboPreview preview, double actualAppliedAt)
    {
        if (!ReferenceEquals(preview.Owner, owner) || !preview.Supported || preview.Revision != Revision
            || (boundJob != 0 && boundJob != preview.JobId) || !double.IsFinite(actualAppliedAt)
            || actualAppliedAt < preview.PreparedAt || preview.PreparedAt < lastAppliedAt) return false;
        // The selected action snapshots at preparation; projectile travel must not invalidate its combo.
        boundJob = preview.JobId;
        step = preview.NextStep;
        lastAction = preview.Action.ActionId;
        lastAppliedAt = actualAppliedAt;
        ComboExpiresAt = step == 0 ? 0 : actualAppliedAt + ComboWindowSeconds;
        if (preview.UsesDraconianFire) DraconianFireExpiresAt = 0;
        if (lastAction == 36952) DraconianFireExpiresAt = actualAppliedAt + 30;
        Revision++;
        return true;
    }

    public void Reset()
    {
        Revision++; boundJob = lastAction = 0; step = 0;
        lastAppliedAt = ComboExpiresAt = DraconianFireExpiresAt = 0;
    }

    public static bool TryGetSpec(NpcComboPreview preview, out CombatActionSpec? spec)
    {
        spec = null;
        if (!preview.Supported || !Rows.TryGetValue(preview.Action.ActionId, out var row)) return false;
        var gaps = new List<string>(preview.UnimplementedCompanionEffects)
        {
            "NPC-only level90 selected direct component; native job resources/statuses and complete job rotation unsupported.",
            ComboTimeoutEvidence
        };
        spec = new(preview.Action.ActionId, row.Name,
            new[] { new CombatEffectSpec(CombatEffectKind.Damage, preview.Action.Potency.ToString(CultureInfo.InvariantCulture),
                CombatDataConfidence.ClientDescription,
                new(GameVersion, "ActionTransient", preview.Action.ActionId, "Description/level90 selected combo and positional branch", row.Description),
                preview.ActiveComboActionId == 0 ? null : preview.ActiveComboActionId) },
            -1, 1, 0, false, false, true, preview.ActiveComboActionId, false, gaps.ToArray());
        return true;
    }

    private static int Potency(uint id, bool flank) => id switch
    {
        9 or 31 => 200, 15 or 37 => 300, 3539 or 25771 or 36952 => 400,
        42 => 440, 75 => 230, 78 or 16479 => 280, 3554 => flank ? 300 : 260,
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    private static string[] Gaps(uint id) => id switch
    {
        37 => new[] { "Combo Beast Gauge +10 is not applied." },
        42 => new[] { "Combo self-heal potency250 and Beast Gauge +20 are not applied." },
        15 => new[] { "Combo self-MP restoration is not applied; CN description does not specify its amount." },
        3539 => new[] { "Atonement Ready30s and Divine Might30s are not applied." },
        36952 => new[] { "Draconian Fire30s is tracked for starter selection only; native status is not applied." },
        16479 => new[] { "Firstminds Focus gauge is not applied; adjusted starter is selected from internal Draconian Fire state." },
        _ => Array.Empty<string>()
    };

    private sealed record Row(string Name, string Description);
    private static readonly Dictionary<uint, Row> Rows = new()
    {
        [9] = new("先锋剑", "对目标发动物理攻击　<colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==19],<if([gnum72>=94],220,<if([gnum68==19],<if([gnum72>=84],200,150)>,150)>)>,<if([gnum68==19],<if([gnum72>=84],200,150)>,150)>)>"),
        [15] = new("暴乱剑", "对目标发动物理攻击　<colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==19],<if([gnum72>=94],170,<if([gnum68==19],<if([gnum72>=84],140,100)>,100)>)>,<if([gnum68==19],<if([gnum72>=84],140,100)>,100)>)><br><colortype(504)><edgecolortype(505)>连击条件：<edgecolortype(0)><colortype(0)>先锋剑　<colortype(504)><edgecolortype(505)>连击中威力：<edgecolortype(0)><colortype(0)><if([gnum68==19],<if([gnum72>=94],330,<if([gnum68==19],<if([gnum72>=84],300,260)>,260)>)>,<if([gnum68==19],<if([gnum72>=84],300,260)>,260)>)><if([gnum68==19],<if([gnum72>=58],<br><colortype(504)><edgecolortype(505)>连击成功：<edgecolortype(0)><colortype(0)>恢复自身魔力,)>,)>"),
        [31] = new("重劈", "对目标发动物理攻击　<colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==21],<if([gnum72>=94],240,<if([gnum68==21],<if([gnum72>=84],200,150)>,150)>)>,<if([gnum68==21],<if([gnum72>=84],200,150)>,150)>)>"),
        [37] = new("凶残裂", "对目标发动物理攻击　<colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==21],<if([gnum72>=94],190,<if([gnum68==21],<if([gnum72>=84],150,100)>,100)>)>,<if([gnum68==21],<if([gnum72>=84],150,100)>,100)>)><br><colortype(504)><edgecolortype(505)>连击条件：<edgecolortype(0)><colortype(0)>重劈　<colortype(504)><edgecolortype(505)>连击中威力：<edgecolortype(0)><colortype(0)><if([gnum68==21],<if([gnum72>=94],340,<if([gnum68==21],<if([gnum72>=84],300,250)>,250)>)>,<if([gnum68==21],<if([gnum72>=84],300,250)>,250)>)><if([gnum72>=30],<if([gnum68==21],<if([gnum68==21],<if([gnum72>=35],<br><colortype(504)><edgecolortype(505)>连击成功：<edgecolortype(0)><colortype(0)>获得10点<colortype(500)><edgecolortype(501)>兽魂<edgecolortype(0)><colortype(0)>,)>,)>,)>,)>"),
        [42] = new("暴风斩", "对目标发动物理攻击　<colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==21],<if([gnum72>=94],220,<if([gnum68==21],<if([gnum72>=84],160,100)>,100)>)>,<if([gnum68==21],<if([gnum72>=84],160,100)>,100)>)><br><colortype(504)><edgecolortype(505)>连击条件：<edgecolortype(0)><colortype(0)>凶残裂　<colortype(504)><edgecolortype(505)>连击中威力：<edgecolortype(0)><colortype(0)><if([gnum68==21],<if([gnum72>=94],500,<if([gnum68==21],<if([gnum72>=84],440,380)>,380)>)>,<if([gnum68==21],<if([gnum72>=84],440,380)>,380)>)><br><colortype(504)><edgecolortype(505)>连击成功：<edgecolortype(0)><colortype(0)>恢复自身体力　<colortype(504)><edgecolortype(505)>恢复力：<edgecolortype(0)><colortype(0)>250<if([gnum68==21],<if([gnum72>=35],<br><colortype(504)><edgecolortype(505)>连击成功：<edgecolortype(0)><colortype(0)>获得20点<colortype(500)><edgecolortype(501)>兽魂<edgecolortype(0)><colortype(0)>,)>,)>"),
        [75] = new("精准刺", "对目标发动物理攻击　<colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=76],230,170)>,170)>"),
        [78] = new("贯通刺", "对目标发动物理攻击　<colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=76],130,100)>,100)><br><colortype(504)><edgecolortype(505)>连击条件：<edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=76],精准刺或龙眼雷电,精准刺)>,精准刺)><br><colortype(504)><edgecolortype(505)>连击中威力：<edgecolortype(0)><colortype(0)><edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=76],280,250)>,250)>"),
        [3539] = new("王权剑", "对目标发动物理攻击　<colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==19],<if([gnum72>=94],200,<if([gnum68==19],<if([gnum72>=84],140,100)>,100)>)>,<if([gnum68==19],<if([gnum72>=84],140,100)>,100)>)><br><colortype(504)><edgecolortype(505)>连击条件：<edgecolortype(0)><colortype(0)>暴乱剑　<colortype(504)><edgecolortype(505)>连击中威力：<edgecolortype(0)><colortype(0)><if([gnum68==19],<if([gnum72>=94],460,<if([gnum68==19],<if([gnum72>=84],400,360)>,360)>)>,<if([gnum68==19],<if([gnum72>=84],400,360)>,360)>)><if([gnum68==19],<if([gnum72>=76],<br><colortype(504)><edgecolortype(505)>连击成功：<edgecolortype(0)><colortype(0)><colortype(500)><edgecolortype(501)>赎罪剑预备<edgecolortype(0)><colortype(0)><br><colortype(504)><edgecolortype(505)>持续时间：<edgecolortype(0)><colortype(0)>30秒,)>,)><if([gnum68==19],<if([gnum72>=64],<br><colortype(504)><edgecolortype(505)>连击成功：<edgecolortype(0)><colortype(0)><colortype(500)><edgecolortype(501)>神圣魔法效果提高<edgecolortype(0)><colortype(0)><br><colortype(504)><edgecolortype(505)>持续时间：<edgecolortype(0)><colortype(0)>30秒<br><colortype(504)><edgecolortype(505)>神圣魔法效果提高效果：<edgecolortype(0)><colortype(0)>下次发动圣灵<if([gnum68==19],<if([gnum72>=72],或圣环,)>,)>不需要咏唱时间，同时威力提高,)>,)>"),
        [3554] = new("龙牙龙爪", "对目标发动物理攻击　<colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=94],140,100)>,100)><br><colortype(504)><edgecolortype(505)>侧面攻击威力：<edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=94],180,140)>,140)><br><colortype(504)><edgecolortype(505)>连击条件：<edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=86],苍穹刺,直刺)>,直刺)>　<colortype(504)><edgecolortype(505)>连击中威力：<edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=94],300,260)>,260)><br><colortype(504)><edgecolortype(505)>连击中侧面攻击威力：<edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=94],340,300)>,300)>"),
        [16479] = new("龙眼雷电", "对目标发动物理攻击　<colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=94],320,280)>,280)><br><if([gnum68==22],<if([gnum72>=90],<colortype(504)><edgecolortype(505)>追加效果：<edgecolortype(0)><colortype(0)><colortype(500)><edgecolortype(501)>天龙眼<edgecolortype(0)><colortype(0)><br>,)>,)><colortype(504)><edgecolortype(505)>发动条件：<edgecolortype(0)><colortype(0)><colortype(500)><edgecolortype(501)>龙眼<edgecolortype(0)><colortype(0)>状态中<br><br><colortype(506)><edgecolortype(507)>※该技能无法设置到热键栏<br>　满足发动条件后，精准刺变为龙眼雷电<edgecolortype(0)><colortype(0)>"),
        [25771] = new("苍穹刺", "对目标发动物理攻击　<colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=94],160,100)>,100)><br><colortype(504)><edgecolortype(505)>连击条件：<edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=96],前冲刺,贯通刺)>,贯通刺)>　<colortype(504)><edgecolortype(505)>连击中威力：<edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=94],460,400)>,400)>"),
        [36952] = new("云蒸龙变", "对目标发动物理攻击　<colortype(504)><edgecolortype(505)>威力：<edgecolortype(0)><colortype(0)><if([gnum68==22],<if([gnum72>=94],460,<if([gnum68==22],<if([gnum72>=86],400,380)>,380)>)>,<if([gnum68==22],<if([gnum72>=86],400,380)>,380)>)><br><colortype(504)><edgecolortype(505)>连击条件：<edgecolortype(0)><colortype(0)>龙尾大回旋或龙牙龙爪<br><if([gnum68==22],<if([gnum72>=76],<colortype(504)><edgecolortype(505)>连击成功：<edgecolortype(0)><colortype(0)><colortype(500)><edgecolortype(501)>龙眼<edgecolortype(0)><colortype(0)><br><colortype(504)><edgecolortype(505)>持续时间：<edgecolortype(0)><colortype(0)>30秒<br>,)>,)><colortype(504)><edgecolortype(505)>发动条件：<edgecolortype(0)><colortype(0)>龙尾大回旋或龙牙龙爪连击成功<br><br><colortype(506)><edgecolortype(507)>※该技能无法设置到热键栏<br>　满足发动条件后，龙尾大回旋或龙牙龙爪变为云蒸龙变<edgecolortype(0)><colortype(0)>"),
    };
}
