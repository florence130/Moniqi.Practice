# DNC Improvised Finish effect bridge

This adds the confirmed CN 2026.10.06 effect for action25789 to the shared source-owned percentage barrier path. It does not edit the pinned engine's resource, cooldown, or availability behavior.

The original source's `IMPROVISED_FINISH` confirmation is still required. The adapter freezes `RISING_RHYTHM` when the action input is accepted, before the original confirmation callback consumes it, and selects the official 0/1/2/3/4 tier: 5/6/7/8/10 percent of each recipient's own MaxHP. The rule names the action-confirmation resource (`IMPROVISED_FINISH`) separately from the tier resource (`RISING_RHYTHM`). It freezes the owned party actor-token roster at input time, then reads current positions when the source application is confirmed and retains living party members inside the 8m effect radius. The reference geometry matches the reviewed DNC aura adapter: distance from the caster center to the recipient center, including the recipient hitbox radius only. The installed Action row proves an 8m radius, but the exact native boundary/hitbox behavior has not been observed in-game and remains uncalibrated. One native action packet carries all selected targets. Each target is preflighted independently against its current HP, maximum HP, exact status census, and shield ledger before that packet is sent; a conflicting/unknown shield refuses the batch rather than being overwritten.

Every confirmed recipient receives exact status2697 and a ledger entry for30s. Expiry removes the owned status without fabricating a break callback. Confirmed depletion uses the shared exact-shield path. No source resource or cooldown is rolled back after a native uncertainty, and the action is never replayed.

The imported source data describes its temporary `IMPROVISED_FINISH` resource with a120s timeout/cooldown representation; the installed CN Action transient identifies a1.5s ability recast while the official action text identifies the resulting barrier's30s duration. These values represent separate fields and are not substituted for one another. This adapter takes its active window from the source resource and its barrier duration from the installed effect contract.

Evidence:

- Official DNC guide, retrieved2026-10-27: https://na.finalfantasyxiv.com/jobguide/dancer/ . The action text specifies all five MaxHP tiers and30s duration.
- `cn-dynamic-aura-effects-20261027.json` contains read-only installed CN exports for Action25789 and statuses2696/2697, including the8m effect range and the Rising Rhythm four-stack limit.
- `DNC.ts` in the pinned source at `a880ff8721bc1f159bbadb1b8276b428f72a6fd7` defines the source resource and confirmation callback. That callback and its source timing remain authoritative for the imported model.

Headless/fake-native tests establish all five stack tiers, source callback ownership, per-recipient shield amounts, range, one-packet target order, exact status registration, rejection on unknown shields, and no duplicate release. The focused percent-barrier suite passed37/37, and the DNC plus Broad Swing combined regression passed58/58 with0 skipped at `Builds/DncFinishCorrected20261027/results/dnc-broadswing-combined.trx`. These tests do not prove live native UI, VFX, or sound, and they do not establish retail status-overwrite or shield-absorption ordering. Such conflicts remain explicit refusals.
