using System.Text.Json;
using Moniqi.JobEngine;

internal static class ActionDataChecks
{
    internal static void Run()
    {
        using var engine=new EngineSession();var checks=0;
        JsonElement Call(object request)=>JsonDocument.Parse(engine.Dispatch(JsonSerializer.Serialize(request))).RootElement.Clone();
        void Check(bool ok,string reason){if(!ok)throw new Exception(reason);checks++;}
        var audit=Call(new{op="actionDataAudit"});Check(audit.GetProperty("jobs").GetArrayLength()==21,"Only standard jobs have executable resolver owners");
        Check(audit.GetProperty("collisions").GetArrayLength()==3,"All retained source-data collisions are explicitly enumerated");
        foreach(var job in audit.GetProperty("resolved").EnumerateArray())
        {
            var id=job.GetProperty("job").GetString()!;Call(new{op="create",id,job=id,level=90});
            var own=job.GetProperty("actions").EnumerateArray().ToDictionary(a=>a.GetProperty("key").GetString()!,a=>a.GetProperty("id"));
            foreach(var action in Call(new{op="actions",id}).GetProperty("actions").EnumerateArray())
                if(own.TryGetValue(action.GetProperty("key").GetString()!,out var expected))
                    Check(action.GetProperty("id").GetRawText()==expected.GetRawText(),id+" own action identity precedes global/shared keys");
            Call(new{op="dispose",id});
        }
        JsonElement Actions(string id)=>Call(new{op="actions",id}).GetProperty("actions");
        void Press(string id,string action,string sequence,double advance)
        {Check(Call(new{op="press",id,action,sequence}).GetProperty("accepted").GetBoolean(),id+" original input "+action);Call(new{op="advance",id,seconds=advance});}
        Call(new{op="create",id="sch",job="SCH"});
        Check(Actions("sch").EnumerateArray().Single(a=>a.GetProperty("key").GetString()=="PHYSICK").GetProperty("id").GetInt32()==190,"SCH Physick is not SMN16230");
        var heal=Call(new{op="press",id="sch",action="PHYSICK",sequence="heal"});Check(heal.GetProperty("accepted").GetBoolean(),"Actual source Physick accepted");
        var healing=Call(new{op="advance",id="sch",seconds=3});
        Check(healing.GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("kind").GetString()=="healing"&&e.GetProperty("args")[0].GetProperty("actionId").GetInt32()==190),"Actual source healing event retains SCH190");
        Press("sch","BROIL_IV","broil",3);Press("sch","AETHERFLOW","af",1);Check(Call(new{op="press",id="sch",action="ENERGY_DRAIN",sequence="ed"}).GetProperty("accepted").GetBoolean(),"Actual SCH Energy Drain accepted");
        var damage=Call(new{op="advance",id="sch",seconds=2});
        Check(damage.GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("kind").GetString()=="damage"&&e.GetProperty("args")[0].GetProperty("actionId").GetInt32()==167),"Actual SCH damage event retains167 instead of SMN16508");
        Call(new{op="create",id="smn",job="SMN"});Press("smn","SUMMON_BAHAMUT","bahamut",16);Press("smn","SUMMON_TITAN_II","titan",7);Press("smn","TOPAZ_RITE","topaz",3);
        Check(Call(new{op="press",id="smn",action="MOUNTAIN_BUSTER",sequence="mountain"}).GetProperty("accepted").GetBoolean(),"Actual source Mountain Buster accepted");
        var mountain=Call(new{op="advance",id="smn",seconds=2});
        Check(mountain.GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("kind").GetString()=="damage"&&e.GetProperty("args")[0].GetProperty("actionId").GetInt32()==25836),"SMN emitted Mountain Buster cannot inherit BLU11428");
        Call(new{op="create",id="pld",job="PLD"});
        Check(Actions("pld").EnumerateArray().Single(a=>a.GetProperty("key").GetString()=="SPIRITS_WITHIN").GetProperty("levelResolvedAction").GetString()=="EXPIACION","Original source level dispatcher resolves PLD upgrade");
        Call(new{op="create",id="dnc",job="DNC",ownedPartner=true});
        var before=Actions("dnc").EnumerateArray().Single(a=>a.GetProperty("key").GetString()=="STANDARD_STEP");
        Press("dnc","STANDARD_STEP","step",2);
        var after=Actions("dnc").EnumerateArray().Single(a=>a.GetProperty("key").GetString()=="STANDARD_STEP");
        Check(before.GetProperty("levelResolvedAction").GetString()==after.GetProperty("levelResolvedAction").GetString()&&
            before.GetProperty("resolvedAction").GetString()!=after.GetProperty("resolvedAction").GetString(),"Conditional dance replacement cannot change static level identity");
        Console.WriteLine(JsonSerializer.Serialize(new{actionDataChecks=checks}));
    }
}
