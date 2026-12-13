const fs=require('node:fs'),assert=require('node:assert/strict');
require('../../../Native/JobEngine/Generated/job-engine.js');
const rules=require('../../../Sources/Combat/Rules/cn-2026.10.06/numerical-potencies.json');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x)));
const cases=[],vectors=[];
function create(id,job,level,selected=true){return call({op:'create',id,job,level,seed:'cn-potencies',
 numericProfile:`cn-2026.10.06-numeric${level}-v1`,healingProfile:`cn-2026.10.06-healing${level}-v1`,
 ...(selected?{cnPotencyProfile:`cn-2026.10.06-potencies${level}-v1`}:{})});}
function press(id,action,sequence,extra={}){const r=call({op:'press',id,action,sequence,...extra});assert(r.accepted,`${id}/${action}: ${JSON.stringify(r)}`);return r;}
function step(id,seconds=5){return call({op:'advance',id,seconds});}
function dispose(id){call({op:'dispose',id});}
for(const rule of rules.Rules)for(const job of rule.Jobs)for(const [levelText,branch] of Object.entries(rule.Levels)){
 const level=+levelText,id=`${job}-${level}-${rule.Key}`;
 create(id,job,level);create(id+'-old',job,level,false);
 for(const [session,expected] of [[id,branch.CnPotency],[id+'-old',branch.SourcePotency]]){
  const a=call({op:'actions',id:session}).actions.find(a=>a.key===rule.Key);
  assert.equal(a[rule.Kind==='healing'?'healingPotency':'damagePotency'],expected,session);
 }
 dispose(id);dispose(id+'-old');cases.push(`${id}: corrected and original catalog`);
}
for(const level of [90,100])for(const job of rules.Rules.find(r=>r.Key==='SECOND_WIND').Jobs){
 const id=`heal-${job}-${level}`;create(id,job,level);
 const p=press(id,'SECOND_WIND','sample',{healTargetCount:1});
 const events=[...(p.state?.events??[]),...step(id).events];
 const e=events.find(e=>e.kind==='healing'&&e.args[0].skill==='SECOND_WIND');assert(e,id);
 const n=e.args[0].numericTargets[0];assert.equal(n.effectivePotency,level===90?500:800);assert.equal(n.canDirect,false);
 vectors.push({job,level,action:'SECOND_WIND',input:n});dispose(id);cases.push(id);
}
const paths=[['WAR',[],'UPHEAVAL'],['GNB',[],'BLASTING_ZONE'],
 ['RDM',['ACCELERATION','VERTHUNDER_III'],'VERFIRE'],['RDM',['ACCELERATION','VERAERO_III'],'VERSTONE'],
 ['RPR',['SOUL_SLICE','BLOOD_STALK','GIBBET','SOUL_SLICE'],'UNVEILED_GALLOWS'],
 ['RPR',['SOUL_SLICE','BLOOD_STALK','GALLOWS','SOUL_SLICE'],'UNVEILED_GIBBET']];
for(const [job,prep,action] of paths){const id=`damage-${job}-${action}`;create(id,job,90);
 for(const [i,key] of prep.entries()){press(id,key,'prep'+i);step(id);}
 const r=press(id,action,'sample');const events=[...(r.state?.events??[]),...step(id).events];
 const e=events.find(e=>e.kind==='damage'&&e.args[0].skill===action&&e.args[0].originSequence==='sample');assert(e,id);
 const n=e.args[0].numericTargets[0];assert.equal(n.basePotency,rules.Rules.find(r=>r.Key===action).Levels['90'].CnPotency);
 vectors.push({job,level:90,action,input:n});dispose(id);cases.push(id);
}
for(const level of [90,100])for(const combo of [true,false]){
 const id=`viper-${level}-${combo}`;create(id,'VPR',level);
 for(const [i,key] of ['WRITHING_SNAP','SERPENTS_IRE','REAWAKEN'].entries()){press(id,key,'prep'+i);step(id,3);}
 const action=combo?'FIRST_GENERATION':'SECOND_GENERATION';
 const r=press(id,action,'sample');const events=[...(r.state?.events??[]),...step(id,3).events];
 const e=events.find(e=>e.kind==='damage'&&e.args[0].skill===action&&e.args[0].originSequence==='sample');assert(e,id);
 const n=e.args[0].numericTargets[0];assert.equal(n.basePotency,480);assert.equal(n.additivePotency,combo?200:0);assert.equal(n.effectivePotency,combo?680:480);
 vectors.push({job:'VPR',level,action,input:n});dispose(id);cases.push(id);
}
for(const [level,profile,numeric] of [[70,'cn-2026.10.06-potencies90-v1',undefined],[90,'cn-2026.10.06-potencies100-v1','cn-2026.10.06-numeric90-v1'],[100,'unknown','cn-2026.10.06-numeric100-v1'],[90,'cn-2026.10.06-potencies90-v1',undefined]]){
 assert.throws(()=>call({op:'create',id:'bad',job:'WAR',level,cnPotencyProfile:profile,numericProfile:numeric}));cases.push(`reject ${level}/${profile}/${numeric}`);
}
fs.writeFileSync(process.argv[2],JSON.stringify({passed:cases.length,cases,vectors},null,2));
console.log(JSON.stringify({passed:cases.length,vectors:vectors.length}));
