const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const vm=require('node:vm');
require('../../../Native/JobEngine/Generated/job-engine.js');
const call=x=>JSON.parse(global.MoniqiJobEngine(JSON.stringify(x)));
const cases=[],vectors=[];
const n90='cn-2026.10.06-numeric90-v1',h90='cn-2026.10.06-healing90-v1';
function test(name,fn){try{fn();cases.push(name);}catch(e){throw Error(name+': '+e.message,{cause:e});}}
function create(id,job,extra={}){return call({op:'create',id,job,level:90,numericProfile:n90,healingProfile:h90,ownedHealingPayloads:true,seed:'healing-inputs',stats:{criticalHit:2000,directHit:1500,determination:1800},...extra});}
function press(id,action,extra={}){
    const payload=call({op:'healingPayloadCatalog'}).Rules.find(r=>r.ActionKey===action);
    if(payload)extra={...extra,healingPayload:{profile:call({op:'healingPayloadCatalog'}).Profile,instance:action,target:'recipient',krasis:false,autophysis:false,partyMember:true,selfTarget:payload.Target==='self'}};
    const r=call({op:'press',id,action,sequence:action,...extra});assert.equal(r.accepted,true,action);return r;
}
function step(id,seconds){return call({op:'advance',id,seconds});}
function dispose(id){call({op:'dispose',id});}
function heal(state,skill){return state.events.find(e=>e.kind==='healing'&&e.args[0].skill===skill)?.args[0];}
for(const [job,skill] of [['WHM','CURE_II'],['SCH','ADLOQUIUM'],['AST','BENEFIC_II'],['SGE','DIAGNOSIS'],['PLD','CLEMENCY'],['RDM','VERCURE'],['WAR','EQUILIBRIUM'],['DRG','SECOND_WIND']])
for(const level of [90,100])test(`${job}${level} direct healing snapshots`,()=>{
    create('job',job,{level,numericProfile:`cn-2026.10.06-numeric${level}-v1`,healingProfile:`cn-2026.10.06-healing${level}-v1`});
    const first=press('job',skill,{healTargetCount:1});const p=heal(first.state,skill)??heal(step('job',5),skill);assert(p);
    const n=p.numericTargets[0];assert.equal(n.canDirect,false);assert.equal(n.forceDirect,false);assert.equal(n.component,'direct');
    assert(n.timing.snapshotTime<=n.timing.applicationTime);vectors.push({job,level,skill,barrier:p.barrier,input:n});dispose('job');
});
test('Independent healing contract rejects missing, mismatched and legacy levels',()=>{
    for(const extra of [{numericProfile:undefined},{healingProfile:'unknown'},{healingProfile:'cn-2026.10.06-healing100-v1'},{level:80}])assert.throws(()=>create('invalid','WHM',extra));
});
const catalog=call({op:'buffCatalog'}).buffs;
function buff(name,start,end,ownSource=false){const b=catalog.find(x=>x.name.replace(/[^A-Za-z]/g,'')===name);assert(b,name);return {statusId:b.statusId,stacks:1,start,end,ownSource,targets:name==='ChainStratagem'?[1]:null};}
test('Healing snapshots allied crit, excludes enemy crit, DH and damage buffs',()=>{
    create('party','WHM');call({op:'partyEffects',id:'party',windows:[buff('BattleLitany',0,2),buff('ChainStratagem',0,9),buff('BattleVoice',0,9),buff('Divination',0,9)]});
    press('party','CURE_II',{healTargetCount:1});const p=heal(step('party',4),'CURE_II');assert(p);
    assert(p.snapshotTime<2&&p.applicationTime>=2);assert.equal(p.numericTargets[0].criticalRateBonus,.1);
    assert.equal(p.numericTargets[0].directRateBonus,0);assert(!p.numericTargets[0].factors.some(f=>f.factor===1.06));dispose('party');
});
test('Own Litany is available to Second Wind without duplicate rate bonus',()=>{
    create('own','DRG');call({op:'partyEffects',id:'own',windows:[buff('BattleLitany',0,9,true)]});
    const r=press('own','SECOND_WIND',{healTargetCount:1});const p=heal(r.state,'SECOND_WIND')??heal(step('own',2),'SECOND_WIND');
    assert.equal(p.numericTargets[0].criticalRateBonus,.1);dispose('own');
});
test('Recitation remains one source critical result for healing and barrier',()=>{
    create('shield','SCH');press('shield','RECITATION');step('shield',1);press('shield','ADLOQUIUM',{healTargetCount:1});
    const p=heal(step('shield',4),'ADLOQUIUM');assert.equal(p.numericTargets[0].forceCritical,true);assert.deepEqual(p.barrier.critical,[true]);dispose('shield');
});
test('Barrier source critical draw includes the same snapshotted allied rate bonus',()=>{
    let additional=0;
    for(let seed=0;seed<40;seed++){
        const outcomes=[];
        for(const bonus of [false,true]){
            create('rate','SCH',{seed:'barrier-rate-'+seed});
            if(bonus)call({op:'partyEffects',id:'rate',windows:[buff('BattleLitany',0,9)]});
            press('rate','ADLOQUIUM',{healTargetCount:1});const p=heal(step('rate',4),'ADLOQUIUM');
            assert.equal(p.numericTargets[0].criticalRateBonus,bonus?.1:0);outcomes.push(p.barrier.critical[0]);dispose('rate');
        }
        assert(!outcomes[0]||outcomes[1]);if(!outcomes[0]&&outcomes[1])additional++;
    }
    assert(additional>0,'The same source draws must expose at least one additional critical with Litany');
});
const previousPath=process.env.MONIQI_PREVIOUS_HEAL_ENGINE??path.resolve(__dirname,'../../../Builds/AllJobCombat20261030d/frozen/Native/JobEngine/Generated/job-engine.js');
for(const [job,skill] of [['WHM','HEALING_WIND'],['WHM','BREATH_OF_THE_EARTH'],['WHM','PULSE_OF_LIFE'],['DRG','BRAVER'],['BLM','SKYSHARD'],['BRD','BIGSHOT']])test(`${skill}: limit break cannot borrow an ordinary potency formula`,()=>{
    create('lb',job);const r=press('lb',skill,{healTargetCount:1});const events=[...(r.state?.events??[]),...step('lb',15).events];
    const p=events.find(e=>['damage','healing'].includes(e.kind)&&e.args[0].skill===skill)?.args[0];assert(p);
    assert(p.numericTargets.every(n=>n.component==='limit-break'));dispose('lb');
});
const previous={};vm.runInNewContext(fs.readFileSync(previousPath,'utf8'),previous);
for(const [job,skill] of [['WHM','CURE_II'],['SCH','ADLOQUIUM'],['AST','BENEFIC_II'],['SGE','DIAGNOSIS'],['PLD','CLEMENCY'],['RDM','VERCURE'],['WAR','EQUILIBRIUM'],['DRG','SECOND_WIND']])
for(const level of [90,100])test(`${job}${level} legacy healing matches frozen batch d`,()=>{
    const payload=call({op:'healingPayloadCatalog'}).Rules.find(r=>r.ActionKey===skill);
    const requests=[{op:'create',id:'legacy',job,level,ownedHealingPayloads:true,seed:'legacy-heal',stats:{criticalHit:2000,directHit:1500,determination:1800}},
        {op:'press',id:'legacy',action:skill,sequence:skill,healTargetCount:1,...(payload?{healingPayload:{instance:skill,target:'recipient',krasis:false,autophysis:false,partyMember:true,selfTarget:payload.Target==='self'}}:{})},
        {op:'advance',id:'legacy',seconds:5},{op:'dispose',id:'legacy'}];
    for(const request of requests)assert.deepEqual(call(request),JSON.parse(previous.MoniqiJobEngine(JSON.stringify(request))));
});
if(process.argv[2])fs.writeFileSync(process.argv[2],JSON.stringify({passed:cases.length,cases,vectors},null,2));
console.log(JSON.stringify({passed:cases.length,vectors:vectors.length}));
