# Native gaze presentation evidence

The rule now accepts explicit `GazeEyeIndex` (0..7, default 4 south as a practice preset) and uses radius 40 in local X/Z. These correspond to ManagedSG 76 indices 0..7 / instances 8600159..8600166 in `layout-assets.json`, global centre (100,100), height 6.5. Selection distribution is not recovered.

`DsrEnvironmentPresentation.Plan` supplies index, local position and nominal timing: P2 101.7→111.1 seconds (resolve minus BossMod activation delay 9.4); P5 111.6→135.2 seconds (existing Active/resolve events; BossMod delay 23.5 versus nominal state sum 23.6). These are observer-derived training times, not captured packet timestamps.

Original source: `Sources/DSR/DSW2/DragonsGaze.cs`, `P2SanctityOfTheWard1.cs`, `P5DeathOfTheHeavens.cs` at BossMod aa70fc3ef0e88a5c8136eca790f70334dfc3f476. The observed show state is 0x00020001. SGB `sgbg_r1fz_a2_gimk2.sgb` declares show/action/hide timelines, but declarations alone do not establish MapEffect action/hide masks.

The helper is wired into DsrScenario and permits one-shot show through `world.Map.AddEffect`, only during the preview window. The initial asset-derived animated hide 0x00400020 reached native slot4 and removed the eye mesh, but delayed readbacks retained drawn `b2418eyen_h1.avfx`. That candidate did not complete cleanup. Evidence: `Evidence/control-v2/native-full-flow-20261025T0336058534074Z/native-presentation-48.jsonl` and `49.jsonl`.

`TryClear(addEffect)` now uses asset-derived static resting hide 0x00040004 for the saved shown index. State bit4 and timeline bit4 both select SubId3 eye_hide. Its track for the same VFX14 uses C019 at frame0, whereas SubId7/8 use C059; those payload meanings remain unknown. See `eye-timeline-tracks.json` for exact offsets and bytes. This is a simulator command derived from its own asset, not a claimed original server packet. NativeValidated remains false until actual visual validation. No action timeline or baseline snapshot mask is guessed.

One helper lives per scenario. Resolve and natural phase transitions clear it; ScenarioSession invokes the default-compatible OnRunEnd hook before clearing events/actors on jump, restart and leave. A queued MapController effect is not a native delivery or pixel receipt. Tests include all four lifecycle paths in addition to cardinal positions, both preview windows, duplicate suppression, clear idempotency and changed-index restart. Current merged test evidence is `Builds/DsrFinalMergedValidation/results/final-merged.trx`.

## Delayed cleanup audit

Subsequent integrated validation: `Evidence/control-v2/native-full-flow-20261025T0344172372259Z/native-presentation-42.jsonl` has slot4 state0 without eye mesh/VFX; 43..48 have state1 with the eye BgPart and drawn b2418eyen_h1.avfx; 49..51 have state4 with both absent from active renderable children. Delayed model/VFX cleanup now passes engine readback. Current/active weather both2. This is not pixel or user visual acceptance; NativeValidated remains false. The driver restored inn990, original pose/HP57168, speed1 and invincibilityfalse without relogging. The audit below describes the earlier failure and source-based correction.

The delayed native run `native-full-flow-20261025T0336058534074Z` shows that state32/mask64 removes the eye mesh but does not yet prove VFX cleanup. Do not mark complete native cleanup validated.

`eye-sgb-raw.json` is a fresh guarded disk extraction, same SHA2564C6B398A2E4476D9E85BD2FD6155976C2C49FA75EC6ECF0D1CF80827B26314DC. `eye-timeline-tracks.json` follows the SGB actor-instance mapping, embedded TMLB chunk count, TMAC→TMTR→entry ID references. Reference for the offset-array convention is the existing original VFXEditor TmbReader.ReadOffsetTimeline (chunk start+8+relative), Tmac.PickTracks and Tmtr.PickEntries in Tools/vendor/VFX-source. These identify tracks; unknown entry payload flags remain raw.

SubId3 eye_hide maps C019 frame0 to BG instance1, lights2/16, and VFX14 (`b2418eyen_h1.avfx`). SubId7 eye_hide has C019 frame0 for the same mesh/lights but uses C059 frame0 for VFX14. SubId8 hide_anim uses C059 frame15 on VFX14. These are structurally different effects on the exact lingering VFX. The source-backed alternative to test is state4/mask4 (`0x00040004`), executing the separately declared SubId3 static eye_hide while retaining it as resting state. It is a candidate, not native validated. State4/mask0 would only store state under the current API, so it is not equivalent to explicitly executing that timeline. No runtime was changed by this audit.
