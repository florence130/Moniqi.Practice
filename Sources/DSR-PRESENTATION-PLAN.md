# DSR presentation: long task (Claude, from 2026-10-30)

User assignment (2026-10-30): working on its own, bring the whole duty, P1 through P7, up to retail
presentation. That means the missing sound, actions, animations and effects (for example the Planar
Prison circle in P1.5/P4.5, which had only its damage), plus testing. The user wants it pushed
forward without waiting on them.

Codex works on all-job damage numbers in DSR in parallel (it averages dozens of logs and back-solves
formulas). To avoid conflicts, this task does not edit:
- player job kits;
- `Core/Combat/**`;
- damage formulas or the damage values in `DragonsongActions.cs`.

Before every deploy, check the installed hash against the receipt. Never deploy over a build that
the receipt doesn't explain.

## Method, per phase

1. **Retail reference.** Get the phase's moments from the three FFLogs kills (`Sources/DSR/FFLogs`):
   casts, statuses, tethers, head markers, targetability. Map them to the clear videos
   (`Tools/video`; video 2 has P5 0 at 477.75s; the other phases are anchored the same way, on a cast
   bar). Then cut retail frames and audio around each moment. Add moeshen's page for that part.
   **Never judge from one video (user, 2026-11-03).** Each finding cross-checks all four sources:
   - skill data: the CN Action sheet (lum `act`: cast type, range, omen, AnimationEnd and its TMB
     nodes) and the BossMod modules in `Sources/DSR/DSW1` and `DSW2`;
   - both clear videos;
   - the guides: Mogu frames (`Sources/DSR/Mogu`) and moeshen;
   - the three FFLogs kills.

   Where they disagree, record the disagreement instead of picking one.
2. **Sim capture.** Run the phase from the console (computer use). Record only the game window with
   ffmpeg gdigrab, kept locally under `E:\claude-scratch` and deleted after use, and sync it to
   scenario time from the plugin log. Cut frames at the same moments.
3. **Diff.** Compare both, frame against frame:
   - actors: who is visible, where, which pose or animation;
   - effects: omens, ground objects, map effects, tethers, markers, status VFX;
   - text: lines and voices;
   - sound: music, hits.
4. **Fix.** Fix from data. Where data can't decide, test it in game, then record the choice and its
   evidence in `Sources/DSR-REBUILD.md`.
5. **Test.** Add sim tests for each change. The Dragonsong filter must pass at 50 seeds in a frozen
   snapshot before deploying with `Update-IdleCandidate.ps1`, then check again in game.

## Verification setup (2026-10-30)

- **Elevated game.** The game runs elevated, so Windows blocks synthetic input to it and moving its
  window. Screenshots and screen capture still work. The console is not elevated and takes clicks.
- **Plugin debug settings** (`pluginConfigs/Moniqi.Practice.json`, read at plugin load):
  - `BotControlsPlayer`: the strategy AI walks the local character, so the camera follows real
    positions and the idle player no longer dies.
  - `SpectatorCamera` / `SpectatorPitch`: the camera keeps looking at the arena centre.
  - Both are off by default. Switch them off when handing the game back to the user.
- **Recording.** `E:\claude-scratch\rec.sh <name> <s>` records the game window region at 4 fps,
  locally. `frames.sh <name> <offset> <cols> <times...>` tiles frames at scenario times. Sync comes
  from the plugin log's `Game: <scenario> seed` line.
- **Invincibility.** It blocks forced moves (pulls, knockbacks) and zeroes damage, so verify without
  it.
- **No audio capture.** There is no loopback device, and the microphone must not be recorded.
  Voices and music are checked through the plugin log (`[Bgm] Voice ...`, `play request`).
- **Deploy.** `E:\claude-scratch\deploy.sh [--no-install]` freezes, builds, tests and installs. The
  runtime must be Offline: leave the duty first.
