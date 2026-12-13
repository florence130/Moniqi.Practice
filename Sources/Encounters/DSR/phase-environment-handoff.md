# Phase environment candidate handoff

Actionable original implementation: [AsuMech DsrZone at901023c0e273910fa749fd49e262782fb8d38b6d](https://github.com/Asunnya/AsuMech/blob/901023c0e273910fa749fd49e262782fb8d38b6d/AnoMech/Scenarios/Dsr/DsrZone.cs). Exact source snapshots and AGPL license are retained in `asumech-environment-reference`; file SHA256 values, constants, times and explicit unknowns are in `phase-environment-candidates.json`. This is a reference implementation, not independently obtained retail packet evidence. The source's ArenaDirector declaration explicitly labels its effect on scenery UNVERIFIED, despite describing the values as log-derived. Its P4 weather is also explicitly UNVERIFIED.

| Phase | Weather | BGM | Map | Layout arguments |
|---|---:|---:|---:|---|
| P1 Knights | 2 | 920 | 758 | 0,0x01 |
| P2 Thordan | 45 | 921 | 765 | 0,0x1E |
| P3 Nidhogg | 3 | 922 | 758 | 0,0x48 |
| P4 Eyes | 3, author-unverified | 923 | 758 | 0,0x5A |
| P5 Dark Thordan | 46 | 925 | 765 | 0,0x64 |
| P6 Double Dragons | 3 | 926 | 758 | 1,0x2D |
| P7 | unknown | 907, independently sourced | unknown | absent in environment source |

Layout category0x80000016 uses two arguments; MapChange0x8000001F uses one. The reference incorrectly labels0x80000004 `Music`; the author's primary [DirectorUpdate investigation](https://gist.github.com/quisquous/250001cbce232a48e6a9ce772a56675a) identifies it as lockout synchronization.0x1AF3 means6899remaining seconds and is unrelated to BGM921. DSR now derives its initial7200-second lockout from local InstanceContent30106 and preserves the clock across natural transitions. No source covers our P4 rescue phase as a standalone initialization.

The upstream InstanceSession.ApplyPhase sets initial weather through Map.SetPhaseWeather. First phase uses the delayed fresh-load path; later phases set it directly. DSR DutyInitData is Unknown, so this code does not supply a recovered map-effect resting snapshot. Each scenario separately schedules the director events. P3's MapChange is at4.10 seconds rather than its0.09-second layout event; don't silently call those both original timezero. Complete timings are in the JSON and original scenario files.

Actual local client table checks: Map758=r1fz/01; Map765=r1fz/02; both territory968, size400 and X/Y offsets-100/-100. These are two map-sheet records, **not two territories or direct layer activation selectors**. Raw row data is `map758-765-rows.json`. BGM920..927 rows exist and their resource paths are retained in `bgm920-927-rows.json`; row existence alone does not assign927 to P7. Follow-up primary catalog and local audio evidence establishes907=P7,924=rewind revisit,927=P4 enrage, retained in `music-phase-identity-20261026.json`.

Actual local OBSB cross-check (`weather-object-crosscheck.json`): weather-owner45 enables bg04,262 linked instances in layer r1fz_d00_stg_01, including r1fz_d0_grd01.mdl and wall/hex mesh assets. Owner3 enables bg05,478 linked instances in e00 layers. Owner46 enables bg07,224 linked instances in f00 scenery/camera-collision layers. These support testing the upstream phase presets. They do not prove all condition systems or collision semantics. Owner2 enables bg02; this agrees with upstream P1. Owner1/bg08 only controls19 objects in a light-shaft layer (cloud02 and lmpl1..3), so purple guide imagery is insufficient reason to change P1 toweather1.

Recommended next implementation: explicitly labelled reference presets P1/P2/P3/P5/P6, preserving native validation false; P4 inherits its upstream-unverified flag; P7/rescue weather/layout remain unknown while their independently established music can play. On jump/restart apply the selected weather/BGM and source-backed director tuple through existing APIs, keeping the original-vs-training timing distinction. Compare delayed native active weather and actual background instance renderability for at least P1→P2→P3→P5, then return to P1 to verify reversibility. This is materially stronger than leaving every phase atweather2. Do not claim a P1 visual fix yet: P1weather2 already matches the independent implementation, so its remaining visual issue needs actual camera/rendered-frame acceptance or director/map initialization evidence.

No deployment or game actions were performed by this research worker. GitHub connector searches returned no indexed results; public GitHub API/raw source was used as fallback. Original title-screen creator CybreLK also states weather swaps DSR phases ([page](https://www.xivmodarchive.com/modid/126545)). The preset was later retrieved as plain JSON at `Builds/DsrCompletion20261026/cybre-title-preset.json`: it independently selects territory968 and BGM907, but its custom weather105/title look is not retail P7 environment evidence. No preset was imported or executed.
