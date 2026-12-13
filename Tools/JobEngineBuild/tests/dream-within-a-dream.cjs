const assert=require('node:assert/strict'),fs=require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x))),cases=[];
const test=(name,fn)=>{fn();cases.push(name);};
function create(id,level,selected=true,more={}){return call({op:'create',id,job:'NIN',level,seed:'dream',numericProfile:`cn-2026.10.06-numeric${level}-v1`,
 ...(selected?{dreamProfile:`cn-2026.10.06-dream${level}-v1`}:{}),...more});}
const advance=(id,seconds)=>call({op:'advance',id,seconds});
const press=(id,action='DREAM_WITHIN_A_DREAM',sequence='dream')=>{const s=call({op:'press',id,action,sequence});assert(s.accepted);return s;};
const hits=s=>s.events.filter(e=>e.kind==='damage'&&e.args[0].skill==='DREAM_WITHIN_A_DREAM').map(e=>e.args[0]);
for(const level of [90,100])for(const selected of [false,true])test(`${level}/${selected}: exact hit count, potency, time and once-only input`,()=>{
 const id=`dream-${level}-${selected}`;create(id,level,selected);press(id);
 const first=advance(id,.713),rest=advance(id,1),all=[...hits(first),...hits(rest)];
 assert.equal(hits(first).length,selected?1:0);assert.equal(all.length,selected?3:1);
 for(const [index,p] of all.entries()){
   assert.equal(p.base,selected?180:540);assert.equal(p.numericTargets[0].effectivePotency,p.base);
   assert.equal(p.numericTargets[0].independentHitsRequired,selected);
   assert(Math.abs(p.applicationTime-(selected?[.713,.847,.98][index]:.98))<1e-8);
   if(selected){assert.equal(p.dream.index,index);assert.equal(p.dream.count,3);assert.equal(p.dream.instance,'dream:dream');}
   else assert.equal(p.dream,undefined);
 }
 press(id);assert.equal(hits(advance(id,2)).length,0);call({op:'dispose',id});
});
for(const level of [90,100])test(`${level}: selected and unselected sessions never share timing overrides`,()=>{
 const a=`selected-${level}`,b=`unselected-${level}`;create(a,level);create(b,level,false);
 press(a);press(b);assert.equal(hits(advance(a,.8)).length,1);assert.equal(hits(advance(b,.8)).length,0);
 assert.equal(hits(advance(a,.3)).length,2);assert.equal(hits(advance(b,.3)).length,1);
 call({op:'dispose',id:a});call({op:'dispose',id:b});
});
for(const level of [90,100])test(`${level}: one attribute/party snapshot survives expiry`,()=>{
 const id=`snapshot-${level}`,sub=level===90?400:420,stats={criticalHit:2000,directHit:1500,determination:1600,skillSpeed:sub,spellSpeed:sub,piety:level===90?390:440};
 create(id,level,true,{stats,attributeTimeline:{contract:'cn-2026.10.06-attribute-timeline-v1',frames:[
  {revision:0,at:0,stats},{revision:1,at:.8,stats:{...stats,criticalHit:2500}}]}});
 call({op:'partyEffects',id,windows:[{statusId:1878,stacks:1,start:0,end:.8,targets:null,ownSource:false}]});press(id);
 const all=hits(advance(id,2));assert.equal(all.length,3);
 for(const p of all){assert.equal(p.numericTargets[0].attributes.criticalHit,2000);assert.equal(p.numericTargets[0].attributeRevision,0);assert(p.numericTargets[0].factors.some(f=>f.factor===1.06));}
 call({op:'dispose',id});
});
for(const more of [{job:'BRD'},{level:80},{level:70},{numericProfile:undefined},{dreamProfile:'cn-2026.10.06-dream100-v1'}])
 test('Reject mismatched contract '+JSON.stringify(more),()=>assert.throws(()=>create('bad-dream',90,true,more)));
if(process.argv[2])fs.writeFileSync(process.argv[2],JSON.stringify({passed:cases.length,cases},null,2));
console.log(JSON.stringify({passed:cases.length}));
