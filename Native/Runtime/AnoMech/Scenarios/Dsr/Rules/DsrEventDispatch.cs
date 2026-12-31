using System;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed partial class DsrEncounter
{
    private void Dispatch(MechanicEvent e)
    {
        var actor = FindActor(e.ActorKey) ?? FindActor("Boss");
        var action = e.Kind == "CastStart" ? SelectCastAction(e) : EventAction(e);
        if (Phase == Phase.P4Eyes && e.Kind is "CastStart" or "CastEnd" &&
            action is 26813 or 26814 or 26819 && actor is not { HP: > 0 })
            return;

        // End checkpoints can omit an action or repeat the first alternative. The
        // actual start on this actor owns both the release and the instance id.
        var start = e.Kind == "CastEnd" ? MatchingCastStart(e) : null;
        if (start != null)
            action = EventAction(start);
        if (Phase == Phase.P6Dragons && e.Kind == "CastStart" && actor is { HP: > 0 })
            RestoreDragonPosition(actor, action);

        var cue = Emit(action, e.Kind, ActorKey(e.ActorKey), e.Name, actor?.Position ?? default, -1);
        switch (e.Kind)
        {
            case "Targetable" or "Untargetable":
                SetTargetability(e, actor);
                break;
            case "CastStart":
                cue.CastInstanceId = Timeline.IndexOf(e) + 1;
                StartCast(e, actor, cue);
                break;
            case "CastEnd":
                if (start != null)
                    cue.CastInstanceId = Timeline.IndexOf(start) + 1;
                EndCast(e, cue);
                break;
        }

        DispatchComponent(e);
        CheckDeadlines(e);
    }

    private static int EventAction(MechanicEvent e) => e.ChosenAction != 0 ? e.ChosenAction : e.ActionId;

    private void RestoreDragonPosition(Actor actor, int action)
    {
        if ((actor.Key, action) is not (("NidhoggP6", 27973) or ("HraesvelgrP6", 27969)))
            return;
        var dark = actor.Key == "NidhoggP6";
        actor.Targetable = true;
        PlaceActor(actor, new Vec2(dark ? -21 : 21, 0), (dark ? 1 : -1) * MathF.PI / 2, "后续正常施法站位");
    }

    private void SetTargetability(MechanicEvent e, Actor? actor)
    {
        var visible = e.Kind == "Targetable";
        if (e.Name != "Meteors enrage")
        {
            if (actor is { HP: > 0 })
                actor.Targetable = visible;
            if (Phase == Phase.P4Eyes || Phase == Phase.P6Dragons && e.Group is "P6Start" or "P6Touchdown")
                foreach (var other in Actors)
                    if (other.HP > 0)
                        other.Targetable = visible;
        }
        if (Phase != Phase.P6Dragons || !visible || e.Group != "P6Touchdown")
            return;
        var charge = Timeline.FirstOrDefault(t => t.Group == e.Group && t.Kind == "CastEnd" && t.ActionId == 27966);
        if (charge != null)
            PrepareWildCharges(charge.At);
    }

    private void DispatchComponent(MechanicEvent e)
    {
        switch (e.Component)
        {
            case "P2UltimateEnd":
                Raidwide(25534, "万物终结", "Helper");
                break;
            case "P4Haurchefant":
                StartRescue(e.Group);
                break;
            case "P4Souls" when e.Name == "Mark souls":
                var living = Party.Where(p => p.Alive).Select(p => p.Slot).ToArray();
                SoulMarkedSlot = living.Length == 0 ? -1 : living[new Rng(Seed).Fork("DSR.P4.SoulMarked").Next(living.Length)];
                break;
            case "P4Souls" when e.Name == "Grant souls":
                GrantSouls();
                break;
            case "P4Hatebound" when e.Name == "Colors":
                AssignEyeColors();
                break;
            case "P4Resentment":
                Raidwide(26810, "怨念", "Estinien");
                break;
            case "P5WrathOfTheHeavensSkywardLeap":
                RevealPinnedWrathSignals();
                break;
            case "P5WrathOfTheHeavensChainLightning":
                ApplyPinnedWrathLightning();
                break;
            case "P5DeathOfTheHeavensDooms":
                AssignDooms();
                break;
            case "P5DeathOfTheHeavensMeteorCircle":
                SpawnMeteors();
                break;
            case "P6ElementTransformation":
                TransformDragonElements();
                break;
            case "P6MortalVow" when e.Name.Contains("apply"):
                MortalVowHolder = 4 + random.Next(4);
                Party[MortalVowHolder].Status = "致死誓言";
                Emit(27952, "Resolve", "NidhoggP6", e.Name, Party[MortalVowHolder].Position, MortalVowHolder);
                break;
            case "P6MortalVow":
                ResolveMortalVow();
                break;
            case "P7Shockwave":
                Raidwide(29156, "冲击波", "Helper");
                break;
            case "P7Trinity":
                // The checkpoint describes helper hits. The boss supplies the visual and sound cue.
                Emit(28062, "Resolve", "BossP7", "三位一体", FindActor("BossP7")?.Position ?? default, -1);
                break;
            case "P7AlternativeEnd":
                Raidwide(29752, "终结之诗", "Helper");
                break;
        }
    }

    private void CheckDeadlines(MechanicEvent e)
    {
        if (e.Component == "P4SteepInRage" || Phase == Phase.P4Eyes && e.Name == "Enrage")
            Fail(-1, "龙眼狂暴：未完成击破");
        if (e is { Name: "Heal", Group: "HoliestHallowing" } && interruptUntil < Time)
        {
            if (FindActor("SerGrinnaux") is { } knight)
                knight.HP = Math.Min(100, knight.HP + 25);
            Fail(-1, "至圣未打断：骑士回复生命");
        }
        if (e.Name == "Adelphel/Grinnaux Enrage")
            Fail(-1, "双骑士狂暴：未完成击破");
    }

    private void StartRescue(string group)
    {
        if (FindActor("Haurchefant") is { } ally)
        {
            ally.Targetable = true;
            Emit(0, "ActionTimeline", ally.Key, "奥尔什方出现", ally.Position, -1).TimelineId = 0x11D3;
        }
        var end = Timeline.FirstOrDefault(t => t.Group == group && t.Kind == "CastEnd" && t.Name == "Raidwide");
        if (end == null)
            return;
        for (var i = 0; Time + 1.1f * i < end.At; i++)
            Schedule(Time + 1.1f * i, ResolveSpearPulse);
    }

    private void ResolveSpearPulse()
    {
        if (HaurchefantHP <= 0 || FindActor("Haurchefant") is not { HP: > 0, Targetable: true } || FindActor("Spear") is not { HP: > 0 })
            return;
        var mitigated = lbUntil >= Time;
        if (EnableNominalRescueDamage && !ProtectedPractice)
            HaurchefantHP -= mitigated ? 6 : 35;
        var pulse = Emit(mitigated ? 25368 : 25315, "Resolve", "Spear", "冲击波", new Vec2(2, 0), -1);
        pulse.ResolvedHitSlots = Party.Where(p => p.Alive).Select(p => p.Slot).ToArray();
        pulse.ResolvedActorKeys = ["Haurchefant"];
        if (HaurchefantHP > 0)
            return;
        HaurchefantHP = 0;
        Fail(-1, "救援失败：奥尔什方死于冲击波");
    }

    private void GrantSouls()
    {
        if (SoulMarkedSlot >= 0 && Party[SoulMarkedSlot].Alive)
        {
            var at = Party[SoulMarkedSlot].Position;
            var friendship = Emit(26821, "Resolve", "Haurchefant", "魂之友谊", at, SoulMarkedSlot);
            friendship.ResolvedHitSlots = LivingSlotsInRange(at, SoulRules.Radius);
        }
        var devotion = Emit(26822, "Resolve", "Ysayle", "魂之奉献", SoulRules.AlphinaudPosition, -1);
        devotion.ResolvedHitSlots = LivingSlotsInRange(SoulRules.AlphinaudPosition, SoulRules.Radius);
        devotion.ResolvedActorKeys = ["Alphinaud"];
    }

    private int[] LivingSlotsInRange(Vec2 origin, float radius)
        => Party.Where(p => p.Alive && Vec2.Distance(p.Position, origin) <= radius).Select(p => p.Slot).ToArray();

    private void AssignEyeColors()
    {
        var slots = Shuffle(Enumerable.Range(0, 8));
        for (var i = 0; i < slots.Length; i++)
        {
            var member = Party[slots[i]];
            member.EyeColor = i < 4 ? "Red" : "Blue";
            member.Status = member.EyeColor + " 龙眼连线";
        }
    }

    private void AssignDooms()
    {
        foreach (var slot in Shuffle(Enumerable.Range(0, 8)).Take(4))
        {
            Party[slot].Doom = true;
            Party[slot].Status = "死之宣告";
        }
        AssignChains();
        Schedule(121.8f, PlaceCleansePools);
    }

    private void PlaceCleansePools()
    {
        foreach (var member in Party.Where(p => p.Alive && !p.Doom))
        {
            var pool = H(Shape.Circle, 27542, "净化池", member.Position, 131.8f, 4);
            pool.ReadyAt = 132.65f;
            pool.PersistentUntil = 138.5f;
            pool.Evidence = "Original helper cast at non-doomed players' locations; nominal observer clock aligned with fixed-reference puddle enable delay; one cleanse consumes one pool.";
        }
    }

    private void SpawnMeteors()
    {
        for (var i = 0; i < 8; i++)
            AddActor("Meteor" + i, 0x3660, Ring(i * MathF.PI / 4, 15));
        Schedule(Time + 14.8f, ResolveMeteorEnrage);
    }

    private void ResolveMeteorEnrage()
    {
        var surviving = Actors.Where(x => x.Key.StartsWith("Meteor") && x.HP > 0 && x.Targetable).ToArray();
        if (surviving.Length == 0)
            return;
        foreach (var meteor in surviving)
        {
            var impact = Emit(27544, "Resolve", meteor.Key, "圣陨石冲击：狂暴", meteor.Position, -1);
            impact.ResolvedHitSlots = LivingSlotsInRange(meteor.Position, 60);
            meteor.Targetable = false;
        }
        Fail(-1, "圣陨石未全部击破");
        if (ProtectedPractice)
            FinishP5Meteors(true);
    }
}
