const assert=require('node:assert/strict');
const fs=require('node:fs');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x)));
const p90='cn-2026.10.06-numeric90-v1',p100='cn-2026.10.06-numeric100-v1';
const cases=[];const vectors=[];
function test(name,fn){try{fn();cases.push(name);}catch(e){throw Error(name+': '+e.message,{cause:e});}}
function create(id,job,level=90,numericProfile=p90){return call({op:'create',id,job,level,numericProfile,seed:'numeric-contract',stats:{criticalHit:2082,directHit:1506,determination:1883}});}
function press(id,action,sequence=action,extra={}){const r=call({op:'press',id,action,sequence,...extra});assert.equal(r.accepted,true,`${id}/${action}`);return r;}
function step(id,seconds){return call({op:'advance',id,seconds});}
function dispose(id){call({op:'dispose',id});}
function stripped(state){const copy=JSON.parse(JSON.stringify(state));delete copy.id;delete copy.numericProfile;for(const e of copy.events)for(const a of e.args??[])if(a&&typeof a==='object')delete a.numericTargets;return copy;}
function hits(state){return state.events.filter(e=>['damage','healing','dot','hot'].includes(e.kind));}
const jobs=call({op:'catalog'}).jobs;
for(const {job,probeAction} of jobs)for(const level of [90,100])test(`${job}${level}: opt-in numeric inputs preserve source results`,()=>{
    const a=`plain-${job}`,b=`numeric-${job}`;create(b,job,level,level===90?p90:p100);
    call({op:'create',id:a,job,level,seed:'numeric-contract',stats:{criticalHit:2082,directHit:1506,determination:1883}});
    const actions=call({op:'actions',id:a}).actions;
    const key=actions.find(x=>x.key===probeAction)?.levelResolvedAction??probeAction;
    const ra=press(a,key,'probe'),rb=press(b,key,'probe');
    const sa=step(a,6),sb=step(b,6);
    assert.deepEqual(stripped(sa),stripped(sb));
    const events=[...hits(rb.state??{events:[]}),...hits(sb)];
    assert(events.some(e=>e.args[0].base>0));
    for(const e of events){
        const p=e.args[0];assert(Array.isArray(p.numericTargets));
        for(const n of p.numericTargets){
            assert.equal(n.profile,level===90?p90:p100);assert.equal(n.effectivePotency,n.basePotency+n.additivePotency);
            assert(n.timing.sourceTime<=n.timing.applicationTime+1e-9&&n.timing.snapshotTime<=n.timing.applicationTime+1e-9);
            assert.equal(n.attributes.criticalHit,2082);
            vectors.push({job,level,kind:e.kind,actionId:p.actionId,skill:p.skill,...n});
        }
    }
    assert(!hits(sa).some(e=>'numericTargets' in e.args[0]));dispose(a);dispose(b);
});
test('Unknown and mismatched profiles fail without creating sessions',()=>{
    for(const [level,profile] of [[90,p100],[100,p90],[70,p90],[80,p90],[90,'typo']])assert.throws(()=>create('invalid','DRG',level,profile));
    create('invalid','DRG');dispose('invalid');
});
test('Cast snapshot and application occur on separate source stages',()=>{
    create('cast','WHM');press('cast','GLARE_III','cast');
    assert.equal(hits(step('cast',1)).length,0);
    const e=hits(step('cast',2)).find(e=>e.args[0].skill==='GLARE_III');assert(e);
    const n=e.args[0].numericTargets[0];assert(n.timing.snapshotTime>n.timing.sourceTime);assert(n.timing.applicationTime>n.timing.snapshotTime);
    dispose('cast');
});
test('Combo potency is additive and duplicate inputs do not repeat hits',()=>{
    create('combo','WAR');press('combo','HEAVY_SWING','first');step('combo',3);press('combo','MAIM','second');
    const e=hits(step('combo',3)).find(e=>e.args[0].skill==='MAIM');assert(e.args[0].numericTargets[0].additivePotency>0);
    assert.equal(call({op:'press',id:'combo',action:'MAIM',sequence:'second'}).duplicate,true);
    assert.equal(hits(step('combo',2)).filter(e=>e.args[0].skill==='MAIM').length,0);dispose('combo');
});
test('Life Surge is a guarantee and does not add100% to a rate-conversion bonus',()=>{
    create('life','DRG');press('life','LIFE_SURGE');step('life',1);press('life','TRUE_THRUST');
    const n=hits(step('life',2)).find(e=>e.args[0].skill==='TRUE_THRUST').args[0].numericTargets[0];
    assert.equal(n.forceCritical,true);assert.equal(n.criticalRateBonus,0);assert.equal(n.forceDirect,false);dispose('life');
});
test('BLM elemental and Enochian factors come from the actual job state',()=>{
    create('fire','BLM');press('fire','FIRE_III');step('fire',5);press('fire','FIRE_IV');
    const n=hits(step('fire',5)).find(e=>e.args[0].skill==='FIRE_IV').args[0].numericTargets[0];
    assert(Math.abs(n.factors.reduce((v,x)=>v*x.factor,1)-1.8*1.22)<1e-9);dispose('fire');
});
test('Healing has no direct-hit outcome and retains its own source modifiers',()=>{
    create('heal','WHM');press('heal','TEMPERANCE');step('heal',1);press('heal','CURE_II','cure',{healTargetCount:1});
    const n=hits(step('heal',4)).find(e=>e.kind==='healing').args[0].numericTargets[0];
    assert.equal(n.canDirect,false);assert(n.factors.some(x=>x.factor===1.2));dispose('heal');
});
test('Barrage is marked for independent hits instead of one triple-damage critical roll',()=>{
    create('barrage','BRD');press('barrage','BARRAGE');step('barrage',1);press('barrage','REFULGENT_ARROW');
    const n=hits(step('barrage',3)).find(e=>e.args[0].skill==='REFULGENT_ARROW').args[0].numericTargets[0];
    assert.equal(n.independentHitsRequired,true);assert(n.factors.some(f=>f.factor===3));dispose('barrage');
});
test('Party damage uses the snapshot window rather than the later application clock',()=>{
    create('window','DRG');call({op:'partyEffects',id:'window',windows:[{statusId:1878,stacks:1,start:0,end:.1,targets:null,ownSource:false}]});
    press('window','TRUE_THRUST','early');const first=hits(step('window',3)).find(e=>e.args[0].skill==='TRUE_THRUST').args[0].numericTargets[0];
    assert(first.timing.snapshotTime<.1);assert(first.timing.applicationTime>.1);assert(first.factors.some(f=>f.factor===1.06));
    press('window','TRUE_THRUST','late');const second=hits(step('window',3)).find(e=>e.args[0].skill==='TRUE_THRUST').args[0].numericTargets[0];
    assert(!second.factors.some(f=>f.factor===1.06));dispose('window');
});
const output=process.argv[2];if(output)fs.writeFileSync(output,JSON.stringify({cases,passed:cases.length,vectors},null,2));
console.log(JSON.stringify({passed:cases.length,vectors:vectors.length,scope:'versioned source numeric/timing inputs; no native acceptance'}));
