#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Row = Moniqi.Control.Protocol.DragonsongTargeting.Row;

namespace Moniqi.Control.Protocol
{
    // The desktop and the host solve the same eight-seat constraints. Only explicitly
    // requested groups use the solver. Other rolls stay with the original mechanic.
    public static class FruTargeting
    {
        private const int All = 255, Support = 15, Damage = 240;
        private static readonly int[] Seats = Enumerable.Range(0, 8).ToArray();
        private static readonly int[] Exact = Seats.Select(s => 1 << s).ToArray();
        private static readonly int[] Roles = { Support, Support, Support, Support, Damage, Damage, Damage, Damage };
        private static readonly string[] Mark = { "yes=点名", "no=不点" };
        private static readonly string[] Split = { "yes=分摊点名", "no=搭档点名", "spread=八人分散" };
        private static string[] Cells(string row) => row.Split(' ');
        private static string[] Marked(params int[] selected) => Seats.Select(s => selected.Contains(s) ? "yes" : "no").ToArray();
        private static readonly string[][][] PairOrSpread =
        {
            new[] { Marked(0, 1, 2, 3) }, new[] { Marked(4, 5, 6, 7) }, new[] { Enumerable.Repeat("spread", 8).ToArray() }
        };

        public static readonly IReadOnlyList<Row> Rows = Array.AsReadOnly(Catalog().ToArray());
        private static readonly Dictionary<string, Row> ById = Rows.ToDictionary(row => row.Id);

        private static IEnumerable<Row> Catalog()
        {
            const string pairHint = "分摊时统一点坦奶或 DPS。指定分散时全队分散。";
            yield return new Row("P1", "fru.cyclone1", "气旋破 · 第一次", pairHint, All, Split);
            yield return new Row("P1", "fru.sky", "乐园绝技", "分摊点双坦或双奶，也可指定八人分散。", Support, "yes=分摊点名", "no=另一组点名", "spread=八人分散");
            yield return new Row("P1", "fru.cyclone2", "气旋破 · 第二次", pairHint, All, Split);
            yield return new Row("P1", "fru.bound", "束缚之囚", "全队 2 人连线，按席位优先级分南北。", All, Mark);
            yield return new Row("P1", "fru.fall", "堕罪之囚 · 连线顺序", "依次点 4 名不同队员，火雷属性仍按种子决定。", All,
                "1=第一根", "2=第二根", "3=第三根", "4=第四根", "no=无线");
            yield return new Row("P2", "fru.stone", "钻石星尘 · 冰石", "统一点坦奶或 DPS 四人。", All, Mark);
            yield return new Row("P2", "fru.mirror", "镜中奇遇 · 强放逐", pairHint, All, Split);
            yield return new Row("P2", "fru.ray", "神圣射线", "从存活队员中选 1 人直线分摊。", All, Mark);
            yield return new Row("P2", "fru.hammer", "光之暴走 · 光锤", "2 人引导光锤，另 6 人连线踩塔。", All, "yes=光锤", "no=连线");
            yield return new Row("P2", "fru.weight", "光之暴走 · 强光", "点连线环上相邻的 2 人，不与光锤重叠。", All, Mark);
            yield return new Row("P2", "fru.steeped", "光之暴走 · 初始光层", "4 人自带一层，光锤的附加层另算。", All, "yes=有光层", "no=无光层");
            yield return new Row("P2", "fru.banish", "光之暴走 · 强放逐", pairHint, All, Split);
            yield return new Row("P3", "fru.fire", "时间压缩·绝 · 冰火", "冰替代一名坦奶的短火或一名 DPS 的长火。两组各 1 人中火。", All,
                "short=短火", "medium=中火", "long=长火", "ice=冰");
            yield return new Row("P3", "fru.darkness", "时间压缩·绝 · 黑暗分摊", "三轮各 1 人，不能重复，也不能与本人冰火轮次重叠。", All,
                "1=第一轮", "2=第二轮", "3=第三轮", "no=不点");
            yield return new Row("P3", "fru.shell", "时间压缩后 · 破盾一击", "点 1 人，全队集合分摊。", All, Mark);
            yield return new Row("P3", "fru.water", "启示录 · 暗水", "短、中、长和无水各 2 人。", All, "1=短水", "2=中水", "3=长水", "0=无水");
            yield return new Row("P3", "fru.spirit3", "启示录 · 碎灵一击", "全队 1 人。", All, Mark);
            yield return new Row("P4", "fru.links", "光暗龙诗 · 连线", "连线组为 1 坦、1 奶、2 名 DPS。", All, "yes=连线", "no=无线");
            yield return new Row("P4", "fru.linkwater", "光暗龙诗 · 暗水", "连线和无线各 1 人。", All, Mark);
            yield return new Row("P4", "fru.spirit4", "光暗龙诗 · 碎灵一击", "全队 1 人。", All, Mark);
            yield return new Row("P4", "fru.crystal", "时间结晶 · 红蓝爪", "红风、红冰各 2 人，蓝色四种各 1 人。", All,
                "RedAero=红风", "RedIce=红冰", "BlueEruption=蓝火", "BlueIce=蓝冰", "BlueDarkness=蓝分摊", "BlueWater=蓝水");
            yield return new Row("P4", "fru.quietus", "时间结晶 · 三人点名", "全队 3 人。", All, Mark);
            yield return new Row("P4", "fru.spiritCT", "时间结晶 · 碎灵一击", "全队 1 人。", All, Mark);
            for (int i = 1; i <= 3; ++i)
                yield return new Row("P5", "fru.akh" + i, $"光尘之剑 · 第 {i} 次死亡轮回", "两组各 1 人。MT、H1、D1、D3 为一组，实际按首领两侧站位选人。", All, Mark);
            for (int wing = 1; wing <= 2; ++wing)
                for (int round = 1; round <= 4; ++round)
                    yield return new Row("P5", $"fru.aim{wing}.{round}", $"翅膀 {wing} · 第 {round} 轮光暗直线", "首领两侧各选 1 人瞄准。同侧时优先满足可用点名，实际站位决定承伤。", All, Mark);
        }

