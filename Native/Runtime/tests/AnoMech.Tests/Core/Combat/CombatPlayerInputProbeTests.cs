using System.Text.Json;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatPlayerInputProbeTests
{
    private static CombatJobModelAction Action(string key,uint id,bool ready=true,bool combo=true,bool hotbar=true,decimal damage=100,string kind="spell")
        =>new(key,id,ready,0,2.5f,0,JsonSerializer.SerializeToElement(new{}),kind,DamagePotency:damage,ComboReady:combo,HotbarEntry:hotbar);

    [Test]
    public void NativeProbeUsesOnlyReadyLegalDirectDamageHotbarEntries()
    {
        var actions=new[]{Action("ready",1),Action("cooldown",2,ready:false),Action("wrong-combo",3,combo:false),
            Action("pet",4,hotbar:false),Action("pure-dot",5,damage:0),Action("internal",6,kind:"tick")};
        CombatJobActionMetadata? Metadata(uint id)=>new(id,25,5,CanTargetHostile:true,HasTargetPermissions:true);
        Assert.That(CombatPlayerInputProbe.Candidates(actions,Metadata).Select(a=>a.Key),Is.EqualTo(new[]{"ready"}));
    }

    [Test]
    public void MissingOrFriendlyNativePermissionsCannotBecomeAnOffensiveProbe()
    {
        CombatJobActionMetadata? Metadata(uint id)=>id switch
        {
            1=>null,2=>new(id,25,5,CanTargetHostile:false,HasTargetPermissions:true),
            3=>new(id,25,5,HasTargetPermissions:false),4=>new(id,25,5,HasTargetPermissions:true),_=>null
        };
        var actions=Enumerable.Range(1,4).Select(id=>Action("action-"+id,(uint)id)).ToArray();
        Assert.That(CombatPlayerInputProbe.Candidates(actions,Metadata).Select(a=>a.ActionId),Is.EqualTo(new uint[]{4}));
    }
}
