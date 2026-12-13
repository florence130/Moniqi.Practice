# DSR timing and audiovisual audit

This is a bounded source/video comparison for the current DSR rehearsal implementation. It is not a whole-duty timing acceptance or a claim that the simulator and retail have been synchronized. Existing profiles remain separate; no source clock is silently substituted for a measured retail event clock.

## Current P1/P1.5 candidate, 2026-10-29

Codex owns these two independent Dragonsong blocks; Claude owns P2-P7 and shared Dragonsong files.
The final source is frozen in `Builds/P1Completion20261029/candidate2` (1,421 inputs,227 sealed outputs).
Build:0 errors,9 existing warnings. The exact four-fixture no-build regression passes **88/88, zero
skipped**, including P4.5 negative checks. [Verification](../../../Builds/P1Completion20261029/candidate2/verification.json)
reports no frozen-input/output mismatch or current P1 drift. See [current status](../../../Builds/P1Completion20261029/status.json).

The [new evidence record](../../../Builds/P1Completion20261029/evidence.json) retains175 relevant
ACT observations from the [public trigger test log](https://github.com/hintxiv/event-trigger/blob/master/testutils/testutils-samplelogs/src/main/resources/dsr_cropped.log),
bound to Git blob `eccf3ae6d208bfd42c956b78030f2634ae70d60d` and its SHA256. The P1.5 origin is
17:45:33.053 in that capture (director80000016, params00/14/00/00); Prison follows at3.604s.

Changes in this candidate:

- Haurchefant is at local(0,0), spear at(1,0), matching the packet coordinates rather than the former(2,0)/(3,0).
- Seven25315 pulses now carry visual recipients for the eight caught party members and Haurchefant.
  No new numerical damage model is inferred from captured post-defense amounts.
- At14.34s, status2193/param294 requests the shield-impact loop: StatusLoopVFX294 -> VFX1115 ->
  `c0501_shield_impact_stlp01x`. At19.02s, status2056/param295 requests the shield crack:
  StatusLoopVFX295 -> VFX1116 -> `c0501_shield_hibi_stlp01x`.
- At22.221s, the seventh hit triggers scripted death and removes the prior statuses, followed by
  observed death status2659/param2228. The ally becomes untargetable at24.23s. The existing28.08s
  retirement is retained; the framework's1.7s corpse fade starts26.38s. ACT retirement is28.279s;
  this is not a measured retail fade onset or a live pose check.
- ACT contains Haurchefant's “Look out!” and Zephirin's “Fall!”. The adjacent DSR CN NpcYell set
  matches13578 “危险！” and13579 “看招！”. P1 announces those texts through existing chat at10s/13.6s.
  Chat timestamps have one-second precision, and matching text is not an observed NpcYell packet
  ID. Native BattleTalk/voice routing remains open; the rescue success line is not used in P1.
- Torsion25304's first impact follows its release by.178s in both retained fights9 and13. Its
  P1 timing replaces the1s default, with a deliberate tear-contact latency test.

P1's prison boundary now uses88 periodic donut snapshots starting5.563s at.356s intervals, on a
dedicated helper. This replaces the P1 per-frame escape trigger and adds a test where a player returns
inside before the next pulse. The inner radius9 and default1s hit delay remain uncalibrated; the
donut outer radius70 comes from the Action sheet. A default-preserving base hook keeps P4.5's
continuous behavior. The wall timeline has no declared visible or audible resource cues.

Passing tests cover recipient/status/corpse lifecycle, dialogue clock/order, tear-contact latency,
the boundary excursion and resets immediately before/after sacrifice. The four-fixture selection
includes P4.5 negative regression. The [whole release comparison](../../../Builds/P1Completion20261029/candidate2/whole-p1-release-comparison.json)
matches188 reference groups with maximum absolute delta.065s, below.09s tolerance. It also enumerates
reference NPC action IDs absent from clean runs: only failure-dependent Torsion, covered separately. The last two axe autos and last
Holy are practice extensions beyond fight13's HP gate; Hallowing completion is conditional on a
missed interrupt. Neither is a matched event in that reference pull.

Self-review is **71/100**: mechanic logic26/30, timing23/25, presentation requests18/20, dialogue4/10,
live audiovisual acceptance0/15. See the [scored limitations](../../../Builds/P1Completion20261029/self-review.json).
Candidate1's87/87 and the previous presentation candidate4's82/82 are retained historical checkpoints.
The original P1-only locks, chain correction, separate cast/release/impact clocks, prison/captor/tethers
and32 seeds per block are included in the newly frozen and tested candidate2.

Still open: rendered sacrifice/body behavior, native subtitle and voice playback, live VFX/SFX
synchronization, some authored geometry, Mogu anti-knockback, and HP-gated whole-duty transitions.
No deployment or live client capture occurred. This is not complete P1 audiovisual acceptance.

## Whole-duty reference reconstruction, 2026-10-28

The user's latest instruction supersedes the earlier spot-repair workflow: review P1-P7 and every transition against text guides and instructional/clear footage before changing more isolated action offsets. The three research owners cover P1/P1.5/P2, P3/P4/rewind/rescue, and P5/P6/P7. Their research files live under `Builds/DsrFullTimeline20261028/`. This is a reference reconstruction, not a new accepted runtime candidate.

The [merged whole-duty reference](../../../Builds/DsrFullTimeline20261028/whole-duty-reference.json) combines three research sets containing 68 reference blocks, including overlapping transition reviews, and explicitly lists all eight natural edges between the nine internal phases. The [current implementation index](../../../Builds/DsrFullTimeline20261028/current-implementation-index.json) records all 354 literal/symbolic `AddSpec` checkpoints and 367 authored cactbot timeline rows. It retains exact input hashes. These counts exclude dynamic rule/scene events and do not measure implementation completeness. Cactbot's 500/1000/1500/etc. phase namespaces, conditional syncs and jumps are not a continuous retail clock. [Cross-source findings](../../../Builds/DsrFullTimeline20261028/cross-source-findings.json) separates concrete implementation defects from unresolved timing.

The Chinese [Mog guide](https://docs.qq.com/doc/DUnhlTUhLSG9qU2h1), [Tessan guide](https://www.youtube.com/watch?v=A-P1eXE18ko), [Momo clear](https://www.youtube.com/watch?v=KNEuMpgvwkY), retained English community guide, pinned observer and authored AsuMech/cactbot timelines are compared as different evidence types. Video review in this batch uses decoded sampled stills and contact sheets, with explicit sampling ranges in each reference file; it is not continuous playback, frame-exact measurement, or audio review. No event-level FFLogs export was obtained. The browser tool was unavailable, and Computer Use stopped because it could not identify the current URL reliably; no further browser input was issued.

| Finding | Consequence for reconstruction |
|---|---|
| P2 Strength second half currently creates three ground circles and eight towers in both the rule and native source scene; the guides and retained authored state define eight circles and six towers. Stack, leaps and shield charges are also collapsed into one nominal node. | Reconstruct the entire block: geometry, initial targets, tether takeover, warning lead, individual resolutions, tower eligibility, actor poses and teardown. Fixing only VFX offsets cannot make this mechanic correct. |
| P3 entry has a named `P3FinalChorus` checkpoint and a later `Raidwide + Reappear` label, but both have action ID zero and no entry-specific action dispatch. | A timeline label does not release the 26376 animation or 26377 raidwide. Reconstruct the full Nidhogg introduction, incoming hit, targetability and opening autos together. |
| Environment cues retain author absolute seconds while combat uses rebased phase/block clocks. P2 Strength/Sanctity/Ultimate End each differ; P6 second-breath layout remains at 134.85 although current second-breath cast starts at 148.9. | Map scene/environment events to the same explicit origin as their mechanic. A global offset is insufficient; source-relative arithmetic alone does not establish retail timing. |
| Natural progression immediately selects the incoming internal phase, but rescue already contains 19.9 seconds before targetability, P5 15.2, P6 17.0 and P7 52.1. | Missing rewind/camera/map/actor presentation must fill the correct existing downtime. Do not add a second transition delay merely because there is no dedicated transition state. |
| Sampled Momo footage shows two distinct clock sequences: eyes-to-rescue and successful rescue-to-P5. Current rescue environment has no layout/map chain. | Reconstruct both transitions, including outgoing actor retirement and incoming actor staging. Haurchefant's existing success action alone is not the second clock sequence. |
| P6-to-P7 shows eyes/Estinien, Resentment and bleed, human Thordan, Shockwave and bleed, eye convergence/ascent, transformation, Alternative End/whiteout, and grounded Dragon King. | The existing actor spawns and three visual raidwides are partial. 25587/29365/25588 have known pinned source contracts but unmeasured release/visual boundaries; native bleed identity/ticks and full aerial animation remain open. |
| Ordinary Boss auto presentation is only partially routed; the P2 three-node visual repair does not cover the full duty. | Establish phase-specific eligible windows, actual enmity targets, cleave recipients, animation and damage clocks. P7 Trinity is its own mechanic. |

Do not replace uncertain values by picking one guide: Mog's displayed 2% surrender and another guide's below-3% threshold may describe the same rounded HP boundary. Pure Heart also has differing advice/threshold descriptions. Retain uncertainty until the distinction is resolved. No combat numerics, Claude-owned files, deployment, or game operation were changed by this reference pass.

Integration review also checks findings against executable routing rather than names alone. For example, the P4 79.1 checkpoint has `P4SteepInRage` in its name/group but an empty component; it does not trigger the similarly named component failure branch. Do not report or fix an early enrage from a string match. P7 Trinity's pinned observer itself labels its tank/nearest-nontank approximation `TODO: improve`; this is not proof of the server's enmity/nearest-player selection contract.

## Earlier source-only review boundary, 2026-10-28

The user resumed DSR supplementation and verification on 2026-10-28. The review below separates current implementation from the historical 2026-10-27 source/video findings. No new footage was watched or audio listened to during this source-only review, and no actual-client capture, deployment or new testhost result is claimed here. The user's fast-mechanic and sound-before-VFX reports remain open.

The build owner's frozen candidate2 strict regression has1,249/1,251 passing cases, two failed protected progression expectations and no skips across121 fixtures; all28 focused P1/P2 cases pass. See **Final candidate2 regression boundary** and the retained **Candidate1 diagnostic boundary** in the [coverage document](implementation-coverage-20261026.md) for exact artifacts and endpoints. Numerical progression depends on reference combat behavior and a fixed1,800-second protected budget. Its phase clocks cannot serve as retail timing measurements, establish a P5 deadlock or close the user's audiovisual pacing report.

| Boundary | What current source establishes | What still needs synchronized evidence |
|---|---|---|
| P1 Pure Heart | PinnedDevelopment includes seven original 2E22/self 25315 pulses, with 13.56 birth, 15.37 first pulse and 1.07 interval rebased from the fixed author's sequence. Planar Prison and source Skyblind have explicit scene/rule paths. | Per-shot server/video clocks; full P1 sacrifice/body presentation; pulse VFX/SFX onset; last Skyblind/map-transition alignment. These are not P4 rescue clocks. See [spear](p1-pureheart-spear-provenance-20261027.json), [prison](p1-planar-prison-source-provenance-20261027.json) and [Skyblind](p1-skyblind-source-provenance-20261027.json). |
| P3 tower-to-tether sequence | PinnedSoulTether includes the two original ID84 sources, physical takeover and all three associated non-quiet counter-tower Geirskoguls. Counter lines retain author-relative 4.2-second bars and the current Soul-hit anchor, rather than copying source timestamps into phase time. | Continuous visible cast/tether/burst alignment and native audio/AE consumption. The older Soul provenance's missing-three-lines conclusion is superseded by `Rules/DsrCounterGeirskogul` and `DsrCounterGeirskogulScene`; [counter provenance](p3-counter-geirskogul-provenance-20261027.json) describes the later bounded implementation. |
| P4 eyes and rescue | Eye/soul/contact sources exist. Rescue 25367 uses actual Haurchefant, keeps it presentation-only across natural P5, and waits for observed 8772 presence then absence rather than an invented duration or event-speed-scaled timeout. | Eye permission pixels/periodic semantics, exact growth/contact presentation, rescue body/VFX/SFX alignment and numerical balance. Historical native source/status/8772 readback is narrower than rendered/audible acceptance. |
| P7 opening | `DsrP7TransitionScene` already owns the two eyes, Estinien, human Thordan and raidwide helper; early actions do not create a fallback Dragon King. Physical Dragon King is delayed to 52.1. | The three absorption actions 25587/29365/25588, aerial transformation and their action/visual/audio clocks remain incomplete. Opening owners must not be reported wholly absent or recreated from an outdated gap list. |

P1 Hyperdimensional Slash 25303/25582 helper-self targeting and P2 Mercy 25545 helper/cast/facing are the current candidate's focused source corrections. Their unchanged impact anchors and exact new test results belong to the build owner's candidate record. Correcting a source or target can repair a presentation request without establishing the visible effect's time or the sound's time. This document does not transfer historical passing counts to those edits.

For each compared mechanic, record cast start/end, source allocation and native readiness, ActionEffect/server hit, animation and visible VFX start/end, SFX onset, BGM change and both sides of the phase transition separately. Use an explicit common phase origin and actual playback speed. A guide chapter timestamp, decoded frame PTS, native request timestamp and server event timestamp are different observations; preserve that distinction when deriving an offset. [Current source coverage](implementation-coverage-20261026.md) and [remaining gaps](remaining-source-gaps-20261026.md) hold the implementation inventory.

## Historical source/video audit, 2026-10-27

The following measurements and result statements remain scoped to their retained original artifacts. They are not a fresh current-candidate timing or audiovisual acceptance.

## References actually checked

| Evidence | URL / retained material | What it supports | What it does not support |
|---|---|---|---|
| BossMod DSR implementation, pinned at `aa70fc3ef0e88a5c8136eca790f70334dfc3f476` | [ffxiv_bossmod](https://github.com/awgil/ffxiv_bossmod) and `Sources/DSR/DSW2/` | Original action IDs, cast windows, actor/source contracts, mechanic ordering represented by that observer | A server packet clock, all visual/audio onset offsets, or current 7.x numerical calibration |
| AsuMech DSR implementation, pinned at `901023c0e273910fa749fd49e262782fb8d38b6d` | [AsuMech](https://github.com/Asunnya/AsuMech); licensed source snapshots under `Sources/Encounters/DSR/asumech-environment-reference/` | A second authored implementation, its declared event ordering and source lifetimes | Retail proof where the author marks values unverified; its absolute practice timeline is not interchangeable with this simulator's phase clock |
| Momo Scholar POV full-clear candidate, 2022-05-13 | [YouTube](https://www.youtube.com/watch?v=KNEuMpgvwkY), original 1204 s/60 fps media and streams indexed in `Sources/Encounters/DSR/audiovisual-reference-candidates-20261027.json` | Uninterrupted cross-phase pacing where the footage was actually reviewed; P2 Broad Swing, P5 UI windows, P6 orb window and P7 sampled transition frames have dedicated retained measurements | It is one historical recording; full continuity was not independently certified across every frame, audio was not listened to, and a video timestamp is not the encounter's server clock |
| Tessan authored visual guide, 2022-11-13 | [YouTube](https://www.youtube.com/watch?v=A-P1eXE18ko), original 480p media and reviewed frame extracts indexed in the same candidate JSON | Mechanic responsibilities and visual cues, including P5 first-trio diagrams and later P7 guide coverage | Edited guide chapter timestamps are not combat timestamps; guide soundtrack is replaced and cannot validate retail SFX/BGM |
| Momo video's paired FFLogs report | [FFLogs report 4tm6PjWzHBLxFgYn, fight 3](https://www.fflogs.com/reports/4tm6PjWzHBLxFgYn#fight=3&type=damage-done) | It is the report linked by the original video description | Not available to this audit: direct fetch returned HTTP 403. No event times or actor IDs were imported or inferred |
| Existing public FFLogs DOM observation | [FFLogs report 2WvkQ6CcBxZqyA3L, fight 10](https://www.fflogs.com/reports/2WvkQ6CcBxZqyA3L?fight=10&type=damage-taken&view=events), `Sources/Combat/FFLogs/report-2WvkQ6CcBxZqyA3L-fight10-dom-observations.json` | Previously inspected HP/resource UI rows | It lacks the relevant ability timeline and is not proven to correspond to either video. Direct fetch also returned HTTP 403 during this audit |

## Findings that constrain source changes

### P2 Broad Swing

The pinned observer exposes the actual 25536/25537 cast branch and three 25538 helper cones. The original clear's 60 fps source frames show a three-sweep visual sequence around 185.8, 186.8 and 187.8 s. Those arcs support approximately one-second visual separation, not an exact action-effect timestamp. The authored guide shows the mechanic but is edited. The local FFLogs DOM contains no 25538 events.

The isolated and integrated PinnedDevelopment implementation now freezes the cast-facing once and places the three cones at cast-end +0.8/+1.8/+2.8 s, while keeping the existing third-hit anchor. Both 25536/25537 branches, Legacy timing, source identity, hitsets and cleanup are covered by the integrated 120/120 run in `Builds/DsrBroadSwingIntegrationRetry20261027/results/broad-integration.trx` (SHA-256 `AE1CA9BA576B54B40EA90B1C028EAD4D326BBF6CB8D721FF87935A742423BC67`). This is a bounded practice correction, not full visual/audio calibration. Do not move the .8 first hit to match the first sampled arc: visible VFX may lead the underlying hit.

Detailed source and frame hashes: `Sources/Encounters/DSR/p2-broad-swing-source-provenance-20261027.json` and `Builds/DsrP2BroadResearch20261027/root-reference-review.json`.

### P5 first-trio Thunderstruck

The original Momo POV shows the native pink 2833 icon on the two reviewed recipient rows for approximately 14.9–15.1 s at 0.1001 s sampling. The current PinnedFirstTrio profile applies it at the 53.7 s practice node and removes it at the existing 68.6 s burst (14.9 s). The DNC and NIN display boundaries are offset in the retained manual review; they do not establish simultaneous application, exact server gain/expiry, or a common absolute phase origin. The coarse cast-bar sample and `44.2 -> 53.7` logical interval are not the same pair of UI events.

Therefore no timing edit is justified from these data. In particular, do not change 53.7/68.6 or the shared 0.3 s request offset to force the UI bracket to a server event. Revisit only with accessible paired FFLogs event data or a synchronized actual-client/reference capture. Exact frame/source details are in `Sources/Encounters/DSR/p5-thunder-video-window-20261027.json` and `Sources/Encounters/DSR/p5-wrath-source-scene-provenance-20261027.json`.

### P6 Wroth orbs and crosses

In the original clear, first-wave orange orb birth columns are absent at 732.415017 s and present by 732.515117 s; recognizable spheres are visible by 732.915517 s. The first cross flash is absent at 744.310233 s and present by 744.410333 s. This bounds the visible birth-to-cross interval to roughly 11.795–11.995 s in that recording. It does not reveal the action/source request time, phase origin, model-arrival latency, exact server hit, subsequent wave timing, or sound. Tessan's guide corroborates the responsibility sequence, not its absolute timing. The paired FFLogs remains inaccessible.

The existing development source prewarms the nine 33B6 orb bodies roughly twelve seconds before the fixed cross hits instead of creating them only at the five-second cast preparation. No extra rule hazard or action is added. This already addresses the directly evidenced missing reading window; do not replace the source-relative rehearsal mapping with a presumed absolute retail clock. Provenance: `Sources/Encounters/DSR/p6-wroth-orb-arrival-provenance-20261027.json`.

### P7 transition

The Momo full-clear samples show two eyes by 851.00015 s, human Thordan visibly arriving at 864.01315 s, an unidentified expanding white ring at 887.503283 s, an empty central ground sample at 896 s, and the grounded Dragon King with damage visible at 897.012783–898.013783 s. These are isolated frame observations, not exact first/last visibility or event timestamps. The ring is not independently identified as 29752; the aerial entity's identity and eye-absorption action clocks remain unresolved. The Tessan guide begins P7 after the transformation and cannot fill that gap. The phase-linked FFLogs report was not fetched.

Current practice anchors retain 6.5 s eye/Estinien, 19.5 s human Thordan, 43.0 s for the sampled ring alignment, and 52.1 s for the existing grounded targetability. Since the video establishes neither phase zero nor exact source actions, no retiming is justified. The distinct absorption actions 25587/29365/25588 and aerial transformation remain explicitly incomplete; a UI/request trace is not evidence of playback. See `Sources/Encounters/DSR/p7-transition-owners-provenance-20261027.json`.

## Audit result and required follow-up

The 2026-10-27 video samples did not support an additional absolute timeline change. Broad Swing's source-level practice correction had scoped integrated regression evidence; the P5 status display window and P6/P7 sampled visuals bounded rehearsal behavior but did not calibrate server clocks or audiovisual offsets. Subsequent source-contract corrections require their own candidate verification. The user-reported too-fast mechanics and early-sound/late-VFX defects remain open rather than being “fixed” with a global delay.

For a real cadence comparison, obtain the paired full-event FFLogs export (including its exact query and fight metadata), manually inspect continuous original-speed guide/clear segments for each phase and both sides of each transition, and capture the same event sequence in the simulator. Record separate clocks for cast start/end, ActionEffect, animation/VFX start and end, SFX, BGM, and transition. The current materials do not establish audio timing; no audio acceptance is claimed. Do not reuse actor IDs across different reports or treat observer timeline rows/native requests as actual playback.

### P7 decoder recovery follow-up

The bundled ffmpeg 7.1 decoder successfully decoded sequentially from file start without input seek. A select-before-showinfo pass retains 3,596 original decoded frames in 845–905 s in Builds/DsrP7TransitionResearch20261027/native-845-905-showinfo.log. The prior failed input-seek attempt remains recorded and unused. Separate 10 fps and 2 fps outputs are resampling grids; their PTS must not be called original-frame PTS. Reviewed 2 fps grid frames 103–107 show empty central floor at 896.0/896.5, flash/target bar/damage at 897.0/897.5, and grounded dragon at 898.0. This closes the decoder availability gap, but does not identify exact first native visibility, phase zero, server targetability or absorption action clocks. No runtime timing was changed. Exact commands, stream identity and hashes are retained in Builds/DsrP7TransitionResearch20261027/sequential-decode-evidence-20261027.json.

### P1 Holy Bladedance source target correction

Pinned DSW1Enums declares 25299 as Helper-to-self for the six post-bash cones. The adapter previously used MT as native animation target through its rule target slot. P1 now self-targets the actual helper while preserving six nominal impact clocks, cone facing and actual hit recipients. Focused fake-native and adjacent tests pass 21/21; this validates request identity, not rendered animation/audio timing. See Sources/Encounters/DSR/p1-bladedance-self-target-provenance-20261027.json.

### P7 native-frame target-bar boundary

A second sequential pass retains 84 original frames from 896–897.4 s, with no fps filter and original 1/60000 PTS. Full-resolution review bounds the first Dragon-king Thordan target HP bar in that uninterrupted window between native PTS 53804751 (896.745850 s, absent) and 53805752 (896.762533 s, present). This is a UI visibility boundary; the model is still obscured and it does not establish server targetability, ActionEffect or phase zero. The circular ground target marker is separately visible by native PTS 53806753 (896.779217 s). All 84 frames were reviewed in an indexed contact sheet, with selected full-resolution frames retained and hashed. Runtime anchors remain unchanged. See Sources/Encounters/DSR/p7-native-targetbar-boundary-20261027.json for exact command, source identity, original PTS and hashes.

### Pinned source action coverage audit

A bounded audit compares selected omitted/weakly routed action IDs from pinned DSW1/DSW2 enums against numeric references in Native/Runtime/AnoMech/Scenarios/Dsr. The structured result is Sources/Encounters/DSR/action-coverage-audit-20261027.json. It records source contracts, whether runtime has any numeric reference, and disposition. The audit deliberately does not equate numeric presence with correct ownership or playback. 25579 remains a candidate visual-only helper action but no pinned state linkage authorizes scheduling it; 25587/29365/25588 remain unresolved P7 transition actions. No runtime change was made.

### Coverage-audit methodology correction

The action coverage audit now labels its lexical result as LiteralNumericReference; a false result is not an omission claim. Computed ranges, symbolic constants, data tables and shared scene routing require targeted review. In particular, 25559/25560/25561 are implemented through DsrHeavyImpactScene.Update/TrySource (25558+i and range 25558..25562), DsrEncounter.PrepareRings (25557+ring) and the P5 death scene's computed ring path. Their corrected disposition is implemented via computed Heavy Impact ring range. All other rows are unresolved pending routing/ownership review rather than being called omitted solely from lexical absence.

### HeavyImpactHit3 full routing audit

Action25560 is confirmed implemented through computed routing, rather than being an omission. DsrEncounter.PrepareRings uses the actual expression25557+ring (ring3), with outer18/inner12 and the existing event clock; the earlier prose expression25558+wave was an inaccurate symbol description and is corrected by this audit. P2 retains exact hazard identity and one shared233C source; P5 binds the same computed range to its own shared ringSource using matching event times. Owner-null guards suppress fallback after source failure, and strict phase/run teardown retires owners. The full route, current source hashes and existing94/94validation provenance are in Sources/Encounters/DSR/action-25560-routing-audit-20261027.json. This documentation batch changes no runtime and makes no fresh native playback or test-run claim.
