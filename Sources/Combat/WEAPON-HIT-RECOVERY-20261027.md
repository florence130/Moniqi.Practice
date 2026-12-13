# Confirmed weaponskill potency recovery

The additive owned profile connects WAR Raw Intuition3551, Bloodwhetting25751 and Nascent Flash16464 to original source400 Potency. The pinned source remains untouched. Its shared cooldown, original0.45s application, level replacement,6/8s resource timers, resource consumption and standalone behavior remain authoritative. There is no NPC strategy change. The existing required-defense2678 selector is retained; the new ExplicitHitRecovery flag excludes new effects from the old HP recovery selector when root integrates its guard. Nascent is ExplicitFriendlyLink.

## Evidence and version boundaries

Installed CN2026.10.06 exports are cn-weapon-recovery-actions-20261027.json and cn-weapon-recovery-statuses-20261027.json. They establish provider identities735/2678/1857, selected1858,400 potency and current durations. The current [official WAR guide](https://na.finalfantasyxiv.com/jobguide/warrior/) describes recovery from each successful weaponskill target and the selected partner. This does not establish every rounding/overheal/crit detail.

The [WAR authors basic guide7.4](https://www.thebalanceffxiv.com/jobs/tanks/warrior/basic-guide/) distinguishes the intrinsic guaranteed-crit weaponskills Chaotic Cyclone, Inner Chaos, Primal Rend and Primal Ruination from Inner Release Fell Cleave. This profile encodes that author-backed reference distinction instead of inferring healing criticals from the original damage AutoCDH modifier. Other heals use the original seeded source RNG. The 90 physical-job healing normalization remains explicitly uncalibrated. Pairing copies the same self nominal before overheal as an explicit reference contract; it does not claim retail overheal/rounding or all received-healing modifier calibration.

## Shared execution

Each source damage application captures an independent healing Potency and original target numbers. Only each allowed, natively confirmed target receipt can authorize its400 recovery. Damage percentage is never used. Mixed allowed/denied AoE is per target, not one overall success flag. Positive overkill is still a hit, full owner HP retains nominal healing, and the paired recipient can recover while the owner overheals.

Derived HP/presentation uses the existing secondary channel: GlobalSequence0, no second ActionEffect packet, explicit ParentExecutionId/ParentGlobalSequence. The original SourceSequence is acknowledged once. Storms Path finishes its existing composite damage+self-healing confirmation before this new recovery mutates source HP. Partial/uncertain work stops with no replay. Cancelled providers retain spent source resources/CD but authorize no later native status/healing; duplicate Complete cannot turn them into successful grants.

Native/logical status identity must match the exact owned source ledger. The reviewed Thrill received-healing history is applied by original Potency once. Unknown receiver effects are explicitly refused with actual IDs. A missing/removed provider also refuses healing rather than trusting only predicted source resources. Current provider proof is required at native processing; delayed processing after the native provider expires is conservatively unsupported even if the historical source application was inside its timer.

Nascent stores the actual selected party token. Recipient death/loss retires only its secondary half; a versioned retention flag preserves the independent source resource/status until its original timer. Old Kardia/Synastry retention defaults remain false. Full disposal removes even retained source status. There is no self/unknown/hostile fallback or actor-generation substitution.

## Remaining limits

- A zero-HP-delta receipt without typed positive absorption cannot distinguish successful absorption from protection/immunity/miss. This family refuses that ambiguous event; positive HP delta is not asserted as the retail definition of a hit. No DSR admission policy is broadened.
- Stem the Tide400 exact shielding is not implemented by this batch. Original resource/companion behavior remains; no guessed shield or priority is installed.
- Native execution, retail healing/critical distribution, unreviewed receiver buffs and selected-pair modifier order are not accepted by these fake-native tests. Source100 Ruination is headless evidence only; native profile remains90.
- No source callback, timer, automatic HP policy, account unlock, native gate or main/client memory was replaced.

## Verification

Final source bundle3A081C6E: original428 checks across21 jobs and26 new source checks pass. Final146 native-fake checks across seven exact shared classes pass, including20 new WAR boundaries. This is not native/client acceptance. Earlier red TRX files are retained: native weapon range/attack-type facade omissions, incorrect failure injection, deferred-provider cancellation taking an old late-complete path (fixed), destroyed fake-pointer lookup and the original Storms Path1.52s application checked at1.50s (fixture corrected). No guard was weakened. The applied counter counts recovery results: one Nascent hit may produce two receiver records.
