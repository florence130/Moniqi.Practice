const applied=[];
function replace(text,before,after,id){
 const count=text.split(before).length-1;
 if(count!==1)throw Error(`${id}: expected one pinned source anchor, got ${count}`);
 applied.push(id);
 return text.replace(before,after);
}
function transform(file,input){
 let text=input.replace(/\r\n/g,'\n');
 const edit=(before,after,id)=>{text=replace(text,before,after,id);};
 // The snapshot reader can reuse a slot reference until its owning map replaces it.
 // In-place changes to a timer, amount or stack never skip a live read.
 if(file.endsWith('/Game/Resources.ts')){
  for(const [declaration, id] of [
   ['set(cd: CoolDown) {', 'cooldown'],
   ['set(resource: Resource) {', 'resource'],
   ['initialize(rscType: ResourceKey) {', 'debuff'],
  ]) edit(declaration, declaration + '\n\t\t(this.game as any).nativeSlotRevision = ((this.game as any).nativeSlotRevision ?? 0) + 1;',
   'snapshot-'+id+'-replacement');
  // Fail at build time if the pinned accessors stop being transparent reads.
  const compact = text.replace(/\s+|\/\/[^\n]*/g, '');
  for (const getter of ['availableAmount(){returnthis.currentValue;}',
   'availableAmountIncludingDisabled():number{returnthis.currentValue;}',
   'stacksAvailable():number{returnsuper.availableAmount();}', 'maxStacks(){returnthis.maxValue;}',
   'timeTillNextStackAvailable(){returnthis.#timeTillNextStackAvailable;}',
   'currentStackCd(){returnthis.#currentRecast;}'])
   if (!compact.includes(getter)) throw Error(`Unsupported snapshot accessor: ${getter}`);
  // These timers are private in the pinned shell. Check the actual live values
  // together, without assuming a full charge means a zero timer or default recast.
  const currentRecast = 'currentStackCd() {\n\t\treturn this.#currentRecast;\n\t}';
  edit(currentRecast, currentRecast + `
    nativeMatchesIdle(row: { value: number; currentStackCd: number; maxStacks: number }) {
      return this.#timeTillNextStackAvailable === 0 && this.#currentRecast === row.currentStackCd &&
        this.currentValue === row.value && this.maxValue === row.maxStacks;
    }`, 'owned-cooldown-idle-match');
  // In the pinned implementation restore() is a no-op for a full cooldown.
  // Skip that interpreted call only for the owned party model. Charged and
  // partially recovered cooldowns still run the original fractional loop.
  edit('for (const cd of this.#map.values()) cd.restore(deltaTime);',
   `const owned = (this.game as any).nativePartyOwned === true;
    for (const cd of this.#map.values()) {
      if (!owned || (cd as any).currentValue < cd.maxValue) cd.restore(deltaTime);
    }`, 'skip-full-owned-cooldown-restores');
 }
 if(file.endsWith('/Game/Skills.ts')){
  const nativePotencyAnchor='export const MOVEMENT_SKILL_ANIMATION_LOCK = 0.8;';
  edit(nativePotencyAnchor,`function nativeBasePotency(state: GameState, name: ActionKey, kind: string, base: number): number {
    const value=(state as any).nativeCnPotency?.(name,kind,base) ?? base;
    return (state as any).nativeCnConditionalPotency?.(name,kind,value) ?? value;
  }
  function nativeComboPotency(state: GameState,name: ActionKey,combo?: ComboPotency): ComboPotency | undefined {
    if(!combo || !(state as any).nativeCnConditionalPotency)return combo;
    return {...combo,potency:nativeBasePotency(state,name,"combo",getBasePotency(state,combo.potency))};
  }
  function nativePositionalPotency(state: GameState,name: ActionKey,pos?: PositionalPotency): PositionalPotency | undefined {
    if(!pos || !(state as any).nativeCnConditionalPotency)return pos;
    return {...pos,potency:nativeBasePotency(state,name,"positional",getBasePotency(state,pos.potency)),
      comboPotency:pos.comboPotency===undefined?undefined:nativeBasePotency(state,name,"positional-combo",getBasePotency(state,pos.comboPotency))};
  }
  \n`+nativePotencyAnchor,'bridge-explicit-CN-potency-hook');
  for(const [before,after,count] of [
    ['getBasePotency(state, params.potency)','nativeBasePotency(state,name,"damage",getBasePotency(state, params.potency))',3],
    ['getBasePotency(state, params.healingPotency)','nativeBasePotency(state,name,"healing",getBasePotency(state, params.healingPotency))',3],
    ['getBasePotency(state, params.potency!)','nativeBasePotency(state,name,"damage",getBasePotency(state, params.potency!))',2]]){
    if(text.split(before).length-1!==count)throw Error('bridge-CN-potency: pinned constructor count changed');
    text=text.split(before).join(after);
  }
  applied.push('bridge-CN-potency-preserves-combo-total');
  const conditionAnchor='\t\t\t\t\tparams.combo,\n\t\t\t\t\tparams.positional,';
  if(text.split(conditionAnchor).length-1!==2)throw Error('bridge-CN-conditional-potency: pinned constructor count changed');
  text=text.split(conditionAnchor).join('\t\t\t\t\tnativeComboPotency(state,name,params.combo),\n\t\t\t\t\tnativePositionalPotency(state,name,params.positional),');
  applied.push('bridge-CN-conditional-potency');
  const anchor='\tjobs.forEach((job) => setSkill(job, info.name, info));';
  if(text.split(anchor).length-1!==4)throw Error('bridge-source-combo-metadata: pinned constructor count changed');
  text=text.split(anchor).join(`\t(info as any).nativeCombo=(params as any).combo;
    (info as any).nativeResource=(params as any).rscType;
    (info as any).nativeNumericalBranches=(state: GameState)=>({
      base:info.potencyFn(state),
      combo:nativeComboPotency(state,name,(params as any).combo)?.potency,
      positional:nativePositionalPotency(state,name,(params as any).positional)?.potency,
      positionalCombo:nativePositionalPotency(state,name,(params as any).positional)?.comboPotency});
`+anchor);
  applied.push('bridge-source-combo-metadata');
 }
 if(file.endsWith('/Game/Jobs/RoleActions.ts')){
  edit('rscType: "ARMS_LENGTH",\n\t\tapplicationDelay: 0.62,',
   'rscType: "ARMS_LENGTH",\n        duration: (state) => (state as any).nativeRoleResistance?.Duration ?? (state as any).nativeMeleeUtilities?.Duration ?? 6.5,\n\t\tapplicationDelay: 0.62,','melee-owned-arms-length-CN-six-seconds');
  edit('rscType: "SURECAST",\n\t\tapplicationDelay: 0,',
   'rscType: "SURECAST",\n        duration: (state) => (state as any).nativeRoleResistance?.Duration ?? 6.5,\n\t\tapplicationDelay: 0,','role-owned-surecast90-CN-six-seconds');
 }
 if(file.endsWith('/Game/GameState.ts')){
  // Empty caster areas still run confirmation, payment, recast and friendly effects.
  // Their bookkeeping target cannot engage autos or create a first-hit combat event.
  edit('this.refreshAutoBasedOnSkill(skill, capturedCastTime, true);',
   'if (!(node as any).nativeNoHostileContact) this.refreshAutoBasedOnSkill(skill, capturedCastTime, true);','bridge-empty-area-spell-autos');
  edit('skill.startsAuto || (skill.startsAuto !== false && potency && potencyNumber > 0);',
   '!(node as any).nativeNoHostileContact && (skill.startsAuto || (skill.startsAuto !== false && potency && potencyNumber > 0));','bridge-empty-area-ability-autos');
  const combatAnchor='if (potency && !this.hasResourceAvailable("IN_COMBAT")) {';
  if(text.split(combatAnchor).length-1!==2)throw Error('bridge-empty-area-combat: pinned callback count changed');
  text=text.split(combatAnchor).join('if (potency && !(node as any).nativeNoHostileContact && !this.hasResourceAvailable("IN_COMBAT")) {');
  applied.push('bridge-empty-area-combat');
  edit('controller.resolvePotency(potency);\n\t\t\t\t\t\tif (!this.hasResourceAvailable("IN_COMBAT")) {',
   'controller.resolvePotency(potency);\n\t\t\t\t\t\tif (!(node as any).nativeNoHostileContact && !this.hasResourceAvailable("IN_COMBAT")) {','bridge-empty-area-spell-combat');
  edit('this.cooldowns.tick(timeToTick);',
   'if (!(this as any).nativeHoldJobTimers) this.cooldowns.tick(timeToTick);', 'owned80-hold-job-recasts-during-stasis');
  // One Iron Jaws node owns both bites. End only the effect that was replaced or expired.
  edit('effectBuff.node.removeUnresolvedOvertimePotencies(kind, i);',
   'effectBuff.node.removeUnresolvedOvertimePotencies(kind, i, effect);','bridge-dot-expiry-by-effect');
  edit('removeBuff.node?.removeUnresolvedOvertimePotencies(kind, targetNumber);',
   'removeBuff.node?.removeUnresolvedOvertimePotencies(kind, targetNumber, removeEffect);','bridge-dot-exclusion-by-effect');
  edit('effectBuff.node.removeUnresolvedOvertimePotencies(kind, targetNumber);',
   'effectBuff.node.removeUnresolvedOvertimePotencies(kind, targetNumber, effectName);','bridge-dot-refresh-by-effect');
  edit('Math.min(applicationDelay, -displayTime) + Debug.epsilon',
   '((this as any).nativeMonotonicAutoStart ? Math.max(0, Math.min(applicationDelay, -displayTime)) : Math.min(applicationDelay, -displayTime)) + Debug.epsilon','bridge-owned-auto-start-cannot-rewind-source-clock');
  edit('\t\tpotency.addModifiers(...this.jobSpecificAutoPotencyModifiers());',
   '\t\tpotency.addModifiers(...this.jobSpecificAutoPotencyModifiers());\n        controller.nativeAutoSnapshot?.(potency);','bridge-owned-auto-target-snapshot');
  edit('\t\tthis.jobSpecificOnAutoAttack();',
   '\t\tif(!controller.nativeAutoApplicationOwned?.())this.jobSpecificOnAutoAttack();','bridge-owned-auto-waits-for-native-confirmation');
  edit('\t\t\tovertimePotency.addModifiers(...mods);',
   '\t\t\t(overtimePotency as any).nativePeriodic={basePotency:props.tickPotency,speedStat:props.speedStat};\n\t\t\tovertimePotency.addModifiers(...mods);','bridge-periodic-unscaled-potency-and-speed');
  edit(') {\n\t\tconst game = this;\n\t\tif (Debug.disableManaTicks === false)',
   ') {\n        effectGroups=[...effectGroups,...(controller.nativeHealingPayloadGroups?.(this)??[])];\n\t\tconst game = this;\n\t\tif (Debug.disableManaTicks === false)','bridge-added-healing-uses-original-recurring-groups');
  edit('handleHoTTick(hotResource: ResourceKey) {\n\t\tthis.handleOverTimeTick(hotResource, "healing");\n\t}',
   'handleHoTTick(hotResource: ResourceKey) {\n        if(controller.nativeHealingPayloadTick?.(this,hotResource,()=>this.handleOverTimeTick(hotResource,"healing")))return;\n\t\tthis.handleOverTimeTick(hotResource, "healing");\n\t}','bridge-added-hots-use-original-per-recipient-tick');
  edit('const reqsMet = skill.validateAttempt(this);','const reqsMet = skill.validateAttempt(this) && (controller.nativeHealingPayloadReady?.(this,skill)??true);','bridge-versioned-healing-resource-admission');
  const confirmAnchor='skill.onConfirm(this, node);';
  if(text.split(confirmAnchor).length-1!==3)throw Error('bridge-healing-confirm: pinned callback count changed');
  text=text.split(confirmAnchor).join('controller.nativeConfirm ? controller.nativeConfirm(this, skill, node, () => skill.onConfirm(this, node)) : skill.onConfirm(this, node);');
  applied.push('bridge-healing-confirm');
  const applicationAnchor='skill.onApplication(this, node);';
  if(text.split(applicationAnchor).length-1!==4)throw Error('bridge-application-grants: pinned callback count changed');
  text=text.split(applicationAnchor).join('controller.nativeApplication ? controller.nativeApplication(this, node, () => skill.onApplication(this, node)) : skill.onApplication(this, node);');
  applied.push('bridge-application-grants');
  edit('private onAutoAttack() {','private onAutoAttack() {\n        if(controller.nativeAutoAvailable?.()===false)return;','bridge-auto-owned-target-eligibility');
  edit('(WEAPON_DELAYS[this.job] * (100 - this.jobSpecificAutoReduction()))','(((this as any).nativeWeaponDelay ?? WEAPON_DELAYS[this.job]) * (100 - this.jobSpecificAutoReduction()))','bridge-actual-weapon-delay');
  edit('const onSpellConfirm = () => {','const onSpellConfirm = () => {\n            if((node as any).nativeCancelled)return;\n            (node as any).nativeConfirmed=true;','bridge-native-cast-cancellation');
  edit('if (skill.aoeHeal) {\n\t\t\tnode.setHealTargetCount(this.resources.get("PARTY_SIZE").availableAmount());\n\t\t}\n\t\t// Process the remainder',
   'if (skill.aoeHeal) {\n            node.setHealTargetCount((node as any).nativeHealTargetCount ?? this.resources.get("PARTY_SIZE").availableAmount());\n        }\n\t\t// Process the remainder','bridge-preserves-explicit-friendly-roster');
 }
 if(file.endsWith('/Controller/Record.ts')){
  edit('removeUnresolvedOvertimePotencies(kind: PotencyKind, targetNumber?: number) {',
   'removeUnresolvedOvertimePotencies(kind: PotencyKind, targetNumber?: number, effect?: ResourceKey) {','bridge-periodic-cleanup-effect-parameter');
  edit('potencyMap.forEach((pArr) => {',
   'potencyMap.forEach((pArr, key) => {\n\t\t\tif (effect !== undefined && key !== effect) return;','bridge-periodic-preserve-sibling-effects');
  edit('addPotency(p: Potency) {','addPotency(p: Potency) {\n        (p as any).nativeOrigin=(this as any).nativeSequence;\n        controller.nativePotency?.(p);','bridge-tags-damage-origin');
  edit('addHealingPotency(p: Potency) {','addHealingPotency(p: Potency) {\n        (p as any).nativeOrigin=(this as any).nativeSequence;\n        controller.nativePotency?.(p);','bridge-tags-healing-origin');
  edit('addOverTimePotency(p: Potency, r: ResourceKey, kind: PotencyKind) {','addOverTimePotency(p: Potency, r: ResourceKey, kind: PotencyKind) {\n        (p as any).nativeOrigin=(this as any).nativeSequence;\n        (p as any).nativeOverTime=r;\n        controller.nativePotency?.(p);','bridge-tags-periodic-origin');
 }
 if(file.endsWith('/Game/Potency.ts')){
  // The owned healing bridge also reads Mantra on a clean checkout of the pin.
  // Preserve the existing modifier identity before Scathe on both source layouts.
  const mantraEnum='\tMANTRA,\n';
  const mantraModifier='\tMantra: {\n\t\tkind: "multiplier",\n\t\tsource: PotencyModifierType.MANTRA,\n\t\tpotencyFactor: 1.1,\n\t} as PotencyMultiplier,\n';
  const withMantra=text.includes(mantraEnum);
  edit((withMantra?mantraEnum:'')+'\tSCATHE,\n',mantraEnum+'\tSCATHE,\n','bridge-mantra-modifier-identity');
  edit((withMantra?mantraModifier:'')+'\tScathe: {\n',mantraModifier+'\tScathe: {\n','bridge-mantra-received-healing');
  edit('\tfalloff?: number;\n\tsnapshotTime?: number;\n\tapplicationTime?: number;',
   '\tfalloff?: number;\n    #nativeSnapshotTime?: number;\n    get snapshotTime() { return this.#nativeSnapshotTime; }\n    set snapshotTime(value: number | undefined) {\n        this.#nativeSnapshotTime=value;\n        if(value!==undefined)controller.nativeAttributeSnapshot?.(this);\n    }\n\tapplicationTime?: number;','bridge-versioned-attribute-snapshot-clock');
  edit('\tgetAmount(props: {',`    getNativeNumericTargets(includePartyBuffs: boolean) {
        return controller.nativeNumericTargets?.(this,this.#modifiers,this.#targetSpecificModifiers,includePartyBuffs) ?? null;
    }
\tgetAmount(props: {`,'bridge-versioned-explicit-numeric-inputs');
  edit('\tSCATHE,\n}', '\tSCATHE,\n\tTHRILL_OF_BATTLE,\n}', 'bridge-versioned-thrill-received-healing-identity');
  edit('\tgetAmount(props: {',`    getNativeBarrierTargetAmounts(critical: boolean[]): {target:number,potency:number,critical:boolean}[] {
        const props={tincturePotencyMultiplier:1,includePartyBuffs:false,includeSplash:false};
        const modifiers=this.#modifiers.filter(m=>m.source!==PotencyModifierType.AUTO_CRIT && m.source!==PotencyModifierType.AUTO_CDH && m.kind!=="critDirect");
        const targets=this.targetList.length>0?this.targetList:Array.from({length:this.targetCount},(_,index)=>index+1);
        if(critical.length!==targets.length)throw Error("Critical healing results do not match the frozen target count");
        return targets.map((target,index)=>({target,critical:critical[index],potency:
            this.#getAmountWithModifiers(props,true,1,[...modifiers,...(this.#targetSpecificModifiers?.get(target)??[]).filter(m=>m.kind!=="critDirect")])*
            (critical[index]?XIVMath.nativeCriticalStrength(this.config.level,this.config.criticalHit):1)}));
    }
\tgetAmount(props: {`,'bridge-known-healing-critical-amounts');
  edit('\tgetAmount(props: {',`    getNativeTargetAmounts(includePartyBuffs: boolean = true): {target: number, potency: number}[] {
        const props={tincturePotencyMultiplier:1,includePartyBuffs,includeSplash:false};
        if(this.targetList.length===0)
            return Array.from({length:this.targetCount},(_,index)=>({target:index+1,
                potency:this.#getAmountWithModifiers(props,true,1,[...this.#modifiers,...(this.#targetSpecificModifiers?.get(index+1)??[])])}));
        return this.targetList.map((target,index)=>({target,
            potency:this.#getAmountWithModifiers(props,index===0,1,[...this.#modifiers,
                ...(this.#targetSpecificModifiers?.get(target)??[])],target)*(index===0?1:1-(this.falloff??1))}));
    }

\tgetAmount(props: {`,'bridge-per-target-normalized-source-potency');
  edit('\t\tmodifiers: PotencyModifier[],\n\t): number {','\t\tmodifiers: PotencyModifier[],\n        nativeTarget?: number,\n\t): number {','bridge-party-effect-target-scope');
  edit('controller.game.getPartyBuffs(this.snapshotTime).forEach((buff) => {','(controller.nativePartyBuffs ? controller.nativePartyBuffs(this.snapshotTime,modifiers,nativeTarget) : controller.game.getPartyBuffs(this.snapshotTime)).forEach((buff: any) => {','bridge-party-effect-source-identity-deduplication');
  edit('if (props.includePartyBuffs && this.snapshotTime) {','if (props.includePartyBuffs && this.snapshotTime !== undefined) {','bridge-party-effect-time-zero-snapshot');
 }
 if(file.endsWith('/Game/XIVMath.ts')){
  edit('\tstatic criticalHitRate(', '\tstatic nativeCriticalStrength(level: LevelSync, crit: number) { return this.#criticalHitStrength(level,crit); }\n\tstatic criticalHitRate(', 'bridge-reuses-source-critical-strength');
 }
 if(file.endsWith('/Game/Jobs/index.ts')){
  edit('import { BLUState } from "./BLU";','', 'scope-excludes-blue-mage-import');
  edit('\t\tcase "BLU":\n\t\t\treturn new BLUState(config);','', 'scope-excludes-blue-mage-construction');
 }
 if(file.endsWith('/Data/Jobs/BRD.ts')){
  edit('WIDE_VOLLEY: { id: 111,','WIDE_VOLLEY: { id: 36974,','BRD-wide-volley-uses-current-action-id');
 }
 if(file.endsWith('/Game/Data/Jobs/MCH.ts')){
  const punch='\tARM_PUNCH: { id: 16504,';
  edit(punch,'\tROLLER_DASH: { id: 17206, name: "Roller Dash", label: { zh: "滚轮冲" } },\n'+punch,'MCH-CN-roller-dash');
  const statuses='export const MCH_STATUSES = ensureRecord<ResourceData>()({';
  edit(statuses,statuses+'\n\tDISMANTLE: { id: 860, name: "Dismantle", label: { zh: "武装解除" }, specialDebuff: true },','MCH-CN-dismantle-status');
 }
 if(file.endsWith('/Game/Jobs/MCH.ts')){
  // The pinned ability already owns the 120s recast and 0.62s application event.
  const tactician='makeMCHResource("TACTICIAN", 1, { timeout: 15 });';
  edit(tactician,tactician+'\nmakeMCHResource("DISMANTLE", 1, { timeout: 10 });','MCH-dismantle-duration');
  const dismantle='makeAbility_MCH("DISMANTLE", 62, "cd_DISMANTLE", {';
  edit(dismantle,dismantle+`
	onApplication: (state, node) => {
		if (state.nativePartyOwned && [80, 90, 100].includes(state.config.level) && node.targetList.length === 1)
			state.gainDebuff("DISMANTLE", [node.targetList[0]]);
	},`,'MCH-owned-dismantle-target');
  const emptyWildfire='if (!this.hasResourceAvailable("WILDFIRE_HITS")) {';
  edit(emptyWildfire,emptyWildfire+`
			if (this.nativePartyOwned) {
				this.tryConsumeResource("WILDFIRE_SELF");
				this.tryConsumeResource("WILDFIRE");
			}`,'MCH-owned-empty-wildfire-expiry');
  const start='\t\t\t// note that queen is summoned, and grant the requisite number of punches and finishers';
  edit(start,`			if (state.nativeQueen) return state.nativeQueen.deploy(node);
`+start,'MCH-owned-queen-deployment');
  edit('validateAttempt: (state) => state.hasResourceAvailable("QUEEN_PUNCHES"),',
       'validateAttempt: (state) => state.nativeQueen ? state.nativeQueen.canOverdrive() : state.hasResourceAvailable("QUEEN_PUNCHES"),','MCH-owned-overdrive-window');
  edit('state.tryConsumeResource("QUEEN_PUNCHES", true);',
       'if (state.nativeQueen) return state.nativeQueen.overdrive();\n\t\t\tstate.tryConsumeResource("QUEEN_PUNCHES", true);','MCH-owned-overdrive');
 }
 if(file.endsWith('/Game/Jobs/DRK.ts')){
  // Only a currently active Grit can be released. Keep standalone source validation unchanged.
  edit('validateAttempt: (state) => !state.hasResourceAvailable("GRIT"),\n\tonConfirm: (state) => state.tryConsumeResource("GRIT")',
       'validateAttempt: (state) => state.ownedTankStance ? state.hasResourceAvailable("GRIT") : !state.hasResourceAvailable("GRIT"),\n\tonConfirm: (state) => state.tryConsumeResource("GRIT")',
       'owned-tanks-release-active-grit');
 }
 if(file.endsWith('/Data/Jobs/DRK.ts')){
  edit('FLOOD_OF_SHADOW_PET: { name:','FLOOD_OF_SHADOW_PET: { id:17907, name:','DRK-flood-pet-uses-installed-native-action-id');
  edit('CARVE_AND_SPIT_PET: { name:','CARVE_AND_SPIT_PET: { id:17915, name:','DRK-carve-pet-uses-installed-native-action-id');
 }
 if(file.endsWith('/Data/Shared/LimitBreak.ts')){
  edit('TERAFLARE: { id: 3009,','TERAFLARE: { id: 4246,','SMN-teraflare-uses-job-limit-break-id');
 }
 if(file.endsWith('/AST.ts')){
  // Reserve source potency slots for a full channel plus the final regen window.
  // The active resource timer still controls whether a tick can fire.
  const wheelEnd='\t\t\teffectName: "WHEEL_OF_FORTUNE",\n\t\t\tspeedStat: "sps",\n\t\t\ttickPotency: 100,\n\t\t});';
  edit(wheelEnd,wheelEnd.replace('});','}, (state as any).nativePartyOwned && [90, 100].includes(state.config.level) ? 33 : undefined);'),
       'AST-owned-collective-reserves-channel-ticks');
  edit('onApplication: (state) => state.gainStatus("WHEEL_OF_FORTUNE"),',
   `onApplication: (state, node) => {
        if ((state as any).nativePartyOwned && [90, 100].includes(state.config.level)) state.applyHoT("WHEEL_OF_FORTUNE", node);
        else state.gainStatus("WHEEL_OF_FORTUNE");
   },`,'AST-owned-collective-unconscious-starts-party-hot');
  edit('state.gainStatus("COLLECTIVE_UNCONSCIOUS_MIT");',
   `state.gainStatus("COLLECTIVE_UNCONSCIOUS_MIT");
        if ((state as any).nativePartyOwned && [90, 100].includes(state.config.level)) node.setHealTargetCount(state.resources.get("PARTY_SIZE").availableAmount());`,'AST-owned-collective-unconscious-party-size');
 }
 if(file.endsWith('/WHM.ts')){
  edit('import { Modifiers, PotencyModifier }','import { Potency, Modifiers, PotencyModifier }','WHM-bell-expiry-potency-import');
  edit('import { BuffType }','import { Aspect, BuffType }','WHM-bell-expiry-aspect-import');
  edit('makeWHMSpell("REGEN", 35, {\n\tapplicationDelay: 1.02,\n\thealingPotency: [\n\t\t["NEVER", 200],\n\t\t["ENHANCED_HEALING_MAGIC", 250],\n\t],',
   'makeWHMSpell("REGEN", 35, {\n\tapplicationDelay: 1.02,','WHM-regen-has-no-initial-heal');
  edit('onApplication: (state) => state.gainStatus("ASYLUM"),',
   'onApplication: (state, node) => { state.applyHoT("ASYLUM", node); state.gainStatus("ASYLUM"); },','WHM-asylum-starts-hot');
  edit('\t// TODO apply healing potency when bell is early popped',`\tonApplication: (state, node) => {
        const bell=state.resources.get("LITURGY_OF_THE_BELL");
        bell.removeTimer();
        state.resources.addResourceEvent({rscType:"LITURGY_OF_THE_BELL",name:"bell expires",delay:20,fnOnRsc:(resource)=>{
            const stacks=resource.availableAmount();
            if(stacks>0){
                const potency=new Potency({config:state.config,sourceTime:state.getDisplayTime(),sourceSkill:"LITURGY_POP",
                    aspect:Aspect.Other,basePotency:212*stacks,snapshotTime:state.getDisplayTime(),description:"bell expiry",
                    healTargetCount:controller.nativeGroundTargetCount?.(state,"LITURGY_OF_THE_BELL",node)??node.healTargetCount,falloff:0});
                const modifiers=[Modifiers.WhmPet];
                state.addHealingActionPotencyModifiers(modifiers);
                potency.addModifiers(...modifiers);
                if(!controller.nativeGroundHealing||controller.nativeGroundHealing(potency,"LITURGY_OF_THE_BELL",node)) controller.resolveHealingPotency(potency);
                resource.consume(stacks);
            }
        }});
    },`,'WHM-bell-unused-stacks-heal-on-expiry');
  // The two existing Bell helper actions keep the source's pet potency normalization.
  edit('import { localize } from "../../Components/Localization";',
   'import { localize } from "../../Components/Localization";\nimport { controller } from "../../Controller/Controller";','WHM-bell-expiry-controller-import');
  edit('onConfirm: (state) => state.tryConsumeResource("DIVINE_GRACE"),\n\tonApplication: (state) => {',
   `onConfirm: (state, node) => {
        state.tryConsumeResource("DIVINE_GRACE");
        state.addHoTPotencies({node,skillName:"DIVINE_CARESS",effectName:"DIVINE_AURA",speedStat:"sps",tickPotency:200});
    },
    onApplication: (state, node) => {`,'WHM-divine-aura-snapshots-hot');
  edit('fnOnRsc: () => state.gainStatus("DIVINE_AURA"),',
   'fnOnRsc: () => { state.applyHoT("DIVINE_AURA", node); state.gainStatus("DIVINE_AURA"); },','WHM-divine-aura-starts-hot');
 }
 if(file.endsWith('/SMN.ts')){
  // The source supplies the action identity but no SMN spell. Same cast and hit timeline as SCH 190,
  // without the Scholar healing trait. The session boundary keeps this out of standalone play.
  // Official SMN guide, Rekindle. Only owned sessions use the native recipient and HoT bridge.
  edit('makeAbility_SMN("REKINDLE", 80, "cd_ASTRAL_FLOW", {',`makeAbility_SMN("REKINDLE", 80, "cd_ASTRAL_FLOW", {
    healingPotency: (state) => state.nativePartyOwned && [90, 100].includes(state.config.level) ? 400 : 0,`, 'SMN-owned-rekindle-healing');
  edit('// PHYSICK\n',`makeSpell_SMN("PHYSICK", 4, {
    baseCastTime: 1.5,
    manaCost: 400,
    applicationDelay: 1.03,
    healingPotency: 400,
});
`, 'SMN-owned-physick-16230');
  edit('makeSpell_SMN("RUBY_RITE", 72, {\n\tautoDowngrade: {\n\t\ttrait: "RUIN_MASTERY_III",\n\t\totherSkill: "RUBY_RITE",', 'makeSpell_SMN("RUBY_RITE", 72, {\n\tautoDowngrade: {\n\t\ttrait: "RUIN_MASTERY_III",\n\t\totherSkill: "RUBY_RUIN_III",', 'SMN-ruby-rite-downgrade-base-not-self');
 }
 if(file.endsWith('/MNK.ts')){
  // The pinned definitions have the two area forms reversed. Resolve both gates and
  // transitions from the same form, including the beast chakra under Perfect Balance.
  edit('const formCondition = params.form', `const formFor = (state: Readonly<MNKState>) => {
        if ((state as any).nativePartyOwned && [90, 100].includes(state.config.level)) {
            if (name === "FOUR_POINT_FURY") return { requiredForm: "raptor", nextForm: "coeurl" } as const;
            if (name === "ROCKBREAKER") return { requiredForm: "coeurl", nextForm: "opo" } as const;
        }
        return params.form!;
    };
    const formCondition = params.form`, 'MNK-owned-area-form-order');
  edit('state.canDoForm(params.form!.requiredForm)', 'state.canDoForm(formFor(state).requiredForm!)', 'MNK-owned-area-form-admission');
  edit('const nextForm = params.form!.nextForm;', 'const nextForm = formFor(state).nextForm;', 'MNK-owned-area-form-transition');
  edit('onConfirm: (state) => state.gainStatus("FIRES_RUMINATION"),', 'onConfirm: (state) => { state.gainStatus("FIRES_RUMINATION"); if((state as any).nativeMnk100)state.resources.get("FIRES_RUMINATION").overrideTimer(state,20); },', 'MNK-owned100-fire-rumination-CN-twenty-seconds');
  edit('\t\t// Override the maximum chakra cap, and set a timer to reset it back to 5 after buff expiry.', '\t\tif(controller.nativeBrotherhoodApplication?.(state))return;\n\t\t// Override the maximum chakra cap, and set a timer to reset it back to 5 after buff expiry.', 'MNK-owned-brotherhood-lifetime-capacity');
  if(!text.includes('import { controller }'))text='import { controller } from "../../Controller/Controller";\n'+text;
  for(const [resource,sourceDuration] of [['RIDDLE_OF_FIRE',20.72],['RIDDLE_OF_WIND',15.78]]){
   edit(`rscType: "${resource}",\n\tapplicationDelay: 0,`, `rscType: "${resource}",\n    duration: (state) => (state as any).nativeMnkStatusWindows?.Rules.find((r:any)=>r.Resource==="${resource}").Duration ?? ${sourceDuration},\n\tapplicationDelay: 0,`, `MNK-owned-${resource}-CN-status-duration`);
  }
  edit('autoDowngrade: { otherSkill: "ENLIGHTENED_MEDITATION", trait: "HOWLING_FIST_MASTERY" },', 'autoDowngrade: { otherSkill: "INSPIRITED_MEDITATION", trait: "HOWLING_FIST_MASTERY" },', 'MNK-meditation-downgrade-base-not-self');
  edit('\thealingPotency: 100,\n\treplaceIf:', '\thealingPotency: (state) => (state as any).nativeMnkEarth ? 0 : 100,\n\treplaceIf:', 'MNK-native90-no-unconditional-riddle-heal');
  edit('\thealingPotency: 300,\n\thighlightIf: (state) => state.hasResourceAvailable("EARTHS_RUMINATION"),', '\thealingPotency: (state) => (state as any).nativeMnkEarth && state.hasResourceAvailable("EARTHS_RESOLVE") ? (state as any).nativeMnkEarthRule.EnhancedReplyPotency : ((state as any).nativeMnkEarth ? (state as any).nativeMnkEarthRule.ReplyPotency : 300),\n\thighlightIf: (state) => state.hasResourceAvailable("EARTHS_RUMINATION"),', 'MNK-native90-reply-resolve-potency');
  edit('\tmaybeGainChakra(autoCrit: boolean) {','\tnativePartyChakra() {\n        if (this.triggersEffect(0.2, true)) this.gainChakra();\n    }\n\tmaybeGainChakra(autoCrit: boolean) {','bridge-original-MNK-party-roll');
  edit('for (let i = 0; i < this.resources.get("PARTY_SIZE").availableAmount() - 1; i++) {\n\t\t\t\tif (this.triggersEffect(0.2, true)) {\n\t\t\t\t\tthis.gainChakra();\n\t\t\t\t}\n\t\t\t}',
   'if (!(this as any).nativePartyOwned) for (let i = 0; i < this.resources.get("PARTY_SIZE").availableAmount() - 1; i++) { this.nativePartyChakra(); }','bridge-MNK-no-imaginary-party-actions');
 }
 if(file.endsWith('/DNC.ts')){
  edit('import { ActionNode } from "../../Controller/Record";','import { ActionNode } from "../../Controller/Record";\nimport { controller } from "../../Controller/Controller";','DNC-dynamic-aura-source-refresh');
  edit('onConfirm: (state) => {\n\t\tstate.gainProc("IMPROVISATION");','onConfirm: (state,node) => {\n\t\tstate.gainProc("IMPROVISATION");','DNC-original-aura-node-identity');
  const regen='state.gainProc("IMPROVISATION_REGEN");';
  if(text.split(regen).length-1!==2)throw Error('DNC original regen refresh sites changed');
  text=text.split(regen).join('if(controller.nativeAuraRefresh)controller.nativeAuraRefresh(state,node,"IMPROVISATION_REGEN",()=>state.gainProc("IMPROVISATION_REGEN"));else state.gainProc("IMPROVISATION_REGEN");');
  applied.push('DNC-owned-original-aura-refresh-sites');
  const roll='this.maybeGainResource("ESPRIT_GAUGE", 10, 0.2);';
  if(text.split(roll).length-1!==2)throw Error('bridge-original-DNC-party-roll: expected two original member roll sites');
  text=text.split(roll).join('this.nativePartyEsprit();');
  edit('\tsimulatePartyEspritGain() {','\tnativePartyEsprit() { this.maybeGainResource("ESPRIT_GAUGE", 10, 0.2); }\n\tsimulatePartyEspritGain() {\n        if ((this as any).nativePartyOwned) return;','bridge-DNC-no-imaginary-party-actions');
 }
 if(file.endsWith('/RPR.ts')){
  edit('import { ActionNode } from "../../Controller/Record";','import { ActionNode } from "../../Controller/Record";\nimport { controller } from "../../Controller/Controller";','RPR-shield-healing-source-scheduler');
  edit('this.registerRecurringEvents();','this.registerRecurringEvents(controller.nativeShieldHealingGroups?.(39) ?? []);','RPR-register-versioned-shield-healing');
  const grant='\t\t\tconst immortalSac = this.resources.get("IMMORTAL_SACRIFICE");\n\t\t\tif (immortalSac.availableAmount() === 0) {\n\t\t\t\tthis.setTimedResource("IMMORTAL_SACRIFICE", 1);\n\t\t\t} else {\n\t\t\t\tthis.resources.get("IMMORTAL_SACRIFICE").gain(1);\n\t\t\t}';
  edit(grant,'            this.nativePartySacrifice();','bridge-RPR-reuses-original-sacrifice-grant');
  edit('\tprocessCircleOfSacrifice(skill: RPRActionKey) {','\tnativePartySacrifice() {\n'+grant+'\n    }\n\tprocessCircleOfSacrifice(skill: RPRActionKey) {\n        if ((this as any).nativePartyOwned) return;','bridge-RPR-confirmed-party-sacrifice');
  edit('makeRPRAbility("UNVEILED_GIBBET", 70, "cd_BLOOD_STALK", {\n\tisPhysical: true,\n\tpotency: 440,\n\tstartOnHotbar: false,\n\tapplicationDelay: 0.54,\n\tcooldown: 1,\n\tvalidateAttempt: soulSpendPredicate(50),',
   'makeRPRAbility("UNVEILED_GIBBET", 70, "cd_BLOOD_STALK", {\n\tisPhysical: true,\n\tpotency: 440,\n\tstartOnHotbar: false,\n\tapplicationDelay: 0.54,\n\tcooldown: 1,\n\tvalidateAttempt: combinePredicatesAnd(soulSpendPredicate(50), (state) => state.hasResourceAvailable("ENHANCED_GIBBET")),',
   'RPR-unveiled-gibbet-requires-enhanced-gibbet');
  edit('makeRPRAbility("UNVEILED_GALLOWS", 70, "cd_BLOOD_STALK", {\n\tisPhysical: true,\n\tpotency: 440,\n\tstartOnHotbar: false,\n\tapplicationDelay: 0.54,\n\tcooldown: 1,\n\tvalidateAttempt: soulSpendPredicate(50),',
   'makeRPRAbility("UNVEILED_GALLOWS", 70, "cd_BLOOD_STALK", {\n\tisPhysical: true,\n\tpotency: 440,\n\tstartOnHotbar: false,\n\tapplicationDelay: 0.54,\n\tcooldown: 1,\n\tvalidateAttempt: combinePredicatesAnd(soulSpendPredicate(50), (state) => state.hasResourceAvailable("ENHANCED_GALLOWS")),',
   'RPR-unveiled-gallows-requires-enhanced-gallows');
 }
 if(file.endsWith('/BLM.ts')){
  edit('if (aspect === Aspect.Ice) {\n\t\t\t\tstate.gainUmbralMana(params.applicationDelay);\n\t\t\t}',
   'if (aspect === Aspect.Ice || (name === "PARADOX" && state.getIceStacks() > 0)) {\n\t\t\t\tstate.gainUmbralMana(params.applicationDelay);\n\t\t\t}',
   'BLM-umbral-ice-paradox-restores-mana');
 }
 if(file.endsWith('/SAM.ts')){
  edit('return makeWeaponskill("SAM", name, unlockLevel, {\n\t\t...params,',
   `return makeWeaponskill("SAM", name, unlockLevel, {
\t\t...params,
\t\tonConfirm: (state, node) => {
\t\t\tif (name !== "OGI_NAMIKIRI" && name !== "KAESHI_NAMIKIRI") {
\t\t\t\tstate.tryConsumeResource("KAESHI_OGI_READY");
\t\t\t}
\t\t\tparams.onConfirm?.(state, node);
\t\t},`,
   'SAM-non-namikiri-weaponskill-clears-kaeshi-ogi');
 }
 if(file.endsWith('/SCH.ts')){
  edit('if (this.hasResourceAvailable("SACRED_SOIL_ZONE")) {\n\t\t\t\t\tthis.gainStatus("SACRED_SOIL_MIT");',
   'if (this.hasResourceAvailable("SACRED_SOIL_ZONE")) {\n                    if(controller.nativeFieldRefresh)controller.nativeFieldRefresh(this,"SACRED_SOIL_ZONE",()=>this.gainStatus("SACRED_SOIL_MIT"));else this.gainStatus("SACRED_SOIL_MIT");','SCH-ground-field-original-refresh');

  edit('node.getHotPotencies("WHISPERING_DAWN").forEach((potency) => {','node.getHotPotencies(controller.session?.ownedPetCommands ? effectName : "WHISPERING_DAWN").forEach((potency) => {','SCH-owned-angels-whisper-keeps-original-pet-normalization');
  edit('const effect = snapshot(this);','const effect = controller.nativePetSnapshot ? controller.nativePetSnapshot(this,node,petSkill,()=>snapshot(this)) : snapshot(this);','bridge-source-pet-command-snapshot');
  edit('state.warnLastPetGhost();\n\t\tstate.resources.get("AETHERFLOW").gain(3);',
   'state.warnLastPetGhost();\n        state.tryConsumeResource("FEY_UNION");\n        state.resources.get("AETHERFLOW").gain(3);','SCH-dissipation-stops-fey-union');
  edit('this.hasResourceAvailable("FEY_UNION") &&\n\t\t\t\t\tthis.resources.get("FAERIE_GAUGE").available(10)',
   'this.hasResourceAvailable("FEY_UNION") &&\n                    this.getDisplayTime()>=(this.nextEstimatedPetApplication??Infinity) &&\n                    this.resources.get("FAERIE_GAUGE").available(10)','SCH-fey-union-waits-for-pet-application');
  edit('const petSnapshot = (state: SCHState) => (state: SCHState) => state.gainStatus("FEY_UNION");',
   'const petSnapshot = (state: SCHState) => (state: SCHState) => { if(state.hasResourceAvailable("FEY_UNION")) state.gainStatus("FEY_UNION"); };','SCH-fey-union-cancel-does-not-restart-from-queued-pet-command');
  edit('\t\t\t\t\t// TODO controller.reportHoTTick',`                    const potency=this.makePetPotency(1,"AETHERPACT",this.getDisplayTime(),controller.additionalRules.feyUnion.potency);
                    controller.nativePetChannelPotency?.(this,potency);
                    const modifiers:PotencyModifier[]=[];
                    this.addHealingActionPotencyModifiers(modifiers);
                    potency.addModifiers(...modifiers);
                    controller.resolveOverTimePotency(potency,"healing");`,'SCH-fey-union-gauge-tick-also-heals');
  edit('otherSkill: "CONCITATION",\n\t\ttrait: "SUCCOR_MASTERY",\n\t},\n\treplaceIf:',
   'otherSkill: "SUCCOR",\n\t\ttrait: "SUCCOR_MASTERY",\n\t},\n\treplaceIf:','SCH-concitation-downgrades-to-succor');
  edit('baseCastTime: 1.5,\n\tmanaCost: 300,','baseCastTime: 1.5,\n\tmanaCost: 400,','SCH-physick-cost-400');
  edit('makeSCHSpell("BIOLYSIS", 72, {\n\tautoDowngrade: {\n\t\totherSkill: "BIO_II",\n\t\ttrait: "CORRUPTION_MASTERY_II",\n\t},\n\tapplicationDelay: 0.67,\n\tbaseCastTime: 0,\n\tmanaCost: 300,',
   'makeSCHSpell("BIOLYSIS", 72, {\n\tautoDowngrade: {\n\t\totherSkill: "BIO_II",\n\t\ttrait: "CORRUPTION_MASTERY_II",\n\t},\n\tapplicationDelay: 0.67,\n\tbaseCastTime: 0,\n\tmanaCost: 400,','SCH-biolysis-cost-400');
  edit('state.hasResourceAvailable("RECITATION") &&\n\t\t\tname !== "ACCESSION" &&\n\t\t\tname !== "MANIFESTATION"',
   'state.hasResourceAvailable("RECITATION") &&\n            ["ADLOQUIUM", "SUCCOR", "CONCITATION"].includes(name)','SCH-recitation-only-authorized-spells-crit');
  edit('const succorConfirm: EffectFn<SCHState> = (state) => {',
   'const succorConfirm: EffectFn<SCHState> = (state) => {\n    state.tryConsumeResource("RECITATION");','SCH-group-shield-consumes-recitation');
 }
 if(file.endsWith('/SGE.ts')){
  // Keep the source potency, tincture, cooldown and application clock. The owned
  // transport supplies the exact party layers and confirms each withdrawal.
  const pepsisStart='\t\tif (state.hasResourceAvailable("EUKRASIAN_DIAGNOSIS")) {\n\t\t\tstate.addPepsisPotency("EUKRASIAN_DIAGNOSIS", node);';
  edit(pepsisStart,`        if ((node as any).nativePepsis) {
            state.addPepsisPotency("EUKRASIAN_DIAGNOSIS", node);
            state.addPepsisPotency("EUKRASIAN_PROGNOSIS", node);
            return;
        }
${pepsisStart}`,'SGE-owned-pepsis-confirmed-layers');
  const pepsisTincture='pepsisPotency.addModifiers(Modifiers.Tincture);\n\t\t}';
  edit(pepsisTincture,pepsisTincture+`
        if ((node as any).nativePepsis) {
            controller.capturePepsis(node, consumedShield, pepsisPotency);
            return;
        }`,'SGE-owned-pepsis-direct-recipient-potency');
  // tryConsumeResource removes the timer on the final charge. This timer is
  // the recurring generation event, not an expiration of the last charge.
  edit('this.tryConsumeResource("ADDERSGALL");',
   `if ((this as any).nativeAddersgallClock) {
            const gauge = this.resources.get("ADDERSGALL");
            if (gauge.available(1)) gauge.consume(1);
        } else this.tryConsumeResource("ADDERSGALL");`, 'SGE-owned-preserve-recurring-addersgall');
  edit('\t\tif (!this.hasTraitUnlocked("ENHANCED_PHYSIS_II")) {\n\t\t\tconst autoPhysisInfo = getAllResources(this.job).get("AUTOPHYSIS") as ResourceInfo;\n\t\t\tautoPhysisInfo.maxTimeout = 10;\n\t\t\tgetAllResources(this.job).set("AUTOPHYSIS", autoPhysisInfo);\n\t\t}\n',
   '','SGE-physis-does-not-mutate-shared-definitions');
  edit('state.gainStatus("AUTOPHYSIS");',
   'state.gainStatus("AUTOPHYSIS");\n        if(!state.hasTraitUnlocked("ENHANCED_PHYSIS_II")) state.resources.get("AUTOPHYSIS").overrideTimer(state,10);','SGE-physis-duration-is-session-local');
 }
 if(file.endsWith('/PCT.ts')){
  edit('}, params.onConfirm);', `}, (state, node) => {
        if ((node as any).nativeDsrColor || ((node as any).nativePainterCast && !(node as any).nativePainterSettled)) {
            // Keep the original color callback until the selected enemy or cast completion settles this spell.
            (node as any).nativeColorEffect = () => params.onConfirm?.(state, node);
        } else params.onConfirm?.(state, node);
    });`, 'PCT-selected-DSR-color-hit');
  edit('baseRecastTime?: number;','baseRecastTime?: number;\n        healingPotency?: number;\n        aoeHeal?: boolean;','PCT-healing-spell-parameters');
  edit('makeSpell_PCT("STAR_PRISM", 100, {',
   'makeSpell_PCT("STAR_PRISM", 100, {\n    healingPotency:400,\n    aoeHeal:true,','PCT-star-prism-restores-party-hp');
 }
 return text;
}
module.exports={transform,applied};
