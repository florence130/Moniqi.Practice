const fs=require('fs'),path=require('path'),crypto=require('crypto');
const root=path.resolve(__dirname,'../..');
const read=p=>JSON.parse(fs.readFileSync(path.join(root,p),'utf8').replace(/^\uFEFF/,''));
const assert=(ok,message)=>{if(!ok)throw Error(message);};
const profile=read('Tools/JobEngineBuild/headless/rule-profile.json');
const barriers=read('Sources/Combat/Rules/cn-2026.10.06/healer-barriers-v2.json');
const cn=read('Sources/Combat/cn-all-jobs-linked-actions-v2.json');
const manifest=read('Native/JobEngine/Generated/manifest.json');
const mantra=read('Sources/Combat/Rules/cn-2026.10.06/mantra.json');
const actions=read('Sources/Combat/cn-player-actions.raw.json');
const nativeBridge=read('Sources/Combat/Rules/cn-2026.10.06/job-native-bridge.json');
const earth=read('Sources/Combat/Rules/cn-2026.10.06/mnk-earth.json');
const nativeRows=read('Sources/Combat/cn-job-bridge-data-v1.json');
const mnk100=read('Sources/Combat/Rules/cn-2026.10.06/mnk100.json');
const mnk100Evidence=read('Sources/Combat/mnk100-numeric-evidence-20261027.json');
const mnk100Rows=read('Sources/Combat/cn-job-bridge-data-v5.json');
assert(mnk100.Profile==='cn-2026.10.06-owned-mnk100-v1'&&mnk100.GameVersion===cn.GameVersion&&mnk100.SourceCommit===manifest.source&&
 mnk100.JobId===20&&mnk100.Level===100&&mnk100.BaseMain===440&&mnk100.BaseSub===420&&mnk100.LevelDiv===2780&&mnk100.WeaponJobModifier===110&&
 mnk100.AttackPowerCoefficient===237&&mnk100.FireReadyDuration===20&&mnk100Evidence.ClassJob20.ModifierStrength===110&&
 mnk100Evidence.ParamGrow100.BaseSpeed===420&&mnk100Evidence.ParamGrow100.LevelModifier===2780&&mnk100Evidence.Level100Constants.NonTankAttackPowerCoefficient===237,'MNK100 constants/evidence diverged');
for(const item of mnk100Evidence.EvidenceFiles)assert(crypto.createHash('sha256').update(fs.readFileSync(path.join(root,item.Path))).digest('hex')===item.Sha256.toLowerCase(),'MNK100 numeric evidence bytes changed');
for(const [id,description] of [[3841,'可以发动金刚周天'],[3842,'可以发动绝空拳'],[3843,'可以发动乾坤斗气弹']])
 assert(mnk100Rows.Statuses.some(s=>s.Id===id&&s.Description===description)&&mnk100.NeutralReadinessStatuses.includes(id),'MNK100 readiness status changed');
assert(/FiresRumination = 3843/.test(fs.readFileSync(path.join(root,'Builds/MnkEarthResearch20261027/BossMod-MNK-pinned.cs'),'utf8')),'MNK100 Fire readiness identity changed');
assert(manifest.inputs.some(i=>i.path==='Sources/Combat/Rules/cn-2026.10.06/mnk100.json'),'Explicit MNK100 rule absent from bundle');
assert(profile.cnBuild===cn.GameVersion&&barriers.GameVersion===cn.GameVersion,'CN build changed; retain the old rules and review a new profile');
assert(profile.nativeBarrierProfile===barriers.Profile&&profile.sourceCommit===manifest.source&&profile.sourcePatch===manifest.sourcePatch&&cn.SourceCommit===manifest.source,'Rule provenance diverged');
assert(profile.jobs.length===21&&!profile.jobs.includes('BLU'),'Job scope diverged');
assert(!manifest.inputs.some(i=>i.path.endsWith('/src/Game/Jobs/BLU.ts')),'Excluded executable job entered the bundle');
const mantraAction=actions.Rows.find(r=>r.Id===mantra.Rule.ActionId);
assert(mantra.GameVersion===cn.GameVersion&&mantra.SourceCommit===manifest.source&&actions.GameVersion===cn.GameVersion,'Mantra provenance diverged');
assert(nativeBridge.gameVersion===mantra.GameVersion&&nativeBridge.sourceCommit===mantra.SourceCommit&&
 nativeBridge.jobs.find(j=>j.job==='MNK')?.statuses.find(s=>s.key==='MANTRA')?.id===mantra.Rule.StatusId,'Mantra native status identity diverged');
