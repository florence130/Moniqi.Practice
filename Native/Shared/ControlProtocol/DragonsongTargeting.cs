#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Moniqi.Control.Protocol
{
    // A command carries only the cells the host pinned. The desktop and the run validate
    // the same legal assignments. A missing group never replaces the scenario's own roll.
    public sealed class DragonsongTargetPlan
    {
        private readonly Dictionary<string, string[]> rows = new Dictionary<string, string[]>();
        private readonly Dictionary<string, int> pinned = new Dictionary<string, int>();
        internal void Pin(string id, int seat) => pinned[id] = (pinned.TryGetValue(id, out var mask) ? mask : 0) | (1 << seat);
        public bool IsPinned(string id, int seat) => pinned.TryGetValue(id, out var mask) && (mask & (1 << seat)) != 0;
        internal void Add(string id, string[] seats) => rows.Add(id, seats);
        public bool Has(string id) => rows.ContainsKey(id);
        public string Choice(string id, int seat) => rows.TryGetValue(id, out var row) ? row[seat] : null;
        public IEnumerable<int> Seats(string id, string choice) =>
            Enumerable.Range(0, 8).Where(seat => Choice(id, seat) == choice);
    }

    public static class DragonsongTargeting
    {
        public sealed class Row
        {
            public string Phase { get; }
            public string Id { get; }
            public string Title { get; }
            public string Hint { get; }
            public IReadOnlyDictionary<string, string> Choices { get; }
            private readonly int mask;
            internal Row(string phase, string id, string title, string hint, int seats, params string[] choices)
            {
                Phase = phase;
                Id = id;
                Title = title;
                Hint = hint;
                mask = seats;
                Choices = choices.Select(c => c.Split('=')).ToDictionary(c => c[0], c => c[1]);
            }
            public bool Allows(int seat) => seat >= 0 && seat < 8 && (mask & (1 << seat)) != 0;
            public bool Allows(int seat, string choice)
            {
                if (!Allows(seat) || string.IsNullOrEmpty(choice) || !Choices.ContainsKey(choice)) return false;
                if (Id != "p1.shape") return true;
                return seat < 2 ? choice == "cross" || choice == "square" :
                    seat < 4 ? choice == "cross" || choice == "triangle" : choice != "cross";
            }
        }

        private const int All = 255, Support = 15, NonTank = 252, Damage = 240;
        private static readonly int[] KnightPairs = { 3, 12, 3, Damage, 12, Damage, Damage, Damage };
        private static readonly string[] Mark = { "yes=点名", "no=不点" };
        private static readonly string[] Shapes = { "circle=圆", "cross=叉", "square=方", "triangle=三角" };
        private static readonly string[] Waves = { "1=第 1 轮", "2=第 2 轮", "3=第 3 轮", "4=第 4 轮" };
        private static readonly string[] Breath = { "fire=火线", "ice=冰线" };
        private static readonly string[] Afah = { "dark=黑龙", "light=白龙" };
        private static readonly string[] Towers = { "left=左前", "right=右前" };
        private static readonly string[] Dives = { "p4.dive1", "p4.dive2", "p4.dive3", "p4.dive4" };
        public static readonly IReadOnlyList<Row> Rows = Array.AsReadOnly(new[]
        {
            new Row("P1", "p1.shield", "盾连", "非坦 1 人，坦克仍需截线", NonTank, Mark),
            new Row("P1", "p1.blaze", "苍穹之火", "非坦 1 人分摊", NonTank, Mark),
            new Row("P1", "p1.slash", "多维斩", "两轮各 4 人", All, "1=第一轮", "2=第二轮"),
            new Row("P1", "p1.cone", "多维斩扇形", "各轮从当轮未中斩的 4 人中选 1 人", All, "1=第一轮", "2=第二轮", "no=不点"),
            new Row("P1", "p1.shape", "圣锁图形", "叉为坦奶，方为坦 D，三角为奶 D，圆为双 D", All, Shapes),
            new Row("P1.5", "p15.wing", "光翼诱导", "每轮 2 人，实际命中最近的两人", All, Waves),
            new Row("P2", "p2.strength", "一运", "非坦 3 跳跃、1 分摊、2 无标", NonTank, "leap=跳跃", "stack=分摊", "no=无标"),
            new Row("P2", "p2.bash", "一运冲锋初始线", "从无跳跃的 3 名非坦中选 2 人，双坦需实际截线", NonTank, "left=左骑士", "right=右骑士", "no=无线"),
            new Row("P2", "p2.sever", "二运双斩", "一斩、二斩各 1 人", All, "1=一斩", "2=二斩", "no=无标"),
            new Row("P2", "p2.meteor", "陨石", "同为坦奶或同为 D 的 2 人", All, Mark),
            new Row("P2", "p2.swing1", "大回旋 1", "面向 1 人", All, Mark),
            new Row("P2", "p2.swing2", "大回旋 2", "完整阶段的第二次面向", All, Mark),
            new Row("P3", "p3.order", "坠天编号", "一、二、三组各 3、2、3 人", All, "1=一组", "2=二组", "3=三组"),
            new Row("P3", "p3.arrow", "坠天方向", "1 或 2 组有箭头，每组各 1 前、1 后", All, "high=原地", "forward=前跳", "backward=后跳"),
            new Row("P3", "p3.tether", "灵魂连线", "非坦各 1 人接大龙、小龙初始线", NonTank, "boss=大龙", "drake=小龙", "no=无标"),
            new Row("P4", "p4.color", "初始连线", "红、蓝各 4 人", All, "red=红线", "blue=蓝线"),
            new Row("P4", Dives[0], "幻象冲 1", "按换线后坦奶持红线推算，点 2 人", Support, Mark),
            new Row("P4", Dives[1], "幻象冲 2", "首轮换入 D1 和 D2，点当前红线 2 人", 63, Mark),
            new Row("P4", Dives[2], "幻象冲 3", "第二轮换入 D3 和 D4，点当前红线 2 人", All, Mark),
            new Row("P4", Dives[3], "幻象冲 4", "第三轮换回首轮两人，实际按红线结算", All, Mark),
            new Row("P4.5", "p45.wing", "光翼诱导", "每轮 2 人，实际命中最近的两人", All, Waves),
            new Row("P5", "p5.wrath", "一运点名", "跳跃、两条冲锋线、绿点和苍天火液各 1 人，互不重复", All,
                "leap=跳跃", "line1=线 1", "line2=线 2", "green=绿点", "liquid=苍天火液", "no=无标"),
            new Row("P5", "p5.altar", "一运圣坛核爆", "跳跃、冲锋连线或绿点中 1 人，排除雷翼", All, Mark),
            new Row("P5", "p5.thunder", "一运雷翼", "全队 2 人，可与绿点重叠，不与圣坛核爆或苍天火液重叠", All, Mark),
            new Row("P5", "p5.doom", "二运死宣", "子言横排，死宣和无死宣各 4 人", All, "yes=死宣", "no=无死宣"),
            new Row("P5", "p5.shape", "二运圣锁", "默认最远两名死宣诱导圆。指定图形优先，无死宣为叉叉方三角", All, Shapes),
            new Row("P6", "p6.breath1", "第一次冰火线", "非坦各 3 人", NonTank, Breath),
            new Row("P6", "p6.vow", "首毒", "首毒 D → MT → ST → D1 / D2 → 另一近战，首毒 D1 时 D2 先接", Damage, Mark),
            new Row("P6", "p6.afah1", "第一次双龙分摊", "两名治疗各被一条龙点名，H1 组北、H2 组南", 12, Afah),
            new Row("P6", "p6.akh", "死亡轮回", "十字火期间 1 人带分摊", All, Mark),
            new Row("P6", "p6.flames", "十字火标记", "4 分散、2 分摊、2 无标", All, "spread=分散", "stack=分摊", "no=无标"),
            new Row("P6", "p6.afah2", "第二次双龙分摊", "两名治疗各被一条龙点名，与第一次独立", 12, Afah),
            new Row("P6", "p6.breath2", "第二次冰火线", "非坦各 3 人", NonTank, Breath),
            new Row("P7", "p7.trinity", "三位一体诱导", "非坦 6 人轮换，实际按距离和仇恨结算", NonTank,
                "1=第 1 位", "2=第 2 位", "3=第 3 位", "4=第 4 位", "5=第 5 位", "6=第 6 位"),
            new Row("P7", "p7.tower1", "死亡轮回 1", "以龙王为准，左右前各 3 人，双坦正后", NonTank, Towers),
            new Row("P7", "p7.tower2", "死亡轮回 2", "默认 116，六人左前，右前单坦减伤，正后单坦无敌。指定左右则本轮练 332", NonTank, Towers),
            new Row("P7", "p7.tower3", "死亡轮回 3", "默认 116，六人左前，双坦互换。指定左右则本轮练 332", NonTank, Towers),
            new Row("P7", "p7.swords", "终局处刑塔", "按左前、右前、正后分配。默认首轮 H1、H2、ST，次轮 D3、D4、MT，D1 和 D2 留场", All,
                "1=首轮左前", "2=首轮右前", "3=首轮正后", "4=次轮左前", "5=次轮右前", "6=次轮正后", "7=留场"),
        });

        private static readonly Dictionary<string, Row> ById = Rows.ToDictionary(r => r.Id);

        // Each template lists the legal outcomes for one seat per column. Coupled rows
        // share columns, so a partial choice can constrain a different row in the group.
        private sealed class Group
        {
            public readonly string[] Ids;
            public readonly string[][][] Templates;
            public Group(string ids, params string[][][] templates)
            {
                Ids = ids.Split(' ');
                Templates = templates;
            }
        }

        private static string[] Slots(string values) => values.Split(' ');
        private static Group Single(string id, string slots) => new Group(id, new[] { Slots(slots) });
        private static Group Marked(string id, int count, int size = 8) => new Group(id,
            new[] { Enumerable.Range(0, size).Select(i => i < count ? "yes" : "no").ToArray() });

        // Wrath has two independent spreads and two mutually exclusive fire baits.
        // The green dive bait is eligible for Altar Flare even after taking the marker.
        private static IEnumerable<string[][]> WrathTemplates()
        {
            var marks = Slots("leap line1 line2 green liquid no no no");
            var columns = Enumerable.Range(0, 8).ToArray();
            foreach (var altar in columns.Take(4))
            foreach (var first in columns.Where(i => i != altar && marks[i] != "liquid"))
            foreach (var second in columns.Where(i => i > first && i != altar && marks[i] != "liquid"))
                yield return new[]
                {
                    marks,
                    columns.Select(i => i == altar ? "yes" : "no").ToArray(),
                    columns.Select(i => i == first || i == second ? "yes" : "no").ToArray()
                };
        }

        private static readonly Group[] Groups =
        {
            Marked("p1.shield", 1, 6), Marked("p1.blaze", 1, 6),
            new Group("p1.slash p1.cone", new[] { Slots("1 1 1 1 2 2 2 2"), Slots("2 no no no 1 no no no") }),
            Single("p1.shape", "cross cross square square triangle triangle circle circle"),
            Single("p15.wing", "1 1 2 2 3 3 4 4"),
            new Group("p2.strength p2.bash", new[] { "left right no", "right no left", "no left right" }
                .Select(tethers => new[] { Slots("leap leap leap stack no no"), Slots("no no no " + tethers) }).ToArray()),
            Single("p2.sever", "1 2 no no no no no no"),
            Marked("p2.meteor", 2), Marked("p2.swing1", 1), Marked("p2.swing2", 1),
            new Group("p3.order p3.arrow", Enumerable.Range(1, 6).Select(mask => new[]
            {
                Slots("1 1 1 2 2 3 3 3"),
                Enumerable.Range(0, 3).SelectMany(i => (mask & (1 << i)) == 0
                    ? Enumerable.Repeat("high", i == 1 ? 2 : 3)
                    : Slots(i == 1 ? "forward backward" : "high forward backward")).ToArray()
            }).ToArray()),
            Single("p3.tether", "boss drake no no no no"),
            Single("p4.color", "red red red red blue blue blue blue"),
            Single("p45.wing", "1 1 2 2 3 3 4 4"),
            new Group("p5.wrath p5.altar p5.thunder", WrathTemplates().ToArray()),
            new Group("p5.doom p5.shape", new[] { Slots("yes yes yes yes no no no no"), Slots("circle circle square triangle cross cross square triangle") }),
            Single("p6.breath1", "fire fire fire ice ice ice"), Marked("p6.vow", 1, 4), Marked("p6.akh", 1),
            Single("p6.afah1", "dark light"), Single("p6.afah2", "dark light"),
            Single("p6.flames", "spread spread spread spread stack stack no no"),
            Single("p6.breath2", "fire fire fire ice ice ice"),
            Single("p7.trinity", "1 2 3 4 5 6"),
            Single("p7.tower1", "left left left right right right"),
            Single("p7.tower2", "left left left right right right"),
            Single("p7.tower3", "left left left right right right"),
            Single("p7.swords", "1 2 3 4 5 6 7 7")
        };

        public static bool TryCreate(DragonsongTarget[] pins, out DragonsongTargetPlan plan, out string error,
            Func<string, Func<int, int>> random = null)
        {
            plan = null;
            error = null;
            if (pins == null || pins.Length == 0) return true;
            var fixedRows = new Dictionary<string, string[]>();
            foreach (var pin in pins)
            {
                if (pin == null || pin.mechanic == null || !ById.TryGetValue(pin.mechanic, out var row))
                {
                    error = "龙诗点名包含未知机制，请重置后重新选择。";
                    return false;
                }
                if (!fixedRows.TryGetValue(row.Id, out var cells)) fixedRows.Add(row.Id, cells = new string[8]);
                if (!row.Allows(pin.seat, pin.choice) || cells[pin.seat] != null)
                {
                    error = $"{row.Phase} {row.Title} 的席位或选项无效，或重复指定了同一人。";
                    return false;
                }
                cells[pin.seat] = pin.choice;
            }
            var result = new DragonsongTargetPlan();
            foreach (var pin in pins) result.Pin(pin.mechanic, pin.seat);
            foreach (var group in Groups)
            {
                if (!group.Ids.Any(fixedRows.ContainsKey)) continue;
                var id = group.Ids[0];
                if (Assign(group, fixedRows, random?.Invoke(id), result)) continue;
                error = ById[id].Phase + " " + string.Join("、", group.Ids.Select(key => ById[key].Title)) +
                    " 的指定冲突。请检查人数和分组，或把部分席位改回随机。";
                return false;
            }
            if (Dives.Any(fixedRows.ContainsKey) && !AssignDives(fixedRows, random?.Invoke(Dives[0]), result))
            {
                error = "P4 幻象冲点名冲突。每轮需有 2 名当前红线，依次换入 D1/D2、D3/D4、首轮两人。";
                return false;
            }
            plan = result;
            return true;
        }

        private static T[] Shuffled<T>(IEnumerable<T> items, Func<int, int> next)
        {
            var values = items.ToArray();
            if (next == null) return values;
            for (var i = values.Length - 1; i > 0; i--)
            {
                var j = next(i + 1);
                (values[i], values[j]) = (values[j], values[i]);
            }
            return values;
        }

        private static bool Assign(Group group, Dictionary<string, string[]> pins, Func<int, int> next, DragonsongTargetPlan plan)
            => Assign(group.Ids.Select(id => ById[id]).ToArray(), group.Templates, pins, next, plan);

        internal static bool Assign(Row[] rows, string[][][] templates, Dictionary<string, string[]> pins,
            Func<int, int> next, DragonsongTargetPlan plan, int[] slotMasks = null)
        {
            var seats = Shuffled(Enumerable.Range(0, 8).Where(rows[0].Allows), next);
            var types = rows[0].Id == "p2.meteor" ? Shuffled(new[] { Support, Damage }, next) : new[] { All };
            foreach (var template in Shuffled(templates, next))
            foreach (var type in types)
            {
                var options = new int[8][];
                foreach (var seat in seats)
                    options[seat] = Shuffled(Enumerable.Range(0, seats.Length).Where(col =>
                    {
                        if (template[0][col] == "yes" && (type & (1 << seat)) == 0) return false;
                        if (rows[0].Id == "p1.shape" && (KnightPairs[col] & (1 << seat)) == 0) return false;
                        if (slotMasks != null && (slotMasks[col] & (1 << seat)) == 0) return false;
                        for (var i = 0; i < rows.Length; i++)
                        {
                            var choice = template[i][col];
                            if (!rows[i].Allows(seat, choice)) return false;
                            if (pins.TryGetValue(rows[i].Id, out var fixedRow) && fixedRow[seat] != null && fixedRow[seat] != choice) return false;
                        }
                        return true;
                    }), next);
                var owner = Enumerable.Repeat(-1, seats.Length).ToArray();
                bool Place(int seat, bool[] seen)
                {
                    foreach (var col in options[seat])
                    {
                        if (seen[col]) continue;
                        seen[col] = true;
                        if (owner[col] >= 0 && !Place(owner[col], seen)) continue;
                        owner[col] = seat;
                        return true;
                    }
                    return false;
                }
                if (!seats.All(seat => Place(seat, new bool[seats.Length]))) continue;
                for (var i = 0; i < rows.Length; i++)
                {
                    var cells = new string[8];
                    for (var col = 0; col < owner.Length; col++) cells[owner[col]] = template[i][col];
                    plan.Add(rows[i].Id, cells);
                }
                return true;
            }
            return false;
        }

        private static bool AssignDives(Dictionary<string, string[]> pins, Func<int, int> next, DragonsongTargetPlan plan)
        {
            var waves = new int[4];
            bool Pick(int wave, int red)
            {
                if (wave == 4) return true;
                pins.TryGetValue(Dives[wave], out var row);
                var pairs = from a in Enumerable.Range(0, 8) where (red & (1 << a)) != 0
                            from b in Enumerable.Range(a + 1, 7 - a) where (red & (1 << b)) != 0
                            select (1 << a) | (1 << b);
                foreach (var pair in Shuffled(pairs, next))
                {
                    if (row != null && Enumerable.Range(0, 8).Any(s => row[s] != null && (row[s] == "yes") != ((pair & (1 << s)) != 0))) continue;
                    waves[wave] = pair;
                    var incoming = wave == 0 ? 48 : wave == 1 ? 192 : waves[0];
                    if (Pick(wave + 1, (red ^ pair) | incoming)) return true;
                }
                return false;
            }
            if (!Pick(0, Support)) return false;
            for (var i = 0; i < waves.Length; i++)
                plan.Add(Dives[i], Enumerable.Range(0, 8).Select(s => (waves[i] & (1 << s)) != 0 ? "yes" : "no").ToArray());
            return true;
        }
    }
}
