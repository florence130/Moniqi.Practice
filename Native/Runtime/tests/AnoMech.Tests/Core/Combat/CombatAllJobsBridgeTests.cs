using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatAllJobsBridgeTests
{
    private sealed class JobPartyProvider(uint job):IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)=>PartyPresets.Standard.Select((preset,index)=>(PartySlot?)new BotSlot(index==0?preset with {Name="Source "+job,ClassJob=(byte)job}:preset)).ToArray();
    }
    [Test]
    public void EveryStandardJobRunsAStatefulPolicyThroughTheSameOwnedNativeTransport()
    {
        using var engine=new EmbeddedJobEngine();var data=CombatJobNativeData.LoadEmbedded();
        var coverage=new List<object>();var failures=new List<string>();
        foreach(var identity in CombatJobCatalog.Jobs)
        {
            var fake=FakeGame.Install();using var game=new Game();
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
            fake.BattleCharas.Player.ClassJob=25;game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{});fake.Frame(1f/60,game.Tick);
            game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new JobPartyProvider(identity.JobId),null,0,7),_=>{});fake.Frame(1f/60,game.Tick);
            var owned=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
            var actor=(SimPartyNpc)game.World.Party.Get(0)!;
            var enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable&&!e.Dead);
            fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.MaxHealth=10000000;fake.BattleCharas.ActorAt(enemy.Proxy.Slot)!.Health=10000000;
            fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.Position=enemy.Proxy.Position;
            owned.TryBind(actor,out var source);owned.TryBind(enemy,out var target);
            NpcCombatPresets.TryGet(identity.JobId,out var preset);
            var applied=new List<CombatResolutionResult>();
            CombatJobActionMetadata? Metadata(uint action)=>data.Action(action) is {} row?row with {Range=100,AttackType=row.AttackType is >=1 and <=6?row.AttackType:(byte)1}:null;
            using var model=new CombatJobModelBridge(engine.Dispatch,owned,Metadata,applied.Add,"coverage-"+identity.Key,identity.Key,source!,preset!.Profile,preset.Action.Formula,
                new{skillSpeed=preset.SkillSpeed,spellSpeed=preset.SpellSpeed,criticalHit=preset.CriticalHit,directHit=preset.DirectHit,determination=preset.Profile.Determination},data,autoAttack:CombatAutoAttackProfiles.Find(identity.JobId));
            var initial=model.Snapshot.Clone();var inputs=new List<string>();var cooldownObserved=false;double next=0;string? casting=null;double completes=0;
            try
            {
                for(var frame=0;frame<240&&!model.Faulted;frame++)
                {
                    var now=frame*.25;
                    if(casting!=null&&now>=completes){model.CompleteInput(casting);casting=null;}
                    if(casting==null&&now>=next)
                    {
                        var action=CombatJobActionPolicy.Select(identity.Key,model,target!,Metadata);
                        if(action!=null)
                        {
                            var offensive=action.DamagePotency>0||action.OverTime.EnumerateArray().Any(e=>!e.GetProperty("healing").GetBoolean());
                            var sequence="input-"+frame;
                            if(model.Press(action.Key,sequence,[offensive?target!:source!],!offensive,true))
                            {
                                inputs.Add(action.Key);next=now+(action.Kind=="ability"?.65:action.RecastSeconds);
                                if(action.CastSeconds>0){casting=sequence;completes=now+action.CastSeconds;}else model.CompleteInput(sequence);
                                cooldownObserved|=model.Snapshot.GetProperty("cooldowns").EnumerateArray().Any(cd=>cd.GetProperty("stacks").GetInt32()==0);
                            }
                        }
                    }
                    model.Advance(.25);
                }
                if(casting!=null)model.CompleteInput(casting);
            }
            catch(Exception error){failures.Add(identity.Key+": "+error.Message);}
            if(model.Faulted)failures.Add(identity.Key+": "+model.Failure);
            var hpEvents=applied.Where(r=>r.State=="applied").ToArray();
            if(inputs.Count<5||hpEvents.Length<3||!cooldownObserved)failures.Add(identity.Key+": insufficient stateful execution "+inputs.Count+"/"+hpEvents.Length);
            var before=initial.GetProperty("resources").EnumerateArray().ToDictionary(r=>r.GetProperty("key").GetString()!,r=>r.GetProperty("value").GetDecimal());
            var resources=model.Snapshot.GetProperty("resources").EnumerateArray().Where(r=>before.TryGetValue(r.GetProperty("key").GetString()!,out var value)&&value!=r.GetProperty("value").GetDecimal()).Select(r=>r.GetProperty("key").GetString()).ToArray();
            coverage.Add(new {Job=identity.Key,identity.JobId,InputCount=inputs.Count,Actions=inputs.Distinct().ToArray(),AppliedEvents=hpEvents.Length,
                DamageActions=hpEvents.Where(r=>r.AppliedDelta>0).Select(r=>r.ActionId).Distinct().ToArray(),ResourcesChanged=resources,CooldownObserved=cooldownObserved,
                model.Faulted,model.Failure,model.DeferredAutoAttacks,Scope="60s source-owned policy and owned fake-native execution; native range is an explicit100m fixture, not client acceptance"});
        }
        var path=Path.Combine(TestContext.CurrentContext.WorkDirectory,"all-jobs-bridge-coverage.json");
        File.WriteAllText(path,JsonSerializer.Serialize(new {Jobs=coverage,Failures=failures},new JsonSerializerOptions{WriteIndented=true}));TestContext.AddTestAttachment(path);
        Assert.That(failures,Is.Empty,string.Join(Environment.NewLine,failures));
    }
}
