#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
namespace AnoMech.Control;
public sealed partial class ClientCombatRuntime
{
    // Offline DSR trace evidence: this records only source-owned model actions that reached
    // CompleteInput. It is intentionally separate from native/player telemetry and is not a
    // retail percentile claim.
    public sealed record RotationTraceEvent(float At, string Phase, uint Actor, uint Job, string Key,
        uint ActionId, string Kind, bool Gcd, bool Healing);
    private readonly List<RotationTraceEvent> rotationTrace = [];
    public IReadOnlyList<RotationTraceEvent> RotationTrace => rotationTrace;

    public bool OwnsRequiredActions => true;
    private EmbeddedJobEngine? liveJobEngine;
    private CombatJobNativeData? liveJobData;
    private CombatJobNativeData? level100JobData;
    private CombatJobNativeData PlayerActionData
    {
        get
        {
            var data = liveJobData ??= CombatJobNativeData.LoadEmbedded();
            return transport?.UsesLevel100Rules == true
                ? level100JobData ??= transport.JobSync.Rules(data) : data;
        }
    }
    private readonly Dictionary<SimPartyNpc, CombatJobModelBridge> liveJobModels = [];
    private sealed record ModelPlan(SimPartyNpc Source, SimCharacter Target, CombatJobModelBridge Model,
        CombatJobModelAction Action, string Sequence, bool Healing, IReadOnlyList<CombatActorToken> Targets,
        IReadOnlyList<CombatActorToken> Friends, bool ConfirmAtRelease = false, Vector3? GroundPosition = null,
        Func<bool>? Valid = null, Action<bool>? OnResolved = null, Action? ConfirmGroupHeal = null,
        CombatJobActionMetadata? HostileInput = null, ManualCombatInput? Manual = null);

    private readonly Dictionary<PartyCastPlan, ModelPlan> modelPlans = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SimPartyNpc, ModelPlan> activeModelPlans = [];
    private double previousModelTime;

    private CombatJobActionMetadata? ModelActionMetadata(uint actionId)
    {
        var observed = PlayerActionData.Action(actionId);
        if ((SelectedTrainingRun || LocalEncounter90 != null || PlayerDragonsong && game.Opening != null) &&
            observed != null && game.Player?.Proxy is { } actor)
            return PlayerTargeting.WithWeaponRange(observed, actor.ClassJob, transport?.JobSync ?? CombatJobSync.Standalone);
        if (observed == null) return null;
        if (Plugin.DataManager?.GetExcelSheet<Lumina.Excel.Sheets.Action>() is not { } actionSheet || !actionSheet.TryGetRow(actionId, out var row))
        {
            if (!RoomCombatPeer) return null;
            var fallbackRange = observed.Range < 0 ? CombatAutoAttackProfiles.Find(playerModelJob)?.Range ?? 3f : observed.Range;
            var fallbackType = observed.AttackType != 0 ? observed.AttackType :
                (byte)(CombatJobCatalog.Find(playerModelJob)?.Role is "healer" or "caster" ? 5 : 1);
            return observed with { Range = fallbackRange, AttackType = fallbackType };
        }
        var range = Range(actionId, row.Range);
        if (range == null && row.Range == -1 && playerModel?.Snapshot.GetProperty("level").GetInt32() == 90 &&
            (Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { SourceOwnsActions: true } || RoomCombatPeer))
            range = CombatAutoAttackProfiles.Find(playerModelJob)?.Range;
        return range is { } distance ? observed with { Range = distance, AttackType = DeliveryAttackType(row.AttackType.RowId, false) } : null;
    }

    internal static IReadOnlyList<CombatActorToken> ManualDamageTargets(SimWorld world, OwnedWorldCombatTransport transport,
        CombatJobModelBridge model, SimCharacter caster, SimCharacter requested, CombatJobActionMetadata row, PlayerTargeting.Area area)
    {
        return ManualCombatInput.AreaTargets(transport, model, caster, requested, row, area, ManualEnemies(world, caster, area.Active));
    }

    private CombatActorToken[] partyBindings = [];

