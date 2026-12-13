# P1 environment and sky follow-up

Disk-only, pinned local client2026.10.06.0000.0000. No game state was changed. Runtime scene-resource readback is a separate root-agent checkpoint.

The actual territory LVB, `bg/ffxiv/roc_r1/fld/r1fz/level/r1fz.lvb`, names the global environment `bgcommon/env/global/ffxiv_genv/genv_roc_r1/genv_r1_fld/genv_r1fz.envb`. The environment is10525bytes with SHA256`30CE56E14099F2BFC6E60DF586D819FFA130B2E483290F5916BCE89CFDECA8FA`. The unique declared EnvLocation instance8572616 names `bg/ffxiv/roc_r1/fld/r1fz/level/envl/evl8572616.amb` and the matching `.tex` cubemap.

The common ENVS envelope was read by the bounded existing parser, extended to recognize the ENVB wrapper. Original OBSB regression:13valid files and65 malformed inputs rejected. Actual ENVB regression:1valid file and5 malformed inputs rejected. Raw bytes and decoded sections are in `Builds/DsrCompletion20261026/p1-global-env-{raw,parsed}.json`; a reproduction script for cloud fields and its output are `inspect-clouds.ps1` and `p1-global-cloud-colors.json` beside them. Unknown timeline payloads remain undecoded in the parser.

Primary format descriptions are the Physis author's `src/envb.rs`, `src/envs/mod.rs`, `src/envs/environment.rs` and `src/common.rs` at immutable commit`3f1f6534644e1cbbb40c8338856f394450b243bd`: [repository](https://github.com/redstrate/Physis/tree/3f1f6534644e1cbbb40c8338856f394450b243bd/src). GPL-3.0-or-later; binary layout facts only, no implementation source copied. The reference calls section owner IDs weather candidates. Cloud records carry time, two cloud IDs, intensities and relative color pointers; ColorIntensity contains four byte channels plus an intensity float. These layout facts were independently applied to the retained local bytes with pointer bounds checks.

| Owner | Cloud ID | Diffuse RGB | Ambient RGB | Time keys |
|---:|---:|---|---|---|
|2|6|95,41,23|146,75,36|57600 only|
|59|6|95,41,23|146,75,36|57600 only|
|3|3|38,58,76|38,60,76|57600 only|
|66|0|63,19,52|38,15,29|57600 only|

Owner2 has10environment timelines, each with only one57600-second key. Cloud intensity is1; cloud color intensity is1; hue, saturation, brightness and contrast fields are0. Therefore the P1 reference's owner2 has orange/brown authored cloud colors. Changing only daytime is not supported as a fix for an orange sky under that loaded environment. Owner59 has the same cloud colors and does not offer a purple alternative. Owner66 has purple values but enables different bg05 geometry, so a guide's purple-looking frame does not authorize changing P1 to66.

The sole territory AVFX whose path explicitly contains `sky` is instance9064490, `bg/ffxiv/roc_r1/common/vfx/eff/b2426sky_h1.avfx`, in layer265139`VFX_001`. Its declared `obset_r1fz_vfx_03.obsb` is829bytes, SHA256`AFBA4FD54CC17EFD7D68427F75FB5E7A92238D305B5B8CE1EC4D72436B1B06B7`. Its visibility is true only for owner44, false for2/3/45/46 and the remaining keys. Do not force-play it as a P1 missing-cloud repair. Owner44 enables bg03 with9instances including `r1fz_c0_bos01.mdl` and shafts. This is a concrete P7 candidate to compare with original visuals, not a proven P7 weather assignment.

The next actual SceneLoad contains `Environment.EnvironmentSet.Path/LoadState/ReadState` and `Environment.Lighting.AmbientSetPath/CubemapPath` through existing typed FFXIVClientStructs resource handles. Compare those with the declared paths above, plus actual director EventId/ContentId/Sequence/ContentTimeLeft and weather readback. If they match, the claim that orange sky alone proves a wrong phase is not supported by the local environment. Guide grading, frame context and full arena geometry need separate comparison. No arbitrary weather, CFC, clock or layer override was introduced.
