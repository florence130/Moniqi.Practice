using System;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed partial class DsrEncounter
{
    private void Prepare(MechanicEvent e)
    {
        if (e.Kind == "CastStart")
            return;
        var actor = FindActor(e.ActorKey) ?? FindActor("Boss");
        var origin = actor?.Position ?? default;
        if (e.Kind == "CastEnd")
            PrepareCastEnd(e, actor, origin);

        // An end checkpoint may also describe a component. Match the component,
        // since several mechanics recur in a later phase with a different actor.
        switch (e.Component)
        {
            case "HyperdimensionalSlash":
                PrepareHyperdimensionalSlash(e.At, FindActor("SerGrinnaux")?.Position ?? origin);
                break;
            case "ShiningBladeExecution":
                TankBuster(25301, "处决坦克死刑", e.At, 0, 5);
                break;
            case "HeavensflameAOE":
                Spread(25311, "天火", e.At, 10);
                Schedule(e.At, CheckChains);
                break;
            case "P2AscalonsMercyConcealed" or "P5WrathOfTheHeavensAscalonsMercyRevealed":
                var mercy = e.Component == "P2AscalonsMercyConcealed" ? 25545 : 25547;
                foreach (var member in Party)
                    Cone(mercy, "阿斯卡隆之慈悲诱导", e.At, origin, member.Slot, 50, 15);
                break;
            case "P2AscalonMight" or "P5AscalonMight":
                PrepareAscalonMight(e.At, origin, actor);
                break;
            case "P2SanctityOfTheWard1Gaze":
            case "P5DeathOfTheHeavensGaze" when e.Name == "Gaze":
                H(Shape.Gaze, 25553, "龙之眼", origin, e.At, 100);
                H(Shape.Gaze, 25554, "龙之荣光", GazeEyePosition, e.At, 100);
                break;
            case var component when component.Contains("Brightwing"):
                PrepareBrightwing(e.At, origin);
                break;
            case var component when component.Contains("HeavyImpact"):
                PrepareRings(e);
                break;
            case var component when component.StartsWith("P2", StringComparison.Ordinal):
                PrepareWard(e);
                break;
            case var component when component.StartsWith("P3", StringComparison.Ordinal):
                PrepareNidhogg(e, origin);
                break;
            case "P4Hatebound" when e.Name.StartsWith("Pop"):
                PrepareEyeOrbs(e.At, e.Name.Contains("yellow"));
                break;
            case "P4MirageDive":
                PrepareMirageDive(e.At);
                break;
            case var component when component.StartsWith("P5", StringComparison.Ordinal):
                PrepareThordanReturn(e);
                break;
            case var component when component.StartsWith("P6", StringComparison.Ordinal):
                PrepareDragons(e);
                break;
            case var component when component.StartsWith("P7", StringComparison.Ordinal):
                PrepareDragonKing(e, origin);
                break;
        }
    }

    private void PrepareBaitLine(int action, string label, Vec2 origin, float at, int target, float length, float width)
    {
        var line = H(Shape.Rect, action, label, origin, at, facing: Vec2.Angle(Party[target].Position - origin),
            length: length, width: width, target: target);
        line.FollowFacing = true;
    }

    private void PrepareHyperdimensionalSlash(float at, Vec2 origin)
    {
        var marked = HyperdimensionalTargets(at);
        foreach (var slot in marked)
        {
            PrepareBaitLine(25303, "超维斩诱导", origin, at, slot, 70, 4);
            Party[slot].Status = "超维斩标记";
        }
        var target = HyperdimensionalConeTarget(at, marked);
        var cone = Cone(25582, "超维斩扇形诱导", at, origin, target, 40, 60);
        if (SourcePureHeart)
        {
            cone.RequiredCount = cone.MaxCount = 4;
            cone.AllowedMask = Enumerable.Range(0, 8).Where(slot => !marked.Contains(slot)).Aggregate(0, (mask, slot) => mask | 1 << slot);
        }
        Schedule(at, () => PlaceAetherialTears(marked, origin, at));
    }

    private void PlaceAetherialTears(int[] marked, Vec2 origin, float at)
    {
        foreach (var slot in marked)
        {
            var position = origin + (Party[slot].Position - origin).Normalized * 20;
            var tear = H(Shape.Circle, 25304, "以太裂隙（9m）", position, at + .1f, 9);
            tear.PersistentUntil = 90;
            if (Hazards.Any(other => other != tear && other.ActionId == 25304 && Vec2.Distance(other.Origin, position) < 9))
                Fail(-1, "以太裂隙相距过近（9m待验证值）");
        }
    }

    private void PrepareBrightwing(float at, Vec2 origin)
    {
        for (var rank = 0; rank < 2; rank++)
        {
            var wing = H(Shape.Cone, 25369, "光翼诱导", origin, at, 18, angle: MathF.PI / 12);
            wing.FollowNearestActor = "SerCharibert";
            wing.NearestRank = rank;
            wing.FollowFacing = true;
        }
    }

    private void PrepareAscalonMight(float at, Vec2 origin, Actor? actor)
    {
        for (var i = 0; i < 3; i++)
        {
            var cone = Cone(25541, "阿斯卡隆之威坦克", at - 2.4f + i * 1.2f, origin, actor?.TargetSlot ?? 0, 50, 30);
            cone.FollowActorTarget = actor?.Key ?? "";
        }
        Schedule(at + .1f, ClearHeavenlyHeel);
    }

    private void ClearHeavenlyHeel()
    {
        foreach (var member in Party)
            member.HeavenlyHeelVulnerable = false;
    }

    private void PrepareWard(MechanicEvent e)
    {
        switch (e.Component)
        {
            case "P2StrengthOfTheWard2SpreadStack":
                PrepareStrengthSpreadStack(e.At);
                break;
            case "P2StrengthOfTheWard2Towers":
                PrepareSingleTowers(25567, "信仰塔", e.At);
                break;
            case "P2SanctityOfTheWard2HiemalStorm":
                PrepareHiemalStorm(e.At);
                break;
            case "P2SanctityOfTheWard2Towers1":
                PrepareSanctityTowers(e.At);
                PrepareMeteors(e.At);
                break;
            case "P2SanctityOfTheWard2Knockback":
                H(Shape.Knockback, 25308, "坚定信仰", default, e.At);
                break;
            case "P2SanctityOfTheWard2Towers2":
                PrepareSingleTowers(28651, "陨石二塔", e.At);
                break;
        }
    }

    private void PrepareSingleTowers(int action, string label, float at)
    {
        for (var i = 0; i < 8; i++)
            H(Shape.Tower, action, label, Ring(i * MathF.PI / 4, 15), at, 3).MaxCount = 1;
    }

    private void PrepareStrengthSpreadStack(float at)
    {
        var candidates = Enumerable.Range(2, 6);
        var leap = Shuffle(candidates).Take(3).ToArray();
        Spread(25565, "苍穹之跃", at, 24, leap);
        Stack(25551, "龙之怒分摊", at, 8, candidates.First(i => !leap.Contains(i)), 5);
        for (var i = 0; i < 2; i++)
            PrepareBaitLine(25297, "圣盾猛击坦克诱导", new Vec2(i == 0 ? -20 : 20, 14), at, i, 50, 4);
        for (var i = 0; i < 3; i++)
            H(Shape.Circle, 25564, "空间崩坏", Ring(i * 2.0944f, 12), at, 9);
        PrepareStrengthBladedance(at);
    }

    private void PrepareHiemalStorm(float at)
    {
        // The pinned sources give the two role sets and radius. The seed only chooses the exercise branch.
        var dps = random.Next(2) == 0;
        foreach (var slot in Enumerable.Range(dps ? 4 : 0, 4))
        {
            var storm = Stack(25575, "冰霜风暴两人分摊", at, 7, slot, 2);
            storm.MaxCount = 2;
            storm.Evidence = "Pinned P2SanctityOfTheWard2:22 two-man stack; DSW2Enums:123 radius7 and four DPS or four T/H targets. Role branch and snapshot clock are scenario assumptions; no prescribed partner.";
        }
        for (var i = 0; i < 4; i++)
            H(Shape.Circle, 28591, "天之桩", Ring((i + .5f) * MathF.PI / 2, 16), at, 7);
        H(Shape.Donut, 28592, "天之桩环形", default, at, 30, 15);
    }

    private void PrepareNidhogg(MechanicEvent e, Vec2 origin)
    {
        switch (e.Component)
        {
            case "P3GnashAndLash":
                var circle = gnashCount++ % 2 == 0;
                H(circle ? Shape.Circle : Shape.Donut, circle ? 26389 : 26390, circle ? "牙轮" : "尾轮", origin, e.At,
                    circle ? 8 : 40, circle ? 0 : 8);
                if (e.Name.Contains("Towers"))
                    PrepareDiveTowers(e.Name.Contains('1') ? 1 : 3, e.At);
                break;
            case "P3DiveFromGrace":
                if (e.Name.Contains("Jump"))
                    PrepareJump(e.Name.Contains('2') ? 2 : 3, e.At);
                if (e.Name == "Towers 2")
                    PrepareDiveTowers(2, e.At);
                break;
            case "P3Geirskogul" when e.Name != "Dive resolve":
                PrepareGeirskogul(e.At);
                break;
            case "P3Drachenlance":
                H(Shape.Cone, 26380, "龙枪", origin, e.At, 13, facing: Vec2.Angle(Party[0].Position - origin), angle: MathF.PI / 4);
                break;
            case "P3DarkdragonDiveCounter" when e.Name == "Towers":
                var counts = Shuffle([1, 2, 2, 3]);
                for (var i = 0; i < counts.Length; i++)
                {
                    var count = counts[i];
                    H(Shape.Tower, 26390 + count, "人头塔 " + count, Ring((i + .5f) * MathF.PI / 2, 12), e.At, 5, required: count).MaxCount = count;
                }
                break;
            case "P3SoulTether" when SoulProfile == SoulTetherProfile.LegacyPractice:
                for (var i = 0; i < 2; i++)
                    TankBuster(26396, "灵魂连线坦克", e.At, i, 5);
                break;
        }
    }

    private void PrepareGeirskogul(float at)
    {
        for (var i = 0; i < 3; i++)
        {
            var source = Ring(i * 2.0944f, 14);
            var target = Party.MinBy(p => Vec2.Distance(p.Position, source))!;
            H(Shape.Rect, 26378, "武神枪诱导", source, at + 4.5f, facing: Vec2.Angle(Party[target.Slot].Position - source), length: 62, width: 4);
        }
    }

    private void PrepareMirageDive(float at)
    {
        foreach (var member in Party.Where(p => p.EyeColor == "Red").Take(2))
        {
            var slot = member.Slot;
            Spread(26820, "幻象冲", at, 4, [slot]);
            Schedule(at, () => RecordMirageHit(slot));
        }
    }

    private void PrepareThordanReturn(MechanicEvent e)
    {
        switch (e.Component)
        {
            case "P5WrathOfTheHeavensSkywardLeap":
                PreparePinnedWrathPlan();
                break;
            case "P5WrathOfTheHeavensSpiralPierce":
                PrepareSpiralPierce(e.At);
                break;
            case "P5WrathOfTheHeavensTwister" when e.Name == "Twisters":
                foreach (var member in Party)
                    H(Shape.Circle, 27532, "旋风", member.Position, e.At + .5f, 2).PersistentUntil = e.At + 5;
                break;
            case "P5WrathOfTheHeavensEmptyDimension" when e.Name == "Trio 1 resolve":
                H(Shape.Donut, 25306, "空维斩", new Vec2(0, -8), e.At, 70, 6);
                break;
            case "P5Cauterize1" when e.Name == "Green marker bait":
                PrepareWrathBaits(e.At);
                break;
            case "P5TwistingDive":
                H(Shape.Rect, 27531, "旋转俯冲", new Vec2(0, -30), e.At, length: 60, width: 5);
                H(Shape.Rect, 27533, "龙炎俯冲", new Vec2(-30, 0), e.At, facing: MathF.PI / 2, length: 48, width: 10);
                H(Shape.Rect, 27539, "圣枪", new Vec2(30, 10), e.At, facing: -MathF.PI / 2, length: 50, width: 5);
                break;
            case "P5DeathOfTheHeavensLightningStorm":
                Spread(25549, "雷暴", e.At, 5);
                break;
            case "P5DeathOfTheHeavensHeavensflame" when e.Name == "Knockback":
                H(Shape.Knockback, 25308, "天火击退", default, e.At);
                break;
            case "P5DeathOfTheHeavensHeavensflame":
                Spread(25311, "天火", e.At, 10);
                Schedule(e.At, CheckDooms);
                break;
        }
    }

    private void PrepareSpiralPierce(float at)
    {
        // Both profiles advance the same seeded stream before the next assignment.
        var targets = Shuffle(Enumerable.Range(0, 8));
        if (WrathProfile == WrathProfile.PinnedFirstTrio)
            return;
        Spread(29346, "苍穹之跃", at, 24, [targets[0]]);
        for (var i = 0; i < 2; i++)
            PrepareBaitLine(27530, "螺旋枪诱导", new Vec2(i == 0 ? -20 : 20, 18), at, targets[i + 1], 50, 8);
    }

    private void CheckDooms()
    {
        CheckChains();
        foreach (var member in Party.Where(p => p.Doom))
            Fail(member.Slot, "死之宣告未净化");
    }

    private void PrepareDragons(MechanicEvent e)
    {
        switch (e.Component)
        {
            case "P6SwirlingBlizzard":
                H(Shape.Donut, 27960, "旋转暴风雪", default, e.At, 35, 20);
                break;
            case "P6Wyrmsbreath":
                PrepareWyrmsbreath(e.At, e.Name.EndsWith('2'));
                break;
            case "P6AkhAfah":
                Stack(27972, "圣龙吐息分摊", e.At, 4, 2, 4);
                Stack(27970, "邪龙吐息分摊", e.At, 4, 3, 4);
                Schedule(e.At, CheckDragonHP);
                break;
            case "P6HallowedWings":
                PrepareWings(e.At, e.Group.Contains('2'));
                break;
            case "P6HotWingTail":
                if (e.Group == "P6HallowedWingsPlume2")
                    PrepareWings(e.At, true);
                if (e.Name == "Sides/center")
                    PrepareHotWing(e.At);
                break;
            case "P6WrothFlames" when e.Name == "Line":
                var line = H(Shape.Rect, 27967, "圣龙俯冲", new Vec2(-30, 0), e.At, facing: MathF.PI / 2, length: 80, width: 11);
                PlaceActor(FindActor("HraesvelgrP6"), line.Origin, line.Facing, "圣龙俯冲入口");
                break;
            case "P6WrothFlames":
                foreach (var origin in WrothCrossOrigins(e.Name))
                    H(Shape.Cross, 26409, "邪念之炎", origin, e.At, length: 44, width: 3);
                break;
            case "P6AkhMorn":
                Stack(27975, "死亡轮回连击", e.At, 6, 2, 8);
                break;
            case "P6SpreadingEntangledFlames":
                PrepareFlameAssignments(e.At);
                break;
            case "P6Touchdown":
                H(Shape.Proximity, 28903, "俯冲落地距离衰减（上游20m待验证）", default, e.At, 20);
                H(Shape.Proximity, 28903, "俯冲落地距离衰减（上游20m待验证）", new Vec2(0, 25), e.At, 20);
                break;
        }
    }

    private void PrepareFlameAssignments(float at)
    {
        var slots = Shuffle(Enumerable.Range(0, 8));
        Spread(29739, "散开之炎", at, 5, slots.Take(4));
        for (var i = 4; i < 6; i++)
        {
            var stack = Stack(29740, "缠绕之炎", at, 4, slots[i], 2);
            stack.MaxCount = 2;
            stack.AllowedMask = (1 << slots[i]) | (1 << slots[i + 2]);
        }
        PrepareSourceWroth(at);
    }

    private void PrepareDragonKing(MechanicEvent e, Vec2 origin)
    {
        switch (e.Component)
        {
            case "P7FlamesIceOfAscalon":
                PrepareSwordWarning(e);
                var fire = e.WarningAction == 28049;
                H(fire ? Shape.Circle : Shape.Donut, e.WarningAction, fire ? "阿斯卡隆之炎" : "阿斯卡隆之冰", origin,
                    e.At, fire ? 8 : 50, fire ? 0 : 8);
                break;
            case "P7Trinity":
                TankBuster(28063, "三位一体·暗坦克", e.At, 0, 3);
                TankBuster(28064, "三位一体·光坦克", e.At, 1, 3);
                var nearest = H(Shape.Spread, 28065, "三位一体·最近非坦克", origin, e.At, 3);
                nearest.FollowNearestActor = "BossP7";
                nearest.NearestAllowedMask = 252;
                nearest.FollowTarget = true;
                break;
            case "P7ExaflaresEdge" when e.Name == "Exaflares 1":
                PrepareExaflares(e.At);
                break;
            case "P7AkhMornsEdge" when e.Name == "Towers 1":
                PrepareAkhMornTowers(e.At);
                break;
            case "P7GigaflaresEdge":
                var (index, action) = e.Name switch
                {
                    [.., '1'] => (0, 28058),
                    [.., '2'] => (1, 28114),
                    _ => (2, 28115)
                };
                H(Shape.Proximity, action, "十亿核爆距离衰减（20m训练阈值）", Ring(index * 2.0944f, 15), e.At, 20);
                break;
            case "P7MornAfahsEdge":
                for (var i = 0; i < 3; i++)
                    H(Shape.Tower, e.Name.EndsWith('1') ? 29455 + i : 28208, "终幕·无尽顿悟", Ring(i * 2.0944f, 10), e.At, 4).MaxCount = 8;
                break;
        }
    }
}
