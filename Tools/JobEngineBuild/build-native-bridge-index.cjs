const fs=require('fs'),crypto=require('crypto');
const source=JSON.parse(fs.readFileSync('Sources/Combat/source-job-bridge-catalog.json','utf8'));
const nativePath='Sources/Combat/cn-job-bridge-data-v5.json';
const native=JSON.parse(fs.readFileSync(nativePath,'utf8'));
const petNativePath='Sources/Combat/cn-sch-pet-helpers-20261026.json';
const petNative=JSON.parse(fs.readFileSync(petNativePath,'utf8'));
if(petNative.GameVersion!==native.GameVersion)throw Error('Pet helper client version differs');
for(const row of petNative.Actions){const old=native.Actions.find(a=>a.Id===row.Id);if(old&&JSON.stringify(old)!==JSON.stringify(row))throw Error('Pet native metadata conflicts with original row');if(!old)native.Actions.push(row);}

const fairyNativePath='Sources/Combat/cn-fairy-native-helpers-20261027.json';
const fairyNative=JSON.parse(fs.readFileSync(fairyNativePath,'utf8'));
if(fairyNative.GameVersion!==native.GameVersion)throw Error('Fairy helper client version differs');
for(const row of fairyNative.Actions){const old=native.Actions.find(a=>a.Id===row.Id);if(old&&JSON.stringify(old)!==JSON.stringify(row))throw Error('Fairy native metadata conflicts with original row');if(!old)native.Actions.push(row);}

const raiseNativePath='Sources/Combat/cn-resurrection-full-fields.json';
const raises=JSON.parse(fs.readFileSync(raiseNativePath,'utf8'));
if(raises.GameVersion!==native.GameVersion)throw Error('Resurrection targeting metadata version differs');
for(const row of raises.Actions){const original=native.Actions.find(a=>a.Id===row.Id);if(!original||row.Fields.DeadTargetBehaviour!==1||original.CanTargetParty!==row.Fields.CanTargetParty||original.Range!==row.Fields.Range||original.CanTargetSelf!==row.Fields.CanTargetSelf)throw Error('Resurrection actual targeting metadata identity differs');original.DeadTargetBehaviour=row.Fields.DeadTargetBehaviour;}
const hitRulePath='Sources/Combat/Rules/cn-2026.10.06/hit-recovery.json';
const hitRules=JSON.parse(fs.readFileSync(hitRulePath,'utf8'));
const hitEvidence=JSON.parse(fs.readFileSync('Sources/Combat/cn-hit-recovery-statuses-20261026.json','utf8'));
if(hitRules.GameVersion!==native.GameVersion||hitEvidence.GameVersion!==native.GameVersion||hitRules.SourceCommit!==source.sourceCommit)
 throw Error('Native recovery status contract version differs from the installed source or client');
