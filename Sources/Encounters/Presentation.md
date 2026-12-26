# Transitions and duty completion

2026-12-26 JST · Reference review and development behavior. Times below identify parts of the reference videos. They are approximate and can vary with the kill, camera, edits and loading.

## Visual comparisons

| Encounter | Reference windows | Observation |
| --- | --- | --- |
| Eden P2.5 and P3 entry | [First view](https://www.bilibili.com/video/BV1ELyDBnEtt/) and [second view](https://www.bilibili.com/video/BV1UUXuY1EHK/), roughly 05:53–07:20 | The central ice remains during the crystal phase. The break, dialogue and paired departure/arrival precede the darkened platform change. |
| Eden P3 to P4 | The same two clear recordings around 10:03–10:17 | The Oracle vanishes, the arena is briefly empty, and a bright far-side entrance and dialogue precede the next attack window. |
| Eden P4 to P5 | [Dedicated transition](https://www.bilibili.com/video/BV1mUzeY1EPj/) from 00:00 through 01:06 and the two clear recordings | The background warms near 00:24. Wings, the memory screens and the darker sword sequence follow. The previous single late arena reveal missed the earlier background change. |
| Eden clear | Both Eden recordings from about 18:45–18:50 | The scene returns to a bright flower field. The party remains there after the title. |
| Dragonsong clear | [First view](https://www.bilibili.com/video/BV1cW4y1e7s5/) from 21:48 and [second view](https://www.bilibili.com/video/BV1KT411D7TY/) from 18:40 | The sequence includes the dragons, a distant golden view, a page turn and a dark title before the golden arena returns. The sequence lasts roughly 100 seconds. |
| Omega clear | [P6 recording](https://www.bilibili.com/video/BV1Db411d7rs/) around 05:27–07:58 and [full recording](https://www.bilibili.com/video/BV1rV4y187i5/) around 19:26–21:50 | Stars, a bright flash and the party precede the dark title. The P6 sky remains on return. [Additional end view](https://www.bilibili.com/video/BV11V4y187UA/) and [a view ending at the fade](https://www.bilibili.com/video/BV1xz421U7xZ/) provide partial coverage. |

## Client data and playback boundary

| Duty | Territory | Content Finder | Instance content | Complete journal | Journal scenes | Win BGM |
| --- | ---: | ---: | ---: | ---: | --- | ---: |
| Dragonsong | 968 | 788 | 30106 | 7689 | 2866, 2867 | 18 |
| Omega | 1122 | 908 | 30124 | 7690 | 3030, 3031 | 18 |
| Eden | 1238 | 1006 | 30143 | 7766 | 3559, 3560 | 18 |
| Dancing Mad | 1363 | 1094 | 30162 | 7767 | 3967, 3968, 3969 | 18 |

The installed CN data identifies these rows. The supported scheduler surface provides controller creation and playback observation. It provides no complete standalone start, skip, finish and restore contract for these journal scenes inside a practice session. The zone guard remains active. No journal controller is forced, no quest or journal progress changes and no staged imitation of the original movie is bundled. The reference videos are evidence only.

`DutyVictory` publishes one local cue per terminal presentation. It ends the meter, respects mute and requests track 18 through the existing client BGM interface. The scenario owns the defeat and arena cleanup. Eden clears the fusion floor and monitors, then restores the bright field. Omega removes the outer wall and retains the P6 sky. Dragonsong restores the Dragon King weather. Dancing Mad removes the late floor effects. The completion notice distinguishes checkpoint practice from a full start. A room peer applies the cue only for the current pull, newer frame and matching territory. The full-clear badge waits for the host's successful result. A retry or exit removes the presentation state.

The default is to stay in the arena. Controller-owned solo full starts can opt into the eight-second return. Multiplayer and checkpoint starts remain under manual exit control.

[REMOVED] 2026-12-26 JST. The 1.0.6 release omits the animated victory title, full-screen fades, desktop recording picker and clip playback. Ordinary boss defeat, the completion notice, music, arena cleanup and return policy remain. Final arena appearance awaits live verification.
