# Missing job mechanisms: additive implementation

User scope, 2026-10-25: exclude Blue Mage; retain existing mechanics without removing or redesigning them; keep rules suitable for later version synchronization. The original pinned source checkout is retained unchanged. The adapter now permits exactly21 standard combat jobs. The BLU executable module is absent from the generated bundle; historical source/data/evidence files remain retained.

## Normal skill-input follow-up, 2026-10-26

Ordinary noncritical SCH90 Adloquium now connects actual native input/cast completion, the existing900-MP sequence ledger and paired native healing/barrier delivery to owned party NPC targets. Other barrier inputs remain pending. Reapplication currently refuses without another heal/debit/refresh; this is not a completed retail overwrite rule. See `PLAYER-ADLOQUIUM-INPUT.md` and `Evidence/native-online/player-adloquium-followup-20261026.json` for scope, tests and actual-client readback.

## Native barrier follow-up, 2026-10-26 (Asia/Tokyo)

`OwnedWorldCombatTransport` now delivers the eight rule-backed barrier components to owned NPC recipients after a matching confirmed healing result. The native effect adapter and existing shield transport share **one absolute-HP ledger**. Each layer keeps its own source, status object/revision, expiry and remaining HP. Native/logical status lists and HUD must agree before absorption. The recipient's native HP must still match the healing receipt. Source/job changes, stale plans and uncertain emitted responses cannot be retried as a new shield application.

Supported status components are Scholar297/1918 and Sage2607/2608/2609. Critical layers register atomically in the ledger, receive separate native statuses and disappear separately when consumed. Partial multi-layer absorption requires an explicit complete status order and evidence. Zero damage and full depletion are order-independent. No retail priority or cross-job overwrite rule was guessed; existing conflicting barriers refuse preparation. Emergency Tactics creates no new shield and retains an existing legacy shield. Cleanup removes every owned layer before refreshing the HUD.

The existing1457 entry point retains its single-shield restrictions and behavior; its transport implementation was extended to track multiple layers for the new entry point. Nine legacy transport/incoming regressions and an actual-client Shake/Rampart/direct-heal/Regen run pass. Scenario AI, encounter mechanics and existing job handlers were not changed.

**Actual-client evidence covers a fixed noncritical SCH Adloquium component fixture, not the normal skill-input path.** Its primary healing response and target confirmation are real native deliveries. At full HP the confirmed nominal heal is6401, with0 effective HP recovery; it still creates11521 barrier HP and sourced native status297. The first synthetic incoming pulse absorbs4820, leaving6701. The next consumes6701 and applies41503 HP damage; status297 and the HUD barrier disappear. Target HP, source IDs, status lists and HUD were read from the game client after each stage. The incoming base values are synthetic, and the healing formula/rounding remain reference candidates rather than retail calibration.

Seventeen native-adapter tests cover all eight action rules, critical layers, explicit ordering, per-target isolation, overheal, ET, shared incoming settlement, stale HP/job/generation, uncertainty and cleanup. These use native-interface fakes; **SGE statuses and critical layers have not been live-client validated**. Forty-four rules/ledger tests, nine legacy integration tests, nineteen control-command tests, fourteen loader checks and the in-process21-job/94-gate regression pass. The current evidence index is `Evidence/native-online/healer-barrier-native-followup-20261026.json`.

Remaining delivery work: normal player/NPC action admission, resource/cast/critical-result ownership and group targeting for all eight skills; live SGE/critical verification; observed overwrite/absorption priorities; broken-shield resource reactions; actual Bell incoming-event binding; Divine Caress early-break regeneration; fairy targets/range and HP-threshold healing. BLU remains excluded. The existing versioned rule profile and pinned source are unchanged.

## Previous additive batch, 2026-10-25

### Fey Union healing

The existing SCH server-HoT event now emits one300-potency pet heal for each10-gauge Fey Union tick. The pet scaling stays with the source's `SchPet` modifier. The original3-second timer and gauge bookkeeping are reused. A tick waits for the existing pet application delay; canceling the tether or dismissing the fairy prevents an already queued pet command from restarting it. Gauge exhaustion and other existing pet-command cancellation paths remain in place.

The destination is still a single model healing recipient. Real target identity,30-yalm tether range, native pet execution and native HP delivery remain adapter work. The source's pet delay/scaling are not new retail calibrations.

### Bell confirmed-damage reaction