const reviewedRecovery=new Map();
for(const rule of hitRules.Rules){
 if(hitEvidence.Statuses.find(row=>row.Id===rule.StatusId)?.NumericFields.ParamModifier!==rule.Percent)throw Error('Recovery status primary evidence differs from its rule');
 for(const job of rule.Jobs){
  const resource=source.jobs.find(row=>row.job===job)?.resources.find(row=>row.key===rule.Resource);
  const nativeStatus=native.Statuses.find(row=>row.Id===rule.StatusId);
  if(job==='BLU'||!resource||!nativeStatus||nativeStatus.Name!==resource.label?.zh||reviewedRecovery.has(job+':'+rule.Resource))throw Error('Recovery status contract has a missing or ambiguous job/resource identity');
  reviewedRecovery.set(job+':'+rule.Resource,rule.StatusId);
 }
}
const weaponRulePath='Sources/Combat/Rules/cn-2026.10.06/weapon-hit-recovery.json';
const weaponRules=JSON.parse(fs.readFileSync(weaponRulePath,'utf8'));
const weaponEvidencePath='Sources/Combat/cn-weapon-recovery-statuses-20261027.json';
const weaponEvidence=JSON.parse(fs.readFileSync(weaponEvidencePath,'utf8'));
if(weaponRules.GameVersion!==native.GameVersion||weaponEvidence.GameVersion!==native.GameVersion||weaponRules.SourceCommit!==source.sourceCommit)throw Error('Weapon recovery native data version differs');
for(const rule of weaponRules.Rules){
 const resource=source.jobs.find(j=>j.job===rule.Job)?.resources.find(r=>r.key===rule.Resource),row=weaponEvidence.Statuses.find(r=>r.Id===rule.StatusId),original=native.Statuses.find(r=>r.Id===rule.StatusId);
 if(rule.Job==='BLU'||!resource||row?.Name!==rule.StatusName||original?.Name!==rule.StatusName||!native.Actions.some(a=>a.Id===rule.ActionId))throw Error('Weapon recovery provider identity is not established');
 reviewedRecovery.set(rule.Job+':'+rule.Resource,rule.StatusId);
}
const established={REGEN:158,DIA:1871,BIOLYSIS:1895,LUCID_DREAMING:1204,GALVANIZE:297,CATALYZE:1918,
 EUKRASIAN_DIAGNOSIS:2607,DIFFERENTIAL_DIAGNOSIS:2608,EUKRASIAN_PROGNOSIS:2609,EUKRASIAN_DOSIS:2614,EUKRASIAN_DOSIS_II:2615,EUKRASIAN_DOSIS_III:2616,RAMPART:1191,BLOODWHETTING:2678,
 BLACKEST_NIGHT:1178,SHADE_SHIFT:488,MANAWARD:168,TEMPERA_COAT:3686,TEMPERA_GRASSA:3687,CREST_OF_TIME_BORROWED:2597,CREST_OF_TIME_RETURNED:2598,RADIANT_AEGIS:2702,HOLOS:3003,HOLOSAKOS:3365,KRASIS:2622};
const jobs=source.jobs.map(job=>({job:job.job,statuses:job.resources.filter(r=>r.maxTimeout>0||r.specialDebuff).map(resource=>{
 const matches=native.Statuses.filter(row=>row.Name===resource.label?.zh||row.EnglishName===resource.name);
 const contract=reviewedRecovery.get(job.job+':'+resource.key);
 const id=contract??established[resource.key]??(matches.length===1?matches[0].Id:null);
 return {key:resource.key,id,sourceName:resource.name,cnLabel:resource.label?.zh,kind:resource.isPetTracker?'pet':'status',
  candidates:matches.map(row=>({id:row.Id,name:row.Name})),resolution:contract?'reviewed-profile:'+(weaponRules.Rules.some(r=>r.Job===job.job&&r.Resource===resource.key)?weaponRules.Profile:hitRules.Profile):id?'existing-contract-or-unique-exact-name':'ambiguous-or-unmapped'};
})}));
const output={gameVersion:native.GameVersion,sourceCommit:source.sourceCommit,ruleProfile:source.ruleProfile,
 sourceSha256:crypto.createHash('sha256').update(fs.readFileSync('Sources/Combat/source-job-bridge-catalog.json')).digest('hex'),
 nativeSha256:crypto.createHash('sha256').update(fs.readFileSync(nativePath)).digest('hex'),
 supplementalNativeSources:[{path:weaponEvidencePath,sha256:crypto.createHash("sha256").update(fs.readFileSync(weaponEvidencePath)).digest("hex")},{path:raiseNativePath,sha256:crypto.createHash("sha256").update(fs.readFileSync(raiseNativePath)).digest("hex")},{path:petNativePath,sha256:crypto.createHash("sha256").update(fs.readFileSync(petNativePath)).digest("hex")},{path:fairyNativePath,sha256:crypto.createHash("sha256").update(fs.readFileSync(fairyNativePath)).digest("hex")}],
 statusRuleProfiles:[{profile:weaponRules.Profile,path:weaponRulePath,sha256:crypto.createHash('sha256').update(fs.readFileSync(weaponRulePath)).digest('hex')},{profile:hitRules.Profile,path:hitRulePath,sha256:crypto.createHash('sha256').update(fs.readFileSync(hitRulePath)).digest('hex')}],
 actions:native.Actions,jobs};
fs.writeFileSync('Sources/Combat/Rules/cn-2026.10.06/job-native-bridge.json',JSON.stringify(output,null,2)+'\n');
console.log(JSON.stringify({jobs:jobs.length,mapped:jobs.reduce((n,j)=>n+j.statuses.filter(s=>s.id).length,0),unresolved:jobs.reduce((n,j)=>n+j.statuses.filter(s=>!s.id).length,0)}));