- **Overwrite, don't accumulate (user, 2026-11-10).** Every update replaces the previous one:
  - the build goes to the one folder `Builds/DragonsongPresentation`, wiped each run, with the test
    build and intermediates deleted after the tests pass;
  - `Update-IdleCandidate.ps1` keeps one rollback copy, `Builds/NativePractice-previous`, overwritten
    by every install (it used to add a `NativePractice-idle-update-<hash>` folder each time).
- **Without computer use (2026-11-02).**
  - Drive the console through `ControlBridgeCli`: `--enter dragonsong`, `--start <phase id> --duty
    dragonsong`, `--leave`, `status`. The build in `Builds/FinalControlCli` is stale (protocol
    mismatch), so build `Tools/ControlBridgeCli` into `E:\claude-scratch\cli-art`.
  - The console window is not needed. The CLI connects to the plugin's own pipe
    (`Native/WorkbenchPlugin/Transport/LocalPipeServer.cs`), the same one the console uses, and
    2026-11-11's runs worked with the console closed. The pipe takes one connection at a time
    (`LocalPipeSecurity.Create`, max 1 instance), so keep the console closed while scripting.
  - A single block keeps `state: running` after its end, so call `--leave` yourself.
  - **Plugin reload after a config change:** the updater refuses the same hash. Rewriting the installed
    DLL with identical bytes triggers Dalamud's reload.
  - **Recording:** `FPS=12 runrec.sh <name> <delay> <secs>` records at 12 fps. ffmpeg starts about 5s
    after the delay; sync on the recording's own start time.
- **Unlogged presentation (2026-11-02).** Effects that FFLogs never shows are usually server-played
  ActionTimelines. List a skeleton's timelines with lum `skltl`, then read each TMB with lum `tmbt`.
  It prints node times at 30 fps:
  - C012: VFX;
  - C063: sound;
  - C094: model opacity, from-to over a duration;
  - C010: the animation.

  Then place the nodes on the clear video. The P6-P7 transformation came out this way.

## Work order and status