`confirmedDamage` accepts an event only at the selected model's current clock, with an immutable sequence, health-damage amount and practice-protection context. Positive unprotected damage can consume a Bell stack and emit its existing pet-healing potency. Zero health damage and protected events do not consume a stack. Replays cannot consume again or change the frozen payload.

The reaction shares the existing `LITURGY_TRIGGER` cooldown, so model-helper input and incoming-event input share the one-second limit. It does not roll the player's GCD/animation locks. Natural expiry and manual pop retain their existing paths. A partial mutation faults the model session rather than retrying it.

The native validation command supplies **synthetic model damage events**. The active player/NPC incoming-damage owners have not yet been transferred to this new job-model path. Passing this check is not an actual player being hit and healed by Bell.

### SCH/SGE barrier and Emergency Tactics rules

`CombatHealerBarrierRules` reads a separate versioned document for eight actions: Adloquium, Succor, Concitation, Manifestation, Accession, Eukrasian Diagnosis, Eukrasian Prognosis and Eukrasian Prognosis II.

Amounts derive from the healing calculation's **nominal healing before overheal clipping**, already including its critical result. A critical single-target heal creates its extra Catalyze/Differential Diagnosis barrier separately; critical healing is not multiplied again. Emergency Tactics converts the applicable would-be barriers into the one healing amount prepared for native delivery, including the extra critical Scholar barrier. It does not generate a second replayed heal or erase a barrier already on the recipient.

`CombatHealerBarrierEffects` provides per-source/per-recipient plans and a ledger commit after a matching, confirmed healing receipt. World, generation, actor-instance identities, execution, action and nominal amount are checked. Partial healing outcomes are retained without registering shields or replaying the heal. Independent recipients can commit under the same execution. A stale shield census cannot overwrite a newer application.

`CombatShieldLedger.RegisterBatch` is an additional atomic registration API: both critical barriers register together or neither registers. The existing single-register API and the existing native1457 NPC-shield transport are retained. Shield absorption reuses the existing ledger and requires a complete census and an explicitly supplied ordering basis. The new ledger does not choose an unobserved cross-job overwrite or absorption priority. On 2026-12-17 JST, when no reviewed observation or explicit caller order matches a partial multi-barrier hit, the transport consumes the barrier applied earliest to the recipient first instead of refusing the hit; cross-job overwrite rules remain unchanged.

At the end of the previous batch, native status/HP/HUD delivery was not connected for these eight effects. The follow-up above adds the common native effect stage and live SCH component readback. Normal skill-input ownership and cross-job overwrite rules remain open; conflicting existing shields are preserved and rejected.

## Version synchronization

- Model additions profile: `Tools/JobEngineBuild/headless/rule-profile.json`, ID `cn-2026.10.06-shell7.5-additions-v1`.
- Native barrier rules: `Sources/Combat/Rules/cn-2026.10.06/healer-barriers.json`, ID `cn-2026.10.06-healer-barriers-v1`.
- Source remains pinned to `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`, declaring7.5. The installed CN build remains `2026.10.06.0000.0000`; those labels are separate references.
- Session creation rejects a different requested rule profile. Build transforms require exact pinned anchors and reject BLU executable input. No new runtime downloads, arbitrary script loads or automatic rule replacement were added.
- `node Tools/JobEngineBuild/verify-additive-rules.cjs` checks all20 supported job/level contexts against the actual CN conditional description macros, plus the fairy-heal reference, job scope and provenance. It emits hashes for the bundle, CN observation and barrier rules. Changed source/build/conditions require review and a new profile rather than silently changing the previous rule set.
- Barrier percentages and level thresholds are client-description evidence. Fractional shield-HP rounding, timing and pet scaling still need native observation before numeric acceptance.

## Current evidence

`Builds/JobMechanisms/engine-tests.json` includes all21 executable jobs, source actions and selected7.x paths, Bell duplicate/rate/protection checks, and Fey Union healing/cancellation. `Builds/JobMechanisms/results/job-mechanisms-final.trx` includes barrier rules, target isolation, critical/overheal/ET behavior, stale-generation and uncertain-outcome cases, atomic capacity failure and previous native component regressions.

The native `validateAllJobs` command checks21 model sessions and94 high-level skill gates, plus Bell/Fey Union model events and loading of all8 barrier rules, with no native actor writes. The final deployment/runtime/state comparison is indexed in `Evidence/native-online/job-mechanisms-followup-20261025.json`.

The remaining-work list at the top supersedes the previous batch's delivery boundary. Full ordinary DSR and all-job live ownership remain unaccepted.
