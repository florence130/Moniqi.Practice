# DSR local asset findings

Disk-only extraction on 2026-10-25. No game process access or mutation. Reused `Tools/O8sFloorStateMap`, now accepting `--territory` (default755) and `--game` (original path remains default). The installed executable SHA256/build guard is unchanged.

Reproduce: `dotnet run --project Tools/O8sFloorStateMap -c Release -- --map --territory 968 --game D:/ffxivsd/ff14_sd/game`. `--environment` emits typed territory/content/weather rows. Outputs: `layout-assets.json` (full declarations, source hashes and raw unsupported OBSet payloads), `layout-layer-index.json` (layer names, transform-origin bounds, condition references and native-readback join), `environment-client-rows.json` (typed client rows).

## Reliable mappings

- Territory968 -> `ffxiv/roc_r1/fld/r1fz/level/r1fz`, **Map758, CFC788**, InstanceContent30106, ContentDirectorManagedSG76. Earlier Map788 wording confused CFC with Map. Territory BGM1001, instance BGM920, victory BGM18 are table assignments, not a verified per-phase playlist. WeatherRate0 does not supply battle weather progression.
- Actual local layout filter declares territory968/Cfc0. This is a different field/context from the content finder row788; Cfc0 alone does not establish a bug.
- LGB layer IDs match native observed keys by their low16 bits. Active key60988 maps to layer257596 `r1fz_b00_a3_phs03` (578 instances); inactive61049 ->257657 `r1fz_d00_stg_01`;61065 ->257673 `r1fz_e00_dst04`;61083 ->257691 `r1fz_f00_BG_r3_ruins`. Their OBSet assets are bg02/bg04/bg05/bg07 respectively. Labels do not independently prove battle-phase assignments.
- P1 `LVD_phase01` EventRange8870947 is at100,0,100; env probe and collision instances agree. Entrance marker in `LVD_zone_01` uses100,0,118. No disk evidence justifies moving the current entrance origin.
- ManagedSG indices0..7 refer to instances8600159..8600166, eight eye SGBs around100,100 at radius40/Y6.5. Index8 is Hraesvelgr instance8601603. Eye SGB declares eye_show/eye_hide/eye_action animation names; Hraesvelgr SGB declares show/hide names. Raw timeline mapping is preserved, not automatically executed.
- Existing original BossMod source snapshot `Sources/DSR/upstream-tree.json` commit aa70fc3ef0e88a5c8136eca790f70334dfc3f476, `DSW2/DragonsGaze.cs`, observes MapEffect state0x00020001 for indices0..7. It explicitly saw2=E,5=SW,6=W and inferred clockwise remaining directions. Used in P2/P5 trios. This independently matches eye positions but does not describe whole-scene transitions. Preserve its observed-versus-inferred distinction.
- Original `DSW1.cs` uses square22 at100,100. `DSW2.cs` defines circle21 and square21; `DSW2States.cs` explicitly switches arena bounds at phases. This is combat-boundary evidence, not a render-layer activation API.

## Not yet safe to configure

All13 referenced OBSB files have13 table keys:1,2,3,44,45,46,47,59,66,67,105,146,170. Typed Weather rows confirm these IDs exist (44..47 神意;66/67/170 邪天;105 晴朗; some empty names). The files are829 or873 bytes, unlike the349-byte O8S format. The generic audit deliberately retains raw bytes and table rows without claiming flags/phase semantics. Transform-origin bounds are not mesh bounds or collision edges.

LVD_phase02..07 layers contain no instance declarations. Their names cannot select background phases. No source-backed P1..P7 weather-key sequence, complete map-effect snapshot, or BGM transition sequence was established. Do not assign a/b/c/d/e/f background prefixes to P1..P7 by guess, and do not enable every inactive layer: these are distinct overlapping sets.

The data supports implementing precise eye-object lookup and further OBSB parsing with a verified format, and auditing the combat arena-boundary transition separately. It does not yet justify arbitrary layout-filter, weather or whole-scene mutations. Current native entry loaded61 layers including578 active objects; that evidence is stronger than a territory-label write but still not pixel-level acceptance. The earlier user's visual failure remains recorded separately from later sessions.
