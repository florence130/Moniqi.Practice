const assert=require('node:assert/strict'),fs=require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x)));
const before={criticalHit:2000,directHit:1500,determination:1800,skillSpeed:400,spellSpeed:400,piety:390};
const after={criticalHit:1600,directHit:1200,determination:1500,skillSpeed:900,spellSpeed:900,piety:390};
const passed=[];
function test(name,fn){try{fn();passed.push(name);}catch(e){throw Error(name+': '+e.message,{cause:e});}}
function create(id,job,at=.1,more={}){return call({op:'create',id,job,level:90,numericProfile:'cn-2026.10.06-numeric90-v1',stats:before,
 attributeTimeline:{contract:'cn-2026.10.06-attribute-timeline-v1',frames:[{revision:0,at:0,stats:before},{revision:1,at,stats:after}]},...more});}
function press(id,action,sequence=action){const r=call({op:'press',id,action,sequence});assert.equal(r.accepted,true);return r;}
const advance=(id,seconds)=>call({op:'advance',id,seconds});
const dispose=id=>call({op:'dispose',id});
const find=(state,skill)=>state.events.find(e=>e.args?.[0]?.skill===skill&&e.args[0].numericTargets)?.args[0];
for(const {job,probeAction} of call({op:'catalog'}).jobs)test(job+': future hits use changed attributes',()=>{
 const id='timeline-'+job;create(id,job);advance(id,1);press(id,probeAction);const p=find(advance(id,7),probeAction);assert(p);
 assert.equal(p.numericTargets[0].attributeRevision,1);assert.deepEqual(p.numericTargets[0].attributes,Object.fromEntries(Object.entries(after).filter(([k])=>k!=='piety')));dispose(id);
});
test('A delayed hit keeps pre-expiry attributes; next input uses new ones',()=>{
 create('delay','DRG');press('delay','TRUE_THRUST','first');const first=find(advance('delay',3),'TRUE_THRUST');assert(first);
 assert(first.snapshotTime<.1&&first.applicationTime>.1);assert.equal(first.numericTargets[0].attributeRevision,0);assert.equal(first.numericTargets[0].attributes.criticalHit,2000);
 press('delay','TRUE_THRUST','second');const second=find(advance('delay',3),'TRUE_THRUST');assert.equal(second.numericTargets[0].attributeRevision,1);dispose('delay');
});
test('A cast uses attributes at confirmation rather than cast start',()=>{
 create('cast','WHM',.5);press('cast','GLARE_III');const p=find(advance('cast',4),'GLARE_III');assert(p.sourceTime<.5&&p.snapshotTime>.5);
 assert.equal(p.numericTargets[0].attributeRevision,1);assert.equal(p.numericTargets[0].attributes.criticalHit,1600);dispose('cast');
});
test('DoT ticks retain the original application snapshot after a food change',()=>{
 create('dot','WHM',1);press('dot','DIA');const p=advance('dot',12).events.filter(e=>e.kind==='dot').map(e=>e.args[0]);assert(p.length>=2);
 assert(p.every(e=>e.numericTargets[0].attributeRevision===0&&e.numericTargets[0].attributes.criticalHit===2000));dispose('dot');
});
test('Future GCDs change without resetting the running GCD',()=>{
 create('gcd','DRG');press('gcd','TRUE_THRUST');advance('gcd',1);
 const action=()=>call({op:'actions',id:'gcd'}).actions.find(a=>a.key==='TRUE_THRUST');
 const during=action().availability;assert(during.cdRecastTime>=2.5);assert(during.timeTillAvailable>1.5);
 assert.equal(call({op:'press',id:'gcd',action:'TRUE_THRUST',sequence:'too-early'}).accepted,false);
 advance('gcd',2);press('gcd','TRUE_THRUST','next');assert(action().availability.cdRecastTime<2.5);dispose('gcd');
});
test('Timeline rejects unowned, mismatching, unordered or incomplete inputs',()=>{
 for(const more of [{numericProfile:undefined},{stats:{...before,criticalHit:2001}},
  {attributeTimeline:{contract:'wrong',frames:[]}},
  {attributeTimeline:{contract:'cn-2026.10.06-attribute-timeline-v1',frames:[{revision:0,at:0,stats:before},{revision:1,at:0,stats:after}]}}])
  assert.throws(()=>create('invalid','DRG',.1,more));
 create('invalid','DRG');dispose('invalid');
});
const result={passed:passed.length,cases:passed};if(process.argv[2])fs.writeFileSync(process.argv[2],JSON.stringify(result,null,2));console.log(JSON.stringify(result));