    private IReadOnlyList<CombatActorToken> ModelParty()
    {
        // Plans may retain this roster until release. Never mutate a previously returned array.
        var count = 0;
        List<CombatActorToken>? replacement = null;
        foreach (var member in game.World.Party.AllMembers())
        {
            if (member.Dead || !transport!.TryBind(member, out var token)) continue;
            if (replacement == null && (count == partyBindings.Length || partyBindings[count] != token))
            {
                replacement = new(8);
                for (var i = 0; i < count; ++i) replacement.Add(partyBindings[i]);
            }
            replacement?.Add(token!);
            ++count;
        }
        if (replacement != null) partyBindings = replacement.ToArray();
        else if (count < partyBindings.Length) partyBindings = partyBindings[..count];
        return partyBindings;
    }

    private PartySupportPlan ModelSupport(PartyCastPlan plan)=>new(modelPlans[plan].Target,plan);
    private double ModelWorldTime(CombatJobModelBridge model)=>incomingModelWorldTimes.TryGetValue(model,out var at)?at:previousModelTime;
    // Predicted from the last advance: the shared advance runs every 0.1s or more (about 9/s in the game).
    public double? GcdRemaining(SimPartyNpc source)
        =>liveJobModels.TryGetValue(source,out var model)&&!model.Faulted
            ?Math.Max(0,CombatJobActionPolicy.GcdRemaining(model)-(game.World.Events.Elapsed-ModelWorldTime(model))):null;
    public bool CanQueryOrdinaryActions(SimPartyNpc source)
    {
        if (!liveJobModels.TryGetValue(source, out var model) || model.Faulted || IsP1Preparing ||
            model.BaseNumericProfile.Level != 90 && !model.UsesLevel80JobRules ||
            model.SourceCanAct) return true;
        return CombatJobActionPolicy.InputRecoveryDue(model, game.World.Events.Elapsed - ModelWorldTime(model));
    }
    public double? NextAbilityReady(SimPartyNpc source)
    {
        if (!liveJobModels.TryGetValue(source, out var model) || model.Faulted) return null;
        var cooldowns = model.Cooldowns;
        // One available shared ability makes a positive lower bound impossible. Polling
        // must continue, but it does not require asking the engine for every skill.
        if (cooldowns.Find("cd_SPRINT") is { Charges: > 0 }) return null;
        var roleAction = CombatJobCatalog.Find(source.ClassJob)?.Role switch
        {
            "melee" or "ranged" => "cd_SECOND_WIND",
            "caster" => "cd_ADDLE",
            "tank" => "cd_REPRISAL",
            _ => null
        };
        if (cooldowns.Find(roleAction) is { Charges: > 0 }) return null;

        var lag = game.World.Events.Elapsed - ModelWorldTime(model);
        double? next = null;
        foreach (var action in model.Actions())
        {
            if (action.Kind != "ability") continue;
            if (action.Ready) return 0;
            if (cooldowns.Find(action.CooldownKey) is not { Charges: 0 } cooldown) return null;
            var left = Math.Max(0, cooldown.ReadyIn - lag);
            if (next == null || left < next) next = left;
        }
        return next;
    }

    // Idle-report diagnostic: non-zero resources and the ready actions (BLM stalled 47 s in P4, game run 2026-11-14 18:57).
    public string? DescribeModel(SimPartyNpc source)
    {
        if(!liveJobModels.TryGetValue(source,out var model)||model.Faulted)return null;
        var resources=model.Snapshot.GetProperty("resources").EnumerateArray()
            .Where(r=>r.GetProperty("value").GetDecimal()!=0).Select(r=>$"{r.GetProperty("key").GetString()}={r.GetProperty("value").GetDecimal():0.#}");
        var ready=model.Actions().Where(a=>a.Ready&&a.ComboReady).Select(a=>a.Key);
        return $"gcd={CombatJobActionPolicy.GcdRemaining(model):F2} [{string.Join(" ",resources)}] ready=[{string.Join(" ",ready)}]";
    }
    public bool RequiresMeleeTarget(SimPartyNpc source)
        => liveJobModels.TryGetValue(source, out var model) && !model.Faulted && CombatJobActionPolicy.RequiresMeleeTarget(model);

    private bool HoldingP3JumpFacing(SimCharacter member, float castSeconds = 0) =>
        (game.ActiveScenario is Scenarios.Dragonsong.DragonsongRun run ? run.Current : game.ActiveScenario)
            is Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceScenario phase && phase.HoldingJumpFacing(member, castSeconds);

