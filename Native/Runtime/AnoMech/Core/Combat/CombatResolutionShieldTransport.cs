using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport : ICombatShieldTransport
{
    private sealed record ExactShield(CombatActorToken Source,CombatActorToken Target,Guid OriginalBarrierExecution,CombatShieldKey Key,SimStatus Status,long StatusRevision,double Expiry, bool SelectedDsrShake = false, bool DsrCriticalAdlo = false, bool SelectedDsrSeraphicVeil = false);
    internal CombatBarrierOrderProfile BarrierOrderProfile { get; init; }
    private bool UsesPartyBarrierOrder100 => BarrierOrderProfile == CombatBarrierOrderProfile.Party100V1 || UsesLevel100Rules;
    private readonly CombatShieldLedger exactShields=new();
    private readonly Dictionary<CombatActorToken,List<ExactShield>> shieldOwners=new();
    private long shieldGeneration=long.MinValue;
    private static CombatShieldActor ShieldActor(CombatActorToken token)=>new(token.WorldId,token.Generation,token.InstanceId,token.EntityId);
    private readonly HashSet<ushort> practiceBarriers = [];
    private bool IsShieldStatus(ushort id)=>practiceBarriers.Contains(id) || UsesPartyBarrierOrder100 && id == 1362 || UsesLevel100Rules && id is (3830 or 1218 or 3903) || id is 1898 or 297 or 1918 or 2607 or 2608 or 2609 || CombatHealerBarrierRules.LoadEmbedded().ContainsStatus(id)||CombatHealerBarrierRules.LoadPet().ContainsStatus(id)||CombatLayeredBarrierRules.Embedded.IsShield(id)||CombatPercentBarrierRules.Embedded.ContainsStatus(id)||Mitigation.ByStatusId.TryGetValue(id,out var m)&&m.IsShield;
    private bool ShieldReady(out string reason)
    {
        reason="Owned Framework world required.";if(!Ready)return false;
        if(shieldGeneration!=generation()) { ClearExactShields();shieldGeneration=generation();exactShields.Reset(worldId,shieldGeneration); }
        exactShields.Expire(world.Events.Elapsed);
        foreach(var pair in shieldOwners.ToArray())
        {
            foreach(var tracked in pair.Value.ToArray())
            {
                if(!TryRead(tracked.Target,out _,out _))
                {exactShields.Dispel(tracked.Key);pair.Value.Remove(tracked);continue;}
                var target=Get(tracked.Target).Actor;
                if(!TryRead(tracked.Source,out _,out _)||!tracked.Status.IsActive||tracked.Expiry<=world.Events.Elapsed)
                {
                    exactShields.Dispel(tracked.Key);
                    if (tracked.Status.IsActive)
                    {
                        if (UsesLevel100Rules && tracked.Key.StatusId == 3903 && tracked.Expiry <= world.Events.Elapsed)
                            tracked.Status.End(Game.StatusLossReason.Expired);
                        else tracked.Status.Despawn();
                    }
                    pair.Value.Remove(tracked);target.RefreshExactShieldDisplay(this);
                }
            }
            if(pair.Value.Count==0)shieldOwners.Remove(pair.Key);
        }
        reason="";return true;
    }
    private bool Census(CombatActorToken token,IReadOnlyList<ExactShield>? tracked,out string reason,bool ownedCorpse=false, bool reconcileDisplay=false)
    {
        reason="Unregistered or mismatched native/logical shield.";
        if(!TryRead(token,out var state,out _)||state==null||state.MaxHealth==0||!state.Alive&&!(ownedCorpse&&state is{Health:0,PartyMember:true,Hostile:false}&&Get(token).Actor is (SimPartyNpc or SimPlayer or SimNetworkPuppet) and {Dead:true}))return false;
        var b=Get(token);
        var logical=b.Actor.ActiveStatuses.Where(s=>IsShieldStatus(s.StatusId)).ToArray();
        var expected=tracked??[];
        if(logical.Length!=expected.Count||expected.Any(s=>!logical.Any(l=>ReferenceEquals(l,s.Status))||s.Status.Revision!=s.StatusRevision||
            !ReferenceEquals(b.Actor.FindStatus((ushort)s.Key.StatusId,Get(s.Source).Actor.GameObjectId),s.Status)))return false;
        if (reconcileDisplay && expected.Count != 0) b.Actor.FlushPendingStatuses();
        if(b.Proxy is ICombatStatusReadback readback)
        {
            var native=readback.ReadCombatStatuses();if(native==null)return false;
            var shields=native.Where(s=>IsShieldStatus(s.StatusId)).ToArray();
            if(shields.Length!=expected.Count||expected.Any(s=>shields.Count(n=>n.StatusId==s.Key.StatusId&&n.SourceEntityId==s.Source.EntityId)!=1))return false;
        }
        var entries = exactShields.Snapshot(ShieldActor(token));
        var amount = entries.Aggregate(0UL, (sum, entry) => sum + entry.RemainingHp);
        if (amount > uint.MaxValue || b.Proxy is not ICombatShieldReadback hud || hud.ReadCombatShieldPercent() is not { } percent)
            return false;
        var display = SimCharacter.ExactShieldDisplayPercent((uint)amount, state.MaxHealth);
        if (percent != display)
        {
            // Correct a stale display only when the same live, owned layers
            // agree in the model and in the native status list. A HUD-only
            // shield never supplies an amount or permission to clear it.
            if (!reconcileDisplay || expected.Count == 0 || b.Proxy is not ICombatStatusReadback ||
                expected.Count != entries.Count || entries.Any(row => !expected.Any(layer => layer.Key == row.Key))) return false;
            b.Actor.RefreshExactShieldDisplay(this);
            return Census(token, tracked, out reason, ownedCorpse);
        }
        if (reconcileDisplay && amount == 0 && expected.Count == 0 && b.Proxy is ICombatStatusReadback)
            exactShields.RecoverEmpty(ShieldActor(token));
        reason = "";
        return true;
    }

    public bool RegisterExactShield(CombatActorToken source,CombatActorToken target,ushort status,uint absoluteHp,float duration,string evidence,out string reason)
    {
        reason="Only explicit positive exact HP owned NPC shield1457 with finite duration is supported.";
        if(!ShieldReady(out var readyReason)){reason=readyReason;return false;}
        if(status!=1457||absoluteHp==0||!float.IsFinite(duration)||duration<=0||string.IsNullOrWhiteSpace(evidence)||
            !TryRead(source,out var from,out _)||from is not{Alive:true}||!TryRead(target,out var to,out _)||to is not{Alive:true}||
            Get(target).Actor is not SimPartyNpc)return false;
        shieldOwners.TryGetValue(target,out var existing);
        if(!Census(target,existing,out reason))return false;
        if(existing?.Any(s=>!IsTankSupplement(s.Key))==true||absoluteHp>uint.MaxValue-ExactShieldHp(target))
        {reason="An incompatible shield or an excessive total prevents registration.";return false;}
        var key=new CombatShieldKey(ShieldActor(target),source.InstanceId,status);
        if(!exactShields.Register(key,absoluteHp,world.Events.Elapsed,world.Events.Elapsed+duration,CombatShieldReplacement.RejectExisting,evidence))return false;
        var actor=Get(target).Actor;
        var added=actor.AddStatus(status,duration,1,overrideStacks:true,sourceObject:Get(source).Actor.GameObjectId);
        if(added==null){exactShields.Dispel(key);reason="Native logical status attachment rejected.";return false;}
        var tracked=new ExactShield(source,target,Guid.NewGuid(),key,added,added.Revision,world.Events.Elapsed+duration);
        if(existing==null)shieldOwners.Add(target,existing=[]);
        existing.Add(tracked);
        actor.SetExactShieldDisplay(this,()=>exactShields.Snapshot(key.Target).Aggregate(0u,(sum,s)=>checked(sum+s.RemainingHp)));
        actor.RefreshExactShieldDisplay(this);
        if(!Census(target,existing,out reason)){reason="Shield registered but native census/readback uncertain; no retry or consumption allowed.";BlockShield(tracked);return false;}
        reason="Exact HP source-owned shield registered; no percentage-to-HP inference.";return true;
    }
    private void BlockShield(ExactShield tracked)
    {
        var keys=exactShields.Snapshot(tracked.Key.Target).Select(s=>s.Key).ToArray();
        var preview=exactShields.Preview(tracked.Key.Target,0,world.Events.Elapsed,new(true,keys,"Registered ledger keys only; native outcome uncertain"),keys,"single owned shield",out _);
        if(preview!=null)exactShields.MarkUncertain(Guid.NewGuid(),preview);
    }
    private static bool ReviewedDsrHealerShields(IReadOnlyList<ExactShield> tracked, IReadOnlyList<CombatShieldEntry> rows)
    {
        if (rows.Count == 0 || rows.Select(row => row.Key.StatusId).Distinct().Count() != rows.Count) return false;
        foreach (var row in rows)
        {
            switch (row.Key.StatusId)
            {
                case 1218 when row.Evidence == CombatDsrHealerSupportRules.Profile90:
                case 297:
                case 1917 when tracked.Any(s => s.Key == row.Key && s.SelectedDsrSeraphicVeil):
                    break;
                case 1918 when tracked.Any(s => s.Key == row.Key && s.DsrCriticalAdlo && tracked.Any(g =>
                    g.Key.StatusId == 297 && g.DsrCriticalAdlo && g.Source == s.Source &&
                    g.OriginalBarrierExecution == s.OriginalBarrierExecution)):
                    break;
                default:
                    return false;
            }
        }
        return !rows.Any(r => r.Key.StatusId == 1918) || !rows.Any(r => r.Key.StatusId == 1917);
    }
    public bool TryPrepareShield(CombatActorToken target,uint expectedShield,uint beforeShieldDamage,out CombatOwnedShieldPlan? plan,out string reason)
        =>TryPrepareShield(target,expectedShield,beforeShieldDamage,null,"",out plan,out reason);
    public bool TryPrepareShield(CombatActorToken target,uint expectedShield,uint beforeShieldDamage,IReadOnlyList<uint>? statusOrder,string orderEvidence,
        out CombatOwnedShieldPlan? plan,out string reason, bool reconcileDisplay = false)
    {
        plan=null;if(!ShieldReady(out reason))return false;
        shieldOwners.TryGetValue(target,out var tracked);
        if(!Census(target,tracked,out reason, reconcileDisplay: reconcileDisplay)||!TryRead(target,out var actor,out _))return false;
        var rows=exactShields.Snapshot(ShieldActor(target));var sum=rows.Aggregate(0UL,(n,s)=>n+s.RemainingHp);
        if (sum != expectedShield)
        {
            var balances = string.Join(", ", rows.Select(row => $"{row.Key.StatusId}@{row.Key.SourceInstanceId:N}={row.RemainingHp}"));
            reason = $"Expected exact shield {expectedShield} HP, registered {sum} HP on {target.EntityId:X} [{balances}].";
            return false;
        }
        var keys=rows.Select(s=>s.Key).ToArray();
        var damage=actor!.PracticeProtected?0:beforeShieldDamage;
        if(!TryShieldOrder(target,tracked,rows,damage,statusOrder,ref orderEvidence,out var order,out reason))return false;
        var preview=exactShields.Preview(ShieldActor(target),damage,world.Events.Elapsed,
            new(true,keys,"Fresh native HUD and source-aware logical/native shield census"),order,orderEvidence,out reason);
        if(preview==null)return false;plan=new(target,(uint)sum,preview);return true;
    }
    private static bool IsTankSupplement(CombatShieldKey key) => key.StatusId==2680 ||
        key.StatusId==1898 && key.SourceInstanceId!=key.Target.InstanceId;

    // Empty-census grants can coexist with these two independent, non-triggering shields.
    // Still quote the complete ledger so any later balance change invalidates the plan.
    private uint TankSupplementBalance(CombatActorToken target) =>
        shieldOwners.TryGetValue(target,out var layers)&&layers.All(s=>IsTankSupplement(s.Key)) ? ExactShieldHp(target) : 0;

    private bool TryShieldOrder(CombatActorToken target,IReadOnlyList<ExactShield>? tracked,IReadOnlyList<CombatShieldEntry> rows,
        uint damage,IReadOnlyList<uint>? statusOrder,ref string orderEvidence,out CombatShieldKey[] order,out string reason)
    {
        reason="";
        var keys=rows.Select(s=>s.Key).ToArray();
        var sum=rows.Aggregate(0UL,(total,row)=>total+row.RemainingHp);
        order=keys;
        if(statusOrder!=null)
        {
            if(string.IsNullOrWhiteSpace(orderEvidence)||statusOrder.Count!=keys.Length||statusOrder.Distinct().Count()!=keys.Length||
                !keys.Select(k=>k.StatusId).ToHashSet().SetEquals(statusOrder))
            {reason="An explicit complete shield status order and evidence are required.";return false;}
            order=statusOrder.Select(id=>keys.Single(k=>k.StatusId==id)).ToArray();
        }
        else if (JobSync != CombatJobSync.Standalone &&
            rows.Any(r => r.Key.StatusId == 1917 && r.Evidence is FairyHealing80 or FairyHealing90) &&
            keys.All(k => k.StatusId is 1218 or 1362 or 1457 or 1917 or 1918 or 297) &&
            keys.Select(k => k.StatusId).Distinct().Count() == keys.Length &&
            (keys.All(k => k.StatusId != 1457) || tracked?.Any(s => s.SelectedDsrShake) == true))
        {
            order = rows.OrderBy(row => row.Key.StatusId switch { 1917 => 0, 1918 => 2, 297 => 3, _ => 1 })
                .ThenBy(row => row.AppliedAt).ThenBy(row => row.ApplicationOrder).Select(row => row.Key).ToArray();
            orderEvidence = "Seraphic Veil before Shake and Galvanize. Other shield ties use application order (unverified).";
        }
        else if (UsesLevel90Rules && rows.Any(r => r.Key.StatusId == 1362 && r.Evidence == CombatShieldDefinitions.DivineVeil90) &&
            keys.All(k => k.StatusId is 1362 or 1457 or 1918 or 297) &&
            keys.Select(k => k.StatusId).Distinct().Count() == keys.Length &&
            (keys.All(k => k.StatusId != 1457) || tracked?.Any(s => s.SelectedDsrShake) == true))
        {
            // The two tank shields each precede Galvanize. Their mutual order is unverified.
            order = rows.OrderBy(row => row.Key.StatusId switch { 1918 => 1, 297 => 2, _ => 0 })
                .ThenBy(row => row.AppliedAt).ThenBy(row => row.ApplicationOrder).Select(row => row.Key).ToArray();
            orderEvidence = "Veil before Scholar barriers from party observations, Shake before Galvanize. " +
                "Tank shield ties use application order (unverified).";
        }
        else if (UsesPartyBarrierOrder100 &&
            CombatPartyBarrierOrder100.Find(keys.Select(k => k.StatusId).ToArray()) is { } observed)
        {
            order = keys.OrderBy(k => Array.IndexOf(observed.Statuses, k.StatusId)).ToArray();
            orderEvidence = observed.Evidence;
        }
        else if (UsesLevel100Rules && keys.Any(key => key.StatusId == 1917) &&
            CombatPartyBarrierOrder100.HasScholarPartyOrder(keys.Select(key => key.StatusId).ToArray()))
        {
            order = keys.OrderBy(key => CombatPartyBarrierOrder100.ScholarPartyPriority(key.StatusId)).ToArray();
            orderEvidence = CombatPartyBarrierOrder100.ScholarPartyEvidence;
        }
        else if (UsesLevel100Rules && keys.Length > 1 && keys.All(key => key.StatusId is 1218 or 297) &&
            keys.Select(key => key.StatusId).Distinct().Count() == keys.Length)
        {
            order = keys.OrderBy(key => key.StatusId == 1218 ? 0 : 1).ToArray();
            orderEvidence = "6MaK1w4hXbt3cZvQ/6 +41.723 s: Divine Benison 35083 then Galvanize 24868";
        }
        else if (UsesLevel100Rules && keys.Length > 1 && keys.All(key => key.StatusId is 2597 or 1362 or 297) &&
            keys.Select(key => key.StatusId).Distinct().Count() == keys.Length)
        {
            order = keys.OrderBy(key => key.StatusId switch { 2597 => 0, 1362 => 1, _ => 2 }).ToArray();
            orderEvidence = "6MaK1w4hXbt3cZvQ/6 +15.770 s: Crest of Time Borrowed, Divine Veil, Galvanize";
        }
        else if (UsesLevel100Rules && keys.Length == 3 && keys.Select(k => k.StatusId).ToHashSet().SetEquals([1362u, 1918u, 297u]) &&
            tracked != null && tracked.Where(s => s.Key.StatusId is 1918 or 297).Select(s => (s.Source, s.OriginalBarrierExecution)).Distinct().Count() == 1)
        {
            order = keys.OrderBy(key => key.StatusId switch { 1362 => 0, 1918 => 1, _ => 2 }).ToArray();
            orderEvidence = "6MaK1w4hXbt3cZvQ/6 +642.640 s, 40239 on SCH: Divine Veil 22997, Catalyze 66434, Galvanize 0";
        }
        else if (tracked is [var left, var right] && left.Source == right.Source &&
            (left.Key.StatusId, right.Key.StatusId) is (297, 1918) or (1918, 297) &&
            (UsesLevel100Rules || left.DsrCriticalAdlo && right.DsrCriticalAdlo && left.OriginalBarrierExecution == right.OriginalBarrierExecution))
        {
            order = keys.OrderBy(key => CombatHealerBarrierRules.ScholarShieldPriority(key.StatusId)).ToArray();
            orderEvidence = "Catalyze before Galvanize: AC7c3KW9BjwT8mLN/6; refreshed Galvanize: 8twVRLbdkzqMFpy1/1 +308.205 s";
        }
        else if(dsrPetStackTargets.Contains(target)&&keys.Length>1&&keys.Select(k=>k.StatusId).Distinct().Count()==keys.Length&&
            keys.All(k=>CombatHealerBarrierRules.ScholarShieldPriority(k.StatusId)>=0))
        {order=keys.OrderBy(k=>CombatHealerBarrierRules.ScholarShieldPriority(k.StatusId)).ToArray();orderEvidence=CombatHealerBarrierRules.DsrPetStacking90+": Seraphic Veil, Catalyze, Galvanize";}
        else if (dsrPetStackTargets.Contains(target) && tracked is { Count: 2 } &&
            tracked.Any(s => s is { SelectedDsrSeraphicVeil: true, Key.StatusId: 1917 }) &&
            tracked.Any(s => s is { SelectedDsrShake: true, Key.StatusId: 1457 }))
        {
            order = keys.OrderBy(key => key.StatusId == 1917 ? 0 : 1).ToArray();
            orderEvidence = "Seraphic Veil before Shake in both application orders. cXFZCvJL3j8KYM4n-33 at 55210390: 5436/0. " +
                "KhP3V2qRFDYfHZN8-4 target 8 at 474634: 8619/0, then 14668 from Shake at 477230.";
        }
        else if (tracked is [var first, var second, var cover] &&
            first.OriginalBarrierExecution == second.OriginalBarrierExecution && first.Source == second.Source &&
            (first.Key.StatusId, second.Key.StatusId) is (297, 1918) or (1918, 297) &&
            (cover is { SelectedDsrShake: true, Key.StatusId: 1457 } ||
             cover.Key.StatusId == CombatDsrHealerSupportRules.BenisonStatus &&
             rows.Any(row => row.Key == cover.Key && row.Evidence == CombatDsrHealerSupportRules.Profile90)))
        {
            order = [cover.Key, keys.Single(key => key.StatusId == 1918), keys.Single(key => key.StatusId == 297)];
            orderEvidence = cover.SelectedDsrShake
                ? "JTYXp1dVZB3xGaKA-17, target 84: Shake It Off after critical Adloquium"
                : "AC7c3KW9BjwT8mLN-6, target 3 at 1972008: Benison 12216, Catalyze 8352, Galvanize 0";
        }
        else if (tracked is { Count: 2 } && tracked.Any(shield => shield.SelectedDsrShake && shield.Key.StatusId == 1457) &&
            tracked.Any(shield => shield.Key.StatusId == 168 && shield.Source == target))
        {
            order = keys.OrderBy(key => key.StatusId == 168 ? 0 : 1).ToArray();
            orderEvidence = "87nM6pJgxZDXyYzK-22, target 482 at 44156170: Manaward absorbed 18710 and Shake It Off absorbed zero";
        }
        else if (keys.Length == 2 && tracked != null && tracked.Any(shield => shield.SelectedDsrShake && shield.Key.StatusId == 1457) &&
            keys.Any(key => key.StatusId == 297))
        {
            order = keys.OrderBy(key => key.StatusId == 1457 ? 0 : 1).ToArray();
            orderEvidence = CombatShieldDefinitions.DsrShakeProfile + ": Shake It Off before Galvanize";
        }
        else if (UsesLevel90Rules && tracked is { Count: 2 } && rows.Count == 2 &&
            tracked.Any(shield => shield.SelectedDsrShake && shield.Key.StatusId == 1457 && shield.Source != target) &&
            rows.Any(row => row.Key.StatusId == 1898 && row.Key.SourceInstanceId == target.InstanceId &&
                row.Evidence == CombatHealerBarrierRules.ComboProfile))
        {
            order = keys.OrderBy(key => key.StatusId == 1898 ? 0 : 1).ToArray();
            orderEvidence = CombatHealerBarrierRules.DsrShellOrderEvidence;
        }
        else if (UsesLevel90Rules && rows.Count == 2 &&
            rows[0].Key.SourceInstanceId != rows[1].Key.SourceInstanceId &&
            rows.Any(row => row.Key.StatusId == CombatDsrHealerSupportRules.BenisonStatus && row.Evidence == CombatDsrHealerSupportRules.Profile90) &&
            rows.Any(row => row.Key.StatusId == 3365 && row.Evidence == CombatHealerBarrierRules.CurrentProfile))
        {
            // Project the observed relative order only onto this exact pair, regardless of application order.
            order = keys.OrderBy(key => key.StatusId == CombatDsrHealerSupportRules.BenisonStatus ? 0 : 1).ToArray();
            orderEvidence = CombatHealerBarrierRules.DsrHolosOrderEvidence;
        }
        else if (UsesLevel90Rules && tracked != null && rows.Count > 1 &&
            rows.Any(row => row.Key.StatusId == 1178 && row.Key.SourceInstanceId == target.InstanceId &&
                row.Evidence == CombatPercentBarrierRules.CurrentProfile) &&
            ReviewedDsrHealerShields(tracked, rows.Where(row => row.Key.StatusId != 1178).ToArray()))
        {
            order = keys.OrderBy(key => key.StatusId switch { 1178 => 0, 1218 => 1, 1917 or 1918 => 2, _ => 3 }).ToArray();
            orderEvidence = "2Z1pFWzmDcfwQ3LV-3 target 5 at 1189931: TBN 24301, Benison 11807, Galvanize 2082. " +
                "t81byMvQwKdRkX3P-4 at 12666761: TBN, Benison, Seraphic Veil, Galvanize. " +
                "2RhT1P6F4qrXbNHJ-14 target 6 at 7826891 and 8442855: TBN, Benison, Catalyze, Galvanize.";
        }
        else if (rows.Count == 2 && rows.Any(row => row.Key.StatusId == CombatDsrHealerSupportRules.BenisonStatus &&
                row.Evidence == CombatDsrHealerSupportRules.Profile90) && keys.Any(key => key.StatusId == 297))
        {
            // TH9 fight 10, target 91: the bleed used 3,411 Benison and zero Galvanize. The next hit used both.
            order = keys.OrderBy(key => key.StatusId == CombatDsrHealerSupportRules.BenisonStatus ? 0 : 1).ToArray();
            orderEvidence = "TH9p6FDMGnZ3Q87h-10 events 27034-27035, 27240-27241: Divine Benison before Galvanize";
        }
        else if (UsesLevel90Rules && damage < sum && rows.Count == 3 && tracked is { Count: 3 } &&
            rows.FirstOrDefault(row => row.Key.StatusId == 297 && row.Evidence == CombatHealerBarrierRules.CurrentProfile) is { } galvanize &&
            damage >= sum - galvanize.RemainingHp &&
            rows.Any(row => row.Key.StatusId == CombatDsrHealerSupportRules.BenisonStatus && row.Evidence == CombatDsrHealerSupportRules.Profile90) &&
            tracked.Any(shield => shield.SelectedDsrShake && shield.Key.StatusId == 1457 && rows.Any(row => row.Key == shield.Key)))
        {
            // Both reviewed pairs put Galvanize last. Only when both other shields break is their mutual priority irrelevant.
            order = keys.OrderBy(key => key == galvanize.Key).ToArray();
            orderEvidence = CombatShieldDefinitions.DsrShakeProfile + " and TH9p6FDMGnZ3Q87h-10 events 27034-27035: " +
                "Shake It Off and Divine Benison both fully absorbed before Galvanize, in either order";
        }
        else if(keys.Length>1 && damage>0 && damage<sum && keys.Any(IsTankSupplement))
        {
            // Unverified simulation. Spend these non-triggering shields first to avoid granting
            // premature break effects. Preserve the normal order and evidence for every other layer.
            var supplements=rows.Where(r=>IsTankSupplement(r.Key)).OrderByDescending(r=>r.Key.StatusId).ToArray();
            var absorbed=supplements.Aggregate(0u,(total,row)=>checked(total+row.RemainingHp));
            var rest=rows.Where(r=>!IsTankSupplement(r.Key)).ToArray();
            if(!TryShieldOrder(target,tracked?.Where(s=>!IsTankSupplement(s.Key)).ToList(),rest,
                damage>absorbed?damage-absorbed:0,null,ref orderEvidence,out var remaining,out reason))return false;
            order=supplements.Select(r=>r.Key).Concat(remaining).ToArray();
            orderEvidence="Conservative simulation: Stem the Tide, copied Brutal Shell, then existing order. "+orderEvidence;
        }
        else if(keys.Length>1&&damage>0&&damage<sum)
        {
            // Unreviewed combinations consume the barrier buff applied to the recipient first.
            order=rows.OrderBy(row=>row.AppliedAt).ThenBy(row=>row.ApplicationOrder).Select(row=>row.Key).ToArray();
            orderEvidence="Earlier-applied recipient barrier consumes first (unreviewed partial multi-barrier rule)";
        }
        else orderEvidence="Single barrier or zero/full absorption; per-status result is independent of ordering";
        return true;
    }
    public bool ShieldPlanCurrent(CombatOwnedShieldPlan plan,out string reason)
    {
        if(!ShieldReady(out reason)||!exactShields.IsCurrent(plan.Preview)) { reason="Shield quote is no longer current.";return false; }
        shieldOwners.TryGetValue(plan.Target,out var tracked);return Census(plan.Target,tracked,out reason);
    }
    public bool ConsumeShield(Guid executionId,CombatOwnedShieldPlan plan,out string reason)
    {
        if(!ShieldPlanCurrent(plan,out reason))return false;
        CombatConfirmedShieldBreak[] depleted = shieldOwners.TryGetValue(plan.Target, out var owners) ? owners.Where(owner =>
            plan.Preview.Entries.Any(entry => entry.Key == owner.Key && entry.Before > 0 && entry.After == 0 && entry.Absorbed > 0))
            .Select(owner => new CombatConfirmedShieldBreak(Guid.NewGuid(), executionId, owner.OriginalBarrierExecution, owner.Source, owner.Target, owner.Key.StatusId,
                plan.Preview.Entries.Single(entry => entry.Key == owner.Key).Absorbed,world.Events.Elapsed)).ToArray() : [];
        var result=exactShields.Consume(executionId,plan.Preview);reason=result.Reason;if(result.State!="consumed")return false;
        try
        {
            var actor=Get(plan.Target).Actor;
            if(shieldOwners.TryGetValue(plan.Target,out var tracked))
            {
                var remaining=exactShields.Snapshot(ShieldActor(plan.Target)).Select(s=>s.Key).ToHashSet();
                foreach(var shield in tracked.Where(s=>!remaining.Contains(s.Key)).ToArray())
                {shield.Status.Despawn();tracked.Remove(shield);}
                if(tracked.Count==0)shieldOwners.Remove(plan.Target);
            }
            actor.RefreshExactShieldDisplay(this);
            shieldOwners.TryGetValue(plan.Target,out tracked);
            if(Census(plan.Target,tracked,out reason))
            {
                if(depleted.Length>0)pendingShieldBreaks.TryAdd((executionId,plan.Target),new(plan,depleted));
                return true;
            }
        }
        catch(Exception e){reason=e.Message;}
        exactShields.MarkUncertain(executionId,plan.Preview);return false;
    }
    public void MarkShieldUncertain(Guid executionId,CombatOwnedShieldPlan plan)
    {
        pendingShieldBreaks.Remove((executionId,plan.Target));
        exactShields.MarkUncertain(executionId,plan.Preview);
    }
    internal bool HasConfirmedShield(CombatActorToken source, CombatActorToken target, ushort statusId, float minimumRemaining)
    {
        if (!float.IsFinite(minimumRemaining) || minimumRemaining < 0 || !ShieldReady(out _) ||
            !TryRead(source, out _, out _) || !shieldOwners.TryGetValue(target, out var tracked) ||
            !Census(target, tracked, out _, reconcileDisplay: JobSync.IsSynchronized())) return false;
        var rows = exactShields.Snapshot(ShieldActor(target));
        var keys = rows.Select(e => e.Key).ToArray();
        if (exactShields.Preview(ShieldActor(target), 0, world.Events.Elapsed,
            new(true, keys, "Current owned logical/native/HUD census"), keys,
            "Read-only zero-damage readiness", out _) == null) return false;
        return tracked.Any(s => s.Source == source && s.Key.StatusId == statusId &&
            s.Expiry - world.Events.Elapsed > minimumRemaining && s.Status.RemainingTime > minimumRemaining &&
            rows.Any(e => e.Key == s.Key && e.RemainingHp > 0));
    }

    internal bool DeployOpeningGalvanize(CombatActorToken scholar, float radius) => DeployOpeningGalvanize(scholar, scholar, radius, true);

    internal bool DeployOpeningGalvanize(CombatActorToken scholar, CombatActorToken shielded, float radius, bool stackFairy = false)
    {
        if (!float.IsFinite(radius) || radius <= 0 || !ShieldReady(out _) || !TryRead(scholar, out _, out _) ||
            Get(scholar).Proxy.ClassJob != 28 || !HasConfirmedShield(scholar, shielded, 297, 0) ||
            !HasConfirmedShield(scholar, shielded, 1918, 0)) return false;
        var donor = shieldOwners[shielded].Single(s => s.Source == scholar && s.Key.StatusId == 297);
        var amount = exactShields.Snapshot(donor.Key.Target).Single(s => s.Key == donor.Key).RemainingHp;
        var recipients = new List<CombatActorToken>();
        foreach (var member in world.Party.AllMembers())
        {
            if (!TryBind(member, out var to) || to == null || member.Dead ||
                System.Numerics.Vector3.Distance(Get(shielded).Proxy.Position, Get(to).Proxy.Position) > radius + member.HitboxRadius) return false;
            if (to == shielded) continue;
            if (shieldOwners.ContainsKey(to) || !Census(to, null, out _)) return false;
            recipients.Add(to);
        }
        if (recipients.Distinct().Count() != 7) return false;
        var deployed = RegisterPartyShield(scholar, recipients, 297, amount, GalvanizeExpiry(donor), donor.OriginalBarrierExecution,
            "Confirmed Deployment Tactics from opening Adloquium");
        if (stackFairy && deployed) dsrPetStackTargets.Add(scholar);
        return deployed;
    }

    // The visible grant already ages while a seated party waits at time zero.
    // Spreading it during preparation or just after the pull keeps that age.
    private double GalvanizeExpiry(ExactShield donor) =>
        Math.Min(donor.Expiry, world.Events.Elapsed + donor.Status.RemainingTime);

    internal bool DeployGalvanize(CombatActorToken scholar, CombatActorToken shielded, float radius)
    {
        if (!JobSync.IsSynchronized() || !float.IsFinite(radius) || radius <= 0 || !ShieldReady(out _) ||
            !TryRead(scholar, out var source, out _) || source is not { Alive: true, PartyMember: true } ||
            !TryRead(shielded, out var centre, out _) || centre is not { Alive: true, PartyMember: true, Hostile: false } ||
            Get(scholar).Proxy.ClassJob != 28 || !HasConfirmedShield(scholar, shielded, 297, 0)) return false;
        var donor = shieldOwners[shielded].Single(s => s.Source == scholar && s.Key.StatusId == 297);
        var amount = exactShields.Snapshot(donor.Key.Target).Single(s => s.Key == donor.Key).RemainingHp;
        var expiry = GalvanizeExpiry(donor);
        var complete = true;
        foreach (var member in world.Party.ActiveMembers())
        {
            if (member.Dead) continue;
            if (!TryBind(member, out var to) || to == null || !TryRead(to, out var recipient, out _) ||
                recipient is not { Alive: true, PartyMember: true, Hostile: false }) { complete = false; continue; }
            if (Vector3.Distance(centre.Position, recipient.Position) > radius + recipient.HitboxRadius) continue;
            if (to == shielded) continue;
            var tracked = shieldOwners.GetValueOrDefault(to);
            if (!Census(to, tracked, out _, reconcileDisplay: true)) { complete = false; continue; }
            if (!CombatHealerShieldPolicy.Allows(297, amount, exactShields.Snapshot(ShieldActor(to)))) continue;
            var existing = tracked?.SingleOrDefault(s => s.Key.StatusId == 297);
            if (existing != null && (existing.Source != scholar ||
                exactShields.Snapshot(existing.Key.Target).Single(s => s.Key == existing.Key).RemainingHp >= amount)) continue;
            if (!RegisterPartyShield(scholar, [to], 297, amount, expiry, donor.OriginalBarrierExecution,
                    "Deployment Tactics from the original Galvanize", replaceGalvanize: existing != null)) complete = false;
        }
        return complete;
    }

    internal bool DeployDivineVeil100(CombatActorToken paladin, float radius, Guid execution)
    {
        if (!UsesPartyBarrierOrder100 || execution == Guid.Empty || !ShieldReady(out _) ||
            !TryRead(paladin, out var owner, out _) || owner is not { Alive: true } || Get(paladin).Proxy.ClassJob != 19) return false;
        var recipients = new List<CombatActorToken>();
        foreach (var actor in world.Party.ActiveMembers())
        {
            if (System.Numerics.Vector3.Distance(Get(paladin).Actor.Position, actor.Position) > radius + actor.HitboxRadius) continue;
            if (!TryBind(actor, out var to) || to == null) return false;
            shieldOwners.TryGetValue(to, out var present);
            if (!Census(to, present, out var reason) || present?.Any(s => s.Key.StatusId == 1362) == true)
            { DiagnosticLog.Warn($"[DivineVeil] recipient={to.EntityId:X} {reason}"); return false; }
            recipients.Add(to);
        }
        return recipients.Count > 0 && RegisterPartyShield(paladin, recipients, 1362, owner.MaxHealth / 10,
            world.Events.Elapsed + 30, execution, "Party 100 Divine Veil, ten percent of caster maximum HP");
    }

    internal bool RegisterPotencyShield100(CombatActorToken source, CombatActorToken target, uint action, uint amount)
    {
        if (!UsesLevel100Rules || amount == 0 || !ShieldReady(out _) || !TryRead(source, out var caster, out _) ||
            caster is not { Alive: true } || !TryRead(target, out var recipient, out _) || recipient is not { Alive: true, PartyMember: true }) return false;
        ushort status = (action, Get(source).Proxy.ClassJob) switch { (36920, 19) when source == target => 3830, (7432, 24) => 1218, _ => 0 };
        if (status == 0 || !Census(target, shieldOwners.GetValueOrDefault(target), out _)) return false;
        return RegisterPartyShield(source, [target], status, amount, world.Events.Elapsed + 15, Guid.NewGuid(), "Level 100 source potency shield");
    }

    internal bool RegisterPracticeBarrier(CombatActorToken owner, ushort status, uint amount, float seconds)
    {
        if (!UsesLevel100Rules || !ShieldReady(out _) || amount == 0 || seconds <= 0 ||
            !TryRead(owner, out var actor, out _) || actor is not { Alive: true, LocalPlayer: true } ||
            !Census(owner, shieldOwners.GetValueOrDefault(owner), out _)) return false;
        practiceBarriers.Add(status);
        return RegisterPartyShield(owner, [owner], status, amount, world.Events.Elapsed + seconds,
            Guid.NewGuid(), "Solo practice ability", replaceGalvanize: true);
    }

    internal void TickPracticeBarriers()
    {
        if (practiceBarriers.Count > 0 && shieldOwners.Count > 0) ShieldReady(out _);
    }

    internal void TickEncounterBarriers()
    {
        if (JobSync is not (CombatJobSync.Level80Item475V1 or CombatJobSync.Level90Item635V1) || shieldOwners.Count == 0 || !Ready) return;
        var now = world.Events.Elapsed;
        // A status can end between two attacks. Reconcile only changed layers,
        // without reading the entire native status list on every frame.
        foreach (var layers in shieldOwners.Values)
        foreach (var layer in layers)
        {
            if (layer.Status.IsActive && layer.Expiry > now && shieldGeneration == generation() &&
                CurrentProxyBinding(layer.Source) != null && CurrentProxyBinding(layer.Target) != null) continue;
            ShieldReady(out _);
            return;
        }
    }

    private bool RegisterPartyShield(CombatActorToken source, IReadOnlyList<CombatActorToken> recipients, ushort statusId,
        uint amount, double expiry, Guid execution, string evidence, bool replaceGalvanize = false)
    {
        if (!replaceGalvanize && recipients.Any(to => amount > uint.MaxValue - ExactShieldHp(to))) return false;
        var replacement = replaceGalvanize ? CombatShieldReplacement.ReplaceSameKey : CombatShieldReplacement.RejectExisting;
        var grants = recipients.Select(to => new CombatShieldRegistration(new(ShieldActor(to), source.InstanceId, statusId),
            amount, expiry, replacement, evidence)).ToArray();
        if (!exactShields.RegisterBatch(grants, world.Events.Elapsed)) return false;
        try
        {
            foreach (var (to, grant) in recipients.Zip(grants))
            {
                var actor = Get(to).Actor;
                var status = actor.AddStatus(statusId, (float)(expiry - world.Events.Elapsed), 1, true, Get(source).Actor.GameObjectId);
                if (status == null || status.Slot < 0 || status.Hidden)
                { status?.Despawn(); throw new InvalidOperationException("Recipient has no visible shield slot."); }
                if (!shieldOwners.TryGetValue(to, out var tracked)) shieldOwners.Add(to, tracked = []);
                if (replaceGalvanize) tracked.RemoveAll(s => s.Key == grant.Key);
                var fairyVeil = statusId == 1917 && evidence is FairyHealing80 or FairyHealing90;
                tracked.Add(new(source, to, execution, grant.Key, status, status.Revision, expiry,
                    SelectedDsrSeraphicVeil: fairyVeil));
                if (fairyVeil) dsrPetStackTargets.Add(to);
                actor.SetExactShieldDisplay(this, () => ExactShieldHp(to));
                actor.RefreshExactShieldDisplay(this);
                if (!Census(to, tracked, out var reason)) throw new InvalidOperationException(reason);
            }
        }
        catch (Exception error)
        {
            foreach (var (to, grant) in recipients.Zip(grants))
            {
                exactShields.Dispel(grant.Key);
                if (!shieldOwners.TryGetValue(to, out var tracked)) continue;
                foreach (var entry in tracked.Where(s => s.Key == grant.Key).ToArray()) { entry.Status.Despawn(); tracked.Remove(entry); }
                Get(to).Actor.RefreshExactShieldDisplay(this);
                if (tracked.Count == 0) { shieldOwners.Remove(to); Get(to).Actor.ClearExactShieldDisplay(this); }
            }
            DiagnosticLog.Warn("[PartyShield] " + error.Message);
            return false;
        }
        return true;
    }

    public object[] CaptureExactShields()
    {
        if(!ShieldReady(out _))return [];
        return shieldOwners.Values.SelectMany(s=>s).Where(s=>TryRead(s.Target,out _,out _)&&TryRead(s.Source,out _,out _)).Select(s=>(object)new{SourceEntityId=s.Source.EntityId,TargetEntityId=s.Target.EntityId,s.OriginalBarrierExecution,StatusId=s.Key.StatusId,
            RemainingHp=exactShields.Snapshot(s.Key.Target).Where(e=>e.Key==s.Key).Sum(e=>(long)e.RemainingHp),s.Expiry,NativeHud=(Get(s.Target).Proxy as ICombatShieldReadback)?.ReadCombatShieldPercent()}).ToArray();
    }
    public void ClearExactShields()
    {
        foreach(var pair in shieldOwners)
            if(TryRead(pair.Key,out _,out _))
            {
                foreach(var s in pair.Value){exactShields.Dispel(s.Key);s.Status.Despawn();}
                var actor=Get(pair.Key).Actor;actor.RefreshExactShieldDisplay(this);actor.ClearExactShieldDisplay(this);
            }
        shieldOwners.Clear();dsrPetStackTargets.Clear();practiceBarriers.Clear();
        pendingShieldBreaks.Clear();confirmedShieldBreaks.Clear();confirmedShieldReceipts.Clear();ClearLayeredBarrierPlans();
        incomingDamageReceipts.Clear();
        nativeBarrierPlans.Clear();nativeBarrierResults.Clear();
        percentBarrierPlans.Clear();percentBarrierResults.Clear();
        conversionPlans.Clear();conversionResults.Clear();
        if(worldId!=Guid.Empty&&generation()>=0)
        {
            healerBarrierEffects??=new(CombatHealerBarrierRules.LoadEmbedded(),exactShields);
            healerBarrierEffects.Reset(worldId,generation());
            petHealerBarrierEffects??=new(CombatHealerBarrierRules.LoadPet(),exactShields);petHealerBarrierEffects.Reset(worldId,generation());
            comboBarrierEffects??=new(CombatHealerBarrierRules.LoadCombo(),exactShields);comboBarrierEffects.Reset(worldId,generation());
        }
    }
}
