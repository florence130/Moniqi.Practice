const assert=require('node:assert/strict'),fs=require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x))),cases=[];
const profile='cn-2026.10.06-smn-auto-application90-v1';
const test=(name,fn)=>{fn();cases.push(name);};
const create=(id,selected=true,more={})=>call({op:'create',id,job:'SMN',level:90,seed:'smn-clock',numericProfile:'cn-2026.10.06-numeric90-v1',...(selected?{smnAutoApplicationProfile:profile}:{}),...more});
const advance=(id,seconds)=>call({op:'advance',id,seconds});
const press=(id,action,sequence=action)=>{const r=call({op:'press',id,action,sequence});assert(r.accepted,action);return r;};
const hits=s=>s.events.filter(e=>e.kind==='damage'&&e.args[0].overTime==='DEMI_AUTO').map(e=>e.args[0]);
for(const selected of [false,true])for(const phoenix of [false,true])test(`${selected}/${phoenix}: four independent calculation and application clocks`,()=>{
 const id=`smn-${selected}-${phoenix}`;create(id,selected);
 if(phoenix){press(id,'SUMMON_BAHAMUT');advance(id,30);advance(id,30);}
 press(id,phoenix?'SUMMON_PHOENIX':'SUMMON_BAHAMUT','summon');
 const first=advance(id,3.1631);assert.equal(hits(first).length,selected?0:1);
 const rest=advance(id,11),all=[...hits(first),...hits(rest)];assert.equal(all.length,4);
 for(const [index,p] of all.entries()){
  assert.equal(p.actionId,phoenix?16519:7428);assert.equal(p.base,150);assert.equal(p.originSequence,'summon');
  assert(Math.abs(p.applicationTime-p.snapshotTime-(selected?1.025:0))<1e-8);
  assert(Math.abs(p.snapshotTime-(phoenix?60:0)-(index+1)*3.163)<1e-8);
  assert.equal(p.smnAutoApplication?.profile,selected?profile:undefined);
  assert.equal(p.numericTargets[0].timing.applicationTime,p.applicationTime);
  assert.equal(p.numericTargets[0].timing.snapshotTime,p.snapshotTime);
 }
 call({op:'dispose',id});
});
for (const selected of [false, true]) test(`level 100: ${selected ? 'selected' : 'unselected'} solar, Bahamut and Phoenix clocks`, () => {
 const id=`smn-demi100-${selected}`, profile100='cn-2026.10.06-smn-auto-application100-v1';
 create(id,false,{level:100,numericProfile:'cn-2026.10.06-numeric100-v1',...(selected?{smnAutoApplicationProfile:profile100}:{})});
 let sequence=0;
 for(const [summon,action,delay] of [['SOLAR_BAHAMUT',36993,.803],['BAHAMUT',7428,1.025],['SOLAR_BAHAMUT',36993,.803],['PHOENIX',16519,1.025]]) {
  press(id,'SUMMON_'+summon,`demi-${++sequence}`);
  const before=hits(advance(id,3.1631));
  assert.equal(before.length,selected?0:1);
  const shots=[...before,...hits(advance(id,13))];
  assert.equal(shots.length,4);
  for(const shot of shots) {
   assert.equal(shot.actionId,action);
   assert.equal(shot.numericTargets[0].timing.applicationTime,shot.applicationTime);
   assert(Math.abs(shot.applicationTime-shot.snapshotTime-(selected?delay:0))<1e-8);
  }
  advance(id,30);
  advance(id,13.837);
 }
 call({op:'dispose',id});
});
test('snapshot survives party removal and a later attribute frame',()=>{
 const id='smn-snapshot',stats={criticalHit:1530,directHit:1087,determination:1465,skillSpeed:400,spellSpeed:400,piety:390};
 create(id,true,{stats,attributeTimeline:{contract:'cn-2026.10.06-attribute-timeline-v1',frames:[{revision:0,at:0,stats},{revision:1,at:4,stats:{...stats,criticalHit:1800}}]}});
 call({op:'partyEffects',id,windows:[{statusId:1878,stacks:1,start:3,end:4,targets:null,ownSource:false}]});
 press(id,'SUMMON_BAHAMUT');assert.equal(hits(advance(id,3.5)).length,0);
 call({op:'partyEffects',id,windows:[]});
 const first=hits(advance(id,.7))[0],later=hits(advance(id,4))[0];
 assert.equal(first.numericTargets[0].attributeRevision,0);assert.equal(first.numericTargets[0].attributes.criticalHit,1530);
 assert(first.numericTargets[0].factors.some(f=>f.factor===1.06));
 assert.equal(later.numericTargets[0].attributeRevision,1);assert.equal(later.numericTargets[0].attributes.criticalHit,1800);
 assert(!later.numericTargets[0].factors.some(f=>f.factor===1.06));call({op:'dispose',id});
});
test('disposing a session with in-flight damage cannot leak to a replacement',()=>{
 create('smn-dispose');press('smn-dispose','SUMMON_BAHAMUT');advance('smn-dispose',3.5);call({op:'dispose',id:'smn-dispose'});
 create('smn-dispose');assert.equal(hits(advance('smn-dispose',2)).length,0);call({op:'dispose',id:'smn-dispose'});
});
for(const more of [{level:70},{level:80},{level:100},{job:'BLM'},{numericProfile:undefined},{smnAutoApplicationProfile:'wrong'}])test('rejects '+JSON.stringify(more),()=>{
 assert.throws(()=>create('smn-invalid',true,more));
});
if(process.argv[2])fs.writeFileSync(process.argv[2],JSON.stringify({passed:cases.length,cases},null,2));
console.log(JSON.stringify({passed:cases.length}));
