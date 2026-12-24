# Party resurrection in practice combat

## Scope (2026-12-17 JST)

`cn-2026.10.06-party-resurrection-v2` governs the six spell paths below in owned combat. The shared adapter uses the original job callbacks for casting, completion, cost and application. Swiftcast, Thin Air and Dualcast use their existing rules. Standalone upstream behavior and permanent character state are unchanged.

[DEPRECATED] The `cn-2026.10.06-owned-npc-resurrection-reference-v1` profile used immediate NPC acceptance, no player offer and cancellation of protection on an accepted action. `Builds/SourceResurrection20261027` documents only that historical profile.

## Source rules and evidence

The upstream commit is `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`. Installed CN `2026.10.06.0000.0000` Action rows expose `DeadTargetBehaviour=1` on the five distinct action IDs. See `cn-resurrection-full-fields.json`, `cn-resurrection-statuses.json` and `Rules/cn-2026.10.06/resurrection.json`.


| Job | Source key / action | Original cast | Original MP | Application delay |
| --- | --- | --- | --- | --- |
| WHM | RAISE / 125 | 8s | 2400 | 1.16s |
| SCH | RESURRECTION / 173 | 8s | 2400 | .98s |
| SMN | RESURRECTION / 173 | 8s | 2400 | 1.11s |
| AST | ASCEND / 3603 | 8s | 2400 | 1.07s |
| SGE | EGEIRO / 24287 | 8s | 2400 | .58s |
| RDM | VERRAISE / 7523 | 10s | 2400 | .81s |

The [4.0 notes](https://na.finalfantasyxiv.com/lodestone/topics/detail/8937c86379b2124393409732025dac57f23839bc) document attribute penalties and duration. The [White Mage guide](https://na.finalfantasyxiv.com/jobguide/whitemage/) describes weakened revival. The [community reference](https://www.thebalanceffxiv.com/jobs/healers/white-mage/basic-guide/) discusses protection and exceptions. The movement-only action lock is a project requirement. The offer duration, rise delay, restored fractions, penalty escalation and pet inheritance are practice parameters pending direct calibration.

## Delivery and confirmation

1. Bind the cast to a dead party member, the exact death revision, native death mode, status ownership and current maximum HP and MP. A second cast cannot replace a pending offer. A late or uncertain response cannot replay the input or substitute a target.
2. At application, capture the caster position. Show the recipient a Chinese prompt with the caster job, spell name, remaining time and accept or decline controls. A player must explicitly accept within 60 seconds. Party NPCs accept automatically. A decline or timeout leaves the recipient dead and suppresses automatic retries for that death. A player can still cast another raise manually.
3. The world clock starts a separate 2.5 second delay on acceptance. Recheck the target before changing life state. Restore 20% of current maximum HP and MP at the captured location and emit the spell revival cue once. The wipe and limit break paths retain their separate recovery rules.
4. Share the confirmed life revision, MP and attribute windows between combat bindings. The original response owns the action sequence. Refused, expired or superseded offers produce no successful resurrection receipt.

The existing DSR and FRU White Mage and Scholar controllers may offer a raise to a dead local player or human room member. They coordinate one cast or offer at a time. They reserve Swiftcast for the selected death when available. A long cast requires a stationary sample and enough time before planned movement. Multiplayer offers identify the recipient, seat, pull and invitation. The recipient sends one choice. Replayed revival updates the local life revision without issuing another native revive or writing a full heal. The host supplies HP, MP and status 418. Later status snapshots cannot extend its expiry.

## Presentation (2026-12-17 JST)

The spell release uses the fallen recipient as the animation target and impact position. The single action packet carries the original marker and target-side status 148 for feedback. This cue does not apply a persistent status to the body. The destination for recovery remains the caster position captured at application. The client release timelines are 454 (WHM), 518 (SCH and SMN), 3866 (AST), 5167 (RDM) and 8301 (SGE).

Only the accepting player sees the plugin fade. It begins one second before scheduled recovery, reaches black over 480 ms and clears over 280 ms once the player is alive. Life cleanup, loss of the room connection or a 4.5 second wall-clock limit removes the overlay. These timings are practice settings pending frame comparison. After restoration succeeds, the authority plays timeline 77 (`normal/revive`) once through the shared actor playback path. The installed client supplies the rise animation, effects and sound cue. Declining or expiring an offer does not trigger the fade or rise.

## Recovery and protection

- Weakness (43) lasts 100 seconds and reduces STR, DEX, INT and MND by 25%. Death under either penalty selects Brink of Death (44) at 50%. Vitality and maximum HP are preserved. Attribute snapshots apply to damage, healing and supported pet calculations. Existing periodic snapshots keep their original source time. Once Transcendent expires, a tank can activate death protection during Weakness. The two effects retain separate identities and expiry times on the same character and run.
- 2026-12-22 JST · [DEPRECATED] Applying Weakness to the already grouped i735 total could disagree with the pet owner by one point. The recorded DRK, MCH and SMN profiles apply the primary penalty to base and gear first, round down, then reapply the matching party percentage and round down again. For DRK the recorded 4,902 becomes 3,676 at 75% and 3,859 with five roles. The previous order produced 3,860 and stopped Living Shadow settlement. The owner, physical weapon and medicine use the same weakened primary. The pet still excludes the party bonus and inherits only the allowed medicine delta. SMN swings continue to use STR.
- Transcendent (418) lasts five seconds from recovery. Movement remains available. Manual skills, queued skills, automatic attacks, AI, Sprint and limit breaks are blocked. Pressing an action cannot cancel the protection or schedule a deferred attack. Ordinary eligible damage is prevented before shields and reactions. Explicit bypass mechanics keep their damage behavior.
- The current life and run own the prompt, pending decision and status lifetime. Death, departure and reset retire their associated state. Only the matching owned source may resume its combat model.

## Verification scope

See [the development handoff](../DEVELOPMENT-HANDOFF.md#manual-combat-development-checks) for version-specific results. Fake-native checks cannot establish native animation timing, prompt visibility, room latency or end-to-end recovery under live encounter conditions.
