const fs=require('fs'),path=require('path'),crypto=require('crypto');
const root=path.resolve(__dirname,'../..');
const file=p=>path.join(root,p);
const read=p=>JSON.parse(fs.readFileSync(file(p),'utf8').replace(/^\uFEFF/,''));
const save=(p,x)=>fs.writeFileSync(file(p),JSON.stringify(x,null,2)+'\n');
const hash=p=>crypto.createHash('sha256').update(fs.readFileSync(file(p))).digest('hex').toUpperCase();
const lines=p=>fs.readFileSync(file(p),'utf8').replace(/^\uFEFF/,'').trim().split(/\r?\n/).map(JSON.parse);
const observation=p=>JSON.parse(lines(p).findLast(l=>l.Status==='executed').Message);
const assert=(ok,message)=>{if(!ok)throw Error(message);};
const manifest=read('Native/JobEngine/Generated/manifest.json');
assert(hash('Native/JobEngine/Generated/job-engine.js')===manifest.bundleSha256.toUpperCase(),'Bundle changed');
for(const input of manifest.inputs)assert(hash(input.path)===input.sha256.toUpperCase(),`Bundle input changed: ${input.path}`);
assert(!manifest.inputs.some(i=>i.path.endsWith('/src/Game/Jobs/BLU.ts')),'BLU executable module is included');
const profile=read('Tools/JobEngineBuild/headless/rule-profile.json');
const provenance=read('Builds/JobMechanisms/rule-provenance.json');
const engine=read('Builds/JobMechanisms/engine-tests.json');
const native=read('Builds/JobMechanisms/native-core-validation.json');
const status=lines('Builds/JobMechanisms/native-final-status.jsonl').at(-1).snapshot;
const trx=fs.readFileSync(file('Builds/JobMechanisms/results/job-mechanisms-final.trx'),'utf8');
const counters=trx.match(/<Counters\b([^>]+)\/>/)[1];
const count=k=>Number(counters.match(new RegExp(`\\b${k}="(\\d+)"`))[1]);
assert(engine.passed===407&&engine.jobs.length===21,'Engine checks diverged');
assert(count('passed')===88&&count('failed')===0,'Component regressions failed');
assert(native.JobCount===21&&native.AllPassed&&native.Post90SkillGatesChecked===94&&native.BellReactionModelChecked&&native.FeyUnionModelHealingChecked&&
    native.HealerBarrierRules===8&&native.NativeActorWrites===false&&native.RuleProfile===profile.id,'Native model checks failed');
assert(provenance.barrierActions===8&&provenance.cnConditionalContexts===20&&provenance.bundleSha256===manifest.bundleSha256,'Rule provenance changed');
const before=observation('Builds/JobMechanisms/native-before.jsonl'),after=observation('Builds/JobMechanisms/native-after.jsonl');
const same=(a,b)=>JSON.stringify(a)===JSON.stringify(b);
assert(status.state==='offline'&&!status.busy&&after.Status==='Offline'&&!after.IsContained,'Runtime is not idle');
assert(same(before.Player,after.Player),'Player pose or HP changed');
const fields=Object.keys(before.CombatStats.Snapshot).filter(k=>k!=='CapturedAt');
for(const field of fields)assert(same(before.CombatStats.Snapshot[field],after.CombatStats.Snapshot[field]),`Native attribute changed: ${field}`);
assert(before.CombatStats.Gnum68===after.CombatStats.Gnum68&&before.CombatStats.Gnum72===after.CombatStats.Gnum72,'Job/level globals changed');
const deployment=read('Evidence/native-online/practice-deployment-v080.json');
for(const [name,expected] of Object.entries(deployment.Files))assert(hash('Builds/NativePractice/'+name)===expected.toUpperCase(),`Frozen package mismatch: ${name}`);
const assembly=hash('Builds/NativePractice/Moniqi.Practice.dll');
assert(assembly===hash('Builds/JobMechanismsFinalCandidate/single-path-candidate/Moniqi.Practice.dll'),'Current candidate is not deployed');
const sourcePaths=['Tools/JobEngineBuild/headless/reactions.ts','Tools/JobEngineBuild/headless/rule-profile.json','Tools/JobEngineBuild/source-fixes.cjs',
    'Tools/JobEngineBuild/verify-additive-rules.cjs','Sources/Combat/Rules/cn-2026.10.06/healer-barriers-v2.json',
    'Native/Runtime/AnoMech/Core/Combat/Rules/Barriers/CombatHealerBarrierRules.cs','Native/Runtime/AnoMech/Core/Combat/CombatHealerBarrierEffects.cs',
    'Native/Runtime/AnoMech/Core/Combat/Rules/Barriers/CombatShieldLedger.cs','Native/Runtime/AnoMech/Control/ClientCombatRuntime.cs'];
