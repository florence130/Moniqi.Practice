const fs=require('node:fs'),assert=require('node:assert/strict');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x))),cases=[],vectors=[];
function create(id,job,level,selected=true,extra={}){return call({op:'create',id,job,level,seed:'conditional-test',
 numericProfile:`cn-2026.10.06-numeric${level}-v1`,cnPotencyProfile:`cn-2026.10.06-potencies${level}-v1`,
 ...(selected?{cnConditionalProfile:`cn-2026.10.06-conditional${level}-v1`}:{}),...extra});}
const dispose=id=>call({op:'dispose',id});
const branches=[['DRG','CHAOTIC_SPRING',[100,260,140,300],[140,300,180,340]],
 ['NIN','AEOLIAN_EDGE',[140,320,200,380],[220,400,280,460]],
 ['NIN','ARMOR_CRUSH',[140,340,200,400],[240,440,300,500]]];
for(const [job,key,ninety,hundred] of branches)for(const level of [90,100]){
 const id=`inspect-${key}-${level}`;create(id,job,level);
 const before=call({op:'snapshot',id});
 const r=call({op:'conditionalPotencies',id}).actions.find(a=>a.key===key);
 assert.deepEqual([r.base,r.combo,r.positional,r.positionalCombo],level===90?ninety:hundred);
 assert.deepEqual(call({op:'snapshot',id}),before,'Inspection must not mutate state');
 dispose(id);cases.push(id);
}
for(const [job,key,ninety,hundred] of branches)for(const level of [90,100])for(const combo of [false,true])for(const selected of [false,true]){
 const id=`trace-${key}-${level}-${combo}-${selected}`;create(id,job,level,selected);
 const events=[];let sequence=0;
 function press(action,origin){const resolved=call({op:'resolveAction',id,action}).action;
  const r=call({op:'press',id,action:resolved,sequence:origin});assert(r.accepted,`${id}/${action}`);
  events.push(...(r.state?.events??[]),...call({op:'advance',id,seconds:3}).events);}
 if(combo)for(const a of job==='DRG'?['TRUE_THRUST','DISEMBOWEL']:['SPINNING_EDGE','GUST_SLASH'])press(a,'prep'+sequence++);
 press(key,'sample');
 const hit=events.find(e=>e.kind==='damage'&&e.args[0].originSequence==='sample'&&!e.args[0].numericTargets[0].periodic);assert(hit,id);
 const input=hit.args[0].numericTargets[0];let expected=(level===90?ninety:hundred)[combo?3:2];
 if(level===90&&!selected)expected+=job==='DRG'?40:combo?20:0;
 assert.equal(input.effectivePotency,expected,id);
 assert.equal(input.basePotency,job==='DRG'&&level===90&&!selected?140:(level===90?ninety:hundred)[0]);
 vectors.push({job,level,key,combo,selected,input});dispose(id);cases.push(id);
}
for(const level of [90,100])for(const combo of [false,true]){
 const id=`kazematoi-${level}-${combo}`;create(id,'NIN',level);let seq=0,events=[];
 for(const action of ['SPINNING_EDGE','GUST_SLASH','ARMOR_CRUSH',...(combo?['SPINNING_EDGE','GUST_SLASH']:[]),'AEOLIAN_EDGE']){
  const r=call({op:'press',id,action,sequence:action==='AEOLIAN_EDGE'?'sample':'prep'+seq++});assert(r.accepted);
  events.push(...(r.state?.events??[]),...call({op:'advance',id,seconds:3}).events);
 }
 const input=events.find(e=>e.kind==='damage'&&e.args[0].originSequence==='sample').args[0].numericTargets[0];
 assert.equal(input.effectivePotency,(level===90?combo?380:200:combo?460:280)+100);
 assert.equal(call({op:'snapshot',id}).resources.find(r=>r.key==='KAZEMATOI').value,1);
 vectors.push({job:'NIN',level,key:'AEOLIAN_EDGE',combo,selected:true,kazematoi:true,input});dispose(id);cases.push(id);
}
for(const key of ['GIBBET','GALLOWS'])for(const level of [90,100]){
 const id=`inspect-${key}-${level}`;create(id,'RPR',level);
 const b=call({op:'conditionalPotencies',id}).actions.find(a=>a.key===key);
 assert.deepEqual([b.base,b.positional],level===90?[400,460]:[500,560]);dispose(id);cases.push(id);
 for(const enhanced of [false,true])for(const selected of [false,true]){
  const id=`rpr-${key}-${level}-${enhanced}-${selected}`;create(id,'RPR',level,selected);let seq=0,events=[];
  const prep=['SOUL_SLICE','BLOOD_STALK',...(enhanced?[key==='GIBBET'?'GALLOWS':'GIBBET','SOUL_SLICE','BLOOD_STALK']:[])];
  for(const requested of [...prep,key]){
   const action=call({op:'resolveAction',id,action:requested}).action,origin=seq===prep.length?'sample':'prep'+seq;seq++;
   const r=call({op:'press',id,action,sequence:origin});assert(r.accepted,`${id}/${requested}`);
   events.push(...(r.state?.events??[]),...call({op:'advance',id,seconds:3}).events);
  }
  const input=events.find(e=>e.kind==='damage'&&e.args[0].originSequence==='sample').args[0].numericTargets[0];
  assert.equal(input.effectivePotency,(level===90?selected?460:520:560)+(enhanced?60:0));
  vectors.push({job:'RPR',key,level,selected,enhanced,input});dispose(id);cases.push(id);
 }
}
for(const level of [90,100])for(const extra of [{cnConditionalProfile:'unknown'},
 {cnConditionalProfile:`cn-2026.10.06-conditional${level===90?100:90}-v1`},{cnPotencyProfile:undefined},{numericProfile:undefined}]){
 assert.throws(()=>create('invalid','NIN',level,true,extra));cases.push('reject '+level+'/'+JSON.stringify(extra));
}
for(const level of [70,80]){
 assert.throws(()=>call({op:'create',id:'invalid',job:'DRG',level,cnConditionalProfile:'cn-2026.10.06-conditional90-v1'}));cases.push('reject '+level);
}
create('unselected','NIN',90,false);assert.throws(()=>call({op:'conditionalPotencies',id:'unselected'}));dispose('unselected');cases.push('unselected inspection rejected');
create('selected','DRG',90);create('old','DRG',90,false);create('hundred','DRG',100);
for(const [id,expected] of [['selected',100],['old',140],['hundred',140],['selected',100]])
 assert.equal(call({op:'actions',id}).actions.find(a=>a.key==='CHAOTIC_SPRING').damagePotency,expected);
for(const id of ['selected','old','hundred'])dispose(id);cases.push('interleaved sessions preserve contract isolation');
fs.writeFileSync(process.argv[2],JSON.stringify({passed:cases.length,cases,vectors},null,2));
console.log(JSON.stringify({passed:cases.length,vectors:vectors.length}));
