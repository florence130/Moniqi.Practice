# Source-owned dynamic healing auras

This additive CN2026.10.06 profile connects DNC Improvisation16014. Original source15s channel,3s recurrence,120s cooldown,0.89s application, Rising Rhythm, ordinary-action cancellation and standalone behavior are preserved. The source itself schedules100-potency recovery; C# has no tick/healing/CD arithmetic. The recipient15s duration is separately present in installed action text and the official DNC guide, not inferred from channel duration.

## Real recipients and confirmation

The input retains the exact current owned party token roster. Its initial hit set is not frozen: observed current world positions plus the recipient hitbox determine the8m circle at each original refresh. A new entrant receives at the next source refresh; exiting stops refresh and leaves the recipient's own original timer running. Each recipient owns an OverTimeBuff and original Potency snapshot, independent of every other recipient. Newly spawned/reused tokens cannot replace the frozen token. A recipient observed dead/removed is retired for this aura instance and cannot restart on revival.

Original onConfirm predicts resources, but neither native status nor HP is projected until the original0.89s application and the exact original native input response have both succeeded. The one marker release preserves local SourceSequence; ticks use the existing HP/floating route, GlobalSequence0, and never replay the ability. The existing periodic result ResponseEmissionStarted records that HP/presentation mutation began and is not being redefined as a second ActionEffect packet.

Moving/turning observations call the original cancelChanneledSkills; ordinary accepted actions already invoke that original path. Existing granted regen remains until its own source expiry. Original auto-attack cancellation is reused; the owned aura also prevents stale enabled/available requests from firing autos during the channel. Cancelled pending inputs retire the complete aura, preserve source-spent cooldown/resources, and cannot later complete or project. Source death/world loss retires this bounded owned aura and its statuses; revival cannot restart old events. This owner-death retirement is an explicit owned reference boundary, not live verification of retail lingering-on-dead-caster behavior.

## Native status authority and limits

Channel1827 and regen2695 use the existing exact-source ground-field status transport, including provider/readback and unchanged HP/MP/exact-shield checks. Generic resource mirroring excludes these two resources, preventing pre-application/global self grants. Foreign same-status sources are preserved and cannot authorize this aura's healing. Removal of the owned status denies recovery until a later original refresh can legitimately reattach. Status commit/HP feedback uncertainty faults the source session without replay. An actual status removal is not inferred from elapsed source time alone.

The circle-plus-hitbox, observed movement/rotation sampling, phase ordering of equal-time15s events, and physical-job healing normalization remain reference. In particular the original event order can refresh at its15s boundary; the adapter retains that callback and its remaining timer rather than silently moving the last tick. Observations do not retroactively reconstruct unobserved movement between frames. Numerical/crit/DEX/retail phase and audiovisual parity have not been accepted in the real client. A very long catch-up spanning an entire expired unprojected effect is not claimed as a native timing acceptance.

Improvised Finish25789 is handled separately by the versioned DNC percent-barrier rule. Its confirmed original resource selects the installed CN stack tier; a single native multi-target release registers 5/6/7/8/10%-MaxHP shields for the frozen roster inside the 8m area, each for 30s. The source's 120s and CN's 1.5s cooldown representations remain separate; this effect adapter does not rewrite source cooldowns. See `DNC-IMPROVISED-FINISH-20261027.md`. Native rendered status and overwrite/absorption priority remain open. No automatic NPC action policy or HP-threshold policy is added. DynamicAuraHealing is the trailing explicit-only metadata flag for the root's existing policy guard; actual AoeHeal and healing OverTime metadata remain visible.

## Evidence and verification

- cn-dynamic-aura-effects-20261027.json contains actual installed CN Action/Status exports with real1827/2695/2696/2697 identities; status1828 is not substituted for regen2695.
- Official DNC guide: https://na.finalfantasyxiv.com/jobguide/dancer/ (retrieved2026-10-27),100/15s/8m and action/movement/turn cancellation.
- Pinned DNC.ts gainProc and its two original regen refresh sites; GameState original HoT Potency/applyHoT/periodic scheduler. Original checkout is unchanged.
- SourceImprovisation20261027: source15 targeted checks,428 original21-job checks, native-fake shared114/115 plus final corrected-world-leave1/1 (115 distinct passing behaviors). The failed fixture asserted persistent Game.World must be null; real Zone-null/no-late-work already passed. No production condition was loosened for that assertion.
- Earlier native-fake12 first had9pass/3red; permanent dead-recipient retirement was fixed, original remaining-timer expiry was used, and the test stopped incorrectly redefining existing periodic emission semantics. Original red evidence remains.

See ALL21-MECHANISM-MATRIX-20261027.md/json for separate implementation/test/native/numeric/unknown columns across all21 standard jobs. SMN Physick remains a real missing skill: MND311 is not INT2626 and the below-base/alternate WD contract is not established. No fake INT payload or client statistic is supplied.
