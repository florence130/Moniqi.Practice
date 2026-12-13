# Paladin magic additional recovery

Six missing400-potency self-recovery payloads now use the existing shared damage/recovery executor. Original source skill conditions, cooldowns, MP, Divine Might/Requiescat effects, Confiteor tracker and application timing remain unchanged. The pinned checkout is untouched and standalone source mode retains its original behavior.

| Source action | Native action | Self-recovery gate |
| --- | ---: | --- |
| HOLY_SPIRIT | 7384 | Divine Magic Mastery II,84+ |
| HOLY_CIRCLE | 16458 | Divine Magic Mastery II,84+ |
| CONFITEOR | 16459 | Divine Magic Mastery II,84+, and original Confiteor Ready |
| BLADE_OF_FAITH | 25748 | Original90 unlock and Confiteor tracker |
| BLADE_OF_TRUTH | 25749 | Original90 unlock and Faith tracker |
| BLADE_OF_VALOR | 25750 | Original90 unlock and Truth tracker |

Actual installed CN `cn-all-jobs-linked-actions-v2.json` contains400 additional self recovery in all six descriptions. For the first three, the macro explicitly gates it at84. Newly exported `cn-pld-traits-20261026.json` confirms Trait414 at84 and its three-action400 recovery description. The last three native descriptions state their original combo conditions and400 recovery. No unsupported quest/unlock changes are made.

`Rules/cn-2026.10.06/combo-barriers.json` adds versioned `source-confirm` entries. The existing GNB/WAR/DRK entries retain the original `combo` trigger, including their existing on-denied behavior. Barrier Revision1 is unchanged; the additional non-shield payloads have `HealingPayloadRevision=2`. No older shield rule was weakened or removed.

The original confirmation constructs one source `Potency` for healing, preserving original source healing modifiers, tincture context and the existing frozen critical adapter. It attaches that result to the original damage event rather than scheduling a second cast or performing potency/CD arithmetic in C#. Damage still uses each source-generated target amount and original area falloff. The shared executor emits one native response containing the eligible hostile recipients and at most one self-heal target, confirms each hostile result in order, then confirms the single recovery. A16-hostile roster plus one recovery target fits the existing native ActionEffect32 interface. Later completion cannot replay the action or the player's SourceSequence.

Each hostile target keeps its own original admission outcome and successful-application receipt. At least one actual allowed native application is required for the new PLD recovery. A partly denied area can recover once after the allowed targets confirm; denied/unresolved targets receive their unchanged blocked responses. Entirely denied/unresolved input is acknowledged once but has no invented self recovery. `CompositeHealingReason` explicitly reports that unsupported edge. This is a conservative owned version contract; the CN description alone does not establish retail whiff or all-denied recovery. No encounter policy is broadened.

Invalid/departed recipients are filtered through the existing native ownership/range checks. Damage-confirmation failure stops before HP recovery and never replays. If every frozen target disappears, the pre-existing all-cancelled acknowledgement limitation remains; it is distinct from acknowledged damage denial and is not claimed fixed here.

Shared native fixtures cover all six original action/chain paths, mixed area admission, original60% splash reduction, one recovery for multiple targets, full bounded roster, two actual local-player sequence cases, cancellation and partial confirmation. Source checks cover the original80/90 caps, installed84 trait evidence and unchanged standalone behavior. The engine supports70/80/90/100 profiles; no arbitrary84 native numerical profile was invented to test the trait boundary.

Physical-job/magic normalization, retail critical calibration and actual native presentation remain reference/unvalidated. Clemency3541 remains separate: its selected-friendly recovery and dependent half self-recovery are not implemented by these six offensive spells. Detailed verification and frozen inputs are in `Builds/AllJobsPldMagic20261026/handoff.md`.

Package31 native audit `Evidence/native-online/phase-readback-P1Knights-20261026T0859317000192Z/pld-chain-native-audit.json` observed actual PLD caster285212162 with hostile delivery and self-healing receipts for7384/16459/25748/25749/25750. Holy Circle16458 was not selected by the ordinary single-target NPC rotation and remains native-pending. These were full-HP overheals under the protected1x run, with normal original SCH28/settings restoration. They do not establish injured HP, pixels, numerical calibration or an additional manual player sequence acceptance.
