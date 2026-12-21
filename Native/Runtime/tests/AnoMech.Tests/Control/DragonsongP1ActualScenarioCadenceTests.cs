using System.Numerics;
using System.Reflection;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private sealed class P1ScenarioSnapshots(IWorldEventListener? inner,Action<ActionResolved> observe):IWorldEventListener
    {
        public void OnActionResolved(ActionResolved e){observe(e);inner?.OnActionResolved(e);}
        public void OnActionReleased(ActionReleased e)=>inner?.OnActionReleased(e);
        public void OnDamageApplied(DamageApplied e)=>inner?.OnDamageApplied(e);
        public void OnStatusAdded(StatusAdded e)=>inner?.OnStatusAdded(e);
        public void OnStatusLost(StatusLost e)=>inner?.OnStatusLost(e);
        public void OnTetherEnded(TetherEnded e)=>inner?.OnTetherEnded(e);
    }
    private sealed record P1ScenarioAdmission(float World,float? Phase,uint Actor,byte Job,uint Action,float Cast,bool Ability,Vector3 Position,decimal LowestPartyHealth);
    private sealed class P1ScenarioResolver(ClientCombatRuntime runtime) : IDsrNpcCombatResolver
    {
        public bool OwnsRequiredActions=>true;
        // Forward the production scheduler contract; null defaults hide every short healer weave.
        public double? GcdRemaining(SimPartyNpc source)=>runtime.GcdRemaining(source);
        public double? NextAbilityReady(SimPartyNpc source)=>runtime.NextAbilityReady(source);
        public string? DescribeModel(SimPartyNpc source)=>runtime.DescribeModel(source);
        internal readonly List<P1ScenarioAdmission> Admissions=[];
        internal readonly List<object> Cancelled=[];
        public bool TryPrepareSupport(SimWorld world,SimPartyNpc source,NpcCombatPreset preset,out DsrNpcSupportPlan? plan)
        {
            object?[] args=[source,preset,null];
            var ok=(bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModelSupport",Private)!.Invoke(runtime,args)!;
            plan=(DsrNpcSupportPlan?)args[2];return ok;
        }
        public bool TryPrepare(SimWorld world,SimPartyNpc source,SimEnemy target,NpcCombatPreset preset,out DsrNpcCastPlan? plan)
        {
            object?[] args=[source,target,preset,null];
            var ok=(bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModel",Private)!.Invoke(runtime,args)!;
            plan=(DsrNpcCastPlan?)args[3];return ok;
        }
        public bool TryPrepareRequiredAction(SimWorld world,SimPartyNpc source,NpcCombatPreset preset,DsrNpcActionIntent intent,out DsrNpcCastPlan? plan)
        {
            object?[] args=[source,preset,intent,null];
            var ok=(bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareRequiredModel",Private)!.Invoke(runtime,args)!;
            plan=(DsrNpcCastPlan?)args[3];return ok;
        }
        public bool BeginPrepared(SimWorld world,SimPartyNpc source,NpcCombatPreset preset,DsrNpcCastPlan plan)
        {
            var ok=(bool)typeof(ClientCombatRuntime).GetMethod("BeginModel",Private)!.Invoke(runtime,[source,plan])!;
            if(ok)Admissions.Add(new(world.Events.Elapsed,DragonsongFight.Of(world)?.LogTime(world),source.EntityId,
                source.ClassJob,plan.ActionId,plan.CastSeconds,plan.SourceOwnedAbility,source.Position,world.Party.AllMembers().Where(m=>!m.Dead&&m.MaxHealth>0).Min(m=>m.Health/(decimal)m.MaxHealth)));
            return ok;
        }
        public void CancelPrepared(SimPartyNpc source,DsrNpcCastPlan plan)
        {
            Cancelled.Add(new{source.EntityId,plan.ActionId,source.Position,source.MoveDestination,source.Dead,source.ActionsLocked});
            runtime.CancelPrepared(source,plan);
        }
        public bool Resolve(SimWorld world,SimPartyNpc source,SimEnemy target,NpcCombatPreset preset,Guid executionId)=>throw new InvalidOperationException();
        public bool ResolvePrepared(SimWorld world,SimPartyNpc source,SimEnemy target,NpcCombatPreset preset,Guid executionId,DsrNpcCastPlan plan)
            =>Release(source,target,plan);
        public bool ResolveSupportPrepared(SimWorld world,SimPartyNpc source,SimCharacter target,NpcCombatPreset preset,Guid executionId,DsrNpcCastPlan plan)
            =>Release(source,target,plan);
        private bool Release(SimPartyNpc source,SimCharacter target,DsrNpcCastPlan plan)
            =>(bool)typeof(ClientCombatRuntime).GetMethod("ResolveModel",Private)!.Invoke(runtime,[source,target,plan])!;
    }

    [TestCase(false, false)][TestCase(true, false)][TestCase(true, true)]
    public void P1ActualFormationSevenNpcBudgetAndNativeHeldCastsDeliverFirstBlazeRecovery(bool continuous, bool room)
    {
        var sqpack=Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if(string.IsNullOrWhiteSpace(sqpack)||!Directory.Exists(sqpack))Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK for original CN actions");
        var previousBotControl=DebugBotControl.Enabled;
        DebugBotControl.Enabled=true;
        fake=FakeGame.Install();
        var recorder=room?AnoMech.Multiplayer.PacketRecorder.Install():null;
        fake.BattleCharas.Player.ClassJob=22;
        fake.BattleCharas.Player.Health=fake.BattleCharas.Player.MaxHealth=62742;
        fake.BattleCharas.Player.Mana=fake.BattleCharas.Player.MaxMana=10000;
        game=new Game{GodMode=false};
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration{DragonsongRealDamage=true});
        DalamudServices.Install(nameof(Plugin.Game),game);
        InstallActionSheet(sqpack!);
        IScenario scenario=room?new AnoMech.Multiplayer.RoomDragonsongCombatRun():continuous?new DragonsongRun():new DragonsongP1KnightsScenario();
        var opening=(DragonsongP1KnightsScenario)(scenario is DragonsongRun run?run.Opening:scenario);
        game.RunStarting+=(_,_)=>opening.ConfigurePreparation(PreparationReady,prepareFormation:true);
        game.ZoneIn(scenario.Phase.Zone,SessionMode.Local);
        fake.Frame(.05f,game.Tick);
        game.StartScenario(new(scenario,new LocalPartyProvider{RoleOverride=PartyRole.MeleeDpsB},0,0,2026));
        fake.Frame(.05f,game.Tick);
        runtime=new(game);
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>game.LastRun is{Ended:false,Paused:false});
        owned.DamageAdmissionPolicy=(source,target,action,category)=>DragonsongFight.QuoteOutgoingDamage(game.World,source,target,category);
        owned.EncounterTargetEffectPolicy=target=>game.ActiveScenario is DragonsongRun&&DragonsongFight.Of(game.World) is{} fight
            ?fight.EncounterTargetEffects(target):[];
        typeof(ClientCombatRuntime).GetField("transport",Private)!.SetValue(runtime,owned);
        typeof(ClientCombatRuntime).GetField("owner",Private)!.SetValue(runtime,game.LastRun);
        typeof(ClientCombatRuntime).GetField("directHitsEnabled",Private)!.SetValue(runtime,true);
        typeof(ClientCombatRuntime).GetField("previousModelTime",Private)!.SetValue(runtime,(double)game.World.Events.Elapsed);
        game.World.PrepareEnemyDamageAbsorption=owned.PrepareEncounterShieldAbsorption;
        foreach(var method in new[]{"ConfigureShieldFeedback","ConfigureIncomingFeedback","ConfigureResurrectionFeedback"})
            typeof(ClientCombatRuntime).GetMethod(method,Private)!.Invoke(runtime,[owned]);
        var route=new P1ScenarioResolver(runtime);
        var scheduler=new DragonsongPartyCombat(route,ordinaryDecisionBudget:2);
        typeof(ClientCombatRuntime).GetField("dragonsongCombat",Private)!.SetValue(runtime,scheduler);
        var configured=new HashSet<SimPartyNpc>();
        var frames=new List<object>();
        var incoming=new List<object>();
        var incomingActions=new List<(uint Action,uint Target,uint Before,uint After)>();
        var finalHoliestTargets = new HashSet<uint>();
        var effects=new List<object>();
        var effectCursor=fake.BattleCharas.ActionEffects.Count;
        var aoeReceipts=new List<(float Phase,uint[] Targets)>();
        var blazeCoverage=new List<object>();
        var soilOnActualBlazeTargets=false;
        game.World.SimEvents.Listener=new P1ScenarioSnapshots(game.World.SimEvents.Listener,e=>
        {
            if(e.Action.ActionId!=25309)return;
            var scholar=game.World.Party.Get(PartyRole.ShieldHealer)!;
            var covered=e.Hits.Select(member=>new{member.EntityId,
                Logical=member.FindStatus(299,scholar.GameObjectId)?.RemainingTime,
                Native=member.Proxy is ICombatStatusReadback read&&read.ReadCombatStatuses() is{} statuses&&statuses.Any(status=>
                    status.StatusId==299&&status.SourceEntityId==scholar.EntityId&&status.RemainingTime>0)}).ToArray();
            soilOnActualBlazeTargets=e.Hits.Count==7&&covered.All(row=>row.Logical is>0&&row.Native);
            blazeCoverage.Add(new{World=game.World.Events.Elapsed,Phase=DragonsongFight.Of(game.World)?.LogTime(game.World),Recipients=covered});
        });
        var readyBeforePull=false;
        var prepShieldCount=0;
        game.World.EnemyDamageConfirmed+=rows=>
        {
            foreach(var hit in rows)
            {
                incoming.Add(new{hit.WorldTime,Phase=DragonsongFight.Of(game.World)?.LogTime(game.World),hit.ActionId,
                    Target=hit.Target.EntityId,hit.HealthBefore,hit.HealthAfter,hit.MaxHealth,hit.NominalHealthDamage,hit.Protected});
                incomingActions.Add((hit.ActionId,hit.Target.EntityId,hit.HealthBefore,hit.HealthAfter));
                if (hit.ActionId == 25300 && DragonsongFight.Of(game.World)?.LogTime(game.World) >= 122f)
                    finalHoliestTargets.Add(hit.Target.EntityId);
            }
        };
        try
        {
            // Include the full preparation and countdown before the phase clock starts.
            var timeout = continuous ? 130f : 31.5f;
            var framesWithPreparation = (int)MathF.Ceiling((timeout + 20f) / .05f);
            for(var frame=0;frame<framesWithPreparation&&!game.Paused;frame++)
            {
                foreach(var member in game.World.Party.AllMembers())
                {
                    if(member.Proxy is not{} proxy||fake.BattleCharas.ActorAt(proxy.Slot) is not{} native)continue;
                    native.HoldCastUntilResponse=true;
                    foreach(var key in native.Statuses.Keys.Where(k=>k.StatusId is 1209 or 160).ToArray())
                        native.Statuses[key]=native.Statuses[key] with{RemainingTime=Math.Max(0,native.Statuses[key].RemainingTime-.05f)};
                }
                fake.Frame(.05f,game.Tick);
                var fight=DragonsongFight.Of(game.World)!;
                fight.SourceOwnsActions=fight.SourceOwnsP1Support=true;
                var party=game.World.Party.AllMembers().ToArray();
                if(party.Length==8&&party.All(m=>m.Proxy is{Exists:true}))
                {
                    var jobs=party.Select(m=>(uint)m.Proxy!.ClassJob).ToArray();
                    foreach(var bot in party.OfType<SimPartyNpc>())
                    {
                        if(!NpcCombatPresets.TryGet(bot.ClassJob,out var preset)||preset==null)throw new InvalidOperationException("Missing original preset");
                        if(configured.Add(bot))
                        {
                            Assert.That(opening.StartedAt,Is.Null,"Vitals initialization belongs before pull, never a combat heal");
                            var native=fake.BattleCharas.ActorAt(bot.Proxy!.Slot)!;
                            native.Mana=native.MaxMana=10000;
                            var composed=CombatConfiguredPartyAttributes.ComposeNpc(preset,jobs);
                            Assert.That(ClientCombatRuntime.TryInitializeNpcVitals(bot,composed.MaxHealth,owned.TryBind(bot,out _),maximum=>
                                {native.Health=native.MaxHealth=maximum;return true;}),Is.EqualTo(ClientCombatRuntime.NpcVitalsInitialization.Complete));
                        }
                        typeof(ClientCombatRuntime).GetMethod("Model",Private)!.Invoke(runtime,[bot,preset]);
                    }
                }
                typeof(ClientCombatRuntime).GetMethod("TickModels",Private)!.Invoke(runtime,[(double)game.World.Events.Elapsed]);
                scheduler.Update(game.World);
                var phase=fight.LogTime(game.World);
                foreach(var emitted in fake.BattleCharas.ActionEffects.Skip(effectCursor))
                {
                    effects.Add(new{World=game.World.Events.Elapsed,Phase=phase,emitted.Source,emitted.Effect.ActionId,
                        Targets=(emitted.Effect.Targets??[]).Select(t=>t.Id.Id).ToArray()});
                    if(emitted.Effect.ActionId==25866&&phase is>=0 and<16)
                        aoeReceipts.Add((phase.Value,(emitted.Effect.Targets??[]).Select(t=>t.Id.ObjectId).ToArray()));
                }
                effectCursor=fake.BattleCharas.ActionEffects.Count;
                if(frame%5==0||party.Any(m=>m.Dead))frames.Add(new{World=game.World.Events.Elapsed,Phase=phase,
                    Actors=party.Select(m=>new{m.EntityId,Job=m.Proxy?.ClassJob,m.Health,m.MaxHealth,m.Dead,m.Position,m.MoveDestination,
                        m.ActionsLocked,m.Casting.IsBusy,IsCasting=m.Proxy?.IsCasting,Cast=m.Proxy?.CastActionId,
                        Current=m.Proxy?.CurrentCastTime,Total=m.Proxy?.TotalCastTime,
                        Statuses=m.ActiveStatuses.Select(s=>new{s.StatusId,Source=s.SourceObject.Id,s.RemainingTime}).ToArray()}).ToArray(),
                    Models=Models().Select(pair=>new{pair.Key.EntityId,Source=pair.Value.Snapshot.GetProperty("time").GetDouble(),
                        CanAct=pair.Value.Snapshot.GetProperty("sourceCanAct").GetBoolean(),Flow=pair.Value.Resource("AETHERFLOW"),
                        Mana=pair.Value.Resource("MANA"),Gcd=pair.Value.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c=>c.GetProperty("key").GetString()=="cd_GCD")}).ToArray()});
                // With no local DPS input the knights reach Steel. Check survival up to
                // its actual release, before the empowered enrage attacks begin.
                if (phase >= timeout || (continuous && !opening.FreezeOnPartyDeath) || party.Any(m => m.Dead)) break;
            }
            var finalFight=DragonsongFight.Of(game.World)!;
            var plan=JsonSerializer.SerializeToElement(finalFight.P1SupportSnapshot);
            TestContext.Out.WriteLine(JsonSerializer.Serialize(new{Continuous=continuous,NativeHeld=true,DecisionBudget=2,
                LocalInputExecuted=false,InitialLocalHp=62742,opening.StartedAt,readyBeforePull,prepShieldCount,
                Preparation=runtime.P1PreparationSnapshot,Clock=finalFight.LogClockSnapshot,Plan=plan,
                route.Admissions,route.Cancelled,Frames=frames,Incoming=incoming,Effects=effects,aoeReceipts,blazeCoverage,soilOnActualBlazeTargets,
                Models=Models().Select(pair=>new{pair.Key.EntityId,pair.Key.ClassJob,pair.Value.Faulted,pair.Value.Failure,Source=pair.Value.Snapshot}).ToArray()},new JsonSerializerOptions{IncludeFields=true}));
            var entries=plan.GetProperty("Entries").EnumerateArray().ToArray();
            Assert.Multiple(()=>
            {
                Assert.That(readyBeforePull,Is.True);
                Assert.That(prepShieldCount,Is.EqualTo(8));
                if(room)
                {
                    Assert.That(opening.StartedAt, Is.InRange(15f, 15.3f));
                    Assert.That(route.Admissions.Where(a=>a.Job==28&&a.Phase==null).Select(a=>a.Action),
                        Is.EqualTo(new uint[]{17215,16542,185,3585,25865}));
                }
                Assert.That(opening.StartedAt,Is.GreaterThan(0));
                Assert.That(Models(),Has.Count.EqualTo(7));
                Assert.That(Models().Values.All(model=>!model.Faulted),Is.True);
                Assert.That(game.World.Party.AllMembers().All(member=>!member.Dead),Is.True,"Actual incoming HP damage must not be protected");
                Assert.That(finalFight.LogTime(game.World),Is.GreaterThanOrEqualTo(continuous ? 124.4f : 31.5f));
                if (continuous)
                {
                    Assert.That(finalHoliestTargets, Has.Count.EqualTo(8), "The last Holiest of Holy must hit the whole party");
                    Assert.That(opening.FreezeOnPartyDeath, Is.False, "The no-input run must reach the Steel release");
                }
                Assert.That(incomingActions.Count(h=>h.Action==25309),Is.EqualTo(7),"Actual Mogu stack and original resolved targets are required");
                Assert.That(soilOnActualBlazeTargets,Is.True,"All seven actual snapshot recipients require original source-owned299 both logically and in native readback");
                var knights=game.World.Children.OfType<SimEnemy>().Where(e=>e.BNpcBaseId is
                    DragonsongConstants.BNpcBaseId.SerAdelphel or DragonsongConstants.BNpcBaseId.SerGrinnaux).Select(e=>e.EntityId).ToArray();
                // The production policy explicitly substitutes a single-target spell when two knights are
                // outside the actual AoW circle. Count those offensive GCDs without inventing AoE hits.
                Assert.That(route.Admissions.Count(a=>a.Job==28&&a.Phase is>=4 and<=13&&!a.Ability&&
                    a.Action is 25865 or 17870 or 25866),Is.GreaterThanOrEqualTo(3),
                    "Opening Scholar damage slots must survive real geometry and preserve planned weaves");
                foreach(var receipt in aoeReceipts)Assert.That(receipt.Targets,Is.EquivalentTo(knights),"Each original AoW must hit both actual knights");
                foreach(var key in new[]{"p1-reference-pom","p1-ref-asylum","p1-ref-drain1","p1-ref-drain2","p1-ref-drain3",
                    "p1-ref-aetherflow1","p1-ref-soil1","p1-ref-plenary"})
                    Assert.That(entries.Single(e=>e.GetProperty("Key").GetString()==key).GetProperty("State").GetString(),Is.EqualTo("CommandConfirmed"),key);
                foreach(var job in new byte[]{24,28})
                {
                    var gcds=route.Admissions.Where(a=>a.Job==job&&a.Phase is>=0&&!a.Ability).ToArray();
                    Assert.That(gcds.First().Action,Is.EqualTo(job==24?25859u:16540u));
                    Assert.That(gcds.Any(a=>a.Action==190&&a.Phase<=31.5f),Is.False,"Preparation and the first-blaze offensive opener must not be replaced by Physick");
                    foreach(var emergency in gcds.Where(a=>a.Action==190))
                        Assert.That(emergency.LowestPartyHealth,Is.LessThanOrEqualTo(.35m),"Later Physick requires an actual critically injured party member");
                }
            });
        }
        finally
        {
            recorder?.Uninstall();
            DebugBotControl.Enabled=previousBotControl;
            foreach(var model in Models().Values)model.Dispose();
        }

        bool PreparationReady(SimWorld world)
        {
            if(runtime==null||owned==null||world.Party.AllMembers().Count()!=8||Models().Count!=7||
                world.Party.AllMembers().Any(m=>m.Dead||m.ActionsLocked||m.Casting.IsBusy||m.MoveDestination!=null)||
                Models().Values.Any(model=>model.Faulted||!CombatDragonsong90ActionPolicy.SourceCanAct(model)||
                    model.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c=>c.GetProperty("key").GetString()=="cd_GCD").GetProperty("stacks").GetInt32()==0)||
                !runtime.P1PreparationInputsConfirmed)return false;
            var scholar=Models().SingleOrDefault(pair=>pair.Key.ClassJob==28).Value;
            if(scholar==null||!scholar.Summons.Any(pet=>pet.PetRow==6&&pet.State=="ready")||
                !ClientCombatRuntime.P1PreparationShieldSetReady(world,owned,scholar.SourceActor))return false;
            prepShieldCount=world.Party.AllMembers().Count(m=>owned.TryBind(m,out var target)&&owned.HasConfirmedShield(scholar.SourceActor,target!,297,11));
            readyBeforePull=true;
            return true;
        }
    }
}
