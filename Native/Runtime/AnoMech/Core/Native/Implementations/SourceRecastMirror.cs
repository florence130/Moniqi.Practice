#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using AnoMech.Core.Combat;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Core.Native.Implementations;

internal sealed record NativeRecastGroups(int Primary,int Additional,int LevelCharges,int CapCharges);
internal sealed record SourceRecastBinding(uint ActionId,string Key,int Group,int LevelCharges,int CapCharges);
internal sealed record SourceRecastProjection(RecastDetail[] Before,RecastDetail[] After,int[] Mapped,string[] Unsupported);

internal sealed unsafe class SourceRecastMirror
{
    private string? session;
    private uint entity,job;
    private SourceRecastBinding[]? bindings;
    private string[] bindingWarnings=[];
    private string? disabled;
    internal void Reset(){session=null;entity=job=0;bindings=null;bindingWarnings=[];disabled=null;}
    internal bool TryApply(uint sourceEntityId,uint jobId,JsonElement snapshot,Func<IReadOnlyList<CombatJobModelAction>> actions,out string reason, string? selectedProfile = null)
    {
        reason="Native recasts require the matching contained practice, selected level-100 or actual MNK100 owner.";
        if(ZoneControl.Current?.IsContained!=true||!Plugin.Framework.IsInFrameworkUpdateThread)return false;
        var player=Plugin.ObjectTable.LocalPlayer;
        var mnk100=PracticeJobOverride.Current?.ConfirmedMnk100;
        var profile=PracticeJobOverride.Current?.ConfirmedProfile;
        var peer100 = Plugin.Game?.Mode == Game.SessionMode.Peer && Plugin.Game.ActiveScenario is Combat.ICombatEncounter100 &&
            Plugin.Multiplayer is { IsRunning: true, IsHost: false, MyClaimedRole: not null };
        var selected100 = selectedProfile != null && Plugin.Game is { Mode: Game.SessionMode.Local, PartyCombat: null } &&
            PracticeJobOverride.Current?.Active != true && CombatJobCatalog.Find(jobId) is { } jobIdentity &&
            selectedProfile == CombatJobActionPolicy.Level100GaugeProfile(jobIdentity.Key);
        var party100=mnk100==null&&(selected100 || Plugin.Game?.PartyCombat is{OwnsPlayerJobState:true} || peer100)&&
            Plugin.Game?.Player?.EntityId==sourceEntityId&&player?.Level==100;
        var synced80 = profile is { Level: 80 } && PracticeJobOverride.Current?.ConfirmedEquipment80 is { } gear &&
            gear.Practice.JobId == jobId && gear.Sync.IsLevel80();
        var level=(mnk100!=null||party100)?100:synced80?80:90;
        if(Plugin.Game?.ActiveScenario==null||Plugin.Game.LastRun is not{Ended:false}||
            (mnk100!=null?jobId!=20||mnk100.Stats.EntityId!=sourceEntityId:!party100&&(profile==null||profile.JobId!=jobId))||
            player==null||player.EntityId!=sourceEntityId||player.ClassJob.RowId!=jobId||player.Level!=level||
            Plugin.Game.Player?.Proxy?.EntityId!=sourceEntityId)return false;
        try
        {
            var id=snapshot.GetProperty("id").GetString()??throw new InvalidOperationException("Missing source model identity.");
            if(session!=id||entity!=sourceEntityId||job!=jobId)
            {session=id;entity=sourceEntityId;job=jobId;bindings=null;bindingWarnings=[];disabled=null;}
            if(disabled!=null){reason=disabled;return false;}
            var manager=ActionManager.Instance();
            if(manager==null||ActionManager.Addresses.GetRecastGroup.Value==0||ActionManager.Addresses.GetAdditionalRecastGroup.Value==0||
                ActionManager.Addresses.GetMaxCharges.Value==0||ActionManager.Addresses.GetRecastGroupDetail.Value==0)
                throw new InvalidOperationException("Native recast group or charge access is unavailable.");
            if(bindings==null)
            {
                var sheet=Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>();
                NativeRecastGroups? Resolve(uint action)
                {
                    if(!sheet.TryGetRow(action,out var row)||row.IsPvP||row.ClassJobLevel>level)return null;
                    var atLevel=Math.Max(1,(int)ActionManager.GetMaxCharges(action,(byte)level));
                    var current=Math.Max(1,(int)ActionManager.GetMaxCharges(action,0));
                    if(current!=atLevel)throw new InvalidOperationException("Native current-level charges do not match confirmed owner level.");
                    return new(row.CooldownGroup==0?-1:manager->GetRecastGroup((int)ActionType.Action,action),
                        row.AdditionalCooldownGroup==0?-1:manager->GetAdditionalRecastGroup(ActionType.Action,action),
                        atLevel,Math.Max(1,(int)ActionManager.GetMaxCharges(action,100)));
                }
                (bindings,bindingWarnings)=Bind(actions(),Resolve,mnk100,party100,synced80);
            }
            var before=new RecastDetail[80];
            for(var i=0;i<before.Length;i++)
            {
                var pointer=manager->GetRecastGroupDetail(i);
                if(pointer==null)throw new InvalidOperationException("A native recast group address is unavailable.");
                before[i]=*pointer;
            }
            var projection=Project(jobId,snapshot,bindings,before,bindingWarnings,mnk100,party100,synced80);
            RecastDetail Read(int group)
            {
                var pointer=manager->GetRecastGroupDetail(group);
                if(pointer==null)throw new InvalidOperationException("A native recast address was lost.");
                return *pointer;
            }
            void Write(int group,RecastDetail value)
            {
                var pointer=manager->GetRecastGroupDetail(group);
                if(pointer==null)throw new InvalidOperationException("A native recast address was lost.");
                *pointer=value;
            }
            if(!Commit(projection,Read,Write,out reason))return false;
            reason=$"Source cooldowns mirrored into {projection.Mapped.Length} native groups; {projection.Unsupported.Length} unsupported bindings retained unchanged."+
                (projection.Unsupported.Length==0?"":" "+string.Join(" | ",projection.Unsupported.Take(4)));
            return true;
        }
        catch(Exception error){disabled="Native recast mirror disabled for this source model: "+error.Message;reason=disabled;return false;}
    }
    internal bool Commit(SourceRecastProjection projection,Func<int,RecastDetail> read,Action<int,RecastDetail> write,out string reason)
    {
        if(disabled!=null){reason=disabled;return false;}
        try
        {
            if(projection.Before.Length!=80||projection.After.Length!=80||projection.Mapped.Distinct().Count()!=projection.Mapped.Length||
                projection.Mapped.Any(g=>g is <0 or >=80))throw new InvalidOperationException("Invalid typed recast projection layout.");
            for(var i=0;i<80;i++)if(!Same(read(i),projection.Before[i]))throw new InvalidOperationException("Native recast state changed before projection commit.");
            foreach(var group in projection.Mapped)write(group,projection.After[group]);
            for(var i=0;i<80;i++)if(!Same(read(i),projection.After[i]))
                throw new InvalidOperationException("Native recast projection did not read back.");
            reason="Mapped native recast fields and untouched groups read back.";return true;
        }
        catch(Exception error){disabled="Native recast mirror disabled for this source model: "+error.Message;reason=disabled;return false;}
    }
    internal static (SourceRecastBinding[] Bindings,string[] Unsupported) Bind(IReadOnlyList<CombatJobModelAction> actions,Func<uint,NativeRecastGroups?> resolve,CombatMnk100Context? mnk100=null,bool party100=false,bool synced80=false)
    {
        if(mnk100!=null&&!CombatMnk100Profile.Matches(mnk100,mnk100.Profile))throw new InvalidOperationException("Unreviewed MNK100 recast context.");
        if (synced80 && (party100 || mnk100 != null)) throw new InvalidOperationException("Conflicting recast levels.");
        var level=(mnk100!=null||party100)?100:synced80?80:90;
        var result=new List<SourceRecastBinding>();var warnings=new HashSet<string>();
        foreach(var action in actions)
        {
            if(action.ActionId==0||action.UnlockLevel>level||action.LevelResolvedKey!=null&&action.LevelResolvedKey!=action.Key||
                action.Kind=="limitbreak"||resolve(action.ActionId) is not{} native)continue;
            var groups=new[]{native.Primary,native.Additional}.Where(g=>g is >=0 and <80).Distinct().ToArray();
            var keys=new[]{action.CooldownKey,action.SecondaryCooldownKey}.Where(k=>!string.IsNullOrEmpty(k)&&k!="NEVER").Select(k=>k!).Distinct().ToArray();
            if(groups.Contains(57)&&keys.Contains("cd_GCD"))result.Add(new(action.ActionId,"cd_GCD",57,1,1));
            var other=groups.Where(g=>g!=57).ToArray();var privateKeys=keys.Where(k=>k!="cd_GCD").ToArray();
            if(privateKeys.Length==1&&other.Length>0)
            {
                var primary=native.Primary!=57&&other.Contains(native.Primary)?native.Primary:other[0];
                result.Add(new(action.ActionId,privateKeys[0],primary,native.LevelCharges,native.CapCharges));
                foreach(var extra in other.Where(g=>g!=primary))warnings.Add($"{action.ActionId}: native group{extra} has no source cooldown.");
            }
            else if(privateKeys.Length==2&&other.Length==2)
            {
                // Consolation puts its one-second command lock first. The native primary tracks charges.
                if(action.ActionId==16546&&privateKeys is ["cd_CONSOLATION","cd_CONSOLATION_INTERNAL"])
                    Array.Reverse(privateKeys);
                result.Add(new(action.ActionId,privateKeys[0],native.Primary,native.LevelCharges,native.CapCharges));
                result.Add(new(action.ActionId,privateKeys[1],native.Additional,1,1));
            }
            else if(other.Length>0&&privateKeys.Length>1)
                warnings.Add($"{action.ActionId}: multiple source cooldowns cannot map uniquely to native group{string.Join('/',other)}.");
        }
        return (result.Distinct().ToArray(),warnings.ToArray());
    }
    internal static SourceRecastProjection Project(uint jobId,JsonElement snapshot,IReadOnlyList<SourceRecastBinding> bindings,
        IReadOnlyList<RecastDetail> original,IReadOnlyList<string>? bindingWarnings=null,CombatMnk100Context? mnk100=null,bool party100=false,bool synced80=false)
    {
        var identity=CombatJobCatalog.Find(jobId)??throw new InvalidOperationException("Unsupported source recast job.");
        if(original.Count!=80||snapshot.GetProperty("job").GetString()!=identity.Key||
            (synced80 && (party100 || mnk100 != null))||
            (mnk100!=null?!CombatMnk100Profile.AllowsOwnedSnapshot(jobId,snapshot,mnk100):
             snapshot.GetProperty("level").GetInt32()!=(party100?100:synced80?80:90))||
            snapshot.GetProperty("ruleProfile").GetString()!="cn-2026.10.06-shell7.5-additions-v1")
            throw new InvalidOperationException("The native recast owner does not match this versioned source snapshot.");
        var cooldowns=snapshot.GetProperty("cooldowns").EnumerateArray().ToDictionary(c=>c.GetProperty("key").GetString()!,c=>c);
        var before=original.ToArray();var after=original.ToArray();var mapped=new List<int>();var warnings=new List<string>(bindingWarnings??[]);
        foreach(var group in bindings.GroupBy(b=>b.Group))
        {
            if(group.Key is <0 or >=80)throw new InvalidOperationException("Native recast group is outside the typed80-group layout.");
            var entries=group.ToArray();var keys=entries.Select(b=>b.Key).Distinct().ToArray();
            if(keys.Length!=1||entries.Select(b=>(b.LevelCharges,b.CapCharges)).Distinct().Count()!=1)
            {warnings.Add($"group{group.Key}: conflicting source keys or native charges.");continue;}
            var binding=entries[0];
            if(!cooldowns.TryGetValue(binding.Key,out var value))throw new InvalidOperationException("Missing source cooldown "+binding.Key);
            var duration=value.GetProperty("currentStackCd").GetDouble();var maximum=value.GetProperty("maxStacks").GetInt32();
            var stacks=value.GetProperty("stacks").GetDouble();var remaining=value.GetProperty("nextStack").GetDouble();
            if(duration==0&&remaining==0&&stacks==maximum&&maximum is >=0 and <=16&&value.GetProperty("value").GetDouble()==stacks)
            {warnings.Add($"group{group.Key}: zero-duration ready source cooldown retained without a native timer.");continue;}
            if(!double.IsFinite(duration)||duration<=0||duration>86400||maximum is <1 or >16||
                !double.IsFinite(stacks)||stacks!=Math.Floor(stacks)||stacks<0||stacks>maximum||
                value.GetProperty("value").GetDouble()!=stacks||!double.IsFinite(remaining)||remaining<0||remaining>duration+.0001||
                stacks==maximum&&remaining>.0001)
                throw new InvalidOperationException("Invalid source cooldown state: "+binding.Key);
            if(binding.LevelCharges!=maximum||binding.CapCharges<maximum||binding.CapCharges>16)
            {warnings.Add($"group{group.Key}: source{maximum} charges differ from native level/cap {binding.LevelCharges}/{binding.CapCharges}.");continue;}
            var next=before[group.Key];next.ActionId=entries.Any(b=>b.ActionId==next.ActionId)?next.ActionId:binding.ActionId;
            next.IsActive=stacks<maximum;
            next.Total=next.IsActive?checked((float)(duration*binding.CapCharges)):0;
            next.Elapsed=0;
            if(next.IsActive)
            {
                // CoolDown.restore can carry a sub-tick remainder into the next stack. A fresh
                // spend at that boundary must retain exactly the credit for the available stacks.
                var progress=Math.Max(0,duration-remaining);
                next.Elapsed=checked((float)(duration*stacks+progress));
                // A positive source timer must not round up to another charge in the float gauge.
                var boundary=(float)(duration*(stacks+1));
                if(remaining>0&&next.Elapsed>=boundary&&boundary>0)
                    next.Elapsed=MathF.BitDecrement(boundary);
            }
            if(!float.IsFinite(next.Total)||!float.IsFinite(next.Elapsed)||next.Elapsed<0||next.Elapsed>next.Total)
                throw new InvalidOperationException("The source recast cannot fit the native charge representation.");
            after[group.Key]=next;mapped.Add(group.Key);
        }
        return new(before,after,mapped.ToArray(),warnings.Distinct().ToArray());
    }
    internal static void ApplyFixture(Span<RecastDetail> destination,SourceRecastProjection projection)
    {
        if(destination.Length!=80||projection.Before.Length!=80||projection.After.Length!=80)
            throw new InvalidOperationException("Recast projection fixture changed before commit.");
        for(var i=0;i<80;i++)if(!Same(destination[i],projection.Before[i]))throw new InvalidOperationException("Recast projection fixture changed before commit.");
        foreach(var group in projection.Mapped)destination[group]=projection.After[group];
    }
    private static bool Same(RecastDetail left,RecastDetail right)=>MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref left,1))
        .SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref right,1)));
}
