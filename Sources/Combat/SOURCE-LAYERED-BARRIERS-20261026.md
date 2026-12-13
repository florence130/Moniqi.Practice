# Haima and Panhaima source/native checkpoint

The installed-CN profile `cn-2026.10.06-source-layered-barriers-v1` connects SGE Haima (24305) and Panhaima (24311) to independently owned recipient shields. The pinned XIV in the Shell checkout remains unchanged at `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`; its original cooldown, application callbacks, reserve consumption and expiration-healing scheduler remain authoritative. Standalone source operation remains available. BLU execution remains excluded.

`headless/layered-barriers.ts` supplies a recipient-local resource context to the original source callbacks. Each recipient has an initial shield and five reserve replenishments; the sixth confirmed depletion removes the final shield. The original expiration callback computes healing from that recipient's remaining reserves. The added profile supplies only the missing initial barrier potency and native identities. Haima is selected self/party; Panhaima freezes party identities and filters the actual 30m CN area at application. Neither admits nonparty rescue actors.

`CombatJobLayeredBarriers` and `CombatResolutionLayeredBarriers` deliver one native action response at the original application time, with the accepted player sequence. Renewals register exact native shield instances without replaying the action. A replenishment requires an unused transport-confirmed depletion receipt matching source, target, status and original barrier execution. The previous shield is retired before the receipt is published, allowing the runtime's synchronous 2612/2613 subscriber to replenish before a second hit in the same frame. Partial absorption, duplicate receipts and old shield instances do not consume reserves. Actual logical/native reserve and incoming-heal modifier status readback is required.

Existing shields are preserved and explicitly refuse this registration. No new coexistence, overwrite priority or ambiguous multi-shield absorption order is inferred. Cancellation, invalid recipients, observed death and manual counter removal retire their owned instances. Native completion arriving after the source application retains the original expiration time. Renewal uses the translated confirmed-hit time and does not restart the fifteen-second source window.

## Verification

- `Builds/HaimaImplementation20261026/results/layered-shield-incoming.trx`: 110/110, including all 14 new layer cases, existing healer/percentage shields, exact ledger, incoming batch and runtime incoming feedback. The layer fixture passes real `OwnedWorldCombatTransport` incoming confirmation through the production `ClientCombatRuntime` subscription, including consecutive same-frame hits.
- `Builds/HaimaImplementation20261026/Builds/JobMechanisms/engine-tests.json`: original source regression 428/428 across all 21 standard jobs.
- `Builds/HaimaImplementation20261026/results/layered-source.json`: 24 separate checks on the final generated bundle, including independent Panhaima reserve counts and original expiration potency.
- Final generated bundle SHA256: `BA5BA2202B4C0A80BDCE64EF8A0109F41E2ED4D5D6B7379465729226A613E517`. Original upstream checkout is clean.

These are source and fake-native checks, not live-client Haima/Panhaima acceptance. The initial source-seeded critical shield quote is retained for replenishments as an explicitly uncalibrated reference profile; retail snapshot/critical behavior has not been established. Existing healing normalization remains a reference formula. Owner-death cancellation is the guarded profile's lifecycle policy rather than a claim of verified retail behavior. The source's derived expiration-heal event is delivered through the established periodic healing path; live helper presentation remains unverified.

## Files

New production components: `Tools/JobEngineBuild/headless/layered-barriers.ts`, `Sources/Combat/Rules/cn-2026.10.06/layered-barriers.json`, `Core/Combat/CombatLayeredBarrierRules.cs`, `CombatJobLayeredBarriers.cs`, and `CombatResolutionLayeredBarriers.cs`.

Integration changes: headless entry/controller, generated bundle/manifest, `CombatJobModelBridge`, shield feedback/contracts/transport/break receipts, generic job-state mirror exclusions, and the project resource declaration. Root-owned runtime glue is `Control/ClientCombatShieldFeedback.cs`; its diagnostic snapshot exposes `LayeredBarrierReason`. Tests are in `CombatLayeredBarrierTests.cs`.
