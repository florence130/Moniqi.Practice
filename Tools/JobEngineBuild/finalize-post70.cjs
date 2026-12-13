const fs=require('fs'),path=require('path'),crypto=require('crypto');
const root=path.resolve(__dirname,'../..');
const file=p=>path.join(root,p);
const read=p=>JSON.parse(fs.readFileSync(file(p),'utf8').replace(/^\uFEFF/,''));
const hash=p=>crypto.createHash('sha256').update(fs.readFileSync(file(p))).digest('hex').toUpperCase();
const save=(p,value)=>fs.writeFileSync(file(p),JSON.stringify(value,null,2)+'\n');
const lines=p=>fs.readFileSync(file(p),'utf8').replace(/^\uFEFF/,'').trim().split(/\r?\n/).map(JSON.parse);
const observation=p=>JSON.parse(lines(p).findLast(l=>l.Status==='executed').Message);
const assert=(value,message)=>{if(!value)throw Error(message);};
const manifest=read('Native/JobEngine/Generated/manifest.json');
assert(hash('Native/JobEngine/Generated/job-engine.js')===manifest.bundleSha256.toUpperCase(),'Bundle changed');
for(const input of manifest.inputs)assert(hash(input.path)===input.sha256.toUpperCase(),`Input changed: ${input.path}`);
const engine=read('Builds/Post70Audit/engine-tests.json');
const audit=read('Sources/Combat/official-job-guide-audit.json');
const index=read('Sources/Combat/all-jobs-source-index.json');
const cn=read('Sources/Combat/cn-all-jobs-linked-actions-v2.json');
const native=read('Builds/Post70Audit/native-core-final-validation.json');
const status=lines('Builds/Post70Audit/native-final-status.jsonl').at(-1).snapshot;
const before=observation('Builds/Post70Audit/native-before.jsonl');
const after=observation('Builds/Post70Audit/native-final-observation.jsonl');
const trx=fs.readFileSync(file('Builds/Post70Audit/results/post70-native-final.trx'),'utf8');
const counters=trx.match(/<Counters\b([^>]+)\/>/)[1];
const count=name=>Number(counters.match(new RegExp(`\\b${name}="(\\d+)"`))[1]);
assert(engine.passed===380 && native.AllPassed && native.JobCount===22 && native.Post90SkillGatesChecked===94,'Core results changed');
assert(count('failed')===0 && count('passed')===63,'Plugin regressions failed');
assert(status.state==='offline'&&!status.busy&&after.Status==='Offline'&&!after.IsContained,'Final runtime is not idle');
const same=(a,b)=>JSON.stringify(a)===JSON.stringify(b);
const attributes=Object.keys(before.CombatStats.Snapshot).filter(k=>k!=='CapturedAt');
assert(same(before.Player,after.Player),'Player pose/health changed');
for(const key of attributes)assert(same(before.CombatStats.Snapshot[key],after.CombatStats.Snapshot[key]),`Native attribute changed: ${key}`);
assert(before.CombatStats.Gnum68===after.CombatStats.Gnum68&&before.CombatStats.Gnum72===after.CombatStats.Gnum72,'Job/level globals changed');
const deployment=read('Evidence/native-online/practice-deployment-v080.json');
for(const [name,expected] of Object.entries(deployment.Files))assert(hash('Builds/NativePractice/'+name)===expected.toUpperCase(),`Frozen package changed: ${name}`);
const dll=hash('Builds/NativePractice/Moniqi.Practice.dll');
assert(dll===hash('Builds/Post70FinalCandidate/single-path-candidate/Moniqi.Practice.dll'),'Final candidate was not deployed');
const corrections=read('Tools/JobEngineBuild/headless/level-corrections.json');
for(const correction of corrections){
 const entry=index.jobs.find(j=>j.job===correction.job).actions.find(a=>a.key===correction.key);
 assert(entry.sourceUnlockLevel===correction.level&&entry.cnUnlockLevel===correction.level,`CN level mismatch: ${correction.key}`);
}
const report={utc:new Date().toISOString(),task:'Audit the imported job core against post7.0 mechanics and installed CN data; apply confirmed corrections',
 source:{repository:index.sourceRepository,commit:manifest.source,declaredCombatPatch:manifest.sourcePatch,upstreamCheckoutModified:false,bundleSha256:manifest.bundleSha256,
    localSourceFixes:manifest.localFixes,unlockLevelCorrections:corrections,manifest:'Native/JobEngine/Generated/manifest.json'},
 references:{officialGuides:audit.jobs.filter(j=>j.guideParsed).length,pveActionRows:audit.jobs.reduce((n,j)=>n+j.actions.length,0),post90Rows:audit.jobs.reduce((n,j)=>n+j.post90.length,0),
    officialLevelMismatchesAfterCorrections:audit.jobs.flatMap(j=>j.levelMismatches),cnGameVersion:cn.GameVersion,cnRows:cn.Rows.length,cnNonPlayerFlagRows:cn.Rows.filter(r=>!r.IsPlayerAction).length,
    cnObservation:'Sources/Combat/cn-all-jobs-linked-actions-v2.json',audit:'Sources/Combat/official-job-guide-audit.json',sourceEntriesWithCnRows:index.jobs.reduce((n,j)=>n+j.actions.filter(a=>a.cnActionRowObserved).length,0),
    historicalPlayerOnlyMatchCount:745,currentPlayerFlagMatchCount:index.jobs.reduce((n,j)=>n+j.actions.filter(a=>a.cnPlayerActionAvailable).length,0),nameMatchesAreNotEffectValidation:true},
 tests:{engineChecks:engine.passed,pluginChecks:count('passed'),pluginFailures:count('failed'),loaderChecks:14,engine:'Builds/Post70Audit/engine-tests.json',plugin:'Builds/Post70Audit/results/post70-native-final.trx',loader:'Builds/Post70Audit/loader-checks-final.log'},
 native:{processId:52172,processStartUtcTicks:639284583888827067,runtimeId:status.runtimeId,assemblySha256:dll,modelJobs:native.JobCount,post90SkillGates:native.Post90SkillGatesChecked,
    allPassed:native.AllPassed,nativeActorWrites:native.NativeActorWrites,validation:'Builds/Post70Audit/native-core-final-validation.json',idleUpdate:'Builds/Post70Audit/idle-update-final.json'},
 restoration:{playerPoseAndHealthEqual:true,jobAndLevelEqual:true,attributeFieldsCompared:attributes.length,allComparedNativeAttributesEqual:true,finalOffline:true,finalContained:false,
    before:'Builds/Post70Audit/native-before.jsonl',after:'Builds/Post70Audit/native-final-observation.jsonl',mpWasNotSeparatelySampledThisBatch:true},
 status:{post70AuditCompleted:true,confirmedCorrectionsDeployed:true,allSourceJobModulesExecutableInGameProcess:true,nativeAllJobOwnershipComplete:false,currentCnAllJobNumericsAccepted:false,fullRetailSkillCoverageAccepted:false,fullDutyOrdinaryNumericAccepted:false},
 remaining:['Per-friendly-target shields, Emergency Tactics conversion and shield overwrite/absorption','Incoming-damage driven Bell, shield breaks, retaliation and HP-threshold healing','Fey Union healing ticks and autonomous pet targeting','Position, interruption and party-member resource events','Source timing/pet scaling and current CN trait/numeric adaptation','One native owner for every live resource/status/effect; full ordinary DSR verification'],
 documentation:'Sources/Combat/POST70-RULE-AUDIT.md'};
