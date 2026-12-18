const assert=require('node:assert/strict'),fs=require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x))),cases=[];
const test=(name,fn)=>{try{fn();cases.push(name);}catch(e){throw Error(name+': '+e.message,{cause:e});}};
const resource=(s,key)=>s.resources.find(r=>r.key===key).value;
const advance=(id,seconds)=>call({op:'advance',id,seconds});
const press=(id,action,sequence=action)=>{const r=call({op:'press',id,action,sequence});assert(r.accepted,JSON.stringify(r));return r.state;};
function setup(id,level,selected=true,more={}){
 call({op:'create',id,job:'NIN',level,numericProfile:`cn-2026.10.06-numeric${level}-v1`,
  ...(selected?{bunshinProfile:`cn-2026.10.06-bunshin${level}-v1`}:{}),...more});
 for(let i=0;i<10;i++){press(id,'SPINNING_EDGE','setup'+i);advance(id,3);}
 assert.equal(resource(advance(id,0),'NINKI'),50);
 press(id,'BUNSHIN');advance(id,1);
}
const hits=s=>s.events.filter(e=>e.kind==='damage').map(e=>e.args[0]);
function receipt(p,more={}){return {op:'confirmedBunshin',...p.bunshin,applicationTime:p.applicationTime,receipt:'native-hit-1',landed:true,...more};}
for(const level of [90,100])test(`${level}: separate calculation/application and grant only after confirmation`,()=>{
 const id='split'+level;setup(id,level);
 const input=press(id,'SPINNING_EDGE','echo');assert.equal(resource(input,'NINKI'),5);assert.equal(resource(input,'BUNSHIN'),4);
 const parent=hits(advance(id,.4)).filter(p=>p.skill==='SPINNING_EDGE');assert.equal(parent.length,1);
 assert.equal(parent[0].bunshin,undefined);assert.equal(parent[0].numericTargets[0].petModifier,false);
 assert.equal(parent[0].numericTargets[0].effectivePotency,level===90?220:300);
 assert.equal(hits(advance(id,.089)).filter(p=>p.bunshin).length,0);
 const p=hits(advance(id,.002)).find(p=>p.bunshin);assert(p);assert.equal(p.actionId,17413);
 assert(Math.abs(p.snapshotTime-31.089)<1e-8);assert(Math.abs(p.applicationTime-31.49)<1e-8);
 assert.equal(p.numericTargets[0].component,'pet');assert.equal(p.numericTargets[0].pet.kind,'bunshin');
 assert.equal(p.numericTargets[0].basePotency,160);assert.equal(p.numericTargets[0].additivePotency,0);
 assert.equal(resource(advance(id,0),'NINKI'),5);
 const good=receipt(p,{id});assert.equal(call(good).ninki,5);assert.equal(call(good).duplicate,true);
 assert.equal(resource(call(good).state,'NINKI'),10);
 assert.throws(()=>call({...good,receipt:'different'}));
 call({op:'dispose',id});
});
for(const level of [90,100])test(`${level}: unselected combined behavior stays unchanged`,()=>{
 const id='legacy'+level;setup(id,level,false);const s=press(id,'SPINNING_EDGE','legacy');assert.equal(resource(s,'NINKI'),10);
 const p=hits(advance(id,1)).find(p=>p.skill==='SPINNING_EDGE');assert.equal(p.bunshin,undefined);
 assert(p.numericTargets[0].petModifier);assert(p.numericTargets[0].additivePotency>0);call({op:'dispose',id});
});
for(const at of [0,.1])test(`retirement at ${at} cancels pending shadow without resource grant`,()=>{
 const id='retire'+at;setup(id,90);press(id,'SPINNING_EDGE','gone');advance(id,at);
 call({op:'retireBunshin',id,origin:'gone'});
 assert.equal(hits(advance(id,1)).filter(p=>p.bunshin).length,0);assert.equal(resource(advance(id,0),'NINKI'),5);
 call({op:'dispose',id});
});
test('later attribute and party snapshot retained across changed party feed',()=>{
 const id='snapshot',stats={criticalHit:1500,directHit:1200,determination:1400,skillSpeed:400,spellSpeed:400,piety:390};
 setup(id,90,true,{stats,attributeTimeline:{contract:'cn-2026.10.06-attribute-timeline-v1',frames:[
  {revision:0,at:0,stats},{revision:1,at:31.05,stats:{...stats,criticalHit:2100}},{revision:2,at:31.2,stats:{...stats,criticalHit:2500}}]}});
 call({op:'partyEffects',id,windows:[{statusId:1878,stacks:1,start:31.05,end:31.15,targets:null,ownSource:false}]});
 press(id,'SPINNING_EDGE','window');advance(id,.1);call({op:'partyEffects',id,windows:[]});
 const all=hits(advance(id,1)),parent=all.find(p=>p.skill==='SPINNING_EDGE'&&!p.bunshin),pet=all.find(p=>p.bunshin);
 assert.equal(parent.numericTargets[0].attributes.criticalHit,1500);assert.equal(parent.numericTargets[0].factors.length,0);
 assert.equal(pet.numericTargets[0].attributes.criticalHit,2100);assert.equal(pet.numericTargets[0].attributeRevision,1);
 assert(pet.numericTargets[0].factors.some(f=>f.factor===1.06));call({op:'dispose',id});
});
test('failed native hit cannot award Ninki; stale identity cannot confirm',()=>{
 const id='failed';setup(id,90);press(id,'SPINNING_EDGE','hit');const p=hits(advance(id,1)).find(p=>p.bunshin);
 for(const change of [{target:2},{instance:'other'},{snapshotTime:31},{applicationTime:32},{profile:'wrong'},{receipt:''}])
  assert.throws(()=>call(receipt(p,{id,...change})));
 const result=call(receipt(p,{id,landed:false}));assert.equal(result.ninki,0);assert.equal(resource(result.state,'NINKI'),5);
 assert.throws(()=>call(receipt(p,{id,landed:true})));call({op:'dispose',id});
});
for(const level of [90,100])for(const loss of ['none','first','all'])test(`${level}: two area hits share one grant, target loss ${loss}`,()=>{
 const id=`area-${level}-${loss}`;setup(id,level);
 for(const [action,pet] of [['DEATH_BLOSSOM',17419],['HAKKE_MUJINSATSU',17420]]){
  const r=call({op:'press',id,action,sequence:action,targets:[2,1]});assert(r.accepted);
  const before=resource(r.state,'NINKI');advance(id,.12);
  if(loss!=='none')call({op:'releaseTarget',id,target:2});
  if(loss==='all')call({op:'releaseTarget',id,target:1});
  const emitted=hits(advance(id,3)).filter(p=>p.bunshin);
  if(loss==='all'){assert.equal(emitted.length,0);assert.equal(resource(advance(id,0),'NINKI'),before);continue;}
  assert.equal(emitted.length,1);const p=emitted[0];assert.equal(p.actionId,pet);
  assert.deepEqual(p.targets,[2,1]);assert.deepEqual(p.numericTargets.map(n=>n.effectivePotency),[80,80]);
  const ack=receipt(p,{id});assert.equal(call(ack).ninki,5);assert.equal(call(ack).duplicate,true);
  assert.equal(resource(advance(id,0),'NINKI'),before+5);
 }
 assert.equal(resource(advance(id,0),'BUNSHIN'),3);call({op:'dispose',id});
});
for(const at of [0,.1,.6])for(const mode of ['target','input'])test(`${mode} loss at ${at} prevents later shadow/grant`,()=>{
 const id=`loss${mode}${at}`;setup(id,90);press(id,'SPINNING_EDGE','lost');const first=hits(advance(id,at)).find(p=>p.bunshin);
 call(mode==='target'?{op:'releaseTarget',id,target:1}:{op:'cancelInput',id,sequence:'lost'});
 assert.equal(hits(advance(id,1)).filter(p=>p.bunshin).length,0);
 if(first)assert.throws(()=>call(receipt(first,{id})));
 assert.equal(resource(advance(id,0),'NINKI'),5);call({op:'dispose',id});
});
test('five charges produce five echoes, then ordinary attacks; duplicate parent cannot replay',()=>{
 const id='five';setup(id,90);let ninki=0;
 for(let i=0;i<6;i++){
  const seq='strike'+i;press(id,'SPINNING_EDGE',seq);const duplicate=call({op:'press',id,action:'SPINNING_EDGE',sequence:seq});assert(duplicate.duplicate);
  const s=advance(id,3),ps=hits(s).filter(p=>p.bunshin);assert.equal(ps.length,i<5?1:0);
  ninki+=5;assert.equal(resource(s,'NINKI'),ninki);
  if(i<5){const r=call(receipt(ps[0],{id,receipt:'hit'+i}));ninki+=5;assert.equal(resource(r.state,'NINKI'),ninki);}
  assert.equal(resource(advance(id,0),'BUNSHIN'),Math.max(0,4-i));
 }
 call({op:'dispose',id});
});
test('Kamaitachi does not consume a Bunshin charge or become a weapon echo',()=>{
 const id='phantom';setup(id,90);press(id,'PHANTOM_KAMAITACHI','phantom');const s=advance(id,3);
 assert.equal(hits(s).filter(p=>p.bunshin).length,0);assert.equal(resource(s,'BUNSHIN'),5);assert.equal(resource(s,'NINKI'),10);
 call({op:'dispose',id});
});
for(const rule of require('../../../Sources/Combat/Rules/cn-2026.10.06/bunshin-timing.json').Actions)test(`source action ${rule.Key} uses its own shadow identity and delay`,()=>{
 const id='action-'+rule.Key;setup(id,90);
 if(rule.Key.endsWith('RAIJU')){press(id,'TEN');advance(id,.6);press(id,'CHI');advance(id,.6);press(id,'RAITON');advance(id,3);}
 const start=advance(id,0).time;press(id,rule.Key,'reviewed');const p=hits(advance(id,2)).find(p=>p.bunshin);
 assert(p);assert.equal(p.actionId,rule.PetAction);assert.equal(p.bunshin.parentAction,rule.ParentAction);
 assert.equal(p.base,rule.Potency);assert.equal(p.numericTargets[0].effectivePotency,rule.Potency);
 assert(Math.abs(p.snapshotTime-start-.089)<1e-8);
 assert(Math.abs(p.applicationTime-p.snapshotTime-rule.ApplicationDelaySeconds)<1e-8);call({op:'dispose',id});
});
for(const more of [{job:'BRD'},{level:70},{level:80},{numericProfile:undefined},{bunshinProfile:'cn-2026.10.06-bunshin100-v1'}])
 test('reject mismatched contract '+JSON.stringify(more),()=>assert.throws(()=>call({op:'create',id:'bad',job:'NIN',level:90,numericProfile:'cn-2026.10.06-numeric90-v1',bunshinProfile:'cn-2026.10.06-bunshin90-v1',...more})));
if(process.argv[2])fs.writeFileSync(process.argv[2],JSON.stringify({passed:cases.length,cases},null,2));
console.log(JSON.stringify({passed:cases.length,cases}));
