using System;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed partial class DsrEncounter
{
    private void PrepareCastEnd(MechanicEvent end, Actor? actor, Vec2 origin)
    {
        var at = end.At;
        var action = end.ActionId;
        if (action == 0 && (Phase == Phase.P1Knights || end is { Group: "P6WrothFlames", Name: "Stack start" }) &&
            MatchingCastStart(end) is { } start)
            action = SelectCastAction(start);

        switch (action)
        {
            case 25306:
                H(Shape.Donut, action, "空维斩", origin, at, 70, 6);
                if (Phase == Phase.P1Knights && end.Group == "Heavensblaze")
                    PrepareHeavensblazeBash(at);
                break;
            case 25307:
                H(Shape.Circle, action, "满维斩", origin, at, 6);
                break;
            case 25308:
                H(Shape.Knockback, action, "坚定信仰·击退16m", origin, at);
                break;
            case 25309:
                PrepareHeavensblazeStack(end);
                break;
            case 25543:
                var heel = FindCastCue(action, actor?.Key, at);
                BindHazard(heel, TankBuster(action, "天踵坦克死刑", at, heel?.TargetSlot ?? actor?.TargetSlot ?? 0, 3));
                break;
            case 27974:
                BindHazard(FindCastCue(action, actor?.Key, at), Stack(action, "死亡轮回", at, 6, 2, 8));
                break;
            case 27966:
                PrepareWildCharges(at);
                break;
        }

        if (end is { ActionId: 0, Name: "Knockback" } && action != 25308)
            H(Shape.Knockback, 25308, "坚定信仰", FindActor("SerGrinnaux")?.Position ?? default, at);
        if (end is { Group: "EmptyFullDimension", Name: "Donut/circle" } && action is not (25306 or 25307))
        {
            var outside = random.Next(2) == 0;
            H(outside ? Shape.Circle : Shape.Donut, outside ? 25307 : 25306, outside ? "满维斩" : "空维斩",
                FindActor("SerGrinnaux")?.Position ?? origin, at, outside ? 6 : 70, outside ? 0 : 6);
        }
        if (Phase != Phase.P1Knights || action is not (25306 or 25307 or 25308 or 25309))
            return;

        var key = ActorKey(end.ActorKey);
        var hazard = Hazards.LastOrDefault(h => h.ActionId == action && h.ActorKey == key && Math.Abs(h.Resolve - at) < .01f);
        if (hazard != null)
            BindHazard(FindCastCue(action, key, at), hazard);
    }

    private Cue? FindCastCue(int action, string? key, float releaseAt)
        => Cues.LastOrDefault(cue => cue.Kind == "CastStart" && cue.ActionId == action && cue.ActorKey == key &&
            Math.Abs(cue.ReleaseAt - releaseAt) < .01f);

    private static void BindHazard(Cue? cue, Hazard hazard)
    {
        if (cue == null)
            return;
        cue.AssociatedHazard = hazard;
        hazard.NativeCastAlreadyPresented = cue.NativeCastAlreadyPresented;
    }

    private void PrepareHeavensblazeBash(float at)
    {
        var source = FindActor("SerAdelphel").Position;
        PrepareBaitLine(25297, "圣盾猛击坦克诱导", source, at, 0, 80, 4);
        for (var hit = 0; hit < 6; hit++)
            Cone(25299, "圣剑舞坦克", at + .8f + hit * .8f, source, 0, 16, 45);
    }

    private void PrepareHeavensblazeStack(MechanicEvent end)
    {
        var stack = Stack(25309, "天火分摊", end.At, 4, 2, 7);
        if (Phase != Phase.P1Knights || end.Group != "Heavensblaze")
            return;
        var bash = Cues.LastOrDefault(cue => cue.Kind == "Resolve" && cue.ActionId == 25297 && cue.At < end.At);
        if (bash is { TargetSlot: >= 0 } && bash.TargetSlot < Party.Length)
            stack.AllowedMask &= ~(1 << bash.TargetSlot);
    }

    private void StartCast(MechanicEvent start, Actor? actor, Cue cue)
    {
        var duration = CastDuration(start);
        var key = cue.ActorKey;
        var action = cue.ActionId;
        Casts.RemoveAll(cast => cast.ActorKey == key);
        if (duration > 0)
        {
            var target = CastTargetSlot(start.Group, action, actor);
            var release = start.At + duration;
            Casts.Add(new CastState
            {
                ActorKey = key, ActionId = action, Name = start.Name, StartedAt = start.At, EndsAt = release,
                TargetSlot = target, Interruptible = action == 25296, Group = start.Group, OriginalTimingVerified = false
            });
            cue.TargetSlot = target;
            cue.TargetKey = target >= 0 && target < Party.Length ? Party[target].Role : "";
            cue.Duration = duration;
            cue.ReleaseAt = release;
        }

        switch (action)
        {
            case 25316 when Phase == Phase.P4Rescue:
                cue.ResolvedActorKeys = ["Haurchefant"];
                break;
            case 27966 or 27967 when start.Group == "P6Touchdown":
                AttachWildCharge(cue);
                break;
            case 25310:
                AssignChains();
                break;
            case 25308 when start.Group == "ShiningBlade":
                PrepareShiningBlade(start.At + 5.1f);
                break;
            case 25552 when start.Group == "P2SanctityOfTheWard":
                PrepareSanctityCharges(start.At + 4);
                break;
            case 26381:
                AssignJumps();
                break;
            case 26814 when EnableContactEyeOrbs:
                Schedule(EyeOrbRules.SpawnAt, PrepareContactEyeOrbs);
                break;
            case 26386 or 26387:
                gnashCount = action == 26386 ? 0 : 1;
                if (start.Name.Contains("Jump 1"))
                    PrepareJump(1, start.At + start.Duration);
                break;
            case 25536 or 25537:
                PrepareBroadSwing(start, actor!, action, cue);
                break;
            case 27973:
                foreach (var member in Party)
                    member.Status = "邪念之炎待分配";
                break;
            case 28206:
                Schedule(start.At + 17.2f, CheckFinalEnrage);
                break;
        }
    }

    private int CastTargetSlot(string group, int action, Actor? actor) => action switch
    {
        25316 => -1,
        27966 or 27967 when group == "P6Touchdown" => -1,
        25306 or 25307 or 25308 when Phase == Phase.P1Knights => -1,
        26813 or 26814 or 26819 when Phase == Phase.P4Eyes => -1,
        27974 => 2,
        25309 when Phase == Phase.P1Knights => 2,
        _ => actor?.TargetSlot ?? -1
    };

    private void AttachWildCharge(Cue cue)
    {
        var charge = Hazards.FirstOrDefault(h => h.IsWildCharge && h.ActionId == cue.ActionId && h.ActorKey == cue.ActorKey &&
            Math.Abs(h.Resolve - cue.ReleaseAt) < .01f);
        if (charge == null)
            return;
        cue.AssociatedHazard = charge;
        cue.Facing = charge.Facing;
        cue.HasFacing = true;
    }

    private void CheckFinalEnrage()
    {
        if (!Cleared)
            Fail(-1, "无尽顿悟终幕：未在最终打击前击破");
    }

    private void EndCast(MechanicEvent end, Cue cue)
    {
        Casts.RemoveAll(cast => cast.ActorKey == cue.ActorKey);
        switch (cue.ActionId)
        {
            case 25300 or 25542 or 26377 or 26813 or 29156 or 29752:
                Raidwide(cue.ActionId, end.Name, cue.ActionId == 26813 ? cue.ActorKey : "Boss", alreadyPresented: true);
                break;
            case 26971:
                if (!ProtectedPractice)
                    HaurchefantHP = 0;
                Fail(-1, "救援失败：圣枪贯穿");
                break;
            case 25539 or 29750 or 27528 or 27937:
                Fail(-1, end.Name + "：狂暴时仍未击破");
                break;
        }

        if (end is { Group: "PureHeartPhase" or "P4IntermissionCharibert", Name: "Raidwide" })
        {
            pureHeartPassed = (FindActor("SerCharibert")?.HP ?? 100) <= 20;
            if (!pureHeartPassed)
                Fail(-1, "纯洁之心：沙里贝尔血量未压低（20%训练阈值）");
            Raidwide(25316, "纯洁之心", alreadyPresented: true);
        }
        if (end.Group == "PureHeartPhase")
            Schedule(SourcePureHeart ? 42.77f : end.At + 2.1f, FinishPureHeart);
    }

    private void FinishPureHeart()
    {
        if (!Failed && (pureHeartPassed || ProtectedPractice))
            CompletePhase();
    }
}
