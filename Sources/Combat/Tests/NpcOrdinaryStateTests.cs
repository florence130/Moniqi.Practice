using AnoMech.Core.Combat;

internal static class NpcOrdinaryStateTests
{
    public static void Run(Action<bool,string> check)
    {
        NpcCombatPresets.TryGet(25,out var blm);
        var state=new NpcOrdinaryState();
        var first=state.Prepare(blm!);
        check(first.Supported&&first.ManaCost==400&&first.ManaOnApplication==0&&first.DamageMultiplier==1m,"neutral Blizzard snapshots no Enochian or Umbral MP");
        check(state.IceStacks==0&&state.Prepare(blm!).Revision==first.Revision,"preparing or abandoning cast does not mutate job state");
        check(state.Commit(first)&&!state.Commit(first),"successful action commits once; stale completion rejected");
        var second=state.Prepare(blm!);
        check(second.ManaCost==0&&second.ManaOnApplication==2500&&second.DamageMultiplier==1.22m,"UI1 Blizzard uses client level86 Enochian22 percent and pre-cast MP stack");
        state.Commit(second);var third=state.Prepare(blm!);state.Commit(third);
        check(third.ManaOnApplication==5000&&state.Prepare(blm!).ManaOnApplication==10000&&state.IceStacks==3,"UmbralIce advances to three stacks with separate application MP");
        state.Reset();check(!state.Commit(third)&&state.Prepare(blm!).DamageMultiplier==1m,"reset invalidates pending cast and removes Enochian");
        NpcCombatPresets.TryGet(20,out var mnk);
        var monk=new NpcOrdinaryState();var kick=monk.Prepare(mnk!,elapsedSeconds:0);
        check(kick.Supported&&kick.ActionId==74&&kick.ActionOverride?.Potency==280&&kick.RecastMilliseconds==1920,"MNK opens legal Dragon Kick with client20 percent intrinsic haste");
        monk.Commit(kick);var strike=monk.Prepare(mnk!,elapsedSeconds:2);
        check(strike.ActionId==54&&strike.ActionOverride?.Potency==300,"Raptor selects True Strike without inventing Fury");
        monk.Commit(strike);var snap=monk.Prepare(mnk!,elapsedSeconds:4);
        check(snap.Supported&&snap.ActionOverride?.Potency==330,"Snap Punch receives flank potency without a target pose");
        monk.Commit(snap);var repeat=monk.Prepare(mnk!,elapsedSeconds:6);
        check(repeat.ActionId==74&&repeat.NextOpoFury,"completed three-form loop grants Opo Fury only in Opo form");
        check(monk.Prepare(mnk!,elapsedSeconds:35).ActionId==74&&!monk.Prepare(mnk!,elapsedSeconds:35).NextOpoFury,"expired form returns to neutral opener");
        NpcCombatPresets.TryGet(23,out var brd);check(state.Prepare(brd!).ActionId==16495,"BRD has a source-backed GCD instead of an ability-only loop");
        var bard=new NpcOrdinaryState();var shot=bard.Prepare(brd!,elapsedSeconds:0);
        check(!bard.Commit(shot)&&bard.MarkStarted(shot)&&!bard.Prepare(brd!,elapsedSeconds:.6).Supported,"BRD state reserves its frozen cast until completion");
        check(bard.Commit(shot)&&!bard.Commit(shot),"BRD success commits exactly once");
        var blood=bard.Prepare(brd!,elapsedSeconds:.6);
        check(blood.ActionId==110&&bard.MarkStarted(blood),"BRD weaves reviewed ability while its GCD is cooling");
        bard.CancelStarted(blood);
        check(!bard.Commit(blood)&&!bard.Prepare(brd!,elapsedSeconds:1.2).Supported,"cancelled BRD ability retains started cooldown without advancing success");
        var nextShot=bard.Prepare(brd!,elapsedSeconds:3);check(nextShot.ActionId==16495,"BRD GCD is independent of the fifteen-second ability timer");
        bard.Reset();check(!bard.MarkStarted(nextShot),"run reset invalidates a prepared BRD ticket");
        foreach(var job in new uint[]{19,21,22})
        {
            NpcCombatPresets.TryGet(job,out var preset);var combo=new NpcOrdinaryState();var opener=combo.Prepare(preset!,elapsedSeconds:0);
            check(opener.Supported&&opener.ActiveComboActionId==0&&combo.MarkStarted(opener),"combo opener starts from a prepared plan "+job);
            combo.CancelStarted(opener);check(combo.Prepare(preset!,elapsedSeconds:1).ActionId==opener.ActionId,"cancel does not advance combo "+job);
            check(combo.Commit(opener,1),"successful prepared opener advances combo "+job);
            var follow=combo.Prepare(preset!,elapsedSeconds:3);
            check(follow.ActionId!=opener.ActionId&&follow.ActiveComboActionId==opener.ActionId&&NpcOrdinaryState.TryGetFallbackSpec(follow,out var comboSpec,out _)&&comboSpec!.ComboActionId==opener.ActionId&&comboSpec.Effects[0].RequiredComboActionId==opener.ActionId,"selected combo carries reviewed predecessor into settlement "+job);
            combo.Reset();check(!combo.Commit(follow,4)&&combo.Prepare(preset!,elapsedSeconds:0).ActionId==opener.ActionId,"restart clears combo and rejects stale completion "+job);
        }
        NpcCombatPresets.TryGet(28,out var sch);check(NpcOrdinaryState.ManaPerCombatTick(sch!)==255,"healer shared tick uses actual Piety");
        CombatPeriodicDefinitions.TryGet(16540,28,90,out var biolysis,out _);
        var periodicState=new NpcOrdinaryState();var application=periodicState.Prepare(sch!,periodicAction:biolysis);
        check(application.Supported&&application.ActionId==16540&&application.ManaCost==400&&application.CastMilliseconds==0&&application.PeriodicAction==biolysis,"SCH reviewed periodic application freezes action, exact CN MP and instant cast");
        check(!NpcOrdinaryState.TryGetFallbackSpec(application,out _,out _),"periodic application cannot masquerade as ordinary direct damage");
        check(periodicState.MarkStarted(application)&&periodicState.Commit(application,1)&&!periodicState.Commit(application,1),"successful periodic application commits NPC state once");
        check(periodicState.Prepare(sch!,elapsedSeconds:2).ActionId==25865,"ordinary filler remains selectable while periodic state lives externally");
        check(!new NpcOrdinaryState().Prepare(brd!,periodicAction:biolysis).Supported,"foreign-job periodic application is rejected");
        check(NpcOrdinaryState.SharedManaTicks(0,9.5,1)==3&&NpcOrdinaryState.SharedManaTicks(9.5,10,1)==1,"shared three-second clock handles large frames without actor-specific drift");
        check(NpcOrdinaryState.TryGetFallbackSpec(state.Prepare(blm!),out var spec,out _)&&spec!.Effects.Length==1&&spec.Effects[0].PotencyExpression=="180","explicit NPC Blizzard direct clause fallback retains source potency");
        check(NpcOrdinaryState.TryGetFallbackSpec(snap,out var monkSpec,out _)&&monkSpec!.Effects[0].PotencyExpression=="330","MNK selected source branch becomes explicit NPC effect");
    }
}
