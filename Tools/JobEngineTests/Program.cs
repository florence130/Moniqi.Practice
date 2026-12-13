using System.Text.Json;
using System.Diagnostics;
using Moniqi.JobEngine;

if(args.Contains("--stress")){EngineStress.Run();return;}
if(args.Contains("--party-effects")){PartyEffectsChecks.Run();return;}
if(args.Contains("--shield-feedback")){ShieldFeedbackChecks.Run();return;}
if(args.Contains("--party-resources")){PartyResourceChecks.Run();return;}
if(args.Contains("--action-data")){ActionDataChecks.Run();return;}
if(args.Contains("--ground-effects")){GroundEffectChecks.Run();return;}
using var engine = new EngineSession();
JsonElement Call(object request) => JsonDocument.Parse(engine.Dispatch(JsonSerializer.Serialize(request))).RootElement.Clone();
var checks = new List<string>();
void Check(bool value, string message) { if (!value) throw new Exception(message); checks.Add(message); }
var catalog = Call(new { op="catalog" });
var jobs = catalog.GetProperty("jobs").EnumerateArray().Select(j=>j.GetProperty("job").GetString()!).ToArray();
Check(jobs.Length==21 && jobs.Distinct().Count()==21 && !jobs.Contains("BLU"), "Exactly21 standard jobs are registered; BLU excluded");
var results = new List<object>();
var clock = Stopwatch.StartNew();
foreach (var job in jobs)
{
    var created=Call(new {op="create",id=job,job});
    var actions=Call(new {op="actions",id=job}).GetProperty("actions").EnumerateArray().ToArray();
    Check(actions.Length>=35,$"{job}: real source actions loaded");
    var probe=catalog.GetProperty("jobs").EnumerateArray().Single(j=>j.GetProperty("job").GetString()==job).GetProperty("probeAction").GetString();
    var ready=actions.Single(a=>a.GetProperty("key").GetString()==probe && a.GetProperty("availability").GetProperty("status").GetProperty("unavailableReasons").GetArrayLength()==0);
    var action=ready.GetProperty("key").GetString()!;
    var pressed=Call(new {op="press",id=job,action,sequence="1"});
    Check(pressed.GetProperty("accepted").GetBoolean(),$"{job}: source action accepted");
    var stepped=Call(new {op="advance",id=job,seconds=5});
    Check(stepped.GetProperty("time").GetDouble()==5,$"{job}: resource/cooldown/event clock advanced");
    Check(stepped.GetProperty("events").GetArrayLength()>0,$"{job}: source simulation emitted events");
    Check(stepped.GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("kind").GetString()=="damage" && e.GetProperty("args")[0].GetProperty("base").GetDouble()>0),$"{job}: source attack emitted positive damage potency");
    var potencyEvents=stepped.GetProperty("events").EnumerateArray().Where(e=>e.GetProperty("kind").GetString() is "damage" or "healing" or "dot" or "hot").ToArray();
    Check(potencyEvents.Select(e=>e.GetProperty("eventId").GetInt64()).Distinct().Count()==potencyEvents.Length && potencyEvents.All(e=>{
        var p=e.GetProperty("args")[0];
        return Math.Abs(p.GetProperty("perTarget").EnumerateArray().Sum(t=>t.GetProperty("potency").GetDouble())-p.GetProperty("expectedPotency").GetDouble())<.000001;
    }),$"{job}: stable event ids and per-target source amounts preserve the source total");
    var before=Call(new {op="snapshot",id=job});
    _=Call(new {op="press",id=job,action,sequence="1"});
    var after=Call(new {op="snapshot",id=job});
    Check(before.GetProperty("resources").GetRawText()==after.GetProperty("resources").GetRawText(),$"{job}: repeated input cannot consume resources twice");
    results.Add(new {job,actions=actions.Length,resources=created.GetProperty("resources").GetArrayLength(),action,events=stepped.GetProperty("events").GetArrayLength()});
    Call(new {op="dispose",id=job});
}
double Resource(string id,string key) => Call(new {op="snapshot",id}).GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()==key).GetProperty("value").GetDouble();
void Press(string id,string action,string sequence){var selected=Call(new{op="resolveAction",id,action}).GetProperty("action").GetString();var receipt=Call(new {op="press",id,action=selected,sequence});if(!receipt.GetProperty("accepted").GetBoolean())throw new Exception(receipt.GetRawText());Check(true,$"{id}: {action} accepted");}
void Step(string id,double seconds)=>Call(new {op="advance",id,seconds});
Call(new {op="create",id="combo",job="WAR"});
Press("combo","HEAVY_SWING","a");Step("combo",3);
Press("combo","MAIM","b");Step("combo",3);
Press("combo","STORMS_PATH","c");Step("combo",2);
Check(Resource("combo","BEAST_GAUGE")==30,"WAR source combo grants10+20 Beast");
Call(new {op="create",id="flow",job="SCH"});
Press("flow","BROIL_IV","a");Step("flow",3);
Press("flow","AETHERFLOW","b");Step("flow",1);
Check(Resource("flow","AETHERFLOW")==3,"SCH Aetherflow gains3 source charges");
Press("flow","ENERGY_DRAIN","c");Step("flow",1);
Check(Resource("flow","AETHERFLOW")==2,"SCH Energy Drain consumes exactly1 charge");
Call(new {op="create",id="dual",job="RDM"});
Press("dual","JOLT_III","a");Step("dual",3);
Check(Resource("dual","DUALCAST")==1,"RDM hardcast grants Dualcast");
Press("dual","VERAERO_III","b");Step("dual",1);
Check(Resource("dual","DUALCAST")==0,"RDM instant Veraero consumes Dualcast");
bool refused=false;try{Call(new {op="press",id="dual",action="JOLT_III",sequence="b"});}catch{refused=true;}
Check(refused,"A retained sequence cannot be rebound to another action");
JsonElement Snapshot(string id)=>Call(new {op="snapshot",id});
JsonElement Action(string id,string action)=>Call(new {op="actions",id}).GetProperty("actions").EnumerateArray().Single(a=>a.GetProperty("key").GetString()==action);
bool HasHealing(JsonElement value,string skill,string kind="healing")=>value.GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("kind").GetString()==kind && e.GetProperty("args")[0].GetProperty("skill").GetString()==skill && e.GetProperty("args")[0].GetProperty("expectedPotency").GetDouble()>0);
Call(new {op="create",id="whm",job="WHM",level=100});
Press("whm","REGEN","regen");
var regen=Call(new {op="advance",id="whm",seconds=12});
Check(!HasHealing(regen,"REGEN"),"WHM Regen does not invent an initial heal");
Check(HasHealing(regen,"REGEN","hot"),"WHM Regen ticks with a nonzero healing target count");
Press("whm","ASYLUM","asylum");
Check(HasHealing(Call(new {op="advance",id="whm",seconds=12}),"ASYLUM","hot"),"WHM Asylum applies its snapshotted periodic healing");
Press("whm","TEMPERANCE","temperance");Step("whm",1);
Press("whm","DIVINE_CARESS","caress");
Check(HasHealing(Call(new {op="advance",id="whm",seconds=17}),"DIVINE_CARESS","hot"),"WHM Divine Caress expiry starts Divine Aura healing");
Press("whm","LITURGY_OF_THE_BELL","bell");Step("whm",1);
Check(Resource("whm","LITURGY_OF_THE_BELL")==5,"WHM Bell gains five stacks");
var bell=Call(new {op="advance",id="whm",seconds=20});
Check(HasHealing(bell,"LITURGY_POP"),"WHM Bell expiry heals from unused stacks");
Check(Resource("whm","LITURGY_OF_THE_BELL")==0,"WHM Bell expiry consumes unused stacks");
Check(!HasHealing(Call(new {op="advance",id="whm",seconds=10}),"LITURGY_POP"),"WHM Bell expiry cannot heal twice");
Call(new {op="create",id="recite",job="SCH",level=100});
Check(Action("recite","PHYSICK").GetProperty("availability").GetProperty("capturedManaCost").GetInt32()==400,"SCH Physick matches official and CN400MP");
Check(Action("recite","BIOLYSIS").GetProperty("availability").GetProperty("capturedManaCost").GetInt32()==400,"SCH Biolysis matches official and CN400MP");
Press("recite","RECITATION","recitation");Step("recite",1);
Check(Action("recite","CONCITATION").GetProperty("availability").GetProperty("capturedManaCost").GetInt32()==0,"SCH Recitation grants one free group shield");
Press("recite","CONCITATION","group");Step("recite",3);
Check(Resource("recite","RECITATION")==0,"SCH group shield consumes Recitation");
Check(Action("recite","CONCITATION").GetProperty("availability").GetProperty("capturedManaCost").GetInt32()==900,"SCH next group shield costs MP again");
Call(new {op="create",id="sch90",job="SCH",level=90});
Check(Call(new {op="resolveAction",id="sch90",action="CONCITATION"}).GetProperty("action").GetString()=="SUCCOR","SCH Concitation downgrades to Succor at90 without recursion");
Call(new {op="create",id="sge90",job="SGE",level=90});
Call(new {op="create",id="sge100",job="SGE",level=100});
Press("sge90","PHYSIS_II","physis");Step("sge90",1);
Press("sge100","PHYSIS_II","physis");Step("sge100",1);
double Remaining(string id,string key)=>Snapshot(id).GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()==key).GetProperty("remaining").GetDouble();
Check(Remaining("sge90","AUTOPHYSIS")<10 && Remaining("sge100","AUTOPHYSIS")>13,"SGE level90 and100 Physis durations remain independent");
bool healingRebind=false;try{Call(new {op="press",id="whm",action="REGEN",sequence="regen",healTargetCount=8});}catch{healingRebind=true;}
Check(healingRebind,"A retained sequence cannot change its healing target count");
foreach(var job in jobs.Where(j=>j!="BLU"))
{
    Call(new {op="create",id="levels100",job,level=100});
    Call(new {op="create",id="levels90",job,level=90});
    var added=Call(new {op="actions",id="levels100"}).GetProperty("actions").EnumerateArray().Where(a=>a.GetProperty("unlockLevel").GetInt32()>90).ToArray();
    Check(added.Length>0,$"{job}: post90 source skills are present");
    foreach(var actionInfo in added)
    {
        var key=actionInfo.GetProperty("key").GetString()!;
        Check(Action("levels90",key).GetProperty("availability").GetProperty("status").GetProperty("unavailableReasons").EnumerateArray().Any(r=>r.GetString()=="skill not unlocked at provided level"),$"{job}: {key} cannot bypass level90 sync");
    }
    Call(new {op="dispose",id="levels100"});Call(new {op="dispose",id="levels90"});
}
void Followup(string job,string initial,string followup,string resource,double granted=1,double retained=0)
{
    var id="new"+job;
    Call(new {op="create",id,job,level=100});
    Check(!Call(new {op="press",id,action=followup,sequence="before"}).GetProperty("accepted").GetBoolean(),$"{job}: {followup} needs its prerequisite");
    var probe=catalog.GetProperty("jobs").EnumerateArray().Single(j=>j.GetProperty("job").GetString()==job).GetProperty("probeAction").GetString()!;
    Press(id,probe,"open");Step(id,5);
    Press(id,initial,"grant");Step(id,3);
    Check(Resource(id,resource)==granted,$"{job}: {initial} grants {resource}");
    Press(id,followup,"follow");Step(id,3);
    Check(Resource(id,resource)==retained,$"{job}: {followup} consumes its prerequisite");
    Call(new {op="dispose",id});
}
Followup("WHM","PRESENCE_OF_MIND","GLARE_IV","SACRED_SIGHT",3,2);
Followup("AST","DIVINATION","ORACLE","DIVINING");
Followup("MNK","RIDDLE_OF_FIRE","FIRES_REPLY","FIRES_RUMINATION");
Followup("BRD","BARRAGE","RESONANT_ARROW","RESONANT_ARROW_READY");
Followup("MCH","CHAIN_SAW","EXCAVATOR","EXCAVATOR_READY");
Followup("RDM","ACCELERATION","GRAND_IMPACT","GRAND_IMPACT_READY");
Followup("DNC","FLOURISH","FINISHING_MOVE","FINISHING_MOVE_READY");
Followup("SAM","IKISHOTEN","ZANSHIN","ZANSHIN_READY");
Followup("GNB","BLOODFEST","REIGN_OF_BEASTS","READY_TO_REIGN");
Call(new {op="create",id="blm100",job="BLM",level=100});
Press("blm100","FIRE_III","start");Step("blm100",5);
for(int i=0;i<3;i++){Press("blm100","FIRE_IV","fire"+i);Step("blm100",4);}
Press("blm100","MANAFONT","manafont");Step("blm100",1);
for(int i=3;i<6;i++){Press("blm100","FIRE_IV","fire"+i);Step("blm100",4);}
Check(Resource("blm100","ASTRAL_SOUL")==6,"BLM six FireIV casts fill Astral Soul");
Press("blm100","FLARE_STAR","flarestar");Step("blm100",4);
Check(Resource("blm100","ASTRAL_SOUL")==0,"BLM Flare Star consumes six Astral Soul");
Call(new {op="create",id="pct100",job="PCT",level=100});
Press("pct100","FIRE_IN_RED","combat");Step("pct100",5);
Press("pct100","STARRY_MUSE","muse");Step("pct100",1);
Check(Resource("pct100","STARSTRUCK")==1,"PCT Starry Muse grants Starstruck at100");
Press("pct100","STAR_PRISM","prism");
var prism=Call(new {op="advance",id="pct100",seconds=4});
Check(Resource("pct100","STARSTRUCK")==0 && HasHealing(prism,"STAR_PRISM"),"PCT Star Prism consumes Starstruck and emits healing");
Call(new {op="create",id="smn100",job="SMN",level=100});
Press("smn100","SUMMON_SOLAR_BAHAMUT","solar");
var solar=Call(new {op="advance",id="smn100",seconds=10});
Check(solar.GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("kind").GetString()=="damage" && e.GetProperty("args")[0].GetProperty("skill").GetString()=="LUXWAVE"),"SMN Solar Bahamut schedules automatic Luxwave pet attacks");
Check(Resource("smn100","REFULGENT_LUX")==1,"SMN Solar Bahamut grants Lux Solaris prerequisite");
Press("smn100","LUX_SOLARIS","lux");Step("smn100",2);
Check(Resource("smn100","REFULGENT_LUX")==0,"SMN Lux Solaris consumes Refulgent Lux");
Call(new {op="create",id="sch100",job="SCH",level=100});
Press("sch100","BROIL_IV","combat");Step("sch100",4);
Press("sch100","SERAPHISM","seraphism");Step("sch100",1);
Check(Call(new {op="resolveAction",id="sch100",action="ADLOQUIUM"}).GetProperty("action").GetString()=="MANIFESTATION","SCH Seraphism replaces Adloquium with Manifestation");
Check(Call(new {op="resolveAction",id="sch100",action="CONCITATION"}).GetProperty("action").GetString()=="ACCESSION","SCH Seraphism replaces Concitation with Accession");
Press("sch100","MANIFESTATION","manifestation");
Check(HasHealing(Call(new {op="advance",id="sch100",seconds=4}),"MANIFESTATION"),"SCH Manifestation emits healing under Seraphism");
Call(new {op="create",id="vpr100",job="VPR",level=100});
Press("vpr100","STEEL_FANGS","combat");Step("vpr100",3);
Press("vpr100","SERPENTS_IRE","ire");Step("vpr100",1);
Check(Resource("vpr100","READY_TO_REAWAKEN")==1,"VPR Serpent's Ire grants free Reawaken");
Press("vpr100","REAWAKEN","reawaken");Step("vpr100",3);
Check(Resource("vpr100","READY_TO_REAWAKEN")==0,"VPR Reawaken consumes readiness");
Call(new {op="create",id="drk100",job="DRK",level=100});
Press("drk100","DELIRIUM","delirium");Step("drk100",1);
foreach(var skill in new[]{"SCARLET_DELIRIUM","COMEUPPANCE","TORCLEAVER"}){Press("drk100",skill,skill);Step("drk100",3);}
Check(Resource("drk100","DELIRIUM")==0,"DRK level96 Delirium chain consumes all three stacks");
Call(new {op="create",id="ids",job="BRD",level=100});
Check(Action("ids","WIDE_VOLLEY").GetProperty("id").GetInt32()==36974,"BRD Wide Volley uses the current CN action rather than removed111");
Check(Action("smn100","TERAFLARE").GetProperty("id").GetInt32()==4246,"SMN Teraflare matches installed ClassJob27 LimitBreak3");
bool blueRejected=false;try{Call(new {op="create",id="excluded",job="BLU",level=80});}catch{blueRejected=true;}
Check(blueRejected,"BLU cannot be constructed through the public job adapter");
bool profileRejected=false;try{Call(new {op="create",id="wrongVersion",job="WHM",ruleProfile="unreviewed"});}catch{profileRejected=true;}
Check(profileRejected,"An unreviewed rule profile cannot silently replace the current one");
Call(new {op="create",id="react",job="WHM",level=90});
Press("react","LITURGY_OF_THE_BELL","bell");Step("react",1);
JsonElement Damage(string id,string sequence,uint amount,bool protectedTarget=false)=>Call(new {op="confirmedDamage",id,sequence,healthDamage=amount,time=Snapshot(id).GetProperty("time").GetDouble(),@protected=protectedTarget});
Check(!Damage("react","zero",0).GetProperty("triggered").GetBoolean(),"WHM zero health damage does not trigger Bell");
Check(!Damage("react","protected",100,true).GetProperty("triggered").GetBoolean(),"WHM practice protection does not trigger Bell");
var damageTime=Snapshot("react").GetProperty("time").GetDouble();
var hit=Damage("react","hit1",100);
Check(hit.GetProperty("triggered").GetBoolean()&&HasHealing(hit.GetProperty("state"),"LITURGY_TRIGGER"),"WHM confirmed damage triggers Bell healing");
Check(Resource("react","LITURGY_OF_THE_BELL")==4,"WHM one hit consumes exactly one Bell stack");
Check(!Damage("react","hit2",200).GetProperty("triggered").GetBoolean(),"WHM multiple hits inside one second cannot consume another Bell stack");
Step("react",1);
var duplicate=Call(new {op="confirmedDamage",id="react",sequence="hit1",healthDamage=100,time=damageTime,@protected=false});
Check(duplicate.GetProperty("duplicate").GetBoolean()&&Resource("react","LITURGY_OF_THE_BELL")==4,"WHM delayed duplicate reaction does not trigger again");
Check(Damage("react","hit3",100).GetProperty("triggered").GetBoolean()&&Resource("react","LITURGY_OF_THE_BELL")==3,"WHM Bell can trigger again after one second");
var left=Call(new {op="advance",id="react",seconds=20});
Check(HasHealing(left,"LITURGY_POP")&&Resource("react","LITURGY_OF_THE_BELL")==0,"WHM remaining Bell stacks still heal on natural expiry");
bool eventRebound=false;try{Call(new {op="confirmedDamage",id="react",sequence="hit1",healthDamage=999,time=damageTime,@protected=false});}catch{eventRebound=true;}
Check(eventRebound,"A confirmed damage sequence cannot change amount on replay");
Call(new {op="create",id="manualBell",job="WHM",level=90});
Press("manualBell","LITURGY_OF_THE_BELL","bell");Step("manualBell",1);
Press("manualBell","LITURGY_TRIGGER","existing-helper");
Check(!Damage("manualBell","same-tick",100).GetProperty("triggered").GetBoolean()&&Resource("manualBell","LITURGY_OF_THE_BELL")==4,"WHM existing manual trigger and new reaction share the same one-second limit");
Call(new {op="create",id="union",job="SCH",level=90});
Press("union","BROIL_IV","combat");Step("union",4);
Press("union","AETHERFLOW","flow");Step("union",1);
for(int i=0;i<3;i++){Press("union","ENERGY_DRAIN","drain"+i);Step("union",1);}
Check(Resource("union","FAERIE_GAUGE")==30,"SCH prepares30 gauge through actual source actions");
Press("union","AETHERPACT","union");
var union=Call(new {op="advance",id="union",seconds=12});
Check(union.GetProperty("events").EnumerateArray().Count(e=>e.GetProperty("kind").GetString()=="hot"&&e.GetProperty("args")[0].GetProperty("skill").GetString()=="AETHERPACT")==3,"SCH three Fey Union gauge ticks each emit one heal");
Check(Resource("union","FAERIE_GAUGE")==0&&Resource("union","FEY_UNION")==0,"SCH exhausted gauge ends Fey Union");
Call(new {op="create",id="cancelUnion",job="SCH",level=90});
Press("cancelUnion","BROIL_IV","combat");Step("cancelUnion",4);
Press("cancelUnion","AETHERFLOW","flow");Step("cancelUnion",1);
Press("cancelUnion","ENERGY_DRAIN","drain");Step("cancelUnion",1);
Press("cancelUnion","AETHERPACT","union");Step("cancelUnion",0.71);
Press("cancelUnion","DISSOLVE_UNION","cancel");
Check(!HasHealing(Call(new {op="advance",id="cancelUnion",seconds=8}),"AETHERPACT","hot")&&Resource("cancelUnion","FEY_UNION")==0,"SCH canceled union cannot restart from its pending pet command");
Press("cancelUnion","AETHERPACT","union-again");Step("cancelUnion",1);
Press("cancelUnion","DISSIPATION","dismiss-fairy");
Check(!HasHealing(Call(new {op="advance",id="cancelUnion",seconds=8}),"AETHERPACT","hot")&&Resource("cancelUnion","FEY_UNION")==0,"SCH dismissing the fairy stops Fey Union without consuming more gauge");
var output=new {passed=checks.Count,elapsedMs=clock.Elapsed.TotalMilliseconds,jobs=results,checks};
Directory.CreateDirectory("Builds/JobMechanisms");
File.WriteAllText("Builds/JobMechanisms/engine-tests.json",JsonSerializer.Serialize(output,new JsonSerializerOptions {WriteIndented=true}));
Console.WriteLine(JsonSerializer.Serialize(new {passed=checks.Count,jobs=jobs.Length,elapsedMs=clock.Elapsed.TotalMilliseconds}));