    internal bool TryPrepareModel(SimPartyNpc source,SimEnemy target,NpcCombatPreset preset,out PartyCastPlan? plan)
    {
        plan=null;if(source.ResurrectionActionLocked || source.ManualActionUntil > game.World.Events.Elapsed || activeModelPlans.ContainsKey(source)||source.Proxy is not{MaxMana:10000}||HoldingP3JumpFacing(source))return false;
        var model=GetOrCreateNpcModel(source, preset);if(model==null||model.Faulted||!transport!.TryBind(target,out var token))return false;
        CatchUpNpcModel(source,model);if(model.Faulted)return false;
        if (LocalEncounter90?.AssignedAbility(source, target) is { } assigned &&
            TryPrepareRequiredModel(source, preset, new(assigned, target, "Encounter role action"), out plan))
            return true;
        if (AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { OpeningPrecast: true } opening)
            return opening.SelectOpeningSpell(game.World, source, model) is { } spell && BuildModelPlan(source, target, model, spell, false, out plan);
        var p1Weave=(UsesP1Offense(preset)||FixedDragoonPlan(source,model)!=null)&&CombatWeave90.Supports(model.Snapshot.GetProperty("job").GetString()!);
        var action=!p1Weave&&NeedsLucidDreaming(source,preset,model)?model.Actions(7562).FirstOrDefault(a=>a.Key=="LUCID_DREAMING"&&a.Ready):null;
        var fight=AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World);
        action??=SelectNpcOffense(source,preset,model,token!,true);
        if (source.ClassJob is 23 or 28 && UsesP6Area(fight, preset.Profile.Level) ||
            source.ClassJob is 19 or 23 or 25 or 28 or 34 && LocalEncounter90 != null)
            action = P6TwoTargetAction(source, target, model, action, id => NpcModelActionMetadata(source, id),
                a => fight != null && (fight.PartyPlanHolds(game.World, source, source.ClassJob, a, model) ??
                    fight.Holds(game.World, source, a.Key, a.RecastSeconds)));
        if (LocalEncounter90 != null)
            action = EncounterAreaGcd(source, target, model, action, id => NpcModelActionMetadata(source, id),
                a => !CombatAttackTarget.CanSubmit(a, NpcModelActionMetadata(source, a.ActionId),
                    source.Position, source.HitboxRadius, target.Position, target.HitboxRadius,
                    source.NeedsCastTravel && !CombatCastMovement.CanWalkDuringCast(source)));
        if(p1Weave&&!UsesP1ReferenceHealer(source,model))action=SelectP1Utility(source,target,preset,model,action)??action;
        if (source.ClassJob is 24 or 28 &&
            SecondHealerDot(source, target, model, action, id => NpcModelActionMetadata(source, id)) is { } dot)
            (action, target) = dot;
        if (action is { DamagePotency: > 0 } && LocalEncounter90 is { } current)
            target = AimEncounterArea(current, source, target, NpcModelActionMetadata(source, action.ActionId));
        if (action == null || !BuildModelPlan(source,target,model,action,false,out plan)) return false;
        if (action.CastSeconds > 0 && !CombatCastMovement.CanWalkDuringCast(source) &&
            source.MoveDestination != null && source.CastMoveDeadline != null &&
            !source.TryPauseNavigationForCast(game.World.Events.Elapsed, action.CastSeconds))
        { modelPlans.Remove(plan!); plan = null; return false; }
        return true;
    }
    private string? requiredRefusal;
    public string? RequiredRefusal=>requiredRefusal;
    private bool RequiredRefused(string why){requiredRefusal=why;return false;}
    public bool TryPrepareRequiredAction(AnoMech.Core.SimObjects.SimWorld world,SimPartyNpc source,NpcCombatPreset preset,PartyActionIntent intent,out PartyCastPlan? plan)
    {
        plan=null;
        if(!ReferenceEquals(world,game.World)||!EnsureOwner())return RequiredRefused("no source owner");requiredRefusal=null;return TryPrepareRequiredModel(source,preset,intent,out plan);
    }
    private CombatJobModelAction? SelectP1Utility(SimPartyNpc source,SimEnemy target,NpcCombatPreset preset,
        CombatJobModelBridge model,CombatJobModelAction? offense)
    {
        if(!transport!.TryBind(target,out _))return null;
        var moving=!CombatCastMovement.CanWalkDuringCast(source)&&source.MoveDestination is{} destination&&Vector3.DistanceSquared(source.Position,destination)>.01f;
        bool Geometry(CombatJobModelAction a)=>CombatAttackTarget.CanSubmit(a,NpcModelActionMetadata(source,a.ActionId),
            source.Position,source.HitboxRadius,target.Position,target.HitboxRadius,moving);
        return CombatWeave90.SelectUtility(model,offense,id=>NpcModelActionMetadata(source,id),
            Geometry,Geometry,NeedsLucidDreaming(source,preset,model));
    }
    private bool NeedsLucidDreaming(SimPartyNpc source,NpcCombatPreset preset,CombatJobModelBridge model)
        =>model.Resource("MANA")<6000&&!(source.ClassJob==25&&preset.Profile.Level==90&&
            (LocalEncounter90 != null || AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)!=null));

    private bool TryPrepareRequiredModel(SimPartyNpc source,NpcCombatPreset preset,PartyActionIntent intent,out PartyCastPlan? plan)
    {
        plan=null;
        if (source.ResurrectionActionLocked) return RequiredRefused("resurrection protection");
        if(source.ClassJob!=preset.JobId||activeModelPlans.ContainsKey(source)||
            GetOrCreateNpcModel(source, preset) is not{Faulted:false} model)return RequiredRefused("model busy or faulted");
        var selected90=preset.Profile.Level==90&&AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)!=null;
        if(selected90&&!model.SourceCanAct)return RequiredRefused("source cannot act now");
        var mitigation=intent.Kind==PartyActionKind.UniversalMitigation;
        var healing=mitigation;
        Vector3? groundPosition=null;
        CombatJobModelAction? selected;
        if(mitigation)
        {
            if(intent.Target!=source||CombatJobCatalog.Find(source.ClassJob) is not{Role:"tank"})return RequiredRefused("mitigation target");
            liveJobData??=CombatJobNativeData.LoadEmbedded();
            selected=CombatJobActionPolicy.SelectUniversalMitigation(CombatJobCatalog.Find(source.ClassJob)!.Key,model,liveJobData,id=>NpcModelActionMetadata(source,id));
        }
        else
        {
            if(!intent.Target.IsActive||intent.Target.Dead||NpcModelActionMetadata(source,intent.ActionId) is not{} metadata)return RequiredRefused("target gone or no metadata");
            if(intent.Target is SimEnemy enemy)
            {
                if(!metadata.CanTargetHostile||!enemy.Targetable||!enemy.SpawnConfig.IsHostile)return RequiredRefused("hostile target not targetable");
            }
            else
            {
                if(!game.World.Party.AllMembers().Contains(intent.Target))return RequiredRefused("target not in party");
                var ground=CombatGroundEffectRules.Embedded.Placement(CombatJobCatalog.Find(source.ClassJob)!.Key,intent.ActionId,preset.Profile.Level);
                if (ground != null && metadata.CastType == 7)
                {
                    groundPosition = intent.Target.Proxy?.Position;
                    if ((source.ClassJob, intent.ActionId) is (24, 25862 or 3569) or (28, 188) && preset.Profile.Level == 90 &&
                        Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true } &&
                        source.Proxy is { } healer)
                    {
                        var center = game.World.Coordinates.ToGlobal(Vector3.Zero);
                        if (Vector3.Distance(healer.Position, center) > ground.PlacementRange) return RequiredRefused("field center out of range");
                        groundPosition = center;
                    }
                    if ((source.ClassJob, intent.ActionId) is (28, 188) or (24, 3569) && preset.Profile.Level == 90 &&
                        Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P4", SourceOwnsActions: true, SourceOwnsP1Support: true } mirage &&
                        mirage.LogTime(game.World) is >= 45f and < 58f)
                    {
                        var blueEye = game.World.Coordinates.ToGlobal(Scenarios.Dragonsong.P4Eyes.DragonsongP4EyesScenario.BlueEye);
                        if (source.Proxy == null || Vector3.Distance(source.Proxy.Position, blueEye) > ground.PlacementRange)
                            return RequiredRefused("blue eye outside field range");
                        groundPosition = blueEye;
                    }
                    if (source.ClassJob == 28 && intent.ActionId == 188 && preset.Profile.Level == 90 &&
                        Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true } fieldFight &&
                        fieldFight.LogTime(game.World) is >= 53f and < 59f && source.Proxy is { } scholar &&
                        game.World.Party.Get(Core.Game.Party.PartyRole.MainTank) is { } tank && tank.IsAlive())
                    {
                        var stack = new Vector3(0, 0, 4);
                        var middle = Vector3.Lerp(tank.Position, stack, .5f);
                        var global = game.World.Coordinates.ToGlobal(middle);
                        if (Vector3.Distance(middle, stack) + 2f <= ground.HealingRadius &&
                            Vector3.Distance(scholar.Position, global) <= ground.PlacementRange) groundPosition = global;
                    }
                }
                else if(intent.Target==source?!metadata.CanTargetSelf:!metadata.CanTargetParty)return RequiredRefused("target kind not allowed");
                if(ground!=null&&groundPosition==null)return RequiredRefused("no ground spot");
                healing=true;
            }
            // Avoid stacking Divine Benison (1218) onto an existing 1218, Shake It Off (1457), or Seraphic Veil (1917) multi-barrier combination.
            if (intent.ActionId == 7432 && (intent.Target.HasStatus(1218) || intent.Target.HasStatus(1457) || intent.Target.HasStatus(1917)))
                return RequiredRefused("benison waiting for existing barrier");
            selected=(selected90?model.Actions(intent.ActionId):model.Actions())
                .FirstOrDefault(a=>a.ActionId==intent.ActionId&&a.Ready&&a.ComboReady);
        }
        if(selected==null||selected.CastSeconds!=0||!BuildModelPlan(source,intent.Target,model,selected,healing,out plan,groundPosition))return RequiredRefused(selected==null?"not ready":selected.CastSeconds!=0?"has a cast time":"plan build failed");
        // A required instant action is only a scheduler reservation until its still-needed release.
        // No source resource/CD mutation exists to roll back when another actor resolves the mechanic.
        modelPlans[plan!]=modelPlans[plan!] with {ConfirmAtRelease=true};return true;
    }

    private SimCharacter? SelectDancePartner(SimCharacter dancer, CombatJobActionMetadata? metadata)
    {
        if (metadata == null) return null;
        return game.World.Party.AllMembers().Where(member =>
                (dancer is not SimPartyNpc || game.World.Party.DancePartnerSeat == -1 || member == game.World.Party.ChosenDancePartner()) &&
                member != dancer && !member.Dead && member.Proxy is { Exists: true } &&
                Vector3.Distance(dancer.Position, member.Position) <= metadata.EffectiveRange + dancer.HitboxRadius + member.HitboxRadius)
            .OrderBy(member => CombatJobCatalog.Find(member.Proxy!.ClassJob)?.Role is "melee" or "ranged" or "caster" ? 0 : 1)
            .FirstOrDefault();
    }

    internal static SimCharacter? SelectAstrologianCardTarget(uint card, SimCharacter source,
        IEnumerable<SimCharacter> party, CombatJobActionMetadata? metadata)
    {
        if (card is not (37023 or 37026) || metadata is not { HasTargetPermissions: true, CanTargetParty: true } ||
            !source.IsAlive()) return null;
        int Rank(SimCharacter member) => CombatJobCatalog.Find(member.Proxy!.ClassJob)?.Role switch
        {
            "melee" when card == 37023 => 0,
            "ranged" or "caster" when card == 37026 => 0,
            "tank" when card == 37023 => 1,
            "healer" when card == 37026 => 1,
            _ => 2
        };
        return party.Where(member => member.IsAlive() && member.IsActive && member.Proxy is { Exists: true } &&
                (source != member || metadata.CanTargetSelf) && Vector3.Distance(source.Position, member.Position) <=
                metadata.EffectiveRange + source.HitboxRadius + member.HitboxRadius)
            .OrderBy(Rank).FirstOrDefault();
    }

    private (CombatJobModelAction Action, SimCharacter Target)? AstrologianEyeHeal(SimCharacter source,
        CombatJobModelBridge model, Func<uint, CombatJobActionMetadata?> metadata)
    {
        if (Scenarios.Dragonsong.DragonsongFight.Of(game.World) is not { UsesNidhoggHealerPair: true } fight ||
            model.Snapshot.GetProperty("level").GetInt32() != 90) return null;
        var group = AstrologianEyeRecovery(source, model, metadata);
        if (group?.ActionId == 16553) return (group, source);
        if (fight.GroupHealApproaching(game.World, source, 3614) && CanWeaveP1Support(ProjectedGcdRemaining(model)) &&
            metadata(3614) is { CanTargetParty: true } row && fight.EyeDignityTarget(game.World, source, row.EffectiveRange) is { } patient &&
            model.Actions(3614).FirstOrDefault(a => a.ActionId == 3614 && a.Ready) is { } dignity) return (dignity, patient);
        return group == null ? null : (group, source);
    }

    private CombatJobModelAction? AstrologianEyeRecovery(SimCharacter source, CombatJobModelBridge model,
        Func<uint, CombatJobActionMetadata?> metadata)
    {
        if (Scenarios.Dragonsong.DragonsongFight.Of(game.World) is not { UsesNidhoggHealerPair: true } fight ||
            model.Snapshot.GetProperty("level").GetInt32() != 90) return null;
        // The Eye shares damage only among non-jumpers. Reuse the same HP, barrier, movement
        // and radius checks as the other healers before spending a damage GCD.
        foreach (var id in AstrologianEyeActions)
        {
            if (!fight.GroupHealApproaching(game.World, source, id) ||
                id == 16553 && !CanWeaveP1Support(ProjectedGcdRemaining(model)) ||
                metadata(id) is not { CanTargetSelf: true, EffectRange: > 0 } row) continue;
            var action = model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready && a.AoeHeal &&
                (a.CastSeconds == 0 || source is not SimPlayer { IsMoving: true }));
            if (action != null && fight.NextGroupHealSlot(game.World, source, id, action.CastSeconds, row.EffectRange) != null)
                return action;
        }
        return null;
    }

    private static readonly uint[] AstrologianEyeActions = [16553, 3600];

    private bool TrySelectAstrologianCard(SimCharacter source, CombatJobModelBridge model,
        Func<uint, CombatJobActionMetadata?> metadata, out CombatJobModelAction? card, out SimCharacter? recipient)
    {
        card = null;
        recipient = null;
        if (model.Snapshot.GetProperty("level").GetInt32() != 90 || model.Resource("ARCANA_1") == 0 ||
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is not { SourceOwnsActions: true, SourceOwnsP1Support: true } fight ||
            !CanWeaveP1Support(ProjectedGcdRemaining(model)) || Scenarios.Dragonsong.DragonsongPartyCombat.CeaseFire(game.World) ||
            Scenarios.Dragonsong.DragonsongPartyCombat.Target(game.World, source) is not { Targetable: true } ||
            fight.ObservesRaidwide(game.World, 2.5f) || game.World.Party.ActiveMembers().Any(member =>
                !member.IsAlive() || member.Health < .45m * member.MaxHealth)) return false;
        uint id = model.Resource("NEXT_DRAW") == 0 ? 37023u : 37026u;
        card = model.Actions(id).FirstOrDefault(action => action.ActionId == id && action.Ready);
        if (card == null) return false;
        recipient = SelectAstrologianCardTarget(id, source, game.World.Party.ActiveMembers(), metadata(id));
        return recipient != null;
    }

    internal CombatJobModelBridge? RoomVitalCalculator => playerModel ?? liveJobModels.Values.FirstOrDefault();

    private void ClearModels()
    {
        var cleanup = new CleanupSteps();
        ReleaseModels(cleanup);
        cleanup.ThrowIfFailed();
    }

    private void ReleaseModels(CleanupSteps cleanup)
    {
        encounterFairies.Clear();
        releasedHeals.Clear();
        scholarRecoveryAt.Clear();
        cleanup.Run(() => transport?.RetireEncounterHealthCaps());
        if (RoomCombatHost) cleanup.Run(() => transport?.RetireRoomVitals());
        cleanup.Run(ClearP1Preparation);
        cleanup.Run(ClearFixedDragoonPlans);
        cleanup.Run(() => ConfigureShieldFeedback(null));
        cleanup.Run(() => ConfigureIncomingFeedback(null));
        cleanup.Run(() => ConfigureResurrectionFeedback(null));
        cleanup.Run(ClearPartyResources);
        cleanup.Run(ClearPartyBuffs);
        cleanup.Run(() => transport?.ClearPreparedNpcs());
        ClearPlayerModel(cleanup);
        encounterGear.Clear();
        encounterRoster = null;
        pendingVitals.Clear();
        assistedCasts.Clear();
        assistedFinished.Clear();
        incomingModelWorldTimes.Clear();
        foreach (var model in liveJobModels.Values) cleanup.Release(model);
        liveJobModels.Clear();
        partyBindings = [];
        modelPlans.Clear();
        activeModelPlans.Clear();
        cleanup.Release(liveJobEngine);
        liveJobEngine = null;
    }
}
