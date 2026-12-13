# Source-owned single-effect dispel

This additive CN2026.10.06 profile adds one shared dispel family to WHM/SCH/AST/SGE. It does not claim complete Esuna coverage. The original pinned source skill remains responsible for400MP, its GCD and1.14s application event; no new C# cooldown, resource or timing formula is introduced. Standalone sessions without ownedDispel retain their original behavior.

## Evidence and eligibility

The actual installed CN Action7568 is Esuna/康复, single-target friendly self/party/ally with30m range. Action130 is 女神的加护 and is not used as Esuna. The local action evidence is cn-dispel-actions-20261027.json. The pinned source Shared/Role.ts assigns ESUNA7568, while Jobs/RoleActions.ts defines its existing cost and application delay.

The [official Scholar healer-role guide](https://na.finalfantasyxiv.com/jobguide/scholar/) describes Esuna as removing one detrimental effect. The installed Status table provides the additional CanDispel qualification. dispel-statuses.json exports5851 rows for the actual2026.10.06.0000.0000 build;263 simultaneously have CanDispel=true and StatusCategory2. Category2 alone is insufficient. CanStatusOff is not Esuna permission: actual2748 has CanStatusOff=true but CanDispel=false and is preserved.

Metadata is versioned separately from the action rule. The original source checkout is untouched at a880ff8721bc1f159bbadb1b8276b428f72a6fd7. Tools/AllJobsProfileExport --dispel-metadata reproduces the installed status evidence; it is an explicit installed-client export tool, not a dependency of portable tests.

## Application and confirmation

A normal source action freezes its actual owned friendly target. The minimal player resolver for Dispel only uses the real native TargetId and actual self/party/ally permissions; unknown, dead or hostile targets never fall back to self. Other actions retain their existing target behavior.

At the original application callback the native transport observes the recipient's current logical SimStatus entries and native status readback. It accepts exactly one removable candidate only when SID, original provider and parameters agree and the logical status remains active. The actual source can have left or died; its original provider identity is retained on the existing status. Native timer observations must be finite, but this contract does not claim exact cross-clock timer calibration.

A single original ActionMarker release answers the original input sequence. Existing SimCharacter.RemoveStatus and its StatusLost(Removed) callback perform the removal under the original provider. The existing status sender flushes it; final native status-set and HP/MP/shield readbacks must agree. CombatConfirmedDispel is published after successful native confirmation with the original StatusId, ProviderGameObjectId and OriginalRevision. This does not change the status provider to the cleansing caster. No new status-loss ActionEffect opcode is guessed, no second skill packet is replayed and no healing HP is fabricated.

Each prepared plan is bound to the exact status object/revision and original target generation. Refresh, replacement or expiry before commit invalidates it. Partial/uncertain failures stop without retry. Cancellation retains already-spent original resources and prevents late removal. A target dying before application cancels the effect; no replacement target is invented.

## Explicit unsupported cases

Multiple eligible effects remain untouched because their native selection priority has not been established. Pure-native effects without an owned logical status, unknown eligibility and mismatched providers/parameters remain untouched. In these cases the original input can be acknowledged with one marker, but AppliedDispels remains0 and DispelReason explains the refusal; acknowledgement is not a successful dispel receipt. Unknown/ambiguous states are not silently treated as removable.

This batch reuses the existing StatusLost event for encounter/provider reactions and adds a typed confirmation extension point. It does not invent missing enemy DoT engines or claim every future provider consumes that extension. Native client acceptance, UI loss animation/pixels, live legal-debuff removal and the native multi-candidate ordering remain unverified. The current DSR fixture is not given a fake debuff to obtain an artificial native pass. No AI or HP-threshold support policy is added.

## Verification

The focused suite covers actual logical/native removal and original provider feedback, exactly one response/replay protection, HP/MP/existing exact-shield preservation, no removal of299/CanStatusOff-only2748, multiple-candidate refusal, mismatched native provider, original expiry, cancellation with spent400MP, wrong/dead target rejection, revision refresh, accepted-target death, legacy standalone preservation and all four source job entries. The Control fixture checks actual selected party/self identity, permissions and unknown/hostile/dead rejection.

Final shared49/49 includes the new15 plus existing ground-field/Bell and pet selected-target contracts. The unchanged original source harness passes428/428 across21 standard jobs. The final two readonly diagnostic fields were subsequently compiled with the exact-target test. Full details and exact frozen hashes are in Builds/SourceDispel20261027/handoff.md and apply-manifest.json. BLU remains excluded.
