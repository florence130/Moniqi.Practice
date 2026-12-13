# Reviewed mitigation and shield source boundary

Installed CN version2026.10.06.0000.0000. Primary typed evidence: `cn-player-actions.raw.json` Action fields and unflattened DescriptionMacro. Fresh raw Status export: `cn-mitigation-status.raw.json`. Fresh plain descriptions are also retained, but strip conditional text and cannot determine level-specific values alone.

Rampart7531: tank role category113, unlock8, Recast100ms900=90s, damage reduction20%, duration20s; Status1191 is Rampart. At level94 the macro adds15% received healing. The reviewed definition accepts only level90 tank jobs19/21/32/37 and does not add that higher-level healing factor.

Reprisal7535: same role category, unlock22, Recast100ms600=60s, enemy outgoing damage reduction10%; Status1193 is Reprisal. Level90 duration10s, tank level98 duration15s. Enemy-owned debuff is distinct from recipient-owned Rampart. No rounding order, immunity/bypass rule, range geometry or successful native application is established by these definitions. Unknown actions/profiles return unsupported, never neutral.

Adloquium185 is evidence only, not added as a mitigation ratio: unlock30,300 healing potency, SCH>=85 barrier180% of healing (lower branch125%), duration30s. Critical healing grants an additional same-size Catalyze; local Status297 is Galvanize and1918 is Catalyze. Raw descriptions do not independently resolve whether a proposed engine input is nominal pre-overheal healing, actual HP delta, critical snapshot or shield refresh priority. Keep exact shield construction dependent on the separately reviewed healing result and stacking/overwrite rules; do not derive a maxHP fraction or assume a critical outcome.

## Existing heuristic incompatibilities

`Core/UserActions/Mitigation.cs` uses `ShieldHpPerPotency=0.00015` multiplied by target maxHP. `Effective` folds shield/maxHP pool increases into an equivalent survivability fraction, not an exact HP damage calculation. `ShieldFraction` sums approximate HUD fractions. `SpendShields` removes entire matching status IDs after a hit and has neither partial consumption nor source-specific remaining-HP ownership. It also groups invulnerability at Damage1, and a shield/block-dependent Bulwark with fixed20%. These may serve legacy mechanism gates, but cannot be used as exact incoming damage or an exact shield ledger. Unknown statuses are skipped in that heuristic, which is not acceptable as proof of a complete numerical modifier context. No changes were made to that legacy file.

Pure definitions are reference candidates, NativeValidated=false. They establish a status ratio only; DSR boss pre-defense amounts remain unresolved. No runtime action was issued or deployed.

## Selected enemy-area Reprisal90 execution contract

`cn-2026.10.06-owned-enemy-area-mitigation90-v1` is an explicit opt-in for PLD/WAR/DRK/GNB90
sessions in the source-owned Dragonsong driver. Other levels and unselected sessions retain their
original behavior. `cn-player-actions.raw.json` row7535 establishes self input, Range0, CastType2,
EffectRange5 and60s cooldown; `cn-mitigation-status.raw.json` row1193 identifies the enemy debuff.
The pinned `RoleActions.ts` supplies the0.62s resource application callback and level90 duration10s.
Its callback is a source-model reference, not independently calibrated retail snapshot/render time.

The bridge reserves the ordinary source action, then the original callback releases one native
response and applies1193 with the actual tank source to currently alive, targetable hostile actors
inside5y plus each target's hitbox. Global positions are used. Empty hits still animate the self
action, without granting a friendly buff. Entering the area later cannot acquire a status; expired
or removed statuses are never recreated from the model's internal resource. Natural phase setup
retains the session/cooldown; session disposal removes its exact retained status instances. Pending
cancelled input and uncertain emission are terminal for that release and cannot replay through the
kit. The generic self-resource mirror never projects this enemy resource as a friendly buff.

