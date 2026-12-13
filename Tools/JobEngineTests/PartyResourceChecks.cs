using System.Text.Json;
using Moniqi.JobEngine;

internal static class PartyResourceChecks
{
    public static void Run()
    {
        using var engine=new EngineSession();int count=0;
        JsonElement Call(object request)=>JsonDocument.Parse(engine.Dispatch(JsonSerializer.Serialize(request))).RootElement.Clone();
        void Check(bool ok,string reason){if(!ok)throw new Exception(reason);count++;}
        JsonElement Snapshot(string id)=>Call(new{op="snapshot",id});
        double Resource(string id,string key)=>Snapshot(id).GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()==key).GetProperty("value").GetDouble();
        void Step(string id,double seconds)=>Call(new{op="advance",id,seconds});
        void Create(string id,string job)=>Call(new{op="create",id,job,ownedParty=true,stats=new{procMode="Always"}});
        void Press(string id,string action,string sequence)
        {
            var selected=Call(new{op="resolveAction",id,action}).GetProperty("action").GetString();
            Check(Call(new{op="press",id,action=selected,sequence}).GetProperty("accepted").GetBoolean(),action+" uses the original source input");
        }
        JsonElement Grant(string id,string key)=>Snapshot(id).GetProperty("partyResourceGrants").EnumerateArray().Last(g=>g.GetProperty("resource").GetString()==key);
        JsonElement Observe(string id,JsonElement grant,string receipt,string caster,string kind="weaponskill",bool self=false,double? at=null,bool damage=true)
        {
            var time=at??Snapshot(id).GetProperty("time").GetDouble();
            return Call(new{op="partyAction",id,receipt,caster,kind,self,casterJob=21,directDamage=damage,directHealing=false,
                revision=grant.GetProperty("revision").GetInt64(),sequence=grant.GetProperty("sequence").GetString(),confirmTime=time-.1,applicationTime=time});
        }
        Create("mnk","MNK");Press("mnk","BROTHERHOOD","bh");Step("mnk",1);
        var bh=Grant("mnk","MEDITATIVE_BROTHERHOOD");
        Press("mnk","BOOTSHINE","own");Step("mnk",1);
        Check(Resource("mnk","CHAKRA")==6,"Owned MNK own enhanced gain remains, without seven imaginary party rolls: "+Resource("mnk","CHAKRA"));
        Check(Observe("mnk",bh,"war-1","war").GetProperty("observed").GetBoolean()&&Resource("mnk","CHAKRA")==7,"Actual foreign weaponskill uses the original source Chakra roll");
        Check(Observe("mnk",bh,"war-1","war").GetProperty("duplicate").GetBoolean()&&Resource("mnk","CHAKRA")==7,"Repeated native receipt cannot roll again");
        Check(!Observe("mnk",bh,"ability","war","ability").GetProperty("observed").GetBoolean(),"MNK does not infer GCD eligibility from cooldown");
        Check(!Observe("mnk",bh,"heal","whm","spell",damage:false).GetProperty("observed").GetBoolean(),"Current CN hit profile requires a direct damaging hit");
        Check(!Observe("mnk",bh,"own","mnk",self:true).GetProperty("observed").GetBoolean(),"MNK own source callback cannot be counted twice");
        Create("dnc","DNC");foreach(var action in new[]{"STANDARD_STEP","EMBOITE","STANDARD_STEP"}){Press("dnc",action,action+Snapshot("dnc").GetProperty("time").GetDouble());Step("dnc",2);}
        var partner=Grant("dnc","ESPRIT_PARTNER");var before=Resource("dnc","ESPRIT_GAUGE");
        Press("dnc","CASCADE","cascade");Step("dnc",2);
        Check(Resource("dnc","ESPRIT_GAUGE")==before+5,"DNC own gain remains without imaginary partner gain");
        var esprit=Observe("dnc",partner,"party-1","partner");
        Check(esprit.GetProperty("observed").GetBoolean()&&esprit.GetProperty("referenceProbability").GetBoolean()&&Resource("dnc","ESPRIT_GAUGE")==before+15,"Actual partner action uses original reference Esprit roll");
        Check(Observe("dnc",partner,"party-1","partner").GetProperty("duplicate").GetBoolean()&&Resource("dnc","ESPRIT_GAUGE")==before+15,"One party input cannot roll twice");
        Create("rpr","RPR");Press("rpr","ARCANE_CIRCLE","circle");Step("rpr",1);var circle=Grant("rpr","CIRCLE_OF_SACRIFICE");
        Press("rpr","SLICE","slice");Step("rpr",1);
        Check(Resource("rpr","IMMORTAL_SACRIFICE")==0,"RPR waits for actual native confirmation in owned party mode");
        Check(Observe("rpr",circle,"one","first").GetProperty("observed").GetBoolean()&&Resource("rpr","IMMORTAL_SACRIFICE")==1,"First real Circle participant uses original timed grant");
        Check(!Observe("rpr",circle,"two","first").GetProperty("observed").GetBoolean()&&Resource("rpr","IMMORTAL_SACRIFICE")==1,"One participant contributes at most once per Circle");
        Check(Observe("rpr",circle,"own","self",self:true).GetProperty("observed").GetBoolean()&&Resource("rpr","CIRCLE_OF_SACRIFICE")==0,"RPR self confirmed hit contributes once and consumes only its scalar flag");
        Check(Observe("rpr",circle,"third","third","ability").GetProperty("observed").GetBoolean()&&Resource("rpr","IMMORTAL_SACRIFICE")==3,"Current action/status hit profile admits damaging ability contributions");
        Step("rpr",4);
        var end=circle.GetProperty("end").GetDouble();
        Check(Observe("rpr",circle,"historical","fourth",at:end-.01).GetProperty("observed").GetBoolean()&&Resource("rpr","IMMORTAL_SACRIFICE")==4,"Confirmed historical participant need not find current owner scalar active");
        Check(!Observe("rpr",circle,"expired","fifth",at:end).GetProperty("observed").GetBoolean(),"Circle expiry is exclusive at the original source endpoint");
        var actions=Call(new{op="actions",id="dnc"}).GetProperty("actions");
        Check(actions.EnumerateArray().Single(a=>a.GetProperty("key").GetString()=="STANDARD_STEP").GetProperty("secondaryCdName").GetString()=="cd_STANDARD_STEP","Original secondary cooldown identity is exported");
        var cooldown=Snapshot("dnc").GetProperty("cooldowns").EnumerateArray().Single(c=>c.GetProperty("key").GetString()=="cd_STANDARD_STEP");
        Check(cooldown.GetProperty("maxStacks").GetInt32()==1&&cooldown.GetProperty("currentStackCd").GetDouble()==30,"Dynamic source cooldown fields are exported without native arithmetic");
        Console.WriteLine(JsonSerializer.Serialize(new{partyResourceChecks=count}));
    }
}
