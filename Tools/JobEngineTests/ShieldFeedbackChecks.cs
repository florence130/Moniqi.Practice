using System.Text.Json;
using Moniqi.JobEngine;

internal static class ShieldFeedbackChecks
{
    public static void Run()
    {
        using var engine=new EngineSession();
        JsonElement Call(object request)=>JsonDocument.Parse(engine.Dispatch(JsonSerializer.Serialize(request))).RootElement.Clone();
        int passed=0;
        void Check(bool result,string reason){if(!result)throw new Exception(reason);passed++;}
        void Step(string id,double seconds)=>Call(new{op="advance",id,seconds});
        double Resource(string id,string key)=>Call(new{op="snapshot",id}).GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()==key).GetProperty("value").GetDouble();
        void Press(string id,string action,string sequence)
        {
            var selected=Call(new{op="resolveAction",id,action}).GetProperty("action").GetString();
            Check(Call(new{op="press",id,action=selected,sequence}).GetProperty("accepted").GetBoolean(),action+" uses the source");
        }
        void Create(string id)
        {
            Call(new{op="create",id,job="SGE",stats=new{procMode="Never"}});
            for(int i=0;i<3;i++){Press(id,"TOXIKON_II","spend"+i);Step(id,3);}
            Check(Resource(id,"ADDERSTING")==0,"Prepare room using actual source Toxikon inputs");
        }
        void Shield(string id,string kind,string sequence)
        {Press(id,"EUKRASIA","euk"+sequence);Step(id,1.1);Press(id,kind,sequence);Step(id,2);}
        void Register(string id,string instance,string origin,string target,int statusId,bool self=false)
            =>Check(Call(new{op="registerConfirmedShield",id,instance,origin,target,statusId,self,amount=1000,duration=30}).GetProperty("registered").GetBoolean(),"Per-target confirmed registration");
        JsonElement Break(string id,string instance,string receipt,string target,int statusId)
            =>Call(new{op="confirmedShieldBreak",id,instance,receipt,execution="damage-"+receipt,target,statusId,absorbed=1000});
        Create("diag");Shield("diag","EUKRASIAN_DIAGNOSIS","first");Register("diag","one","first","target-one",2607);
        Shield("diag","EUKRASIAN_DIAGNOSIS","second");Register("diag","two","second","target-two",2607);
        var before=Call(new{op="actions",id="diag"}).GetRawText();
        Check(Break("diag","one","receipt-one","target-one",2607).GetProperty("triggered").GetBoolean()&&Resource("diag","ADDERSTING")==1,"First target shield invokes original source callback");
        Check(Resource("diag","EUKRASIAN_DIAGNOSIS")==1,"Other attached native shield keeps source aggregate flag");
        Check(Break("diag","one","receipt-one","target-one",2607).GetProperty("duplicate").GetBoolean()&&Resource("diag","ADDERSTING")==1,"Repeated receipt cannot grant twice");
        Check(!Break("diag","one","other-receipt","target-one",2607).GetProperty("triggered").GetBoolean(),"New receipt cannot reuse an exhausted instance");
        Check(Break("diag","two","receipt-two","target-two",2607).GetProperty("triggered").GetBoolean()&&Resource("diag","ADDERSTING")==2,"Second target owns an independent valid callback");
        Check(Resource("diag","EUKRASIAN_DIAGNOSIS")==0,"Last consumed native instance clears aggregate source flag");
        var fakePop=Call(new{op="actions",id="diag"}).GetProperty("actions").EnumerateArray().Single(a=>a.GetProperty("key").GetString()=="EUKRASIAN_DIAGNOSIS_POP").GetProperty("availability");
        Check(fakePop.GetProperty("stacksAvailable").GetInt32()==1,"Native feedback does not consume manual POP cooldown");
        Check(!Break("diag","unregistered","missing","target-three",2607).GetProperty("triggered").GetBoolean(),"Unknown native instance cannot trigger from a global flag");
        Create("group");Shield("group","EUKRASIAN_PROGNOSIS","group");Register("group","other","group","other",2609);Register("group","self","group","self",2609,true);
        Check(!Break("group","other","nonself","other",2609).GetProperty("triggered").GetBoolean()&&Resource("group","ADDERSTING")==0,"Party Eukrasian Prognosis shield break does not grant Addersting");
        Check(Break("group","self","self","self",2609).GetProperty("triggered").GetBoolean()&&Resource("group","ADDERSTING")==1,"Only the caster Eukrasian Prognosis shield invokes source POP");
        Shield("group","EUKRASIAN_DIAGNOSIS","expired");Register("group","expired","expired","old",2607);Step("group",30);
        Check(!Break("group","expired","expired","old",2607).GetProperty("triggered").GetBoolean(),"Expired instance cannot masquerade as a confirmed current break");
        Call(new{op="create",id="crest",job="RPR",level=90});
        Check(Call(new{op="press",id="crest",action="ARCANE_CREST",sequence="crest"}).GetProperty("accepted").GetBoolean(),"Original Arcane Crest source input accepted");
        Check(Resource("crest","CREST_OF_TIME_RETURNED")==0,"Casting Crest cannot start its break-only healing");
        Call(new{op="registerConfirmedShield",id="crest",instance="crest-shield",origin="crest",target="self",statusId=2597,self=true,amount=1000,duration=5});
        var crest=Call(new{op="confirmedShieldBreak",id="crest",receipt="crest-break",execution="incoming",instance="crest-shield",target="self",statusId=2597,absorbed=1000,healTargetCount=2});
        Check(crest.GetProperty("triggered").GetBoolean()&&Resource("crest","CREST_OF_TIME_RETURNED")==1,"Confirmed native Crest invokes original POP and versioned HoT scheduler");
        var ticks=Call(new{op="advance",id="crest",seconds=15}).GetProperty("events").EnumerateArray().Where(e=>e.GetProperty("kind").GetString()=="hot").ToArray();
        Check(ticks.Length==5,"Original global periodic scheduler produces five Crest ticks");
        Check(ticks.All(e=>e.GetProperty("args")[0].GetProperty("actionId").GetInt32()==24404&&e.GetProperty("args")[0].GetProperty("targetCount").GetInt32()==2&&
            e.GetProperty("args")[0].GetProperty("originSequence").GetString()=="shield-break:crest-break"),"Crest ticks retain native action and frozen reaction recipients without a fake POP action");
        Check(Resource("crest","CREST_OF_TIME_RETURNED")==0,"Original HoT duration expires");
        Check(Call(new{op="confirmedShieldBreak",id="crest",receipt="crest-break",execution="incoming",instance="crest-shield",target="self",statusId=2597,absorbed=1000,healTargetCount=2}).GetProperty("duplicate").GetBoolean(),"Crest feedback remains once-only");
        foreach(var key in new[]{"expired-crest","dead-crest"})
        {
            Call(new{op="create",id=key,job="RPR"});Call(new{op="press",id=key,action="ARCANE_CREST",sequence="crest"});
            Call(new{op="registerConfirmedShield",id=key,instance="shield",origin="crest",target="self",statusId=2597,self=true,amount=1000,duration=5});
            if(key=="expired-crest")Step(key,5.01);
            Check(!Call(new{op="confirmedShieldBreak",id=key,receipt="break",execution="hit",instance="shield",target="self",statusId=2597,absorbed=1000,healTargetCount=0}).GetProperty("triggered").GetBoolean(),"Expired or unavailable owner cannot start Crest healing");
            Check(Resource(key,"CREST_OF_TIME_RETURNED")==0,"Invalid native Crest break does not create the HoT status");
        }
        Call(new{op="create",id="grassa",job="PCT",level=90});
        Check(Call(new{op="press",id="grassa",action="TEMPERA_COAT",sequence="coat"}).GetProperty("accepted").GetBoolean(),"Original Coat accepted before conversion");
        Call(new{op="registerConfirmedShield",id="grassa",instance="coat",origin="coat",target="self",statusId=3686,self=true,amount=2000,duration=10});Step("grassa",1);
        Check(Call(new{op="press",id="grassa",action="TEMPERA_GRASSA",sequence="convert"}).GetProperty("accepted").GetBoolean(),"Original Grassa conditional conversion accepted");
        Check(Resource("grassa","TEMPERA_COAT")==0&&Resource("grassa","TEMPERA_GRASSA")==1,"Original source callback transforms Coat into Grassa");
        Check(Call(new{op="retireConfirmedShield",id="grassa",instance="coat",target="self",statusId=3686,conversionOrigin="convert"}).GetProperty("retired").GetBoolean(),"Native-confirmed conversion retires its original instance without POP");
        foreach(var target in new[]{"self","ally-one","ally-two"})Call(new{op="registerConfirmedShield",id="grassa",instance=target,origin="convert",target,statusId=3687,self=target=="self",amount=1000,duration=10});
        double CoatCd()=>Call(new{op="snapshot",id="grassa"}).GetProperty("cooldowns").EnumerateArray().Single(cd=>cd.GetProperty("key").GetString()=="cd_TEMPERA_COAT").GetProperty("nextStack").GetDouble();
        var coatCd=CoatCd();
        Check(!Break("grassa","ally-one","one","ally-one",3687).GetProperty("triggered").GetBoolean()&&CoatCd()==coatCd,"Ally Grassa break cannot grant the owner cooldown reduction");
        Check(Break("grassa","self","owner","self",3687).GetProperty("triggered").GetBoolean()&&CoatCd()==coatCd-30,"Owner Grassa break reuses the original30second reduction callback");
        Check(Resource("grassa","TEMPERA_GRASSA")==1,"An independent surviving party shield remains projected after the owner POP");
        Check(!Break("grassa","coat","late-coat","self",3686).GetProperty("triggered").GetBoolean()&&CoatCd()==coatCd-30,"Retired Coat cannot add its old60second reduction");
        Check(!Break("grassa","ally-two","two","ally-two",3687).GetProperty("triggered").GetBoolean()&&Resource("grassa","TEMPERA_GRASSA")==0,"Last ally shield retires without a second cooldown grant");
        Console.WriteLine(JsonSerializer.Serialize(new{shieldFeedbackChecks=passed}));
    }
}