const report={utc:new Date().toISOString(),task:'Add missing mechanisms without redesigning existing ones;21 standard jobs, excluding BLU; prepare version synchronization',
    scope:{standardJobs:profile.jobs,excludedJobs:['BLU'],excludedExecutableModuleVerified:true,existingEncounterMechanicsPreserved:true,
        existingNativeActionHandlersChanged:false,existingNativeShield1457TransportChanged:false,originalSourceCheckoutRetained:true},
    rules:provenance,
    implemented:{feyUnion:'The existing model tick now heals when spending gauge; honors pet application delay, exhaustion, cancellation and fairy dismissal',
        bell:'Confirmed model damage events, one-second limit shared with existing helper, positive/unprotected damage only, immutable duplicate handling; no player action locks modified',
        healerBarriers:'Eight versioned SCH/SGE rules; nominal-heal-based per-target barriers, separate critical shields, Emergency Tactics single-heal conversion, confirmed-result ledger commit',
        shieldLedger:'Additional atomic batch registration; independent target/source instances and generations, existing preview/absorption logic retained'},
    tests:{engineChecks:engine.passed,componentChecks:count('passed'),componentFailures:count('failed'),loaderChecks:14,
        engine:'Builds/JobMechanisms/engine-tests.json',components:'Builds/JobMechanisms/results/job-mechanisms-final.trx',loader:'Builds/JobMechanisms/loader-checks.log'},
    native:{processId:52172,processStartUtcTicks:639284583888827067,runtimeId:status.runtimeId,assemblySha256:assembly,
        modelJobs:native.JobCount,post90Gates:native.Post90SkillGatesChecked,bellReactionModelChecked:true,feyUnionModelHealingChecked:true,barrierRulesLoaded:8,
        nativeActorWritesByValidation:false,reactionInputs:'Synthetic model events, not actual player incoming damage',
        core:'Builds/JobMechanisms/native-core-validation.json',idleUpdate:'Builds/JobMechanisms/idle-update.json'},
    restoration:{finalOffline:true,finalContained:false,playerPoseAndHealthEqual:true,jobAndLevelEqual:true,attributeFieldsCompared:fields.length,attributesEqual:true,
        mpWasNotSeparatelySampledThisBatch:true,before:'Builds/JobMechanisms/native-before.jsonl',after:'Builds/JobMechanisms/native-after.jsonl'},
    status:{missingMechanismDevelopmentStarted:true,thisAdditiveBatchImplementedAndDeployed:true,allStandardJobModelsExecutableInProcess:true,
        healerBarrierNativeStatusDeliveryComplete:false,liveIncomingDamageJobReactionOwnershipComplete:false,nativeAllJobOwnershipComplete:false,
        currentCnAllJobNumericsAccepted:false,fullDutyOrdinaryNumericAccepted:false},
    remaining:['Real friendly-target/native shield-status/HUD delivery and healing ownership migration','Observed cross-job shield replacement/absorption order',
        'Live incoming-damage and broken-shield event binding, per-target early Divine Caress regeneration','Real fairy targets/tether range and HP-threshold healing',
        'Position/party event inputs and current-CN numerical/timing calibration','Full ordinary DSR verification'],
    documentation:'Sources/Combat/MECHANISM-ADDITIONS.md',sourceHashes:sourcePaths.map(p=>({path:p,sha256:hash(p)}))};
save('Evidence/native-online/job-mechanisms-followup-20261025.json',report);
const requirements=read('Sources/Product/confirmed-requirements.json');
requirements.allJobsCombatCore.requirement='Import and complete21 standard combat jobs in a unified versioned core; exclude BLU; preserve existing mechanics and add missing effects through common native adapters';
requirements.allJobsCombatCore.currentScope={standardJobs:21,excludedJobs:['BLU'],preserveExistingMechanics:true,versionSynchronizationRequired:true,
    request:'继续做，不加入青魔法师，不做现有机制删除和改造，后续要做版本同步效果。缺少的机制现在开始开发和补充',
    report:'Evidence/native-online/job-mechanisms-followup-20261025.json'};
save('Sources/Product/confirmed-requirements.json',requirements);
const checkpoint=read('Evidence/native-online/checkpoint.json');checkpoint.status='standard21-additive-job-mechanisms-deployed-native-effect-ownership-incomplete';checkpoint.nowUtc=report.utc;
checkpoint.nextWork='Continue native friendly-target/shield delivery and real confirmed incoming-damage binding. Preserve existing mechanics, exclude BLU and keep versioned rules/provenance checks. Do not mistake synthetic model reactions or barrier ledger tests for native HP/status delivery.';
checkpoint.jobMechanisms={report:'Evidence/native-online/job-mechanisms-followup-20261025.json',runtimeId:status.runtimeId,assemblySha256:assembly,standardJobs:21,excludedJobs:['BLU']};
save('Evidence/native-online/checkpoint.json',checkpoint);
const latest=read('Evidence/native-online/dsr-native-validation-latest.json');latest.Utc=report.utc;latest.RuntimeId=status.runtimeId;latest.NativeAssemblySHA256=assembly;latest.JobMechanisms=report;
save('Evidence/native-online/dsr-native-validation-latest.json',latest);
console.log(JSON.stringify({engineChecks:engine.passed,componentChecks:count('passed'),runtimeId:status.runtimeId,assemblySha256:assembly,standardJobs:21,excludedJobs:['BLU']}));
