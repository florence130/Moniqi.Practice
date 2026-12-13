# Source-bound encounter incoming reference

The shared bridge binds an existing resolved encounter cue to one explicitly authorized incoming batch. It preserves the actual source, run/phase generation, cue identity, original hit recipients and native release presentation. It reuses `IncomingDamageCalculator`, `CombatResolutionService.PrepareIncomingBatch/ApplyIncomingBatch`, the exact shield ledger and confirmed incoming feedback. It contains no new damage, mitigation, healing, cooldown or tick formula.

## Actual source boundary

Pinned AsuMech commit901023c0e273910fa749fd49e262782fb8d38b6d's vendored `Sources/Encounters/DSR/asumech-environment-reference/DamageSolver.cs` has exact Git blobf0d8b13a0067166a45e8f9f37189d13dbeb79c7e, SHA25652444F638F927B81F28643C306600A2E276E5BEF351BA614A8D6047E50434232. `ApplyDamage` returns immediately when `lethal` is false, ignores `fractionOfMaxHp`, and otherwise delegates a kill. P1 constants such as HoliestOfHolyDamage0.55 are unused practice constants on that path. They are neither implemented nonlethal HP damage nor retail pre-target-defense bases.

Current DSR `DsrVisualHitEffect` calls `MarkHit` with rule-resolved recipients. The original release appends only `ActionMarker(actionId)` for a pure visual hit; it does not emit a typeless zero damage entry or an HP confirmation. The new optional batch `VisualTargets` keeps those recipients as marker-only entries in the same response, without HP changes or confirmation/feedback. The default batch behavior is unchanged when no supplement is supplied.

## Explicit controlled profile

`cn-2026.10.06-controlled-encounter-incoming-v1` is opt-in, not a replacement for DSR's normal rules. `OwnedWorldCombatTransport.TryBuildControlledEncounterIncoming` reuses the existing `CombatHealingProbeDefinition` synthetic100000 pre-defense template for action25300. It requires an actual owned full-health, unprotected level90 WAR party NPC and the reviewed benchmark i605 armor4492/4492, TEN1095, tank passive80/100. With the template's chosen identity mitigation/variance/split/falloff and reference floor order, predicted damage before shields is48204. This is a controlled test input, not the retail potency or a claim of actual native DEF/MDef calibration.

The source and receiver require native status readback and no unreviewed logical/native modifier. Registered exact shields are allowed only after source-aware status/remaining-HP/HUD census. The input uses their exact remaining HP, never a HUD-percent inversion. Unregistered shields, incomplete or unknown modifiers and uncertain partial multi-shield order keep existing rejection behavior. Counter/companion statuses not proven neutral are not silently stripped.

The bridge refuses disabled authority, other numerical provenance, unused MaxHP fractions, post-defense observations, wrong action/version/phase/source revision, a numerical target absent from the original hit set, stale ownership/HP/shields, or an invalid native presentation quote. It never fills an unknown factor with identity. Root's control layer is responsible for an explicit one-shot arm and its action/phase scope; normal player inputs are unrelated to this incoming action owner.

## Integration

1. Retain the original encounter action's effects and area/target resolution. For a specifically reviewed pure-visual25300 cue, attach `PrepareExternalResponse` after the effects have run. Existing rule checks and `DsrVisualHitEffect` continue executing.
2. Bind the actual caster and original resolved hit objects to tokens. Select a WAR already in that hit set; do not invent a target or set HP/status/resources to satisfy the fixture.
3. Obtain `CombatEncounterIncomingReferenceQuote` (`Input`, `IsCurrent`) from the owned transport. Build the one target `CombatResolutionRequest` with the same execution/action/source and explicit geometry/delivery evidence.
4. `CombatEncounterIncomingBridge.Prepare(hit,authority,requests,quote.IsCurrent,out result,presentation)` returns a frozen plan. `hit` contains ExecutionId, DamageEventContext, ScenarioRevision, CueId, ActionId, WorldTime, Source, HitTargets. Authority must explicitly enable the reference profile/version and match its phase/action/source revision.
5. Preserve the original native self-raidwide animation using `CombatIncomingBatchPresentation(sourceToken,originalWorldPosition,originalRotation,evidence)`. The source transform is validated at prepare and release. The original batch default still uses its first damaged target; this optional metadata is not inferred for other actions.
6. Register one external release calling `bridge.Release(plan)`. It creates one native response containing the real HP target and marker-only entries for all remaining original hit recipients. Only the HP target is confirmed and publishes incoming feedback. Once emission begins, partial/uncertain failure cannot fall back to another response or replay. A known pre-emission refusal can retain the original presentation path.

An external response may now coexist only with pure `VisualHit` outcomes. Existing Damage/Kill/Push/Dodge/StatusGain outcomes still reject this combination. It cannot swallow status application, knockback, death or other delivery effects. Encounter effects that independently mutate state still require separate review; a pure outcome is not proof that every arbitrary effect is safe to attach.

The bridge retains one identity per context/cue, independent of caller-generated execution IDs. Same cue with changed payload conflicts; repeated completed release returns its retained result. Phase/run retirement or changed numerical context cancels a pending release. A new owned lifetime needs a new bridge/service; old tokens are not transplanted.

## Verification and native limit

Independent package39-based fake-native tests in `Builds/EncounterIncomingBridge20261026` exercise an actual original MarkHit cast→one native-shaped response→confirmed WAR HP loss→original source Physick restoration. A second path first casts original Adloquium, registers its exact source shield, consumes it before HP loss, then restores actual injured HP through original source healing. Marker-only recipients keep their HP and receive no new HP confirmation. Tests also verify source animation target/world transform, per-cue replay/conflict, phase/numerical drift cancellation, disabled/unknown provenance and rejection of mixed nonvisual effects.

Existing incoming batch, ground-healing feedback, layered barrier and reference-definition tests cover the affected shared pipeline. No source engine or generated bundle is changed; the existing428-source suite is not repeated for this native adapter change. Actual native encounter-driven injury and subsequent real player healing remain pending root integration and execution. No retail DSR damage, defense order, variance or complete modifier calibration is claimed.
