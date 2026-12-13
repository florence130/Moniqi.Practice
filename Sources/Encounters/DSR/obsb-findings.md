# OBSB conditional visibility audit

Independent read-only parser: `Tools/O8sFloorStateMap/ObsbAudit.cs`, reused by the existing `--map --territory` command. The game executable/build guard remains in effect. Offline `--obsb-audit <layout-assets.json>` and `--obsb-test <layout-assets.json>` read preserved bytes only. Unknown versions or fields remain unsupported/raw, not guessed.

Primary format descriptions: [physis 0.7.0 ENVS](https://docs.rs/crate/physis/0.7.0/source/src/envs/mod.rs), [object element layout](https://docs.rs/crate/physis/0.7.0/source/src/envs/object.rs). They are GPL-3.0-or-later; no implementation source was copied. Retrieved normalized-source hashes and provenance are in `obsb-format-sources.json`. Field meanings are community reverse engineering, not official client documentation.

The installed DSR files have ENVS version **4**, not the version 6 layout described by current physis. Version 4 lacks the extra section-size word. Its section table is calculated as version-field offset 0x14 + relative 0x10 = 0x24, not hardcoded to record count or total length. The 13 table entries are 16 bytes each. Each timeline/footer pointer is relative to that entry's own address. The first timeline is at 0xF4; its offset array is relative to its 12-byte header, and each keyframe offset is relative to the offset-array base. Footers contain cycle length, parameter, weight and two relative strings. All traversed pointers/counts and finite floats are checked; full raw file, entries, footers and visibility frames are retained.

The formerly unexplained word at payload+20 is **u16 transition centiseconds, u8 visibility, u8 padding**. Most frames have time43200 seconds and transition50 centiseconds. A 0 or1 visibility byte is decoded; other values remain unknown. Element29 is ObjectVisibility. Element34 occurs in bg11 and is retained as unsupported (RGB colour pair in the reference description); it is not treated as visibility.

| Asset suffix | Owner keys whose visibility frame is true |
|---|---|
| bg01 | 1,47,105,146 |
| bg02 | 2,59 |
| bg02_3 | 2 |
| bg03 | 44 |
| bg04 | 45 |
| bg05 | 3,66,67,170 |
| bg07 | 46 |
| bg08 | 1 |
| bg11 | 47,105,146 |
| col01 | all listed keys except105 |
| col02 | 105 |
| col03 | 45 |
| col04 | all listed keys except45 |

The full key set is1,2,3,44,45,46,47,59,66,67,105,146,170. The primary reference itself calls owner_id's Weather interpretation tentative. These keys also exist in the local Weather sheet, so weather-conditional object visibility is a supported candidate, **not** a proven P1-P7 weather assignment. A layer's runtime Active count and a specific object's environmental visibility are separate observations. In particular bg02 can belong to an active layout layer while an owner-key condition hides its objects. A col-named asset's visibility flag alone does not establish whether physics collision is disabled.

`obsb-decoded.json` preserves each actual source file SHA256 and all parsed sections. `layout-assets.json` links each OBSet back to its actual layer and instance. No phase names are assigned to keys. Remaining validation is the native owner's active weather/environment condition and rendered object state, without arbitrary map replacement.

DSR corpus tests:13 files accepted,65 malformed variants rejected (bad signature/count/relative offsets/footer pointer/truncation). O8S regression uses the same guarded local game read, preserving the previous 349-byte/5-owner case. Test results are `obsb-parser-tests.json` and `Tools/O8sFloorStateMap/obsb-o8s-regression-tests.json`. Tests verify parser structure, not game rendering.

2026-10-26 follow-up: the actual DSR global ENVB version6 also locates its first child entry at0x24, directly from the declared offset relative to the version field. The previous inferred version6 minimum-table0x28 guard incorrectly rejected this real file; the parser now follows the offset and common36-byte minimum rather than adding an unconditional word. It recognizes the ENVB wrapper and retains element times without decoding unknown payloads. One real ENVB plus5 malformed variants and the original13+65 corpus pass. See `p1-environment-color-audit-20261026.md` for the actual environment/color scope.