Acceptance still requires the exact retail snapshot/hitbox/vertical geometry, native animation and
sound, immunity and overlapping-source behavior, plus exact incoming reduction order/HP settlement.
The existing Dragonsong helper-debuff attribution and scaled incoming amounts remain separate,
unverified approximations. Headless packet/status assertions do not establish these retail details.

TryBuildStages accepts only source1193 and target1191. It deduplicates same status IDs and emits source-before-target reference mitigation stages; this is not native stage-order calibration. Caller must account for every excluded tracked shield/periodic before passing reduced snapshots.158/1204/1871/1895/1457 and all unknown IDs are rejected here. Empty explicit snapshots yield identity mitigation only, never proof of complete defensive context.

## Selected Taurochole compatibility status

The installed CN index distinguishes Taurochole24303/status2619 (白牛清汁) from Kerachole/status2618 (坚角清汁). The versioned healing-payload profile provides the selected2619 companion from the original15s callback. Existing `Mitigation.ByStatusId` now recognizes2619 as10% all-damage reduction for its legacy survival checks; physical/magical plus Rampart and no-shield assertions pass. This does not extend `TryBuildStages` beyond1191/1193 or establish exact incoming rounding/order/retail calibration. Conflicting2618/2619 companions are preserved/refused by the new payload ownership contract until replacement/stacking evidence is implemented.

## Selected level90 role resistance contract — sealed offline checkpoint

`cn-2026.10.06-owned-role-resistance90-v1` selects Arm's Length7548/status1209 for the four tanks,
six melee and three physical ranged jobs, and Surecast7559/status160 for the four healers and
four casters. BLU is excluded. The installed CN raw Action rows specify self input, zero range,
CastType1, unlock32/44,120s recast and6s duration. Arm's Length also describes20% attacker Slow
for15s after a physical hit. Status160 is retained in the original native bridge index;1209
comes from the existing independently reviewed melee rule. The pinned RoleActions.ts callbacks
are0.62s for Arm's Length and0s for Surecast. These are source references, not retail timing acceptance.

The source adapter changes the two resource durations only when the independent90 profile is
selected. Unselected sessions retain their original6.5s source windows; the existing independently
owned melee contract retains its6s window. No pinned upstream file is edited. The native mirror
must confirm the original self input before projecting the status. Movement resistance additionally
requires the retained source grant, life revision, exact logical status instance/revision and native
status ID/source/stack/remaining-time readback. Removal, replacement, death, cancellation or disposal
cannot recreate that grant. The existing physical-hit retaliation can recognize the new owned
Arm's Length grant; unknown shield-only hit eligibility remains outside this change.

An absolute world-time deadline also caps each grant at its original remaining window; later
source synchronization cannot extend it when world events run before status ticks. Cancellation
after the source callback but before native confirmation retires the selected input without
promoting it to a native success. Its spent source cooldown remains spent. The first development
selection passed31/33 cases and exposed that cancellation promotion in WAR and WHM; those failed
results are retained separately. The corrected working build has zero errors; its five-case repair
selection passes with zero failures/skips, including both cancellation cases, both callback/window
cases and the delayed-status deadline case. The final frozen regression passes960/960 in32m6s,
including72 source-action integration cases,356 shared job-bridge cases and15 DSR strategies at50
seeds. Another559 shared transport/local-loopback/BGM cases pass from the same DLLs. Both identity
checks report zero input/snapshot/binary/data drift; see `Builds/DsrResistance20261108/verification.json`
and `supplemental-verification.json`. These exact results do not certify later working changes,
Dragonsong multiplayer or native audiovisual behavior.

Source-owned Sanctity II schedules each bot's actual role action instead of granting anonymous
immunity. Unavailable/cancelled actions remain consequential. Simplified practice retains its
legacy bot grant, and the human receives no automatic action or anonymous immunity. The source
callback and status boundaries have the stated fake-world regression coverage; full cooldown
persistence and native audiovisual behavior still require actual client acceptance. The subsequent
observed-cast strategy batch needs separate verification. Surecast's separate
cast-interruption protection and adaptive observable-cue planning are not certified by this contract.
