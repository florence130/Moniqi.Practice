# Hallowed Ground shared source immunity

`cn-2026.10.06-source-hallowed-ground-v1` adds immune mode to the same source event/resource, native effect ownership and incoming-confirmation channel used by Living Dead and Holmgang. The pinned original PLD resource supplies10s; the original ability supplies applicationDelay0, cooldown420 and level50. The old standalone resource-only behavior, DRK/WAR version profiles and legacy82 mitigation approximation remain retained. No C# skill scheduler, cooldown math, NPC policy or guessed incoming base damage is introduced.

## Provenance and presentation boundary

Installed CN Action30 is self-only with zero range; its description and Status82 state that most attacks are invalidated for ten seconds. Raw versioned exports are retained in cn-hallowed-actions-20261027.json and cn-hallowed-statuses-20261027.json. The official PLD guide agrees: https://na.finalfantasyxiv.com/jobguide/paladin/.

Native delivery reuses existing ActionEffectEntry.Invulnerable Type7 plus the original action marker and final indexed HP acknowledgement. This is a bounded generic immunity indication, not a claim of exact retail Hallowed damage flags/flytext/pixels. Primary BossMod ActionEffect.cs, pinned7be17d76f1cbbe0afb728c4faaf63fa7810ba260, defines Type7 and identifies Damage.Param4 bit0x10 as immunity (e.g. raise immunity): https://raw.githubusercontent.com/awgil/ffxiv_bossmod/7be17d76f1cbbe0afb728c4faaf63fa7810ba260/BossMod/Data/ActionEffect.cs. Primary cactbot LogGuide separately describes damage-field0x0100 for Hallowed: https://raw.githubusercontent.com/OverlayPlugin/cactbot/main/docs/LogGuide.md. These are not silently equated; no unverified bitmask or plain Damage0 is emitted as Hallowed proof.

## Ordering and once-only contract

A ready owned source/native-confirmed Hallowed instance produces a pre-shield prevention quote only for an explicitly Eligible attack. Unknown applicability refuses even if the attack is nonlethal or its damage would be fully shielded; Bypass preserves normal shield and HP settlement. Existing incoming numerical provenance, target geometry and exact actor/run/revision checks still apply. No DSR attack is globally declared Eligible.

The quote precedes shield absorption. An existing zero-consumption exact-ledger preview verifies absolute shield/status/HUD ownership and preserves final ShieldRemaining; neither ConsumeShield nor ConfirmShieldConsumption runs for the immune recipient. No absorption order is invented and unknown shield context remains rejected. Immune HP application returns0 without calling SimCharacter.ApplyDamage. It does not publish incoming-damage, shield-break or recovery/reaction feedback. The source confirms the original prevention receipt without refreshing its original timer or changing to Walking/Rebirth.

One area packet may contain a protected recipient using Type7 and ordinary recipients using normal damage. Their indexed outcomes, receipts and uncertainty are independent. If immunity confirmation becomes partial, its effect lease remains failed/pending and cannot falsely restore, while a shield never consumed is not falsely poisoned. Other successfully confirmed recipients remain applied and are not replayed. Original source expiry, cancellation, death and whole-world leave retire exactly owned82 before native restoration; expiry itself neither heals nor KOs the actor.

## Validation and remaining scope

Fake-native/source coverage includes shield-before-HP ordering, positive shield preservation, no incoming/break feedback, explicit Type7, Unknown/Bypass, original timer/cancel/leave, stale plans, single and mixed partial confirmation, original standalone/CD parity and retained DRK/WAR regressions. Actual native Hallowed input/immune HP/flytext acceptance is pending root integration; client unlock gates remain intact. Existing strict encounter incoming-reference readers still reject82/unknown attack applicability. A later live reference probe must explicitly review that protection context and attack envelope; this change does not loosen neutral guards.

Other invulnerability bypasses, exact retail flags, status applications attached to attacks, Superbolide HP semantics and six-job resurrection remain separate boundaries. This is not all-kit completion.