        public static bool TryCreate(DragonsongTarget[] pins, out DragonsongTargetPlan plan, out string error,
            Func<string, Func<int, int>> random = null)
        {
            plan = null;
            error = null;
            if (pins == null || pins.Length == 0) return true;
            var fixedRows = new Dictionary<string, string[]>();
            var result = new DragonsongTargetPlan();
            foreach (var pin in pins)
            {
                if (pin?.mechanic == null || !ById.TryGetValue(pin.mechanic, out var row))
                {
                    error = "伊甸点名包含未知机制，请重置后重新选择。";
                    return false;
                }
                if (!fixedRows.TryGetValue(row.Id, out var cells)) fixedRows.Add(row.Id, cells = new string[8]);
                if (!row.Allows(pin.seat, pin.choice) || cells[pin.seat] != null)
                {
                    error = $"{row.Phase} {row.Title} 的席位或选项无效，或重复指定了同一人。";
                    return false;
                }
                cells[pin.seat] = pin.choice;
                result.Pin(pin.mechanic, pin.seat);
            }
            foreach (var row in Rows)
            {
                if (!fixedRows.ContainsKey(row.Id) || result.Has(row.Id)) continue;
                var group = row.Id;
                int[] masks = null;
                string[][][] templates;
                switch (row.Id)
                {
                    case "fru.cyclone1": case "fru.cyclone2": case "fru.mirror": case "fru.banish":
                        masks = Roles; templates = PairOrSpread; break;
                    case "fru.sky":
                        masks = new[] { 3, 3, 12, 12 };
                        templates = new[] { "yes yes no no", "no no yes yes", "spread spread spread spread" }.Select(s => new[] { Cells(s) }).ToArray();
                        break;
                    case "fru.stone": masks = Roles; templates = PairOrSpread.Take(2).ToArray(); break;
                    case "fru.fall": templates = new[] { new[] { Cells("1 2 3 4 no no no no") } }; break;
                    case "fru.hammer": case "fru.weight":
                        group = "fru.hammer fru.weight"; masks = Exact; templates = LightAssignments; break;
                    case "fru.fire": case "fru.darkness":
                        group = "fru.fire fru.darkness"; masks = Roles; templates = RelativityAssignments; break;
                    case "fru.water": templates = new[] { new[] { Cells("0 0 1 1 2 2 3 3") } }; break;
                    case "fru.links": case "fru.linkwater":
                        group = "fru.links fru.linkwater"; masks = new[] { 3, 12, Damage, Damage, 3, 12, Damage, Damage };
                        templates = LinkAssignments; break;
                    case "fru.crystal":
                        templates = new[] { new[] { Cells("RedAero RedAero RedIce RedIce BlueEruption BlueIce BlueDarkness BlueWater") } };
                        break;
                    default:
                        if (row.Id.StartsWith("fru.akh", StringComparison.Ordinal))
                            masks = new[] { 85, 170, 85, 170, 85, 170, 85, 170 };
                        int count = row.Id == "fru.steeped" ? 4 : row.Id == "fru.quietus" ? 3 :
                            row.Id == "fru.bound" || row.Phase == "P5" ? 2 : 1;
                        templates = new[] { new[] { Marked(Seats.Take(count).ToArray()) } };
                        break;
                }
                var rows = group.Split(' ').Select(key => ById[key]).ToArray();
                if (DragonsongTargeting.Assign(rows, templates, fixedRows, random?.Invoke(rows[0].Id), result, masks)) continue;
                error = row.Phase + " " + string.Join("、", rows.Select(r => r.Title)) + " 点名冲突，请检查人数、分组或改回随机。";
                return false;
            }
            plan = result;
            return true;
        }

        // Both the mechanic and the editor use the same north/south crossing priority.
        internal static int[] LightLoop(int first, int second)
        {
            var north = Seats.Where(s => s < 4 && s != first && s != second).ToList();
            var south = Seats.Where(s => s >= 4 && s != first && s != second).ToList();
            if (north.Count == 4) { south.Add(north[3]); north.RemoveAt(3); }
            if (south.Count == 4) { north.Add(south[3]); south.RemoveAt(3); }
            south.Reverse();
            return north.Concat(south).ToArray();
        }

        private static readonly string[][][] LightAssignments = (from a in Seats from b in Seats where a < b
            let loop = LightLoop(a, b) from i in Enumerable.Range(0, 6)
            select new[] { Marked(a, b), Marked(loop[i], loop[(i + 1) % 6]) }).ToArray();
        private static readonly string[][][] LinkAssignments = (from a in Seats.Take(4) from b in Seats.Skip(4)
            select new[] { Marked(0, 1, 2, 3), Marked(a, b) }).ToArray();
        private static readonly string[][][] RelativityAssignments = Relativity().ToArray();
        private static IEnumerable<string[][]> Relativity()
        {
            var wave = new[] { 0, 1, 2, 2, 2, 1, 0, 0 };
            foreach (var fire in new[] { "short medium long long ice medium short short", "ice medium long long long medium short short" })
            foreach (var a in Seats.Where(s => wave[s] != 0))
            foreach (var b in Seats.Where(s => wave[s] != 1 && s != a))
            foreach (var c in Seats.Where(s => wave[s] != 2 && s != a && s != b))
                yield return new[] { Cells(fire), Seats.Select(s => s == a ? "1" : s == b ? "2" : s == c ? "3" : "no").ToArray() };
        }
    }
}
