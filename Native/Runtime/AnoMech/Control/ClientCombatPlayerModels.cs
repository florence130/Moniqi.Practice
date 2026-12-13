#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private Moniqi.Control.Protocol.JobModelSnapshot[] CaptureJobModels()
    {
        Moniqi.Control.Protocol.JobModelSnapshot Capture(uint entity,uint job,string name,bool local,CombatJobModelBridge model)
        {
            var state=model.Snapshot;
            var resources=state.GetProperty("resources").EnumerateArray().Where(r=>r.GetProperty("value").GetDecimal()>0).Take(16)
                .Select(r=>r.GetProperty("name").GetString()+":"+r.GetProperty("value").GetRawText());
            var cooldowns=state.GetProperty("cooldowns").EnumerateArray().Where(c=>c.GetProperty("nextStack").GetDouble()>0).Take(16)
                .Select(c=>c.GetProperty("key").GetString()+":"+c.GetProperty("nextStack").GetDouble().ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+"s");
            return new(){entityId=entity,classJob=(int)job,name=name,job=CombatJobCatalog.Find(job)?.Key??"",localPlayer=local,
                faulted=model.Faulted||local&&playerModelFailure!=null,failure=model.Failure??(local?playerModelFailure??playerGaugeFailure:"")??"",
                time=state.GetProperty("time").GetSingle(),appliedEvents=model.AppliedEvents,cancelledTargets=model.CancelledTargets,
                deferredAutoAttacks=model.DeferredAutoAttacks,resources=string.Join(" · ",resources),cooldowns=string.Join(" · ",cooldowns)};
        }
        var result=liveJobModels.Select(pair=>Capture(pair.Key.EntityId,pair.Key.ClassJob,pair.Key.DisplayName,false,pair.Value)).ToList();
        if(playerModel!=null&&playerModelActor!=null)result.Add(Capture(playerModelActor.EntityId,playerModelJob,"玩家",true,playerModel));return result.ToArray();
    }
    private CombatJobModelBridge? playerModel;
    private SimPlayer? playerModelActor;
    private uint playerModelJob;
    private readonly Dictionary<uint,string> playerSourceActions=[];
    private readonly Dictionary<ushort,(uint Action,ulong Target,string Sequence,SimCharacter Recipient,float? StrengthSlot,int PhaseGeneration)> playerSourceInputs=[];

    public bool PermitsSteeredCast(uint action, ulong target, ushort sequence)
    {
        if (game.EdenParty is { } eden) return eden.PermitsSteeredCast(action, target, sequence);
        return sequence != 0 && EnsureOwner() && playerModelActor is { } player && player.IsAlive() &&
            CombatCastMovement.CanWalkDuringCast(player) && !Core.UserActions.LimitBreakHandler.IsLimitBreak(action) &&
            OwnsSteeredRequest(action, target, sequence) &&
            playerSourceInputs.TryGetValue(sequence, out var pending) && pending.Action == action && pending.Target == target;
    }
    private readonly Dictionary<ushort, (uint Action, ulong Target)> declinedHostileInputs = [];
    private string? playerModelFailure;
    private object? playerInputFailureContext;
    private string? playerGaugeFailure;
    private readonly SourceRecastMirror playerRecasts=new();
    private string? playerRecastFailure;
    private string? playerRecastStatus;
    private long playerModelInput;
    private readonly HashSet<string> playerModelCommitted=[];
    private readonly Queue<object> playerSourceConfirmations=[];
    private (IBattleCharaProxy Actor, uint Entity, uint Original, uint Encounter)? dragonsongPlayerHealth;
    private bool OwnsDsrPlayerModel=>playerModel!=null&&ReferenceEquals(playerModelActor,game.Player)&&owner is{Ended:false}&&ReferenceEquals(owner,game.LastRun);
    public bool OwnsJobState=>game.EdenParty?.OwnsPlayerJobState == true || OwnsDsrPlayerModel;
    public bool OwnsAction(PlayerAction action)=>game.EdenParty?.OwnsPlayerAction(action) == true || OwnsDsrPlayerModel&&action.ActionType==ActionType.Action&&playerSourceActions.ContainsKey(action.ActionId);

    private void InitializePlayerModel()
    {
        if(playerModel!=null||!PracticeOverrideActive||game.Player is not{Proxy:{} proxy} player||transport==null||
            !TryPlayerNumericContext(player,out var numeric,out _,out var job,out _)||numeric==null||
            CombatJobCatalog.Find(job) is not{} identity||!NpcCombatPresets.TryGet(job,out var preset)||preset==null||!transport.TryBind(player,out var token))return;
        var mnk100=PracticeJobOverride.Current?.ConfirmedMnk100;
        var actual=PracticeJobOverride.Current?.ConfirmedActualDsr;
        var selectedDsr90=UsesNumericalDsrSupport90(numeric.Level,actual!=null||directHitsEnabled&&ConfirmedPracticeProfile is {Level:90});
        if (selectedDsr90 && DragonsongFight && directHitsEnabled && PracticeJobOverride.Current is { } activeOverride &&
            CurrentNpcPartyPreset(preset) is { } composedPlayer &&
            CombatConfiguredPartyAttributes.FedPartyMaxHealth(preset, composedPlayer) is > 0 and var fedHp &&
            proxy.Health > 0 && proxy.Health == proxy.MaxHealth && proxy.MaxHealth != fedHp)
        {
            var originalHp = proxy.MaxHealth;
            if (proxy.TrySetDragonsongPlayerMaxHealth(proxy.EntityId, originalHp, fedHp))
            {
                activeOverride.EncounterMaxHealth = fedHp;
                dragonsongPlayerHealth = (proxy, proxy.EntityId, originalHp, fedHp);
            }
        }
        playerModel=CreatePlayerModel(token!,identity,preset,numeric,actual,mnk100,selectedDsr90);
        playerModelActor=player;playerModelJob=job;playerSourceActions.Clear();playerSourceInputs.Clear();declinedHostileInputs.Clear();playerModelFailure=null;
        playerModelClock=CombatPlayerModelClock.Select(job,numeric.Level,actual!=null,mnk100!=null,game.World.Events.Elapsed);
        SubscribePartyResourceModel(playerModel);
        RegisterPlayerActions(playerModel.Actions(), selectedDsr90);
        SynchronizePlayerModel();
    }
    internal CombatJobModelBridge CreatePlayerModel(CombatActorToken token, CombatJobIdentity identity,
        NpcCombatPreset preset, CombatNumericProfile numeric, CombatActualDsrProfile? actual,
        CombatMnk100Context? mnk100, bool selectedDsr90)
    {
        var modelEngine = liveJobEngine ??= new();
        liveJobData ??= CombatJobNativeData.LoadEmbedded();
        var hitAttributes = actual != null
            ? actual.Attributes.HitAttributes
            : mnk100 == null
                ? new CombatHitAttributes(preset.CriticalHit, preset.DirectHit, numeric.Determination, preset.SkillSpeed, preset.SpellSpeed)
                : new(mnk100.Stats.CriticalHit, mnk100.Stats.DirectHit, mnk100.Stats.Determination, mnk100.Stats.SkillSpeed, mnk100.Stats.SpellSpeed);
        var defense = DefenseProfilesFor(identity.Key, numeric.Level, selectedDsr90);
        var encounterProfile=EncounterTargetProfileFor(numeric.Level,selectedDsr90);
        var settlement = HitSettlementFor(numeric,hitAttributes,"player",actual,npc:actual==null&&selectedDsr90?preset with{Profile=numeric}:null);
        return new(modelEngine.Dispatch,transport!,ModelActionMetadata,Retain,"player-"+token.InstanceId.ToString("N"),identity.Key,token,numeric,preset.Action.Formula,
            new{skillSpeed=hitAttributes.SkillSpeed,spellSpeed=hitAttributes.SpellSpeed,determination=numeric.Determination,criticalHit=hitAttributes.CriticalHit,directHit=hitAttributes.DirectHit},DsrDragoonNativeDataFor(identity.Key,numeric.Level,selectedDsr90 && identity.JobId == 22),localPlayer:true,autoAttack:actual?.AutoAttack??mnk100?.AutoAttack??CombatAutoAttackProfiles.Find(identity.JobId),mnk100:mnk100,
            hitSettlement:settlement,autoApplicationProfile:settlement?.AutoProfileId == CombatAutoSettlement.Level90 ? CombatJobModelBridge.AutoApplication90 : null,
            encounterTargetProfile:encounterProfile,encounterWorldOrigin:encounterProfile==null?null:game.World.Events.Elapsed,
            sourceRevision:()=>modelEngine.SessionRevision("player-"+token.InstanceId.ToString("N")),
            tankStatusProfile:defense.TankStatus,
            dsrHealerSupportProfile:defense.HealerSupport,
            dsrLeyLinesProfile:DsrLeyLinesProfileFor(identity.Key,numeric.Level,selectedDsr90||BossModTrainingRun&&directHitsEnabled),
            enemyAreaMitigationProfile:defense.EnemyMitigation,
            roleResistanceProfile:defense.Knockback,
            dsrPetBarrierProfile:selectedDsr90&&identity.Key=="SCH"?CombatHealerBarrierRules.DsrPetStacking90:null,
            selectedDsrCaster:selectedDsr90,
            dsrShakeProfile:selectedDsr90&&identity.Key=="WAR"?CombatShieldDefinitions.DsrShakeProfile:null,
            encounterPartyDefenseProfile:defense.PartyDefense);
    }

    internal static bool SourceOwnsPlayerAction(CombatJobModelAction action, bool selectedDsr90)
        => !selectedDsr90 || action.Kind != "limitbreak";

    internal void RegisterPlayerActions(IEnumerable<CombatJobModelAction> actions, bool selectedDsr90)
    {
        foreach (var action in actions)
        {
            if (!SourceOwnsPlayerAction(action, selectedDsr90)) continue;
            playerSourceActions.TryAdd(action.ActionId, action.Key);
            if (selectedDsr90 && playerModelJob == 30 && CombatJobNativeData.ContinuationMudraId(action.ActionId) is { } continuation)
                playerSourceActions.TryAdd(continuation, action.Key);
        }
    }

    private bool BeginPlayerModel(PlayerAction action)
        => BeginPlayerModelInput(action, PlayerOwnsP1Support, SynchronizePlayerModel);

    internal bool BeginPlayerModelInput(PlayerAction action, bool selectedP1, Action synchronize)
    {
        if(!OwnsAction(action))return false;
        selectedP1=selectedP1&&playerModel!.Snapshot.GetProperty("level").GetInt32()==90&&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is {Phase:"P1",SourceOwnsActions:true,SourceOwnsP1Support:true};
        var encounterArea = selectedP1 || playerModel!.Snapshot.GetProperty("level").GetInt32() == 90 &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is
            { MeteorStrategy: not null, SourceOwnsActions: true, SourceOwnsP1Support: true };
        if (declinedHostileInputs.TryGetValue(action.SourceSequence, out var declined))
        {
            if (declined != (action.ActionId, action.TargetId)) playerModelFailure = "A declined native source sequence changed its input.";
            return true;
        }
        if(playerSourceInputs.TryGetValue(action.SourceSequence,out var old))
        {if(old.Action!=action.ActionId||old.Target!=action.TargetId)playerModelFailure="A retained native source sequence changed its input.";return true;}
        if(playerModel!.Faulted||playerModelFailure!=null)return true;
        AdvanceSelectedPlayerClock(game.World.Events.Elapsed);
        if(playerModel.Faulted||playerModelFailure!=null)return true;
        try
        {
            if(PracticeJobOverride.Current is{OwnsActualDsr:true,ConfirmedActualDsr:null})throw new InvalidOperationException("Actual DSR attributes changed before input.");
            if(action.SourceSequence==0)throw new InvalidOperationException("Source-owned input requires the native request sequence.");
            var sourceKey = playerSourceActions[action.ActionId];
            var selected = playerModel.ActionByKey(sourceKey) ?? throw new InvalidOperationException($"Source action {sourceKey} is unavailable.");
            if (!CombatCastMovement.HasRequiredBar(action, selected.CastSeconds)) return true;
            var metadata=ModelActionMetadata(selected.ActionId)??throw new InvalidOperationException("Native action metadata is absent.");
            if(playerModel.IsSelectedLeyLines(selected,metadata)&&(action.TargetId!=CombatDsrLeyLinesRules.GroundTarget||action.GroundPosition==null))
                throw new InvalidOperationException("Ley Lines requires its accepted original location-action request and ground target sentinel.");
            var fight = AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World);
            var level = playerModel.Snapshot.GetProperty("level").GetInt32();
            if (P6AreaShape(metadata) && UsesP6Area(fight, level) || level == 90 && DsrSelfCenteredCircle(fight, metadata))
                encounterArea = true;
            var offensive=selected.DamagePotency>0||selected.OverTime.EnumerateArray().Any(e=>!e.GetProperty("healing").GetBoolean())||
                metadata.CanTargetHostile&&!metadata.CanTargetSelf&&!metadata.CanTargetParty&&!metadata.CanTargetAlly;
            var candidates=game.World.Party.AllMembers().Concat(game.World.Children.OfType<SimCharacter>()).Distinct().ToArray();
            var target=offensive?candidates.FirstOrDefault(t=>t.GameObjectId.Id==action.TargetId&&t is SimEnemy):
                candidates.FirstOrDefault(t=>t.GameObjectId.Id==action.TargetId&&!(t is SimEnemy enemy&&enemy.SpawnConfig.IsHostile))??playerModelActor;
            if(encounterArea&&offensive&&metadata is {Range:0,CanTargetSelf:true,CastType:2,EffectRange:>0}&&
                playerModelActor is {IsActive:true,Dead:false} self&&action.TargetId==self.GameObjectId.Id)
                target=self;
            if(selected.PetCommandEffectActionId!=0)
            {
                var job=CombatJobCatalog.Find(playerModelJob)?.Key;
                var rule=job==null?null:CombatPetCommandRules.Embedded.FindAction(job,action.ActionId,ConfirmedPracticeProfile?.Level??0);
                target=offensive||playerModelActor==null||rule==null?null:
                    SelectPlayerPetCommandRecipient(playerModelActor,game.World.Party.AllMembers(),action.TargetId,rule,metadata);
                if(target==null)throw new InvalidOperationException("An owned pet command requires its reviewed native input target and actual living party identity.");
            }
            if(selected.Dispel)target=SelectPlayerDispelRecipient(playerModelActor!,candidates,action.TargetId,metadata);
            if(selected.VitalState)
            {
                var job=CombatJobCatalog.Find(playerModelJob)?.Key;
                var rule=job==null?null:CombatMaxHealthRules.Embedded.Find(job,action.ActionId,ConfirmedPracticeProfile?.Level??0);
                target=rule==null?null:SelectPlayerVitalRecipient(playerModelActor!,candidates,action.TargetId,metadata,rule.SelfOnly);
            }
            if(selected.DeathProtection)
                target=SelectPlayerDeathProtectionRecipient(playerModelActor!,candidates,action.TargetId,metadata,
                    CombatJobCatalog.Find(playerModelJob)?.Key??"",ConfirmedPracticeProfile?.Level??0);
            if(selected.Resurrection)
                target=SelectPlayerResurrectionRecipient(playerModelActor!,candidates,action.TargetId,metadata,
                    CombatJobCatalog.Find(playerModelJob)?.Key??"",ConfirmedPracticeProfile?.Level??0);
            if(selected.FriendlyLink)target=candidates.FirstOrDefault(t=>t.GameObjectId.Id==action.TargetId&&t is ISimPartyMember);
            if(target==null||!transport!.TryBind(target,out var recipient))throw new InvalidOperationException("The native request has no owned recipient.");
            IReadOnlyList<CombatActorToken> recipients=[recipient!];var friends=selected.AoeHeal?ModelParty():offensive?ModelParty():recipients;
            if(offensive&&encounterArea)
                recipients=EncounterAreaTokens(playerModelActor!,target,metadata, liveHostileCircle: selectedP1);
            else if(offensive&&metadata.CastType==2&&metadata.EffectRange>0)
            {
                var aoe=new List<CombatActorToken>();
                foreach(var enemy in candidates.OfType<SimEnemy>().Where(e=>!e.Dead&&e.Targetable&&e.SpawnConfig.IsHostile&&Vector3.Distance(e.Position,target.Position)<=metadata.EffectRange+e.HitboxRadius))
                    if(transport.TryBind(enemy,out var bound))aoe.Add(bound!);
                recipients=aoe.Take(16).ToArray();
            }
            if (offensive && selectedP1 && target is SimEnemy && metadata is { CanTargetHostile: true, CanTargetSelf: false, CastType: 1 or 2 })
            {
                recipients = playerModel.ReachableHostileTargets(recipient!, recipients, metadata);
                if (recipients.Count == 0)
                {
                    declinedHostileInputs.Add(action.SourceSequence, (action.ActionId, action.TargetId));
                    Core.DiagnosticLog.Info($"[PlayerInputDeclined] action={action.ActionId} sequence={action.SourceSequence} target={action.TargetId:X} no longer eligible at submission.");
                    return true;
                }
            }
            var strengthSlot = selected.AoeHeal && level == 90 && selected.ActionId is 133 or 186 && playerModelActor != null
                ? fight?.StrengthGroupHealSlot(game.World, playerModelActor, playerModelJob, selected.ActionId, selected.CastSeconds, metadata.EffectRange) : null;
            var sequence="native-"+(++playerModelInput);playerSourceInputs.Add(action.SourceSequence,(action.ActionId,action.TargetId,sequence,target,strengthSlot,fight?.PhaseGeneration ?? -1));
            playerModel.SetFriendlyParty(ModelParty());
            if(!playerModel.Press(selected.Key,sequence,!offensive&&selected.AoeHeal&&selected.PetCommandEffectActionId==0?friends:recipients,!offensive,true,friends,action.SourceSequence,action.GroundPosition,
                acceptedMudraId: action.ActionId == selected.ActionId ? null : action.ActionId))
            {
                playerModelFailure="The native accepted input was rejected by the source availability; legacy ownership remains disabled.";
                playerInputFailureContext=new{action.ActionId,action.SourceSequence,selected.Key,
                    EncounterTime=game.World.Events.Elapsed,SourceTime=playerModel.Snapshot.GetProperty("time").GetDouble(),
                    ClockProfile=playerModelClock?.Profile,Availability=selected.Availability.Clone(),playerModel.UnsupportedActionReason};
            }
            synchronize();
        }
        catch(Exception error){playerModelFailure=error.Message;}
        return true;
    }
    private IPreparedPlayerActionResponse PreparePlayerModel(PlayerAction action)
        => new PreparedModelResponse(() => CompletePlayerModelInput(action, SynchronizePlayerModel));

    private sealed class PreparedModelResponse(Func<PlayerActionResponseDisposition> apply) : IPreparedPlayerActionResponse
    {
        private PlayerActionResponseDisposition? result;
        public PlayerActionResponseDisposition Commit()
        {
            if (result is { } retained) return retained;
            result = PlayerActionResponseDisposition.Uncertain;
            return (result = apply()).Value;
        }
    }

    internal PlayerActionResponseDisposition CompletePlayerModelInput(PlayerAction action, Action synchronize)
    {
        AdvanceSelectedPlayerClock(game.World.Events.Elapsed);
        if(playerModel==null||playerModel.Faulted||playerModelFailure!=null||!playerSourceInputs.TryGetValue(action.SourceSequence,out var input))return PlayerActionResponseDisposition.Uncertain;
        try
        {
            var result=playerModel.CompleteInput(input.Sequence);synchronize();
            if (result && playerModelCommitted.Add(input.Sequence) && playerModelActor is { } player)
            {
                if (input.StrengthSlot is { } at && AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P2" } fight &&
                    fight.PhaseGeneration == input.PhaseGeneration) fight.ConfirmGroupHealSlot(player, fight.Phase, input.Action, at);
                if (playerModelJob is 19 or 21 or 32 or 37)
                    AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.RecordPlayerTankRecast(player, action.ActionId, game.World.Events.Elapsed);
                if (game.ActiveScenario is DsrScenario scenario) scenario.ObserveSuccessfulAction(player, input.Recipient, action.ActionId);
            }
            return result?PlayerActionResponseDisposition.Owned:PlayerActionResponseDisposition.Uncertain;
        }
        catch(Exception error){playerModelFailure=error.Message;return PlayerActionResponseDisposition.Uncertain;}
    }
    private void InterruptPlayerModel(PlayerAction action)
    {
        if(playerModel is not{Faulted:false}||!playerSourceInputs.TryGetValue(action.SourceSequence,out var input))return;
        AdvanceSelectedPlayerClock(game.World.Events.Elapsed);
        if(playerModel.Faulted||playerModelFailure!=null)return;
        try{playerModel.CancelInput(input.Sequence);SynchronizePlayerModel();}catch(Exception error){playerModelFailure=error.Message;}
    }
    private void SynchronizePlayerModel()
    {
        if(playerModel==null||playerModelActor?.Proxy is not{} proxy)return;
        if(PracticeJobOverride.Current is{OwnsActualDsr:true,ConfirmedActualDsr:null})
        {playerModelFailure="Actual DSR context changed; input ownership stopped pending restoration.";return;}
        if(playerModel.Snapshot.GetProperty("level").GetInt32()==100&&PracticeJobOverride.Current?.ConfirmedMnk100==null)
        {playerModelFailure="Actual MNK100 context changed; input ownership stopped pending restoration.";return;}
        var mana=checked((uint)playerModel.Resource("MANA"));
        if(proxy.Mana<mana)playerModelActor.RestoreMana(mana-proxy.Mana);else if(proxy.Mana>mana)playerModelActor.TrySpendMana(proxy.Mana-mana);
        byte? returnPet = null;
        bool hasOwnedSummon = playerModelJob == 27 && playerModel.Summons is [{ State: "pending" or "ready" }];
        if (playerModelJob == 27 && UsesNumericalDsrSupport90(playerModel.Snapshot.GetProperty("level").GetInt32(), directHitsEnabled) &&
            (hasOwnedSummon || playerModel.Summons is [{ State: "registered" }] ||
             Natives.BattleCharas is ICombatPetCommandContext pets && pets.ReadPetCommandContext(playerModelActor.EntityId).LocalSummonerBuddyListed == true))
        {
            returnPet = playerModel.Summons is [{ State: "ready", Pawn: not null, PetRow: 10 or 14 or 30 or 31 or 32 }]
                ? (byte)23 : (byte)0;
        }
        playerGaugeFailure=SourceJobGaugeMirror.TryApply(playerModelActor.EntityId,playerModelJob,playerModel.Snapshot,out var gaugeReason,dragoon90Profile:playerModel.DsrDragoonNativeStatusProfile,
            samuraiFollowUps:playerModelJob == 34 && UsesNumericalDsrSupport90(playerModel.Snapshot.GetProperty("level").GetInt32(), directHitsEnabled), returnPet:returnPet, hasOwnedArenaSummon:hasOwnedSummon)?null:gaugeReason;
        playerRecastFailure=playerRecasts.TryApply(playerModelActor.EntityId,playerModelJob,playerModel.Snapshot,()=>playerModel.Actions(),out var recastReason)?null:recastReason;
        playerRecastStatus=recastReason;
        if(playerModel.Snapshot.GetProperty("level").GetInt32()==100&&(playerGaugeFailure!=null||playerRecastFailure!=null))
            playerModelFailure="MNK100 native projection stopped: "+(playerGaugeFailure??playerRecastFailure);
    }
    private void ClearPlayerModel()
    {
        SourceJobGaugeMirror.RestoreSummonerBuddyPet();
        playerModel?.Dispose();playerModel=null;playerModelActor=null;playerSourceActions.Clear();playerSourceInputs.Clear();declinedHostileInputs.Clear();playerModelCommitted.Clear();playerModelFailure=null;
        if (dragonsongPlayerHealth is { } savedHp)
        {
            if (PracticeJobOverride.Current is { } activeOverride && activeOverride.EncounterMaxHealth == savedHp.Encounter)
                activeOverride.EncounterMaxHealth = null;
            if (savedHp.Actor.Exists && savedHp.Actor.EntityId == savedHp.Entity &&
                game.World.Party.Player?.Proxy == savedHp.Actor && savedHp.Actor.MaxHealth == savedHp.Encounter)
                savedHp.Actor.TrySetDragonsongPlayerMaxHealth(savedHp.Entity, savedHp.Encounter, savedHp.Original);
            dragonsongPlayerHealth = null;
        }
        playerRecasts.Reset();playerRecastFailure=null;playerRecastStatus=null;
        playerModelClock=null;
        playerInputFailureContext=null;
        playerSourceConfirmations.Clear();
    }

    private void ObservePlayerNativeConfirmation(CombatJobConfirmedAction action)
    {
        if(playerModel?.SourceActor!=action.Caster)return;
        var input=playerSourceInputs.FirstOrDefault(pair=>pair.Value.Sequence==action.InputSequence);
        if(input.Key==0)return;
        if(playerSourceConfirmations.Count==192)playerSourceConfirmations.Dequeue();
        playerSourceConfirmations.Enqueue(new{action.ReceiptId,action.GlobalSequence,SourceSequence=input.Key,
            InputActionId=input.Value.Action,action.ActionId,action.InputSequence,action.Kind,action.DirectDamage,action.DirectHealing,
            action.InputConfirmTime,action.ApplicationTime,action.SourceClock,SourceMana=playerModel.Resource("MANA")});
    }
}
