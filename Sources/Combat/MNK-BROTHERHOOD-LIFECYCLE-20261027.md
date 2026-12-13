# Owned MNK Brotherhood lifecycle continuation

Scope: owned native70/80/90 only. No death reset, client deployment or source100 semantic correction.

## Evidence and independent statuses

Installed CN Action7396 grants attack status and Meditative Brotherhood for20s, with chakra capacity10. CN Status1182 is the chakra reaction status;1185 is the independent attack bonus. Pinned BossMod commit `11867936fd87cfe38728deeb4f987a3a249584c4` explicitly maps MeditativeBrotherhood1182 and Brotherhood1185, resolving the raw same-name1182/2173 ambiguity only in the owned profile's cloned metadata. The pinned MNK source explicitly restores capacity5 and clamps excess chakra at expiry, and explicitly notes its missing early-click-off handling. The new profile retains the same capacity/clamp operation and20s source application boundary.

The implementation restores capacity on confirmed loss of the original owned self Meditative status1182. Loss of attack-only1185 does not prove the independent chakra status ended and does not cancel it. This distinction avoids treating two same-action statuses as a single lifetime. Shield-only Earth eligibility and all job death reset contracts remain outside this change.

## Exact native/source lifetime

The transport checks the confirmed party grant's original sequence/revision and exact SimStatus object on the owned self recipient. It requires matching provider and native status readback. An absent inactive original status plus absent native same-provider status establishes loss. A replacement instance, conflicting readback or unavailable owner cannot authorize retirement.

Before another input, source advance or confirmed party-action reaction, the bridge observes that lifetime. The engine retirement accepts only the currently captured Meditative grant sequence/revision; duplicates and stale requests cannot retire a newer grant. It consumes the self Meditative resource, restores capacity5 while preserving values at or below5 and clamps overflow. This also stops the self guaranteed chakra rule. The attack buff remains independent.

CN Action7396 explicitly applies Meditative to self and surrounding party members for20s. CN Status1182 says the recipient's weaponskill/spell hit can grant chakra to the monk who applied the status, and permits status-off. Therefore self status loss cannot cancel a different recipient's status. Pinned MNK.ts:154–170 uses the self resource for an approximate party generation model; that approximation is not evidence for linked recipient lifetimes. The bridge preserves the original party projection with its frozen sequence/revision/recipients and authored end, independently of the consumed self resource. Remaining duration is always authored end minus current source clock. Existing exact original-status tracking prevents removed or replaced recipients from being regranted.

Every owned party receipt checks the actual caster's original1182 instance, provider, grant sequence/revision and native readback. A still-active recipient may generate chakra after self loss, with capacity5. A lost, never-projected, outside-radius or unavailable recipient cannot react; replacement or conflicting native readback fails closed. The authored20s party grant metadata is immutable.

The owned source application uses a generation guard around its natural expiry callback. Early retirement invalidates that callback; a later application advances the generation again. Original unowned/native100 sessions continue through the original callback. The120s cooldown normally prevents applications overlapping the20s window; stale-grant tests exercise the actual later legal application rather than resetting cooldowns to manufacture overlap.

## Validation

Focused fixtures: new `CombatMnkBrotherhoodProfileTests` and added Brotherhood cases in `CombatMantraTests`. They cover natural expiry, native early loss, overflow clamp versus five-preservation, same-ID replacement refusal, stale retirement versus later grant, native70/80/90 and original90/100 isolation. The final frozen combined run passed146/146 with zero failures/skips, including25 Mantra/Earth/Brotherhood integration cases and7 Brotherhood profile cases. The repaired profile class separately passed7/7 before final combined confirmation. Exact artifacts and history: `Builds/MnkBrotherhoodBloodbath20261027/handoff.md`.

The independent-recipient combined run retained an initial below-five fixture failure (expected0, actual5): the fixture attempted the combat-only chakra spender without first entering combat. The corrected fixture lands a legal Bootshine before Brotherhood and asserts acceptance of every input, then verifies the spender reaches0 before retirement. This was a fixture correction; the production candidate did not change. The original failed run remains retained by the root validation record.

Remaining limits: native clipping/timing, exact client click-off availability and retail capacity readback remain later client acceptance. A source import or successful capacity fixture does not complete the entire MNK kit.
