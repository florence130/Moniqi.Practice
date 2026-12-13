# Confirmed damage observation events

`SimCharacter.ApplyDamage` now publishes `DamageApplied` through the existing `SimEvents` queue only after an owned target's synchronous HP write and immediate readback match. This is not proof of a later EffectResult acknowledgement. No event is emitted for protected damage, zero damage, missing/unowned actors, stale source identity or mismatched readback.

Each event freezes action ID, optional execution ID, nullable source identity, target identity, HP before/after, actual delta, active target status IDs and damage context. The status collection is read-only. Legacy calls without source remain explicitly unknown; they do not invent self-source. Single-target and incoming-batch combat services pass the real source/execution through the existing transport. No second numerical resolver is introduced.

The world exposes `SetDamageContext(phase)` and `DamageContext`. Setting context increments its generation; `SimEvents.Clear` clears queued events and replaces the run epoch. A phase consumer must compare the entire recorded context with the expected phase instance. Queued events retain their original context even when a phase transition occurs before dispatch. Natural transitions must call SetDamageContext; scenario-specific wiring is separate.

A same-frame heal cannot erase a damage event. Later status changes cannot change its attribution. No eye multiplier, transfer direction, fixed percent or eye HP write is implemented here. In particular, orb-associated resource discontinuities must not be interpreted as a generic 1:1 damage transfer.

Validation: `Evidence/native-online/dsr-headless/confirmed-damage-events.trx`, 48 targeted tests including the new event fixture and existing combat/NPC checks. The event fixture covers same-frame heal, status mutation, readonly statuses, context transition, clear/restart epoch, protection, unknown legacy source, real owned transport source/execution forwarding and stale transport generation rejection. Candidate build: `Builds/ConfirmedDamageEventCandidate`. No deployment or game command was performed.