| # | Item | Status |
|---|------|--------|
| 1 | P4.5 to P5: spear end, rewind window, P5 opening (fallen trio, Incarnation), lines, P5 end (Meteor Circles, burn, defeat), P4.5-P5 continuous run, retail auto-attack times in every phase | done, deployed 2026-10-29 23:54 |
| 2 | P5 Wrath: Thordan faces south, no warp after the proteans, tanks swap in front (no turning) | done, deployed 2026-10-30 (D241CBF2) |
| 3 | Line rows: Wrath end 13584 "帝王的荣耀！", Death 13585 "我乃人中之神！" (CN texts read from the client) | done, deployed; seen in game chat |
| 4 | Planar Prison presentation shared by P1.5 and P4.5 (Grinnaux, circle EObj 0x1EB681, tether 53, stun, Planar Imprisonment, wall pulses) | done, deployed; the purple circle is seen in game in P4.5 |
| 5 | Voices for the lines: NpcYell rows carry no voice; retail plays vo_line files (audio-matched: 13599 → 8201184, 13584 → 8201185, Death 13585 → 8201187, Haurchefant 13580 → 8201191 weak). Play them through the client's sound API | done (`IBgm.PlayVoice` → `SoundManager.PlayCutsceneVoSound`, voice language 0 = ja); the log shows them playing on time |
| 6 | P4 rewind and rescue transition | Scene IDs and native playback remain open. The CN duty opening and ending use 2866 and 2867 respectively. |
| 7 | Hit sounds and hurt voices on players and NPCs when they take damage (ActionEffect shape); check it doesn't touch Codex's numbers | checked the packet shape: an enemy hit's damage entry matches retail's (type 3, attack-type byte 0x7n, action marker). Invincibility sends 0 damage, which may skip reactions. Can't be heard here (no audio capture) |
| 8 | P1 audit (knights, Holy Shield Bash, Hyperdimensional Slash, Heavenly Heel ...) | timing done from 4 CN P1 pulls: all within 0.1s; no P1 video for a frame diff |
| 9 | P2 audit | done, deployed 2026-10-30 (6C167473): Dimensional Collapse, Strength/Sanctity cadence, Bladedance visual, P2 end; see DSR-REBUILD "P2 audit" |
| 10 | P3 audit | done (640ED46E): casts within 0.25s; P3 end added (Revenge of the Horde, Nidhogg falls, hold to P4) |
| 11 | P4 audit | timing checked: casts within 0.1s; orb blasts follow the soak. Frame diff against video 2 done (batches z/za, seen in game): Estinien at the centre with both eye tethers (178/179), the eyes' entrance from 2y out. Still open: the allies' white tethers before the Soul casts |
| 12 | P6 audit | done (640ED46E): casts within 0.1s; P6 end and P6-P7 interlude added, seen in game. Batch zb (2026-11-03): the dragons' own landing, take-off, dive and fade-out timelines at the FFLogs times; P6 opens 2.4s early for the descent; the deaths are separate; the orbs rise together. Seen in game, except the descent, Hraesvelgr's take-off and the Touchdown landing (not captured) |
| 13 | P7 audit | done: casts within 0.06s; the Dragon-king now falls before Morn Afah (batch f, waiting to install) |
| 14 | P2 to P3, P3 to P4, P5 to P6, P6 to P7 transitions (HP gates, actors leaving, music) | P2 end, P3 end, P6-P7 interlude done. Interlude checked in game at 12 fps (batch t). Thordan's vanish at 201 fixed and P2 swings moved to (0,-9) (batch u, 2026-11-02, seen in game). Eyes' flight, Thordan's transformation, the slash, the whiteout and shatter, and the interlude lines done (batches v-x, 2026-11-02, seen in game against video 2). Music: P5's track 1.0s earlier, P6's stops at the slash, P7's starts at +2.1 (batch y, fingerprinted against both clears; see DSR-REBUILD "Music at the handovers"). P6's start and P4/P4.5 stay unmeasured |
| 15 | P2 openings (speech box, both Knights of the Round summons, the knights' leap) | done (batch g), seen in game |
| 16 | Speech boxes and narration P2-P7 (InstanceContentTextData 32600-32628) | done (batches h-j), seen in game; narration uses the normal box (the retail dark subtitle box is not reachable yet) |
| 17 | Original duty opening, final Thordan death and ending | CN instance 30106 points to opening 2866. Ending 2867 carries the Dragon-king and weapon animations. The original scenes still need practice playback, natural completion, skipping and exit verification. The arena substitute was withdrawn. |
| 18 | Step 4 of the full-duty plan (2026-11-10): presentation fixes found while writing `DSR-FULL-DUTY.md`. P3: Nidhogg targetable at +2.27 with Final Chorus, not at 0. P4.5: Pierce's bar 10.7 s (was 11), 27 Shockwaves (was 26). P5 finale on JTYX's clock throughout: Thordan stays targetable 7.0 s after the surrender (26215), the white pillar takes him 2.5 s later, P6's dragons at P5 184.32 (was 175.1, video 2's), "I yield" / "Naive" at video 2's offsets from P6 (−19.6 / −10.6) | built and tested, batch DragonsongPresentation20261110b, 670/670 at 50 seeds (112 skipped). Installed 2026-11-10 with the game closed (servers in maintenance): 7BD37419… replaces Codex's 858428AB… (backup `Builds/NativePractice-previous`; the batch now lives in `Builds/DragonsongPresentation`). 2026-11-11: rebuilt for client 2026.11.03 (see the handoff) and **seen in game**. P4.5: 27 Shockwaves, the last at +43.07, and Pierce 10.70 s. P5: Mights at 77.42/79.07/80.84, 26215 at 86.99, yells at 84.77/93.89, untargetable by 94.15. Not seen: P3's targetability (not logged), the white-pillar hide and the narration |

Each audit item lists what it found and fixed in `Sources/DSR-REBUILD.md`.
