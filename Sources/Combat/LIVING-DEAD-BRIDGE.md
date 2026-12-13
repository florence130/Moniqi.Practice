# Living Dead source-owned bridge

The owned practice adapter adds Living Dead (3638, level50+) to the pinned XIV in the Shell engine without changing its standalone mode. The original action owns cooldown, application and Living timer. Walking and Rebirth use the original resource event queue and original Walking timeout; the native adapter has no separate skill timer. BLU is excluded.

## Provenance and version boundary

Profile `cn-2026.10.06-source-living-dead-reference-v1` uses installed CN action3638 and statuses810/811/3255 in `cn-vital-actions-20261027.json` and `cn-vital-statuses-20261027.json`, together with the official Dark Knight guide: https://na.finalfantasyxiv.com/jobguide/darkknight/. These establish the lethal transition, inherited Rebirth duration, recovery potency1500 and expiry failure. The pinned upstream DRK module only had resources and the initial action, not this complete lifecycle; the new guarded adapter supplies the missing event-driven state transitions.

The following remain explicitly **reference, uncalibrated policies**, rather than retail numerical acceptance: confirmed nominal healing including overheal counts toward the Walking-entry MaxHP threshold; an absolute full-restore receipt credits its requested maximum (the existing Benediction missing-HP result semantics remain unchanged); one successful weaponskill/spell input produces one recovery even when it hits multiple targets. MaxHP changes do not silently redefine the reference entry threshold. DRK healing normalization is the existing source-normalized reference calculator, not a new retail calibration.

## Confirmation and ownership

The initial status is projected only after the original native input release confirms. It retains that real global sequence. One exact world/run/actor/source instance owns the native three-status lifecycle. An eligible incoming application previews the source floor before emission and commits Walking only after the original indexed native response and final HP readback. Unknown lethal applicability refuses before release; explicit reviewed bypass keeps ordinary KO. Full exact-shield absorption cannot trigger Walking. Existing DSR attacks remain Unknown unless separately reviewed; this change does not declare all ultimate damage protectable.

Actual confirmed direct, periodic, composite, absolute and derived healing receipts feed the same source callback. Confirmed hostile applications produce original source Potency recovery; denied/unresolved damage, abilities, pet/AA/periodic ticks do not. Recovery uses the existing secondary HP/floating channel, GlobalSequence0 with explicit parent execution/global linkage, without replaying the attack. Original cooldown/resource spending is never refunded after cancellation or failure.

The generic native effect lease contains only actor/run identity, original input sequence, mutation-start and failure. Preflight rejects before acquiring or writing effect state. Once mutation begins, uncertain confirmation retains its lease and blocks practice restoration/guard; model disposal cannot falsely mark native recovery complete. Normal death/expiry/leave retires against the captured actor while the original map is still contained, removes only owned statuses, verifies absence, then releases ownership. Unknown provider/status/generation is preserved and fails containment. No automatic compensation or replay is added. The existing exact-shield EndStatuses teardown from package53 is preserved.

## Validation and limits

Source and fake-native cases exercise lethal floor, original timers, expiry real KO, Benediction full restore, source weaponskill recovery, bypass/unknown admission, shield absorption, clock offset, cancellation, duplicate receipts, single batch response, normal leave and retained uncertainty. Native-layout ownership is exercised through the same typed lease with fake actor readback; live client acceptance is still pending root integration. No account unlocks or client command gates are bypassed; no NPC strategy is added.

The other invulnerability families and six-job resurrection native lifecycle remain separate gaps. This is not a claim that all 21 job kits or all retail death protection semantics are complete.
