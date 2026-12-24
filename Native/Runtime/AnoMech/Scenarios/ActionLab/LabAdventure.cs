using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat.ActionCombat;

namespace AnoMech.Scenarios.ActionLab;

internal enum LabBlessing { Rabbit, Fate, Fishing, Veteran, Blood, Gale, Edge }
internal enum LabChoice { Pick, Refresh, Fate, Defer, Reveal, Keep, Replace, Continue }
internal enum LabFamily { Attack, Recovery, Guard }

internal sealed record LabRelic(ushort Status, LabFamily Family, string Name, string Effect, float Duration);
internal sealed record LabOpening(LabBlessing Blessing, string Name, string Effect, uint Action = 0);
internal sealed record LabSpawn(uint Enemy, float X, float Z, uint Health, float? First = null);
internal sealed record LabEncounter(string Title, string Hint, LabSpawn[] Enemies);

// One instance per pull. The reward screen can only commit an offer from this
// instance, and a new encounter cannot start until its free pick is resolved.
internal sealed class LabAdventure(Rng rng, byte job)
{
    internal const int RefreshPrice = 3, ExtraPrice = 20;
    private static readonly LabEncounter[] Encounters =
    [
        new("双骑追击", "两名骑士先后出手。引到一侧，再用范围技一起打。", [
            new(LabOpponent.Knight, 0, 0, 225_000), new(LabOpponent.Knight, 0, -6, 225_000, 2.75f)]),
        new("远近夹击", "骑士会追击，石像会在脚下落焰。保持移动，找机会处理石像。", [
            new(LabOpponent.Knight, -1, 0, 300_000), new(LabOpponent.Stone, 3, -7, 240_000)]),
        new("精英骑士", "骑士起手更快。看准直刺和扇斩的读条，留一次闪步应对震地。", [
            new(LabOpponent.Knight, 0, 0, 550_000, .35f)]),
        new("终局围攻", "石像会更早施法。拉开两道攻击的落点，集中火力逐个击破。", [
            new(LabOpponent.Knight, -1.5f, 0, 705_000), new(LabOpponent.Stone, 2.5f, -7, 260_000, 1.85f)])
    ];
    internal static int Rounds => Encounters.Length;
    internal static LabEncounter Encounter(int round) => Encounters[round - 1];
    internal int NextRound => Rewarding ? Round + 1 : Round;
    internal LabEncounter Upcoming => Encounter(NextRound);
    internal string JobName { get; } = job switch { 22 => "龙骑士", 23 => "吟游诗人", 32 => "暗黑骑士", _ => throw new ArgumentOutOfRangeException(nameof(job)) };
    internal readonly LabOpening[] Openings =
    [
        new(LabBlessing.Rabbit, "幸福兔祝福", "代币收益 +10%，每次结算多得 1 枚。\n选遗物时能翻出另一件，二选一保留。\n每件限翻一次，本局共 2 次。"),
        new(LabBlessing.Fate, "命运抽卡", "首胜可放弃常规三选一，改拿两件遗物。\n一件提前展示，另一件领取后揭晓。"),
        new(LabBlessing.Fishing, "以小钓大", "首件遗物可暂存，下一战暂不生效。\n获胜后取回，再得一件同类遗物。\n常规奖励照领。"),
        new(LabBlessing.Veteran, "身经百战", job switch
        {
            22 => "每场开始获得 10 秒「天龙眼」。\n第 5 格可直接使用「天龙点睛」。",
            32 => "每场开始获得 15 秒「暗技」。\n第 3 格「暗影使者」下次不消耗生命。",
            23 => "每场开始获得 10 秒「诗心」。\n第 1 格可直接使用「完美音调」。",
            _ => throw new ArgumentOutOfRangeException(nameof(job))
        }),
        new(LabBlessing.Blood, "嗜血本能", "「文理浴血」持续 45 秒。\n按直接攻击实际伤害的 25% 回复生命。\n复唱 60 秒。", ActionLoadout.Bloodbath),
        new(LabBlessing.Gale, "疾风突袭", "「踢击」突进至 15 米内目标，沿途攻击。\n命中后伤害 +10%，最多 3 层。\n持续 40 秒，复唱 30 秒。", ActionLoadout.Kick),
        new(LabBlessing.Edge, "背水一战", $"「文理双刃剑」每层物理伤害 +{AdventureBalance.EdgePercent}%，最多 16 层。每 3 秒按当前层数扣除生命，每层 360 点，随后叠一层。\n持续 48 秒，复唱 90 秒。扣血可致死。", ActionLoadout.DoubleEdge)
    ];