assert(mantraAction&&!mantraAction.Fields.IsPvP&&mantraAction.Fields.ClassJobLevel===mantra.Rule.MinimumLevel&&
 mantraAction.Fields.EffectRange===mantra.Rule.Radius&&mantraAction.DescriptionText.includes(`提高${mantra.Rule.ReceivedHealingPercent}%`)&&
 mantraAction.DescriptionText.includes(`持续时间：${mantra.Rule.DurationSeconds}秒`),'Mantra differs from the installed CN action');
const mantraSource=fs.readFileSync(path.join(root,'Sources/Combat/External/xivintheshell/src/Game/Jobs/MNK.ts'),'utf8');
const mantraAbility=mantraSource.match(/makeMNKResourceAbility\("MANTRA",\s*(\d+),\s*"cd_MANTRA",\s*\{([^]*?)\n\}\);/);
assert(mantraAbility&&Number(mantraAbility[1])===mantra.Rule.MinimumLevel&&
 new RegExp('applicationDelay:\\s*'+String(mantra.Rule.ApplicationDelay).replace('.','\\.')+'\\s*,').test(mantraAbility[2]),'Mantra application delay differs from the pinned source');
assert(new RegExp('makeMNKResource\\("MANTRA",\\s*1,\\s*\\{\\s*timeout:\\s*'+mantra.Rule.DurationSeconds+'\\s*\\}\\)').test(mantraSource),'Mantra duration differs from the pinned source');
assert(manifest.inputs.some(i=>i.path==='Sources/Combat/Rules/cn-2026.10.06/mantra.json'),'Mantra rules are absent from the generated manifest');
const riddle=cn.Rows.find(r=>r.Id===earth.RiddleAction),reply=cn.Rows.find(r=>r.Id===earth.ReplyAction);
assert(earth.GameVersion===cn.GameVersion&&earth.SourceCommit===manifest.source&&nativeRows.GameVersion===cn.GameVersion,'MNK Earth provenance diverged');
assert(riddle&&!riddle.IsPvP&&riddle.Level===earth.MinimumLevel&&
 riddle.DescriptionPlain.includes(`减轻${earth.ReductionPercent}%`)&&riddle.DescriptionPlain.includes(`持续时间：${earth.RiddleDuration}秒`)&&
 riddle.DescriptionPlain.includes(`恢复力：${earth.ResolvePotency}`)&&riddle.DescriptionPlain.includes(`持续时间：${earth.ResolveDuration}秒`)&&
 riddle.DescriptionPlain.includes(`持续时间：${earth.RuminationDuration}秒`),'Riddle of Earth differs from the installed CN action');
assert(reply&&!reply.IsPvP&&reply.Level===earth.MinimumLevel&&reply.DescriptionPlain.includes(`恢复力：${earth.ReplyPotency}`)&&
 reply.DescriptionPlain.includes(`金刚决意状态中恢复力：${earth.EnhancedReplyPotency}`),"Earth's Reply differs from the installed CN action");
