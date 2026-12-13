using System.Text.Json;
using Moniqi.JobEngine;

internal static class GroundEffectChecks
{
    public static void Run()
    {
        using var engine=new EngineSession();int count=0;
        JsonElement Call(object request)=>JsonDocument.Parse(engine.Dispatch(JsonSerializer.Serialize(request))).RootElement.Clone();
        void Check(bool ok,string reason){if(!ok)throw new Exception(reason);count++;}
        JsonElement Snapshot(string id)=>Call(new{op="snapshot",id});
        double Resource(string id)=>Snapshot(id).GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()=="LITURGY_OF_THE_BELL").GetProperty("value").GetDouble();
        void Create(string id,bool confirm=true,int recipients=2)
        {
            Call(new{op="create",id,job="WHM",ownedGround=true});
            Check(Call(new{op="press",id,action="LITURGY_OF_THE_BELL",sequence="bell",groundInstance=id,healTargetCount=2}).GetProperty("accepted").GetBoolean(),"Actual source Bell placement accepted");
            if(!confirm)return;
            Check(Call(new{op="confirmGroundEffect",id,origin="bell",instance=id}).GetProperty("confirmed").GetBoolean(),"Exact native ground instance confirms the original resource");
            Call(new{op="groundRecipients",id,resource="LITURGY_OF_THE_BELL",instance=id,count=recipients});
        }
        JsonElement Damage(string id,string sequence,double time,uint damage=1,string? instance=null)=>Call(new{op="confirmedDamage",id,sequence,time,healthDamage=damage,@protected=false,groundInstance=instance??id,healTargetCount=2});
        JsonElement[] Heals(JsonElement state)=>state.GetProperty("events").EnumerateArray().Where(e=>e.GetProperty("kind").GetString()=="healing").Select(e=>e.GetProperty("args")[0]).ToArray();
        Create("timed");
        Check(Damage("timed","hit",.2).GetProperty("queued").GetBoolean()&&Resource("timed")==5,"Future confirmed HP loss queues without early resource consumption");
        var hit=Call(new{op="advance",id="timed",seconds=.3});var pulse=Heals(hit).Single();
        Check(Resource("timed")==4&&pulse.GetProperty("base").GetInt32()==425&&pulse.GetProperty("actionId").GetInt32()==25863,"Original pet-heal potency and shared helper alias are retained");
        Check(pulse.GetProperty("groundEffect").GetProperty("instance").GetString()=="timed"&&pulse.GetProperty("targetCount").GetInt32()==2,"Pulse retains exact ground identity and frozen party count");
        Check(Damage("timed","hit",.2).GetProperty("duplicate").GetBoolean()&&Resource("timed")==4,"Same native receipt cannot trigger twice");
        Damage("timed","rapid",.4);Call(new{op="advance",id="timed",seconds=.2});Check(Resource("timed")==4,"Original one-second helper cooldown rejects rapid damage");
        Damage("timed","later",1.3);Call(new{op="advance",id="timed",seconds=1});Check(Resource("timed")==3,"Later damage uses the original callback and cooldown");
        var expiry=Call(new{op="advance",id="timed",seconds=19});Check(Heals(expiry).Single().GetProperty("base").GetInt32()==636&&Resource("timed")==0,"Natural expiry heals only the remaining three source stacks");
        Create("unconfirmed",false);Damage("unconfirmed","untrusted",0);Check(Resource("unconfirmed")==5,"Predicted placement cannot authorize a native pulse");
        Create("retired");Damage("retired","future",.5);Call(new{op="retireGroundEffect",id="retired",resource="LITURGY_OF_THE_BELL",instance="retired"});
        Check(Heals(Call(new{op="advance",id="retired",seconds=1})).Length==0&&Resource("retired")==5,"Retired placement cancels queued reaction without spending a source stack");
        Create("wrong");Damage("wrong","foreign",0,instance:"other");Check(Resource("wrong")==5,"An old or foreign placement cannot trigger the current Bell");
        Create("manual");Call(new{op="advance",id="manual",seconds=1});
        var actions=Call(new{op="actions",id="manual"}).GetProperty("actions").EnumerateArray().ToArray();
        var pop=actions.Single(a=>a.GetProperty("key").GetString()=="LITURGY_POP");var trigger=actions.Single(a=>a.GetProperty("key").GetString()=="LITURGY_TRIGGER");
        Check(pop.GetProperty("id").ValueKind==JsonValueKind.Null&&pop.GetProperty("nativeInputActionId").GetInt32()==28509&&trigger.GetProperty("nativeInputActionId").ValueKind==JsonValueKind.Null,"Only the real manual dismissal has a native input alias");
        var dismissed=Call(new{op="press",id="manual",action="LITURGY_POP",sequence="dismiss",healTargetCount=2});
        Check(Heals(dismissed.GetProperty("state")).Single().GetProperty("base").GetInt32()==1060&&Resource("manual")==0,"Manual dismissal retains 212 per remaining stack and consumes the original resource");
        Console.WriteLine(JsonSerializer.Serialize(new{suite="source-ground-effects",checks=count}));
    }
}