    // Each relic is an existing status reapplied at the start of each remaining battle.
    private static readonly LabRelic[] Pool =
    [
        new(1646, LabFamily.Attack, "文理勇气", "本场直接攻击伤害提高 15%。", 0),
        new(4251, LabFamily.Attack, "战斗之铃", "受到敌人伤害后，直接攻击伤害提高 5%，最多 8 层，持续 30 秒。", 0),
        new(2326, LabFamily.Attack, "背水境地", "本场直接攻击伤害提高 35%，受到的治疗减少 30%。", 0),
        new(2323, LabFamily.Recovery, "吸血鬼的药", "本场直接攻击伤害提高 5%，按实际伤害的 10% 回复生命。", 0),
        new(4257, LabFamily.Recovery, "休憩之铃", "被敌人打掉生命时，回复最大生命的 4%。", 0),
        new(158, LabFamily.Recovery, "再生", "每场开始后的 30 秒内，每 3 秒回复最大生命的 4%。", 30),
        new(1191, LabFamily.Guard, "铁壁", "每场开始后的 12 秒内，受到的敌人伤害减少 50%。", 12),
        new(3188, LabFamily.Guard, "忠义之盾", "本场受到的敌人伤害减少 15%。", 0),
        new(3031, LabFamily.Guard, "原初的血烟", "每场开始获得最大生命 20% 的护盾，持续 30 秒。", 30)
    ];

    private readonly List<LabRelic> owned = [], offers = [], gained = [];
    internal IReadOnlyList<LabRelic> Owned => owned;
    internal IReadOnlyList<LabRelic> Offers => offers;
    internal IReadOnlyList<LabRelic> Gained => gained;
    internal LabOpening? Opening { get; private set; }
    internal LabRelic? Pending { get; private set; }
    internal LabRelic? Alternative { get; private set; }
    internal LabRelic? Deferred { get; private set; }
    internal LabRelic? Preview { get; private set; }
    internal int Round { get; private set; } = 1;
    internal int Tokens { get; private set; }
    internal int Reveals { get; private set; }
    internal int Payout => Opening?.Blessing == LabBlessing.Rabbit ? 11 : 10;
    internal bool Rewarding { get; private set; }
    internal bool Picked { get; private set; }
    internal bool CanDefer => Opening?.Blessing == LabBlessing.Fishing && Round == 1 && !Picked && Pending != null;
    internal bool CanReveal => Reveals > 0 && Pending != null && Alternative == null &&
        Pool.Any(r => !owned.Contains(r) && !offers.Contains(r) && r != Pending);
    internal bool CanRefresh => Rewarding && !Picked && Pending == null && Tokens >= RefreshPrice;
    internal bool CanBuy => Rewarding && Picked && Tokens >= ExtraPrice && offers.Count > 0 && Pending == null;
    internal bool CanContinue => Rewarding && Picked && Pending == null;

    internal bool Choose(LabBlessing blessing)
    {
        if (Opening != null || Array.Find(Openings, o => o.Blessing == blessing) is not { } opening) return false;
        Opening = opening;
        Reveals = blessing == LabBlessing.Rabbit ? 2 : 0;
        return true;
    }

    private LabRelic[] Draw(int count, Func<LabRelic, bool> filter) =>
        rng.Shuffle(Pool.Where(r => !owned.Contains(r) && filter(r))).Take(count).ToArray();

    private void Receive(LabRelic relic)
    {
        owned.Add(relic);
        gained.Add(relic);
        offers.Remove(relic);
    }

    internal bool Victory()
    {
        if (Opening == null || Rewarding || Round >= Rounds) return false;
        Rewarding = true;
        Picked = false;
        Tokens += Payout;
        gained.Clear();
        if (Deferred is { } bait)
        {
            Receive(bait);
            Receive(Draw(1, r => r.Family == bait.Family).Single());
            Deferred = null;
        }
        offers.AddRange(Draw(3, _ => true));
        if (Round == 1 && Opening.Blessing == LabBlessing.Fate)
            Preview = Draw(1, r => !offers.Contains(r)).Single();
        return true;
    }

    internal bool Decide(LabChoice choice, LabRelic? relic = null)
    {
        if (!Rewarding) return false;
        switch (choice)
        {
            case LabChoice.Refresh when CanRefresh:
                var fresh = Draw(3, r => !offers.Contains(r) && r != Preview);
                if (fresh.Length == 0) return false;
                // A late draw can have fewer than three unseen entries left.
                offers.RemoveRange(0, fresh.Length);
                offers.AddRange(fresh);
                Tokens -= RefreshPrice;
                return true;
            case LabChoice.Fate when Preview != null && !Picked && Pending == null:
                Receive(Preview);
                Receive(Draw(1, _ => true).Single());
                Preview = null;
                offers.Clear();
                Picked = true;
                return true;
            case LabChoice.Pick when Pending == null && relic != null && offers.Contains(relic) && (!Picked || CanBuy):
                if (Picked) Tokens -= ExtraPrice;
                Preview = null;
                Pending = relic;
                offers.Remove(relic);
                if (CanDefer || CanReveal) return true;
                break;
            case LabChoice.Defer when CanDefer:
                Deferred = Pending;
                Pending = null;
                Picked = true;
                return true;
            case LabChoice.Reveal when CanReveal:
                Alternative = Draw(1, r => !offers.Contains(r) && r != Pending).Single();
                Reveals--;
                return true;
            case LabChoice.Replace when Alternative != null:
                Pending = Alternative;
                break;
            case LabChoice.Keep when Pending != null:
                break;
            case LabChoice.Continue when CanContinue:
                Rewarding = false;
                offers.Clear();
                Round++;
                return true;
            default: return false;
        }
        Receive(Pending!);
        Pending = Alternative = null;
        Picked = true;
        return true;
    }
}