assert(nativeRows.Actions.some(a=>a.Id===earth.ReplyAction&&!a.IsPvP&&a.CastType===2&&a.EffectRange===earth.ReplyRadius),"Earth's Reply party radius differs from the installed CN action");
assert(nativeRows.Statuses.some(s=>s.Id===earth.RiddleStatus&&s.Name==='金刚极意'&&s.Description==='减轻所受到的一部分伤害')&&
 nativeRows.Statuses.some(s=>s.Id===earth.ResolveStatus&&s.Name==='金刚决意'&&s.Description==='体力会随时间逐渐恢复')&&
 nativeRows.Statuses.some(s=>s.Id===earth.RuminationStatus&&s.Name==='金刚周天预备'),'MNK Earth status identities diverged');
assert(manifest.inputs.some(i=>i.path==='Sources/Combat/Rules/cn-2026.10.06/mnk-earth.json'),'MNK Earth rules are absent from the generated manifest');
const mnkWindows=read('Sources/Combat/Rules/cn-2026.10.06/mnk-status-windows.json');
assert(mnkWindows.Profile==='cn-2026.10.06-mnk-owned-status-windows-v1'&&mnkWindows.GameVersion===cn.GameVersion&&mnkWindows.SourceCommit===manifest.source&&mnkWindows.MaximumNativeLevel===90,'MNK status-window provenance diverged');
assert(mnkWindows.Rules.length===2,'MNK status-window scope changed');
for(const rule of mnkWindows.Rules){
 const row=cn.Rows.find(r=>r.Id===rule.ActionId);
 assert(row&&row.Level===rule.MinimumLevel&&row.DescriptionPlain.includes(`持续时间：${rule.Duration}秒`),'MNK status window differs from installed CN action');
 assert(new RegExp('makeMNKResource\\("'+rule.Resource+'",\\s*1,\\s*\\{\\s*timeout:\\s*'+String(rule.SourceDuration).replace('.','\\.')+'\\s*\\}\\)').test(mantraSource),'MNK original padded source window changed');
}
assert(manifest.inputs.some(i=>i.path==='Sources/Combat/Rules/cn-2026.10.06/mnk-status-windows.json'),'MNK status-window profile missing from generated manifest');
const brotherhood=read('Sources/Combat/Rules/cn-2026.10.06/mnk-brotherhood-lifecycle.json');
const brotherhoodAction=cn.Rows.find(r=>r.Id===brotherhood.ActionId);
const brotherhoodStatuses=read('Sources/Combat/cn-party-resource-statuses-20261026.json');
assert(brotherhood.Profile==='cn-2026.10.06-owned-mnk-brotherhood-lifecycle-v1'&&brotherhood.GameVersion===cn.GameVersion&&
 brotherhood.SourceCommit===manifest.source&&brotherhood.MaximumNativeLevel===90&&brotherhood.Resource==='MEDITATIVE_BROTHERHOOD'&&
 brotherhood.StatusId===1182&&brotherhood.NormalCapacity===5&&brotherhood.ActiveCapacity===10,'MNK Brotherhood profile diverged');
assert(brotherhoodAction&&brotherhoodAction.Level===brotherhood.MinimumLevel&&brotherhoodAction.DescriptionPlain.includes(`持续时间：${brotherhood.Duration}秒`)&&
 brotherhoodAction.DescriptionPlain.includes(`斗气最大档数增加至${brotherhood.ActiveCapacity}档`),'MNK Brotherhood CN contract diverged');
assert(nativeRows.Statuses.some(s=>s.Id===brotherhood.StatusId&&s.Name==='义结金兰：斗气')&&
 /MeditativeBrotherhood\s*=\s*1182/.test(fs.readFileSync(path.join(root,'Builds/MnkEarthResearch20261027/BossMod-MNK-pinned.cs'),'utf8')),'MNK Brotherhood status identity diverged');
assert(brotherhoodStatuses.GameVersion===cn.GameVersion&&brotherhoodStatuses.Statuses.some(s=>s.Id===1182&&
 s.NumericFields.CanStatusOff===true&&s.NumericFields.ParamModifier===brotherhood.ActiveCapacity&&s.DescriptionMacro.includes('给为自身附加此状态的武僧提升斗气')),
 'MNK recipient-owned chakra/status-off contract diverged');
