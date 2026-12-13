# Confirmed friendly links and SGE secondary healing

The current-CN friendly-link adapter binds Kardia24285 to the actual selected owned self/party actor. It reuses the pinned source's `makeSGESpell` KARDION Potency, Soteria modifier/stack consumption, source crit normalization, cooldowns and application scheduler. There is no new SGE C# healing formula or cooldown handler. BLU remains excluded.

## Source and version boundary

`Rules/cn-2026.10.06/friendly-links.json` identifies source KARDIA/KARDION and native2604/2605. Installed CN action24285 explicitly selects self or one party member;24294 supplies four15-second Soteria stacks and its1.7 multiplier. The full macro evidence is retained in `cn-all-jobs-linked-actions-v2.json`. Source commit is `a880ff8721bc1f159bbadb1b8276b428f72a6fd7`; the checkout was not edited.

Owned sessions remove the source's abstract default Kardia. The original selection application at0.62 seconds emits a typed event carrying an immutable input/selection identity. Only its successful native response/HP confirmation can install the paired permanent caster/recipient statuses and confirm that binding. Preparing, cancelling, failing confirmation or merely acknowledging a different action cannot install a link. Standalone source sessions retain their original default and callbacks.

The version profile selects the current confirmed link at the original healing application callback. Original Soteria/modifier snapshots remain at the source's confirmation point. A confirmed switch never replays the old selection; death, despawn, entity reuse, source disposal and removed link statuses retire the actual instance. There is no first-party-member or untargeted-self fallback. This switch-edge behavior is an explicit reference contract, not live-client timing acceptance.

Kardion recipients are checked against the installed link action's30m range, rather than the triggering spell's25m range. This is a reviewed metadata-based reference scope; the exact retail secondary-heal distance/switch edges have not been measured. The binding may remain while its recipient is outside healing range.

## Successful hostile application differs from acknowledgement

`CombatJobHostileApplication` retains the origin, action, exact target, direct/status category, outcome, native sequence, application time and successfully delivered status identity where available. Direct damage must pass existing encounter admission and native HP confirmation/readback. A zero-direct DoT must additionally deliver the actual original caster-owned native DoT status before it can authorize linked recovery. Source declarations or `confirmedInputs` alone are insufficient.

Denied/unresolved targets do not trigger Kardia. An area spell with at least one successful target triggers the original single secondary Potency once. Periodic ticks do not generate extra Kardia. Original denied/unresolved DoT applications cannot be silently planted or ticked when a later policy changes to allowed. The original source still owns Soteria consumption; no speculative rollback rule was added.

The three source/native Eukrasian Dosis status IDs2614/2615/2616 now have explicit reviewed index mappings. Actual CN rows use `均衡注药II/III`, whereas the source labels contain spaces. This repairs the specific verified identities without enabling other ambiguous mappings. Their native row names/descriptions and numeric IDs are retained in `cn-job-bridge-data-v5.json` and agree with pinned SGE resource data.

Unrestricted ordinary DoTs with other still-unmapped native status identities retain their previous source-driven behavior. They remain `pending-status` in this new evidence ledger and are not represented as successfully delivered status applications. This batch changes no encounter policy or shield conflict handling.

## Delivery and acceptance

The generic link transport owns the exact caster/recipient status pair. Switching or disposal removes only that source's registered pair and preserves another caster's same status. The root Control adapter selects an eligible real party tank for ordinary NPC Kardia preparation, and resolves an actual selected self/party target for player input. It does not invent an ally or self fallback.

The triggering spell and its source secondary-heal event use the existing native effect delivery path. Only one delivery carries the actual player's input SourceSequence; duplicate completion cannot answer it again. A distinct retail Kardia helper animation/packet has not been established, and live secondary-heal VFX acceptance remains pending. Amounts retain the existing source-normalized reference numerical label.

Philosophia/Eudaimonia is level100. Its source callback is present, but actual Eudaimonia recipient projection and native100 numerical support are not delivered here. It cannot execute through the current90 native profile. The source catalog contains15 damaging SGE spell definitions including upgrades that use the Kardia path; these are not15 simultaneous skills or15 independently validated live actions.

## Verification

- Native related75/75: `Builds/AllJobsFriendlyLinks20261026/results/friendly-links-shared.trx` (new binding/link fixtures, original bridge/admission and combo fixtures).
- Two final owned-nonparty/source-recreation edge checks passed in `friendly-links-lifecycle-edges.trx`.
- Original source428/428: `Builds/AllJobsFriendlyLinks20261026/Builds/JobMechanisms/engine-tests.json`.
- Separate45 source checks: `results/source-friendly-links.json`, reproduced by `check-source.cjs` in the same folder.

The actual-source native fixtures cover selected-recipient healing, explicit self, original Soteria four-stack multiplier, range, cancellation/partial confirmation, exact permanent status ownership, death/disposal/recreation, denied and unresolved hits, mixed area targets, successful zero-direct DoT delivery, no per-tick heal, sticky original denial, and one player request acknowledgement. They use FakeGame/native interfaces and do not certify real-client VFX or retail numerical calibration.

Bundle: `F73328C779EAF0E6208AB3B034A439FD0E5DDB5D464324FF031BC13C2A02AAC9`.

## Subsequent native acceptance

Package27 exercised an actual NPC SGE link from caster285212163 to tank285212161, with native2604/2605 attributed to that caster. Original PhlegmaIII24313 produced applied damage receipt8 (19156), followed by linked healing receipt9 (nominal3628; full HP84760 remained84760). Evidence: `Evidence/native-online/npc-kardia-20261026T0751531794841Z`. A separate native player Kardia24285 input used SourceSequence1, with native used/handled1 and the exact self pair: `Evidence/native-online/player-support-20261026T0753149336751Z`. Both runs restored and left cleanly. This accepts actual identity and source/native delivery; it does not establish injured-HP recovery, helper animation or retail numerical calibration.
