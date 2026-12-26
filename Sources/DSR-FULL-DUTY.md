# Dragonsong full duty: phases and transitions (Claude, from 2026-11-09)

This is the full-duty source table. The2026-11-09 writer split is historical; the user assigned
Codex sole repair/build/test ownership on2026-11-12 after Claude stopped. Current state and scoped
acceptance are in `DEVELOPMENT-HANDOFF.md`; old gap lists do not override the current repair scope.

First section: P1 start → P1 end → P1.5 → transition → P2 opening. P2→P3 … P6→P7 follow in later
sections.

## Sources and clocks

| Source | What it gives | Where |
|---|---|---|
| FFLogs, 8 pulls from P1 (enemy casts, targetability, head markers, tethers, limit break, deaths) | Every time below marked "logs", as min..max over the 8 | `Sources/DSR/FFLogs/p1-pulls/<code>-<fight>/` (JTYXp1dVZB3xGaKA-13, -18; TH9p6FDMGnZ3Q87h-2, -8, -12; tVrc2nqFLmpHZfTK-2, -6, -8); scripts `E:\claude-scratch\tmp\p1*.cjs`, `p15tl.cjs` |
| BossMod DSW1 / DSW2 state machines | Phase end conditions, the enrage rule, cast lengths | `Sources/DSR/DSW1/DSW1States.cs`, `DSW1Enums.cs`, `Sources/DSR/DSW2/` |
| cactbot timeline | The enrage time no pull reached; cross-check of every other time | `Evidence/dsr-audit/cactbot-dragonsongs_reprise_ultimate.txt` |
| Clear video from P1 (PLD, 1280x536) | Arena change, narration, action lock, which music plays | `E:\claude-scratch\dl\full-pld-720.mp4`, frames under `E:\claude-scratch\tmp\vid\` |
| BGM fingerprint (client tracks 920/921 against that video's audio) | Track and track position over time | `E:\claude-scratch\py\bgmp1.py` |
| Client sheets | Line text and rows | `Sources/Media/NpcYell.json`, `InstanceContentTextData.json` |
| Codex's reference reconstruction | Mechanic order from guides and videos | `Builds/DsrFullTimeline20261028/p1-p2-reference.json` |

The two P2 clear videos start at P2, so P1 and the P1.5 → P2 join have only the one P1 video.

Clocks used below:
- **pull**: seconds from the FFLogs pull start (P1 0).
- **P1.5**: seconds from Planar Prison (P1.5 0). Codex's P1.5 scenario puts Planar Prison at 3.6s,
  so scenario time = P1.5 + 3.6.
- **PoH**: seconds from Pure of Heart's raidwide landing (ability event).
- **P2**: FFLogs' P2 phase start, which is 0.27–0.49 s after Thordan becomes targetable. The P2
  Strength scenario's "P2 log time" uses this clock (Mercy begins at 8.6).

### Solo opening countdown (2026-12-25 JST)

[REMOVED] The extra shield-readiness wait for an AI-controlled local seat on an interactive
P1 start or direct Thordan checkpoint. It left damage settlement open before the timed precast
started. Both manual and AI-controlled seats now enter the same fixed countdown immediately.
A caster can begin a spell that finishes at or after zero. The player can still pull early by
attacking. Keep the P2 Sacred Soil reservation and Black Mage movement for the assisted party.
The P1.5 handoff, scripted starts and room preparation keep their existing timing.

Regression coverage uses seed `105892` in `DragonsongOpeningOwnershipTests` and
`DragonsongSoloOpeningTests.cs`. The latter runs seven NPC job models with a Samurai in D1
and checks Thordan's HP before and after the pull against the installed CN action sheet.

## P1: Ser Adelphel and Ser Grinnaux

**Entry.** The pull. Adelphel and Grinnaux are targetable from the start. Charibert is present but
untargetable for the whole phase. Music 920 (Event_Soten) plays. The fingerprint finds it through
P1 and P1.5 in the clear, at consistent loop offsets. Limit break: 2 bars, starting at 0. It gains
140 units every 3 s from about pull 1.2–3.4 (logs), plus the usual damage and heal gains.

**Timeline** (pull clock, logs, 8 pulls agree within 0.35 s):

| Time | Actor | Event |
|---|---|---|
| 3.7–4.1 | Adelphel, Grinnaux | First auto-attacks (28531, 28532) |
| 5.9–6.2 | Adelphel | Holiest of Holy begins (25300, 3.7 s bar); lands 9.8–10.1 |
| 17.9–18.2 | Adelphel | Shield Bash tether (84) on a non-tank |
| 18.0–18.3 | Grinnaux | Empty Dimension begins (25306); lands 23.0–23.3 |
| 23.0–23.4 | Adelphel / Charibert | Holy Shield Bash (25297) with helper cone 25579; Heavensblaze begins (25309), lands 28.0–28.3 |
| 25.1–25.5 | Adelphel | Holy Bladedance visual 25298; six helper cones 25299 from 26.1, about 0.45 s apart |
| 36.3–36.6 | Grinnaux | Teleport to centre (25321) |
| 38.4–38.7 | Adelphel | Untargetable. Four markers 234; Hyperdimensional Slash begins (25302), lands 43.4–43.8 |
| 44.6–44.9 | helpers | Slash 1 lines (25303) and cone (25582) |
| 45.4 | — | The other four get marker 234 |
| 50.5–50.8 | Grinnaux | Slash 2 visual (25365); lines and cone at 51.7–52.0 |
| 54.4–54.8 | Adelphel | Targetable again |
| 55.6–55.9 | Grinnaux | Faith Unmoving begins (25308); lands 59.6–59.9 |
| 56.6–56.9 | Adelphel | Holiest of Holy begins (second) |
| 62.8–63.2 | Adelphel | Shining Blade charges (25294), four, about 1.07 s apart |
| 67.3 | Adelphel | Untargetable; Execution (25301) at 68.5–68.9; targetable at 70.5–70.8 |
| 71.7–72.2 | Adelphel | Holiest Hallowing begins (25296, interruptible); again at 90.0 and 109.0 |
| 80.6–81.0 | — | Heavensflame markers 281–284, two of each |
| 80.7–81.1 | Charibert | Heavensflame begins (25310), lands 87.7–88.0; the players' tethers (9) at 84.6–85.0 |
| 81.7 | Grinnaux | Faith Unmoving (second) |
| 88.4–88.7 | helpers | Heavensflame circles (25311) |
| 97.9–98.2 | Adelphel | Holiest of Holy begins (third) |
| 98.9–99.0 | Grinnaux | Empty or Full Dimension begins (25306 or 25307, random) |
| 122.2 (cactbot) | Adelphel | Fourth Holiest of Holy lands; no pull got here |
| 124.4 (cactbot, begins) | both | Brightblade's Steel / The Bull's Steel lands 127.4: the timeout enrage |

**Attackable.** Both knights except Adelphel's two untargetable windows (38.4 → 54.4 and 67.3 → 70.6).

**End.** Each knight goes untargetable at 1 HP (logs show 0.0%; BossMod treats "below max HP and
untargetable" as killed). When the first one goes, the survivor starts its Steel at once:
- TH9-2: Adelphel untargetable 102.53, Grinnaux begins The Bull's Steel at 102.62 (2.7 s bar).
- tVrc-8: Grinnaux untargetable 117.27, Adelphel begins Brightblade's Steel at 117.36.
- In 7 of 8 pulls the survivor went down 0.13–2.18 s later, inside the bar. In tVrc-2 both went in
  the same tick and no Steel was cast.
- P1 lasted 103.4–119.4 s (last knight untargetable).

**Fail.** A Steel resolves: heal, invulnerability and damage up, a wipe in practice (BossMod DSW1, and
cactbot's 127.4 timeout). The live code fails on the Steel release, which matches.

## P1 → P1.5 join

Clock: from the last knight going untargetable ("k2"). The 8 pulls agree within 0.05 s.

| Time | Actor | Event | Source |
|---|---|---|---|
| k2 | the last knight | Untargetable. It stays in the arena: both knights act again 3.5 s later | logs |
| k2 + 3.47..3.52 | Charibert | A targetability update (still untargetable): the P1.5 staging starts | logs |
| k2 + 3.56..3.61 = P1.5 0 | Grinnaux | Planar Prison (25313): pull-in and stun | logs |
| P1.5 0 | Zephirin | Spear of the Fury begins (25314, 9.7 s bar) | logs |
| P1.5 0 | Adelphel | Brightwinged Flight (25366) on Charibert; Charibert gets buffs 2660 and 2664 at +0.80 | logs |
| P1.5 0.40 | all 8 players | Tether 53 to Grinnaux (the prison) | logs |
| P1.5 0.44..0.45 | Grinnaux | The stun (149) on all 8, removed at 1.42 | logs |
| P1.5 0.44..0.45 | Charibert | Targetable | logs |
| P1.5 0.53..0.54 | Charibert | Pure of Heart begins (25316, 35.2 s bar) | logs |

No dialogue, arena change or music change at this join: the floor stays square and 920 continues in
the clear video. HP, MP, statuses, deaths and the limit break gauge carry over unchanged.

## P1.5: Pure of Heart

Times on the P1.5 clock (logs, 8 pulls within 0.05 s unless noted).

| Time | Actor | Event |
|---|---|---|
| 1.96 → | Grinnaux | Prison wall pulses (25580) every 0.356 s, 87–88 of them |
| 9.08..9.09 | Haurchefant | Targetable (the shield) |
| 9.96..9.98 | Zephirin | Spear of the Fury lands on Haurchefant; Shockwave raidwides (25315) follow about every 1.07 s (BossMod: 7 of them; not re-measured in these logs) |
| 15.85..15.89 | Charibert (helpers) | Brightwing (25369), two cones, then every 5.03 s: 20.89, 25.92, 30.95 |
| +0.40 after each | — | Skyblind debuff (2661) on the two baiters; it ends 5.0 s later, and Skyblind begins (25370, 2.5 s bar) at 21.34, 26.37, 31.40, 36.43 |
| 20.61..20.65 | Haurchefant | Untargetable (his scripted fall; Codex's scenario has it) |
| 36.00..36.03 | Charibert | Pure of Heart lands (= PoH 0) |
| 38.04..38.09 | Charibert | Untargetable (PoH + 2.05) |
| 38.93 | — | The last Skyblind lands, after Charibert has gone |

**Attackable.** Charibert from 0.45 to 38.08. Haurchefant is targetable 9.08–20.6, but only as the
shield.

**End.** Timed, not an HP gate. In all 8 pulls Pure of Heart landed and the phase went on, with
Charibert at 0.0–14.8% HP. Its damage depends on Charibert's HP (BossMod; per pull min/median/max
28.6k–40.3k / 44k–63k / 47k–65k). The guide says to get Charibert below 30%. No pull had him above
30%, so the logs can't confirm that number.

**Fail.** Pure of Heart's raidwide kills the party: Charibert too high, or no mitigation. Deaths from
Brightwing or Skyblind are ordinary deaths, not a phase fail.

## P1.5 → P2 join (the transition)

Clock: PoH (Pure of Heart's landing). Logs: 8 pulls. Video: one clear; its frames are 0.25 s apart and
it is anchored on the raidwide flash, so ±0.5 s.

| Time | Actor | Event | Source |
|---|---|---|---|
| 0 | Charibert | Pure of Heart lands: white flash, then about 2 s of orange explosion over the screen | logs; video 169.0–171.5 |
| +2.05 | Charibert | Untargetable, and leaves | logs |
| +2.9 | — | The last Skyblind lands | logs |
| +2.9 | arena | The square floor glows cyan along its pattern and edges | video 172.0 |
| +3.154..3.209 from cast release | limit break | Gauge reset: max 2 → 3 bars, value 0 (it held 7,260–9,680). Refill +220 every 3 s from 3–6 s later | logs |
| +4.4..4.6 | arena | The square floor goes; the round Thordan arena (dark sky) is there. Players can't act: the client shows "该动作暂时无法发动" while they try | video 173.5–175.0 |
| +5.65..5.73 | King Thordan | Targetable, at the arena centre | logs |
| +5.6 | the poet | Narration, InstanceContentTextData 32623 ("追着教皇的行踪，光之战士们前往了魔大陆。在那里他们与龙眼幻化出的骑神托尔丹展开了激战。"), in the dark narration box under "异国的诗人", shown about 3.5 s. The duty progress line reads "龙诗战争进度 30/100" | video 174.75–178.25 |
| +6.0 = P2 0 | — | FFLogs P2 start (checkpoint) | logs |
| +7.6 | music | 921 (Boss02) starts from track 0, about 2 s after Thordan is targetable. One clear only: video 2's audio doesn't fingerprint | fingerprint, 25/48/23 votes in three windows |
| P2 +3.5..+5.0 | King Thordan | First auto-attack (25531) | logs |
| P2 +5.75 | King Thordan | Speech box 32601 ("反抗神明的光之战士啊……") | video 2 (DSR-REBUILD.md) |
| P2 +8.0..+9.1 | King Thordan | Ascalon's Mercy Concealed begins (25544, 2.7 s bar). P2 Strength's "+8.6" sits in this range | logs |

**State across the join** (logs):
- HP is kept: the party was at 35–78% at Thordan's arrival, with no refill.
- MP is kept.
- Statuses are kept, with only natural expiry. The P1.5 Skyblind and Brightwing debuffs run out on
  their own timers.
- Dead players stay dead; a raise is needed.
- The limit break is reset as above. It is the one value that changes at the join.
- Recasts can't be seen in the logs. The game doesn't reset them.

The deaths seen soon after the join in these pulls were the party resetting: setting the checkpoint
and wiping on purpose (running off the edge, Thordan's autos). This is the same as the clear video's
black screen at 180 s and its countdown re-pull. They are not a mechanic.

## Inheritance rules (all joins)

- **Natural advance** (one phase's end condition met): every party value carries over unchanged.
  That covers HP, MP, statuses, recasts, job gauges, deaths, enmity and pets.
  - The only exception is what retail itself changes at the join, as a row above lists it: P1.5 → P2
    resets the limit break gauge to 0 and raises its maximum to 3 bars.
  - Lingering effects, such as the last Skyblind, resolve on their own timer. Join cleanup must not
    remove them early.
- **Manual jump** (practice start at a phase): this is the only case that applies the phase's
  practice start state. That state is full HP and MP, no statuses, recasts reset, everyone alive,
  and the limit break as the logs show at that phase's start. For P2 that is 3 bars, from 0.
- Music continues across a join unless a row above says a new track starts. P1 → P1.5 keeps 920
  playing; P1.5 → P2 starts 921 at PoH + 7.6.

## Gaps: P1 → P2 (requests to Codex)

Read on 2026-11-09 from `DragonsongRun.cs`, `P1Knights/DragonsongP1KnightsProgression.cs` and
`P1PureOfHeart/*`. The P1.5 scenario's own timings match the logs. It has Planar Prison at
scenario 3.6, Charibert targetable 4.0, Pure of Heart at 4.1, Haurchefant 12.65, the Spear at 13.6,
Brightwing at 19.458 + 5.032n and Charibert untargetable at 41.6: all within 0.1 s. The gaps are at
the joins:

1. **P1 → P1.5 takes about 7.8 s instead of 3.5 s.**
   - After the second knight, P1 fades out Adelphel, Grinnaux and Charibert, then counts 4 s.
   - The run then waits for 0.2 s of quiet, and the P1.5 block puts Planar Prison at its own 3.6 s.
   - Retail: Planar Prison comes k2 + 3.56..3.61 after the last knight.
2. **The knights vanish and respawn at P1 → P1.5.** In retail Adelphel and Grinnaux stay in the arena,
   untargetable, and Charibert stays put. All three act at P1.5 0. Today P1 fades them out and P1.5
   spawns new copies (Grinnaux, Zephirin and Adelphel at scenario 1.34).
3. **Music restarts at P1 → P1.5.**
   - `MoveTo` replays the phase track whenever the phase object changes, so 920 starts again from
     `BgmSecondsAtStart`.
   - The weather and director layout are re-sent too.
   - Retail: one continuous 920 and an unchanged floor from the pull to PoH + 2.9.
4. **P2 arrives about 5.5 s early.**
   - P1.5 completes on Pure of Heart's release, and the P2 block starts after 0.2 s of quiet.
   - So Thordan spawns targetable, the round arena appears, and 921 starts, all at about PoH + 0.2.
   - Retail times: Charibert leaves at +2.05, the floor glows at +2.9, the arena changes at +4.5,
     Thordan becomes targetable at +5.7, and 921 starts at +7.6.
   - This should be a fixed transition (the one fixed cinematic in this join), as
     `StartPhaseTwoTransition` already does for P2 → P3.
5. **Cleanup erases the end of P1.5.** `CleanupActors` on the move to P2 despawns Charibert at once.
   The last Skyblind (PoH + 2.9) and Charibert's own exit (+2.05) need to run first.
6. **No transition narration.** 32623 is not shown anywhere. P3's narration exists as `P3Narration`
   (24). The same `DragonsongZone.Narrate` call at about PoH + 5.6 covers this one.
7. **Checkpoint gauge reset.** Offline8F2E47C0 now anchors it to the confirmed original Pure of Heart release. Native acceptance remains open.
   - Retail: 2 bars in P1/P1.5, with passive +140 every 3 s.
   - At release +3.16 (raw range3.154..3.209) it resets to0 with3 bars, then gains passive +220 every3s.
8. **No action lock during the arena change.** Retail refuses actions while the floor changes and
   Thordan appears, at least PoH + 4.4 → 5.7 in the video. The exact window still has to be measured
   from more footage.

Open measurement items (Claude):
- The action lock's start and end.
- Whether 921's start (+7.6) holds in a second P1 clear.
- The P1 music's track position at the pull: the clear video starts after the pull.

## P2: King Thordan

Sources for P2 and the P2 → P3 join:
- **Logs:** the three kills in `Sources/DSR/FFLogs/` (JTYXp1dVZB3xGaKA-17, TH9p6FDMGnZ3Q87h-10,
  tVrc2nqFLmpHZfTK-10). They are checkpoint kills, so they start at P2. Script:
  `E:\claude-scratch\tmp\ptl.cjs <phase> <from> <to> [filter]`.
- **Video 1** (`Tools/video/40559970760-1-192.mp4`) and **video 2** (`Tools/video/42932307270-1-192.mp4`):
  P2 0 at 5.2 and P3 0 at 189.58 in video 2.
- BossMod DSW2, and the per-row work in `DSR-P2P3-DIFF.md`.

The three kills agree within 0.3 s up to Sanctity of the Ward. From there TH9 runs 1.2 s late
(a slower push), so the ranges below are wider from P2 93 on.

**Entry.** From the P1.5 → P2 join above: Thordan at the centre, targetable, 921 playing. On a manual
jump, the practice start state applies.

**Timeline** (P2 clock, logs):

| Time | Actor | Event |
|---|---|---|
| 3.5..5.0 | Thordan | First auto-attack (25531), on the main tank |
| 5.75 | Thordan | Speech box 32601 (video 2) |
| 8.55..8.85 | Thordan | Ascalon's Mercy Concealed begins (25544, 2.7 s); 8 baited cones (25545) at 13.1..13.4 |
| 14.65..14.95 | Thordan | Ascalon's Might ×3 on the main tank, 1.6 s apart |
| 20.80..21.09 | Thordan | 25540, a move to the edge. It recurs at 49.1, 61.4, 88.9 and 116.9 |
| 21.91..22.21 | Thordan | Knights of the Round (25581): the first summon. NpcYell 13582 at 30.36 (video 2) |
| 25.03..25.32 | Thordan | Strength of the Ward begins (25555, 3.7 s) |
| 32.10..32.36 | Thordan | Untargetable |
| 35.75..35.96 | Thordan | Lightning Storm begins (25548, 5.4 s); spreads (25549) on 7 at 41.9..42.1 |
| 44.0 / 47.0 | Thordan | Second Mercy |
| 48.78..48.96 | — | Skyward Leap markers (330) on three |
| 52.16..52.35 | Thordan | The Dragon's Rage begins (25550, 4.4 s), lands 56.8..57.0 |
| 63.22..63.43 | Thordan | Targetable; Ancient Quaga begins (25542, 5.7 s), lands 69.3..69.5 |
| 75.45..75.67 | Thordan | Heavenly Heel begins (25543, 3.7 s), lands 79.4..79.6 |
| 82.8 / 84.4 / 86.0 | Thordan | Ascalon's Might ×3, on the off tank |
| 90.0 | Thordan | Knights of the Round (second). NpcYell 13583 at 98.24 (video 2) |
| 93.14..94.36 | Thordan | Sanctity of the Ward begins (25569, 3.7 s) |
| 100.2 | Thordan | Untargetable |
| 102.58..103.80 | — | Sacred Sever markers (50, 51) |
| 105.78..106.97 | Thordan | The Dragon's Gaze begins (25552, 3.7 s), from 25 y on the rim |
| 121.08..122.31 | — | Markers 285 on two; Ser Noudenet's Holy Comet begins (25576, 11.7 s) at 121.2..122.4 |
| 134.5..144.3 | holy comets | Land in pairs every 1.42 s |
| 140.74..144.70 | Grinnaux | Faith Unmoving (25308) |
| 146.43..147.69 | Hermenost | Conviction (28651), eight towers |
| 150.79..152.08 | Thordan | Targetable; 25532 (Ultimate End's visual) |
| 152.45 → 167.5 | — | Weather 44 (the space scene) in video 2, then back to 45 under the glass shatter |
| 155.95..157.24 | Thordan | 25533 Ultimate End |
| 164.36..165.64 | Thordan | 25534 Ultimate End: the raidwide. Speech box 32605 at 169.2 (video 2) |
| 170.06..171.35 | Thordan | 25535 starts at (0,-19). The simulation starts the sword action and advance to (0,-9) together (2026-12-19 JST). |
| 173.7..175.2 | Thordan | Broad Swing begins (25536/25537, 2.7 s); three hits (25538) about 1 s apart from 177.6 |
| 182.8 | Thordan | Broad Swing again, if he is still alive (JTYX) |
| 190.91 | Thordan | Aetheric Burst begins (25539, 5.7 s): the enrage (JTYX only) |

**Attackable.** Thordan, 0 → 32.1..32.4, 63.2..63.4 → 100.2, and 150.8..152.1 → his defeat. From 100.2
to 150.8 nothing can be attacked: the holy comets only go untargetable as they land.

**End.** Thordan's HP reaches 0 (his last hit taken). That came at P2 179.6 (TH9), 180.2 (tVrc) and
196.7 (JTYX). JTYX's kill landed 5.78 s into the 5.7 s Aetheric Burst bar, before it resolved.

**Fail.** Aetheric Burst resolves (begins 190.9, 5.7 s). The live code fails on its release
(`DragonsongProgression`), which matches.

## P2 → P3 join

Clock: P3 0 = Nidhogg's Final Chorus (26376, instant). All three logs fix it 6.91 s after Thordan's
last hit, to within 0.02 s, whatever the kill time. So this is a fixed cinematic that starts on the
HP condition. Video times are from video 2 (0.25 s frames, ±0.25 s). Video 1 shows the same order
with the same gaps.

| Time | Actor | Event | Source |
|---|---|---|---|
| −6.91 | Thordan | HP 0. He stays standing and visible, in a white-green burst | logs; video 2 182.75 |
| −6.9 → −4.9 | Thordan | Still visible, moving; no further casts | video 2 183.0–184.75 |
| −4.86 (±0.01) | Thordan | Defeated (the logs' death event) | logs |
| −4.3 → −3.6 | — | A white-purple wave sweeps the arena; Thordan is gone after it | video 2 185.25–186.0 |
| −3.6..−3.3 | the poet | Narration 32624 ("虽然打倒了骑神托尔丹……") in the narration box | video 2; video 1 the same, about 2 s before its floor change |
| −2.3 | music | 922 (Ban_Nidhogg_02) starts at track 0 (the calibrated fingerprint, `DSR-REBUILD.md`) | fingerprint |
| −1.8..−1.7 | arena | The round floor gives way to the square P3 floor (layout 0x48, weather 3) | both videos |
| 0 | Nidhogg | Final Chorus (26376): ice wings over the centre, then the pink fog builds, and flashes at +1.2 | logs; videos |
| +0.4 | Nidhogg | Speech box 32607 ("这就是灭绝的龙诗！") | video 2 |
| +2.27..+2.28 | Nidhogg | Targetable | logs |
| +2.31 | Nidhogg | Final Chorus raidwide (26377) | logs |
| +7.0 | Nidhogg | Speech box 32608 | video 2 |
| +7.1 | Nidhogg | First auto-attack (26416), then about every 3.1 s | logs |
| +15.49..+15.54 | Nidhogg | Dive from Grace begins (26381, 4.7 s), with markers 319–321 | logs |

**State across the join** (logs): nothing changes. The limit break keeps its 3 bars and its value
(21,420 before, 21,640 after in JTYX), with only the usual gains, including +1,800 when Final Chorus
lands. HP, statuses and deaths carry over.

## Gaps: P2 → P3 (requests to Codex)

Read on 2026-11-10. `DragonsongRun.StartPhaseTwoTransition` already runs this join as a fixed
cinematic from Thordan's defeat, and its times match the logs:
- narration at defeat + 3.3 (retail 3.3..3.6);
- floor and weather at + 5.2 (retail 5.1..5.2);
- P3 at + 6.9 (retail 6.91).

P3's `BgmSecondsAtStart` of 2.3 matches the music lead. What is left:

1. **Thordan's body.**
   - Retail: he stays standing 2 s after HP 0, with no death fall, and is gone after the wave at
     about −4.3..−3.6.
   - The sim: he dies at HP 0 (`Dead`, so the client plays its death fall). He is kept as a phase actor
     and only despawned when `MoveTo` releases the phase state at P3 0. He should stay up through the
     two seconds, then leave with the wave by about defeat + 3.0.
2. **Nidhogg targetable too early.** P3's spawn made him targetable at P3 0; retail is +2.27, with the
   raidwide. *Taken by Claude (P3 is a presentation file): fixed 2026-11-10, batch
   DragonsongPresentation20261110b.*
3. **P2's own block hand-offs drift.** Blocks in the same phase start at
   `max(the block's clock time, the previous block's end + 0.2 s quiet)`. Ultimate End's block began at
   149.7 instead of 148.64, so its space scene came about 1 s late (`DSR-P2P3-DIFF.md` rows 9 and 10).
   Within a phase the hand-off should follow the phase clock, as the logs do.

Open measurement items (Claude):
- When 921 stops between Thordan's HP 0 and 922's start. Video 2's audio doesn't fingerprint; video
  1 may.
- What exactly the wave at −4.3 is: Thordan's own exit timeline or a director effect.

## P3: Nidhogg

Same three kills (they agree within 0.1 s up to the enrage) and video 2 (P3 0 at 189.58, P4 0 at
319.6). Ability names below are Nidhogg's, though most come from his drake copies.

**Entry.** From the P2 → P3 join above.

**Timeline** (P3 clock, logs):

| Time | Actor | Event |
|---|---|---|
| 0 → 2.31 | Nidhogg | Final Chorus (see the join); targetable from 2.27 |
| 7.1 | Nidhogg | First auto-attack (26416), about every 3.1 s |
| 15.49..15.55 | Nidhogg | Dive from Grace begins (26381, 4.7 s); order markers 319 ×3, 320 ×2, 321 ×3; lands 20.5 |
| 22.6 | Nidhogg | Gnash and Lash or Lash and Gnash begins (26386 / 26387, 7.3 s; random), lands 30.2. Again at 44.1 → 51.7 |
| 30.3 | copies | Wave 1 jumps: Dark High Jump (26382), Spineshatter (26383), Elusive (26384); Eye of the Tyrant (26388) at 30.5 |
| 33.9 / 37.0 | Nidhogg | Gnashing / Lashing Wheel (26389, 26390), order as rolled |
| 34.4 → 36.9 | copies | Darkdragon Dive towers (26385, 2.2 s), 3 of them. Wave 2 at 44.4 → 46.9 (2), wave 3 at 55.4 → 57.9 (3) |
| 39.5 → 44.0 | copies | Geirskogul (26378, 4.2 s), 3 of them. Then 49.6 → 54.0 (2), 60.5 → 65.0 (3) |
| 40.3 / 51.3 | copies | Waves 2 and 3 jump; Eye of the Tyrant at 52.0 |
| 67.0..67.2 | Nidhogg | Drachenlance begins (26379 2.6 s / 26380 3.2 s), lands 70.0..70.7 |
| 72.05..72.21 | copies | Four-tower Darkdragon Dive begins (26391/26392/26394, 4.7 s), lands 77.0..77.2 |
| 77.0..79.5 | Nidhogg | Soul Tether's tethers (84) pass between players |
| 79.8 → 84.3 | copies | Last Geirskogul pair |
| 84.10..84.25 | Nidhogg | Soul Tether (26396) on the two tethered players |
| 105.3 → 108.2..108.9 | Nidhogg | Second Drachenlance |
| 110.27..110.37 | Nidhogg | Revenge of the Horde begins (29750, 10.7 s): the enrage |

**Attackable.** Nidhogg from 2.27 to his defeat. The copies are never targetable.

**End.** Nidhogg's HP reaches 0: at P3 110.3 (tVrc), 110.8 (TH9) and 119.2 (JTYX). JTYX's kill
came 8.8 s into the 10.7 s enrage bar. P3 lasted 124.7–133.6 s.

**Fail.** Revenge of the Horde resolves, about P3 121.0.

## P3 → P4 join

Clock: P4 0 = both eyes' entrance cast (29050, `mon_sp030`). All three logs put it 14.40 s after
Nidhogg's last hit (±0.02). So, as at P2 → P3, a fixed cinematic starts on the HP condition. Video
times are from video 2 (P4 0 at 319.6, 1 s frames).

| Time | Actor | Event | Source |
|---|---|---|---|
| −14.40 | Nidhogg | HP 0 | logs; video 2 ~305 |
| −14 → −12.6 | Nidhogg | He dissolves into dark smoke (`hide/mon_sp003`); a pink burst follows | video 2 306–307; `DSR-REBUILD.md` |
| −12.35 (±0.02) | Nidhogg | Defeated (the logs' death event, 2.05 s after HP 0, as Thordan's) | logs |
| −12 → −9.6 | — | Smoke clears; the floor is empty | video 2 308–310 |
| −9.37..−9.29 | eyes | Tethers 178/179 from the left and right eye to Estinien (13119): the blood-red streaks, until the phase ends | logs; video 2 |
| −2.10..−2.09 | Haurchefant, Ysayle | White tethers (12): Haurchefant to one player (marker 286 on that player), Ysayle to Alphinaud (marker 287) | logs; video 2 317–319 |
| 0 | eyes | Entrance (29050), 2 y beside Estinien; they stand 10 y out from about +0.6 | logs; `DSR-REBUILD.md` P4 frame diff |
| +2.94..+2.95 | eyes, Alphinaud | Both eyes targetable; Alphinaud untargetable | logs |
| +3.03..+3.04 | Haurchefant, Ysayle | Soul of Friendship (26821) and Soul of Devotion (26822): buffs 2748 and 2749 on every party member and Alphinaud | logs |
| +6.11 | Alphinaud | Casts on the left eye (25584, 1.7 s); again at 11.4 and 15.6 (25585, 25586) | logs |
| +10.24..+10.26 | Estinien | Resentment (26810); Bleeding (2951) on all 8, staggered 0.05 s, from 11.54 | logs |
| +15.64..+15.65 | eyes | Hatebound begins (26814, 2.7 s) | logs |

No narration, speech box or floor change at this join. P3 and P4 both use weather 3 (layout 0x48 →
0x5A). Music: P4's 923 was not found in either video (`DSR-REBUILD.md`, "Music at the handovers"), so
when it starts is open.

**State across the join** (logs): nothing resets; the limit break keeps its 3 bars and value. P4
adds the two Soul buffs at +3.03 and the Bleeding at +11.5.

## Gaps: P3 → P4 (requests to Codex)

Read on 2026-11-10. The P4 block's own times match the logs:
- eyes targetable at 2.9;
- Soul buffs at 3.03;
- Resentment at 10.23;
- Hatebound at 18.63 − 3.
The gaps are P3's end and the join:

1. **P3 has no HP gate and no enrage fail.**
   - Nidhogg is defeated at a fixed P3 112.37: the fastest kill's death time, whatever his HP.
   - The block then holds to 124.70, and P4 follows after 0.2 s of quiet.
   - Retail: HP 0 → defeated + 2.05 → P4 at + 14.40, and a wipe if Revenge of the Horde resolves (about
     121.0).
   - This needs the same treatment P2 got (`DragonsongProgression`), with the 14.40 s cinematic fixed.
2. **The pre-P4 tethers come late.**
   - The eyes' streaks to Estinien start at P4 −9.3 and the allies' white tethers at −2.1. Both come
     before the P4 block starts.
   - The sim makes both at P4 0 or later (`DragonsongEyeSouls` marks at ~0; the eye tethers wait for
     the models after 0).
   - In a full run, the join cinematic has to spawn Estinien, the eyes (hidden until 29050), Haurchefant,
     Ysayle and Alphinaud, and send these tethers at their times.

Open measurement items (Claude):
- When 923 starts. Neither video fingerprints it; the PLD clear (`dl/full-pld-720.mp4`) runs to the
  end and may.
- Whether the eyes are visible before 29050, since their tethers exist from −9.3.

## P4: The eyes

Same three kills and video 2 (P4 0 at 319.6, P4.5 0 at about 396).

**Entry.** From the P3 → P4 join above.

**Timeline** (P4 clock, logs):

| Time | Actor | Event |
|---|---|---|
| 0 | eyes | Entrance (29050) |
| 2.94 | eyes | Both targetable |
| 3.03 | Haurchefant, Ysayle | Soul of Friendship / Soul of Devotion on the party and Alphinaud |
| 6.11, 11.4, 15.6, … | Alphinaud | Casts 25584 / 25585 / 25586 on the left eye, periodically |
| 10.24 | Estinien | Resentment; Bleeding on all 8 from 11.54 |
| 15.64 → 18.62 | eyes | Hatebound (26814) begins, lands |
| 26.2..26.9 | orbs | Flare Nova |
| 32.4..32.8 | orbs | Flare Star |
| 41.70 → 44.7 | eyes | Mirage Dive begins, lands; the dives (26820) follow |
| 64.7 | living eye | Steep in Rage begins (26813, 5.7 s) in every kill, from whichever eye is still alive; lands about 70.7 |

**Attackable.** Both eyes from 2.94 until each dies. They go untargetable on death, anywhere from 60.1
to 74.4 in these kills.

**End.** Both eyes at HP 0. P4.5 0 is the eyes' death event, 2.05 s after the last eye's last hit (as
for Thordan and Nidhogg). P4 lasted 76.40 (JTYX), 68.72 (TH9) and 69.94 s (tVrc). BossMod also ends P4
on both eyes dead.

**Fail.** Steep in Rage landed once (JTYX, 70.71) with one eye alive and was survived: 60.6k on
non-tanks, 39.9k on tanks. "Both eyes alive = wipe" comes only from the guides; no log shows it.

## P4 → P4.5 join

Clock: P4.5 0 = the eyes' death event. Video times are from video 2 (P4.5 0 at about 396).

| Time | Actor | Event | Source |
|---|---|---|---|
| −2.05 | last eye | HP 0 | logs |
| −2.0 | party | Soul of Friendship removed from everyone | logs |
| 0 | eyes | Defeated (death event) | logs |
| +6.02..6.04 → +13.04..13.07 | party | "In Event" on all 8 players: a cutscene, no actions | logs |
| +6 → +11 | — | Purple clock-rewind cutscene | video 2 402–407 |
| about +6.7 through +12 | — | Narration32613 already appears during the clock (absent at video402.50, present402.75); remains visible during the white fade at408. Its onset is not the white-screen frame. | video2 frames402.50/402.75/403/404/408, rechecked2026-11-12 |
| +13 | — | The Vault floor (square, brown and green) | video 2 409 |
| +17.55..17.59 | Charibert | Untargetable; the P4.5 timeline below starts | logs |

Music at this join is open: neither video was fingerprinted here yet.

**State across the join** (logs): the Soul buffs end. Bleeding, the limit break gauge and the party's
HP carry over.

## P4.5: The rescue (Haurchefant)

Same three kills (P4.5 lasted 82.89 / 81.96 / 81.08 s). This is the P1.5 Pure of Heart replay plus the
spear. The sim's scenario clock is about P4.5 − 14.05 (its Planar Prison at 3.6 = P4.5 17.64).

**Timeline** (P4.5 clock, logs):

| Time | Actor | Event |
|---|---|---|
| 17.63..17.68 | knights | Planar Prison (Grinnaux); Spear of the Fury begins (Zephirin at Haurchefant, 9.7 s); Brightwinged Flight (Adelphel) |
| 18.05..18.08 | — | Tether 53 |
| 18.09..18.12 | Charibert | Targetable |
| 18.18..18.21 → 53.66..53.70 | Charibert | Pure of Heart (35.2 s) |
| 19.60 | Grinnaux | Planar Prison pulses begin, about every 0.36 s (88 in the phase) |
| 25.25..26.62 | a tank | Tank LB3, gauge to 0 (in every kill) |
| 26.59..26.63 | Haurchefant | Gets that LB's status (863 Land Waker / 864 Dark Force / Gunmetal Soul) |
| 26.72..26.76 | Haurchefant | Targetable |
| 27.60..27.65 | Zephirin | Spear of the Fury hits Haurchefant; 2193 and HP Recovery Down (2977) on him at 28.37 |
| 29.42 → 57.2 | spear | Shockwave (25368) every 1.068 s, 27 in total |
| 33.50..33.53 | Charibert | Brightwing ×2, then every 5.03 s (4 rounds); Skyblind (2.2 s) begins 5.5 s after each and lands at 41.5 / 46.5 / 51.5 / 56.6 |
| 34.57 | Haurchefant | The LB status ends |
| 55.67..55.70 | spear | Targetable |
| 58.24..58.33 | spear | Pierce begins (26971, 10.7 s): the enrage that kills Haurchefant; it would land about 69.0 |
| 65.72 / 66.61 / 67.50 | spear | HP 0 (tVrc / TH9 / JTYX) |
| HP 0 + 0.13 | Haurchefant | Relief (25367, the success visual) |
| HP 0 + ~3.8 | Haurchefant | NpcYell 13580, "unharmed" (sim timing; no log line) |

**Attackable.** Charibert 18.1 → his end; the spear from 55.7 to its HP 0.

**End.** The spear's HP reaches 0 (BossMod agrees).

**Fail.** Pierce resolves (about 69.0). The LB3 is part of the mechanic: Spear of the Fury hits
Haurchefant at 27.6, and every kill had the tank's LB status on him from 26.6 to 34.6.

### Rescue healing decisions

2026-12-24 JST · In a local failed pull, Physick raised Haurchefant from 49,632 to 58,929 HP. Lustrate then filled a party member to 62,077 HP. Benediction landed on that same member 73 ms later for zero effective healing. In the following successful rescue, Benediction restored 56,089 HP to Haurchefant. Both pulls had status 2977. A party heal cannot reach this non-party ally.

The [rescue scenario](../Native/Runtime/AnoMech/Scenarios/Dragonsong/P45Rescue/DragonsongP45RescueScenario.Recovery.cs) checks the original living, targetable ally and Charibert's current Pure of Heart cast. Status 2978 still prevents healing. With 2977 active, the last five seconds reserve Benediction. In the last four seconds, the projected risk includes the nominal 64,000 damage and three 6,500 Shockwaves with the existing variance margin. The 30% emergency threshold still applies outside that window. If Benediction cannot return in time the healers can use direct recovery earlier. These margins guide practice AI. Each hit and heal still requires its own application.

[REMOVED] Checking party emergencies first could spend Benediction on a party member already receiving Lustrate while Haurchefant needed it. The [shared recovery selector](../Native/Runtime/AnoMech/Control/ClientCombatPartyRecovery.cs) now considers the rescue first and checks target permissions, range, timing and pending actions. The original tank LB, damage receipts, healing restrictions and spear defeat check remain in force.

While the original spear is targetable and casting Pierce, the remaining cast time determines which attacks can still land. The reference clear killed the spear at 65.7 s on its own clock. That timestamp could suppress a Glare III with time to land on a slower pull. Cancelling Pierce or changing the target restores the ordinary encounter forecast.

The [offline rescue check](../Native/Runtime/tests/AnoMech.Tests/Scenarios/Dragonsong/DragonsongRescueHealerTests.cs) uses seven NPC job models and one moving Dragoon seat with no native player damage. It observes the original ally through 27 Shockwaves and Pure of Heart, checks Benediction's recipient and applied HP, and requires both healers to resume attacking during Pierce. It does not establish live client timing.

Six additional 30 FPS checkpoint runs used seeds 37, 137 and 20261115 with the default AI settings. Three started with Benediction available and three spent it at the start to exercise the cooldown. All six reached P5 with 162 positive post-Shockwave HP receipts and six positive post-Pure HP receipts. Both healers attacked during the spear burn in each run. The cooldown setup does not reproduce an entire preceding P4.

## P4.5 → P5 join

Clock: P5 0 = spear HP 0 + 15.36 (±0.03, three kills). Video times are from video 2 (P5 0 at 477.75).

| Time | Actor | Event | Source |
|---|---|---|---|
| −15.36 | spear | HP 0 | logs |
| −15.2 | Haurchefant | Relief (25367) | logs |
| −11.6 | Haurchefant | NpcYell 13580 | sim |
| −9.31 → −2.27 | party | Second "In Event" on all 8 (spear HP 0 + 6.05 → + 13.08) | logs |
| until −9.7 | — | The Vault floor | video 2 to 468 |
| −8.7 → −4.7 | — | Double clock-rewind cutscene | video 2 469–473 |
| −3.75 | — | White/grey screen; narration 32600 (history has no "if", but the poet sings of the future in which the ally was saved) | video 2 474 |
| −2.75 | — | The P5 arena: dark and round, dragons lying on the floor | video 2 475 |
| −1.75 | Thordan | Visible with the dragons | video 2 476 |
| 0 | Thordan | Targetable; the three dragons' tethers (165) to him | logs |
| +0.09 → +3.96 | Thordan | Incarnation (27526, 3.7 s) | logs |
| +7.1 → +10.1 | Thordan | The Dragon's Eye (27527) | logs |
| +9.7 | dragons | Untargetable | logs |
| +10.7 | Thordan | Light of Ascalon | logs |

Music: the sim plays silence through the rewind and starts 925 at P5 −1.0 (earlier BGM work).

**State across the join** (logs): the limit break gauge, empty after the LB3 at 25.25, keeps refilling
(110 at 28.24) and carries into P5.

## Gaps: P4 → P5 (requests to Codex)

Read on 2026-11-10 against `P4Eyes`, `DragonsongEyeSouls` and `P45Rescue/DragonsongP45RescueScenario.cs`.
Current qualification (2026-11-12): selected numerical P4/P4.5 now have real kill/Pierce gates and
kill-relative joins, retained in825147E3. Items1/3/5 below describe the earlier audit and still apply
to legacy timed drills, not those selected gates. LB3/Haurchefant health, original cutscenes/event
locks and native full rescue remain open; the current handoff carries the exact acceptance scope.
The P4.5 scenario's own times match the logs once its 14.05 s offset is applied. Its spear times
match too: targetable at 41.63 = 55.68, and Pierce at 44.21 = 58.26.

1. **P4 has no HP gate.**
   - The eyes go untargetable at a fixed `SteepInRageAt` + 1, whatever their HP.
   - Retail: P4 ends when both eyes reach HP 0, with the death event + 2.05 s = P4.5 0.
   - Steep in Rage should stay a damage cast (one eye: survivable), not a phase end.
2. **The P4 → P4.5 cutscene is missing.**
   - Retail runs about 17.6 s between the eyes' death and the prison (In Event +6.03 → +13.05,
     purple rewind, narration 32613, the Vault floor at +13).
   - The P4.5 scenario starts at its own staging, which corresponds to P4.5 14.05.
   - Request: a fixed join from the eyes' death to the scenario's 0, which narrates 32613 and changes
     the floor.
3. **The spear has no HP gate and no fail.**
   - `SpearDownAt` 51.75 is a fixed `Defeat`.
   - Retail: the spear's HP 0 ends P4.5. Relief comes at + 0.13, the rewind at + 6.05, and P5 at
     + 15.36. Pierce resolving (about 69.0, scenario 55.0) is the wipe.
   - `PierceCast` was 11; the logs show 10.7. *Fixed by Claude 2026-11-10 (batch
     DragonsongPresentation20261110b).*
4. **The LB3 condition is not modelled.** Every kill covered Haurchefant with a tank LB3 status
   (26.6 → 34.6) before Spear of the Fury hit him at 27.6. Offline8F2E47C0 now has NPC tank LB3;
   the initial hit/recovery-down outcome and actual ally damage/healing remain open.
5. **The P4.5 → P5 rewind is tied to the fixed spear time.** `RewindAt` 57.74 / `RewindEndsAt` 64.78
   match the logs only for the fastest kill. They should run from the spear's HP 0 (+6.05 / +13.08),
   with P5 0 at +15.36.
6. **No "In Event" lock.** Players keep their actions through both cutscenes. Retail locks all 8 for
   7.0 s each time.
7. **One Shockwave short.** The sim fired 26 (15.39 → 42.1); the logs have 27, to P4.5 57.2 (scenario
   43.15). *Fixed by Claude 2026-11-10 (`LastShockwaveAt` 43.2).*

Open measurement items (Claude):
- The music at the P4 → P4.5 rewind, and which track P4.5 plays.
- What happens when the LB3 does not cover Haurchefant (guides only; no log of it).
- Whether "both eyes alive at Steep in Rage" is really a wipe.

## P5: King Thordan (Wrath and Death of the Heavens)

Current repair scope (2026-11-12): the offline continuous P5-P6 path now uses attributable damage
below3% to surrender, actual meteor kills to return, and actual Meteor Impact/Aetheric Burst
releases to fail. The preceding825147E3 also stops new AI offense after surrender, cancels pending NPC
offense and suppresses new autos on both source clocks. Healing, released poison and manual damage
remain real. Its frozen839-case regression passes at50 SunnySeeds with zero1616-source/360-binary
drift; this is not native acceptance. The selected path still inherits the old1HP floor.
[Materia Raiding's authored guide](https://materiaraiding.com/ultimate/dsr) explicitly requires
stopping damage after the yield and documents a later failure if Thordan is killed. That unsparing
branch remains required; three successful logs with surviving Thordan do not establish invulnerability.
The exact meteor deadline and surrender-to-untargetability variation remain uncalibrated.

Continuous numerical LB and original-ally predictive healing are retained in installed5E23E3B0,
with selected90 BLM resource cycles/Manafont and BRD Pitch stacks.266 exact frozen targeted
cases pass. Native LB30000->0 and all8 surviving Pure are confirmed; original Haurchefant lives
until actual Pierce55.220703s. Spear damage499668/548756(91.05%),49088HP short; late kill does
not clear. Exact current receipts/comparison: `pitch-mana-native-observations.json` and
`pitch-mana-dps-comparison.json`. Installed6BD8F8CC adds earlier P6 first-stack gathering;278 frozen cases pass. Restored-login
native retest catches8 in the first stack but player dies in a pool at16.308317. Normal Leave
restores idle; route remains failed. P6 continuous real-kill/enrage/relative-interlude 9F39C887 checkpoint is included in installedC9724598;24 focused and
290 exact frozen targeted cases pass. Native continuous gates/visuals and pool-route correction
remain open; Bard90 same-slot native also dies at16.233438. Adequate rotations, active LB/manual
support, damage calibration, P6/P7 visuals/outcomes and retail return toP2 remain open.
`rescue-damage-baseline-observations.json` retains the post-LB unabsorbed Shockwave ranges and
three Pure of Heart damage events. These are target-side observations, not a pre-defense base.
The8 originalP1 pulls reset3.154..3.209s after the cast release; the selected delay is3.16s. See `p15-gauge-reset-observations.json`. The older landing label/range is superseded. The first86BE5880 freeze passed905 but incorrectly used P2 entry, so it is retained only as superseded evidence. The earlier gap lists remain historical observations; the active remaining work is above.

`p5-limitbreak-reference-events.json` preserves gauge changes and Starstorm204: three meteors,
nominal141164..142354 each, first damage3.734..3.738s after release, then about.133s per target.
Pre-release gauge is22770..25280. These are observations, not a universal LB damage formula or
authorization to refill the gauge on a timer. Native offensive LB2 and sufficient meteor DPS remain open.

The raw-event recheck in `Builds/DsrUserRegression20261112/p5-reference-events.json` observes
last-meteor HP0 to Thordan targetable at45/44/45ms, then Quaga after2.182/2.179/2.178s. Exact duplicate
export rows are counted and ignored, with source hashes retained. There are no meteor death events
in these exports; the observations are HP readbacks, not fabricated death receipts.

Same three kills (P5 lasted 184.63 / 172.35 / 175.42 s: JTYX / TH9 / tVrc) and video 2 (P5 0 at
477.75).

**Entry.** From the P4.5 → P5 join above.

**Timeline** (P5 clock, logs; a range is the three kills' spread):

| Time | Actor | Event |
|---|---|---|
| 0.09 → 3.96 | Thordan | Incarnation (27526, 3.7 s) |
| 7.1 → 10.1 | Thordan | The Dragon's Eye (27527, 2.7 s) |
| 9.65..9.70 | Darkscale, Vidofnir, Vedrfolnir | Untargetable |
| 24.75 → 28.75 | Thordan | Wrath of the Heavens (27529, 3.7 s) |
| 31.8 | Thordan | Untargetable |
| 34.5 | knights, Vedrfolnir | Tethers 5 (Ignasse, Vellguine), marker 14; Twisting Dive begins (27531, 5.7 s) |
| 40.65 | — | Marker 20 |
| 42.86 | Thordan | Ascalon's Mercy Revealed (25546, 3.0 s) |
| 46.93 | Charibert | Altar Flare (25572 / 25573) |
| 47.8 | Darkscale, Vidofnir | Cauterize (27533 / 27534, 5.7 s) |
| 49.05 | Grinnaux | Empty Dimension (25306, 4.7 s) |
| 55.0 | Thordan | Targetable |
| 55.1 → 60.8 | Thordan | Ancient Quaga (25542, 5.7 s) |
| 67.5 | Thordan | Heavenly Heel (25543, 3.7 s) |
| 85.0..86.1 | Thordan | Death of the Heavens begins (27538, 3.7 s) |
| 92.0 | Thordan | Untargetable |
| 98.1..99.3 | Guerrique | Heavy Impact (25557 / 25558) |
| 100.0..101.1 | Zephirin, Thordan, Vidofnir | Spear of the Fury (27539, 5.7 s), Lightning Storm (25548, 5.4 s), Wings of Salvation (27541, 5.0 s) |
| 106.1..107.2 | knights | Wings of Salvation (27542, 9.7 s) |
| 114.0..115.2 | Thordan, Charibert | Markers 281–284 (two each); The Dragon's Gaze (25552, 3.7 s), Heavensflame (25310, 6.7 s) |
| 115.2..116.4 | Noudenet, Grinnaux | Holy Meteor (27543, 7.7 s), Faith Unmoving (25308, 3.7 s) |
| 118.1..119.2 | — | Chains: tether 9 ×4 |
| 123.2..124.3 | Noudenet | Holy Meteor lands (the Meteor Circles) |
| 135.9..136.0 | Thordan | Targetable |
| 138.1 → 144.1 | Thordan | Ancient Quaga |
| 150.2 → 154.2 | Thordan | Heavenly Heel |
| 157.5 / 159.1 / 160.8 | Thordan | Ascalon's Might ×3 (25541), where the kill was still going |
| 165.62 | Thordan | Aetheric Burst begins (27528, 5.7 s): the enrage (JTYX only, cut by his surrender) |

**Attackable.** Thordan 0 → 31.8, 55.0 → 92.0, and 136.0 → his untargetability after the surrender.

**End.** Not HP 0. Thordan surrenders (26215) once his HP drops below 3%:
- in these kills, at 2.65 / 2.46 / 2.99% (P5 167.04 / 156.21 / 158.94);
- in the 45 CN kills audited in `DEVELOPMENT-HANDOFF.md`, at 1.35–3.00%.

He keeps taking damage after the surrender and never reaches 0 (last HP 125k / 95k / 147k of 5.82M).

**Fail.** Aetheric Burst resolves (begins 165.6, 5.7 s, so about 171.3).

## P5 → P6 join

Clock: P6 0 = the logs' P6 start. It is **Thordan's untargetability + 10.60 s** (10.59 / 10.56 / 10.64),
and that is the fixed part. The surrender comes 5.59–7.00 s before the untargetability, so it is
16.1–17.6 s before P6 0. Video times are from video 2, whose P6 0 is about 653.1 (the sim's
`P6ZeroAt`, P5 175.1, at the dragons' targetability, + 0.3). They are read at 0.5 s steps.

| Time | Actor | Event | Source |
|---|---|---|---|
| −17.59 / −16.14 / −16.48 | Thordan | Surrender (26215) at HP under 3%; JTYX's Aetheric Burst cast is cut | logs |
| surrender → −10.6 | Thordan | Still targetable, still taking damage | logs |
| −10.63..−10.55 | Thordan | Untargetable | logs |
| ≈ −8.1 | Thordan | Gone from view (about 2.5 s after the untargetability) | video 2 645.0 |
| ≈ −5.6 | — | Narration box (BattleTalk 25; the sim narrates at −5.45) | video 2 647.5 |
| ≈ −5.1 → −4.6 | — | The floor turns into P6's square arena with fires | video 2 648.0–648.5 |
| ≈ −3.1 → −1.6 | Nidhogg, Hraesvelgr | Come down into the arena | video 2 650–651.5 |
| −0.31..−0.27 | Nidhogg, Hraesvelgr | Targetable; Hraesvelgr gets Solemn Vow (2895), 2812 and Neurolink (2834) | logs |
| +2.1 | Haurchefant, Ysayle | Auto-attacks begin | logs |
| +2.59..2.63 | Ysayle | Blizzard (29751), then about every 3.1 s | logs |
| +4.95 / +5.0 | Nidhogg / Hraesvelgr | First Wyrmclaw (27946 / 27938) on each tank; again 3.1 s later | logs |
| +11.14..11.18 | — | Wyrmsbreath tethers 194/195/196 to the dragons | logs |
| +11.23..11.27 | both | Dread / Great Wyrmsbreath begins (27955 / 27957, 6.0 s) | logs |

There is no "In Event" lock at this join (logs: none between P5 and P6). Thordan's yells in video 2:
"我认输……" at P5 155.5 and "天真啊，光之使徒……" at 164.5. On video 2's clock the second falls about at
the untargetability. Where the first sits against the surrender is open.

**State across the join** (logs): nothing resets. Thordan's Slashing Resistance Down falls off the
players on its own timer.

## Gaps: P5 → P6 (requests to Codex)

Read on 2026-11-10 against `P5DeathOfTheHeavens/` (State and Scenario), `DragonsongProgression` and
`P6Dragons/DragonsongP6State`. The P5 casts before the finale match the logs (block 0 = P5 80.0). The
P6 block's own times match too (Wyrmsbreath tethers 11.14, cast 11.23).

1. **P5 has no HP gate and no enrage.**
   - The surrender (`DefeatAt` 87.04 = P5 167.04, JTYX's time) is fixed.
   - Aetheric Burst (27528) is not cast at all.
   - Retail: the surrender comes when Thordan's HP drops below 3%. Aetheric Burst begins at P5 165.6
     (5.7 s) and wipes the party if it resolves.
   - `DragonsongProgression` handles P2's version; P5 needs the same rule, with a 3% threshold
     instead of a death.
2. **The surrender → P6 join is about 8 s short, and it mixes clocks.**
   - Sim: the surrender and the untargetability both at 167.04, the model hidden 0.15 s later, P6's
     dragons at 175.1 (+8.06).
   - The 167.04 is JTYX's surrender; the 175.1 is video 2's P6.
   - Retail: untargetable 5.6–7.0 s after the surrender, gone from view about 2.5 s later, P6 0 =
     untargetable + 10.60. That makes surrender → P6 16.1–17.6 s.
   - Request: drive the join from the surrender. Untargetable at +5.6 to +7.0 (one value; the logs
     don't show what sets it), hidden at +2.5 after that, narration at P6 −5.45, the floor at about
     −4.8, the dragons at −0.3.
   - *Claude, 2026-11-10: the fixed-time version now uses JTYX's clock throughout (surrender 167.04,
     untargetable +7.0, hidden +2.5 later, dragons at 184.32 = surrender + 17.28). Driving it from
     the 3% gate stays with Codex.*
3. **Thordan is untargetable from the surrender.** In retail he keeps taking damage until his
   untargetability (every kill logs hits after 26215; the CN audit says the same). *Fixed by Claude
   2026-11-10: targetable to surrender + 7.0.*
4. **The finale yells and Mights are on fixed times.**
   - Sim: "I yield" at P5 155.5 and "Naive" at 164.5 (video 2), and the three Mights at JTYX's
     157.5–160.8.
   - In a faster kill these land before or after the surrender in the wrong order.
   - "Naive" should follow the untargetability. "I yield" should be placed against the surrender,
     with the offset still to be measured. The Mights should stop at the surrender.
   - *Claude, 2026-11-10: both yells are now placed on video 2's offsets from P6's dragons (−19.6 and
     −10.6). On JTYX's clock that puts "I yield" 2.3 s before the surrender and "Naive" 0.3 s before
     the untargetability. Moving them with the 3% gate stays open.*

Open measurement items (Claude):
- "I yield" (13586) relative to the surrender. Video 2's surrender can't be seen at this frame rate.
- What sets the 5.6–7.0 s from the surrender to the untargetability (JTYX's 7.0 was the kill whose
  Aetheric Burst was cut).
- When P6's music starts.

## P6: Nidhogg and Hraesvelgr

Same three kills: P6 lasted 233.38 / 219.94 / 224.66 s (JTYX / TH9 / tVrc). Rows marked (JTYX) are
later repeats seen in that kill. The others agree across all three within 0.1 s.

**Entry.** From the P5 → P6 join above.

**Timeline** (P6 clock, logs):

| Time | Actor | Event |
|---|---|---|
| −0.3 | Nidhogg, Hraesvelgr | Targetable (see the join) |
| 11.14 → 11.23 | both | Wyrmsbreath tethers; Dread / Great Wyrmsbreath (6.0 s) |
| 25.49 | — | Mortal Vow on a DPS, then passed every 34.0 s (as `DragonsongP6State`, logged) |
| 28.65 | both | Akh Afah (27969 / 27971, 7.7 s) |
| 40.65 / 41.85 | Nidhogg | Untargetable / targetable at his next spot |
| 42.47 | Hraesvelgr | Hallowed Wings (27939–27943, 7.2 s; side and range rolled) |
| 46.04 | Nidhogg | Cauterize (27966, 4.7 s) |
| 62.55 | Nidhogg | Wroth Flames (27973, 2.2 s); the Scarlet Price orbs' Flame Blasts at 74.2 / 76.2 / 79.2 |
| 65.53 / 66.68 | Hraesvelgr | Untargetable / targetable |
| 67.84 → 75.8 | Nidhogg | Akh Morn (27974, 7.7 s), then 27975 at 77.5 / 79.0 / 80.6 |
| 70.92 | Hraesvelgr | Cauterize (27967, 4.7 s) |
| 82.24..82.35 | Nidhogg | Hot Tail or Hot Wing (27947–27950; rolled) |
| 97.8 | both | Akh Afah II (JTYX) |
| 110.5 / 112.5 | both | Hallowed Wings II, Hot Tail / Wing II (JTYX) |
| 131.5 | both | Wyrmsbreath II (JTYX) |
| 143.7 / 144.9 | both | Untargetable / targetable (JTYX); Cauterize from both at 146.2 |
| 157.26..157.37 | both | Touchdown (27968); its AoE (28903) and targetable again at 158.2 |
| 159.40..159.51 | both | Revenge of the Horde begins (27937, 24.7 s): the enrage, landing about 184.2 |

**Attackable.** Both dragons from −0.3, apart from their own untargetable moves, until each one's HP
reaches 0.

**End.** Both dragons at HP 0. Each goes untargetable at its own HP 0. Hraesvelgr's death is logged
2.05 s after his HP 0; Nidhogg's death is never logged, and he leaves with his own timeline. The later
dragon fell at P6 181.03 (JTYX, Hraesvelgr), 167.60 (TH9, Hraesvelgr) and 172.17 (tVrc, Nidhogg).
JTYX finished 3 s before Revenge of the Horde would land.

**Fail.** Revenge of the Horde resolves (about 184.2).

## P6 → P7 join

Raw-event qualification (2026-11-12): the universal "later dragon's first HP0 +10.24..10.31"
interpretation below is not established for TH9. Its Hraesvelgr receives positive overkill damage
atP6 146.320 with HP0, then casts Cauterize and Touchdown at HP0. Nidhogg first reaches0 at166.758.
The previously used Hraesvelgr167.603 event has zero actual damage and full overkill; death and final
untargetability occur169.658, while E is177.885. This could reflect a lifecycle condition or export
interpretation that needs independent evidence. Do not silently discard the early damage event,
call it an empty cast snapshot, or label the late zero-amount hit as first HP0. The other two logs
give first-HP0-to-E10.315/10.242. Exact events/hashes are retained in
`Builds/DsrUserRegression20261112/p6-reference-events.json`; no new P6 progression is accepted.

The [authored Tuufless P6 FAQ](https://ffxiv.tuufless.com/elemental/dsr/06_double_dragons/)
provides independent evidence for the protected lifecycle: each dragon retains1HP until beginning
its final enrage. This explains why the early logged HP0 need not end its actions, although the
FFLogs HP/overkill encoding itself is not calibrated. `p6-enrage-floor-observations.json` retains
the guide reference and each report's post-enrage hits/deaths. The simulator must open death
eligibility on the original dragon's actual enrage cast start and require real lethal settlement;
it must not infer a kill from an earlier HP0 snapshot. Native lifecycle/join remains unaccepted.

Two clocks:
- **E** = the eyes' 29050 ("grow and move to either side") and Estinien's Resentment, in the same
  instant.
- **P7 0** = the logs' P7 start = E + 42.05 (JTYX and TH9; tVrc + 42.25).

E follows the **later post-enrage terminal-hit candidate by10.24..10.31s** in these three kills;
TH9's candidate remains the zero-amount167.603 event qualified above. Everything after E is a fixed
cinematic.

These times replace `DSR-REBUILD.md`'s "P6-P7 interlude" table. That table is on tVrc's clock, where
E = P6 182.41. The yells and speech boxes below come from it (video 2 chat and moeshen p7a).

| Time | Actor | Event | Source |
|---|---|---|---|
| Nidhogg's HP 0 + 3.8 | Estinien, Alphinaud, eyes | Appear; the eyes 2 y either side of Estinien (tVrc 176.0) | `DSR-REBUILD.md` |
| Nidhogg's HP 0 + 4.02 (±0.02) | eyes | Tethers 178/179 to Estinien. They follow Nidhogg's own HP, even with Hraesvelgr still up (JTYX: 13 s before Hraesvelgr fell) | logs |
| Hraesvelgr's HP 0 + 2.05 | Hraesvelgr | Death event (his thanks follow) | logs |
| E − 4.5 / E − 0.6 | Alphinaud, Estinien | Calls Estinien; NpcYell 13592, Estinien's cry | `DSR-REBUILD.md` |
| E = P7 −42.05 | eyes, Estinien | 29050 (the eyes stand 10 y out); Resentment (26810), with its raidwide at E + 1.3 | logs |
| E + 4.25 | left eye | Untargetable | logs |
| E + 6.12 → 8.08 | Alphinaud | Attacks the left eye (25584, 1.7 s) | logs |
| E + 8.05 | King Thordan | Comes down at the north edge, untargetable (tVrc 190.45) | logs; video 2 |
| E + 10.8 | King Thordan | Speech box 32615 | `DSR-REBUILD.md` |
| E + 12.6 | Alphinaud | NpcYell 13587 ("那是……教皇托尔丹！") | `DSR-REBUILD.md` |
| E + 17.05 | Thordan's spot | Shockwave (29156), raidwide | logs |
| E + 18.84 / 19.02 | eyes | Fly into Thordan (25587); 29365 and 25588 from helpers at Thordan at E + 19.0 / 19.2 | logs |
| E + 18.9 / 21.3 | Alphinaud | NpcYells 13591, 13597 | `DSR-REBUILD.md` |
| E + 22.6 | Estinien, Alphinaud | Leave | `DSR-REBUILD.md` |
| E + 32.75 | Thordan's spot | Alternative End (29752), raidwide. The limit break gauge gets +1,800 at once (6 × 300) | logs |
| E + 34.6 | arena | P7 floor (weather 47); the screen shatters onto it | video 2 217–219 (tVrc clock) |
| E + 38.1 | the poet | Narration 32626 | video 2 (sim `NarrationAt`) |
| E + 41.76..41.77 | Dragon-king Thordan | Targetable (P7 −0.27 / −0.49) | logs |
| P7 +2.1 | music | 907 starts | `DSR-REBUILD.md` (video 2, 31 pairs) |
| P7 +3.80..4.02 | Dragon-king Thordan | Exaflare's Edge begins | logs |

There is no "In Event" lock at this join (logs).

**State across the join** (logs): nothing resets. Statuses run out on their own. The limit break keeps
its 3 bars and value (+1,800 at Alternative End), and the Resentment, Shockwave and Alternative End
damage lands on whatever HP the party has.

## P7: Dragon-king Thordan

Same three kills (P7 lasted 205.31 / 217.78 / 208.39 s: JTYX / TH9 / tVrc).

**Entry.** From the P6 → P7 join above.

**Timeline** (P7 clock, logs):

| Time | Event |
|---|---|
| 3.80..4.02 | Exaflare's Edge (28059 5.7 s, 28060 6.6 s) |
| 25.01..25.23 | Akh Morn's Edge (28051, 29452–29454) |
| 49.47..49.71 | Gigaflare's Edge (28057, 28058, 28114, 28115; 7.7–16.7 s) |
| 82.9 / 104.2 / 129.8 | Cycle 2 (JTYX) |
| 163.0 / 184.2 | Cycle 3 (JTYX) |
| 210.80 | Morn Afah's Edge begins (28206, 29455–29457; 9.7–10.4 s): the enrage (TH9 only) |

**Attackable.** The Dragon-king from −0.3 to his HP 0.

**End.** The Dragon-king's HP reaches 0, and the duty is complete. TH9's kill came 7 s into the
enrage bar.

**Fail.** Morn Afah's Edge resolves (about 220.5).

## Gaps: P6 → P7 and the duty end (requests to Codex)

Current installed568732DA adds filtered required-action queries (344 frozen targeted passes).
Native foreground Wroth catches8 on all four stacks but player/WHM/SCH die at19.602848 on the
fourth. Healing, reactive routing and control CPU remain open. Cast/healing/presentation agent
stages are not covered. `required-query-native-observations.json` binds the two failed probes.

Current qualification (2026-11-12): the included9F39C887 checkpoint implements the continuous numerical
P6 original enrage-start floors, both attributable kills, surviving original enrage failure,
Nidhogg-relative early eyes and later-kill-relative cinematic join.24 focused/290 exact frozen
targeted cases pass. Original standalone/nonnumerical drills retain timed endings. Native
continuous lifecycle and audiovisual offsets remain unaccepted; same-slot DRG/Bard Wroth
probes both fail burning-pool travel. The dated gaps below describe the prior implementation.

Read on 2026-11-10 against `P6Dragons/DragonsongP6State.cs`, `DragonsongP6TouchdownScenario.cs` and
`P7DragonKing/DragonsongP7State.cs`. The interlude itself matches the logs on tVrc's clock: E =
182.41, Alphinaud 188.53, Thordan 190.45, Shockwave 199.44, the eyes 201.31 / 201.49, Alternative
End 215.13, P7 224.66. The gaps are its triggers:

1. **P6 has no HP gate and no enrage fail.**
   - The dragons fall at fixed times: `NidhoggFallsAt` 172.17 and `HraesvelgrFallsAt` 173.42, tVrc's.
   - Revenge of the Horde is only shown.
   - Retail: each dragon falls at its own HP 0. Nidhogg goes untargetable and leaves; Hraesvelgr is
     interrupted, then dies 2.05 s later. Revenge (begins 159.4, 24.7 s) wipes the party at about
     184.1.
2. **The interlude should start from the dragons' HP, not P6 time.**
   - Estinien, Alphinaud and the eyes' tethers come at Nidhogg's HP 0 + 3.8 / 4.02. They can come
     while Hraesvelgr still fights.
   - E (29050 and Resentment) comes at the later dragon's HP 0 + 10.25..10.31.
   - From E on, the sim's fixed offsets are already right (P7 0 = E + 42.05).
3. **P7 has no HP gate.**
   - The Dragon-king falls at a fixed time after the last Trinity, 2.1 s before Morn Afah's Edge would
     begin.
   - Retail: his HP 0 completes the duty, at 205–218 in these kills. Morn Afah's Edge (begins 210.8,
     9.7–10.4 s) is the wipe.
   - The full-duty controller needs this as its completion condition.

Open measurement items (Claude):
- When P6's music starts and stops.
- Whether "E = the later dragon's HP 0 + 10.25" still holds when Hraesvelgr goes last by more than
  0.8 s. TH9 is the only such kill, and it fits within 0.05 s.

## Join summary (all phases)

| Join | Retail trigger | Fixed part to the next phase's 0 | Player lock |
|---|---|---|---|
| P1 → P1.5 | Last knight untargetable at 1 HP (k2) | k2 + 3.56..3.61 | none |
| P1.5 → P2 | Pure of Heart lands (timed, not HP) | + 6.0 (Thordan targetable + 5.7) | actions refused in the video at +4.4..5.7; no In Event |
| P2 → P3 | Thordan's last hit (HP 0) | + 6.91 | none |
| P3 → P4 | Nidhogg's last hit | + 14.40 | none |
| P4 → P4.5 | Both eyes HP 0 | + 2.05 (P4.5 0); the prison at P4.5 + 17.6 | In Event +6.03 → +13.05 |
| P4.5 → P5 | The spear's HP 0 | + 15.36 | In Event +6.05 → +13.08 |
| P5 → P6 | Thordan under 3% HP: surrender (26215) | untargetable 5.6–7.0 s later, then + 10.60 | none |
| P6 → P7 | Both dragons HP 0 | later HP 0 + 10.25..10.31 = E; E + 42.05 | none |
| Duty end | The Dragon-king's HP 0 | — | — |

Each phase's enrage is the fail: P1 Steel; P1.5 Pure of Heart's damage; P2 Aetheric Burst; P3 and P6
Revenge of the Horde; P4.5 Pierce; P5 Aetheric Burst; P7 Morn Afah's Edge. P4's Steep in Rage was
survived with one eye. The requests to Codex are in the six "Gaps" sections above.