assert(/new Resource\(\s*"CHAKRA",\s*5,\s*Math\.min\(state\.resources\.get\("CHAKRA"\)\.availableAmount\(\), 5\)/.test(mantraSource),'Pinned Brotherhood clamp contract changed');
assert(manifest.inputs.some(i=>i.path==='Sources/Combat/Rules/cn-2026.10.06/mnk-brotherhood-lifecycle.json'),'MNK Brotherhood profile missing from generated manifest');
const mnkHit=read('Sources/Combat/Rules/cn-2026.10.06/mnk-hit-recovery-context.json');
assert(mnkHit.Profile==='cn-2026.10.06-mnk-hit-recovery-context-v1'&&mnkHit.GameVersion===cn.GameVersion&&mnkHit.SourceCommit===manifest.source&&
 mnkHit.Job===20&&mnkHit.OriginatingStatus===84&&mnkHit.MinimumLevel===70&&mnkHit.MaximumLevel===90&&
 mnkHit.Basis==='confirmed-parent-amount-no-second-modifier','MNK derived recovery context diverged');
assert(JSON.stringify(mnkHit.Statuses.map(s=>s.StatusId))==='[107,108,109,110,1181,1182,2513,2687]','MNK derived context scope changed');
for(const status of mnkHit.Statuses)assert(nativeRows.Statuses.some(s=>s.Id===status.StatusId&&s.Description===status.Description),`MNK recovery status differs from CN: ${status.StatusId}`);
function evaluateConditions(text,job,level){
 let previous;
 do{previous=text;text=text.replace(/<if\(\[gnum(68|72)(==|>=)(\d+)\],(\d+),(\d+)\)>/g,(_,key,op,value,yes,no)=>{
  const actual=key==='68'?job:level;return (op==='=='?actual===Number(value):actual>=Number(value))?yes:no;
 });}while(text!==previous);
 assert(!text.includes('<if('),'Unsupported conditional macro requires review');
 return text;
}
const mnkFeint=read('Sources/Combat/Rules/cn-2026.10.06/mnk-feint.json');
const arms=read('Sources/Combat/Rules/cn-2026.10.06/melee-arms-length.json');
const armsAction=cn.Rows.find(r=>r.Id===arms.ActionId);
assert(arms.Profile==='cn-2026.10.06-owned-melee-arms-length-v1'&&arms.GameVersion===cn.GameVersion&&arms.SourceCommit===manifest.source&&
 JSON.stringify(arms.Jobs)==='["MNK","DRG","NIN","SAM","RPR","VPR"]'&&arms.StatusId===1209&&arms.MinimumLevel===70&&arms.MaximumLevel===100,'Melee Arm\'s Length profile diverged');
assert(armsAction&&armsAction.Level===arms.UnlockLevel&&armsAction.RecastSeconds===arms.Cooldown&&armsAction.DescriptionPlain.includes(`持续时间：${arms.Duration}秒`)&&
 armsAction.DescriptionPlain.includes(`使攻击者减速${arms.SlowPercent}%`)&&armsAction.DescriptionPlain.includes(`持续时间：${arms.SlowDuration}秒`),'Arm\'s Length CN description diverged');
assert(nativeRows.Statuses.some(s=>s.Id===arms.StatusId&&s.Name==='亲疏自行'&&s.Description.includes('除特定攻击之外击退与吸引无效')),'Arm\'s Length native status identity diverged');
assert(manifest.inputs.some(i=>i.path==='Sources/Combat/Rules/cn-2026.10.06/melee-arms-length.json')&&manifest.localFixes.includes('melee-owned-arms-length-CN-six-seconds'),'Owned melee utility profile absent from bundle');
const thunderclap=actions.Rows.find(r=>r.Id===25762);
assert(thunderclap&&thunderclap.Fields.ClassJobLevel===35&&thunderclap.Fields.Recast100ms===300&&thunderclap.Fields.MaxCharges===2&&
 thunderclap.Fields.Range===20&&thunderclap.Fields.AffectsPosition&&thunderclap.Fields.RequiresLineOfSight&&
 !thunderclap.Fields.CanTargetSelf&&thunderclap.Fields.CanTargetParty&&thunderclap.Fields.CanTargetHostile&&!thunderclap.Fields.CanTargetAlly&&
 thunderclap.DescriptionText.includes('止步状态下无法发动')&&thunderclap.DescriptionMacro.includes('gnum72>=84'),'Thunderclap CN movement boundary differs');
const thunderclapAbility=mantraSource.match(/makeMNKAbility\("THUNDERCLAP",\s*35,\s*"cd_THUNDERCLAP",\s*\{([^]*?)\n\}\);/);
assert(thunderclapAbility&&/cooldown:\s*30\s*,/.test(thunderclapAbility[1])&&/maxCharges:\s*3\s*,/.test(thunderclapAbility[1])&&
 !/onConfirm|onApplication|onExecute/.test(thunderclapAbility[1]),'Thunderclap source boundary changed; review actual movement delivery');
const feintAction=cn.Rows.find(r=>r.Id===mnkFeint.ActionId);
const roleSource=fs.readFileSync(path.join(root,'Sources/Combat/External/xivintheshell/src/Game/Jobs/RoleActions.ts'),'utf8');
assert(/makeResource\(job, "ARMS_LENGTH", 1, \{ timeout: 6\.5 \}\)/.test(roleSource)&&/rscType: "ARMS_LENGTH",\s*applicationDelay: 0\.62,\s*cooldown: 120/.test(roleSource),'Original Arm\'s Length source window/delay/CD changed');
const roleData=fs.readFileSync(path.join(root,'Sources/Combat/External/xivintheshell/src/Game/Data/Shared/Role.ts'),'utf8');
const nativeProject=fs.readFileSync(path.join(root,'Native/Runtime/AnoMech/AnoMech.csproj'),'utf8');
assert(mnkFeint.Profile==='cn-2026.10.06-owned-mnk-feint-v1'&&mnkFeint.GameVersion===cn.GameVersion&&mnkFeint.SourceCommit===manifest.source&&
 mnkFeint.ActionId===7549&&mnkFeint.StatusId===1195&&mnkFeint.MinimumOwnedLevel===70&&mnkFeint.MaximumOwnedLevel===90&&mnkFeint.Denominator===100,'MNK native-only Feint provenance diverged');
assert(feintAction&&!feintAction.IsPvP&&feintAction.Level===mnkFeint.UnlockLevel&&feintAction.RecastSeconds===90&&
 feintAction.DescriptionPlain.includes(`物理攻击造成的伤害降低${mnkFeint.Denominator-mnkFeint.PhysicalNumerator}%`)&&
 feintAction.DescriptionPlain.includes(`魔法攻击造成的伤害降低${mnkFeint.Denominator-mnkFeint.MagicalNumerator}%`),'Feint CN action differs');
for(const level of [70,80,90,97,98,100])assert(evaluateConditions(feintAction.DescriptionMacro,20,level).includes(`持续时间：<edgecolortype(0)><colortype(0)>${level>=mnkFeint.EnhancedUnlockLevel?mnkFeint.EnhancedDuration:mnkFeint.Duration}秒`),'Feint CN duration boundary differs');
assert(nativeRows.Statuses.some(s=>s.Id===mnkFeint.StatusId&&s.Name==='牵制'&&s.Description==='物理攻击和魔法攻击所造成的伤害降低'),'Feint CN status identity differs');
const feintAbility=roleSource.match(/makeResourceAbility\(MELEE_JOBS,\s*"FEINT",\s*(\d+),\s*"cd_FEINT",\s*\{([^]*?)\n\}\);/);
assert(feintAbility&&Number(feintAbility[1])===mnkFeint.UnlockLevel&&/applicationDelay:\s*0\.537\s*,/.test(feintAbility[2])&&
 /duration:\s*\(state\)\s*=>\s*\(state\.hasTraitUnlocked\("ENHANCED_FEINT"\)\s*&&\s*15\)\s*\|\|\s*10/.test(feintAbility[2])&&
 /ENHANCED_FEINT:\s*\{\s*name:\s*"Enhanced Feint",\s*level:\s*98\s*\}/.test(roleData),'Feint pinned application delay/duration/trait changed');
assert(nativeProject.includes('Include="../../../Sources/Combat/Rules/cn-2026.10.06/mnk-feint.json" LogicalName="Moniqi.Combat.MnkFeint.json"'),'Native-only Feint embedded profile missing');
let contexts=0;
for(const rule of barriers.Rules){
 const row=cn.Rows.find(r=>r.Id===rule.Action);
 assert(row&&!row.IsPvP&&row.Level===rule.MinimumLevel,`CN action identity/level changed: ${rule.Action}`);
 for(const level of [70,80,90,100].filter(l=>l>=rule.MinimumLevel)){
  const text=evaluateConditions(row.DescriptionMacro,rule.Job,level);
  const ratios=[...text.matchAll(/(\d+)%/g)].map(m=>Number(m[1]));
  const expected=level>=rule.EnhancedLevel?rule.EnhancedRatio:rule.Ratio;
  assert(ratios.filter(r=>r===expected).length>=(rule.CriticalStatus?2:1),`Barrier ratio changed: ${rule.Action}@${level}`);
  contexts++;
 }
}
const guide=read('Sources/Combat/official-job-guide-audit.json').jobs.find(j=>j.job==='SCH');
const union=guide.actions.find(a=>a.name==='Fey Union');
assert(union&&union.description.includes(`Cure Potency: ${profile.feyUnion.potency}`)&&union.description.includes('10 periodically'),'Fey Union guide comparison changed');
const output={ruleProfile:profile.id,barrierProfile:barriers.Profile,jobs:profile.jobs.length,cnConditionalContexts:contexts,barrierActions:barriers.Rules.length,
 sourceCommit:manifest.source,cnBuild:cn.GameVersion,bundleSha256:manifest.bundleSha256,excludedExecutableJobs:manifest.excludedExecutableJobs,
 mantraProfile:mantra.Profile,mantraAction:mantra.Rule.ActionId,
 mnkEarthProfile:earth.Profile,mnk100Profile:mnk100.Profile,meleeArmsLengthProfile:arms.Profile,
 mnkBrotherhoodProfile:brotherhood.Profile,mnkHitRecoveryContext:mnkHit.Profile,
 nativeOnlyProfiles:[{profile:mnkFeint.Profile,path:'Sources/Combat/Rules/cn-2026.10.06/mnk-feint.json',bundleInputRequired:false,
  sha256:crypto.createHash('sha256').update(fs.readFileSync(path.join(root,'Sources/Combat/Rules/cn-2026.10.06/mnk-feint.json'))).digest('hex')}],
 mnkHitRecoveryContextSha256:crypto.createHash('sha256').update(fs.readFileSync(path.join(root,'Sources/Combat/Rules/cn-2026.10.06/mnk-hit-recovery-context.json'))).digest('hex'),
 cnObservationSha256:crypto.createHash('sha256').update(fs.readFileSync(path.join(root,'Sources/Combat/cn-all-jobs-linked-actions-v2.json'))).digest('hex'),
 barrierRulesSha256:crypto.createHash('sha256').update(fs.readFileSync(path.join(root,'Sources/Combat/Rules/cn-2026.10.06/healer-barriers-v2.json'))).digest('hex')};
fs.mkdirSync(path.join(root,'Builds/JobMechanisms'),{recursive:true});
fs.writeFileSync(path.join(root,'Builds/JobMechanisms/rule-provenance.json'),JSON.stringify(output,null,2)+'\n');
console.log(JSON.stringify(output));
