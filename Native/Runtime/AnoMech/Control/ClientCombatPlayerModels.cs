#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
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
            var clientPlayer = local && ReferenceEquals(model, playerModel);
            var resources=state.GetProperty("resources").EnumerateArray().Where(r=>r.GetProperty("value").GetDecimal()>0).Take(16)
                .Select(r=>r.GetProperty("name").GetString()+":"+r.GetProperty("value").GetRawText());
            var cooldowns=state.GetProperty("cooldowns").EnumerateArray().Where(c=>c.GetProperty("nextStack").GetDouble()>0).Take(16)
                .Select(c=>c.GetProperty("key").GetString()+":"+c.GetProperty("nextStack").GetDouble().ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+"s");
            return new(){entityId=entity,classJob=(int)job,name=name,job=CombatJobCatalog.Find(job)?.Key??"",localPlayer=local,
                faulted=model.Faulted||clientPlayer&&playerModelFailure!=null,failure=model.Failure??(clientPlayer?playerModelFailure??playerGaugeFailure:"")??"",
                time=state.GetProperty("time").GetSingle(),appliedEvents=model.AppliedEvents,cancelledTargets=model.CancelledTargets,
                deferredAutoAttacks=model.DeferredAutoAttacks,resources=string.Join(" · ",resources),cooldowns=string.Join(" · ",cooldowns)};
        }
        var result=liveJobModels.Select(pair=>Capture(pair.Key.EntityId,pair.Key.ClassJob,pair.Key.DisplayName,false,pair.Value)).ToList();
        if (game.PartyCombat is { } party)
        {
            if (game.Player is { Proxy: { Exists: true, Level: 100 } proxy } player && party.ExistingPlayerModel(player) is { } existing)
                result.Add(Capture(player.EntityId, proxy.ClassJob, "玩家", true, existing));
        }
        else if (playerModel != null && playerModelActor != null)
            result.Add(Capture(playerModelActor.EntityId, playerModelJob, "玩家", true, playerModel));
        return result.ToArray();
    }
    private CombatJobModelBridge? playerModel;
    internal CombatJobModelBridge? RoomPlayerModel => ReferenceEquals(playerModelActor, game.Player) ? playerModel : null;
    private CombatLevel100Effects? playerEffects;
    private SimPlayer? playerModelActor;
    private uint playerModelJob;
    private readonly Dictionary<uint,string> playerSourceActions=[];
    internal readonly record struct PlayerSourceRequest(uint Action, ulong Target, string Sequence, SimCharacter Recipient,
        float? StrengthSlot, int PhaseGeneration, uint ResolvedAction, DamageEventContext? EncounterContext = null);
    private readonly Dictionary<ushort, PlayerSourceRequest> playerSourceInputs = [];
    internal IReadOnlyDictionary<ushort, PlayerSourceRequest> PlayerSourceInputs => playerSourceInputs;

    public bool PermitsSteeredCast(uint action, ulong target, ushort sequence)
    {
        if (game.PartyCombat is { } party) return party.PermitsSteeredCast(action, target, sequence);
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
    private bool OwnsDsrPlayerModel=>playerModel!=null&&ReferenceEquals(playerModelActor,game.Player)&&owner is{Ended:false}&&ReferenceEquals(owner,game.CombatSession);
    public bool OwnsJobState=>game.PartyCombat?.OwnsPlayerJobState == true || OwnsDsrPlayerModel;
    public bool OwnsAction(PlayerAction action)
    {
        if (game.PartyCombat is { } party) return party.OwnsPlayerAction(action);
        if (!OwnsDsrPlayerModel || action.ActionType != ActionType.Action) return false;
        // The initial catalog serves AI planning. A current native variant can
        // also belong to this job without appearing as a separate catalog row.
        if (playerSourceActions.ContainsKey(action.ActionId)) return true;
        return SharedPlayerRun && playerModel is { SharedLocalInput: true, Faulted: false } model &&
            (manualQueue.MatchesIssued(action) || model.OwnsManualButton(action.ActionId));
    }

    internal static NpcCombatPreset? DragonsongPlayerPreset(NpcCombatPreset baseline,
        IReadOnlyList<uint>? confirmedJobs, IReadOnlyList<uint> visibleJobs)
    {
        // The equipment profile validates the configured roster even while the client is still spawning party proxies.
        var jobs = confirmedJobs is { Count: 8 } ? confirmedJobs : visibleJobs;
        return jobs.Contains(baseline.JobId) && jobs.All(job => CombatJobCatalog.Find(job) != null)
            ? CombatConfiguredPartyAttributes.ComposeNpc(baseline, jobs) : null;
    }

    private void InitializePlayerModel()
    {
        if(playerModel!=null||!(PracticeOverrideActive||DefaultSelectedTraining100||RoomCombatPeer||LocalEncounter90!=null)||game.Player is not{Proxy:{} proxy} player||transport==null||
            !TryPlayerNumericContext(player,out var numeric,out _,out var job,out _)||numeric==null||
            CombatJobCatalog.Find(job) is not{} identity||!NpcCombatPresets.TryGet(job,out var preset)||preset==null||!transport.TryBind(player,out var token))return;
        var mnk100=PracticeJobOverride.Current?.ConfirmedMnk100;
        var actual = LocalEncounter90 != null ? PlayerEquipment90() : PracticeJobOverride.Current?.ConfirmedActualDsr;
        if (LocalEncounter90 != null)
        {
            if (actual == null || proxy.MaxHealth == 0 || proxy.MaxMana != actual.Practice.MaxMana) return;
            if (proxy.MaxHealth != actual.Practice.MaxHealth)
            {
                var original = proxy.MaxHealth;
                if (proxy.Health != original ||
                    !proxy.TrySetDragonsongPlayerMaxHealth(proxy.EntityId, original, actual.Practice.MaxHealth)) return;
                dragonsongPlayerHealth = (proxy, proxy.EntityId, original, actual.Practice.MaxHealth);
            }
        }
        var selectedDsr90=UsesNumericalDsrSupport90(numeric.Level,actual!=null||directHitsEnabled&&(ConfirmedPracticeProfile is {Level:90}||RoomCombatPeer));
        var selectedEncounter = UsesSynchronizedEncounter(numeric.Level, actual != null || directHitsEnabled);
        if (selectedDsr90 && PlayerDragonsong && directHitsEnabled && (RoomCombatPeer || PracticeOverrideActive) &&
            DragonsongPlayerPreset(preset, actual?.ConfiguredPartyJobs, CurrentPartyJobs()) is { } composedPlayer &&
            CombatConfiguredPartyAttributes.FedPartyMaxHealth(preset, composedPlayer) is > 0 and var fedHp &&
            proxy.Health > 0 && proxy.Health == proxy.MaxHealth)
        {
            var originalHp = proxy.MaxHealth;
            if (originalHp != fedHp && proxy.TrySetDragonsongPlayerMaxHealth(proxy.EntityId, originalHp, fedHp))
                dragonsongPlayerHealth = (proxy, proxy.EntityId, originalHp, fedHp);
            if (proxy.MaxHealth == fedHp && PracticeJobOverride.Current is { Active: true } activeOverride)
                activeOverride.EncounterMaxHealth = fedHp;
        }
        if (PlayerDragonsong && directHitsEnabled)
            Core.DiagnosticLog.Info($"[DsrVitals] player initialization job={job} selected={selectedDsr90} configured={actual?.ConfiguredPartyJobs?.Count} visible={string.Join(",", CurrentPartyJobs())} hp={proxy.Health}/{proxy.MaxHealth} encounter={PracticeJobOverride.Current?.EncounterMaxHealth}");
        playerModel=CreatePlayerModel(token!,identity,preset,numeric,actual,mnk100,selectedDsr90,selectedEncounter);
        if (transport.UsesLevel100Rules)
            playerEffects = new(game.World, transport, actor => ManualEnemies(game.World, actor),
                (_, action, reason) => Core.DiagnosticLog.Warn($"[PlayerCombat] {transport.JobSync} action {action}: {reason}"), Retain)
                { RecoveryOrigin = game.World.Events.Elapsed };
        playerModelActor=player;playerModelJob=job;playerSourceActions.Clear();playerSourceInputs.Clear();declinedHostileInputs.Clear();playerModelFailure=null;
        playerModelClock = actual != null && mnk100 == null
            ? CombatPlayerModelClock.ForEquipment(actual, job, numeric.Level, game.World.Events.Elapsed)
            : CombatPlayerModelClock.Select(job, numeric.Level, actual != null, mnk100 != null, game.World.Events.Elapsed);
        SubscribePartyResourceModel(playerModel);
        RegisterPlayerActions(playerModel.Actions(), selectedDsr90 || selectedEncounter);
        SynchronizePlayerModel();
    }
    internal CombatJobModelBridge CreatePlayerModel(CombatActorToken token, CombatJobIdentity identity,
        NpcCombatPreset preset, CombatNumericProfile numeric, CombatEquipment90? actual,
        CombatMnk100Context? mnk100, bool selectedDsr90, bool selectedEncounter = false)
    {
        var modelEngine = liveJobEngine ??= Plugin.PracticeEngines?.Take() ?? new();
        liveJobData ??= CombatJobNativeData.LoadEmbedded();
        var id = "player-" + token.InstanceId.ToString("N");
        if (DefaultSelectedTraining100)
        {
            var synced = CombatSyncedJob.Preset100(identity, player: true);
            if (synced.Job != identity || synced.Numeric != numeric)
                throw new InvalidOperationException("Selected training gear changed before model creation.");
            return synced.Create(modelEngine.Dispatch, transport!, ModelActionMetadata, Retain, id, token, PlayerActionData, true,
                channel => CombatStream("player", channel), () => modelEngine.SessionRevision(id));
        }
        if (selectedDsr90 || selectedEncounter)
        {
            var synced = actual != null
                ? actual.Sync.IsLevel80()
                    ? CombatSyncedJob.Equipped80(actual, preset.Action.Formula)
                    : CombatSyncedJob.Equipped90(actual, preset.Action.Formula)
                : numeric.Level == 80
                    ? CombatSyncedJob.Preset80(identity, CurrentPartyJobs(), player: true)
                    : CombatSyncedJob.Preset90(preset with { Profile = numeric }, CurrentPartyJobs(), player: true);
            if (synced.Job != identity || synced.Numeric != numeric)
                throw new InvalidOperationException("Selected job or equipment changed before model creation.");
            var targetProfile = EncounterTargetProfileFor(numeric.Level, selectedDsr90);
            return synced.Create(modelEngine.Dispatch, transport!, ModelActionMetadata, Retain, id, token, liveJobData,
                true, channel => CombatStream("player", channel), () => modelEngine.SessionRevision(id),
                targetProfile, targetProfile == null ? null : game.World.Events.Elapsed);
        }
        var standalone = actual == null ? null : CombatSyncedJob.Equipped90(actual, preset.Action.Formula, enableMedicine: false);
        var hitAttributes = standalone?.Attributes ?? (mnk100 == null
            ? new CombatHitAttributes(preset.CriticalHit, preset.DirectHit, numeric.Determination, preset.SkillSpeed, preset.SpellSpeed)
            : new(mnk100.Stats.CriticalHit, mnk100.Stats.DirectHit, mnk100.Stats.Determination, mnk100.Stats.SkillSpeed, mnk100.Stats.SpellSpeed));
        var defense = DefenseProfilesFor(identity.Key, numeric.Level, selectedDsr90);
        return new(modelEngine.Dispatch, transport!, ModelActionMetadata, Retain, id, identity.Key, token, numeric, preset.Action.Formula,
            new { skillSpeed = hitAttributes.SkillSpeed, spellSpeed = hitAttributes.SpellSpeed, determination = numeric.Determination,
                criticalHit = hitAttributes.CriticalHit, directHit = hitAttributes.DirectHit },
            DsrDragoonNativeDataFor(identity.Key, numeric.Level, selectedDsr90), localPlayer: true,
            autoAttack: standalone?.Weapon ?? mnk100?.AutoAttack ?? CombatAutoAttackProfiles.Find(identity.JobId), mnk100: mnk100,
            hitSettlement: standalone?.Settlement(channel => CombatStream("player", channel)) ?? StandaloneHits(numeric, hitAttributes, "player"),
            autoApplicationProfile: standalone == null ? null : CombatJobModelBridge.AutoApplication90, sourceRevision: () => modelEngine.SessionRevision(id),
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
        var selected = selectedDsr90 || DefaultSelectedTraining100;
        foreach (var action in actions)
        {
            if (!SourceOwnsPlayerAction(action, selected)) continue;
            playerSourceActions.TryAdd(action.ActionId, action.Key);
            if (selected && playerModel?.AlternateManualButton(action.ActionId) is { } alternate)
                playerSourceActions.TryAdd(alternate, action.Key);
        }
    }

    private bool BeginPlayerModel(PlayerAction action)
        => BeginPlayerModelInput(action, PlayerOwnsP1Support, SynchronizePlayerModel);

    private readonly ManualActionSeat manualQueue = new();
    private readonly record struct PreparedPlayerInput(CombatJobModelAction Skill, CombatJobActionMetadata Row,
        SimCharacter Target, uint ReleaseAction, Func<string, bool> Press);

    internal bool BeginPlayerModelInput(PlayerAction action, bool selectedP1, Action synchronize)
        => BeginPlayerModelInput(action, selectedP1, synchronize, null);

    private bool BeginPlayerModelInput(PlayerAction action, bool selectedP1, Action synchronize, ManualActionQueue.Retry? retry)
    {
        if(!OwnsAction(action))return false;
        if (playerModelActor?.ResurrectionActionLocked == true)
        {
            manualQueue.Cancel(action);
            return true; // Keep ownership so the legacy handler cannot replay a declined press.
        }
        if (manualQueue.Contains(action.SourceSequence)) return true;
        if (playerModel!.Faulted || playerModelFailure != null) return true;
        if (retry == null)
        {
            if (!manualQueue.Observe(action, out var expired)) return true;
            if (expired != 0)
            {
                declinedHostileInputs.Remove(expired);
                if (playerSourceInputs.Remove(expired, out var past)) playerModelCommitted.Remove(past.Sequence);
            }
        }
        AdvanceForPlayerInput(game.World.Events.Elapsed);
        if(playerModel.Faulted||playerModelFailure!=null)return true;
        string? admission = null;
        try
        {
            if(PracticeJobOverride.Current is{OwnsActualDsr:true,ConfirmedActualDsr:null})throw new InvalidOperationException("Actual DSR attributes changed before input.");
            if(action.SourceSequence==0)throw new InvalidOperationException("Source-owned input requires the native request sequence.");
            var level = playerModel.Snapshot.GetProperty("level").GetInt32();
            var shared = level is 80 or 90 or 100 && SharedPlayerRun;
            var fight = AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World);
            PreparedPlayerInput prepared;
            if (shared)
            {
                admission = "selection";
                var model = playerModel;
                var owner = playerModelActor!;
                var world = game.World;
                var candidates = world.Party.AllMembers().Concat(LocalEncounter90 == null || game.Opening != null
                    ? world.Children.OfType<SimEnemy>() : ManualEnemies(world, owner));
                var manual = manualQueue.Prepare(world, transport!, owner, model, action, retry, ModelActionMetadata, candidates,
                    _ => ManualEnemies(world, owner, area: true), null, (next, release) =>
                    {
                        if (!ReferenceEquals(playerModel, model) || !ReferenceEquals(playerModelActor, owner)) return;
                        if (BeginPlayerModelInput(action, selectedP1, synchronize, next) && release != null)
                            CompletePlayerModelInput(release, synchronize);
                    }, out var failure);
                if (manual == null)
                {
                    if (failure != null)
                    {
                        declinedHostileInputs.TryAdd(action.SourceSequence, (action.ActionId, action.TargetId));
                        playerInputFailureContext = new { action.ActionId, action.SourceSequence, action.TargetId, Reason = failure };
                        RestoreDeclinedPlayerInput(synchronize);
                    }
                    return true;
                }
                prepared = new(manual.Skill, manual.Row, manual.Target, manual.ReleaseAction,
                    key => manual.Press(model, key, action.SourceSequence));
            }
            else if (PrepareStandaloneInput(action, selectedP1, level) is { } legacy) prepared = legacy;
            else return true;
            var (selected, metadata, target, releaseAction, press) = prepared;
            var strengthSlot = selected.AoeHeal && level == 90 && selected.ActionId is 133 or 186 && playerModelActor != null
                ? fight?.StrengthGroupHealSlot(game.World, playerModelActor, playerModelJob, selected.ActionId, selected.CastSeconds, metadata.EffectRange) : null;
            var sequence="native-"+(++playerModelInput);
            admission = shared ? sequence : null;
            if (!press(sequence))
            {
                admission = null;
                declinedHostileInputs.Add(action.SourceSequence, (action.ActionId, action.TargetId));
                playerInputFailureContext=new{action.ActionId,action.SourceSequence,selected.Key,
                    EncounterTime=game.World.Events.Elapsed,SourceTime=playerModel.Snapshot.GetProperty("time").GetDouble(),
                    ClockProfile=playerModelClock?.Profile,Availability=selected.Availability.Clone(),playerModel.UnsupportedActionReason};
                var availability = selected.Availability.ToString();
                Core.DiagnosticLog.Info($"[PlayerInputDeclined] action={action.ActionId} key={selected.Key} availability={availability[..Math.Min(240, availability.Length)]} sequence={action.SourceSequence} declined by source availability ({playerModel.UnsupportedActionReason ?? "not ready"}).");
                if (shared) RestoreDeclinedPlayerInput(synchronize);
                else synchronize();
                return true;
            }
            admission = null;
            playerSourceInputs.Add(action.SourceSequence, new(action.ActionId, action.TargetId, sequence, target,
                strengthSlot, fight?.PhaseGeneration ?? -1, releaseAction,
                LocalEncounter90 != null ? game.World.DamageContext : null));
            synchronize();
        }
        catch (InvalidOperationException error) when (admission != null && playerModel.CanDeclineInput(admission))
        {
            declinedHostileInputs.TryAdd(action.SourceSequence, (action.ActionId, action.TargetId));
            playerInputFailureContext = new { action.ActionId, action.SourceSequence, action.TargetId, error.Message };
            Core.DiagnosticLog.Info($"[PlayerInputDeclined] action={action.ActionId} sequence={action.SourceSequence} {error.Message}");
            RestoreDeclinedPlayerInput(synchronize);
        }
        catch(Exception error){playerModelFailure=error.Message;}
        return true;
    }
    private void RestoreDeclinedPlayerInput(Action synchronize)
    {
        if (playerModel is not { Faulted: false, AwaitingInputResponse: false }) return;
        try { synchronize(); }
        catch (Exception error) { Core.DiagnosticLog.Warn($"[PlayerInput] Could not restore the current job display. {error.Message}"); }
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
        if (playerModelActor?.ResurrectionActionLocked == true)
        {
            InterruptPlayerModel(action, synchronize);
            return PlayerActionResponseDisposition.Owned;
        }
        if (manualQueue.TryCommit(action)) return PlayerActionResponseDisposition.Owned;
        AdvanceForPlayerInput(game.World.Events.Elapsed);
        if (playerModel == null || playerModel.Faulted || playerModelFailure != null ||
            !manualQueue.MatchesIssued(action) || !playerSourceInputs.TryGetValue(action.SourceSequence, out var input) || action.Step != PlayerActionStep.Resolved ||
            input.Action != action.ActionId || input.Target != action.TargetId) return PlayerActionResponseDisposition.Uncertain;
        try
        {
            if (playerModelCommitted.Contains(input.Sequence)) return PlayerActionResponseDisposition.Owned;
            var result=playerModel.CompleteInput(input.Sequence);synchronize();
            if (result && playerModelCommitted.Add(input.Sequence) && playerModelActor is { } player)
            {
                if (p1PreparationAttempts.TryGetValue(player, out var preparation) &&
                    preparation.FirstOrDefault(attempt => attempt.Sequence == input.Sequence) is { } attempt)
                    attempt.Released = true;
                playerEffects?.OnReleased(player, input.Recipient, playerModel, input.Sequence, input.ResolvedAction);
                ConfirmEncounterAbility(player, input.Recipient, playerModel, input.Sequence, input.ResolvedAction);
                Core.UserActions.SprintHandler.ApplyConfirmed(player, action, playerModel, input.Sequence);
                if (RoomCombatPeer) Plugin.Multiplayer?.ReportPeerOwnedAction(action with { ActionId = input.ResolvedAction }, input.Recipient);
                if (input.StrengthSlot is { } at && AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P2" } fight &&
                    fight.PhaseGeneration == input.PhaseGeneration) fight.ConfirmGroupHealSlot(player, fight.Phase, input.ResolvedAction, at);
                if (playerModelJob is 19 or 21 or 32 or 37)
                    AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.RecordPlayerTankRecast(player, input.ResolvedAction, game.World.Events.Elapsed);
                if (game.ActiveScenario is DsrScenario scenario) scenario.ObserveSuccessfulAction(player, input.Recipient, input.ResolvedAction);
            }
            return result?PlayerActionResponseDisposition.Owned:PlayerActionResponseDisposition.Uncertain;
        }
        catch(Exception error){playerModelFailure=error.Message;return PlayerActionResponseDisposition.Uncertain;}
    }
    internal void InterruptPlayerModel(PlayerAction action, Action synchronize)
    {
        manualQueue.Cancel(action);
        if (!manualQueue.MatchesIssued(action) || playerModel is not { Faulted: false } || !playerSourceInputs.TryGetValue(action.SourceSequence, out var input) ||
            input.Action != action.ActionId || input.Target != action.TargetId) return;
        AdvanceSelectedPlayerClock(game.World.Events.Elapsed);
        if(playerModel.Faulted||playerModelFailure!=null)return;
        try{playerModel.CancelInput(input.Sequence);synchronize();}catch(Exception error){playerModelFailure=error.Message;}
    }
    private void SynchronizePlayerModel()
    {
        if(playerModel==null||playerModelActor?.Proxy is not{} proxy)return;
        if(PracticeJobOverride.Current is{OwnsActualDsr:true,ConfirmedActualDsr:null})
        {playerModelFailure="Actual DSR context changed; input ownership stopped pending restoration.";return;}
        if(playerModel.Snapshot.GetProperty("level").GetInt32()==100&&PracticeJobOverride.Current?.ConfirmedMnk100==null&&!DefaultSelectedTraining100)
        {playerModelFailure="Actual MNK100 context changed; input ownership stopped pending restoration.";return;}
        var mana=checked((uint)playerModel.Resource("MANA"));
        if(proxy.Mana<mana)playerModelActor.RestoreMana(mana-proxy.Mana);else if(proxy.Mana>mana)playerModelActor.TrySpendMana(proxy.Mana-mana);
        if (LocalEncounter90 != null && Natives.UserActions is not Core.UserActions.UserActions) return;
        var selected90 = UsesNumericalDsrSupport90(playerModel.Snapshot.GetProperty("level").GetInt32(), directHitsEnabled) ||
            UsesSynchronizedEncounter(playerModel.Snapshot.GetProperty("level").GetInt32(), directHitsEnabled);
        var selected100 = DefaultSelectedTraining100 && transport?.JobSync == CombatJobSync.Level100Item735V1;
        var profile = selected100 ? playerModel.LocalGaugeProfile : null;
        var (returnPet, hasOwnedSummon) = SourceJobGaugeMirror.SummonerState(playerModel, playerModelJob, selected90 || selected100);
        var previousGaugeFailure = playerGaugeFailure;
        var previousRecastFailure = playerRecastFailure;
        string? gaugeReason = null, recastReason = null;
        try
        {
            playerGaugeFailure=SourceJobGaugeMirror.TryApply(playerModelActor.EntityId,playerModelJob,playerModel.Snapshot,out gaugeReason,dragoon90Profile:playerModel.DsrDragoonNativeStatusProfile,
                samuraiFollowUps:playerModelJob == 34 && selected90, returnPet:returnPet, localGaugeProfile:profile, hasOwnedArenaSummon:hasOwnedSummon,
                commandPet: playerModel.LocalCommandPet?.ReadyCommandPet)?null:gaugeReason;
        }
        catch (Exception error) when (RoomCombatPeer) { playerGaugeFailure = error.Message; gaugeReason = error.Message; }
        try
        {
            playerRecastFailure=playerRecasts.TryApply(playerModelActor.EntityId,playerModelJob,playerModel.Snapshot,()=>playerModel.Actions(),out recastReason, selectedProfile:profile)?null:recastReason;
        }
        catch (Exception error) when (RoomCombatPeer) { playerRecastFailure = error.Message; recastReason = error.Message; }
        if (playerGaugeFailure != null && previousGaugeFailure != playerGaugeFailure)
            Core.DiagnosticLog.Warn($"[JobGauge] job={playerModelJob} {playerGaugeFailure}");
        if (playerRecastFailure != null && previousRecastFailure != playerRecastFailure)
            Core.DiagnosticLog.Warn($"[JobRecast] job={playerModelJob} {playerRecastFailure}");
        playerRecastStatus=recastReason;
        if(playerModel.Snapshot.GetProperty("level").GetInt32()==100&&(playerGaugeFailure!=null||playerRecastFailure!=null)&&!DefaultSelectedTraining100)
            playerModelFailure="MNK100 native projection stopped: "+(playerGaugeFailure??playerRecastFailure);
    }
    private void ClearPlayerModel()
    {
        peerStatusReported.Clear();
        manualQueue.Clear();
        playerEffects?.Dispose();
        playerEffects = null;
        if (playerModel != null) encounterFairies.Remove(playerModel);
        ResetPlayerAiRunState();
        SourceJobGaugeMirror.RestoreSummonerBuddyPet();
        playerModel?.Dispose();playerModel=null;playerModelActor=null;playerSourceActions.Clear();playerSourceInputs.Clear();declinedHostileInputs.Clear();playerModelCommitted.Clear();playerModelFailure=null;
        // The Eden party owns its player until Game.RetireCombat disposes it.
        if (!Level100RoomPeer || game.PartyCombat == null) Plugin.Multiplayer?.SetPeerLocalCombat(false);
        if (dragonsongPlayerHealth is { } savedHp)
        {
            if (savedHp.Actor.Exists && savedHp.Actor.EntityId == savedHp.Entity && savedHp.Actor.MaxHealth == savedHp.Encounter)
                savedHp.Actor.TrySetDragonsongPlayerMaxHealth(savedHp.Entity, savedHp.Encounter, savedHp.Original);
            if (PracticeJobOverride.Current is { } activeOverride && activeOverride.EncounterMaxHealth == savedHp.Encounter &&
                (!savedHp.Actor.Exists || savedHp.Actor.EntityId != savedHp.Entity || savedHp.Actor.MaxHealth != savedHp.Encounter))
                activeOverride.EncounterMaxHealth = null;
            dragonsongPlayerHealth = null;
        }
        playerGaugeFailure = null;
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
