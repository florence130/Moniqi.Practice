using System.Text.Json;
using Moniqi.JobEngine;

internal static class PartyEffectsChecks
{
    public static void Run()
    {
        using var engine=new EngineSession();
        JsonElement Call(object request)=>JsonDocument.Parse(engine.Dispatch(JsonSerializer.Serialize(request))).RootElement.Clone();
        var count=0;
        void Check(bool value,string reason){if(!value)throw new Exception(reason);count++;}
        var catalog=Call(new{op="buffCatalog"});
        var boss=catalog.GetProperty("bossStatusIds").EnumerateArray().Select(v=>v.GetInt32()).ToArray();
        Check(boss.Contains(1221)&&boss.Contains(3849),"Boss scope catalog comes from source");
        object Window(int statusId,int stacks=1,int[]? targets=null,double end=30,bool ownSource=false)=>new{statusId,stacks,start=0,end,targets,ownSource};
        JsonElement Hit(string id,string job,object[] windows,string action="OVERPOWER",int[]? targets=null)
        {
            Call(new{op="create",id,job});
            Call(new{op="partyEffects",id,windows});
            Call(new{op="press",id,action,sequence="hit",targets=targets??[1,2]});
            return Call(new{op="advance",id,seconds=5}).GetProperty("events").EnumerateArray()
                .First(e=>e.GetProperty("kind").GetString()=="damage"&&e.GetProperty("args")[0].GetProperty("skill").GetString()==action).GetProperty("args")[0];
        }
        double Amount(JsonElement hit,int index=0)=>hit.GetProperty("perTarget")[index].GetProperty("potency").GetDouble();
        var plain=Hit("plain","WAR",[]);
        var buff=Hit("buff","WAR",[Window(1878)]);
        Check(Math.Abs(Amount(buff)/Amount(plain)-1.06)<1e-9,"Source Divination applies at snapshot time zero");
        var duplicate=Hit("duplicate","WAR",[Window(1878),Window(1878)]);
        Check(Amount(duplicate)==Amount(buff),"Two providers of identical status do not stack");
        var tiers=Hit("tiers","WAR",[Window(2964,1),Window(2964,3)]);
        Check(Math.Abs(Amount(tiers)/Amount(plain)-1.06)<1e-9,"Different overlapping Radiant tiers use one latest native status");
        var scoped=Hit("scoped","WAR",[Window(3849,targets:[1])]);
        Check(Math.Abs(Amount(scoped)/Amount(plain)-1.05)<1e-9&&Amount(scoped,1)==Amount(plain,1),"Enemy vulnerability affects only its bound boss");
        var own=Hit("own","RPR",[],"SLICE",[1]);
        Call(new{op="create",id="self",job="RPR"});
        Call(new{op="press",id="self",action="ARCANE_CIRCLE",sequence="buff"});
        Call(new{op="advance",id="self",seconds=1});
        Call(new{op="partyEffects",id="self",windows=new[]{Window(2599)}});
        Call(new{op="press",id="self",action="SLICE",sequence="hit",targets=new[]{1}});
        var self=Call(new{op="advance",id="self",seconds=5}).GetProperty("events").EnumerateArray().First(e=>e.GetProperty("kind").GetString()=="damage"&&e.GetProperty("args")[0].GetProperty("skill").GetString()=="SLICE").GetProperty("args")[0];
        Check(Math.Abs(Amount(self)/Amount(own)-1.03)<1e-9,"Self Arcane Circle and observed party status deduplicate");
        foreach(var (job,expected) in new[]{("WAR",1.06),("WHM",1.03)})
        {
            Call(new{op="create",id="card"+job,job});
            Check(Math.Abs(Call(new{op="resolveBuff",id="card"+job,statusId=3887}).GetProperty("info").GetProperty("damageFactor").GetDouble()-expected)<1e-9,"AST card source role factor");
        }
        bool rejected=false;try{Call(new{op="partyEffects",id="plain",windows=new[]{Window(1221)}});}catch{rejected=true;}
        Check(rejected,"Boss debuff cannot enter global party markers");
        rejected=false;try{Call(new{op="partyEffects",id="plain",windows=new[]{Window(2964,0)}});}catch{rejected=true;}
        Check(rejected,"Unknown Radiant Finale tier fails explicitly");
        var grants=Call(new{op="snapshot",id="self"}).GetProperty("resources").EnumerateArray().Where(r=>r.GetProperty("grant").ValueKind==JsonValueKind.Object).ToArray();
        Check(grants.Any(r=>r.GetProperty("key").GetString()=="ARCANE_CIRCLE"&&r.GetProperty("grant").GetProperty("sequence").GetString()=="buff"),"Source buff grant retains actual input origin");
        double Heal(string id,object[] windows)
        {
            Call(new{op="create",id,job="WHM"});Call(new{op="partyEffects",id,windows});
            Call(new{op="press",id,action="CURE",sequence="heal"});
            return Call(new{op="advance",id,seconds=5}).GetProperty("events").EnumerateArray().First(e=>e.GetProperty("kind").GetString()=="healing").GetProperty("args")[0].GetProperty("perTarget")[0].GetProperty("potency").GetDouble();
        }
        Check(Heal("healerPlain",[])==Heal("healerBuff",[Window(1878)]),"Damage-only party multipliers do not increase healing");
        double Dot(string id,object[] windows)
        {
            Call(new{op="create",id,job="BRD"});Call(new{op="partyEffects",id,windows});
            Call(new{op="press",id,action="STORMBITE",sequence="dot"});Call(new{op="advance",id,seconds=3});
            Call(new{op="partyEffects",id,windows});
            return Call(new{op="advance",id,seconds=6}).GetProperty("events").EnumerateArray().First(e=>e.GetProperty("kind").GetString()=="dot").GetProperty("args")[0].GetProperty("perTarget")[0].GetProperty("potency").GetDouble();
        }
        Check(Math.Abs(Dot("dotBuff",[Window(1878,end:1)])/Dot("dotPlain",[])-1.06)<1e-9,"DoT uses retained buff window at snapshot after live buff expires");
        double Rdm(string id,string action,bool builtIn,bool? ownWindow)
        {
            Call(new{op="create",id,job="RDM"});
            if(builtIn){Call(new{op="press",id,action="EMBOLDEN",sequence="buff"});Call(new{op="advance",id,seconds=1});}
            if(ownWindow is{} ownSource)Call(new{op="partyEffects",id,windows=new[]{Window(1297,ownSource:ownSource)}});
            Call(new{op="press",id,action,sequence="hit"});
            return Call(new{op="advance",id,seconds=5}).GetProperty("events").EnumerateArray().First(e=>e.GetProperty("kind").GetString()=="damage"&&e.GetProperty("args")[0].GetProperty("skill").GetString()==action).GetProperty("args")[0].GetProperty("perTarget")[0].GetProperty("potency").GetDouble();
        }
        var physical=Rdm("rdmPlain","FLECHE",false,null);
        Check(Rdm("rdmOwnPhysical","FLECHE",true,true)==physical,"RDM physical action cannot gain its own external Embolden window");
        Check(Math.Abs(Rdm("rdmForeignPhysical","FLECHE",false,false)/physical-1.05)<1e-9,"Foreign Embolden retains the source all-damage buff");
        var ownMagic=Rdm("rdmBuiltinMagic","JOLT_III",true,null);
        Check(Rdm("rdmOwnMagic","JOLT_III",true,true)==ownMagic,"RDM magic retains its source-only self Embolden treatment");
        Check(Math.Abs(Rdm("rdmForeignMagic","JOLT_III",true,false)/ownMagic-1.05)<1e-9,"Foreign1297 stacks with the distinct source self magic buff1239");
        double Dnc(string id,bool foreign)
        {
            Call(new{op="create",id,job="DNC"});
            foreach(var action in new[]{"STANDARD_STEP","EMBOITE","STANDARD_STEP"})
            {
                var selected=Call(new{op="resolveAction",id,action}).GetProperty("action").GetString();
                var receipt=Call(new{op="press",id,action=selected,sequence=action+Call(new{op="snapshot",id}).GetProperty("time").GetDouble()});
                if(!receipt.GetProperty("accepted").GetBoolean())throw new Exception("DNC dance fixture rejected: "+receipt.GetRawText());
                Call(new{op="advance",id,seconds=2});
            }
            if(foreign)Call(new{op="partyEffects",id,windows=new[]{Window(2105,2)}});
            Call(new{op="press",id,action="CASCADE",sequence="cascade"});
            return Call(new{op="advance",id,seconds=3}).GetProperty("events").EnumerateArray().First(e=>e.GetProperty("kind").GetString()=="damage"&&e.GetProperty("args")[0].GetProperty("skill").GetString()=="CASCADE").GetProperty("args")[0].GetProperty("perTarget")[0].GetProperty("potency").GetDouble();
        }
        Check(Math.Abs(Dnc("dncForeign",true)/Dnc("dncOwn",false)-1.05)<1e-9,"Foreign2105 stacks with the distinct source own StandardFinish1821");
        Check(Math.Abs(Amount(Hit("singleStep","WAR",[Window(2105,1)]))/Amount(plain)-1.02)<1e-9,"One-step partner StandardFinish reuses the source single-step modifier");
        Check(Math.Abs(Amount(Hit("doubleStep","WAR",[Window(2105,2)]))/Amount(plain)-1.05)<1e-9,"Two-step partner StandardFinish reuses the source double-step modifier");
        Console.WriteLine(JsonSerializer.Serialize(new{partyEffectChecks=count}));
    }
}