assert(report.references.officialLevelMismatchesAfterCorrections.length===0,'Official action levels diverged');
save('Evidence/native-online/post70-rule-audit-followup-20261025.json',report);
const checkpoint=read('Evidence/native-online/checkpoint.json');
checkpoint.status='post70-rules-audited-and-confirmed-corrections-deployed-native-ownership-incomplete';checkpoint.nowUtc=report.utc;
checkpoint.nextWork='Continue common native target/shield/incoming-damage/party-event ownership using the imported7.5 core. Retain the post70 gap audit; do not treat model validation as all-job live effect coverage or CN numeric acceptance.';
checkpoint.post70RuleAudit={report:'Evidence/native-online/post70-rule-audit-followup-20261025.json',runtimeId:status.runtimeId,assemblySha256:dll,nativeOwnershipComplete:false};
save('Evidence/native-online/checkpoint.json',checkpoint);
const latest=read('Evidence/native-online/dsr-native-validation-latest.json');
latest.Utc=report.utc;latest.RuntimeId=status.runtimeId;latest.NativeAssemblySHA256=dll;latest.Post70RuleAudit=report;
save('Evidence/native-online/dsr-native-validation-latest.json',latest);
const requirements=read('Sources/Product/confirmed-requirements.json');
requirements.allJobsCombatCore.post70Audit={requestedOn:'2026-10-25',request:'核对规则内核，对照7.0后职业技能效果，补充缺失机制',report:'Evidence/native-online/post70-rule-audit-followup-20261025.json',scope:'Current source7.5 audit, installed CN rows and confirmed local corrections; remaining native/effect gaps stay explicit'};
save('Sources/Product/confirmed-requirements.json',requirements);
console.log(JSON.stringify({engineChecks:engine.passed,pluginChecks:count('passed'),runtimeId:status.runtimeId,assemblySha256:dll,cnRows:cn.Rows.length,attributeFieldsCompared:attributes.length}));
